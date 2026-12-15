using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using HighPerformanceGrid.Core.Results;
using Microsoft.Data.SqlClient;

namespace HighPerformanceGrid.IntegrationTests;

/// <summary>
/// End-to-end write tests through the Phase 4 stored procedures. Every
/// created registration is deleted (grid row + source row) in a finally
/// block, keeping the shared dev database at its seeded baseline.
/// </summary>
public sealed class GridApiWriteTests : IClassFixture<GridApiFixture>
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client;

    public GridApiWriteTests(GridApiFixture fixture) => _client = fixture.CreateClient();

    [Fact]
    public async Task FullWriteFlow_CreateUpdateReassignProvider()
    {
        var createdIds = new List<long>();
        try
        {
            await using var connection = new SqlConnection(GridApiFixture.ConnectionString);
            var mainEntity = await connection.QueryFirstAsync<(long MainEntityId, string Name)>(
                "SELECT TOP 1 MainEntityId, Name FROM dbo.MainEntity ORDER BY MainEntityId;");
            var org1 = await connection.QueryFirstAsync<(long OrganizationId, string Name)>(
                "SELECT TOP 1 OrganizationId, Name FROM dbo.Organization ORDER BY OrganizationId;");
            var org2 = await connection.QueryFirstAsync<(long OrganizationId, string Name)>(
                "SELECT TOP 1 OrganizationId, Name FROM dbo.Organization WHERE OrganizationId > @org1Id ORDER BY OrganizationId;",
                new { org1Id = org1.OrganizationId });
            var provider = await connection.QueryFirstAsync<(long ProviderId, string Name)>(
                "SELECT TOP 1 ProviderId, Name FROM dbo.Provider ORDER BY ProviderId;");
            Assert.True(org2.OrganizationId > 0, "seed data needs at least two organizations");

            // CREATE -> 201 + new id.
            var createResponse = await _client.PostAsJsonAsync("/api/registrations", new
            {
                mainEntityId = mainEntity.MainEntityId,
                organizationId = org1.OrganizationId,
                status = "Active",
                registrationDate = new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc),
                notes = "phase 5 integration test"
            });
            Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
            using (var createdDoc = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync()))
            {
                createdIds.Add(createdDoc.RootElement.GetProperty("registrationId").GetInt64());
            }
            var registrationId = createdIds[^1];

            // READ-BACK: the grid row mirrors the source write.
            var row = await GetRowAsync(registrationId);
            Assert.Equal(registrationId, row.RegistrationId);
            Assert.Equal("Active", row.Status);
            Assert.Equal(mainEntity.Name, row.MainEntityName);
            Assert.Equal(org1.Name, row.OrganizationName);
            Assert.Null(row.ProviderId);
            Assert.Null(row.ProviderName);

            // UPDATE status / registration date / notes.
            var updateResponse = await _client.PutAsJsonAsync($"/api/registrations/{registrationId}", new
            {
                status = "Cancelled",
                registrationDate = new DateTime(2026, 6, 2, 9, 0, 0, DateTimeKind.Utc),
                notes = "updated by integration test"
            });
            Assert.Equal(HttpStatusCode.NoContent, updateResponse.StatusCode);
            row = await GetRowAsync(registrationId);
            Assert.Equal("Cancelled", row.Status);
            Assert.Equal(new DateTime(2026, 6, 2, 9, 0, 0), row.RegistrationDate);

            // REASSIGN organization -> grid id and denormalized name follow.
            var reassignResponse = await _client.PutAsJsonAsync(
                $"/api/registrations/{registrationId}/organization", new { organizationId = org2.OrganizationId });
            Assert.Equal(HttpStatusCode.NoContent, reassignResponse.StatusCode);
            row = await GetRowAsync(registrationId);
            Assert.Equal(org2.OrganizationId, row.OrganizationId);
            Assert.Equal(org2.Name, row.OrganizationName);

            // ASSIGN provider.
            var assignResponse = await _client.PutAsJsonAsync(
                $"/api/registrations/{registrationId}/provider", new { providerId = provider.ProviderId });
            Assert.Equal(HttpStatusCode.NoContent, assignResponse.StatusCode);
            row = await GetRowAsync(registrationId);
            Assert.Equal(provider.ProviderId, row.ProviderId);
            Assert.Equal(provider.Name, row.ProviderName);

            // UNASSIGN provider.
            var unassignResponse = await _client.DeleteAsync($"/api/registrations/{registrationId}/provider");
            Assert.Equal(HttpStatusCode.NoContent, unassignResponse.StatusCode);
            row = await GetRowAsync(registrationId);
            Assert.Null(row.ProviderId);
            Assert.Null(row.ProviderName);
        }
        finally
        {
            await CleanupAsync(createdIds);
        }
    }

    [Fact]
    public async Task Create_with_missing_organization_returns_400()
    {
        await using var connection = new SqlConnection(GridApiFixture.ConnectionString);
        var mainEntityId = await connection.ExecuteScalarAsync<long>(
            "SELECT TOP 1 MainEntityId FROM dbo.MainEntity ORDER BY MainEntityId;");

        var response = await _client.PostAsJsonAsync("/api/registrations", new
        {
            mainEntityId,
            organizationId = 999_999_999,
            status = "Active",
            registrationDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Organization not found.", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Update_missing_registration_returns_400()
    {
        var response = await _client.PutAsJsonAsync("/api/registrations/999999999", new
        {
            status = "Active",
            registrationDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains("not found", doc.RootElement.GetProperty("error").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Create_without_status_returns_400()
    {
        await using var connection = new SqlConnection(GridApiFixture.ConnectionString);
        var mainEntityId = await connection.ExecuteScalarAsync<long>(
            "SELECT TOP 1 MainEntityId FROM dbo.MainEntity ORDER BY MainEntityId;");
        var organizationId = await connection.ExecuteScalarAsync<long>(
            "SELECT TOP 1 OrganizationId FROM dbo.Organization ORDER BY OrganizationId;");

        var response = await _client.PostAsJsonAsync("/api/registrations", new
        {
            mainEntityId,
            organizationId,
            registrationDate = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc)
            // status omitted -> null -> "" -> procedure THROW 50003 'Status is required.'
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Status is required.", doc.RootElement.GetProperty("error").GetString());
    }

    private async Task<GridRowDto> GetRowAsync(long registrationId)
    {
        var response = await _client.GetAsync($"/api/registrations/{registrationId}");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"GET /api/registrations/{registrationId}: {body}");
        return JsonSerializer.Deserialize<GridRowDto>(body, WebJson)!;
    }

    private static async Task CleanupAsync(IEnumerable<long> registrationIds)
    {
        foreach (var registrationId in registrationIds)
        {
            await using var connection = new SqlConnection(GridApiFixture.ConnectionString);
            await connection.ExecuteAsync(
                "DELETE FROM dbo.RegistrationGrid WHERE RegistrationId = @registrationId;", new { registrationId });
            await connection.ExecuteAsync(
                "DELETE FROM dbo.MainEntityRegistration WHERE RegistrationId = @registrationId;", new { registrationId });
        }
    }
}