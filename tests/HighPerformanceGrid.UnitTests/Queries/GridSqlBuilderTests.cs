using HighPerformanceGrid.Core.Queries;
using HighPerformanceGrid.Infrastructure.Queries;

namespace HighPerformanceGrid.UnitTests.Queries;

public class GridSqlBuilderTests
{
    [Fact]
    public void Search_value_never_appears_in_sql_text()
    {
        const string attack = "Robert'); DROP TABLE RegistrationGrid;--";
        var (sql, parameters) = GridSqlBuilder.BuildPageQuery(new GridQuerySpec { Search = attack });

        Assert.DoesNotContain("DROP TABLE", sql);
        Assert.DoesNotContain("Robert", sql);
        Assert.Equal(GridSqlBuilder.EscapeLikePattern(attack) + "%", parameters.Get<string>("search0"));
        Assert.Contains("ESCAPE '\\'", sql);
    }

    [Fact]
    public void Like_wildcards_in_search_are_escaped()
    {
        var (sql, parameters) = GridSqlBuilder.BuildPageQuery(new GridQuerySpec { Search = "100%_[x]" });
        Assert.Equal(@"100\%\_\[x\]%", parameters.Get<string>("search0"));
        Assert.Contains("ESCAPE '\\'", sql);
    }

    [Fact]
    public void Escape_like_pattern_handles_backslash() =>
        Assert.Equal(@"a\\b", GridSqlBuilder.EscapeLikePattern(@"a\b"));

    [Fact]
    public void Filter_values_are_parameterized_and_identifiers_come_from_catalog()
    {
        var (sql, parameters) = GridSqlBuilder.BuildPageQuery(new GridQuerySpec
        {
            Filters = [new GridFilter("status", GridFilterOperator.Equals, "Active")]
        });

        Assert.Contains("g.Status = @filter0", sql);
        Assert.Equal("Active", parameters.Get<string>("filter0"));
        Assert.DoesNotContain("Active", sql);
    }

    [Fact]
    public void Injection_in_filter_column_key_throws_instead_of_reaching_sql() =>
        Assert.Throws<InvalidOperationException>(() => GridSqlBuilder.BuildPageQuery(new GridQuerySpec
        {
            Filters = [new GridFilter("status; DROP TABLE RegistrationGrid--", GridFilterOperator.Equals, "x")]
        }));

    [Fact]
    public void Sorts_map_to_fixed_directions_with_id_tiebreaker()
    {
        var (sql, _) = GridSqlBuilder.BuildPageQuery(new GridQuerySpec
        {
            Sorts =
            [
                new GridSort("registrationDate", GridSortDirection.Ascending),
                new GridSort("transactionTotal", GridSortDirection.Descending)
            ]
        });

        Assert.Contains("ORDER BY g.RegistrationDate ASC, g.TransactionTotal DESC, g.RegistrationId DESC", sql);
    }

    [Fact]
    public void Default_ordering_is_newest_first()
    {
        var (sql, _) = GridSqlBuilder.BuildPageQuery(new GridQuerySpec());
        Assert.Contains("ORDER BY g.RegistrationDate DESC, g.RegistrationId DESC", sql);
    }

    [Fact]
    public void Offset_pagination_is_parameterized()
    {
        var (sql, parameters) = GridSqlBuilder.BuildPageQuery(new GridQuerySpec { Page = 3, PageSize = 50 });

        Assert.Contains("OFFSET @pageSkip ROWS FETCH NEXT @pageSizeFetch ROWS ONLY", sql);
        Assert.Equal(100, parameters.Get<int>("pageSkip"));
        Assert.Equal(51, parameters.Get<int>("pageSizeFetch")); // fetch-limit probe: page size + 1
    }

    [Fact]
    public void Keyset_query_uses_seek_predicate_and_probe_fetch_cap()
    {
        var cursor = new GridKeysetCursor(new DateTime(2026, 1, 15, 10, 30, 0), 12345);
        var (sql, parameters) = GridSqlBuilder.BuildPageQuery(new GridQuerySpec { After = cursor, PageSize = 20 });

        // T-SQL requires OFFSET before FETCH; the keyset positions via the
        // cursor predicate, so the offset is a constant 0 and @pageSkip is
        // never bound. The FETCH cap (page size + 1 probe) keeps the page bounded.
        Assert.Contains("OFFSET 0 ROWS FETCH NEXT @pageSizeFetch ROWS ONLY", sql);
        Assert.DoesNotContain("@pageSkip", sql);
        Assert.Equal(21, parameters.Get<int>("pageSizeFetch"));
        Assert.Contains("g.RegistrationDate < @keysetDate", sql);
        Assert.Contains("g.RegistrationId < @keysetId", sql);
        Assert.Equal(cursor.RegistrationId, parameters.Get<long>("keysetId"));
        Assert.Contains("ORDER BY g.RegistrationDate DESC, g.RegistrationId DESC", sql);
    }

    [Fact]
    public void Count_query_shares_the_where_clause_with_the_page_query()
    {
        var spec = new GridQuerySpec
        {
            Search = "Entity-0001",
            Filters = [new GridFilter("status", GridFilterOperator.Equals, "Active")]
        };

        var (pageSql, _) = GridSqlBuilder.BuildPageQuery(spec);
        var (countSql, _) = GridSqlBuilder.BuildCountQuery(spec);

        var pageWhere = ExtractBetween(pageSql, " WHERE ", " ORDER BY ");
        var countWhere = countSql.Substring(countSql.IndexOf(" WHERE ", StringComparison.Ordinal) + " WHERE ".Length);
        Assert.Equal(pageWhere, countWhere);
    }

    [Fact]
    public void Count_query_excludes_keyset_cursor_and_ordering()
    {
        var (countSql, _) = GridSqlBuilder.BuildCountQuery(
            new GridQuerySpec { After = new GridKeysetCursor(new DateTime(2026, 1, 1), 7) });

        Assert.DoesNotContain("keysetDate", countSql);
        Assert.DoesNotContain("ORDER BY", countSql);
        Assert.DoesNotContain("OFFSET", countSql);
    }

    [Fact]
    public void By_id_query_is_parameterized()
    {
        var (sql, parameters) = GridSqlBuilder.BuildByIdQuery(987);
        Assert.Contains("WHERE g.RegistrationId = @registrationId", sql);
        Assert.Equal(987L, parameters.Get<long>("registrationId"));
    }

    private static string ExtractBetween(string text, string start, string end)
    {
        var startIndex = text.IndexOf(start, StringComparison.Ordinal) + start.Length;
        var endIndex = text.IndexOf(end, StringComparison.Ordinal);
        return text[startIndex..endIndex];
    }
}