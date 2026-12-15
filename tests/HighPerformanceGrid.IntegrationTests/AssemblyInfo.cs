using Xunit;

// The suite mutates the shared dev database: write tests create/delete rows
// and the Phase 7 generator test inserts rows with EXPLICIT identity values
// plus an identity reseed. Serializing test classes removes cross-test
// interference (identity races, mid-generation reads, baseline drift);
// the suite is small enough that serial execution costs ~1-2 seconds.
[assembly: CollectionBehavior(DisableTestParallelization = true)]