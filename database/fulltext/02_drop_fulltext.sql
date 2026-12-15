/* =====================================================================
   HighPerformanceGrid - remove the optional full-text search objects.
   Reverse of 01_create_fulltext.sql. Safe to run when nothing exists.
   ===================================================================== */

USE HighPerformanceGrid;
GO

IF EXISTS (SELECT 1 FROM sys.fulltext_indexes WHERE object_id = OBJECT_ID(N'dbo.RegistrationGrid'))
    DROP FULLTEXT INDEX ON dbo.RegistrationGrid;
GO

IF EXISTS (SELECT 1 FROM sys.fulltext_catalogs WHERE name = N'HpgGridCatalog')
    DROP FULLTEXT CATALOG HpgGridCatalog;
GO