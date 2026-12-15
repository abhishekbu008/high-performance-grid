# HighPerformanceGrid — query performance results

Measured with `src/HighPerformanceGrid.Benchmarks` (custom stopwatch harness — no
BenchmarkDotNet, because every scenario is DB-backed and must run through the
production read path `RegistrationGridRepository.QueryAsync`, i.e. the exact SQL
the API issues: allowlisted column catalog, Dapper parameters, RCSI snapshots,
no NOLOCK hints).

- **Environment**: SQL Server in a local Docker container (`hpg-sqlserver`), client on the same machine. Absolute numbers are environment-specific; the *relative* offset-vs-keyset comparison is the point.
- **Datasets**: produced by `HighPerformanceGrid.DataGenerator` (deterministic, self-verified, 0 aggregate mismatches): 101,000 grid rows (1,000 seed + 100,000 generated) and 1,001,000 grid rows (1,000 seed + 1,000,000 generated).
- **Method**: page size 50 (the API's hard cap), 2 warmup iterations (discarded), 10 timed iterations per scenario; keyset walk = 200 consecutive keyset pages per iteration, reported per page.
- **Date**: 2026-12-15 (UTC).

## Results at 101,000 rows

| Scenario | Description | Mean (ms) | Median (ms) | Min (ms) | Max (ms) | P95 (ms) |
|---|---|---:|---:|---:|---:|---:|
| `offset-page1` | OFFSET page 1 of 2,020 + COUNT(*) | 10.85 | 10.81 | 10.38 | 11.76 | 11.76 |
| `offset-middle` | OFFSET page 1,010 of 2,020 + COUNT(*) | 53.61 | 53.49 | 52.53 | 55.87 | 55.87 |
| `offset-deep` | OFFSET last page (2,020) + COUNT(*) | 96.57 | 96.63 | 93.91 | 99.17 | 99.17 |
| `keyset-page` | Keyset seek (default ordering), no COUNT(*) | 0.86 | 0.87 | 0.75 | 1.07 | 1.07 |
| `search-prefix` | Global search `GenEntity-000` (selective prefix) + COUNT(*) | 84.39 | 83.41 | 82.68 | 90.49 | 90.49 |
| `filter-status` | Filter status = 'Active' (~25% of rows) + COUNT(*) | 4.59 | 4.44 | 4.23 | 5.89 | 5.89 |
| `filter-date-range` | Filter registrationDate in a 1-month window + COUNT(*) | 1.89 | 1.86 | 1.75 | 2.05 | 2.05 |
| `sort-name-asc` | Sort mainEntityName ASC, page 1, no COUNT(*) | 13.66 | 13.71 | 13.10 | 13.95 | 13.95 |
| `keyset-walk` | 200 consecutive keyset pages (per page) | 0.86 | 0.85 | 0.84 | 0.94 | 0.94 |

## Results at 1,001,000 rows

| Scenario | Description | Mean (ms) | Median (ms) | Min (ms) | Max (ms) | P95 (ms) |
|---|---|---:|---:|---:|---:|---:|
| `offset-page1` | OFFSET page 1 of 20,020 + COUNT(*) | 84.51 | 83.97 | 83.16 | 87.97 | 87.97 |
| `offset-middle` | OFFSET page 10,010 of 20,020 + COUNT(*) | 552.67 | 548.16 | 542.69 | 567.08 | 567.08 |
| `offset-deep` | OFFSET last page (20,020) + COUNT(*) | 999.50 | 998.14 | 993.44 | 1,009.27 | 1,009.27 |
| `keyset-page` | Keyset seek (default ordering), no COUNT(*) | 0.80 | 0.78 | 0.74 | 0.91 | 0.91 |
| `search-prefix` | Global search `GenEntity-000` (selective prefix) + COUNT(*) | 131.57 | 131.23 | 128.60 | 135.17 | 135.17 |
| `filter-status` | Filter status = 'Active' (~25% of rows) + COUNT(*) | 24.43 | 23.76 | 23.23 | 27.52 | 27.52 |
| `filter-date-range` | Filter registrationDate in a 1-month window + COUNT(*) | 5.96 | 5.87 | 5.60 | 6.51 | 6.51 |
| `sort-name-asc` | Sort mainEntityName ASC, page 1, no COUNT(*) | 90.91 | 88.87 | 87.36 | 106.02 | 106.02 |
| `keyset-walk` | 200 consecutive keyset pages (per page) | 0.85 | 0.85 | 0.83 | 0.87 | 0.87 |

## Findings

1. **Keyset pagination is flat; OFFSET degrades with depth.** Keyset seek costs ~0.85 ms at *both* scales (a B-tree seek + 51-row fetch). OFFSET page latency grows linearly with the page number because SQL Server scans and discards `OFFSET × PageSize` rows: 10.9 → 53.6 → 96.6 ms at 100K (page 1 → middle → last), and 84.5 → 552.7 → 999.5 ms at 1M. Deep-offset vs keyset: **~112× slower at 100K, ~1,176× slower at 1M** — and the gap widens with dataset size, exactly as the theory predicts.
2. **COUNT(*) dominates shallow offset pages at scale.** `offset-page1` at 1M costs 84.5 ms even for the first page — the count query scans the filtered set. Keyset pages skip the count entirely (0.80 ms). This is why the API makes `IncludeTotal` optional and why keyset pages report `HasNextPage` via a probe row instead.
3. **The keyset walk is stable.** 200 consecutive pages per iteration stay at 0.85 ms/page at 1M with a tight spread (0.83–0.87 ms) — no degradation as the cursor moves through the dataset.
4. **Filters behave as indexed.** A selective date-range filter (≈1 month of a 2-year spread) costs 6 ms at 1M; a 25%-selectivity status equality costs 24 ms (large result set → more rows to count and fetch).
5. **Global search was the most expensive read — then fixed.** The 5-column prefix search cost 131 ms at 1M for ~10K matches because one OR branch (`CategoryName`) was unindexed; after adding its index the same scenario measures **35.9 ms** and selective terms answer in 2–18 ms (see "Global search fix" below). Full-text remains the upgrade path where the FT engine exists.
6. **Non-default sorts are viable.** Sorting by `mainEntityName ASC` (a non-leading keyset column) costs 91 ms at 1M — fine for page 1, but deep pages in a non-keyset ordering would still pay OFFSET costs.

## Global search fix (post-Phase 9 investigation, 2026-12-15)

A reported ~1.8 s global search at 1M rows was root-caused with `SET STATISTICS IO`:
the search ORs one `LIKE 'term%'` per searchable column, and `CategoryName` had no
index — so a selective term (1 match) was answered with **13 index scans / 28,460
logical reads (~1.9–2.1 s)**. Adding `IX_RegistrationGrid_CategoryName` makes every
OR branch seekable; SQL Server switches to an index union:

| Query (1,001,000 rows) | Before | After |
|---|---:|---:|
| Selective term `GenEntity-0000123` (1 match), live API | 1,897–2,089 ms | **2–18 ms** |
| Same + `includeTotal` (COUNT) | ~2,000 ms | 7 ms |
| `search-prefix` benchmark scenario (`GenEntity-000` + COUNT, 10 iterations) | 131.57 ms mean | **35.90 ms mean** (median 33.88 / min 33.13 / max 42.20) |
| Paging, scoped search (regression checks) | 3–4 ms | 3–4 ms |

The full suite was re-run after the fix; every other scenario is unchanged within
noise (keyset-page 0.87 ms, keyset-walk 0.82 ms, offset-deep 986 ms).

Known characteristic: a term matching a large share of the table (e.g. `Active`,
~25% of rows) still costs ~2.9 s — the union materializes the whole match set
before the top-N sort. Scope the search via `searchColumns`, or move to full-text
where the engine exists — [`full-text-search.md`](full-text-search.md) (verified:
no FT engine on Linux SQL Server; optional scripts + porting guide included).

## Reproducing

```powershell
# 1. Generate a dataset (e.g. 1,000,000 generated rows; --reset not needed on a clean DB)
dotnet run --project src/HighPerformanceGrid.DataGenerator -- --rows 1000000 --batch-size 10000

# 2. Run the benchmark suite (writes a Markdown table too)
dotnet run --project src/HighPerformanceGrid.Benchmarks -- --markdown results.md

# 3. Restore the seed baseline when done
dotnet run --project src/HighPerformanceGrid.DataGenerator -- --clean
```

Generator fixes landed during this phase (found at 1M scale):
- **Delta-aware verification** — append runs (no `--reset` on a non-empty generated set) now verify against `previouslyGenerated + thisRun.RowCount` instead of failing on the absolute count.
- **`CommandTimeout = 600` on reset/clean deletes** — the ADO.NET default of 30 s expired when deleting ~6.5M rows back to baseline.