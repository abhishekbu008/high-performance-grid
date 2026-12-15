using System.Globalization;

namespace HighPerformanceGrid.Core.Catalog;

/// <summary>Declared data type of a grid column; drives filter-value parsing.</summary>
public enum GridColumnType
{
    String,
    Int64,
    Decimal,
    DateTime
}

/// <summary>
/// One allowlisted grid column.
/// SqlExpression is a FIXED internal SQL fragment (always "g.&lt;Column&gt;");
/// it is never derived from user input. The public Key is the only part
/// clients may reference.
/// </summary>
public sealed record GridColumnDefinition(
    string Key,
    string SqlExpression,
    GridColumnType Type,
    bool Searchable,
    bool Sortable,
    bool Filterable);

/// <summary>
/// The strict allowlist of every column the grid API accepts.
/// Security contract:
///  - Sort/filter/search SQL fragments come ONLY from this catalog.
///  - Unknown keys (including injection attempts) fail lookup here.
///  - Values are always bound as Dapper parameters, never inlined.
/// </summary>
public static class GridColumnCatalog
{
    public static readonly IReadOnlyList<GridColumnDefinition> All =
    [
        // key, fixed SQL fragment, type, searchable, sortable, filterable
        new("registrationId",   "g.RegistrationId",    GridColumnType.Int64,    false, true,  true),
        new("mainEntityId",     "g.MainEntityId",      GridColumnType.Int64,    false, true,  true),
        new("organizationId",   "g.OrganizationId",    GridColumnType.Int64,    false, true,  true),
        new("providerId",       "g.ProviderId",       GridColumnType.Int64,    false, true,  true),
        new("categoryId",       "g.CategoryId",       GridColumnType.Int64,    false, true,  true),
        new("mainEntityName",   "g.MainEntityName",   GridColumnType.String,    true,  true,  true),
        new("categoryName",     "g.CategoryName",     GridColumnType.String,    true,  true,  true),
        new("organizationName", "g.OrganizationName", GridColumnType.String,    true,  true,  true),
        new("providerName",     "g.ProviderName",     GridColumnType.String,    true,  true,  true),
        new("status",           "g.Status",           GridColumnType.String,    true,  true,  true),
        new("registrationDate", "g.RegistrationDate", GridColumnType.DateTime,  false, true,  true),
        new("childCount",       "g.ChildCount",       GridColumnType.Int64,    false, true,  true),
        new("transactionTotal", "g.TransactionTotal", GridColumnType.Decimal,   false, true,  true),
    ];

    /// <summary>Columns used by global search when the client does not pick specific ones.</summary>
    public static readonly IReadOnlyList<string> DefaultSearchColumns =
        ["mainEntityName", "categoryName", "organizationName", "providerName", "status"];

    private static readonly Dictionary<string, GridColumnDefinition> ByKey =
        All.ToDictionary(c => c.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Case-insensitive allowlist lookup. Fails for anything not declared here.</summary>
    public static bool TryGet(string key, out GridColumnDefinition column)
    {
        if (ByKey.TryGetValue(key, out var found))
        {
            column = found;
            return true;
        }

        // Callers must check the bool result before using 'column'.
        column = null!;
        return false;
    }

    /// <summary>
    /// Parses a raw filter value into the column's declared type.
    /// Returns false with a human-readable error when parsing fails; the
    /// validator surfaces this as an HTTP 400 - the value never reaches SQL.
    /// </summary>
    public static bool TryParseValue(GridColumnDefinition column, string raw, out object? parsed, out string? error)
    {
        parsed = null;
        error = null;

        switch (column.Type)
        {
            case GridColumnType.String:
                parsed = raw;
                return true;

            case GridColumnType.Int64:
                if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longValue))
                {
                    parsed = longValue;
                    return true;
                }
                error = $"Value '{raw}' for column '{column.Key}' is not a valid 64-bit integer.";
                return false;

            case GridColumnType.Decimal:
                if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var decimalValue))
                {
                    parsed = decimalValue;
                    return true;
                }
                error = $"Value '{raw}' for column '{column.Key}' is not a valid decimal number.";
                return false;

            case GridColumnType.DateTime:
                if (DateTime.TryParse(raw, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dateTimeValue))
                {
                    parsed = dateTimeValue;
                    return true;
                }
                error = $"Value '{raw}' for column '{column.Key}' is not a valid date/time.";
                return false;

            default:
                error = $"Column '{column.Key}' has an unsupported type.";
                return false;
        }
    }
}