using HighPerformanceGrid.Core.Results;

namespace HighPerformanceGrid.UnitTests.Results;

/// <summary>
/// HasNextPage is producer-set (fetch-limit probe in the repository), so these
/// tests cover envelope passthrough; exactness of the probe is verified by the
/// live integration tests (GridApiQueryTests).
/// </summary>
public class PagedResultTests
{
    private static GridRowDto Row(long id) =>
        new(id, id, id, null, id, "name", "category", "organization", null,
            "Active", new DateTime(2026, 1, 1), 0, 0m);

    [Fact]
    public void HasNextPage_is_carried_from_the_producer()
    {
        var withMore = new PagedResult<GridRowDto>
        {
            Items = [Row(1)],
            Page = 1,
            PageSize = 1,
            TotalCount = 2,
            HasNextPage = true
        };
        Assert.True(withMore.HasNextPage);

        var lastPage = new PagedResult<GridRowDto>
        {
            Items = [Row(2)],
            Page = 2,
            PageSize = 1,
            TotalCount = 2,
            HasNextPage = false
        };
        Assert.False(lastPage.HasNextPage);
    }

    [Fact]
    public void TotalCount_is_optional_and_items_pass_through()
    {
        var result = new PagedResult<GridRowDto>
        {
            Items = [Row(1), Row(2)],
            Page = 1,
            PageSize = 10,
            HasNextPage = false
        };
        Assert.Null(result.TotalCount);
        Assert.Equal(2, result.Items.Count);
        Assert.Equal(10, result.PageSize);
    }
}