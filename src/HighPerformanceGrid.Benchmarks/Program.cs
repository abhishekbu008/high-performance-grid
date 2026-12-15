using System.Globalization;
using System.Text;
using Dapper;
using HighPerformanceGrid.Core.Queries;
using HighPerformanceGrid.DataGenerator;
using HighPerformanceGrid.Infrastructure.Data;
using HighPerformanceGrid.Infrastructure.Queries;

namespace HighPerformanceGrid.Benchmarks;

/// CLI harness (Phase 9): measures read-model query latency - offset vs
/// keyset paging, search, filters, sorts - through the production repository
/// path at a chosen dataset size. Exit codes: 0 success, 1 runtime error,
/// 2 usage error.
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        string? connectionOverride = null;
        string? scenarioFilter = null;
        string? markdownPath = null;
        int iterations = 10;
        int warmup = 2;
        int keysetPages = 200;

        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-h":
                    case "--help":
                        PrintUsage();
                        return 0;
                    case "--connection":
                        connectionOverride = Next(args, ref i, "--connection");
                        break;
                    case "--iterations":
                        iterations = ParseCount(Next(args, ref i, "--iterations"), "--iterations");
                        break;
                    case "--warmup":
                        warmup = ParseCount(Next(args, ref i, "--warmup"), "--warmup");
                        break;
                    case "--keyset-pages":
                        keysetPages = ParseCount(Next(args, ref i, "--keyset-pages"), "--keyset-pages");
                        break;
                    case "--scenario":
                        scenarioFilter = Next(args, ref i, "--scenario");
                        break;
                    case "--markdown":
                        markdownPath = Next(args, ref i, "--markdown");
                        break;
                    default:
                        throw new BenchmarkUsageException($"Unknown option '{args[i]}'.");
                }
            }
        }
        catch (BenchmarkUsageException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            PrintUsage();
            return 2;
        }

        if (iterations < 1)
        {
            Console.Error.WriteLine("error: --iterations must be at least 1.");
            return 2;
        }
        if (keysetPages < 1)
        {
            Console.Error.WriteLine("error: --keyset-pages must be at least 1.");
            return 2;
        }

        string connectionString;
        try
        {
            connectionString = ConnectionResolver.Resolve(connectionOverride);
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }

        var factory = new SqlConnectionFactory(connectionString);
        var repository = new RegistrationGridRepository(factory);

        long totalRows;
        long generatedRows;
        await using (var connection = factory.CreateConnection())
        {
            await connection.OpenAsync();
            totalRows = await connection.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM dbo.RegistrationGrid;");
            generatedRows = await connection.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM dbo.MainEntity WHERE Name LIKE 'GenEntity-%';");
        }

        Console.WriteLine("HighPerformanceGrid query benchmarks");
        Console.WriteLine($"Dataset: {Fmt(totalRows)} grid rows ({Fmt(generatedRows)} generated) | " +
                          $"iterations: {iterations} | warmup: {warmup} | keyset pages: {keysetPages} | page size: {ScenarioSet.PageSize}");

        if (totalRows == 0)
        {
            Console.Error.WriteLine("error: dataset is empty. Run the DataGenerator first (e.g. --rows 100000).");
            return 1;
        }

        // Seed cursor for the keyset scenarios: last row of page 1 in the
        // default ordering (RegistrationDate DESC, RegistrationId DESC).
        var firstPage = await repository.QueryAsync(new GridQuerySpec { PageSize = ScenarioSet.PageSize });
        var lastRow = firstPage.Items[^1];
        var seedCursor = new GridKeysetCursor(lastRow.RegistrationDate, lastRow.RegistrationId);

        var scenarios = ScenarioSet.Build(repository, totalRows, generatedRows, seedCursor, keysetPages);
        if (scenarioFilter is not null)
        {
            scenarios = scenarios
                .Where(s => s.Name.Contains(scenarioFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (scenarios.Count == 0)
            {
                Console.Error.WriteLine($"error: no scenario matches '{scenarioFilter}'.");
                return 2;
            }
        }

        Console.WriteLine();
        var results = new List<ScenarioResult>();
        foreach (var scenario in scenarios)
        {
            // The keyset walk runs many queries per iteration; normalize to
            // per-page latency.
            var divisor = scenario.Name == "keyset-walk" ? keysetPages : 1;
            var result = await BenchmarkRunner.MeasureAsync(
                scenario.Name, scenario.Description, scenario.Run, warmup, iterations, divisor);
            results.Add(result);

            Console.WriteLine($"  {result.Name,-16} mean {result.Mean,10:F2} ms | median {result.Median,10:F2} ms | " +
                              $"min {result.Min,9:F2} ms | max {result.Max,9:F2} ms | p95 {result.P95,9:F2} ms");
        }

        if (markdownPath is not null)
        {
            WriteMarkdown(markdownPath, totalRows, generatedRows, iterations, warmup, keysetPages, results);
            Console.WriteLine();
            Console.WriteLine($"Markdown report written to {Path.GetFullPath(markdownPath)}.");
        }

        return 0;
    }

    private static string Fmt(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Next(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length)
            throw new BenchmarkUsageException($"{option} requires a value.");
        return args[++index];
    }

    private static int ParseCount(string value, string option)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed < 0)
            throw new BenchmarkUsageException($"{option} expects a non-negative integer (got '{value}').");
        return parsed;
    }

    private static void WriteMarkdown(
        string path, long totalRows, long generatedRows,
        int iterations, int warmup, int keysetPages,
        IReadOnlyList<ScenarioResult> results)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# HighPerformanceGrid - query performance results");
        builder.AppendLine();
        builder.AppendLine($"Generated {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC by `HighPerformanceGrid.Benchmarks`.");
        builder.AppendLine();
        builder.AppendLine($"- Dataset: {Fmt(totalRows)} RegistrationGrid rows ({Fmt(generatedRows)} generated).");
        builder.AppendLine($"- Page size: {ScenarioSet.PageSize} (API cap) | iterations: {iterations} | warmup: {warmup} | keyset walk: {keysetPages} pages.");
        builder.AppendLine("- Path: `RegistrationGridRepository.QueryAsync` - the production SQL (RCSI, no NOLOCK).");
        builder.AppendLine();
        builder.AppendLine("| Scenario | Description | Mean (ms) | Median (ms) | Min (ms) | Max (ms) | P95 (ms) |");
        builder.AppendLine("|---|---|---:|---:|---:|---:|---:|");
        foreach (var result in results)
        {
            builder.AppendLine($"| `{result.Name}` | {result.Description} | {result.Mean:F2} | {result.Median:F2} | " +
                               $"{result.Min:F2} | {result.Max:F2} | {result.P95:F2} |");
        }

        File.WriteAllText(path, builder.ToString());
    }

    private static void PrintUsage() => Console.WriteLine("""
        Usage: HighPerformanceGrid.Benchmarks [options]

        Options:
          --connection <cs>   SQL connection string (else HPG_SQL_CONNECTION / .env)
          --iterations <n>    timed iterations per scenario (default 10)
          --warmup <n>        discarded warmup iterations (default 2)
          --keyset-pages <n>  pages per keyset-walk iteration (default 200)
          --scenario <name>   run only scenarios whose name contains this
          --markdown <path>   also write a Markdown results table
          -h, --help          show this help
        """);

    private sealed class BenchmarkUsageException(string message) : Exception(message);
}