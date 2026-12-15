namespace HighPerformanceGrid.Core.Queries;

/// <summary>
/// Converts raw query-string tokens into a GridQuerySpec:
///   - searchColumns / sort: repeated or comma-separated values,
///     e.g. ?sort=organizationName&amp;sort=-registrationDate  ('-' prefix = descending)
///   - filter: one per parameter, 'Column:Operator[:Value]' (operator case-insensitive),
///     e.g. ?filter=status:Equals:Active&amp;filter=providerId:IsNull
///   - keyset cursor: afterDateUtc + afterRegistrationId together (default ordering only).
/// Syntax errors are collected and thrown as GridQueryValidationException;
/// SEMANTIC rules (known columns, page-size cap, ...) remain the validator's job,
/// so both layers surface through the same HTTP 400 mapping in the API.
/// </summary>
public static class GridQueryRequestParser
{
    public static GridQuerySpec Parse(
        string? search = null,
        IEnumerable<string>? searchColumns = null,
        IEnumerable<string>? sort = null,
        IEnumerable<string>? filter = null,
        int page = 1,
        int pageSize = 20,
        bool includeTotal = false,
        DateTime? afterDateUtc = null,
        long? afterRegistrationId = null)
    {
        var errors = new List<string>();

        var searchColumnsList = FlattenCsv(searchColumns);
        var sorts = ParseSorts(sort, errors);
        var filters = ParseFilters(filter, errors);

        GridKeysetCursor? cursor = null;
        if (afterDateUtc is not null || afterRegistrationId is not null)
        {
            if (afterDateUtc is null || afterRegistrationId is null)
                errors.Add("Keyset cursor requires both 'afterDate' and 'afterRegistrationId'.");
            else
                cursor = new GridKeysetCursor(afterDateUtc.Value, afterRegistrationId.Value);
        }

        if (errors.Count > 0)
            throw new GridQueryValidationException(errors);

        return new GridQuerySpec
        {
            Search = string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
            SearchColumns = searchColumnsList,
            Filters = filters,
            Sorts = sorts,
            Page = page,
            PageSize = pageSize,
            IncludeTotal = includeTotal,
            After = cursor
        };
    }

    private static List<string> FlattenCsv(IEnumerable<string>? tokens)
    {
        var result = new List<string>();
        if (tokens is null)
            return result;

        foreach (var token in tokens)
            result.AddRange(token.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        return result;

    }

    private static List<GridSort> ParseSorts(IEnumerable<string>? tokens, List<string> errors)
    {
        var sorts = new List<GridSort>();
        if (tokens is null)
            return sorts;

        foreach (var token in tokens)
        {
            foreach (var part in token.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var direction = GridSortDirection.Ascending;
                var key = part;

                if (part.StartsWith("-", StringComparison.Ordinal))
                {
                    direction = GridSortDirection.Descending;
                    key = part[1..].Trim();
                }

                if (key.Length == 0)
                {
                    errors.Add($"Sort token '{part}' is malformed; expected 'column' or '-column' for descending.");
                    continue;
                }

                sorts.Add(new GridSort(key, direction));
            }
        }

        return sorts;
    }

    private static List<GridFilter> ParseFilters(IEnumerable<string>? tokens, List<string> errors)
    {
        var filters = new List<GridFilter>();
        if (tokens is null)
            return filters;

        foreach (var token in tokens)
        {
            var parts = token.Split(':', 3);

            if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
            {
                errors.Add($"Filter '{token}' is malformed; expected Column:Operator[:Value].");
                continue;
            }

            var columnKey = parts[0].Trim();
            var operatorName = parts[1].Trim();

            if (!Enum.TryParse(operatorName, ignoreCase: true, out GridFilterOperator parsedOperator))
            {
                errors.Add($"Filter operator '{operatorName}' is not supported; use one of: {string.Join(", ", Enum.GetNames<GridFilterOperator>())}.");
                continue;
            }

            // 'col:Op:' (empty value) normalizes to null so the validator reports
            // the missing value for value-requiring operators.
            var value = parts.Length == 3 && parts[2].Length > 0 ? parts[2] : null;

            filters.Add(new GridFilter(columnKey, parsedOperator, value));
        }

        return filters;
    }
}