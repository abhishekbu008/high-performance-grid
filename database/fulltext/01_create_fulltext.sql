/* =====================================================================
   HighPerformanceGrid - OPTIONAL full-text search
   ---------------------------------------------------------------------
   NOT applied by apply-all.ps1. Full-Text Search requires the FT engine,
   which ships only with SQL Server on Windows (and Azure SQL Database).
   Verified 2026-12-15: on the Linux/container SQL Server used by this repo
   (16.0.4335.5), CREATE FULLTEXT CATALOG succeeds but CREATE FULLTEXT
   INDEX fails with "Full-Text Search is not installed, or a full-text
   component cannot be loaded."

   On a FT-capable server this enables CONTAINS-based search over the five
   searchable columns (word-based; prefix via 'term*', phrases via quotes),
   which scales better than the OR-of-LIKE path for very common terms and
   enables substring-style search at word boundaries. The API query path
   (GridSqlBuilder) must be switched to CONTAINS to use it - see
   docs/full-text-search.md for the porting guide and semantics notes.
   ===================================================================== */

USE HighPerformanceGrid;
GO

IF NOT EXISTS (SELECT 1 FROM sys.fulltext_catalogs WHERE name = N'HpgGridCatalog')
    CREATE FULLTEXT CATALOG HpgGridCatalog;
GO

-- KEY INDEX: the clustered PK (unique, non-nullable) - required by FT.
-- CHANGE_TRACKING AUTO: the index follows DML (incremental populates);
-- the grid is batch-maintained, so the write overhead is acceptable.
IF NOT EXISTS (SELECT 1 FROM sys.fulltext_indexes WHERE object_id = OBJECT_ID(N'dbo.RegistrationGrid'))
    CREATE FULLTEXT INDEX ON dbo.RegistrationGrid
        (MainEntityName, CategoryName, OrganizationName, ProviderName, Status)
        KEY INDEX PK_RegistrationGrid
        ON HpgGridCatalog
        WITH CHANGE_TRACKING AUTO;
GO

-- The initial population of ~1M rows runs as a background crawl. Wait until
-- CONTAINS returns stable counts before pointing the API at CONTAINS queries.