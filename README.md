# HighPerformanceGrid

A proof-of-concept for **high-performance server-side data grids**: search, sort and keyset/offset paging over a denormalized SQL Server read model — .NET 10 / ASP.NET Core API + React/TypeScript frontend, validated up to 1,000,000+ rows with a deterministic data generator and a benchmark harness.

## Design pillars

1. **Denormalized read model** — `RegistrationGrid` stores exactly one row per registration with display names and precomputed aggregates, so grid reads are single-table SELECTs with no join fan-out. `database/schema/03_join_explosion_demo.sql` contrasts the naive multi-join query against the optimized read.
2. **Strict column allowlist** — every sort/filter/search column resolves through `GridColumnCatalog` (13 columns, fixed SQL fragments). User input never becomes SQL text — only Dapper parameters. Unknown keys (including injection attempts) fail lookup.
3. **Keyset pagination** — cursor seeks (`afterDate` + `afterId`) deliver flat ~0.85 ms pages at 1M rows where deep OFFSET pages cost ~1 s (measured — see [`docs/performance-results.md`](docs/performance-results.md)).
4. **Transactional read-model maintenance** — every write runs through a stored procedure that updates source table + read model in ONE transaction, with rowcount assertions and THROW-coded domain errors (50001–50272, mapped to HTTP 400).
5. **RCSI, no NOLOCK** — consistent snapshots without lock hints anywhere.

## Stack

| Layer | Technology |
|---|---|
| API | .NET 10, ASP.NET Core controllers, Dapper, Microsoft.Data.SqlClient, built-in OpenAPI |
| Database | SQL Server 2022 (Docker), RCSI, stored procedures, covering indexes |
| Frontend | React 19 + TypeScript (strict), Vite, no UI framework |
| Tests | xUnit — 101 unit + 20 integration = **121** |
| Tooling | `DataGenerator` (100K–10M deterministic rows via SqlBulkCopy), `Benchmarks` (9 scenarios through the production read path) |

## Repository layout

| Path | Purpose |
|---|---|
| `src/HighPerformanceGrid.Core` | Domain, query spec + validator, column catalog, POCOs — zero external dependencies |
| `src/HighPerformanceGrid.Infrastructure` | Connection factory, grid query builder/repository, write repository (stored procedures), DI |
| `src/HighPerformanceGrid.Api` | REST controllers, request parser, procedure-error mapping |
| `src/HighPerformanceGrid.DataGenerator` | Deterministic bulk-load CLI (profiles 100K/1M/5M/10M) |
| `src/HighPerformanceGrid.Benchmarks` | Query-latency harness (offset vs keyset, search, filters, sorts) |
| `tests/HighPerformanceGrid.UnitTests` | Pure-logic tests (parser, SQL builder, catalog, generator, results) |
| `tests/HighPerformanceGrid.IntegrationTests` | API + database tests against the live container |
| `frontend/high-performance-grid-ui` | Vite + React grid UI (debounced search, AbortController, query state machine) |
| `database/` | Schema, indexes, stored procedures, seeds, verification, join-explosion demo, `apply-all.ps1` |
| `docs/` | Progress log, performance results, design docs (links below) |

## Quickstart

Prerequisites: Docker, .NET 10 SDK, Node.js 20+, PowerShell.

```powershell
# 1. Configuration (credentials never committed; .env is gitignored)
Copy-Item .env.example .env    # then set MSSQL_SA_PASSWORD and HPG_SQL_CONNECTION

# 2. SQL Server 2022 container (wait until healthy)
docker compose up -d

# 3. Schema + indexes + procedures + seed data + verification
$env:HPG_SQL_PASSWORD = '<your sa password>'
.\database\apply-all.ps1

# 4. API -> http://localhost:5188  (OpenAPI: /openapi/v1.json in Development)
dotnet run --project src\HighPerformanceGrid.Api

# 5. Frontend -> http://localhost:5173  (/api proxied to :5188)
cd frontend\high-performance-grid-ui
npm install
npm run dev

# 6. Tests (integration tests need the connection string)
$line = Get-Content .env | Where-Object { $_ -match '^\s*HPG_SQL_CONNECTION\s*=' } | Select-Object -First 1
$env:HPG_SQL_CONNECTION = ($line -split '=', 2)[1].Trim()
dotnet test HighPerformanceGrid.sln    # 121 passed
```

## API reference

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/registrations` | Query one page (OFFSET/FETCH or keyset) |
| GET | `/api/registrations/{id}` | Single grid row; 404 when unknown |
| POST | `/api/registrations` | Create registration + grid row; 201 |
| PUT | `/api/registrations/{id}` | Update status / date / notes; 204 |
| PUT | `/api/registrations/{id}/organization` | Reassign organization; 204 |
| PUT | `/api/registrations/{id}/provider` | Assign provider; 204 |
| DELETE | `/api/registrations/{id}/provider` | Clear provider; 204 |
| GET | `/api/metadata/filters` | Column allowlist, operators, limits, default sort |

Query parameters for `GET /api/registrations`:

| Parameter | Notes |
|---|---|
| `search` | Prefix-match term (≤ 200 chars) across searchable columns |
| `searchColumns` | Repeatable or CSV subset of searchable columns (≤ 10); default = all |
| `sort` | Repeatable or CSV tokens: `column` (asc) / `-column` (desc), ≤ 5; default `registrationDate desc, registrationId desc` |
| `filter` | Repeatable `Column:Operator[:Value]`, ≤ 20. Operators: `Equals`, `NotEquals`, `GreaterThan`, `GreaterThanOrEqual`, `LessThan`, `LessThanOrEqual`, `IsNull`, `IsNotNull` |
| `page` / `pageSize` | 1-based page; size 1–50 (default 20) |
| `includeTotal` | Also run `COUNT(*)` (expensive at scale — optional by design) |
| `afterDate` + `afterId` | Keyset cursor — **both** required, default ordering only |

Response envelope: `{ items, page, pageSize, totalCount?, hasNextPage }`. Validation failures → 400 `{ errors: [...] }`; procedure domain errors → 400 `{ error }`.

Examples:

```
GET /api/registrations?search=Acme&filter=status:Equals:Active&sort=-registrationDate&pageSize=50&includeTotal=true
GET /api/registrations?afterDate=2026-01-15T12:00:00Z&afterId=12345&pageSize=50
```

## Data tooling

```powershell
# Generate deterministic data (default profile 100k; also 1m/5m/10m; --rows overrides)
dotnet run --project src\HighPerformanceGrid.DataGenerator -- --rows 1000000 --batch-size 10000

# Measure query latency (console table + optional Markdown report)
dotnet run --project src\HighPerformanceGrid.Benchmarks -- --markdown results.md

# Restore the seed baseline (deletes all GenEntity-% rows)
dotnet run --project src\HighPerformanceGrid.DataGenerator -- --clean
```

## Documentation

- [`docs/architecture.md`](docs/architecture.md) — layers, request flow, key design decisions
- [`docs/database-design.md`](docs/database-design.md) — tables, read-model contract, join-explosion demo
- [`docs/indexing-strategy.md`](docs/indexing-strategy.md) — every index and why it exists
- [`docs/full-text-search.md`](docs/full-text-search.md) — full-text findings (no FT engine on Linux SQL Server), the shipped OR-seekability search fix, and the porting guide for FT-capable servers
- [`docs/pagination-strategy.md`](docs/pagination-strategy.md) — OFFSET vs keyset, cursor semantics, measured behavior
- [`docs/read-model-maintenance.md`](docs/read-model-maintenance.md) — stored procedures, transactional invariants, error codes
- [`docs/performance-testing.md`](docs/performance-testing.md) — harness + generator methodology
- [`docs/performance-results.md`](docs/performance-results.md) — measured results at 100K and 1M rows
- [`docs/implementation-progress.md`](docs/implementation-progress.md) — phase-by-phase delivery log
- [`docs/porting-playbook.md`](docs/porting-playbook.md) — applying these patterns (read model, indexes, keyset, verification) to other data grids