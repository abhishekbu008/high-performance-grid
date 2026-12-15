/* =====================================================================
   HighPerformanceGrid - procedures 01: registration write path
   ---------------------------------------------------------------------
   Transactional contract for every procedure in this project:
   - validates input BEFORE any write (clear errors, not raw FK noise),
   - runs in ONE explicit transaction (SET XACT_ABORT ON),
   - writes the source table AND RegistrationGrid together,
   - asserts expected @@ROWCOUNT on grid maintenance - any mismatch
     rolls back the ENTIRE unit of work, so the read model can never
     drift from the source inside a committed transaction,
   - CATCH rolls back and rethrows (THROW preserves error identity).

   Transaction rule: each call owns exactly one transaction. Do NOT
   nest these inside an outer transaction (the CATCH rollback would
   roll back the caller's transaction as well).

   Aggregates: ChildCount / TransactionTotal are maintained with
   atomic delta updates (SET x = x + @delta) - never recomputed via
   fan-out joins (see schema/03_join_explosion_demo.sql). The rebuild
   script (seed/02) remains the recovery tool if drift is ever found.

   Note: the provider->organization assignment link (OrganizationProvider)
   is deliberately NOT enforced on provider assignment - the seed data
   does not guarantee every org/provider pair is linked. Enforcing the
   link is a documented extension point (Phase 8+).
   ===================================================================== */

USE HighPerformanceGrid;
GO

CREATE OR ALTER PROCEDURE dbo.usp_MainEntityRegistration_Insert
    @MainEntityId     BIGINT,
    @OrganizationId   BIGINT,
    @ProviderId       BIGINT        = NULL,
    @Status           NVARCHAR(30),
    @RegistrationDate DATETIME2(3),
    @Notes            NVARCHAR(500) = NULL,
    @RegistrationId   BIGINT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @MainEntityId IS NULL OR @MainEntityId < 1     THROW 50001, N'MainEntityId is required.', 1;
    IF @OrganizationId IS NULL OR @OrganizationId < 1 THROW 50002, N'OrganizationId is required.', 1;
    IF @Status IS NULL OR LTRIM(RTRIM(@Status)) = ''  THROW 50003, N'Status is required.', 1;
    IF LEN(@Status) > 30                              THROW 50004, N'Status must not exceed 30 characters.', 1;
    IF @RegistrationDate IS NULL                      THROW 50005, N'RegistrationDate is required.', 1;

    BEGIN TRY
        BEGIN TRAN;

        IF NOT EXISTS (SELECT 1 FROM dbo.MainEntity   WHERE MainEntityId   = @MainEntityId)   THROW 50101, N'MainEntity not found.', 1;
        IF NOT EXISTS (SELECT 1 FROM dbo.Organization WHERE OrganizationId = @OrganizationId) THROW 50102, N'Organization not found.', 1;
        IF @ProviderId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.Provider WHERE ProviderId = @ProviderId)
            THROW 50103, N'Provider not found.', 1;

        INSERT INTO dbo.MainEntityRegistration
            (MainEntityId, OrganizationId, ProviderId, Status, RegistrationDate, Notes)
        VALUES
            (@MainEntityId, @OrganizationId, @ProviderId, @Status, @RegistrationDate, @Notes);

        SET @RegistrationId = SCOPE_IDENTITY();

        /* Read-model maintenance IN THE SAME TRANSACTION. Names come from
           the referenced rows; aggregates from independent scalar subqueries
           (COUNT / SUM filtered by MainEntityId - never a fan-out join). */
        INSERT INTO dbo.RegistrationGrid
            (RegistrationId, MainEntityId, OrganizationId, ProviderId, CategoryId,
             MainEntityName, CategoryName, OrganizationName, ProviderName,
             Status, RegistrationDate, ChildCount, TransactionTotal, LastUpdatedUtc)
        SELECT
            @RegistrationId,
            me.MainEntityId,
            o.OrganizationId,
            @ProviderId,
            me.CategoryId,
            me.Name,
            c.Name,
            o.Name,
            p.Name,
            @Status,
            @RegistrationDate,
            (SELECT COUNT(*) FROM dbo.ChildRecord cr WHERE cr.MainEntityId = me.MainEntityId),
            ISNULL((SELECT SUM(t.Amount) FROM dbo.TransactionRecord t WHERE t.MainEntityId = me.MainEntityId), 0),
            SYSUTCDATETIME()
        FROM dbo.MainEntity me
        INNER JOIN dbo.Category c     ON c.CategoryId     = me.CategoryId
        INNER JOIN dbo.Organization o ON o.OrganizationId = @OrganizationId
        LEFT  JOIN dbo.Provider p     ON p.ProviderId     = @ProviderId
        WHERE me.MainEntityId = @MainEntityId;

        IF @@ROWCOUNT <> 1 THROW 50104, N'Grid maintenance failed: expected exactly 1 row.', 1;

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_MainEntityRegistration_Update
    @RegistrationId   BIGINT,
    @Status           NVARCHAR(30),
    @RegistrationDate DATETIME2(3),
    @Notes            NVARCHAR(500) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @RegistrationId IS NULL OR @RegistrationId < 1 THROW 50011, N'RegistrationId is required.', 1;
    IF @Status IS NULL OR LTRIM(RTRIM(@Status)) = ''  THROW 50012, N'Status is required.', 1;
    IF LEN(@Status) > 30                              THROW 50013, N'Status must not exceed 30 characters.', 1;
    IF @RegistrationDate IS NULL                      THROW 50014, N'RegistrationDate is required.', 1;

    BEGIN TRY
        BEGIN TRAN;

        UPDATE dbo.MainEntityRegistration
           SET Status           = @Status,
               RegistrationDate = @RegistrationDate,
               Notes            = @Notes,
               UpdatedAtUtc     = SYSUTCDATETIME()
         WHERE RegistrationId = @RegistrationId;

        IF @@ROWCOUNT <> 1 THROW 50111, N'Registration not found.', 1;

        UPDATE dbo.RegistrationGrid
           SET Status           = @Status,
               RegistrationDate = @RegistrationDate,
               LastUpdatedUtc   = SYSUTCDATETIME()
         WHERE RegistrationId = @RegistrationId;

        IF @@ROWCOUNT <> 1 THROW 50112, N'Grid row missing - read model inconsistent; source update rolled back.', 1;

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_MainEntityRegistration_ReassignOrganization
    @RegistrationId BIGINT,
    @OrganizationId BIGINT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @RegistrationId IS NULL OR @RegistrationId < 1 THROW 50021, N'RegistrationId is required.', 1;
    IF @OrganizationId IS NULL OR @OrganizationId < 1 THROW 50022, N'OrganizationId is required.', 1;

    BEGIN TRY
        BEGIN TRAN;

        IF NOT EXISTS (SELECT 1 FROM dbo.Organization WHERE OrganizationId = @OrganizationId)
            THROW 50122, N'Organization not found.', 1;

        UPDATE dbo.MainEntityRegistration
           SET OrganizationId = @OrganizationId,
               UpdatedAtUtc   = SYSUTCDATETIME()
         WHERE RegistrationId = @RegistrationId;

        IF @@ROWCOUNT <> 1 THROW 50121, N'Registration not found.', 1;

        UPDATE g
           SET g.OrganizationId   = @OrganizationId,
               g.OrganizationName = o.Name,
               g.LastUpdatedUtc   = SYSUTCDATETIME()
          FROM dbo.RegistrationGrid g
         INNER JOIN dbo.Organization o ON o.OrganizationId = @OrganizationId
         WHERE g.RegistrationId = @RegistrationId;

        IF @@ROWCOUNT <> 1 THROW 50123, N'Grid row missing - read model inconsistent; source update rolled back.', 1;

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_MainEntityRegistration_AssignProvider
    @RegistrationId BIGINT,
    @ProviderId     BIGINT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @RegistrationId IS NULL OR @RegistrationId < 1 THROW 50031, N'RegistrationId is required.', 1;
    IF @ProviderId IS NULL OR @ProviderId < 1         THROW 50032, N'ProviderId is required.', 1;

    BEGIN TRY
        BEGIN TRAN;

        IF NOT EXISTS (SELECT 1 FROM dbo.Provider WHERE ProviderId = @ProviderId)
            THROW 50132, N'Provider not found.', 1;

        UPDATE dbo.MainEntityRegistration
           SET ProviderId   = @ProviderId,
               UpdatedAtUtc = SYSUTCDATETIME()
         WHERE RegistrationId = @RegistrationId;

        IF @@ROWCOUNT <> 1 THROW 50131, N'Registration not found.', 1;

        UPDATE g
           SET g.ProviderId     = @ProviderId,
               g.ProviderName   = p.Name,
               g.LastUpdatedUtc = SYSUTCDATETIME()
          FROM dbo.RegistrationGrid g
         INNER JOIN dbo.Provider p ON p.ProviderId = @ProviderId
         WHERE g.RegistrationId = @RegistrationId;

        IF @@ROWCOUNT <> 1 THROW 50133, N'Grid row missing - read model inconsistent; source update rolled back.', 1;

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_MainEntityRegistration_UnassignProvider
    @RegistrationId BIGINT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @RegistrationId IS NULL OR @RegistrationId < 1 THROW 50041, N'RegistrationId is required.', 1;

    BEGIN TRY
        BEGIN TRAN;

        UPDATE dbo.MainEntityRegistration
           SET ProviderId   = NULL,
               UpdatedAtUtc = SYSUTCDATETIME()
         WHERE RegistrationId = @RegistrationId;

        IF @@ROWCOUNT <> 1 THROW 50141, N'Registration not found.', 1;

        UPDATE dbo.RegistrationGrid
           SET ProviderId     = NULL,
               ProviderName   = NULL,
               LastUpdatedUtc = SYSUTCDATETIME()
         WHERE RegistrationId = @RegistrationId;

        IF @@ROWCOUNT <> 1 THROW 50142, N'Grid row missing - read model inconsistent; source update rolled back.', 1;

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO