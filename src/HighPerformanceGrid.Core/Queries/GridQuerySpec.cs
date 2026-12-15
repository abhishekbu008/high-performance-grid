namespace HighPerformanceGrid.Core.Queries;

/// <summary>Operators for column filters. IsNull/IsNotNull take no value.</summary>
public enum GridFilterOperator
{
    Equals,
    NotEquals,
    GreaterThan,
    GreaterThanOrEqual,
    LessThan,
    LessThanOrEqual,
    IsNull,
    IsNotNull
}

/// <summary>Sort direction for a grid column.</summary>
public enum GridSortDirection
{
    Ascending,
    Descending
}

/// <summary>
/// A single column filter. ColumnKey must resolve through GridColumnCatalog;
/// Value is parsed according to the column's declared type before it reaches SQL.
/// </summary>
public sealed record GridFilter(string ColumnKey, GridFilterOperator Operator, string? Value);

/// <summary>A single sort rule. ColumnKey must resolve through GridColumnCatalog.</summary>
public sealed record GridSort(string ColumnKey, GridSortDirection Direction);

/// <summary>
/// Keyset pagination cursor for the default ordering
/// (RegistrationDate DESC, RegistrationId DESC): the last row of the previous page.
/// </summary>
public sealed record GridKeysetCursor(DateTime RegistrationDateUtc, long RegistrationId);

/// <summary>
/// Server-side grid query specification. Every element is validated against the
/// column allowlist (GridColumnCatalog) before any SQL is built; no user input
/// ever becomes SQL text - only Dapper parameters.
/// </summary>
public sealed class GridQuerySpec
{
    /// <summary>Global search term (prefix match across the selected searchable columns).</summary>
    public string? Search { get; init; }

    /// <summary>Searchable column keys to search; empty means the catalog's default search columns.</summary>
    public IReadOnlyList<string> SearchColumns { get; init; } = [];

    /// <summary>Column filters (AND-combined).</summary>
    public IReadOnlyList<GridFilter> Filters { get; init; } = [];

    /// <summary>Sort rules; empty means the default ordering (registrationDate desc, registrationId desc).</summary>
    public IReadOnlyList<GridSort> Sorts { get; init; } = [];

    /// <summary>1-based page number (ignored when After is set).</summary>
    public int Page { get; init; } = 1;

    /// <summary>Page size, 1..MaxPageSize (50), enforced by GridQuerySpecValidator.</summary>
    public int PageSize { get; init; } = 20;

    /// <summary>Execute a COUNT(*) alongside the page (optional total).</summary>
    public bool IncludeTotal { get; init; }

    /// <summary>Keyset cursor; when set, keyset pagination replaces OFFSET/FETCH.</summary>
    public GridKeysetCursor? After { get; init; }
}