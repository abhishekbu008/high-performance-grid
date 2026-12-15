/* =====================================================================
   HighPerformanceGrid - 01: create database + enable RCSI
   ---------------------------------------------------------------------
   RCSI (READ_COMMITTED_SNAPSHOT) gives readers a snapshot version from
   tempdb instead of blocking behind writers (and vice versa). This is
   essential for the grid POC: heavy read traffic on RegistrationGrid
   must not block transactional read-model maintenance writes, and we
   explicitly do NOT use NOLOCK (dirty reads) anywhere.
   Trade-off documented in docs/read-model-maintenance.md.
   ===================================================================== */

IF DB_ID(N'HighPerformanceGrid') IS NULL
BEGIN
    CREATE DATABASE HighPerformanceGrid;
END
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.databases
    WHERE name = N'HighPerformanceGrid'
      AND is_read_committed_snapshot_on = 1
)
BEGIN
    -- Requires exclusive access briefly; safe on a fresh dev database.
    ALTER DATABASE HighPerformanceGrid SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    ALTER DATABASE HighPerformanceGrid SET READ_COMMITTED_SNAPSHOT ON;
    ALTER DATABASE HighPerformanceGrid SET MULTI_USER;
END
GO

SELECT name              AS database_name,
       state_desc,
       is_read_committed_snapshot_on AS rcsi_enabled
FROM sys.databases
WHERE name = N'HighPerformanceGrid';
GO