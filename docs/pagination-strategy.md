# Pagination strategy

Two modes, one repository, both bounded by the probe-row rule below.

## OFFSET/FETCH mode

```sql
ORDER BY <sorts or default>
OFFSET (@pageSize * (@page - 1)) ROWS FETCH NEXT @pageSizeFetch ROWS ONLY
```

- Page number is 1-based; `pageSize` 1–50 (API cap).
- Cost grows linearly with page position: SQL Server scans and discards
  `OFFSET × PageSize` rows. Measured at 1M rows: page 1 = 84.5 ms (COUNT
  dominates), middle = 552.7 ms, last = 999.5 ms.
- Fine for shallow browsing and "jump to page N" UIs; degrades predictably with
  depth and dataset size.

## Keyset (cursor) mode

Default ordering: `RegistrationDate DESC, RegistrationId DESC`. The cursor is
the last row of the previous page (`afterDate` + `afterId`, **both required** —
the parser rejects a half cursor):

```sql
WHERE (RegistrationDate < @afterDate)
   OR (RegistrationDate = @afterDate AND RegistrationId < @afterId)
ORDER BY RegistrationDate DESC, RegistrationId DESC
OFFSET 0 ROWS FETCH NEXT @pageSizeFetch ROWS ONLY
```

- Pure B-tree seek on `IX_RegistrationGrid_RegistrationDate` (the clustered PK
  supplies `RegistrationId` as tiebreaker): **0.85 ms flat at 1M rows**, stable
  across a 200-page walk (0.83–0.87 ms spread).
- **Default ordering only** — the validator rejects a cursor combined with
  custom sorts. Per-column cursors for other orderings would need their own
  indexes and comparison semantics.
- Keyset pages report `Page = 1` (a cursor has no meaningful page number);
  `HasNextPage` is exact via the probe row.
- The `OFFSET 0 ROWS` clause is required: T-SQL mandates OFFSET before FETCH
  (SQL error 153 otherwise).

## The probe row (both modes)

Queries fetch `PageSize + 1` rows. The extra row is discarded, but its
existence sets `HasNextPage` **exactly** — no COUNT needed, no "full page
implies maybe more" guesswork. This was a real bug fix: unbounded keyset
queries once returned 986 rows for `pageSize=2` (no FETCH cap). Related fix:
`PagedResult.HasNextPage` became a producer-set `required init` property —
the old computed `Page * PageSize < TotalCount` can never be right for keyset
pages reporting `Page = 1`.

## COUNT(*) semantics

`includeTotal=true` runs `COUNT(*)` with the same WHERE clause (search +
filters, excluding the keyset cursor). At scale COUNT dominates shallow offset
pages (84.5 ms at 1M for page 1) — hence optional, and keyset flows skip it.

## DateTime precision pitfall (fixed)

Columns are `DATETIME2(3)`. Dapper binds `DateTime` as legacy `DbType.DateTime`
(1/300 s rounding) — a cursor value would round *up* and re-include the cursor
row, duplicating it on every page. `GridSqlBuilder` binds `keysetDate` and all
DateTime filter values as `DbType.DateTime2`. The frontend passes cursor dates
through verbatim (ISO string from the previous response) — re-parsing through
`Date` would risk the same precision loss.

## When to use which

| Situation | Mode |
|---|---|
| First page / shallow jumps, total count wanted | OFFSET + `includeTotal` |
| "Load more" / infinite scroll / deep browsing | Keyset |
| Filtering + sorting on non-default columns | OFFSET (keyset is default-ordering only) |

## Measured comparison (full tables in [`performance-results.md`](performance-results.md))

| Dataset | Deep OFFSET page | Keyset page | Ratio |
|---|---:|---:|---:|
| 101,000 rows | 96.6 ms | 0.86 ms | ~112× |
| 1,001,000 rows | 999.5 ms | 0.80 ms | ~1,250× |

The gap widens with dataset size — exactly as OFFSET's scan-and-discard
complexity predicts.