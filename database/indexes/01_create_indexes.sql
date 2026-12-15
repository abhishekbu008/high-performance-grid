/* =====================================================================
   HighPerformanceGrid - indexes
   ---------------------------------------------------------------------
   Every index states its purpose. Indexes exist only for query patterns
   the grid API actually uses (search / filter / sort / paginate) or for
   transactional read-model maintenance.
   Write-amplification note: every extra index adds cost to INSERT/UPDATE
   on its table. RegistrationGrid receives transactional maintenance
   updates, so its index count is deliberately modest, and no index KEY
   column is a frequently-updated column (only INCLUDE columns move).
   Prefix search: B-tree indexes support LIKE 'term%' seeks; a leading
   wildcard '%term' cannot seek (documented limitation).
   ===================================================================== */

USE HighPerformanceGrid;
GO

/* ======================= SOURCE TABLES ======================= */

-- Purpose: MainEntity joined/filtered by category (EXISTS filtering).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MainEntity_CategoryId' AND object_id = OBJECT_ID(N'dbo.MainEntity'))
    CREATE INDEX IX_MainEntity_CategoryId ON dbo.MainEntity (CategoryId);
GO

-- Purpose: prefix search on entity name (LIKE 'term%' can seek).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MainEntity_Name' AND object_id = OBJECT_ID(N'dbo.MainEntity'))
    CREATE INDEX IX_MainEntity_Name ON dbo.MainEntity (Name);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Category_Name' AND object_id = OBJECT_ID(N'dbo.Category'))
    CREATE INDEX IX_Category_Name ON dbo.Category (Name);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Organization_Name' AND object_id = OBJECT_ID(N'dbo.Organization'))
    CREATE INDEX IX_Organization_Name ON dbo.Organization (Name);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Provider_Name' AND object_id = OBJECT_ID(N'dbo.Provider'))
    CREATE INDEX IX_Provider_Name ON dbo.Provider (Name);
GO

-- Purpose: M:N lookups in BOTH directions, made COVERING via INCLUDE:
-- org -> providers and provider -> orgs resolve without key lookups.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrganizationProvider_OrganizationId' AND object_id = OBJECT_ID(N'dbo.OrganizationProvider'))
    CREATE INDEX IX_OrganizationProvider_OrganizationId ON dbo.OrganizationProvider (OrganizationId) INCLUDE (ProviderId);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrganizationProvider_ProviderId' AND object_id = OBJECT_ID(N'dbo.OrganizationProvider'))
    CREATE INDEX IX_OrganizationProvider_ProviderId ON dbo.OrganizationProvider (ProviderId) INCLUDE (OrganizationId);
GO

-- Purpose: per-entity aggregate maintenance for ChildRecord.
-- COVERING for COUNT/SUM: (MainEntityId) INCLUDE (Amount) - the whole
-- aggregate is answered from the index alone.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ChildRecord_MainEntityId' AND object_id = OBJECT_ID(N'dbo.ChildRecord'))
    CREATE INDEX IX_ChildRecord_MainEntityId ON dbo.ChildRecord (MainEntityId) INCLUDE (Amount);
GO

-- Purpose: same covering pattern for TransactionRecord aggregates.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TransactionRecord_MainEntityId' AND object_id = OBJECT_ID(N'dbo.TransactionRecord'))
    CREATE INDEX IX_TransactionRecord_MainEntityId ON dbo.TransactionRecord (MainEntityId) INCLUDE (Amount);
GO

-- Purpose: FK/indexed lookups of registrations by entity (EXISTS filtering).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MainEntityRegistration_MainEntityId' AND object_id = OBJECT_ID(N'dbo.MainEntityRegistration'))
    CREATE INDEX IX_MainEntityRegistration_MainEntityId ON dbo.MainEntityRegistration (MainEntityId);
GO

-- Purpose: registrations by organization (EXISTS filtering, org reassignment).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MainEntityRegistration_OrganizationId' AND object_id = OBJECT_ID(N'dbo.MainEntityRegistration'))
    CREATE INDEX IX_MainEntityRegistration_OrganizationId ON dbo.MainEntityRegistration (OrganizationId);
GO

-- Purpose: registrations by assigned provider (provider assignment path).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MainEntityRegistration_ProviderId' AND object_id = OBJECT_ID(N'dbo.MainEntityRegistration'))
    CREATE INDEX IX_MainEntityRegistration_ProviderId ON dbo.MainEntityRegistration (ProviderId);
GO

-- Purpose: date-ordered source queries / keyset pagination on date.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MainEntityRegistration_RegistrationDate' AND object_id = OBJECT_ID(N'dbo.MainEntityRegistration'))
    CREATE INDEX IX_MainEntityRegistration_RegistrationDate ON dbo.MainEntityRegistration (RegistrationDate) INCLUDE (Status);
GO

-- Purpose: COMPOSITE filter+sort (Status then RegistrationDate) -
-- a common grid pattern; composite key order matters (equality first).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MainEntityRegistration_Status_RegistrationDate' AND object_id = OBJECT_ID(N'dbo.MainEntityRegistration'))
    CREATE INDEX IX_MainEntityRegistration_Status_RegistrationDate ON dbo.MainEntityRegistration (Status, RegistrationDate);
GO

/* ===================== REGISTRATIONGRID ====================== */

-- Purpose: per-entity grid slices; also used by maintenance lookups
-- (e.g. "all grid rows for this MainEntity" after an entity update).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RegistrationGrid_MainEntityId' AND object_id = OBJECT_ID(N'dbo.RegistrationGrid'))
    CREATE INDEX IX_RegistrationGrid_MainEntityId ON dbo.RegistrationGrid (MainEntityId);
GO

-- Purpose: COVERING index for the most common filtered grid page:
-- filter by OrganizationId, sort by RegistrationDate, select display
-- columns from the index alone (no key lookups into the clustered PK).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RegistrationGrid_OrganizationId_RegistrationDate' AND object_id = OBJECT_ID(N'dbo.RegistrationGrid'))
    CREATE INDEX IX_RegistrationGrid_OrganizationId_RegistrationDate
        ON dbo.RegistrationGrid (OrganizationId, RegistrationDate)
        INCLUDE (MainEntityName, ProviderName, Status, ChildCount, TransactionTotal);
GO

-- Purpose: COMPOSITE status filter + date sort (equality column first,
-- then the sort column) with covering display columns.
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RegistrationGrid_Status_RegistrationDate' AND object_id = OBJECT_ID(N'dbo.RegistrationGrid'))
    CREATE INDEX IX_RegistrationGrid_Status_RegistrationDate
        ON dbo.RegistrationGrid (Status, RegistrationDate)
        INCLUDE (MainEntityName, OrganizationName);
GO

-- Purpose: DEFAULT grid sort (RegistrationDate DESC) with no filters;
-- keyset-pagination friendly (date + RegistrationId tiebreak is the
-- natural keyset pair; PK clustered index covers pure RegistrationId
-- keysets).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RegistrationGrid_RegistrationDate' AND object_id = OBJECT_ID(N'dbo.RegistrationGrid'))
    CREATE INDEX IX_RegistrationGrid_RegistrationDate
        ON dbo.RegistrationGrid (RegistrationDate)
        INCLUDE (Status, MainEntityName);
GO

-- Purpose: PREFIX SEARCH on denormalized display names
-- (LIKE 'term%' seeks; '%term' cannot - see header note).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RegistrationGrid_MainEntityName' AND object_id = OBJECT_ID(N'dbo.RegistrationGrid'))
    CREATE INDEX IX_RegistrationGrid_MainEntityName ON dbo.RegistrationGrid (MainEntityName);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RegistrationGrid_OrganizationName' AND object_id = OBJECT_ID(N'dbo.RegistrationGrid'))
    CREATE INDEX IX_RegistrationGrid_OrganizationName ON dbo.RegistrationGrid (OrganizationName);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RegistrationGrid_ProviderName' AND object_id = OBJECT_ID(N'dbo.RegistrationGrid'))
    CREATE INDEX IX_RegistrationGrid_ProviderName ON dbo.RegistrationGrid (ProviderName);
GO

-- Purpose: PREFIX SEARCH on category name - completes the searchable-column
-- set so the global-search OR (MainEntityName | CategoryName | OrganizationName
-- | ProviderName | Status) is FULLY SEEKABLE. An OR predicate falls back to
-- scans when any branch lacks a usable index: before this index, SQL Server
-- answered a selective search with 13 index scans / 28,460 logical reads
-- (~1.9-2.1 s at 1M rows); with it, an index union answers in 2-18 ms
-- (see docs/performance-results.md, "Global search fix").
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RegistrationGrid_CategoryName' AND object_id = OBJECT_ID(N'dbo.RegistrationGrid'))
    CREATE INDEX IX_RegistrationGrid_CategoryName ON dbo.RegistrationGrid (CategoryName);
GO