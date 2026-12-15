/* =====================================================================
   HighPerformanceGrid - seed 02: (re)build the RegistrationGrid
   ---------------------------------------------------------------------
   Set-based rebuild of the read model from source tables. This is the
   same "rebuild from source" pattern used after bulk loads or schema
   migrations. Steady-state incremental maintenance happens in the
   SAME transaction as source writes (Phase 4 procedures).

   Key correctness rule: ChildCount and TransactionTotal are computed
   in PRE-GROUPED derived tables (independent aggregates) and joined
   1:1 on MainEntityId. Joining ChildRecord/TransactionRecord directly
   into the registration query would multiply rows (see
   schema/03_join_explosion_demo.sql).
   ===================================================================== */

USE HighPerformanceGrid;
GO
SET NOCOUNT ON;

BEGIN TRAN;

TRUNCATE TABLE dbo.RegistrationGrid;

;WITH ChildAgg AS
(
    SELECT MainEntityId,
           COUNT(*) AS ChildCount
    FROM dbo.ChildRecord
    GROUP BY MainEntityId
),
TxAgg AS
(
    SELECT MainEntityId,
           SUM(Amount) AS TransactionTotal
    FROM dbo.TransactionRecord
    GROUP BY MainEntityId
)
INSERT INTO dbo.RegistrationGrid
(
    RegistrationId, MainEntityId, OrganizationId, ProviderId, CategoryId,
    MainEntityName, CategoryName, OrganizationName, ProviderName,
    Status, RegistrationDate, ChildCount, TransactionTotal, LastUpdatedUtc
)
SELECT
    r.RegistrationId,
    r.MainEntityId,
    r.OrganizationId,
    r.ProviderId,
    me.CategoryId,
    me.Name,
    c.Name,
    o.Name,
    p.Name,
    r.Status,
    r.RegistrationDate,
    ISNULL(ca.ChildCount, 0),
    ISNULL(ta.TransactionTotal, 0),
    SYSUTCDATETIME()
FROM dbo.MainEntityRegistration r
INNER JOIN dbo.MainEntity   me ON me.MainEntityId   = r.MainEntityId
INNER JOIN dbo.Category     c  ON c.CategoryId     = me.CategoryId
INNER JOIN dbo.Organization o  ON o.OrganizationId = r.OrganizationId
LEFT  JOIN dbo.Provider     p  ON p.ProviderId     = r.ProviderId
LEFT  JOIN ChildAgg         ca ON ca.MainEntityId  = r.MainEntityId
LEFT  JOIN TxAgg            ta ON ta.MainEntityId  = r.MainEntityId;

COMMIT TRAN;

/* ---- Consistency assertions (must all pass) ---- */
;WITH Checks AS
(
    SELECT 1 AS Sort, N'Grid rows == registration rows' AS CheckName,
           CASE WHEN (SELECT COUNT(*) FROM dbo.RegistrationGrid)
                  = (SELECT COUNT(*) FROM dbo.MainEntityRegistration)
                THEN 1 ELSE 0 END AS Passed
    UNION ALL
    SELECT 2, N'No orphan grid rows',
           CASE WHEN NOT EXISTS
                (
                    SELECT g.RegistrationId
                    FROM dbo.RegistrationGrid g
                    LEFT JOIN dbo.MainEntityRegistration r ON r.RegistrationId = g.RegistrationId
                    WHERE r.RegistrationId IS NULL
                ) THEN 1 ELSE 0 END
    UNION ALL
    SELECT 3, N'Aggregates match source (ChildCount)',
           CASE WHEN NOT EXISTS
                (
                    SELECT g.RegistrationId
                    FROM dbo.RegistrationGrid g
                    WHERE g.ChildCount <>
                        (SELECT COUNT(*) FROM dbo.ChildRecord c WHERE c.MainEntityId = g.MainEntityId)
                ) THEN 1 ELSE 0 END
    UNION ALL
    SELECT 4, N'Aggregates match source (TransactionTotal)',
           CASE WHEN NOT EXISTS
                (
                    SELECT g.RegistrationId
                    FROM dbo.RegistrationGrid g
                    WHERE g.TransactionTotal <>
                        ISNULL((SELECT SUM(t.Amount) FROM dbo.TransactionRecord t WHERE t.MainEntityId = g.MainEntityId), 0)
                ) THEN 1 ELSE 0 END
)
SELECT CheckName, Passed FROM Checks ORDER BY Sort;
GO