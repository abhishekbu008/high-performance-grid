using HighPerformanceGrid.Core.Catalog;

namespace HighPerformanceGrid.UnitTests.Catalog;

public class GridColumnCatalogTests
{
    [Theory]
    [InlineData("registrationId")]
    [InlineData("mainEntityName")]
    [InlineData("categoryName")]
    [InlineData("organizationName")]
    [InlineData("providerName")]
    [InlineData("status")]
    [InlineData("registrationDate")]
    [InlineData("childCount")]
    [InlineData("transactionTotal")]
    public void Known_columns_resolve(string key) =>
        Assert.True(GridColumnCatalog.TryGet(key, out _));

    [Fact]
    public void Lookup_is_case_insensitive() =>
        Assert.True(GridColumnCatalog.TryGet("MAINENTITYNAME", out var column) &&
                    column.Key == "mainEntityName");

    [Theory]
    [InlineData("nonexistent")]
    [InlineData("status; DROP TABLE RegistrationGrid--")]
    [InlineData("g.Status")]
    [InlineData("1; --")]
    [InlineData("')] OR '1'='1")]
    public void Unknown_or_injection_keys_do_not_resolve(string key) =>
        Assert.False(GridColumnCatalog.TryGet(key, out _));

    [Fact]
    public void Every_sql_expression_is_a_fixed_g_prefixed_fragment()
    {
        foreach (var column in GridColumnCatalog.All)
        {
            Assert.StartsWith("g.", column.SqlExpression);
            Assert.DoesNotContain("@", column.SqlExpression);   // no parameter placeholders in identifiers
            Assert.DoesNotContain("'", column.SqlExpression);
            Assert.DoesNotContain(" ", column.SqlExpression);
        }
    }

    [Fact]
    public void Default_search_columns_are_all_searchable_and_known()
    {
        Assert.NotEmpty(GridColumnCatalog.DefaultSearchColumns);
        foreach (var key in GridColumnCatalog.DefaultSearchColumns)
        {
            Assert.True(GridColumnCatalog.TryGet(key, out var column), $"{key} must resolve in the catalog");
            Assert.True(column.Searchable);
        }
    }

    [Theory]
    [InlineData("registrationId", "123", true)]
    [InlineData("registrationId", "not-a-number", false)]
    [InlineData("transactionTotal", "99.95", true)]
    [InlineData("transactionTotal", "abc", false)]
    [InlineData("registrationDate", "2026-01-15", true)]
    [InlineData("registrationDate", "yesterday-ish", false)]
    [InlineData("status", "Active", true)]
    public void Value_parsing_follows_column_type(string key, string raw, bool shouldParse)
    {
        Assert.True(GridColumnCatalog.TryGet(key, out var column));
        Assert.Equal(shouldParse, GridColumnCatalog.TryParseValue(column, raw, out _, out _));
    }

    [Fact]
    public void Parsed_int64_value_has_the_right_type()
    {
        Assert.True(GridColumnCatalog.TryGet("registrationId", out var column));
        Assert.True(GridColumnCatalog.TryParseValue(column, "42", out var parsed, out _));
        Assert.IsType<long>(parsed);
        Assert.Equal(42L, parsed);
    }
}