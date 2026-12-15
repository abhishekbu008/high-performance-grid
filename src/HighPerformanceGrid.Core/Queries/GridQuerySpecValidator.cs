using HighPerformanceGrid.Core.Catalog;

namespace HighPerformanceGrid.Core.Queries;

/// <summary>
/// Validates a GridQuerySpec against the column allowlist and hard limits.
/// Pure function: returns ALL errors (empty list = valid). The API maps a
/// non-empty result to HTTP 400; repositories throw GridQueryValidationException.
/// </summary>
public static class GridQuerySpecValidator
{
    /// <summary>Hard cap on page size - protects the server from huge result sets.</summary>
    public const int MaxPageSize = 50;

    public const int MaxFilters = 20;
    public const int MaxSorts = 5;
    public const int MaxSearchColumns = 10;
    public const int MaxSearchLength = 200;

    public static IReadOnlyList<string> Validate(GridQuerySpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        var errors = new List<string>();

        if (spec.Page < 1)
            errors.Add("Page must be >= 1.");

        if (spec.PageSize < 1 || spec.PageSize > MaxPageSize)
            errors.Add($"PageSize must be between 1 and {MaxPageSize}.");

        if (!string.IsNullOrWhiteSpace(spec.Search) && spec.Search.Length > MaxSearchLength)
            errors.Add($"Search term must not exceed {MaxSearchLength} characters.");

        ValidateSearchColumns(spec, errors);
        ValidateFilters(spec, errors);
        ValidateSorts(spec, errors);
        ValidateKeyset(spec, errors);

        return errors;
    }

    private static void ValidateSearchColumns(GridQuerySpec spec, List<string> errors)
    {
        if (spec.SearchColumns.Count > MaxSearchColumns)
            errors.Add($"At most {MaxSearchColumns} search columns may be specified.");

        foreach (var key in spec.SearchColumns.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!GridColumnCatalog.TryGet(key, out var column) || !column.Searchable)
                errors.Add($"'{key}' is not a known searchable column.");
        }
    }

    private static void ValidateFilters(GridQuerySpec spec, List<string> errors)
    {
        if (spec.Filters.Count > MaxFilters)
            errors.Add($"At most {MaxFilters} filters may be specified.");

        foreach (var filter in spec.Filters)
        {
            if (!GridColumnCatalog.TryGet(filter.ColumnKey, out var column))
            {
                errors.Add($"'{filter.ColumnKey}' is not a known filterable column.");
                continue;
            }

            if (!column.Filterable)
            {
                errors.Add($"'{filter.ColumnKey}' is not filterable.");
                continue;
            }

            if (filter.Operator is GridFilterOperator.IsNull or GridFilterOperator.IsNotNull)
            {
                if (!string.IsNullOrEmpty(filter.Value))
                    errors.Add($"Filter on '{filter.ColumnKey}' with operator {filter.Operator} must not carry a value.");
                continue;
            }

            if (string.IsNullOrEmpty(filter.Value))
            {
                errors.Add($"Filter on '{filter.ColumnKey}' with operator {filter.Operator} requires a value.");
                continue;
            }

            if (!GridColumnCatalog.TryParseValue(column, filter.Value, out _, out var parseError))
                errors.Add(parseError!);
        }
    }

    private static void ValidateSorts(GridQuerySpec spec, List<string> errors)
    {
        if (spec.Sorts.Count > MaxSorts)
            errors.Add($"At most {MaxSorts} sort rules may be specified.");

        foreach (var sort in spec.Sorts)
        {
            if (!GridColumnCatalog.TryGet(sort.ColumnKey, out var column) || !column.Sortable)
                errors.Add($"'{sort.ColumnKey}' is not a known sortable column.");
        }
    }

    private static void ValidateKeyset(GridQuerySpec spec, List<string> errors)
    {
        if (spec.After is null)
            return;

        // Keyset pagination is only defined for the default ordering
        // (RegistrationDate DESC, RegistrationId DESC). Any other sort would
        // break the cursor semantics.
        var isDefaultOrder =
            spec.Sorts.Count == 0 ||
            (spec.Sorts.Count == 2 &&
             spec.Sorts[0] == new GridSort("registrationDate", GridSortDirection.Descending) &&
             spec.Sorts[1] == new GridSort("registrationId", GridSortDirection.Descending));

        if (!isDefaultOrder)
            errors.Add("Keyset pagination requires the default ordering (registrationDate desc, registrationId desc) or no explicit sorts.");
    }
}