using HighPerformanceGrid.Core.Results;

namespace HighPerformanceGrid.UnitTests.Results;

public class PagedResultTests
{
    private static GridRowDto Row(long id) =>
        new(id, id, id, null, id, "name", "category", "organization", null,
            "Active", new DateTime(2026, 1, 1), 0, 0m);

    [Fact]
    public void HasNextPage_true_when_more_rows_exist_beyond_current_page()
    {
        var result = new PagedResult<GridRowDto>
        {
            Items = [Row(1)],
            Page = 1,
            PageSize = 1,
            TotalCount = 2
        };
        Assert.True(result.HasNextPage);
    }

    [Fact]
    public void HasNextPage_false_on_last_page_with_known_total()
    {
        var result = new PagedResult<GridRowDto>
        {
            Items = [Row(2)],
            Page = 2,
            PageSize = 1,
            TotalCount = 2
        };
        Assert.False(result.HasNextPage);
    }

    [Fact]
    public void HasNextPage_infers_from_full_page_when_total_unknown()
    {
        Assert.True(new PagedResult<GridRowDto> { Items = [Row(1)], Page = 1, PageSize = 1 }.HasNextPage);
        Assert.False(new PagedResult<GridRowDto> { Items = [], Page = 1, PageSize = 1 }.HasNextPage);
    }
}