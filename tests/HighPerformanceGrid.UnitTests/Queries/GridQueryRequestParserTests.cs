using HighPerformanceGrid.Core.Queries;

namespace HighPerformanceGrid.UnitTests.Queries;

/// <summary>
/// Syntax-level parsing of query-string tokens into a GridQuerySpec.
/// Semantic rules (known columns, limits, value typing) stay in
/// GridQuerySpecValidator and are covered by GridQuerySpecValidatorTests.
/// </summary>
public class GridQueryRequestParserTests
{
    [Fact]
    public void Parse_NoTokens_ProducesDefaultSpec()
    {
        var spec = GridQueryRequestParser.Parse();

        Assert.Null(spec.Search);
        Assert.Empty(spec.SearchColumns);
        Assert.Empty(spec.Filters);
        Assert.Empty(spec.Sorts);
        Assert.Equal(1, spec.Page);
        Assert.Equal(20, spec.PageSize);
        Assert.False(spec.IncludeTotal);
        Assert.Null(spec.After);
    }

    [Fact]
    public void Parse_SearchIsTrimmed_WhitespaceBecomesNull()
    {
        Assert.Equal("Entity", GridQueryRequestParser.Parse(search: "  Entity  ").Search);
        Assert.Null(GridQueryRequestParser.Parse(search: "   ").Search);
        Assert.Null(GridQueryRequestParser.Parse(search: "").Search);
    }

    [Fact]
    public void Parse_SearchColumns_SplitsCommaSeparatedValues()
    {
        var spec = GridQueryRequestParser.Parse(searchColumns: new[] { "mainEntityName, organizationName" });

        Assert.Equal(new[] { "mainEntityName", "organizationName" }, spec.SearchColumns);
    }

    [Fact]
    public void Parse_Sorts_HandlesDescendingPrefix()
    {
        var spec = GridQueryRequestParser.Parse(sort: new[] { "organizationName", "-registrationDate" });

        Assert.Equal(
            new[]
            {
                new GridSort("organizationName", GridSortDirection.Ascending),
                new GridSort("registrationDate", GridSortDirection.Descending)
            },
            spec.Sorts);
    }

    [Fact]
    public void Parse_Sorts_SplitsCommaSeparatedValues()
    {
        var spec = GridQueryRequestParser.Parse(sort: new[] { "-registrationDate,organizationName" });

        Assert.Equal(2, spec.Sorts.Count);
        Assert.Equal("registrationDate", spec.Sorts[0].ColumnKey);
        Assert.Equal(GridSortDirection.Descending, spec.Sorts[0].Direction);
        Assert.Equal("organizationName", spec.Sorts[1].ColumnKey);
        Assert.Equal(GridSortDirection.Ascending, spec.Sorts[1].Direction);
    }

    [Fact]
    public void Parse_MalformedSortToken_CollectsError()
    {
        var ex = Assert.Throws<GridQueryValidationException>(
            () => GridQueryRequestParser.Parse(sort: new[] { "organizationName", "-" }));

        Assert.Single(ex.Errors);
        Assert.Contains("malformed", ex.Errors[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_Filters_ColumnOperatorValue()
    {
        var spec = GridQueryRequestParser.Parse(filter: new[]
        {
            "status:Equals:Active",
            "childCount:GreaterThanOrEqual:5",
            "providerId:IsNull",
            "transactionTotal:LessThan:1000.50"
        });

        Assert.Equal(4, spec.Filters.Count);
        Assert.Equal(new GridFilter("status", GridFilterOperator.Equals, "Active"), spec.Filters[0]);
        Assert.Equal(new GridFilter("childCount", GridFilterOperator.GreaterThanOrEqual, "5"), spec.Filters[1]);
        Assert.Equal(new GridFilter("providerId", GridFilterOperator.IsNull, null), spec.Filters[2]);
        Assert.Equal(new GridFilter("transactionTotal", GridFilterOperator.LessThan, "1000.50"), spec.Filters[3]);
    }

    [Fact]
    public void Parse_FilterOperatorIsCaseInsensitive()
    {
        var spec = GridQueryRequestParser.Parse(filter: new[] { "status:eQuAlS:Active" });

        Assert.Equal(GridFilterOperator.Equals, spec.Filters[0].Operator);
    }

    [Theory]
    [InlineData("status")]                  // no operator or value
    [InlineData("status:")]                 // no operator
    [InlineData(":Equals:Active")]          // no column
    [InlineData("status:Frobnicate:1")]     // unknown operator
    public void Parse_MalformedFilter_CollectsError(string token)
    {
        var ex = Assert.Throws<GridQueryValidationException>(
            () => GridQueryRequestParser.Parse(filter: new[] { token }));

        Assert.NotEmpty(ex.Errors);
    }

    [Fact]
    public void Parse_MultipleMalformedFilters_CollectsAllErrors()
    {
        var ex = Assert.Throws<GridQueryValidationException>(
            () => GridQueryRequestParser.Parse(filter: new[] { "status", "childCount:Bogus:1" }));

        Assert.Equal(2, ex.Errors.Count);
    }

    [Fact]
    public void Parse_EmptyFilterValue_NormalizesToNull()
    {
        var spec = GridQueryRequestParser.Parse(filter: new[] { "status:Equals:" });

        // Validator will report "requires a value" for value-requiring operators.
        Assert.Null(spec.Filters[0].Value);
    }

    [Fact]
    public void Parse_FilterValueMayContainColons()
    {
        var spec = GridQueryRequestParser.Parse(filter: new[] { "notes:Equals:a:b:c" });

        Assert.Equal("a:b:c", spec.Filters[0].Value);
    }

    [Fact]
    public void Parse_KeysetCursor_RequiresBothParts()
    {
        var date = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        var withBoth = GridQueryRequestParser.Parse(afterDateUtc: date, afterRegistrationId: 42);
        Assert.Equal(new GridKeysetCursor(date, 42), withBoth.After);

        Assert.Throws<GridQueryValidationException>(
            () => GridQueryRequestParser.Parse(afterDateUtc: date));
        Assert.Throws<GridQueryValidationException>(
            () => GridQueryRequestParser.Parse(afterRegistrationId: 42));
    }

    [Fact]
    public void Parse_PassesThroughPagingAndTotal()
    {
        var spec = GridQueryRequestParser.Parse(page: 3, pageSize: 50, includeTotal: true);

        Assert.Equal(3, spec.Page);
        Assert.Equal(50, spec.PageSize);
        Assert.True(spec.IncludeTotal);
    }
}