using System.Data;
using System.Text;
using Dapper;
using HighPerformanceGrid.Core.Catalog;
using HighPerformanceGrid.Core.Queries;

namespace HighPerformanceGrid.Infrastructure.Queries;

/// <summary>
/// Builds fully parameterized SQL for grid queries against the
/// RegistrationGrid read model.
///
/// SECURITY CONTRACT:
///  - Column identifiers in SQL come ONLY from GridColumnCatalog.SqlExpression
///    (fixed internal fragments); unknown keys throw InvalidOperationException.
///  - Every user-supplied value is bound as a Dapper parameter - never concatenated.
///  - LIKE patterns are escaped (%, _, [, ], \) and used with ESCAPE '\'.
/// </summary>
internal static class GridSqlBuilder
{
    private const string SelectColumns =
        "g.RegistrationId, g.MainEntityId, g.OrganizationId, g.ProviderId, g.CategoryId, " +
        "g.MainEntityName, g.CategoryName, g.OrganizationName, g.ProviderName, " +
        "g.Status, g.RegistrationDate, g.ChildCount, g.TransactionTotal";

    private const string DefaultOrderBy = "g.RegistrationDate DESC, g.RegistrationId DESC";

    /// <summary>Page query: SELECT + WHERE + ORDER BY + (OFFSET/FETCH | keyset seek).</summary>
    public static (string Sql, DynamicParameters Parameters) BuildPageQuery(GridQuerySpec spec)
    {
        var parameters = new DynamicParameters();
        var where = BuildWhere(spec, parameters, includeKeyset: true);

        var sql = new StringBuilder()
            .Append("SELECT ").Append(SelectColumns)
            .Append(" FROM dbo.RegistrationGrid g");

        if (where.Length > 0)
            sql.Append(" WHERE ").Append(where);

        sql.Append(" ORDER BY ").Append(BuildOrderBy(spec));

        // Fetch one row beyond the page so the repository can report
        // HasNextPage exactly (fetch-limit probe) - for BOTH pagination modes.
        // T-SQL requires OFFSET before FETCH, so keyset seeks use OFFSET 0;
        // the cursor predicate in WHERE does the actual positioning. Without
        // the FETCH cap, a keyset query returns every row after the cursor.
        if (spec.After is null)
        {
            sql.Append(" OFFSET @pageSkip ROWS FETCH NEXT @pageSizeFetch ROWS ONLY");
            parameters.Add("pageSkip", (spec.Page - 1) * spec.PageSize);
        }
        else
        {
            sql.Append(" OFFSET 0 ROWS FETCH NEXT @pageSizeFetch ROWS ONLY");
        }

        parameters.Add("pageSizeFetch", spec.PageSize + 1);

        return (sql.ToString(), parameters);
    }

    /// <summary>
    /// Count query for IncludeTotal. Reflects search/filters but NOT the
    /// keyset cursor position (total = rows matching filters, not "remaining").
    /// </summary>
    public static (string Sql, DynamicParameters Parameters) BuildCountQuery(GridQuerySpec spec)
    {
        var parameters = new DynamicParameters();
        var where = BuildWhere(spec, parameters, includeKeyset: false);

        var sql = new StringBuilder("SELECT COUNT(*) FROM dbo.RegistrationGrid g");
        if (where.Length > 0)
            sql.Append(" WHERE ").Append(where);

        return (sql.ToString(), parameters);
    }

    /// <summary>Single-row fetch by primary key.</summary>
    public static (string Sql, DynamicParameters Parameters) BuildByIdQuery(long registrationId)
    {
        var parameters = new DynamicParameters();
        parameters.Add("registrationId", registrationId);
        return ($"SELECT {SelectColumns} FROM dbo.RegistrationGrid g WHERE g.RegistrationId = @registrationId", parameters);
    }

    private static string BuildWhere(GridQuerySpec spec, DynamicParameters parameters, bool includeKeyset)
    {
        var predicates = new List<string>();

        // 1) Global search: prefix match (index-friendly) across searchable columns.
        if (!string.IsNullOrWhiteSpace(spec.Search))
        {
            var columns = ResolveSearchColumns(spec);
            var clauses = new List<string>();
            for (var i = 0; i < columns.Count; i++)
            {
                var name = $"search{i}";
                clauses.Add($"{columns[i].SqlExpression} LIKE @{name} ESCAPE '\\'");
                parameters.Add(name, EscapeLikePattern(spec.Search!) + "%");
            }
            predicates.Add("(" + string.Join(" OR ", clauses) + ")");
        }

        // 2) Column filters (AND-combined).
        for (var i = 0; i < spec.Filters.Count; i++)
            predicates.Add(BuildFilterPredicate(spec.Filters[i], parameters, i));

        // 3) Keyset cursor: with DESC ordering we keep everything strictly
        //    BEFORE the last seen row (date, then id as tie-breaker).
        if (includeKeyset && spec.After is { } cursor)
        {
            predicates.Add("(g.RegistrationDate < @keysetDate OR (g.RegistrationDate = @keysetDate AND g.RegistrationId < @keysetId))");
            // DateTime2 explicitly: Dapper's default DateTime binding is the legacy
            // DATETIME type (1/300s rounding), which would corrupt the cursor against
            // DATETIME2(3) columns and re-include the cursor row on the next page.
            parameters.Add("keysetDate", cursor.RegistrationDateUtc, DbType.DateTime2);
            parameters.Add("keysetId", cursor.RegistrationId);
        }

        return string.Join(" AND ", predicates);
    }

    private static IReadOnlyList<GridColumnDefinition> ResolveSearchColumns(GridQuerySpec spec)
    {
        if (spec.SearchColumns.Count == 0)
            return GridColumnCatalog.DefaultSearchColumns.Select(key => GetColumn(key, requireSearchable: true)).ToList();

        return spec.SearchColumns.Select(key => GetColumn(key, requireSearchable: true)).ToList();
    }

    private static string BuildFilterPredicate(GridFilter filter, DynamicParameters parameters, int index)
    {
        if (!GridColumnCatalog.TryGet(filter.ColumnKey, out var column))
            throw new InvalidOperationException($"Unknown filter column '{filter.ColumnKey}'. Validation must run first.");

        var expression = column.SqlExpression;

        switch (filter.Operator)
        {
            case GridFilterOperator.IsNull:
                return $"{expression} IS NULL";
            case GridFilterOperator.IsNotNull:
                return $"{expression} IS NOT NULL";
        }

        if (!GridColumnCatalog.TryParseValue(column, filter.Value!, out var value, out _))
            throw new InvalidOperationException($"Unparseable filter value for '{filter.ColumnKey}'. Validation must run first.");

        var name = $"filter{index}";
        // DateTime columns bind as DateTime2 for the same precision reason as the keyset cursor.
        parameters.Add(name, value, column.Type == GridColumnType.DateTime ? DbType.DateTime2 : null);

        var sqlOperator = filter.Operator switch
        {
            GridFilterOperator.Equals => "=",
            GridFilterOperator.NotEquals => "<>",
            GridFilterOperator.GreaterThan => ">",
            GridFilterOperator.GreaterThanOrEqual => ">=",
            GridFilterOperator.LessThan => "<",
            GridFilterOperator.LessThanOrEqual => "<=",
            _ => throw new ArgumentOutOfRangeException(nameof(filter), filter.Operator, "Unsupported filter operator.")
        };

        return $"{expression} {sqlOperator} @{name}";
    }

    private static string BuildOrderBy(GridQuerySpec spec)
    {
        if (spec.After is not null || spec.Sorts.Count == 0)
            return DefaultOrderBy;

        var clauses = new List<string>(spec.Sorts.Count + 1);
        var hasRegistrationId = false;

        foreach (var sort in spec.Sorts)
        {
            var column = GetColumn(sort.ColumnKey);
            if (string.Equals(column.Key, "registrationId", StringComparison.OrdinalIgnoreCase))
                hasRegistrationId = true;

            var direction = sort.Direction == GridSortDirection.Ascending ? "ASC" : "DESC";
            clauses.Add($"{column.SqlExpression} {direction}");
        }

        // Deterministic tie-breaker so OFFSET pages never repeat or skip rows.
        if (!hasRegistrationId)
            clauses.Add("g.RegistrationId DESC");

        return string.Join(", ", clauses);
    }

    private static GridColumnDefinition GetColumn(string key, bool requireSearchable = false)
    {
        if (!GridColumnCatalog.TryGet(key, out var column) || (requireSearchable && !column.Searchable))
            throw new InvalidOperationException(
                $"Unknown or non-searchable column '{key}'. Validation must run before SQL building.");

        return column;
    }

    /// <summary>
    /// Escapes T-SQL LIKE wildcards (%, _, [, ]) and the escape character itself
    /// (\) so user input is matched literally. Used with ESCAPE '\'.
    /// </summary>
    public static string EscapeLikePattern(string value)
    {
        if (string.IsNullOrEmpty(value))
            return value;

        var sb = new StringBuilder(value.Length + 8);
        foreach (var c in value)
        {
            if (c is '%' or '_' or '[' or ']' or '\\')
                sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }
}