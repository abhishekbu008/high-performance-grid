using System.Globalization;

namespace HighPerformanceGrid.DataGenerator;

/// Thrown for invalid CLI usage; the runner prints the message + usage and exits 2.
public sealed class GeneratorUsageException : Exception
{
    public GeneratorUsageException(string message) : base(message) { }
}

/// Parsed command-line options.
public sealed record GeneratorOptions
{
    public const int DefaultBatchSize = 50_000;

    public static readonly IReadOnlyDictionary<string, long> Profiles =
        new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            ["100k"] = 100_000,
            ["1m"] = 1_000_000,
            ["5m"] = 5_000_000,
            ["10m"] = 10_000_000,
        };

    public required long RowCount { get; init; }
    public string ProfileLabel { get; init; } = "custom";
    public int BatchSize { get; init; } = DefaultBatchSize;
    public bool Reset { get; init; }
    public bool Clean { get; init; }
    public string? ConnectionOverride { get; init; }

    public static GeneratorOptions Parse(IReadOnlyList<string> args)
    {
        string? profileName = null;
        long? rowCount = null;
        int? batchSize = null;
        bool reset = false;
        bool clean = false;
        string? connection = null;

        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--profile":
                    profileName = NextValue(args, ref i, "--profile");
                    break;
                case "--rows":
                    rowCount = ParseLong(args, ref i, "--rows");
                    break;
                case "--batch-size":
                    batchSize = ParseInt(args, ref i, "--batch-size");
                    break;
                case "--reset":
                    reset = true;
                    break;
                case "--clean":
                    clean = true;
                    break;
                case "--connection":
                    connection = NextValue(args, ref i, "--connection");
                    break;
                default:
                    throw new GeneratorUsageException($"Unknown option '{args[i]}'. Use --help for usage.");
            }
        }

        long resolvedRowCount;
        string profileLabel;
        if (rowCount is not null)
        {
            resolvedRowCount = rowCount.Value;
            profileLabel = "custom";
        }
        else
        {
            var name = profileName ?? "100k";
            if (!Profiles.TryGetValue(name, out var profileRows))
                throw new GeneratorUsageException($"Unknown profile '{name}'. Valid profiles: 100k, 1m, 5m, 10m.");
            resolvedRowCount = profileRows;
            profileLabel = name.ToLowerInvariant();
        }

        return new GeneratorOptions
        {
            RowCount = resolvedRowCount,
            ProfileLabel = profileLabel,
            BatchSize = batchSize ?? DefaultBatchSize,
            Reset = reset,
            Clean = clean,
            ConnectionOverride = connection,
        };
    }

    private static string NextValue(IReadOnlyList<string> args, ref int i, string optionName)
    {
        if (i + 1 >= args.Count)
            throw new GeneratorUsageException($"Option '{optionName}' requires a value.");
        return args[++i];
    }

    private static long ParseLong(IReadOnlyList<string> args, ref int i, string optionName)
    {
        var raw = NextValue(args, ref i, optionName);
        if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0)
            throw new GeneratorUsageException($"{optionName} expects a positive integer, got '{raw}'.");
        return value;
    }

    private static int ParseInt(IReadOnlyList<string> args, ref int i, string optionName)
    {
        var raw = NextValue(args, ref i, optionName);
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0)
            throw new GeneratorUsageException($"{optionName} expects a positive integer, got '{raw}'.");
        return value;
    }
}