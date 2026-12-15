using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;

namespace HighPerformanceGrid.IntegrationTests;

/// <summary>
/// In-process API host (WebApplicationFactory&lt;Program&gt;) for HTTP-level
/// integration tests against the live SQL Server container. Connection
/// resolution order (first STRICTLY-parseable value wins):
///   1. HPG_SQL_CONNECTION / ConnectionStrings__HighPerformanceGrid env var
///   2. .env file walked up from the test output directory (never committed)
/// Malformed candidates (e.g. a stray '=' prefix inherited from the parent
/// process) are skipped instead of poisoning every query with a 500.
/// The resolved string is re-exported as HPG_SQL_CONNECTION so Program.cs's
/// env bridge picks it up (Infrastructure fails fast at startup otherwise).
/// </summary>
public sealed class GridApiFixture : WebApplicationFactory<Program>
{
    public static string ConnectionString { get; } = ResolveConnectionString();

    public GridApiFixture()
    {
        Environment.SetEnvironmentVariable("HPG_SQL_CONNECTION", ConnectionString);
    }

    private static string ResolveConnectionString()
    {
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("HPG_SQL_CONNECTION"),
            Environment.GetEnvironmentVariable("ConnectionStrings__HighPerformanceGrid"),
            ReadFromDotEnv()
        };

        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                continue;

            var trimmed = candidate.Trim();
            try
            {
                // Strict parse up front: a malformed value would otherwise
                // surface as a 500 on the first query instead of here.
                _ = new SqlConnectionStringBuilder(trimmed).ConnectionString;
                return trimmed;
            }
            catch (ArgumentException)
            {
                // Malformed candidate - try the next source.
            }
        }

        throw new InvalidOperationException(
            "No valid SQL connection available for integration tests. Set HPG_SQL_CONNECTION " +
            "(see .env.example) or put HPG_SQL_CONNECTION=... in a .env file at the repo root.");
    }

    private static string? ReadFromDotEnv()
    {
        var directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            var envPath = Path.Combine(directory, ".env");
            if (File.Exists(envPath))
            {
                foreach (var rawLine in File.ReadLines(envPath))
                {
                    // Key-based parse: tolerates 'KEY=value' and 'KEY = value'.
                    var separatorIndex = rawLine.IndexOf('=');
                    if (separatorIndex < 0 ||
                        !rawLine[..separatorIndex].Trim().Equals("HPG_SQL_CONNECTION", StringComparison.Ordinal))
                        continue;

                    var value = rawLine[(separatorIndex + 1)..].Trim().Trim('"', '\'');
                    if (value.Length > 0)
                        return value;
                }
            }

            directory = Directory.GetParent(directory)?.FullName;
        }

        return null;
    }
}