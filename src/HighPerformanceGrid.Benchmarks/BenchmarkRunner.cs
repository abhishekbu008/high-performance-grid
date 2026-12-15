using System.Diagnostics;

namespace HighPerformanceGrid.Benchmarks;

/// One measured scenario: warmup samples discarded, N timed samples kept.
/// Divisor normalizes multi-query scenarios (the keyset walk reports
/// per-page latency instead of whole-walk latency).
public sealed class ScenarioResult
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required double[] Samples { get; init; }
    public int Divisor { get; init; } = 1;

    public double Mean => Samples.Average() / Divisor;
    public double Median => Percentile(50) / Divisor;
    public double Min => Samples.Min() / Divisor;
    public double Max => Samples.Max() / Divisor;
    public double P95 => Percentile(95) / Divisor;

    private double Percentile(double percentile)
    {
        if (Samples.Length == 0)
            return 0;

        var sorted = (double[])Samples.Clone();
        Array.Sort(sorted);
        var index = (int)Math.Ceiling(percentile / 100 * sorted.Length) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }
}

/// Minimal stopwatch harness: DB-backed scenarios need dataset control and
/// the production repository path, which attribute-driven benchmarkers
/// (BenchmarkDotNet) awkwardly wrap. Warmup absorbs plan cache / buffer
/// warming before sampling.
public static class BenchmarkRunner
{
    public static async Task<ScenarioResult> MeasureAsync(
        string name,
        string description,
        Func<Task> action,
        int warmupIterations,
        int iterations,
        int divisor = 1)
    {
        for (int i = 0; i < warmupIterations; i++)
            await action();

        var samples = new double[iterations];
        for (int i = 0; i < iterations; i++)
        {
            var stopwatch = Stopwatch.StartNew();
            await action();
            samples[i] = stopwatch.Elapsed.TotalMilliseconds;
        }

        return new ScenarioResult
        {
            Name = name,
            Description = description,
            Samples = samples,
            Divisor = divisor
        };
    }
}