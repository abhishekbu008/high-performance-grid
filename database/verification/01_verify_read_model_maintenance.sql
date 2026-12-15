/* =====================================================================
   HighPerformanceGrid - verification 01: transactional read-model
   maintenance. Exercises every Phase 4 stored procedure against the
   live database using a DEDICATED test MainEntity (name prefix
   'ZZ-ProcedureVeri-'), asserts grid invariants after each step
   (1:1 rows, denormalized names, aggregate deltas, rollback on
   failure), then removes ALL test data. Safe to re-run (pre-clean +
   post-clean). Any assertion failure THROWs (sqlcmd -b => exit 1).
   ===================================================================== */

USE HighPerformanceGrid;
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @CategoryId    BIGINT, @CategoryId2 BIGINT, @CategoryName2 NVARCHAR(100),
        @OrgId1 BIGINT, @OrgId2 BIGINT, @OrgName2 NVARCHAR(200),
        @ProviderId BIGINT, @ProviderName NVARCHAR(200),
        @EntityId BIGINT, @RegId1 BIGINT, @RegId2 BIGINT, @RegId3 BIGINT,
        @ChildId1 BIGINT, @ChildId2 BIGINT,
        @TxId1 BIGINT, @TxId2 BIGINT,
        @RegCountBefore BIGINT,
        @Failures INT = 0;

/* Defensive pre-clean: remove leftovers from any previous failed run. */
DELETE FROM dbo.RegistrationGrid       WHERE MainEntityId IN (SELECT MainEntityId FROM dbo.MainEntity WHERE Name LIKE N'ZZ-ProcedureVeri-%');
DELETE FROM dbo.ChildRecord            WHERE MainEntityId IN (SELECT MainEntityId FROM dbo.MainEntity WHERE Name LIKE N'ZZ-ProcedureVeri-%');
DELETE FROM dbo.TransactionRecord      WHERE MainEntityId IN (SELECT MainEntityId FROM dbo.MainEntity WHERE Name LIKE N'ZZ-ProcedureVeri-%');
DELETE FROM dbo.MainEntityRegistration WHERE MainEntityId IN (SELECT MainEntityId FROM dbo.MainEntity WHERE Name LIKE N'ZZ-ProcedureVeri-%');
DELETE FROM dbo.MainEntity             WHERE Name LIKE N'ZZ-ProcedureVeri-%';

SELECT @CategoryId   = MIN(CategoryId)     FROM dbo.Category;
SELECT @CategoryId2  = MIN(CategoryId)     FROM dbo.Category WHERE CategoryId > @CategoryId;
SELECT @CategoryName2 = Name               FROM dbo.Category WHERE CategoryId = @CategoryId2;
SELECT @OrgId1       = MIN(OrganizationId) FROM dbo.Organization;
SELECT @OrgId2       = MIN(OrganizationId) FROM dbo.Organization WHERE OrganizationId > @OrgId1;
SELECT @OrgName2     = Name                FROM dbo.Organization WHERE OrganizationId = @OrgId2;
SELECT @ProviderId   = MIN(ProviderId)     FROM dbo.Provider;
SELECT @ProviderName = Name                FROM dbo.Provider WHERE ProviderId = @ProviderId;

IF @CategoryId2 IS NULL OR @OrgId2 IS NULL OR @ProviderId IS NULL
BEGIN
    PRINT N'Verification requires seed data (>=2 categories, >=2 organizations, >=1 provider).';
    THROW 50401, N'Verification prerequisites missing.', 1;
END

BEGIN TRY
    /* ---- Setup --------------------------------------------------------- */
    INSERT INTO dbo.MainEntity (Name, CategoryId, ExternalReference)
    VALUES (N'ZZ-ProcedureVeri-Entity', @CategoryId, N'VERIFY-1');
    SET @EntityId = SCOPE_IDENTITY();

    /* ---- Step 1: registration insert -> grid row appears (1:1) -------- */
    EXEC dbo.usp_MainEntityRegistration_Insert
        @MainEntityId = @EntityId, @OrganizationId = @OrgId1,
        @Status = N'Active', @RegistrationDate = '2026-01-15',
        @RegistrationId = @RegId1 OUTPUT;

    EXEC dbo.usp_MainEntityRegistration_Insert
        @MainEntityId = @EntityId, @OrganizationId = @OrgId1, @ProviderId = @ProviderId,
        @Status = N'Pending', @RegistrationDate = '2026-01-20', @Notes = N'with provider',
        @RegistrationId = @RegId2 OUTPUT;

    IF NOT EXISTS (SELECT 1 FROM dbo.RegistrationGrid
                    WHERE RegistrationId = @RegId1 AND MainEntityId = @EntityId
                      AND Status = N'Active' AND RegistrationDate = '2026-01-15'
                      AND ProviderId IS NULL AND ProviderName IS NULL
                      AND ChildCount = 0 AND TransactionTotal = 0
                      AND OrganizationId = @OrgId1)
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 1 - grid row for Reg1 incorrect after insert'; END

    IF NOT EXISTS (SELECT 1 FROM dbo.RegistrationGrid
                    WHERE RegistrationId = @RegId2 AND ProviderId = @ProviderId
                      AND ProviderName = @ProviderName AND Status = N'Pending')
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 1 - grid row for Reg2 (provider) incorrect'; END

    /* ---- Step 2: registration update -> status/date maintained -------- */
    EXEC dbo.usp_MainEntityRegistration_Update
        @RegistrationId = @RegId1, @Status = N'Cancelled',
        @RegistrationDate = '2026-01-16', @Notes = N'updated via procedure';

    IF NOT EXISTS (SELECT 1 FROM dbo.RegistrationGrid
                    WHERE RegistrationId = @RegId1 AND Status = N'Cancelled'
                      AND RegistrationDate = '2026-01-16')
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 2 - status/date not maintained on grid'; END

    /* ---- Step 3: organization reassignment -> org id/name maintained -- */
    EXEC dbo.usp_MainEntityRegistration_ReassignOrganization
        @RegistrationId = @RegId1, @OrganizationId = @OrgId2;

    IF NOT EXISTS (SELECT 1 FROM dbo.RegistrationGrid
                    WHERE RegistrationId = @RegId1 AND OrganizationId = @OrgId2
                      AND OrganizationName = @OrgName2)
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 3 - organization not maintained on grid'; END

    /* ---- Step 4: provider assign then unassign ------------------------- */
    EXEC dbo.usp_MainEntityRegistration_AssignProvider
        @RegistrationId = @RegId1, @ProviderId = @ProviderId;

    IF NOT EXISTS (SELECT 1 FROM dbo.RegistrationGrid
                    WHERE RegistrationId = @RegId1 AND ProviderId = @ProviderId
                      AND ProviderName = @ProviderName)
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 4 - provider assign not maintained on grid'; END

    EXEC dbo.usp_MainEntityRegistration_UnassignProvider @RegistrationId = @RegId1;

    IF NOT EXISTS (SELECT 1 FROM dbo.RegistrationGrid
                    WHERE RegistrationId = @RegId1 AND ProviderId IS NULL AND ProviderName IS NULL)
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 4 - provider unassign not maintained on grid'; END

    /* ---- Step 5: MainEntity rename + category change -> fan-out ------- */
    EXEC dbo.usp_MainEntity_Update
        @MainEntityId = @EntityId,
        @Name = N'ZZ-ProcedureVeri-Entity-Renamed',
        @CategoryId = @CategoryId2,
        @ExternalReference = N'VERIFY-2';

    IF (SELECT COUNT(*) FROM dbo.RegistrationGrid
         WHERE MainEntityId = @EntityId
           AND MainEntityName = N'ZZ-ProcedureVeri-Entity-Renamed'
           AND CategoryId = @CategoryId2
           AND CategoryName = @CategoryName2) <> 2
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 5 - MainEntity fan-out incorrect'; END

    /* ---- Step 6: child insert x2 -> ChildCount = 2 on ALL rows -------- */
    EXEC dbo.usp_ChildRecord_Insert @MainEntityId = @EntityId, @ChildType = N'TypeA', @Amount = 10.00, @ChildRecordId = @ChildId1 OUTPUT;
    EXEC dbo.usp_ChildRecord_Insert @MainEntityId = @EntityId, @ChildType = N'TypeB', @Amount = 20.00, @ChildRecordId = @ChildId2 OUTPUT;

    IF (SELECT COUNT(*) FROM dbo.RegistrationGrid WHERE MainEntityId = @EntityId AND ChildCount = 2) <> 2
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 6 - ChildCount delta fan-out incorrect'; END

    /* ---- Step 7: child update -> ChildCount unchanged (count of rows) - */
    EXEC dbo.usp_ChildRecord_Update @ChildRecordId = @ChildId1, @ChildType = N'TypeA2', @Amount = 99.00;

    IF (SELECT COUNT(*) FROM dbo.RegistrationGrid WHERE MainEntityId = @EntityId AND ChildCount = 2) <> 2
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 7 - ChildCount must be unchanged after child update'; END

    /* ---- Step 8: child delete -> ChildCount = 1 ------------------------- */
    EXEC dbo.usp_ChildRecord_Delete @ChildRecordId = @ChildId2;

    IF (SELECT COUNT(*) FROM dbo.RegistrationGrid WHERE MainEntityId = @EntityId AND ChildCount = 1) <> 2
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 8 - ChildCount decrement fan-out incorrect'; END

    /* ---- Step 9: transaction inserts -> TransactionTotal = sum -------- */
    EXEC dbo.usp_TransactionRecord_Insert @MainEntityId = @EntityId, @TransactionType = N'Payment', @Amount = 250.50, @TransactionDate = '2026-02-01', @TransactionRecordId = @TxId1 OUTPUT;
    EXEC dbo.usp_TransactionRecord_Insert @MainEntityId = @EntityId, @TransactionType = N'Fee', @Amount = 100.25, @TransactionDate = '2026-02-02', @TransactionRecordId = @TxId2 OUTPUT;

    IF (SELECT COUNT(*) FROM dbo.RegistrationGrid WHERE MainEntityId = @EntityId AND TransactionTotal = 350.75) <> 2
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 9 - TransactionTotal delta fan-out incorrect'; END

    /* ---- Step 10: transaction update -> delta (new - old) -------------- */
    EXEC dbo.usp_TransactionRecord_Update @TransactionRecordId = @TxId1, @TransactionType = N'Payment', @Amount = 300.00, @TransactionDate = '2026-02-01';

    IF (SELECT COUNT(*) FROM dbo.RegistrationGrid WHERE MainEntityId = @EntityId AND TransactionTotal = 400.25) <> 2
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 10 - TransactionTotal delta on update incorrect'; END

    /* ---- Step 11: transaction delete -> total decreases ---------------- */
    EXEC dbo.usp_TransactionRecord_Delete @TransactionRecordId = @TxId2;

    IF (SELECT COUNT(*) FROM dbo.RegistrationGrid WHERE MainEntityId = @EntityId AND TransactionTotal = 300.00) <> 2
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 11 - TransactionTotal delta on delete incorrect'; END

    /* ---- Step 12: rollback behaviour (invalid insert writes nothing) --- */
    SET @RegCountBefore = (SELECT COUNT(*) FROM dbo.MainEntityRegistration WHERE MainEntityId = @EntityId);

    BEGIN TRY
        EXEC dbo.usp_MainEntityRegistration_Insert
            @MainEntityId = @EntityId, @OrganizationId = 999999999,
            @Status = N'Active', @RegistrationDate = '2026-03-01',
            @RegistrationId = @RegId3 OUTPUT;
        SET @Failures += 1; PRINT N'FAIL: step 12 - invalid insert did not throw';
    END TRY
    BEGIN CATCH
        PRINT N'OK: step 12 - invalid insert threw as expected: ' + ERROR_MESSAGE();
    END CATCH

    IF (SELECT COUNT(*) FROM dbo.MainEntityRegistration WHERE MainEntityId = @EntityId) <> @RegCountBefore
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 12 - registration row leaked after failure'; END
    IF (SELECT COUNT(*) FROM dbo.RegistrationGrid WHERE MainEntityId = @EntityId) <> @RegCountBefore
    BEGIN SET @Failures += 1; PRINT N'FAIL: step 12 - grid row leaked after failure'; END

    /* ---- Step 13: final invariants -------------------------------------- */
    IF (SELECT COUNT(*) FROM dbo.RegistrationGrid) <> (SELECT COUNT(*) FROM dbo.MainEntityRegistration)
    BEGIN SET @Failures += 1; PRINT N'FAIL: final - global grid rows != registration rows'; END

    /* Drift check scoped to the test entity (cheap on large datasets). */
    IF EXISTS (SELECT 1 FROM dbo.RegistrationGrid g
                WHERE g.MainEntityId = @EntityId
                  AND (g.ChildCount <> (SELECT COUNT(*) FROM dbo.ChildRecord c WHERE c.MainEntityId = g.MainEntityId)
                    OR g.TransactionTotal <> ISNULL((SELECT SUM(t.Amount) FROM dbo.TransactionRecord t WHERE t.MainEntityId = g.MainEntityId), 0)))
    BEGIN SET @Failures += 1; PRINT N'FAIL: final - aggregate drift on test entity'; END

    /* ---- Cleanup: remove ALL test data (FK-safe order) ------------------ */
    DELETE FROM dbo.RegistrationGrid       WHERE MainEntityId = @EntityId;
    DELETE FROM dbo.ChildRecord            WHERE MainEntityId = @EntityId;
    DELETE FROM dbo.TransactionRecord      WHERE MainEntityId = @EntityId;
    DELETE FROM dbo.MainEntityRegistration WHERE MainEntityId = @EntityId;
    DELETE FROM dbo.MainEntity             WHERE MainEntityId = @EntityId;

    IF @Failures > 0
    BEGIN
        PRINT N'VERIFICATION FAILED: ' + CAST(@Failures AS NVARCHAR(10)) + N' assertion(s) failed.';
        THROW 50400, N'Read-model maintenance verification failed.', 1;
    END

    PRINT N'ALL READ-MODEL MAINTENANCE VERIFICATIONS PASSED.';
END TRY
BEGIN CATCH
    PRINT N'VERIFICATION SCRIPT ERROR: ' + ERROR_MESSAGE();
    THROW;
END CATCH
GO