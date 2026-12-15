/* =====================================================================
   HighPerformanceGrid - join explosion demo: naive vs optimized
   ---------------------------------------------------------------------
   Run AFTER seed scripts. Demonstrates WHY one-to-many collections
   must never be joined together in the grid query, and why the
   denormalized read model (independent aggregates) is the fix.

   NOT using DISTINCT anywhere as a "solution" - see section 4 for why
   DISTINCT cannot repair aggregates computed over a multiplied join.
   ===================================================================== */

USE HighPerformanceGrid;
GO
SET NOCOUNT ON;

PRINT N'=== 1) Baseline: the grid must have exactly one row per registration ===';
SELECT
    RegistrationRows = (SELECT COUNT(*) FROM dbo.MainEntityRegistration),
    GridRows         = (SELECT COUNT(*) FROM dbo.RegistrationGrid);
GO

PRINT N'=== 2) NAIVE query: joining BOTH one-to-many collections ===';
/* Every child row of an entity is paired with EVERY transaction row of
   the same entity (cross product per entity). Row count explodes and
   SUM(t.Amount) is inflated: each transaction is counted once per
   child row of its entity. Entities with zero children OR zero
   transactions silently disappear from INNER JOINs.               */
SELECT
    NaiveRowCount    = COUNT(*),
    NaiveTxSum       = SUM(t.Amount),
    TrueTxSum        = (SELECT SUM(Amount) FROM dbo.TransactionRecord)
FROM dbo.MainEntityRegistration r
INNER JOIN dbo.ChildRecord c       ON c.MainEntityId = r.MainEntityId
INNER JOIN dbo.TransactionRecord t ON t.MainEntityId = r.MainEntityId;
GO

PRINT N'=== 3) Per-registration proof of multiplication ===';
SELECT TOP (5)
    r.RegistrationId,
    Children   = (SELECT COUNT(*) FROM dbo.ChildRecord c WHERE c.MainEntityId = r.MainEntityId),
    Txns       = (SELECT COUNT(*) FROM dbo.TransactionRecord t WHERE t.MainEntityId = r.MainEntityId),
    JoinedRows = (SELECT COUNT(*)
                  FROM dbo.ChildRecord c
                  INNER JOIN dbo.TransactionRecord t ON t.MainEntityId = r.MainEntityId
                  WHERE c.MainEntityId = r.MainEntityId)
FROM dbo.MainEntityRegistration r
WHERE EXISTS (SELECT 1 FROM dbo.ChildRecord c WHERE c.MainEntityId = r.MainEntityId)
  AND EXISTS (SELECT 1 FROM dbo.TransactionRecord t WHERE t.MainEntityId = r.MainEntityId)
ORDER BY r.RegistrationId;
GO

PRINT N'=== 4) Why DISTINCT does not fix it ===';
/* DISTINCT collapses duplicate OUTPUT rows but the aggregate math over
   the joined rows is still wrong: each transaction still appears once
   per child row, so the sum stays inflated. It also costs a full
   spool/sort. The correct fix is independent aggregates.           */
;WITH Deduped AS
(
    SELECT DISTINCT
           r.RegistrationId,
           c.ChildRecordId,
           t.TransactionRecordId,
           t.Amount
    FROM dbo.MainEntityRegistration r
    INNER JOIN dbo.ChildRecord c       ON c.MainEntityId = r.MainEntityId
    INNER JOIN dbo.TransactionRecord t ON t.MainEntityId = r.MainEntityId
)
SELECT
    SumAfterDistinct = SUM(Amount),
    TrueTxSum        = (SELECT SUM(Amount) FROM dbo.TransactionRecord)
FROM Deduped;
GO

PRINT N'=== 5) OPTIMIZED source query: independent aggregates via CROSS APPLY ===';
/* Correct row count (one per registration) and correct aggregates,
   but each APPLY is a per-row index seek - fine for correctness and
   small result sets, NOT the path for a 10M-row grid page.         */
SELECT TOP (10)
    r.RegistrationId,
    me.Name AS MainEntityName,
    ChildCount      = ca.ChildCount,
    TransactionTotal = ta.TransactionTotal
FROM dbo.MainEntityRegistration r
INNER JOIN dbo.MainEntity me ON me.MainEntityId = r.MainEntityId
CROSS APPLY (SELECT COUNT(*) AS ChildCount
             FROM dbo.ChildRecord c
             WHERE c.MainEntityId = r.MainEntityId) ca
CROSS APPLY (SELECT ISNULL(SUM(t.Amount), 0) AS TransactionTotal
             FROM dbo.TransactionRecord t
             WHERE t.MainEntityId = r.MainEntityId) ta
ORDER BY r.RegistrationDate DESC;
GO

PRINT N'=== 6) OPTIMIZED grid query: precomputed aggregates, single table ===';
/* The read model: no fan-out joins at all. Related-entity filtering
   uses EXISTS (semi-join: no row multiplication, short-circuits).  */
DECLARE @ProviderId BIGINT = (SELECT MIN(ProviderId) FROM dbo.Provider);

SELECT TOP (10)
    g.RegistrationId,
    g.MainEntityName,
    g.OrganizationName,
    g.ProviderName,
    g.Status,
    g.RegistrationDate,
    g.ChildCount,
    g.TransactionTotal
FROM dbo.RegistrationGrid g
WHERE EXISTS
(
    SELECT 1
    FROM dbo.OrganizationProvider op
    WHERE op.OrganizationId = g.OrganizationId
      AND op.ProviderId = @ProviderId
)
ORDER BY g.RegistrationDate DESC;
GO