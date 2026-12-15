using System.Net;
using System.Text.Json;
using Dapper;
using HighPerformanceGrid.Core.Results;
using Microsoft.Data.SqlClient;

namespace HighPerformanceGrid.IntegrationTests;

/// <summary>
/// HTTP-level read tests against the live SQL Server container through
/// WebApplicationFactory&lt;Program&gt;. Assertions are content-based (not
/// exact counts) so write tests running in parallel cannot break them.
/// </summary>
public sealed class GridApiQueryTests : IClassFixture<GridApiFixture>
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client;

    public GridApiQueryTests(GridApiFixture fixture) => _client = fixture.CreateClient();

    [Fact]
    public async Task DefaultQuery_ReturnsFirstPageOfGrid()
    {
        var response = await _client.GetAsync("/api/registrations");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        Assert.Equal(1, root.GetProperty("page").GetInt32());
        Assert.Equal(20, root.GetProperty("pageSize").GetInt32());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("totalCount").ValueKind); // IncludeTotal not requested

        var items = root.GetProperty("items");
        Assert.InRange(items.GetArrayLength(), 1, 20);
        Assert.True(items[0].TryGetProperty("registrationId", out _));
        Assert.True(items[0].TryGetProperty("transactionTotal", out _));
    }

    [Fact]
    public async Task PageSizeAboveMax_ReturnsStructured400()
    {
        var response = await _client.GetAsync("/api/registrations?pageSize=51");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var errors = doc.RootElement.GetProperty("errors");
        Assert.Equal(JsonValueKind.Array, errors.ValueKind);
        Assert.Contains(errors.EnumerateArray(),
            e => e.GetString()!.Contains("PageSize", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Search_MatchesPrefixAcrossSearchableColumns()
    {
        await using var connection = new SqlConnection(GridApiFixture.ConnectionString);
        var knownName = await connection.ExecuteScalarAsync<string>(
            "SELECT TOP 1 MainEntityName FROM dbo.RegistrationGrid ORDER BY RegistrationId;")
            ?? throw new InvalidOperationException("RegistrationGrid is empty; run the seed first.");

        var response = await _client.GetAsync(
            $"/api/registrations?search={Uri.EscapeDataString(knownName)}&pageSize=50");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);

        using var doc = JsonDocument.Parse(body);
        var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        foreach (var item in items)
        {
            var matches = new[] { "mainEntityName", "categoryName", "organizationName", "providerName", "status" }
                .Any(field => item.GetProperty(field).ValueKind == JsonValueKind.String &&
                              item.GetProperty(field).GetString()!
                                  .StartsWith(knownName, StringComparison.OrdinalIgnoreCase));
            Assert.True(matches, $"row did not prefix-match search term '{knownName}'");
        }
    }

    [Fact]
    public async Task StatusFilter_ReturnsOnlyMatchingRows()
    {
        await using var connection = new SqlConnection(GridApiFixture.ConnectionString);
        var knownStatus = await connection.ExecuteScalarAsync<string>(
            "SELECT TOP 1 Status FROM dbo.RegistrationGrid ORDER BY RegistrationId;")
            ?? throw new InvalidOperationException("RegistrationGrid is empty; run the seed first.");

        var response = await _client.GetAsync(
            $"/api/registrations?filter=status:Equals:{Uri.EscapeDataString(knownStatus)}&pageSize=50");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);

        using var doc = JsonDocument.Parse(body);
        var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
        Assert.NotEmpty(items);
        Assert.All(items, item => Assert.Equal(knownStatus, item.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task UnknownFilterColumn_Returns400()
    {
        var response = await _client.GetAsync("/api/registrations?filter=notAColumn:Equals:1");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains(doc.RootElement.GetProperty("errors").EnumerateArray(),
            e => e.GetString()!.Contains("not a known filterable column", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InjectionStyleFilterValue_IsParameterized()
    {
        var injection = "Active'; DROP TABLE RegistrationGrid; --";
        var response = await _client.GetAsync(
            $"/api/registrations?filter=status:Equals:{Uri.EscapeDataString(injection)}");
        var body = await response.Content.ReadAsStringAsync();

        // The value is bound as a parameter: no SQL error, zero matches.
        Assert.True(response.IsSuccessStatusCode, body);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(0, doc.RootElement.GetProperty("items").GetArrayLength());

        // The table is obviously still there.
        await using var connection = new SqlConnection(GridApiFixture.ConnectionString);
        var rowCount = await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM dbo.RegistrationGrid;");
        Assert.True(rowCount > 0);
    }

    [Fact]
    public async Task SortDescending_WithOptionalTotal()
    {
        var response = await _client.GetAsync("/api/registrations?sort=-registrationDate&includeTotal=true&pageSize=5");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        Assert.NotEqual(JsonValueKind.Null, root.GetProperty("totalCount").ValueKind);
        Assert.True(root.GetProperty("totalCount").GetInt64() >= 1);

        var items = root.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(5, items.Count);
        for (var i = 1; i < items.Count; i++)
        {
            Assert.True(
                items[i].GetProperty("registrationDate").GetDateTime()
                    <= items[i - 1].GetProperty("registrationDate").GetDateTime(),
                "rows are not sorted by registrationDate descending");
        }
    }

    [Fact]
    public async Task MalformedSortAndUnknownSortColumn_Return400()
    {
        var malformed = await _client.GetAsync("/api/registrations?sort=-");
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        using var doc = JsonDocument.Parse(await malformed.Content.ReadAsStringAsync());
        Assert.Contains(doc.RootElement.GetProperty("errors").EnumerateArray(),
            e => e.GetString()!.Contains("malformed", StringComparison.OrdinalIgnoreCase));

        var unknown = await _client.GetAsync("/api/registrations?sort=notAColumn");
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        using var doc2 = JsonDocument.Parse(await unknown.Content.ReadAsStringAsync());
        Assert.Contains(doc2.RootElement.GetProperty("errors").EnumerateArray(),
            e => e.GetString()!.Contains("not a known sortable column", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetById_ReturnsRow_MissingIdReturns404()
    {
        var found = await _client.GetAsync("/api/registrations/1");
        Assert.True(found.IsSuccessStatusCode);
        var row = JsonSerializer.Deserialize<GridRowDto>(await found.Content.ReadAsStringAsync(), WebJson);
        Assert.NotNull(row);
        Assert.Equal(1, row!.RegistrationId);

        var missing = await _client.GetAsync("/api/registrations/999999999");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task KeysetCursor_ReturnsRowsStrictlyAfterCursor()
    {
        var page1Response = await _client.GetAsync("/api/registrations?pageSize=5");
        var page1 = JsonSerializer.Deserialize<PagedResult<GridRowDto>>(
            await page1Response.Content.ReadAsStringAsync(), WebJson);
        Assert.NotNull(page1);
        Assert.NotEmpty(page1!.Items);
        var last = page1.Items[^1];

        var page2Response = await _client.GetAsync(
            $"/api/registrations?pageSize=5&afterDate={last.RegistrationDate:O}&afterId={last.RegistrationId}");
        var page2Body = await page2Response.Content.ReadAsStringAsync();
        Assert.True(page2Response.IsSuccessStatusCode, page2Body);
        var page2 = JsonSerializer.Deserialize<PagedResult<GridRowDto>>(page2Body, WebJson);

        Assert.NotNull(page2);
        Assert.NotEmpty(page2!.Items); // 1000 seeded rows: a second page exists
        // Regression: a keyset query must respect the page-size cap (the SQL
        // probe fetches pageSize + 1 and trims) - not every row after the cursor.
        Assert.Equal(5, page2.Items.Count);
        Assert.All(page2.Items, row => Assert.True(
            row.RegistrationDate < last.RegistrationDate ||
            (row.RegistrationDate == last.RegistrationDate && row.RegistrationId < last.RegistrationId),
            $"row {row.RegistrationId} is not after the cursor"));
        Assert.DoesNotContain(page2.Items, row => row.RegistrationId == last.RegistrationId);
    }

    [Fact]
    public async Task KeysetWalk_CollectsEveryRowExactlyOnce_AndStopsAtEnd()
    {
        // Walks the full grid via keyset cursors (default ordering). Guards the
        // page-size cap, cursor tie-breaking (the seed contains same-date rows),
        // duplicate/skip freedom and termination. Counts are range-based so
        // write tests running in parallel cannot flake the walk.
        const int pageSize = 50;
        var seen = new HashSet<long>();
        string? afterDate = null;
        long? afterId = null;
        var pages = 0;

        while (true)
        {
            var url = $"/api/registrations?pageSize={pageSize}";
            if (afterDate is not null && afterId is not null)
                url += $"&afterDate={Uri.EscapeDataString(afterDate)}&afterId={afterId}";

            var response = await _client.GetAsync(url);
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, body);

            var page = JsonSerializer.Deserialize<PagedResult<GridRowDto>>(body, WebJson);
            Assert.NotNull(page);
            Assert.True(page!.Items.Count <= pageSize,
                $"keyset page returned {page.Items.Count} rows (cap is {pageSize})");

            foreach (var row in page.Items)
                Assert.True(seen.Add(row.RegistrationId), $"row {row.RegistrationId} appeared twice");

            pages++;
            Assert.True(pages <= 30, "keyset walk did not terminate");
            if (!page.HasNextPage) break;

            var last = page.Items[^1];
            afterDate = last.RegistrationDate.ToString("O");
            afterId = last.RegistrationId;
        }

        Assert.InRange(seen.Count, 1000, 1100); // seeded baseline; parallel writes may add rows
        Assert.True(pages >= 2, "expected multiple keyset pages");
    }

    [Fact]
    public async Task OffsetPageBeyondEnd_ReturnsEmptyPageWithoutHasNext()
    {
        var response = await _client.GetAsync("/api/registrations?page=100000&pageSize=10");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);

        var page = JsonSerializer.Deserialize<PagedResult<GridRowDto>>(body, WebJson);
        Assert.NotNull(page);
        Assert.Empty(page!.Items);
        Assert.False(page.HasNextPage);
        Assert.Equal(100000, page.Page);
    }

    [Fact]
    public async Task MetadataEndpoint_DescribesCatalogAndLimits()
    {
        var response = await _client.GetAsync("/api/metadata/filters");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        Assert.Equal(13, root.GetProperty("columns").GetArrayLength());
        Assert.Equal(5, root.GetProperty("defaultSearchColumns").GetArrayLength());
        Assert.Equal(50, root.GetProperty("limits").GetProperty("maxPageSize").GetInt32());
        Assert.Contains(root.GetProperty("filterOperators").EnumerateArray(),
            e => e.GetString() == "IsNull");

        // Internal SQL fragments are never exposed to clients.
        Assert.DoesNotContain(root.GetProperty("columns").EnumerateArray(),
            c => c.TryGetProperty("sqlExpression", out _));
    }
}