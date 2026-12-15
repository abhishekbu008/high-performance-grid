using System.Globalization;
using HighPerformanceGrid.Core.Queries;
using HighPerformanceGrid.Infrastructure.Queries;

namespace HighPerformanceGrid.Benchmarks;

/// One benchmark scenario. Run goes through the production read path
/// (RegistrationGridRepository.QueryAsync), so the numbers reflect the
/// real SQL the API issues - not hand-written probes.
public sealed record Scenario(string Name, string Description, Func<Task> Run);

/// The scenario catalogue: offset vs keyset paging, search, filters, sorts.
public static class ScenarioSet
{
    /// Page size for every scenario - the grid API's hard cap.
    public const int PageSize = 50;

    private static string Fmt(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    public static List<Scenario> Build(
        RegistrationGridRepository repository,
        long totalRows,
        long generatedRows,
        GridKeysetCursor seedCursor,
        int keysetPages)
    {
        var scenarios = new List<Scenario>();
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalRows / (double)PageSize));
        var middlePage = Math.Max(2, totalPages / 2);

        void Add(string name, string description, GridQuerySpec spec) =>
            scenarios.Add(new Scenario(name, description, () => repository.QueryAsync(spec)));

        // OFFSET/FETCH paging with and without the COUNT(*) probe.
        Add("offset-page1",
            $"OFFSET page 1 of {Fmt(totalPages)} ({PageSize} rows) + COUNT(*)",
            new GridQuerySpec { Page = 1, PageSize = PageSize, IncludeTotal = true });
        Add("offset-middle",
            $"OFFSET page {Fmt(middlePage)} of {Fmt(totalPages)} + COUNT(*)",
            new GridQuerySpec { Page = middlePage, PageSize = PageSize, IncludeTotal = true });
        Add("offset-deep",
            $"OFFSET last page ({Fmt(totalPages)}) + COUNT(*)",
            new GridQuerySpec { Page = totalPages, PageSize = PageSize, IncludeTotal = true });

        // Keyset seek past the page-1 cursor, no COUNT (probe-row only).
        Add("keyset-page",
            "Keyset seek (default ordering), no COUNT(*)",
            new GridQuerySpec { PageSize = PageSize, After = seedCursor });

        // Selective global search - only meaningful when generated rows exist.
        if (generatedRows > 0)
        {
            Add("search-prefix",
                "Global search 'GenEntity-000' (selective prefix) + COUNT(*)",
                new GridQuerySpec { Search = "GenEntity-000", PageSize = PageSize, IncludeTotal = true });
        }

        // Column filters: ~25% status equality, ~4% date-range window.
        Add("filter-status",
            "Filter status = 'Active' (~25% of rows) + COUNT(*)",
            new GridQuerySpec
            {
                Filters = [new GridFilter("status", GridFilterOperator.Equals, "Active")],
                PageSize = PageSize,
                IncludeTotal = true
            });

        var dateFrom = DateTime.UtcNow.AddMonths(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var dateTo = DateTime.UtcNow.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Add("filter-date-range",
            $"Filter registrationDate in [{dateFrom}, {dateTo}) + COUNT(*)",
            new GridQuerySpec
            {
                Filters =
                [
                    new GridFilter("registrationDate", GridFilterOperator.GreaterThanOrEqual, dateFrom),
                    new GridFilter("registrationDate", GridFilterOperator.LessThan, dateTo)
                ],
                PageSize = PageSize,
                IncludeTotal = true
            });

        // Non-default ordering (exercises the sort allowlist path).
        Add("sort-name-asc",
            "Sort mainEntityName ASC, page 1, no COUNT(*)",
            new GridQuerySpec
            {
                Sorts = [new GridSort("mainEntityName", GridSortDirection.Ascending)],
                PageSize = PageSize
            });

        // Keyset walk: keysetPages consecutive pages from the seed cursor,
        // reported per page (the harness divides by the page count).
        scenarios.Add(new Scenario("keyset-walk",
            $"Keyset walk of {Fmt(keysetPages)} consecutive pages (reported per page)",
            async () =>
            {
                var cursor = seedCursor;
                for (int page = 0; page < keysetPages; page++)
                {
                    var result = await repository.QueryAsync(
                        new GridQuerySpec { PageSize = PageSize, After = cursor });
                    if (result.Items.Count == 0)
                        break;

                    var last = result.Items[^1];
                    cursor = new GridKeysetCursor(last.RegistrationDate, last.RegistrationId);
                }
            }));

        return scenarios;
    }
}