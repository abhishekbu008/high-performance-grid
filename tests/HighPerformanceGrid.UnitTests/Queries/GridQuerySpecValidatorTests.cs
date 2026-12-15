using HighPerformanceGrid.Core.Queries;

namespace HighPerformanceGrid.UnitTests.Queries;

public class GridQuerySpecValidatorTests
{
    [Fact]
    public void Default_spec_is_valid() =>
        Assert.Empty(GridQuerySpecValidator.Validate(new GridQuerySpec()));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(51)]
    [InlineData(1000)]
    public void PageSize_outside_1_to_50_is_rejected(int pageSize)
    {
        var errors = GridQuerySpecValidator.Validate(new GridQuerySpec { PageSize = pageSize });
        Assert.Contains(errors, e => e.Contains("PageSize"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    public void PageSize_within_bounds_is_accepted(int pageSize) =>
        Assert.Empty(GridQuerySpecValidator.Validate(new GridQuerySpec { PageSize = pageSize }));

    [Fact]
    public void Page_below_one_is_rejected() =>
        Assert.Contains(GridQuerySpecValidator.Validate(new GridQuerySpec { Page = 0 }),
            e => e.Contains("Page"));

    [Fact]
    public void Unknown_search_column_is_rejected() =>
        Assert.Contains(GridQuerySpecValidator.Validate(new GridQuerySpec { SearchColumns = ["nonexistent"] }),
            e => e.Contains("nonexistent"));

    [Fact]
    public void Non_searchable_column_in_search_columns_is_rejected() =>
        Assert.Contains(GridQuerySpecValidator.Validate(new GridQuerySpec { SearchColumns = ["registrationId"] }),
            e => e.Contains("registrationId"));

    [Fact]
    public void Unknown_filter_column_is_rejected() =>
        Assert.Contains(
            GridQuerySpecValidator.Validate(new GridQuerySpec
            {
                Filters = [new GridFilter("status; DROP TABLE x--", GridFilterOperator.Equals, "Active")]
            }),
            e => e.Contains("not a known filterable column"));

    [Fact]
    public void Typed_filter_value_is_validated() =>
        Assert.Contains(
            GridQuerySpecValidator.Validate(new GridQuerySpec
            {
                Filters = [new GridFilter("registrationId", GridFilterOperator.Equals, "abc")]
            }),
            e => e.Contains("registrationId"));

    [Fact]
    public void IsNull_filter_must_not_carry_a_value() =>
        Assert.Contains(
            GridQuerySpecValidator.Validate(new GridQuerySpec
            {
                Filters = [new GridFilter("providerId", GridFilterOperator.IsNull, "5")]
            }),
            e => e.Contains("must not carry a value"));

    [Fact]
    public void IsNull_filter_without_value_is_valid() =>
        Assert.Empty(GridQuerySpecValidator.Validate(new GridQuerySpec
        {
            Filters = [new GridFilter("providerId", GridFilterOperator.IsNull, null)]
        }));

    [Fact]
    public void Unknown_sort_column_is_rejected() =>
        Assert.Contains(
            GridQuerySpecValidator.Validate(new GridQuerySpec
            {
                Sorts = [new GridSort("bogus", GridSortDirection.Ascending)]
            }),
            e => e.Contains("sortable"));

    [Fact]
    public void Keyset_with_custom_sorts_is_rejected() =>
        Assert.Contains(
            GridQuerySpecValidator.Validate(new GridQuerySpec
            {
                After = new GridKeysetCursor(new DateTime(2026, 1, 1), 42),
                Sorts = [new GridSort("mainEntityName", GridSortDirection.Ascending)]
            }),
            e => e.Contains("Keyset"));

    [Fact]
    public void Keyset_with_default_sorts_is_valid() =>
        Assert.Empty(GridQuerySpecValidator.Validate(new GridQuerySpec
        {
            After = new GridKeysetCursor(new DateTime(2026, 1, 1), 42),
            Sorts =
            [
                new GridSort("registrationDate", GridSortDirection.Descending),
                new GridSort("registrationId", GridSortDirection.Descending)
            ]
        }));

    [Fact]
    public void Over_length_search_is_rejected() =>
        Assert.Contains(
            GridQuerySpecValidator.Validate(new GridQuerySpec
            {
                Search = new string('x', GridQuerySpecValidator.MaxSearchLength + 1)
            }),
            e => e.Contains("Search term"));
}