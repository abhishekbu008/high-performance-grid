using HighPerformanceGrid.Core.Abstractions;
using HighPerformanceGrid.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HighPerformanceGrid.IntegrationTests;

/// <summary>
/// Composition-root wiring checks. No database connection is opened here -
/// these verify DI registration behavior only (DB-backed tests come in Phase 8).
/// </summary>
public class DependencyInjectionTests
{
    [Fact]
    public void Missing_connection_string_fails_fast()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();

        Assert.Throws<InvalidOperationException>(
            () => services.AddHighPerformanceGridInfrastructure(configuration));
    }

    [Fact]
    public void Registered_services_resolve()
    {
        // Dummy password: never a real credential; the factory does not connect until a query runs.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:HighPerformanceGrid"] =
                    "Server=localhost,1433;Database=HighPerformanceGrid;User ID=sa;Password=dummy;TrustServerCertificate=True"
            })
            .Build();

        var provider = new ServiceCollection()
            .AddHighPerformanceGridInfrastructure(configuration)
            .BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<ISqlConnectionFactory>());
        Assert.NotNull(provider.GetRequiredService<IRegistrationGridQueryService>());
    }
}