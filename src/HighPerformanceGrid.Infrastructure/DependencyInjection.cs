using HighPerformanceGrid.Core.Abstractions;
using HighPerformanceGrid.Infrastructure.Data;
using HighPerformanceGrid.Infrastructure.Queries;
using HighPerformanceGrid.Infrastructure.Writes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HighPerformanceGrid.Infrastructure;

/// <summary>Composition-root helper: registers Infrastructure services.</summary>
public static class DependencyInjection
{
    /// <summary>ConnectionStrings key holding the SQL Server connection string.</summary>
    public const string ConnectionStringName = "HighPerformanceGrid";

    public static IServiceCollection AddHighPerformanceGridInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is not configured. " +
                $"Set the environment variable 'ConnectionStrings__{ConnectionStringName}' or use dotnet user-secrets (see README).");

        services.AddSingleton<ISqlConnectionFactory>(_ => new SqlConnectionFactory(connectionString));
        services.AddScoped<IRegistrationGridQueryService, RegistrationGridRepository>();
        services.AddScoped<IRegistrationWriteService, RegistrationWriteRepository>();

        return services;
    }
}