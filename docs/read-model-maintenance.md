# Read-model maintenance

The `RegistrationGrid` read model is maintained **only** by stored procedures
(`database/procedures/01–03`), never from application code. Every procedure
follows the same template:

```
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
        <validate inputs>            -- THROW 500xx for bad arguments
        <check FK existence>         -- THROW 501xx/502xx for missing references
        <update source table>
        IF @@ROWCOUNT <> 1 THROW ... -- rowcount assertion
        <update RegistrationGrid>
        IF @@ROWCOUNT <> 1 THROW ... -- grid-row assertion (rolls back source!)
    COMMIT;
END TRY
BEGIN CATCH
    ROLLBACK;
    THROW;                           -- preserves error identity for the API
END CATCH
```

The grid-row assertion is the invariant that matters: if the read model is
missing a row, the **source update is rolled back** — a write can never
succeed while leaving the grid inconsistent.

## Procedures and error codes

### Registration writes (`01_registration_procedures.sql`)

| Procedure | Grid columns maintained | Argument codes | Domain codes |
|---|---|---|---|
| `usp_MainEntityRegistration_Insert` | Inserts the full grid row | 50001–50005 | 50101–50104 |
| `usp_MainEntityRegistration_Update` | `Status`, `RegistrationDate`, `LastUpdatedUtc` | 50011–50014 | 50111–50112 |
| `usp_MainEntityRegistration_ReassignOrganization` | `OrganizationId`, `OrganizationName` | 50021–50022 | 50121–50123 |
| `usp_MainEntityRegistration_AssignProvider` | `ProviderId`, `ProviderName` | 50031–50032 | 50131–50133 |
| `usp_MainEntityRegistration_UnassignProvider` | `ProviderId = NULL`, `ProviderName = NULL` | 50041 | 50141–50142 |

### Entity / child / transaction writes (`02`, `03`)

| Procedure | Maintains | Codes |
|---|---|---|
| `usp_MainEntity_Update` | `MainEntityName`, `CategoryId`/`CategoryName` on **all** grid rows of the entity (fan-out update) | 50201–50204, 50211–50213 |
| `usp_ChildRecord_Insert/Update/Delete` | `ChildCount` (delta) and `TransactionTotal`-independent counters | 50221–50222, 50231–50232, 50241–50242 |
| `usp_TransactionRecord_Insert/Update/Delete` | `TransactionTotal` (delta; update takes `@OldMainEntityId` for cross-entity moves) | 50251–50272 |

Aggregate maintenance is **delta-based**: insert adds `Amount`, update swaps
old/new, delete subtracts — no recomputation of the entity's whole history.
Covering indexes (`IX_ChildRecord_MainEntityId INCLUDE Amount`, same for
transactions) make the read side of each delta an index-only operation.

## API mapping

`ProcedureErrorMapping.IsDomainError` recognizes THROW codes in the
**50001–50272** range; `RegistrationsController` catches the resulting
`SqlException` and returns **400 `{ error }`**. Anything else propagates as a
500. Validation errors (bad query syntax/semantics) return **400
`{ errors: [...] }`** from a different path — clients must handle both shapes.

## Verification

- `database/seed/02_rebuild_registration_grid.sql` rebuilds the read model from
  source and asserts consistency (1:1 rows, aggregates match).
- `database/verification/01_verify_read_model_maintenance.sql` re-checks the
  invariants after the write tests run (run by `apply-all.ps1` unless
  `-SkipVerification`).
- The DataGenerator's post-load verification applies the same aggregate checks
  at scale (0 mismatches at 1M rows).