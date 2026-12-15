# Porting playbook — applying the grid optimizations to other tables

How to carry the HighPerformanceGrid POC's patterns into other data grids
with complex joins, filtering, searching, and sorting. Every claim here is
backed by a measured artifact in this repo — see
[`performance-results.md`](performance-results.md) and
[`full-text-search.md`](full-text-search.md).

## Core principle

The POC's speed does not come from clever SQL — it comes from **moving work
out of read time**. For "complex joins" specifically, the answer is never a
smarter join; it is **no join at read time**: a denormalized read model
(one row per grid row) maintained transactionally.
[`03_join_explosion_demo.sql`](../database/schema/03_join_explosion_demo.sql)
is the proof artifact: joining registrations × children × transactions ×
reference tables multiplies rows and defeats indexes.

Everything else (allowlist, keyset paging, index rules, probe row) follows
from that decision and keeps every read bounded, parameterized, and
index-backed.

## What ports where

| POC artifact | Role when porting |
|---|---|
| `RegistrationGrid` table + `02_rebuild_registration_grid.sql` | Template for a per-grid read model + rebuild script with consistency assertions |
| `database/procedures/01–03` | Template for maintenance procs: one transaction, rowcount assertions, delta aggregates, THROW codes |
| `GridColumnCatalog` | Per-grid instance: sortable/filterable/searchable columns → fixed SQL fragments |
| `GridSqlBuilder` / parser / validator | **Generalize**: parameterize by catalog + table + DTO; the logic is grid-agnostic |
| `RegistrationGridRepository` (probe row, optional COUNT, keyset) | Template for the generic paged read path |
| `DataGenerator` profiles | Per-table deterministic generator with prefix-scoped names |
| `Benchmarks` `ScenarioSet` | Per-grid scenarios run through the production read path |
| `database/indexes/01_create_indexes.sql` | Per-grid index set + the OR-branch audit (step 7) |
| Frontend `App.tsx` query state machine | Per-grid UI: debounced search, AbortController, metadata-driven headers |

## Per-table playbook

### 0. Profile before designing

Get the naive query's baseline at target scale with `SET STATISTICS IO` and
the actual plan. The search fix is the template: a 1.8 s query became
"13 index scans / 28,460 logical reads for 1 matching row" — a number you
can only see by measuring. Do this before choosing a strategy.

### 1. Define the grain

One grid row = exactly one business entity (1 registration, 1 order, 1
claim…). The read model is **1:1 with that grain** — no fan-out, no
`DISTINCT`, no query-time aggregation.

### 2. Choose the read strategy

| Situation | Strategy |
|---|---|
| Few selective joins, small dimensions, modest scale | Direct indexed join — don't over-engineer |
| Fan-out joins, query-time aggregates, multiple reference lookups, 100K+ rows | **Denormalized read model** (the POC pattern) |
| Middle ground | Precomputed columns on the base table, maintained by procs |

Read-model costs are real: storage duplication, maintenance procedures,
staleness risk, schema-change propagation. Pay them only when step 0 says
you must.

### 3. Build the read model

Copy the `RegistrationGrid` shape:

- Identity/source columns.
- **Denormalized display names** — reference tables never appear in a grid
  query.
- **Delta-precomputed aggregates** (`ChildCount`, `TransactionTotal`) —
  never `COUNT`/`SUM` at read time.

Write a rebuild script with consistency assertions, modeled on
`database/seed/02_rebuild_registration_grid.sql`.

### 4. Maintenance = stored procedures, one transaction

The invariant that matters: **the grid-row rowcount assertion rolls back the
source update** — a write can never succeed while leaving the grid
inconsistent. Template (from [`read-model-maintenance.md`](read-model-maintenance.md)):

```
SET XACT_ABORT ON;
BEGIN TRY
    BEGIN TRANSACTION;
        <validate inputs>            -- THROW 500xx
        <check FK existence>         -- THROW 501xx/502xx
        <update source table>
        IF @@ROWCOUNT <> 1 THROW ...
        <update grid row>
        IF @@ROWCOUNT <> 1 THROW ... -- rolls back the source update!
    COMMIT;
END TRY
BEGIN CATCH
    ROLLBACK;
    THROW;                           -- preserves error identity for the API
END CATCH
```

Rules:

- Aggregates are **delta-based**: insert adds, update swaps old/new, delete
  subtracts — never recompute an entity's whole history.
- Child tables get covering indexes (`(MainEntityId) INCLUDE (Amount)`) so
  the read side of each delta is index-only.
- Parent renames fan out (`usp_MainEntity_Update` touches every grid row of
  the entity).
- Map THROW codes → HTTP 400 at the API boundary.

### 5. Query surface = per-grid allowlist catalog + generic builder

The main refactoring opportunity when going multi-table: `GridColumnCatalog`
is per-grid, but the builder/parser/validator logic is generic. Parameterize
by catalog + table + DTO mapping and each new grid becomes a catalog
definition, not new SQL infrastructure.

Non-negotiables that port verbatim:

- User input never becomes SQL text — Dapper parameters only; SQL fragments
  are internal constants resolved through the allowlist.
- Bind `DateTime` as `DbType.DateTime2` — legacy `DbType.DateTime` rounds to
  1/300 s and silently duplicates keyset cursor rows.
- Probe row: fetch `PageSize + 1`; the extra row sets `HasNextPage` exactly
  (an unbounded keyset query once returned 986 rows for `pageSize=2`).
- `OFFSET 0 ROWS` is mandatory before `FETCH` in T-SQL (error 153).
- `HasNextPage` is producer-set — a computed `Page * PageSize < TotalCount`
  can never be right for keyset pages.

### 6. Pagination

- The default ordering must be **index-backed with a unique tiebreaker** —
  the `(RegistrationDate DESC, RegistrationId DESC)` pattern (indexed date +
  PK).
- Keyset for deep browsing / infinite scroll (flat ~0.85 ms at 1M rows);
  OFFSET for shallow jump-to-page UIs (deep pages ~1 s at 1M rows).
- `includeTotal` optional — COUNT dominates shallow offset pages at scale.
- Keyset on default ordering only, unless you build per-column cursors with
  their own indexes.

### 7. Indexes per pattern — and audit every OR branch

The lesson from the 1.8 s search fix, and the one most likely to bite on a
new table:

- **Every search OR branch needs an index.** One unindexed branch
  (`CategoryName`) turned a 1-match query into 13 scans / 28,460 logical
  reads (~2 s). When a searchable column is added to a grid's catalog, add
  its index in the same change.
- Composites: equality columns before range/sort columns.
- Covering `INCLUDE` for hot pages — answer from the index alone.
- Prefix search only — `'%term'` cannot seek. Set product expectations early.
- Write amplification: the grid receives maintenance updates, so keep the
  index count modest and prefer `INCLUDE` over `KEY` columns that change.

### 8. Search UX and escalation

- Port column-scoped search (`searchColumns`): turns a degenerate global
  search into a scoped one (measured: 4–40 ms).
- Accept that a term matching a large share of the table (e.g. `Active` at
  ~25% of rows) stays expensive even when fully indexed — the index union
  must materialize the whole match set before the top-N sort.
- Full-text is the escalation path **only where the FT engine exists**
  (Windows SQL Server / Azure SQL Database; verified absent on Linux SQL
  Server). Porting guide: [`full-text-search.md`](full-text-search.md) —
  including the one part that could not be validated here: CONTAINS
  condition-string escaping must be tested on the target server.

### 9. Verify at scale, every time

- Per-table deterministic generator with prefix-scoped names so
  `--reset`/`--clean` never touch seed rows.
- Benchmarks **through the production read path** (`ScenarioSet` →
  `QueryAsync`) — not hand-written probes.
- Use the harness, not spot measurements: dense-prefix spot runs fluctuated
  38–484 ms from plan-cache effects, while the 10-iteration harness gave a
  stable 35.9 ms.
- Consistency assertions after rebuild and after maintenance tests.
- Re-run the full suite after every change (the index fix: search 131.6 →
  35.9 ms, every other scenario unchanged within noise).

## Hard-won gotchas

1. Unindexed OR branch → scans. Audit every catalog change (step 7).
2. Degenerate common search terms stay slow → scope or full-text.
3. Plan variance / parameter sniffing → measure with the harness.
4. COUNT dominates shallow offset pages → make it optional.
5. Deep OFFSET ≈ 1 s at 1M rows while keyset is flat → keyset for deep
   browsing.
6. Dapper `DateTime` rounds to 1/300 s → bind `DateTime2` or keyset cursors
   duplicate rows.
7. Unbounded keyset without a FETCH cap returned 986 rows for `pageSize=2`
   → probe-row design.
8. `Page * PageSize < TotalCount` can never be right for keyset pages →
   producer-set `HasNextPage`.
9. The frontend must pass cursor dates through verbatim — re-parsing through
   `Date` risks the same precision loss.
10. FT engine availability is platform-dependent — verify before promising
    substring search.

## Recommended order

1. Pick the most join-heavy grid; profile the naive query at target scale.
2. Define the grain → read model + rebuild script + consistency assertions.
3. Generalize the builder; define the new grid's catalog.
4. Indexes per query pattern, with the OR-branch audit.
5. Maintenance procedures with the rollback invariant.
6. Keyset + probe row + optional total.
7. Benchmarks through the production path; regression suite.
8. Escalations (search scoping UI, full-text) only where measurements demand
   them.