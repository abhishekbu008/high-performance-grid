/* =====================================================================
   HighPerformanceGrid - seed 01: deterministic reference + demo data
   ---------------------------------------------------------------------
   - Fully deterministic: every value derives from row numbers via
     modular arithmetic (no RAND, no randomness, reproducible runs).
   - Synthetic only: names are 'Category-01', 'Organization-007', etc.
     No real or personal data.
   - Idempotent: each section seeds only when its table is empty.
   - Volumes: 12 categories, 40 organizations, 80 providers,
     160 org-provider links, 300 main entities, 1000 registrations,
     0-4 child records and 0-3 transactions per entity (~600/~450).
     Large datasets (100K-10M) come from the DataGenerator project
     (Phase 7), NOT from this script.
   ===================================================================== */

USE HighPerformanceGrid;
GO
SET NOCOUNT ON;

/* ---- 12 categories ---- */
IF NOT EXISTS (SELECT 1 FROM dbo.Category)
BEGIN
    ;WITH N AS (SELECT 1 AS n UNION ALL SELECT n + 1 FROM N WHERE n < 12)
    INSERT INTO dbo.Category (Name, Description)
    SELECT CONCAT('Category-', RIGHT('0' + CAST(n AS VARCHAR(2)), 2)),
           CONCAT('Deterministic demo category ', n)
    FROM N
    OPTION (MAXRECURSION 0);
END
GO

/* ---- 40 organizations ---- */
IF NOT EXISTS (SELECT 1 FROM dbo.Organization)
BEGIN
    ;WITH N AS (SELECT 1 AS n UNION ALL SELECT n + 1 FROM N WHERE n < 40)
    INSERT INTO dbo.Organization (Name, Region)
    SELECT CONCAT('Organization-', RIGHT('00' + CAST(n AS VARCHAR(3)), 3)),
           CONCAT('Region-', CHAR(65 + ((n - 1) % 6)))
    FROM N
    OPTION (MAXRECURSION 0);
END
GO

/* ---- 80 providers ---- */
IF NOT EXISTS (SELECT 1 FROM dbo.Provider)
BEGIN
    ;WITH N AS (SELECT 1 AS n UNION ALL SELECT n + 1 FROM N WHERE n < 80)
    INSERT INTO dbo.Provider (Name, Specialty)
    SELECT CONCAT('Provider-', RIGHT('00' + CAST(n AS VARCHAR(3)), 3)),
           CONCAT('Specialty-', CHAR(65 + ((n - 1) % 8)))
    FROM N
    OPTION (MAXRECURSION 0);
END
GO

/* ---- 160 OrganizationProvider links (M:N, deterministic spread) ---- */
IF NOT EXISTS (SELECT 1 FROM dbo.OrganizationProvider)
BEGIN
    ;WITH N AS (SELECT 1 AS n UNION ALL SELECT n + 1 FROM N WHERE n < 160)
    INSERT INTO dbo.OrganizationProvider (OrganizationId, ProviderId, AssignedAtUtc)
    SELECT ((n * 7) % 40) + 1,
           ((n * 13) % 80) + 1,
           DATEADD(MINUTE, -n, SYSUTCDATETIME())
    FROM N
    OPTION (MAXRECURSION 0);
END
GO

/* ---- 300 main entities, spread across categories ---- */
IF NOT EXISTS (SELECT 1 FROM dbo.MainEntity)
BEGIN
    ;WITH N AS (SELECT 1 AS n UNION ALL SELECT n + 1 FROM N WHERE n < 300)
    INSERT INTO dbo.MainEntity (Name, CategoryId, ExternalReference)
    SELECT CONCAT('Entity-', RIGHT('000' + CAST(n AS VARCHAR(4)), 4)),
           ((n * 5) % 12) + 1,
           CONCAT('EXT-', RIGHT('00000' + CAST(n AS VARCHAR(6)), 6))
    FROM N
    OPTION (MAXRECURSION 0);
END
GO

/* ---- 1000 registrations ----
   - Provider assigned only when n % 3 <> 0 (2/3 assigned, 1/3 null).
   - Organizations cycle so one entity gets registrations with
     DIFFERENT organizations (entity = (n*5)%300, org = (n*13)%40).
   - Status cycles over 4 values; RegistrationDate spread over ~2 years. */
IF NOT EXISTS (SELECT 1 FROM dbo.MainEntityRegistration)
BEGIN
    ;WITH N AS (SELECT 1 AS n UNION ALL SELECT n + 1 FROM N WHERE n < 1000)
    INSERT INTO dbo.MainEntityRegistration
        (MainEntityId, OrganizationId, ProviderId, Status, RegistrationDate, Notes)
    SELECT ((n * 5) % 300) + 1,
           ((n * 13) % 40) + 1,
           CASE WHEN n % 3 = 0 THEN NULL ELSE ((n * 17) % 80) + 1 END,
           CASE n % 4
               WHEN 0 THEN N'Active'
               WHEN 1 THEN N'Pending'
               WHEN 2 THEN N'Suspended'
               ELSE N'Closed'
           END,
           DATEADD(HOUR, -(n * 8), SYSUTCDATETIME()),
           CONCAT('Seed registration ', n)
    FROM N
    OPTION (MAXRECURSION 0);
END
GO

/* ---- Child records: 0-4 per entity (deterministic) ---- */
IF NOT EXISTS (SELECT 1 FROM dbo.ChildRecord)
BEGIN
    ;WITH E AS (SELECT MainEntityId FROM dbo.MainEntity),
         K AS (SELECT 1 AS k UNION ALL SELECT k + 1 FROM K WHERE k < 4)
    INSERT INTO dbo.ChildRecord (MainEntityId, ChildType, Description, Amount, RecordedAtUtc)
    SELECT e.MainEntityId,
           CONCAT('ChildType-', (e.MainEntityId % 3) + 1),
           CONCAT('Child of entity ', e.MainEntityId, ' #', k.k),
           CAST(((e.MainEntityId * 37 + k.k * 11) % 500 + 10) AS DECIMAL(18,2)),
           DATEADD(HOUR, -(e.MainEntityId + k.k), SYSUTCDATETIME())
    FROM E e
    JOIN K ON k.k <= (e.MainEntityId % 5)
    OPTION (MAXRECURSION 0);
END
GO

/* ---- Transaction records: 0-3 per entity (deterministic) ---- */
IF NOT EXISTS (SELECT 1 FROM dbo.TransactionRecord)
BEGIN
    ;WITH E AS (SELECT MainEntityId FROM dbo.MainEntity),
         K AS (SELECT 1 AS k UNION ALL SELECT k + 1 FROM K WHERE k < 3)
    INSERT INTO dbo.TransactionRecord
        (MainEntityId, TransactionType, Amount, TransactionDate, Reference)
    SELECT e.MainEntityId,
           CASE (e.MainEntityId + k.k) % 4
               WHEN 0 THEN N'Sale'
               WHEN 1 THEN N'Refund'
               WHEN 2 THEN N'Adjustment'
               ELSE N'Fee'
           END,
           CAST(((e.MainEntityId * 91 + k.k * 13) % 2000 + 5) AS DECIMAL(18,2)),
           DATEADD(DAY, -((e.MainEntityId * 3 + k.k) % 365), SYSUTCDATETIME()),
           CONCAT('TXN-', e.MainEntityId, '-', k.k)
    FROM E e
    JOIN K ON k.k <= (e.MainEntityId % 4)
    OPTION (MAXRECURSION 0);
END
GO

/* ---- Summary ---- */
SELECT N'Category' AS TableName, COUNT(*) AS [RowCount] FROM dbo.Category
UNION ALL SELECT N'Organization',          COUNT(*) FROM dbo.Organization
UNION ALL SELECT N'Provider',              COUNT(*) FROM dbo.Provider
UNION ALL SELECT N'OrganizationProvider',  COUNT(*) FROM dbo.OrganizationProvider
UNION ALL SELECT N'MainEntity',            COUNT(*) FROM dbo.MainEntity
UNION ALL SELECT N'MainEntityRegistration',COUNT(*) FROM dbo.MainEntityRegistration
UNION ALL SELECT N'ChildRecord',           COUNT(*) FROM dbo.ChildRecord
UNION ALL SELECT N'TransactionRecord',     COUNT(*) FROM dbo.TransactionRecord;
GO