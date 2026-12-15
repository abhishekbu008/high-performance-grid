/* =====================================================================
   HighPerformanceGrid - procedures 03: ChildRecord / TransactionRecord
   write paths (aggregate delta maintenance)
   ---------------------------------------------------------------------
   Same transactional contract as procedures 01/02.

   The grid aggregates are maintained with ATOMIC DELTA updates inside
   the same transaction as the source write:
     - ChildRecord insert/delete  -> ChildCount +/- 1 on every grid row
       of the entity (0 rows affected is legitimate).
     - TransactionRecord insert   -> TransactionTotal += @Amount
     - TransactionRecord update   -> TransactionTotal += (@New - @Old)
     - TransactionRecord delete   -> TransactionTotal -= @Old

   ChildRecord_Update intentionally does NOT touch the grid: the child
   aggregate is a COUNT of rows; changing amounts/attributes leaves it
   unchanged (entity reassignment is deliberately unsupported).

   Concurrency note: delta maintenance reads the old value before the
   update; under heavy concurrent edits of the SAME entity the read can
   race. Phase 9 benchmarks this scenario; the rebuild script (seed/02)
   is the recovery tool if drift is ever detected.
   ===================================================================== */

USE HighPerformanceGrid;
GO

CREATE OR ALTER PROCEDURE dbo.usp_ChildRecord_Insert
    @MainEntityId   BIGINT,
    @ChildType      NVARCHAR(50)  = NULL,
    @Description    NVARCHAR(300) = NULL,
    @Amount         DECIMAL(18,2) = NULL,
    @RecordedAtUtc  DATETIME2(3)  = NULL,
    @ChildRecordId  BIGINT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @MainEntityId IS NULL OR @MainEntityId < 1 THROW 50221, N'MainEntityId is required.', 1;

    BEGIN TRY
        BEGIN TRAN;

        IF NOT EXISTS (SELECT 1 FROM dbo.MainEntity WHERE MainEntityId = @MainEntityId)
            THROW 50222, N'MainEntity not found.', 1;

        INSERT INTO dbo.ChildRecord
            (MainEntityId, ChildType, Description, Amount, RecordedAtUtc)
        VALUES
            (@MainEntityId, @ChildType, @Description, ISNULL(@Amount, 0), ISNULL(@RecordedAtUtc, SYSUTCDATETIME()));

        SET @ChildRecordId = SCOPE_IDENTITY();

        /* Atomic delta on ChildCount for every grid row of the entity. */
        UPDATE dbo.RegistrationGrid
           SET ChildCount     = ChildCount + 1,
               LastUpdatedUtc = SYSUTCDATETIME()
         WHERE MainEntityId = @MainEntityId;

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_ChildRecord_Update
    @ChildRecordId BIGINT,
    @ChildType     NVARCHAR(50)  = NULL,
    @Description   NVARCHAR(300) = NULL,
    @Amount        DECIMAL(18,2) = NULL,
    @RecordedAtUtc DATETIME2(3)  = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ChildRecordId IS NULL OR @ChildRecordId < 1 THROW 50231, N'ChildRecordId is required.', 1;

    BEGIN TRY
        BEGIN TRAN;

        UPDATE dbo.ChildRecord
           SET ChildType     = @ChildType,
               Description   = @Description,
               Amount        = ISNULL(@Amount, Amount),
               RecordedAtUtc = ISNULL(@RecordedAtUtc, RecordedAtUtc),
               UpdatedAtUtc  = SYSUTCDATETIME()
         WHERE ChildRecordId = @ChildRecordId;

        IF @@ROWCOUNT <> 1 THROW 50232, N'ChildRecord not found.', 1;

        /* No grid maintenance: ChildCount counts ROWS; amount/attribute
           changes do not alter the aggregate. */

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_ChildRecord_Delete
    @ChildRecordId BIGINT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ChildRecordId IS NULL OR @ChildRecordId < 1 THROW 50241, N'ChildRecordId is required.', 1;

    DECLARE @MainEntityId BIGINT;

    BEGIN TRY
        BEGIN TRAN;

        SELECT @MainEntityId = MainEntityId
          FROM dbo.ChildRecord
         WHERE ChildRecordId = @ChildRecordId;

        IF @MainEntityId IS NULL THROW 50242, N'ChildRecord not found.', 1;

        DELETE FROM dbo.ChildRecord
         WHERE ChildRecordId = @ChildRecordId;

        /* Atomic delta; the CASE floor keeps ChildCount non-negative even
           if drift were ever detected (the rebuild script heals it). */
        UPDATE dbo.RegistrationGrid
           SET ChildCount     = CASE WHEN ChildCount > 0 THEN ChildCount - 1 ELSE 0 END,
               LastUpdatedUtc = SYSUTCDATETIME()
         WHERE MainEntityId = @MainEntityId;

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_TransactionRecord_Insert
    @MainEntityId        BIGINT,
    @TransactionType     NVARCHAR(50),
    @Amount              DECIMAL(18,2),
    @TransactionDate     DATETIME2(3),
    @Reference           NVARCHAR(50) = NULL,
    @TransactionRecordId BIGINT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @MainEntityId IS NULL OR @MainEntityId < 1               THROW 50251, N'MainEntityId is required.', 1;
    IF @TransactionType IS NULL OR LTRIM(RTRIM(@TransactionType)) = '' THROW 50252, N'TransactionType is required.', 1;
    IF LEN(@TransactionType) > 50                               THROW 50253, N'TransactionType must not exceed 50 characters.', 1;
    IF @Amount IS NULL                                          THROW 50254, N'Amount is required.', 1;
    IF @TransactionDate IS NULL                                 THROW 50255, N'TransactionDate is required.', 1;

    BEGIN TRY
        BEGIN TRAN;

        IF NOT EXISTS (SELECT 1 FROM dbo.MainEntity WHERE MainEntityId = @MainEntityId)
            THROW 50256, N'MainEntity not found.', 1;

        INSERT INTO dbo.TransactionRecord
            (MainEntityId, TransactionType, Amount, TransactionDate, Reference)
        VALUES
            (@MainEntityId, @TransactionType, @Amount, @TransactionDate, @Reference);

        SET @TransactionRecordId = SCOPE_IDENTITY();

        /* Atomic delta on TransactionTotal for every grid row of the entity. */
        UPDATE dbo.RegistrationGrid
           SET TransactionTotal = TransactionTotal + @Amount,
               LastUpdatedUtc   = SYSUTCDATETIME()
         WHERE MainEntityId = @MainEntityId;

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_TransactionRecord_Update
    @TransactionRecordId BIGINT,
    @TransactionType     NVARCHAR(50),
    @Amount              DECIMAL(18,2),
    @TransactionDate     DATETIME2(3),
    @Reference           NVARCHAR(50) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TransactionRecordId IS NULL OR @TransactionRecordId < 1 THROW 50261, N'TransactionRecordId is required.', 1;
    IF @TransactionType IS NULL OR LTRIM(RTRIM(@TransactionType)) = '' THROW 50262, N'TransactionType is required.', 1;
    IF LEN(@TransactionType) > 50                               THROW 50263, N'TransactionType must not exceed 50 characters.', 1;
    IF @Amount IS NULL                                          THROW 50264, N'Amount is required.', 1;
    IF @TransactionDate IS NULL                                 THROW 50265, N'TransactionDate is required.', 1;

    DECLARE @OldMainEntityId BIGINT;
    DECLARE @OldAmount       DECIMAL(18,2);

    BEGIN TRY
        BEGIN TRAN;

        SELECT @OldMainEntityId = MainEntityId,
               @OldAmount       = Amount
          FROM dbo.TransactionRecord
         WHERE TransactionRecordId = @TransactionRecordId;

        IF @OldMainEntityId IS NULL THROW 50266, N'TransactionRecord not found.', 1;

        UPDATE dbo.TransactionRecord
           SET TransactionType = @TransactionType,
               Amount          = @Amount,
               TransactionDate = @TransactionDate,
               Reference       = @Reference,
               UpdatedAtUtc    = SYSUTCDATETIME()
         WHERE TransactionRecordId = @TransactionRecordId;

        /* Delta keeps the grid aggregate exact without recomputation.
           Concurrency caveat (see file header): the old-value read can
           race under heavy concurrent edits of the same entity. */
        UPDATE dbo.RegistrationGrid
           SET TransactionTotal = TransactionTotal + (@Amount - @OldAmount),
               LastUpdatedUtc   = SYSUTCDATETIME()
         WHERE MainEntityId = @OldMainEntityId;

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_TransactionRecord_Delete
    @TransactionRecordId BIGINT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @TransactionRecordId IS NULL OR @TransactionRecordId < 1 THROW 50271, N'TransactionRecordId is required.', 1;

    DECLARE @OldMainEntityId BIGINT;
    DECLARE @OldAmount       DECIMAL(18,2);

    BEGIN TRY
        BEGIN TRAN;

        SELECT @OldMainEntityId = MainEntityId,
               @OldAmount       = Amount
          FROM dbo.TransactionRecord
         WHERE TransactionRecordId = @TransactionRecordId;

        IF @OldMainEntityId IS NULL THROW 50272, N'TransactionRecord not found.', 1;

        DELETE FROM dbo.TransactionRecord
         WHERE TransactionRecordId = @TransactionRecordId;

        UPDATE dbo.RegistrationGrid
           SET TransactionTotal = TransactionTotal - @OldAmount,
               LastUpdatedUtc   = SYSUTCDATETIME()
         WHERE MainEntityId = @OldMainEntityId;

        COMMIT TRAN;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK TRAN;
        THROW;
    END CATCH
END
GO