# Full-text search — findings & porting guide

## Why this document exists

The "real fix" for slow global search was investigated as a full-text index.
Result: **not possible in this repo's reference environment** (Linux SQL Server
container), so the shipped fix is a B-tree index change that makes the existing
OR-of-prefix-LIKE search fully seekable. This doc records both paths so the
work can be ported to servers that do have the FT engine.

## Verified finding: no FT engine on SQL Server for Linux

Environment: `hpg-sqlserver` container, SQL Server 2022 (16.0.4335.5) on Linux.

- `CREATE FULLTEXT CATALOG` → succeeds (metadata only).
- `CREATE FULLTEXT INDEX ...` → fails: *"Full-Text Search is not installed, or a
  full-text component cannot be loaded."*

The FT engine ships only with SQL Server on Windows. Consequently:

- `database/fulltext/*.sql` is **optional** and is not referenced by
  `database/apply-all.ps1`.
- The API keeps the LIKE-prefix search path.

## The shipped fix: make the OR fully seekable

Global search ORs one prefix-LIKE predicate per searchable column
(`MainEntityName | CategoryName | OrganizationName | ProviderName | Status`).
An OR predicate can only be answered with index seeks when **every** branch has
a usable index. `CategoryName` had none, so the optimizer scanned instead
(measured: 13 index scans / 28,460 logical reads to find a single matching row).

`database/indexes/01_create_indexes.sql` now creates
`IX_RegistrationGrid_CategoryName`. Measured through the live API at
1,001,000 grid rows:

| Query | Before | After |
|---|---:|---:|
| Selective term `GenEntity-0000123` (1 match) | 1,897–2,089 ms | **2–18 ms** |
| … with `includeTotal` (adds COUNT) | ~2,000 ms | 7 ms |
| Dense prefix `GenEntity-000` (9,999 matches) | 9 ms | 38–279 ms |
| Mid-frequency `Organization-014` (~25K matches) | — | 164 ms |
| Degenerate `Active` (~25% of the table) | — | ~2.9 s |
| Paging / scoped search (regression check) | 3–4 ms | 3–4 ms |

Notes:

- Single-run spot measurements; plan cache + parameter sniffing cause variance
  (dense-prefix runs fluctuated 38–484 ms). The pre-fix 9 ms dense number was a
  lucky plan, not a stable baseline.
- Terms matching a large share of the table stay expensive: the index union must
  materialize the whole match set before the top-N sort. Scope the search (UI
  "Search in" dropdown) or consider full-text when such terms are product-critical.

## Porting full-text to a FT-capable server

Targets with the engine: SQL Server on Windows (editions that include FTS) and
Azure SQL Database. Not available: SQL Server on Linux (verified above) and
Azure SQL Edge — check your target's support matrix before porting.

1. Apply `database/fulltext/01_create_fulltext.sql` — catalog + full-text index
   over the five searchable columns, keyed to `PK_RegistrationGrid`, with
   `CHANGE_TRACKING AUTO` so the index follows DML. (The statement syntax was
   accepted by the parser here; only the engine was missing — revalidate on
   your target.)
2. Wait for the initial population (background crawl over ~1M rows) before
   switching queries; until it completes, `CONTAINS` returns incomplete results.
3. Switch `GridSqlBuilder.BuildWhere`: replace the LIKE chain with
   `(CONTAINS(g.MainEntityName, @search0) OR CONTAINS(g.CategoryName, @search1) OR ...)`
   — same allowlist/parameterization contract; each `@searchN` is a CONTAINS
   *condition string* derived from the user's term.
4. Semantics changes to accept and document:
   - **Word-based matching**: hyphens/spaces are word-breakers
     (`GenEntity-0000123` → tokens `GenEntity` + `0000123`).
   - **Prefix search** = trailing `*` (`GenEntity*`); multi-word = phrase in
     double quotes.
   - Case-insensitive by default; LIKE had followed the column collation.
   - Substring *inside* a word still will not match unless it starts at a word
     boundary — true n-gram substring search needs custom word-breakers or an
     external engine (Lucene/Elasticsearch).
5. Condition-string building/escaping is the one part that could **not** be
   validated in this environment — implement and test it against your server
   (quote handling, `*`, and other FT metacharacters in user input).