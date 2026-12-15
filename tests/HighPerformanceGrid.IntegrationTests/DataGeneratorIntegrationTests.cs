using System.Text.Json;
using Dapper;
using HighPerformanceGrid.DataGenerator;
using Microsoft.Data.SqlClient;

namespace HighPerformanceGrid.IntegrationTests;

/// End-to-end run of the Phase 7 generator against the live SQL Server
/// container: generate a small deterministic set through the public runner
/// (two batches of 25), verify counts and read-model consistency in the
/// database and through the API, then clean up in a finally block.
///
/// Requires serialized execution (see AssemblyInfo.cs): the generator uses
/// EXPLICIT identity values plus DBCC CHECKIDENT reseeds, which must not
/// race with concurrent inserts from other test classes.
public sealed class DataGeneratorIntegrationTests : IClassFixture<GridApiFixture>
{
    private readonly HttpClient _client;

    public DataGeneratorIntegrationTests(GridApiFixture fixture) => _client = fixture.CreateClient();

    [Fact]
    public async Task Generator_EndToEnd_GeneratesConsistentRows_AndCleanRestoresBaseline()
    {
        var connection = GridApiFixture.ConnectionString;

        // --reset first: deterministic even if a previous run left rows behind.
        var generateExit = await GeneratorRunner.RunAsync(
            ["--rows", "50", "--batch-size", "25", "--reset", "--connection", connection]);
        Assert.Equal(0, generateExit);

        try
        {
            await using var db = new SqlConnection(connection);

            var generatedRegistrations = await db.ExecuteScalarAsync<long>(GeneratedRegistrationsSql);
            Assert.Equal(50, generatedRegistrations);

            var generatedGridRows = await db.ExecuteScalarAsync<long>(GeneratedGridRowsSql);
            Assert.Equal(50, generatedGridRows);

            var mismatches = await db.ExecuteScalarAsync<long>(AggregateMismatchSql);
            Assert.Equal(0, mismatches);

            // The generated rows are queryable through the API (search matches
            // the MainEntityName prefix; only generated rows carry it).
            var response = await _client.GetAsync("/api/registrations?search=GenEntity-&pageSize=50");
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, body);

            using var doc = JsonDocument.Parse(body);
            var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(50, items.Count);
            Assert.All(items, item => Assert.StartsWith("GenEntity-",
                item.GetProperty("mainEntityName").GetString()!, StringComparison.Ordinal));
        }
        finally
        {
            var cleanExit = await GeneratorRunner.RunAsync(["--clean", "--connection", connection]);
            Assert.Equal(0, cleanExit);

            await using var db = new SqlConnection(connection);
            Assert.Equal(0, await db.ExecuteScalarAsync<long>(GeneratedRegistrationsSql));
        }
    }

    private const string GeneratedRegistrationsSql = """
        SELECT COUNT(*)
        FROM dbo.MainEntityRegistration r
        INNER JOIN dbo.MainEntity me ON me.MainEntityId = r.MainEntityId
        WHERE me.Name LIKE 'GenEntity-%';
        """;

    private const string GeneratedGridRowsSql = """
        SELECT COUNT(*)
        FROM dbo.RegistrationGrid g
        INNER JOIN dbo.MainEntityRegistration r ON r.RegistrationId = g.RegistrationId
        INNER JOIN dbo.MainEntity me ON me.MainEntityId = r.MainEntityId
        WHERE me.Name LIKE 'GenEntity-%';
        """;

    private const string AggregateMismatchSql = """
        ;WITH ChildAgg AS
        (
            SELECT MainEntityId, COUNT(*) AS ChildCount
            FROM dbo.ChildRecord
            GROUP BY MainEntityId
        ),
        TxAgg AS
        (
            SELECT MainEntityId, SUM(Amount) AS TransactionTotal
            FROM dbo.TransactionRecord
            GROUP BY MainEntityId
        )
        SELECT COUNT(*)
        FROM dbo.RegistrationGrid g
        INNER JOIN dbo.MainEntity me ON me.MainEntityId = g.MainEntityId
        LEFT JOIN ChildAgg ca ON ca.MainEntityId = g.MainEntityId
        LEFT JOIN TxAgg ta ON ta.MainEntityId = g.MainEntityId
        WHERE me.Name LIKE 'GenEntity-%'
          AND (g.ChildCount <> ISNULL(ca.ChildCount, 0)
               OR g.TransactionTotal <> ISNULL(ta.TransactionTotal, 0));
        """;
}