# Implementation Progress

Tracks the 10-phase delivery plan for the HighPerformanceGrid POC.
Each phase ends with: solution build, relevant tests, error fixes, and this file updated.

## Status Summary

| Phase | Description | Status |
|---|---|---|
| 1 | Solution creation and architecture | ✅ Complete (see below) |
| 2 | Database schema and indexes | ✅ Complete (see below) |
| 3 | Core domain and Infrastructure | ⬜ Not started |
| 4 | Transactional read-model maintenance | ⬜ Not started |
| 5 | API and query engine | ⬜ Not started |
| 6 | Frontend | ⬜ Not started |
| 7 | Data generator | ⬜ Not started |
| 8 | Tests | ⬜ Not started |
| 9 | Performance benchmarking | ⬜ Not started |
| 10 | Documentation and final verification | ⬜ Not started |

---

## Phase 1 — Solution creation and architecture (complete)

### Environment verified
- .NET SDK **10.0.401** (LTS) present; runtimes 10.0.12 installed. No SDK substitution needed.
- Node **v26.15.0** / npm **11.21.3** present (frontend scaffolding happens in Phase 6).
- Docker CLI **28.5.1**; Docker Desktop engine running (started by user). SQL Server will run as a **2022 Developer container** via `docker-compose.yml`.
- No local SQL Server instance; the container is the single dev database source.

### Created
- `HighPerformanceGrid.sln` (classic `.sln` format via `dotnet new sln -f sln`; the .NET 10 default is `.slnx`, which was intentionally not used).
- Projects (all `net10.0`):
  - `src/HighPerformanceGrid.Core` — classlib, **no project dependencies** (domain, DTOs, interfaces, column allowlists).
  - `src/HighPerformanceGrid.Infrastructure` — classlib, references Core; packages: **Dapper 2.1.100**, **Microsoft.Data.SqlClient 8.0.0**, Microsoft.Bcl.Cryptography 10.0.16 (pinned — see security note).
  - `src/HighPerformanceGrid.Api` — ASP.NET Core Web API (minimal hosting, controllers added in Phase 5); references Core + Infrastructure; built-in `Microsoft.AspNetCore.OpenApi 10.0.12` (Swashbuckle deliberately not used — it lags new TFMs).
  - `src/HighPerformanceGrid.DataGenerator` — console app, standalone (SqlClient only, no project refs by design).
  - `tests/HighPerformanceGrid.UnitTests` — xUnit; references Core + Infrastructure.
  - `tests/HighPerformanceGrid.IntegrationTests` — xUnit; references Api, Infrastructure, Core, DataGenerator; packages: Microsoft.AspNetCore.Mvc.Testing, Dapper, Microsoft.Data.SqlClient.
- `docker-compose.yml` — SQL Server 2022 Developer container, SA password injected from `.env`, healthcheck, named volume for data persistence.
- `.env.example` — template for `MSSQL_SA_PASSWORD` and `HPG_SQL_CONNECTION` (mapped to .NET config key `ConnectionStrings__HighPerformanceGrid`).
- `.gitignore` — .NET template ignore list plus `.env` appended (credentials never committed).

### Security note
NuGet audit flagged **CVE-2026-128145 / GHSA-jhxf-6qff-p2jg** (high severity, DoS, CVSS 7.5) in `Microsoft.Bcl.Cryptography <= 10.0.15`, a transitive dependency of `Microsoft.Data.SqlClient 8.0.0`. Mitigated by pinning **Microsoft.Bcl.Cryptography 10.0.16** (patched version) in Infrastructure, DataGenerator and IntegrationTests. Re-audit after each phase with `dotnet restore`.

### Dependency boundaries (enforced by project references)
```
Core  <--  Infrastructure  <--  Api
Core  <--  UnitTests
{Api, Infrastructure, Core, DataGenerator}  <--  IntegrationTests
DataGenerator: standalone executable (no project references)
```

### Verification
- `dotnet build HighPerformanceGrid.sln` — succeeded, **0 warnings, 0 errors** (all 6 projects).
- `dotnet test` — both template test projects pass (real test content starts in Phase 8).
- NuGet audit clean: no NU1903 warnings after pinning Microsoft.Bcl.Cryptography 10.0.16.
- Docker: SQL Server 2022 container `hpg-sqlserver` started via `docker compose up -d`, health status **healthy**; `sqlcmd` connectivity to `localhost,1433` verified with the SA credentials from `.env`.
- Git: repository initialized; initial Phase 1 commit created; `.env` confirmed git-ignored (`git check-ignore` passes) — no credentials committed.

### What remains
- Phases 3–10 per the table above. Next: **Phase 3 — Core domain and Infrastructure**.

---

## Phase 2 — Database schema and indexes (complete)

### Created
- `database/schema/01_create_database.sql` — creates the database and enables **RCSI** (`READ_COMMITTED_SNAPSHOT`). Verified in DB: `is_read_committed_snapshot_on = 1`. No NOLOCK is used anywhere in the project.
- `database/schema/02_create_tables.sql` — 8 normalized source tables (Category, Organization, Provider, OrganizationProvider, MainEntity, MainEntityRegistration, ChildRecord, TransactionRecord) + `RegistrationGrid` read model. Idempotent (`OBJECT_ID` guards). Design decisions:
  - BIGINT identity keys (headroom for 10M+ rows and high fan-out volumes).
  - Uniqueness only on primary keys — no extra uniqueness rules (per spec).
  - `RegistrationId` is the unique grid identity; `RegistrationGrid` holds exactly one row per registration.
  - `RegistrationGrid` deliberately has **no FKs**: it is a derived read model maintained transactionally by the same code paths that write source tables (Phase 4). Consistency is enforced by maintenance logic + tests, not by FK overhead on the hot write path.
- `database/indexes/01_create_indexes.sql` — 21 indexes, each with a stated purpose; composite, covering (INCLUDE), and prefix-search patterns. Verified in DB:
  - `RegistrationGrid`: PK + 7 IX (MainEntityId; OrganizationId+RegistrationDate covering; Status+RegistrationDate covering; RegistrationDate covering; 3 name-prefix-search IX).
  - `MainEntityRegistration`: PK + 5 IX (MainEntityId, OrganizationId, ProviderId, RegistrationDate, Status+RegistrationDate).
  - `OrganizationProvider`: PK + 2 covering IX (both M:N directions).
  - `ChildRecord` / `TransactionRecord`: PK + 1 covering aggregate IX each (`MainEntityId INCLUDE Amount`).
- `database/seed/01_seed_reference_and_demo_data.sql` — fully deterministic seed (modular arithmetic, no RAND, synthetic names only, no personal data): 12 categories, 40 organizations, 80 providers, 160 org-provider links, 300 main entities, 1000 registrations (1/3 without provider; 4 statuses; dates spread ~2 years; entities registered under multiple organizations), 600 child records (0–4/entity), 450 transactions (0–3/entity). Idempotent per-section guards.
- `database/seed/02_rebuild_registration_grid.sql` — set-based read-model rebuild using **pre-grouped independent aggregates** joined 1:1 (never fan-out joins), inside a transaction, followed by 4 consistency assertions.
- `database/schema/03_join_explosion_demo.sql` — naive-vs-optimized demonstration in 6 sections (baseline, naive double join, per-registration multiplication proof, why DISTINCT fails, CROSS APPLY aggregates, grid + EXISTS filter).
- `database/apply-all.ps1` — ordered runner (create DB → tables → indexes → seed → rebuild → demo). Credentials only via `-Password` parameter or `HPG_SQL_PASSWORD` env var; never hardcoded.

### Measured results (seed run, recorded in `database/apply-all.log` — gitignored)
- **Grid 1:1 invariant**: RegistrationRows = 1000 = GridRows. All 4 consistency assertions passed (row counts equal; no orphans; ChildCount matches source; TransactionTotal matches source).
- **Join explosion (naive)**: joining ChildRecord × TransactionRecord in one query produced **1500 rows** for 1000 registrations, and inflated the transaction sum to **1,401,700** vs the true **446,150** (~3.14×). Entities with zero children or zero transactions silently vanish from INNER JOINs.
- **DISTINCT is not a fix**: sum after `SELECT DISTINCT` is still **1,401,700** — DISTINCT collapses duplicate output rows but the aggregate math over the multiplied join stays wrong (and costs a spool/sort).
- **Optimized paths**: CROSS APPLY independent aggregates return correct 1:1 rows; the `RegistrationGrid` query with an `EXISTS` related-entity filter returns correct results with no fan-out.

### Bugs found and fixed during verification
- `RowCount` is a reserved T-SQL keyword → aliased as `[RowCount]` in the seed summary.
- Demo section 4 was missing `FROM Deduped` → added. Full `apply-all.ps1` run now exits 0 end-to-end.

### What remains
- `database/procedures/` stays empty until **Phase 4** (transactional read-model maintenance procedures).
- Phases 3–10 per the status table.