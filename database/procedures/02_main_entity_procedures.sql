/* =====================================================================
   HighPerformanceGrid - procedures 02: MainEntity write path
   ---------------------------------------------------------------------
   Same transactional contract as procedures 01 (single transaction,
   XACT_ABORT, rowcount assertions, rollback + rethrow).

   MainEntity changes fan out to EVERY grid row of the entity (name /
   category are denormalized onto all its registrations). The fan-out
   is ONE set-based UPDATE - no cursor, no row-by-row loop, and no
   join-induced row multiplication (the grid already holds exactly one
   row per registration; we update exactly those rows).

   Zero affected grid rows is LEGITIMATE here: an entity may have no
   registrations yet.
   ===================================================================== */

USE HighPerformanceGrid;
GO

CREATE OR ALTER PROCEDURE dbo.usp_MainEntity_Update
    @MainEntityId      BIGINT,
    @Name              NVARCHAR(200),
    @CategoryId        BIGINT,
    @ExternalReference NVARCHAR(100) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @MainEntityId IS NULL OR @MainEntityId < 1 THROW 50201, N'MainEntityId is required.', 1;
    IF @Name IS NULL OR LTRIM(RTRIM(@Name)) = ''   THROW 50202, N'Name is required.', 1;
    IF LEN(@Name) > 200                            THROW 50203, N'Name must not exceed 200 characters.', 1;
    IF @CategoryId IS NULL OR @CategoryId < 1      THROW 50204, N'CategoryId is required.', 1;

    BEGIN TRY
        BEGIN TRAN;

        IF NOT EXISTS (SELECT 1 FROM dbo.MainEntity WHERE MainEntityId = @MainEntityId)
            THROW 50211, N'MainEntity not found.', 1;
        IF NOT EXISTS (SELECT 1 FROM dbo.Category WHERE CategoryId = @CategoryId)
            THROW 50212, N'Category not found.', 1;

        UPDATE dbo.MainEntity
           SET Name              = @Name,
               CategoryId        = @CategoryId,
               ExternalReference = @ExternalReference,
               UpdatedAtUtc      = SYSUTCDATETIME()
         WHERE MainEntityId = @MainEntityId;

        IF @@ROWCOUNT <> 1 THROW 50213, N'MainEntity update affected unexpected rows.', 1;

        /* Fan-out to the read model: ONE set-based statement updates every
           grid row of this entity (uses IX_RegistrationGrid_MainEntityId). */
        UPDATE g
           SET g.MainEntityName = @Name,
               g.CategoryId     = @CategoryId,
               g.CategoryName   = c.Name,
               g.LastUpdatedUtc = SYSUTCDATETIME()
          FROM dbo.RegistrationGrid g
         INNER JOIN dbo.Category c ON c.CategoryId = @CategoryId
         WHERE g.MainEntityId = @MainEntityId;

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO