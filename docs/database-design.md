# Database design

SQL Server 2022, database `HighPerformanceGrid`, **RCSI enabled** (read-committed
snapshot isolation — consistent reads without locks; no NOLOCK hints anywhere).
Created and populated by `database/apply-all.ps1` (order documented in that
script's header).

## Source tables (normalized)

| Table | Role | Notes |
|---|---|---|
| `Category` | Reference: registration categories | Seeded (12 rows) |
| `Organization` | Reference: organizations | Seeded (40 rows) |
| `Provider` | Reference: service providers | Seeded (80 rows) |
| `OrganizationProvider` | M:N link org ↔ provider | Covered both directions |
| `MainEntity` | The "thing" a registration belongs to | 1 registration per entity in this model |
| `MainEntityRegistration` | The transactional aggregate root | FKs → MainEntity, Organization, Provider (nullable) |
| `ChildRecord` | 1..n children per entity | `Amount` feeds the grid's `ChildCount`/`TransactionTotal` aggregates |
| `TransactionRecord` | 1..n transactions per entity | `Amount` feeds `TransactionTotal` |

Identity columns on every table. FKs cascade-safe by design; the generator loads
in FK-safe order (entities → registrations → children/transactions → grid).

## Read model: `RegistrationGrid`

The heart of the design — **exactly one row per `RegistrationId`** (1:1 with
`MainEntityRegistration`, no fan-out, no DISTINCT):

- Identity/source columns: `RegistrationId`, `MainEntityId`, `OrganizationId`, `ProviderId`, `CategoryId`, `Status`, `RegistrationDate`, `LastUpdatedUtc`.
- Denormalized display names: `MainEntityName`, `CategoryName`, `OrganizationName`, `ProviderName` (nullable when no provider).
- Precomputed aggregates: `ChildCount`, `TransactionTotal` — maintained by the child/transaction stored procedures (delta updates), so grid reads never aggregate at query time.

Why: a naive grid query joins registrations × children × transactions × four
reference tables — row multiplication (fan-out) forces DISTINCT or subquery
aggregates and defeats indexes. `database/schema/03_join_explosion_demo.sql`
demonstrates the naive shape vs the single-table read. `database/seed/02_rebuild_registration_grid.sql`
builds the read model from source with consistency assertions;
`database/verification/01_verify_read_model_maintenance.sql` re-checks the
invariants after procedure tests.

## Consistency contract

The read model is never updated from application code. Every write path is a
stored procedure that touches source + grid **in one transaction** with
rowcount assertions (see [`read-model-maintenance.md`](read-model-maintenance.md)).
If a procedure detects a missing grid row it rolls back the source update —
the grid can silently drift out of sync, but a write can never succeed while
leaving it inconsistent.

## Seed data

`database/seed/01_seed_reference_and_demo_data.sql` inserts reference rows and
1,000 demo registrations (deterministic modular patterns: provider assigned
unless `n % 3 == 0`, status cycles `Active/Pending/Suspended/Closed` on `n % 4`,
dates spread over a two-year window). The DataGenerator extends the same
patterns with a `GenEntity-` name prefix so `--reset`/`--clean` never touch
seed rows.

## Connection & configuration

- Connection string supplied via env (`HPG_SQL_CONNECTION` → `ConnectionStrings:HighPerformanceGrid`), never in committed config. `.env` parsing tolerates `KEY = value` spacing.
- Dapper binds all `DateTime` values as `DbType.DateTime2` to match the `DATETIME2(3)` columns (legacy `DbType.DateTime` rounds to 1/300 s and broke keyset cursors — fixed in Phase 5).