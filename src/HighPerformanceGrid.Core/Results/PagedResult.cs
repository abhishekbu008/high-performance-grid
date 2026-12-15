namespace HighPerformanceGrid.Core.Results;

/// <summary>
/// Server-side pagination envelope. TotalCount is optional (IncludeTotal).
/// HasNextPage is set by the producer using a fetch-limit probe: the page
/// query asks for PageSize + 1 rows; if the extra row comes back there is
/// more beyond this page and it is trimmed before serialization. Exact for
/// both OFFSET/FETCH and keyset seeks, and independent of COUNT(*).
/// </summary>
public sealed class PagedResult<T>
{
    public required IReadOnlyList<T> Items { get; init; }
    public required int Page { get; init; }
    public required int PageSize { get; init; }
    public long? TotalCount { get; init; }
    public required bool HasNextPage { get; init; }
}