using Microsoft.Data.SqlClient;

namespace HighPerformanceGrid.DataGenerator;

/// Connection resolution mirroring GridApiFixture (first STRICTLY-parseable
/// candidate wins):
///   1. --connection override
///   2. HPG_SQL_CONNECTION / ConnectionStrings__HighPerformanceGrid env vars
///   3. .env file walked up from the output directory (never committed)
/// Malformed candidates (e.g. a stray '=' prefix inherited from the parent
/// process) are skipped instead of poisoning every query.
public static class ConnectionResolver
{
    public static string Resolve(string? overrideValue)
    {
        var candidates = new[]
        {
            overrideValue,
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
                // surface as a connection error deep inside the load instead.
                _ = new SqlConnectionStringBuilder(trimmed).ConnectionString;
                return trimmed;
            }
            catch (ArgumentException)
            {
                // Malformed candidate - try the next source.
            }
        }

        throw new InvalidOperationException(
            "No valid SQL connection available. Pass --connection, set HPG_SQL_CONNECTION " +
            "(see .env.example), or put HPG_SQL_CONNECTION=... in a .env file at the repo root.");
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