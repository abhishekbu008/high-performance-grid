# Implementation Progress

Tracks the 10-phase delivery plan for the HighPerformanceGrid POC.
Each phase ends with: solution build, relevant tests, error fixes, and this file updated.

## Status Summary

| Phase | Description | Status |
|---|---|---|
| 1 | Solution creation and architecture | ✅ Complete (see below) |
| 2 | Database schema and indexes | ✅ Complete (see below) |
| 3 | Core domain and Infrastructure | ✅ Complete (see below) |
| 4 | Transactional read-model maintenance | ✅ Complete (see below) |
| 5 | API and query engine | ✅ Complete (see below) |
| 6 | Frontend | ✅ Complete (see below) |
| 7 | Data generator | ✅ Complete (see below) |
| 8 | Tests | ✅ Complete (see below) |
| 9 | Performance benchmarking | ✅ Complete (see below) |
| 10 | Documentation and final verification | ✅ Complete (see below) |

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

---

## Phase 3 — Core domain and Infrastructure (complete)

### Created — Core (zero external dependencies, BCL only)
- `Domain/Entities.cs` — 8 entity POCOs mirroring the normalized tables (Category, Organization, Provider, OrganizationProvider, MainEntity, MainEntityRegistration, ChildRecord, TransactionRecord). Persistence-ignorant.
- `Queries/GridQuerySpec.cs` — `GridQuerySpec` (Search, SearchColumns, Filters, Sorts, Page, PageSize, IncludeTotal, keyset `After`), `GridFilter`, `GridSort`, `GridKeysetCursor`, `GridFilterOperator` (Equals, NotEquals, GreaterThan(OrEqual), LessThan(OrEqual), IsNull, IsNotNull), `GridSortDirection`.
- `Catalog/GridColumnCatalog.cs` — **strict allowlist**: 13 columns, each mapping a public key → fixed internal SQL fragment (`g.<Column>`), declared type, and searchable/sortable/filterable flags; `DefaultSearchColumns`; type-driven filter-value parsing (`TryParseValue`). Unknown keys — including injection strings — never resolve.
- `Queries/GridQuerySpecValidator.cs` — collects ALL errors: PageSize 1..50 (hard cap `MaxPageSize = 50`), Page ≥ 1, search term ≤ 200 chars, ≤ 10 search columns (known + searchable), ≤ 20 filters (known + filterable + value parseable per column type; IsNull/IsNotNull must not carry values), ≤ 5 sorts (known + sortable), keyset cursor only with the default ordering. `GridQueryValidationException` carries the error list (API maps to HTTP 400 in Phase 5).
- `Results/PagedResult.cs` — pagination envelope with optional `TotalCount`; `HasNextPage` falls back to "full page implies maybe more" when no COUNT was requested.
- `Results/GridRowDto.cs` — 13-column grid row record (one row per RegistrationId — the 1:1 read-model contract).
- `Abstractions/ISqlConnectionFactory.cs` — uses `System.Data.Common.DbConnection` so Core stays free of provider types.
- `Abstractions/IRegistrationGridQueryService.cs` — `QueryAsync(spec)` + `GetByRegistrationIdAsync(id)`.

### Created — Infrastructure
- `Data/SqlConnectionFactory.cs` — creates `SqlConnection` from a host-supplied connection string (environment / user-secrets; never committed).
- `Queries/GridSqlBuilder.cs` (internal; `InternalsVisibleTo` UnitTests) — fully parameterized SQL:
  - Identifiers come ONLY from `GridColumnCatalog.SqlExpression`; unknown column keys throw `InvalidOperationException` (defense-in-depth — the validator runs first).
  - Every user-supplied value is bound as a Dapper parameter, never concatenated into SQL.
  - Global search = **prefix match** (`LIKE @p ESCAPE '\'`) across searchable columns (index-friendly); LIKE wildcards (`% _ [ ] \`) escaped via `EscapeLikePattern`.
  - Column filters: fixed operator fragments (`=`, `<>`, `>`, `>=`, `<`, `<=`, `IS NULL`, `IS NOT NULL`) + typed parameters.
  - Sorts: fixed ASC/DESC on catalog expressions + deterministic `RegistrationId DESC` tie-breaker so OFFSET pages never repeat or skip rows.
  - Pagination: `OFFSET @pageSkip ROWS FETCH NEXT @pageSize ROWS ONLY`, or keyset seek predicate `(RegistrationDate, RegistrationId) < cursor` with no OFFSET.
  - Count query (IncludeTotal) shares the WHERE clause (search + filters, excluding the keyset cursor); never carries ORDER BY/OFFSET.
- `Queries/RegistrationGridRepository.cs` — implements `IRegistrationGridQueryService`: validate → build → Dapper `CommandDefinition` (with CancellationToken); one connection per request; RCSI snapshots, **no NOLOCK**.
- `DependencyInjection.cs` — `AddHighPerformanceGridInfrastructure`: reads `ConnectionStrings:HighPerformanceGrid` (fails fast at startup when missing), registers `ISqlConnectionFactory` (singleton) + `IRegistrationGridQueryService` (scoped).
- Packages pinned to the .NET 10 line: `Microsoft.Extensions.DependencyInjection.Abstractions` + `Microsoft.Extensions.Configuration.Abstractions` **10.0.16** (NuGet initially resolved 11.0.1; re-pinned to align with the net10.0 TFM and the API's shared framework).

### Created — API wiring
- `Program.cs` rewritten: weather forecast template removed; `.env` bridge maps `HPG_SQL_CONNECTION` → `ConnectionStrings:HighPerformanceGrid` via in-memory configuration (credentials stay out of committed appsettings); OpenAPI + Infrastructure DI registered. Controllers land in Phase 5.

### Tests (60 passing)
- **UnitTests (58)** — catalog allowlist (injection keys like `status; DROP TABLE RegistrationGrid--`, `g.Status`, `1; --` never resolve), type-driven value parsing, validator limits (page size 0/51/1000 rejected; 1/50 accepted), keyset-vs-sort conflict, SQL builder (attack strings never appear in SQL text, LIKE escaping incl. backslash, sort mapping + tie-breaker, OFFSET parameterization, keyset seek predicate, page/count WHERE parity, by-id parameterization), `PagedResult.HasNextPage`.
- **IntegrationTests (2)** — DI fails fast without a connection string; both services resolve with configuration present (no DB access; DB-backed tests start in Phase 4/8).
- Template `UnitTest1.cs` placeholder files removed from both test projects.

### Issues found and fixed during verification
- CS1739: named arguments (`searchable:`) don't match record positional parameter names (`Searchable`) → catalog initializers switched to positional arguments.
- CS8601 in `TryGet` (dictionary miss assigns null) → guarded-null pattern with `null!` + documented caller contract.
- One unit-test expectation was wrong (missing `\` escape before `_` in the expected LIKE pattern) — the builder was correct; test fixed.

### Verification
- `dotnet build HighPerformanceGrid.sln` — **0 warnings, 0 errors** (all 6 projects). NuGet audit clean (no NU1903 warnings).
- `dotnet test HighPerformanceGrid.sln` — **60/60 passed** (58 unit + 2 integration).
- API startup smoke test with `HPG_SQL_CONNECTION` from `.env`: host started (Development), DI graph resolved, empty stderr; process stopped after the check.

### What remains
- **Phase 4** — transactional read-model maintenance: stored procedures in `database/procedures/` (registration insert/update, org reassignment, provider assignment, MainEntity update, ChildRecord/TransactionRecord insert/update/delete updating the grid in the same transaction) + `apply-all.ps1` step.
- Phases 5–10 per the status table.

---

## Phase 4 — Transactional read-model maintenance (complete)

### Created — stored procedures (`database/procedures/`, 12 procedures, all `CREATE OR ALTER`)
- **01_registration_procedures.sql** (5): `usp_MainEntityRegistration_Insert` (OUTPUT RegistrationId; grid row built from the referenced rows + independent scalar aggregate subqueries — never a fan-out join), `usp_MainEntityRegistration_Update` (status/date/notes), `usp_MainEntityRegistration_ReassignOrganization`, `usp_MainEntityRegistration_AssignProvider`, `usp_MainEntityRegistration_UnassignProvider`.
- **02_main_entity_procedures.sql** (1): `usp_MainEntity_Update` — rename/re-category fans out to EVERY grid row of the entity in ONE set-based UPDATE (uses `IX_RegistrationGrid_MainEntityId`); zero affected grid rows is legitimate (entity may have no registrations).
- **03_child_transaction_procedures.sql** (6): `usp_ChildRecord_Insert/Update/Delete` (ChildCount ±1 delta; Update intentionally does NOT touch the grid — ChildCount is a count of ROWS), `usp_TransactionRecord_Insert/Update/Delete` (TransactionTotal += amount / += (new − old) / −= old, all as atomic deltas).

### Transactional contract (every procedure)
- Validates input BEFORE any write (stable THROW error numbers 50001–50272); `SET XACT_ABORT ON`; **one explicit transaction per call**; writes source table AND `RegistrationGrid` together; asserts expected `@@ROWCOUNT` on grid maintenance — any mismatch rolls back the ENTIRE unit of work; CATCH rolls back + rethrows (`THROW` preserves error identity).
- Aggregates maintained with **atomic delta updates** — never recomputed via fan-out joins. The rebuild script (`seed/02`) remains the recovery tool if drift is ever detected.
- Documented limitations: (1) procedures must be called standalone — one transaction per call (nesting inside an outer transaction would make the CATCH rollback roll back the caller's transaction too); (2) the OrganizationProvider link is deliberately NOT enforced on provider assignment (seed data does not guarantee every org/provider pair is linked — documented extension point); (3) `usp_TransactionRecord_Update` reads the old value before updating — under heavy concurrent edits of the SAME entity the read can race (Phase 9 benchmarks this; rebuild script heals any drift).

### Created — runner + verification
- `database/apply-all.ps1`: procedures added as steps 4–6; new step 10 runs `verification/01_verify_read_model_maintenance.sql`; new `-SkipVerification` switch (verification runs after seeding).
- `database/verification/01_verify_read_model_maintenance.sql`: 13-step invariant test using a DEDICATED test MainEntity (`ZZ-ProcedureVeri-` name prefix) with defensive pre-clean + FK-safe post-clean — safe to re-run, leaves no residue. Covers: grid row appears on insert (1:1, correct denormalized names, zero aggregates), status/date maintenance, org reassignment (id + name), provider assign/unassign (id + name + NULLs), MainEntity fan-out (name/category on ALL rows), ChildCount delta fan-out (insert ×2, update-invariant, delete), TransactionTotal deltas (insert sum 350.75, update delta → 400.25, delete → 300.00), **rollback behavior** (invalid organization → THROW `Organization not found.`, no source/grid row leak), final global 1:1 count + entity-scoped aggregate drift check. Any assertion failure THROWs (sqlcmd `-b` → exit 1).

### Bugs found and fixed during verification
- **Missing filter in `usp_MainEntityRegistration_Insert` grid INSERT**: the names/aggregates SELECT joined `MainEntity` WITHOUT `WHERE me.MainEntityId = @MainEntityId`, producing one row per entity (all sharing the new RegistrationId) → `PK_RegistrationGrid` violation on the first verification run. Fixed by adding the filter. Note the failed procedure's transaction rolled back correctly — no source row leaked (the transactional contract worked as designed even while buggy).
- **Rollback test initially passed for the wrong reason**: the step-12 EXEC omitted the required `@RegistrationId ... OUTPUT` parameter, so SQL Server's parameter-binding error fired before the procedure body ran. Fixed to pass OUTPUT — the test now exercises the real validation/rollback path (`Organization not found.`).

### Verification (live container `localhost,1433`, credentials only via env)
- All 3 procedure files applied via sqlcmd (exit 0); full `apply-all.ps1` run completed end-to-end with **exit 0**: schema → indexes → procedures → seed (idempotency guards held: 1000 registrations) → rebuild (**4/4 consistency assertions passed**) → join-explosion demo → verification (**ALL READ-MODEL MAINTENANCE VERIFICATIONS PASSED**, step 12 threw `Organization not found.` as designed).
- Post-run DB sanity: `LeftoverEntities = 0`, `GridRows = 1000 = RegRows` (1:1 intact), `ProcedureCount = 12`.
- `dotnet build HighPerformanceGrid.sln` — 0 warnings / 0 errors; `dotnet test` — 60/60 passed (exit 0). No C# changes this phase — procedures are pure T-SQL; the write path that calls them via Dapper lands in Phase 5.

### What remains
- **Phase 5** — API and query engine: read endpoints (`GET /api/registrations`, `GET /api/registrations/{id}`, `GET /api/metadata/filters`), write endpoints calling these procedures via Dapper (`POST/PUT`), `GridQueryValidationException` → HTTP 400 mapping, max page size 50.
- Phases 6–10 per the status table.

---

## Phase 5 — API and query engine (complete)

### Created — Core
- `Commands/RegistrationCommands.cs` — `RegistrationCreateCommand`, `RegistrationUpdateCommand` (field validation stays owned by the stored procedures).
- `Abstractions/IRegistrationWriteService.cs` — Create (returns the new id) / Update / ReassignOrganization / AssignProvider / UnassignProvider.
- `Queries/GridQueryRequestParser.cs` — query-string tokens → `GridQuerySpec`: `-column` descending sort tokens, `Column:Operator[:Value]` filters (operator case-insensitive, value may itself contain colons), comma-separated or repeated `searchColumns`/`sort` values, keyset cursor requires BOTH `afterDate` + `afterId`. Syntax errors are collected into `GridQueryValidationException`; semantic rules remain the validator's job (same 400 mapping).

### Created — Infrastructure
- `Writes/RegistrationWriteRepository.cs` — Dapper `CommandType.StoredProcedure` for all five registration procedures; `DynamicParameters` with OUTPUT `@RegistrationId` for the insert; input-only procedures use anonymous parameters. Registered (scoped) in `DependencyInjection.cs`.

### Created — API
- `Controllers/RegistrationsController.cs` — `GET /api/registrations` (parse → validate → query; `GridQueryValidationException` → 400 `{ errors: [...] }`), `GET /api/registrations/{id}` (404 when missing), `POST` (201 + `{ registrationId }`), `PUT /{id}`, `PUT /{id}/organization`, `PUT /{id}/provider`, `DELETE /{id}/provider` (204). Procedure THROW numbers 50001–50272 → 400 `{ error }` via `Controllers/ProcedureErrorMapping.cs`; anything outside that range stays a 500.
- `Controllers/MetadataController.cs` — `GET /api/metadata/filters`: 13 catalog columns (key/type/flags — `SqlExpression` deliberately never exposed), default search columns, filter operators, sort directions, default sort, hard limits (maxPageSize 50 etc.).
- `Requests/GridQueryRequest.cs`, `Requests/RegistrationRequests.cs` — `[FromQuery]`/`[FromBody]` DTOs; `RegistrationDate == default` rejected with 400 at the controller.
- `Program.cs` — `AddControllers` + `MapControllers`; `public partial class Program` for `WebApplicationFactory<Program>`.

### Tests (92 total: 75 unit + 17 integration)
- **UnitTests +17** (`GridQueryRequestParserTests`): default spec, search trimming, CSV splitting, descending sort tokens, malformed/unknown-operator filter collection, empty value → null, value-with-colons, keyset cursor pair enforcement, paging passthrough.
- **IntegrationTests +15** via `WebApplicationFactory<Program>` against the live container (`GridApiFixture` resolves the connection from env vars or a `.env` walk-up — tolerating `KEY = value` spacing — and strictly validates every candidate with `SqlConnectionStringBuilder`, falling back past malformed values):
  - **Query (11)**: default page envelope; pageSize 51 → structured 400; prefix search across searchable columns; status filter; unknown filter column → 400; injection-style filter value is parameterized (0 matches, table intact); descending sort + optional total; malformed/unknown sort → 400; GET by id + 404; **keyset cursor returns rows strictly after the cursor**; metadata endpoint describes the catalog (13 columns, no sqlExpression leak).
  - **Write (4)**: full create → read-back → update → org reassign → provider assign/unassign round-trip (self-cleaning in `finally`); missing organization → 400 `Organization not found.`; missing registration → 400; missing status → 400 `Status is required.`

### Bugs found and fixed during verification
- **Keyset cursor precision (real bug on the production path)**: Dapper binds `DateTime` as the legacy `DbType.DateTime` (1/300-second rounding) — against `DATETIME2(3)` columns the rounded-up cursor re-included the cursor row on the next page (caught by the keyset integration test: "row 5 is not after the cursor"). Fixed by binding `keysetDate` — and every `DateTime` filter value — explicitly as `DbType.DateTime2` in `GridSqlBuilder`.
- **Fixture hardening**: a malformed `HPG_SQL_CONNECTION` inherited from the parent process (stray leading `=`) poisoned every query with a 500 — the fixture now strictly validates each candidate and falls back to `.env`; `.env` parsing is key-based (tolerates spaces around `=`).
- Parser compile fixes: `var result = [];` (no target type) and `StartsWith(char, StringComparison)` (no such overload).

### Verification
- `dotnet build` — 0 warnings / 0 errors. `dotnet test` — **92/92 passed** (75 unit + 17 integration) against the live container.
- Post-test DB sanity: `GridRows = RegRows = 1000`, `ZZ-%` leftovers 0 — write tests cleaned up after themselves.
- Package audit: Microsoft.AspNetCore.Mvc.Testing pinned to 10.0.12 (same band as the API's OpenAPI package); no NU1903 warnings.

### What remains
- **Phase 6** — frontend (Vite React + TS at `frontend/high-performance-grid-ui`), then Phases 7–10 per the status table.

---

## Phase 6 — Frontend (complete)

### Created — `frontend/high-performance-grid-ui` (Vite + React 19 + TypeScript, no UI framework)
- `package.json` / `tsconfig.json` / `vite.config.ts` — scripts `dev` / `build` (`tsc --noEmit && vite build`) / `preview`; strict TS (`noUnusedLocals`, `verbatimModuleSyntax`); Vite dev+preview proxy `/api` → `http://localhost:5188` (the API's `http` launch profile, overridable via `HPG_API_URL`).
- `src/types.ts` — wire contracts mirroring Core: `GridRow` (13 fields), `PagedResult<T>`, `GridMetadata` (columns/operators/limits — `SqlExpression` is never in the payload), `QueryState`, `KeysetCursor`.
- `src/api.ts` — typed `fetch` client: `GET /api/metadata/filters`, `GET /api/registrations`; maps 400 `{ errors }` / `{ error }` bodies to `ApiError`; **keyset dates are passed through verbatim as the raw JSON strings** (never re-parsed through `Date`) so cursor precision round-trips exactly.
- `src/App.tsx` — single query-state machine (mode/search/filters/sort/page/pageSize/includeTotal/cursor) with one fetch effect + `AbortController` (late responses can never clobber newer queries); 350 ms debounced search; client-side timing (`performance.now`) in the status strip.
- `src/components/QueryControls.tsx` — search box, Keyset/Page mode toggle, page size (capped by `limits.maxPageSize`), "Total count" (`COUNT(*)` opt-in), filter builder (column/operator/value; `IsNull`/`IsNotNull` suppress the value input) + removable chips rendered as `Column:Operator[:Value]`.
- `src/components/GridTable.tsx` — metadata-driven table: all 13 columns, sortable headers (asc → desc → off), type-aware formatting (decimal fixed-2, locale date-time, `—` for null), right-aligned tabular numerics, sticky header.
- `src/styles.css` — plain CSS (no framework): neutral light theme, zebra rows, mode badges, error/notice banners.

### Pagination UX (both strategies demonstrated)
- **Keyset (default)** — "Load more" appends the next page using the last loaded row's `registrationDate`/`registrationId` as cursor; disabled when `hasNextPage` is false.
- **Page (offset)** — Previous/Next with page indicator.
- Keyset is only defined for the default ordering: clicking a sort header in keyset mode auto-switches to page mode (dismissible notice); switching back to keyset clears the sort (with a notice).

### Bug found and fixed during the live smoke test — unbounded keyset queries (Phase 5 regression)
The first end-to-end smoke through the Vite proxy returned **986 rows for `pageSize=2`**: `GridSqlBuilder.BuildPageQuery` appended **no FETCH cap at all** for keyset queries (the cursor predicate excludes rows *before* the cursor but does not bound the page). Fixed with the canonical **fetch-limit probe**:
- SQL now binds `pageSizeFetch = PageSize + 1` in both modes — `OFFSET @pageSkip ROWS FETCH NEXT @pageSizeFetch ROWS ONLY` (offset) and `OFFSET 0 ROWS FETCH NEXT @pageSizeFetch ROWS ONLY` (keyset; T-SQL requires OFFSET before FETCH — the first attempt without it threw SQL error 153, caught immediately by the new tests).
- `RegistrationGridRepository` trims the probe row and sets `HasNextPage` exactly; `PagedResult.HasNextPage` became a producer-set `required init` property (the old computed `Page * PageSize < TotalCount` can never be right for keyset pages, which report `Page = 1`).

### Tests (93 total: 74 unit + 19 integration)
- **UnitTests**: `PagedResultTests` rewritten for the producer-set contract (3 → 2 tests); `GridSqlBuilderTests` updated for the probe (`@pageSizeFetch`, `OFFSET 0` keyset form, no `@pageSkip` bound for keyset).
- **IntegrationTests +2**: `KeysetCursor_ReturnsRowsStrictlyAfterCursor` strengthened with `Assert.Equal(5, page2.Items.Count)` — the exact assertion whose absence let the unbounded bug through; **`KeysetWalk_CollectsEveryRowExactlyOnce_AndStopsAtEnd`** walks the entire grid in 20 keyset pages (pageSize 50), asserting the page cap, no duplicates (including the seed's same-date tie-break rows), 1000–1100 unique rows, and termination with `hasNextPage=false`; plus `OffsetPageBeyondEnd_ReturnsEmptyPageWithoutHasNext`.

### Verification
- `dotnet build` — 0 warnings / 0 errors. `dotnet test` — **93/93 passed** (74 unit + 19 integration) against the live container.
- `npm install` + `npm run build` — clean type-check; bundle 228 kB JS (71.5 kB gzip) + 4.1 kB CSS, 19 modules (Vite 8.4.4).
- Live end-to-end smoke (API exe on :5188 + `vite dev` on :5173, requests **through the proxy**): metadata 13 columns; page 1 = 2 items / total 1000 / hasNext true; keyset page 2 = exactly 2 items with the cursor row not leaked; root HTML served; DB baseline intact (1000 grid rows).

### What remains
- **Phase 7** — DataGenerator (100K/1M/5M/10M via SqlBulkCopy), then Phases 8–10 per the status table.

---

## Phase 7 — DataGenerator (complete)

### Created — `src/HighPerformanceGrid.DataGenerator` (standalone CLI, SqlClient only, no project refs)
- `Program.cs` — entry point; forces invariant culture so progress/summary output is locale-stable.
- `GeneratorOptions.cs` — CLI parsing: `--profile 100k|1m|5m|10m` (default `100k`), `--rows N` (overrides profile), `--batch-size N` (default 50,000), `--reset`, `--clean`, `--connection`; usage errors exit 2.
- `ConnectionResolver.cs` — mirrors `GridApiFixture`'s strict-parse chain: `--connection` → `HPG_SQL_CONNECTION` / `ConnectionStrings__HighPerformanceGrid` env vars → `.env` walked up from the output directory. Malformed candidates (e.g. the stray `=` still inherited by this VS Code session) are skipped instead of poisoning the load.
- `RegistrationDataGenerator.cs` — deterministic generation (no RNG): every value derives from the row number `n` via modular arithmetic mirroring `seed/01`, scaled to arbitrary volumes. **One generated `MainEntity` per registration (1:1)** so `ChildCount`/`TransactionTotal` are consistent by construction; 0–4 children and 0–3 transactions per row; explicit global identity ids computed via closed-form offset sums (stateless — safe under re-iteration). Sync `IEnumerable` batching on purpose: SqlBulkCopy is the bottleneck and async iterators add overhead at 10M-row scale.
- `BulkTables.cs` / `BulkLoader.cs` — DataTable schemas mirroring destination column names 1:1 (no ColumnMappings); `SqlBulkCopyOptions.KeepIdentity` + `WriteToServerAsync`; DataTables are reused and `Clear()`ed between batches so memory stays flat regardless of total volume.
- `GeneratorSql.cs` — reference-catalog and identity-base loading; FK-safe `--reset`/`--clean` deletes scoped to `MainEntity.Name LIKE 'GenEntity-%'` (seed rows untouched; prefix parameterized); **identity reseed after load** (KeepIdentity does not advance identity seeds — without `DBCC CHECKIDENT ... RESEED` later application writes would collide with the explicit ids); set-based verification (generated counts, global grid/registration 1:1, aggregate mismatches).
- `GeneratorRunner.cs` / `Usage.cs` — orchestration, single-line progress (rows, rows/s, elapsed), exit codes 0 success / 1 runtime error / 2 usage error.

### Design decisions
- Generated `RegistrationGrid` rows are written from the same in-memory data (consistent by construction) rather than re-running `seed/02` — the rebuild script remains the tool for post-migration rebuilds; the generator's verification proves consistency either way.
- `--clean` (delete generated rows and exit) exists so the 1000-row test baseline can be restored after large-volume experiments without touching seed data.
- Generated rows reuse the seeded reference catalog (categories/organizations/providers loaded from the DB); the generator refuses to run when reference data is missing ("run apply-all.ps1 first").
- `RegistrationDate` spread over two years via `(n * 8) % 17520` hours; status cycles 4 values; provider null on every 3rd row — same distribution shape as the seed script.

### Verification
- `dotnet build` — 0 warnings / 0 errors (all 6 projects).
- **100K profile**: 650,000 rows (100,000 entities + 100,000 registrations + 200,000 children + 150,000 transactions + 100,000 grid rows) loaded in ~35 s; generator verification: generated 100,000 = grid 100,000, totals 101,000 = 101,000, **0 aggregate mismatches**.
- Independent `sqlcmd` check: grid 1:1 registrations = 101,000; children 200,600 / transactions 150,450 (seed 600/450 + generated 200,000/150,000); `IDENT_CURRENT = MAX(RegistrationId) = 101,000` — reseed correct, next application insert gets 101,001.
- `--reset` demo: `--rows 500 --reset` deleted the previous generated set exactly (100,000/100,000/200,000/150,000/100,000) and regenerated 500 (totals 1,500, 0 mismatches).
- `--clean`: baseline restored (grid = registrations = 1,000, 0 leftover `GenEntity-` rows).
- `dotnet test` — **93/93 passed** after cleanup (74 unit + 19 integration) against the restored baseline.

### Bugs caught during verification
- `COUNT(*)` returns `Int32` when it fits — `SqlDataReader.GetInt64` threw `InvalidCastException` in the verification query (fixed with `Convert.ToInt64(reader.GetValue(...))`).
- `SqlBulkCopy(SqlConnection, SqlBulkCopyOptions)` overload does not exist in Microsoft.Data.SqlClient — the connection-based constructor requires `(connection, options, transaction)`; fixed.
- Locale: progress output used the machine culture (`en-IN` → `1,00,000` grouping); fixed by forcing invariant culture in `Program.cs`.

### What remains
- **Phase 8** — expanded xUnit suite (generator determinism tests are natural candidates), then Phases 9–10 per the status table.

---

## Phase 8 — Tests (complete)

### Added — 28 tests (121 total: 101 unit + 20 integration)

**UnitTests** (now references DataGenerator; 74 → 101):
- `DataGenerator/GeneratorOptionsTests.cs` (14 cases) — default 100k profile, profile mapping incl. case-insensitivity, `--rows` override → `custom` label, full-option parse, and usage-error paths (unknown option, missing value, non-positive/invalid numbers, unknown profile) all throwing `GeneratorUsageException`.
- `DataGenerator/RegistrationDataGeneratorTests.cs` (8 cases) — the reproducibility contract: same inputs → identical rows (full projection incl. children/transactions); batch shape (1000 rows @ batch 7 → 142 full + 1 partial of 6; sub-batch row count → single batch); closed-form `TotalChildren`/`TotalTransactions` equal actual row sums with spot values (2000/1500 for 1000 rows); identity ids contiguous and unique from the bases for all four tables; grid aggregates + denormalized names match generated rows and catalog; modular rules (provider null iff `n % 3 == 0`, status cycle, `GenEntity-`/`EXTG-`/notes labels); FK ids all exist in the catalog and `RegistrationDate` stays within the two-year window.
- `DataGenerator/BulkTablesTests.cs` (5 cases) — every DataTable's column names/types mirror its row record's properties (guards the SqlBulkCopy name-based mapping against schema drift; `BulkTables` made public for this).

**IntegrationTests** (19 → 20):
- `DataGeneratorIntegrationTests.cs` — end-to-end through the public `GeneratorRunner`: `--rows 50 --batch-size 25 --reset` (exit 0), then DB spot checks (50 generated registrations, 50 generated grid rows, **0 aggregate mismatches** via the pre-grouped-aggregates CTE) and an API check (`search=GenEntity-` returns exactly 50 rows, all name-prefixed); `--clean` in `finally` + assertion that zero generated rows remain.
- `AssemblyInfo.cs` — `[assembly: CollectionBehavior(DisableTestParallelization = true)]`. The generator uses **explicit identity values + `DBCC CHECKIDENT` reseeds**; parallel execution could race identity allocation (PK violations) or let `KeysetWalk` observe mid-generation state. The suite is small, so serialization costs ~2 s (integration duration 1 s → 3 s).

### Compile fixes during the run
- xUnit has no `Assert.SequenceEqual` → `Assert.Equal` (sequence comparison on `IEnumerable`).
- `n % 4 switch { … }` parses as `n % (4 switch { … })` → parenthesized `(n % 4) switch`.
- `const string` cannot hold a static property → `var`.

### Verification
- `dotnet build` — 0 warnings / 0 errors (all 6 projects).
- `dotnet test` — **121/121 passed** (101 unit + 20 integration) against the live container.
- Post-run DB baseline intact: grid = registrations = 1,000, **0** leftover `GenEntity-` rows (the integration test's `finally` cleanup works).

### What remains
- **Phase 9** — performance benchmarking (the generator now supplies 100K–10M datasets), then **Phase 10** — documentation and final verification.

---

## Phase 9 — Performance benchmarking (complete)

### Created — `src/HighPerformanceGrid.Benchmarks` (new console project, in the solution)
Custom stopwatch harness instead of BenchmarkDotNet: every scenario is DB-backed and must run through the **production read path** (`RegistrationGridRepository.QueryAsync` → `GridSqlBuilder`), which attribute-driven benchmarkers awkwardly wrap. Reuses DataGenerator's `ConnectionResolver` (project reference).
- `BenchmarkRunner.cs` — warmup (discarded) + N timed samples; mean/median/min/max/p95; `Divisor` normalizes the multi-query keyset walk to per-page latency.
- `ScenarioSet.cs` — 9 scenarios: offset page 1 / middle / last (all with COUNT), keyset seek (no COUNT, probe-row only), 200-page keyset walk (per page), selective search prefix (auto-skipped when no generated rows exist), status equality filter (~25%), 1-month date-range filter (~4%), `mainEntityName ASC` sort. Page size 50 (API cap).
- `Program.cs` — CLI (`--connection`, `--iterations`, `--warmup`, `--keyset-pages`, `--scenario`, `--markdown`; exit codes 0/1/2), dataset discovery (total + generated counts), seed-cursor derivation from page 1, console table + optional Markdown report. Invariant `N0` formatting throughout (the dev machine's culture initially produced lakh grouping — `1,01,000`).

### DataGenerator fixes found at 1M scale
- **Delta-aware verification** (`GeneratorSql.CountGeneratedAsync` + runner): an append run (`--rows` without `--reset` on a non-empty generated set) previously failed verification because it compared the absolute generated count against this run's `RowCount`. Now it captures the pre-run count and verifies `previouslyGenerated + RowCount`; the report notes the delta. (Discovered when appending 900K rows onto the 100K dataset: data was correct — 1,000,000 generated, 0 mismatches — but the runner exited 1.)
- **`CommandTimeout = 600` on reset/clean deletes**: the ADO.NET 30 s default expired deleting ~6.5M rows back to baseline (clean now takes ~4 minutes and completes with exit 0).

### Results (full tables + findings in `docs/performance-results.md`)
Datasets: 101,000 and 1,001,000 grid rows (generator-loaded, self-verified, 0 aggregate mismatches). 2 warmup + 10 iterations, page size 50, keyset walk 200 pages.
- **Keyset is flat, OFFSET degrades with depth**: keyset ~0.85 ms at both scales; offset deep page 96.6 ms (100K) → 999.5 ms (1M) — **~112× → ~1,176× slower**, widening with dataset size.
- **COUNT dominates shallow offset pages** at scale (page 1 at 1M: 84.5 ms vs keyset 0.80 ms) — validates the optional-`IncludeTotal` design and probe-row `HasNextPage`.
- Keyset walk stable across 200 pages (0.83–0.87 ms/page spread at 1M); date-range filter 6 ms; status filter 24 ms; name sort 91 ms; 5-column prefix search 131 ms (most expensive read — full-text index is the documented next step if needed).

### Verification
- `dotnet build` — 0 warnings / 0 errors (7 projects).
- `dotnet test` — **121/121 passed** after the generator changes (delta-aware verification exercised via the reset path in `DataGeneratorIntegrationTests`).
- Baseline restored after benchmarking: grid = registrations = 1,000, 0 leftover `GenEntity-` rows.

### What remains
- **Phase 10** — documentation (`README.md`, `architecture.md`, `database-design.md`, `indexing-strategy.md`, `pagination-strategy.md`, `read-model-maintenance.md`, `performance-testing.md`) and final verification.

---

## Phase 10 — Documentation and final verification (complete)

### Created — documentation set
- `README.md` (repo root) — project pitch, design pillars, stack, repository layout, quickstart (docker compose → apply-all → API → frontend → tests), full API reference (endpoints, query-parameter grammar with examples), data-tooling commands, doc links.
- `docs/architecture.md` — layering diagram + dependency rule (Core has zero external dependencies), read/write request paths, key-decisions table (read model, allowlist, probe row, optional COUNT, keyset default-ordering-only, RCSI, stored procedures, deterministic generator, serialized integration tests), frontend notes.
- `docs/database-design.md` — source tables, `RegistrationGrid` read-model contract (1:1, precomputed aggregates), consistency contract (grid-row assertion rolls back source), seed data patterns, connection config (incl. the `DbType.DateTime2` pitfall).
- `docs/indexing-strategy.md` — principles + full index inventory (read model and source tables) with per-index purpose, measured behavior at 1M rows.
- `docs/pagination-strategy.md` — OFFSET vs keyset SQL, probe-row rule, COUNT semantics, DateTime precision + unbounded-keyset bug fixes, when-to-use-which table, measured comparison.
- `docs/read-model-maintenance.md` — procedure template (XACT_ABORT, rowcount assertions, rollback+rethrow), per-procedure grid-column maintenance and THROW-code tables (50001–50272, verified against the procedure files incl. transactions 50251–50272), delta-based aggregate maintenance, API error mapping, verification scripts.
- `docs/performance-testing.md` — generator + benchmark harness usage, scale reference (100K ≈ 25–35 s; 1M clean ≈ 4 min; `CommandTimeout = 600`), workflow, interpretation guidance.

### Final verification
- `dotnet build HighPerformanceGrid.sln` — 0 warnings / 0 errors (7 projects).
- `dotnet test` — 121/121 (101 unit + 20 integration) against the live container.
- Database baseline: grid = registrations = 1,000; 0 leftover `GenEntity-` rows.
- Working tree clean after commit; `docs/performance-results.md` carries the measured 100K/1M numbers.

### Project status
All 10 phases complete. The POC demonstrates: a denormalized read model serving
single-table grid queries, injection-proof allowlisted querying, keyset
pagination with flat latency at scale (~0.85 ms at 1M rows vs ~1 s deep offset),
transactionally enforced read-model consistency, a deterministic 100K–10M data
generator, a reproducible benchmark harness, and a 121-test suite.