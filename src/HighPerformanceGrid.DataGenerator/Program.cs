using System.Globalization;
using HighPerformanceGrid.DataGenerator;

// Standalone CLI entry point (Phase 7). See --help for options; connection
// resolution mirrors GridApiFixture (--connection, env vars, .env fallback).
// Invariant culture so numeric progress/summary output is locale-stable.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

return await GeneratorRunner.RunAsync(args);
