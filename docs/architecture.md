# Architecture

## Layering

```
frontend/high-performance-grid-ui   React 19 + TS (Vite) - query state machine,
                                    350 ms debounced search, AbortController
        |  HTTP (/api proxied by Vite to :5188)
        v
HighPerformanceGrid.Api             Controllers, GridQueryRequestParser (syntax),
                                    ProcedureErrorMapping (THROW 50001-50272 -> 400)
        v
HighPerformanceGrid.Core            GridQuerySpec + validator, GridColumnCatalog
        ^                           (strict allowlist), PagedResult, abstractions
        |                           ZERO external dependencies (BCL only)
HighPerformanceGrid.Infrastructure  GridSqlBuilder (SQL text from allowlist only),
                                    RegistrationGridRepository (Dapper reads),
                                    RegistrationWriteRepository (stored procedures)
        v
SQL Server 2022                     RegistrationGrid read model + source tables,
                                    RCSI, covering indexes, transactional procs
```

Dependency rule: `Core` knows nothing about Dapper/SQL; `Infrastructure` implements
Core's abstractions (`ISqlConnectionFactory`, `IRegistrationGridQueryService`,
`IRegistrationWriteService`); `Api` composes them via DI
(`AddHighPerformanceGridInfrastructure`).

## Read path

1. `GridQueryRequestParser` turns query-string tokens into a `GridQuerySpec`
   (syntax errors collected → `GridQueryValidationException`).
2. `GridQuerySpecValidator` enforces semantic rules: known allowlisted columns,
   pageSize 1–50, page ≥ 1, ≤ 10 search columns, ≤ 20 filters, ≤ 5 sorts,
   type-checked filter values, keyset cursor only with the default ordering.
3. `GridSqlBuilder` produces SQL from **fixed catalog fragments only** — user
   values are bound as Dapper parameters. Sort/filter/search never interpolate
   user text.
4. `RegistrationGridRepository` fetches `PageSize + 1` rows (the extra row is a
   **probe** that decides `hasNextPage` for both paging modes), optionally runs
   the shared-WHERE COUNT, and returns a `PagedResult<GridRowDto>`.

Two production bugs were found and fixed on this path (documented in the
progress log): Dapper binds `DateTime` as legacy `DbType.DateTime` (1/300 s
rounding) against `DATETIME2(3)` columns — keyset cursors and date filters are
now bound as `DbType.DateTime2`; and unbounded keyset queries had no FETCH cap
(fixed by the probe-row design above).

## Write path

Writes never touch the read model from C#. `RegistrationWriteRepository` calls
stored procedures (`usp_MainEntityRegistration_*`, `usp_MainEntity_Update`,
`usp_ChildRecord_*`, `usp_TransactionRecord_*`) that update source + grid in
ONE transaction with rowcount assertions; domain violations THROW coded errors
(50001–50272) which `ProcedureErrorMapping` turns into HTTP 400. See
[`read-model-maintenance.md`](read-model-maintenance.md).

## Key decisions

| Decision | Rationale |
|---|---|
| Denormalized `RegistrationGrid` (1:1 with registrations) | Grid reads = single-table SELECT; no fan-out, no DISTINCT; aggregates precomputed |
| Column allowlist catalog | Injection-proof: unknown keys never resolve; SQL fragments are internal constants |
| Probe row (`PageSize + 1`) | Exact `hasNextPage` without a second query; works for keyset and offset alike |
| Optional `includeTotal` | COUNT(*) dominates shallow offset pages at scale (84 ms at 1M rows) |
| Keyset = default ordering only | Cursor semantics (`< (date, id)` on `RegistrationDate DESC, RegistrationId DESC`) are index-backed; other orderings would need per-column cursors |
| RCSI, no NOLOCK | Consistent snapshots without sacrificing correctness for dirty reads |
| Stored procedures for writes | Read-model invariants enforced at the database, not in application code |
| Deterministic generator (no RNG) | Reproducible datasets; identity bases read from the DB; `GenEntity-` prefix scopes reset/clean away from seeds |
| Serialized integration tests | Generator uses explicit identity values + reseeds; parallel classes could race identity allocation |

## Frontend

Single query-state machine in `App.tsx`: search input debounced 350 ms, every
state change aborts the in-flight request (`AbortController`) and refetches one
page. `GridTable` renders headers/filters from `/api/metadata/filters` (no
hard-coded catalog). Cursor dates are passed through verbatim from the previous
response — re-parsing through `Date` would risk precision loss against
`DATETIME2(3)`.