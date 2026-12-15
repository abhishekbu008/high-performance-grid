namespace HighPerformanceGrid.Core.Results;

/// <summary>
/// Server-side pagination envelope. TotalCount is optional (IncludeTotal);
/// HasNextPage falls back to "full page implies maybe more" when no total
/// was requested, avoiding the COUNT(*) cost on large tables.
/// </summary>
public sealed class PagedResult<T>
{
    public required IReadOnlyList<T> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public long? TotalCount { get; init; }

    public bool HasNextPage =>
        TotalCount.HasValue
            ? (long)Page * PageSize < TotalCount.Value
            : Items.Count == PageSize;
}