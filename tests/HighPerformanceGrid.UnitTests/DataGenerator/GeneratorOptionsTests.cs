using HighPerformanceGrid.DataGenerator;

namespace HighPerformanceGrid.UnitTests.DataGenerator;

/// CLI parsing contract for the Phase 7 generator: profiles, overrides and
/// usage errors (exit code 2 territory). Pure logic - no database involved.
public class GeneratorOptionsTests
{
    [Fact]
    public void No_options_defaults_to_100k_profile()
    {
        var options = GeneratorOptions.Parse([]);

        Assert.Equal(100_000, options.RowCount);
        Assert.Equal("100k", options.ProfileLabel);
        Assert.Equal(GeneratorOptions.DefaultBatchSize, options.BatchSize);
        Assert.False(options.Reset);
        Assert.False(options.Clean);
        Assert.Null(options.ConnectionOverride);
    }

    [Theory]
    [InlineData("1m", 1_000_000)]
    [InlineData("5m", 5_000_000)]
    [InlineData("10m", 10_000_000)]
    [InlineData("1M", 1_000_000)] // profiles are case-insensitive
    public void Profiles_map_to_expected_counts(string profile, long expectedRows)
    {
        var options = GeneratorOptions.Parse(["--profile", profile]);

        Assert.Equal(expectedRows, options.RowCount);
        Assert.Equal(profile.ToLowerInvariant(), options.ProfileLabel);
    }

    [Fact]
    public void Rows_override_profile_and_use_custom_label()
    {
        var options = GeneratorOptions.Parse(["--profile", "1m", "--rows", "1234"]);

        Assert.Equal(1234, options.RowCount);
        Assert.Equal("custom", options.ProfileLabel);
    }

    [Fact]
    public void All_options_parse_together()
    {
        var options = GeneratorOptions.Parse(
            ["--rows", "10", "--batch-size", "25", "--reset", "--clean", "--connection", "Server=x;Database=y"]);

        Assert.Equal(10, options.RowCount);
        Assert.Equal(25, options.BatchSize);
        Assert.True(options.Reset);
        Assert.True(options.Clean);
        Assert.Equal("Server=x;Database=y", options.ConnectionOverride);
    }

    [Fact]
    public void Unknown_option_throws_usage_exception()
    {
        var ex = Assert.Throws<GeneratorUsageException>(() => GeneratorOptions.Parse(["--nope"]));
        Assert.Contains("Unknown option", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Option_without_value_throws_usage_exception()
    {
        Assert.Throws<GeneratorUsageException>(() => GeneratorOptions.Parse(["--rows"]));
    }

    [Theory]
    [InlineData("--rows", "abc")]
    [InlineData("--rows", "0")]
    [InlineData("--rows", "-5")]
    [InlineData("--batch-size", "0")]
    public void Non_positive_or_invalid_numbers_throw_usage_exception(string option, string value)
    {
        Assert.Throws<GeneratorUsageException>(() => GeneratorOptions.Parse([option, value]));
    }

    [Fact]
    public void Unknown_profile_throws_usage_exception()
    {
        var ex = Assert.Throws<GeneratorUsageException>(() => GeneratorOptions.Parse(["--profile", "2m"]));
        Assert.Contains("Unknown profile", ex.Message, StringComparison.Ordinal);
    }
}