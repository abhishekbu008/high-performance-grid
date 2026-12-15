# Performance testing

Two tools, one workflow: generate a deterministic dataset, measure the
production read path, restore the baseline.

## 1. Data — `src/HighPerformanceGrid.DataGenerator`

Deterministic by construction (modular arithmetic, no RNG): same inputs produce
identical rows, and exactly one `MainEntity` per registration keeps grid
aggregates consistent. Loads via `SqlBulkCopy` (`KeepIdentity`), then
`DBCC CHECKIDENT ... RESEED` (KeepIdentity doesn't advance seeds) and
self-verifies (generated counts, grid:registration 1:1, zero aggregate
mismatches).

| Flag | Meaning |
|---|---|
| `--profile 100k\|1m\|5m\|10m` | Row-count presets (100k default; case-insensitive) |
| `--rows <n>` | Custom row count (overrides profile; label becomes `custom`) |
| `--batch-size <n>` | Rows per SqlBulkCopy batch (default 50,000) |
| `--reset` | Delete previously generated rows first (FK-safe order) |
| `--clean` | Delete generated rows and exit (restore seed baseline) |
| `--connection <cs>` | Connection override (else `HPG_SQL_CONNECTION` / `.env`) |

Generated rows are scoped by the `GenEntity-` name prefix, so reset/clean never
touch seed data. Append runs (no `--reset` on a non-empty generated set) are
supported and verified delta-aware. Exit codes: 0 success, 1 runtime error,
2 usage error.

Scale reference (dev container): 100K registrations (650K total rows) ≈ 25–35 s;
900K appended onto 100K ≈ 5.5 min at ~18K rows/s. Reset/clean on the 1M dataset
deletes ~6.5M rows in ~4 min (the generator sets `CommandTimeout = 600` for
these deletes — the ADO.NET 30 s default is too short).

## 2. Measurement — `src/HighPerformanceGrid.Benchmarks`

Custom stopwatch harness (no BenchmarkDotNet): every scenario runs through
`RegistrationGridRepository.QueryAsync` — the exact SQL the API issues.
Per scenario: 2 warmup iterations (discarded) + 10 timed iterations; reports
mean/median/min/max/p95. The keyset-walk scenario runs 200 consecutive keyset
pages per iteration and reports per-page latency.

| Flag | Meaning |
|---|---|
| `--iterations <n>` / `--warmup <n>` | Sample sizes (defaults 10 / 2) |
| `--keyset-pages <n>` | Pages per keyset-walk iteration (default 200) |
| `--scenario <name>` | Substring filter on scenario names |
| `--markdown <path>` | Also write a Markdown results table |

Scenarios: `offset-page1` / `offset-middle` / `offset-deep` (with COUNT),
`keyset-page`, `keyset-walk`, `search-prefix` (skipped when no generated rows
exist), `filter-status`, `filter-date-range`, `sort-name-asc`. Page size is
always 50 (the API cap).

## 3. Workflow

```powershell
dotnet run --project src\HighPerformanceGrid.DataGenerator -- --rows 1000000 --batch-size 10000
dotnet run --project src\HighPerformanceGrid.Benchmarks -- --markdown results.md
dotnet run --project src\HighPerformanceGrid.DataGenerator -- --clean
```

## 4. Interpreting results

- **Environment matters**: these numbers come from a local Docker container on
  a developer machine. Treat absolute values as indicative; treat *ratios*
  (offset vs keyset, page-depth scaling) as the durable signal.
- The headline result — keyset flat at ~0.85 ms while deep OFFSET grows to
  ~1 s at 1M rows (~1,176×) — is a structural property of the two access
  patterns, not of this hardware.
- Full tables, methodology notes and findings:
  [`performance-results.md`](performance-results.md).