using HighPerformanceGrid.DataGenerator;

namespace HighPerformanceGrid.UnitTests.DataGenerator;

/// Pure-logic tests for the Phase 7 deterministic generator: no database,
/// no wall-clock dependence beyond the injected start timestamp. These lock
/// in the reproducibility contract that large-volume loads depend on.
public class RegistrationDataGeneratorTests
{
    private static readonly DateTimeOffset StartUtc = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    private static ReferenceCatalog CreateCatalog() => new(
        Enumerable.Range(1, 12).Select(i => new ReferenceEntry(i, $"Category-{i:00}")).ToList(),
        Enumerable.Range(1, 40).Select(i => new ReferenceEntry(i, $"Organization-{i:000}")).ToList(),
        Enumerable.Range(1, 80).Select(i => new ReferenceEntry(i, $"Provider-{i:000}")).ToList());

    private static IdentityBases CreateBases() => new(300, 1000, 600, 450);

    private static List<GeneratedRow> Generate(
        int rowCount,
        int batchSize = 7,
        ReferenceCatalog? catalog = null,
        IdentityBases? bases = null,
        DateTimeOffset? start = null)
    {
        var generator = new RegistrationDataGenerator(
            catalog ?? CreateCatalog(), bases ?? CreateBases(), start ?? StartUtc);
        return generator.Batches(rowCount, batchSize).SelectMany(batch => batch).ToList();
    }

    [Fact]
    public void Same_inputs_produce_identical_rows()
    {
        var first = Generate(250);
        var second = Generate(250);

        // xUnit's Assert.Equal performs sequence comparison on IEnumerable.
        Assert.Equal(Projection(first), Projection(second));
    }

    [Fact]
    public void Batches_respect_batch_size_and_cover_every_row()
    {
        var generator = new RegistrationDataGenerator(CreateCatalog(), CreateBases(), StartUtc);
        var batches = generator.Batches(1000, 7).ToList();

        Assert.Equal(143, batches.Count); // 142 full batches of 7 + one of 6
        Assert.All(batches.Take(142), batch => Assert.Equal(7, batch.Count));
        Assert.Equal(6, batches[^1].Count);
        Assert.Equal(1000, batches.Sum(batch => batch.Count));
    }

    [Fact]
    public void Row_count_smaller_than_batch_yields_single_batch()
    {
        var generator = new RegistrationDataGenerator(CreateCatalog(), CreateBases(), StartUtc);
        var batch = Assert.Single(generator.Batches(3, 50));

        Assert.Equal(3, batch.Count);
    }

    [Fact]
    public void Closed_form_child_and_transaction_totals_match_actual_rows()
    {
        const int rowCount = 1000;
        var rows = Generate(rowCount);

        Assert.Equal(rowCount, rows.Count);
        Assert.Equal(rows.Sum(r => r.Children.Count), RegistrationDataGenerator.TotalChildren(rowCount));
        Assert.Equal(rows.Sum(r => r.Transactions.Count), RegistrationDataGenerator.TotalTransactions(rowCount));

        // Spot values: sum(n % 5) over 1..1000 = 200 cycles x 10;
        // sum(n % 4) over 1..1000 = 250 cycles x 6.
        Assert.Equal(2000L, RegistrationDataGenerator.TotalChildren(rowCount));
        Assert.Equal(1500L, RegistrationDataGenerator.TotalTransactions(rowCount));
    }

    [Fact]
    public void Identity_ids_continue_from_bases_and_are_unique()
    {
        var bases = CreateBases();
        var rows = Generate(500, bases: bases);

        AssertContiguous(rows.Select(r => r.Entity.MainEntityId), bases.MainEntity + 1, 500);
        AssertContiguous(rows.Select(r => r.Registration.RegistrationId), bases.Registration + 1, 500);
        AssertContiguous(
            rows.SelectMany(r => r.Children).Select(c => c.ChildRecordId),
            bases.ChildRecord + 1,
            RegistrationDataGenerator.TotalChildren(500));
        AssertContiguous(
            rows.SelectMany(r => r.Transactions).Select(t => t.TransactionRecordId),
            bases.TransactionRecord + 1,
            RegistrationDataGenerator.TotalTransactions(500));
    }

    [Fact]
    public void Grid_aggregates_and_denormalized_names_match_the_generated_rows()
    {
        var catalog = CreateCatalog();
        var rows = Generate(300, catalog: catalog);

        foreach (var row in rows)
        {
            // Aggregates are consistent by construction (1:1 entity:registration).
            Assert.Equal(row.Children.Count, row.Grid.ChildCount);
            Assert.Equal(row.Transactions.Sum(t => t.Amount), row.Grid.TransactionTotal);

            // Source columns mirror the registration/entity exactly.
            Assert.Equal(row.Registration.RegistrationId, row.Grid.RegistrationId);
            Assert.Equal(row.Registration.MainEntityId, row.Grid.MainEntityId);
            Assert.Equal(row.Registration.OrganizationId, row.Grid.OrganizationId);
            Assert.Equal(row.Registration.ProviderId, row.Grid.ProviderId);
            Assert.Equal(row.Registration.Status, row.Grid.Status);
            Assert.Equal(row.Registration.RegistrationDate, row.Grid.RegistrationDate);
            Assert.Equal(row.Entity.Name, row.Grid.MainEntityName);

            // Denormalized names come from the reference catalog.
            Assert.Equal(catalog.Categories.Single(c => c.Id == row.Grid.CategoryId).Name, row.Grid.CategoryName);
            Assert.Equal(catalog.Organizations.Single(o => o.Id == row.Grid.OrganizationId).Name, row.Grid.OrganizationName);
            if (row.Grid.ProviderId is null)
                Assert.Null(row.Grid.ProviderName);
            else
                Assert.Equal(catalog.Providers.Single(p => p.Id == row.Grid.ProviderId).Name, row.Grid.ProviderName);
        }
    }

    [Fact]
    public void Provider_status_and_labels_follow_the_modular_rules()
    {
        var rows = Generate(300);

        for (int i = 0; i < rows.Count; i++)
        {
            long n = i + 1;
            var row = rows[i];

            // Provider assigned unless n % 3 == 0 (mirrors the seed script).
            Assert.Equal(n % 3 == 0, row.Registration.ProviderId is null);

            var expectedStatus = (n % 4) switch
            {
                0 => "Active",
                1 => "Pending",
                2 => "Suspended",
                _ => "Closed"
            };
            Assert.Equal(expectedStatus, row.Registration.Status);

            Assert.Equal($"GenEntity-{n:D7}", row.Entity.Name);
            Assert.Equal($"EXTG-{n:D8}", row.Entity.ExternalReference);
            Assert.Equal($"Generated registration {n}", row.Registration.Notes);
        }
    }

    [Fact]
    public void Foreign_keys_reference_catalog_entries_and_dates_stay_in_the_window()
    {
        var catalog = CreateCatalog();
        var categoryIds = catalog.Categories.Select(c => c.Id).ToHashSet();
        var organizationIds = catalog.Organizations.Select(o => o.Id).ToHashSet();
        var providerIds = catalog.Providers.Select(p => p.Id).ToHashSet();

        var rows = Generate(1000, catalog: catalog);

        foreach (var row in rows)
        {
            Assert.Contains(row.Entity.CategoryId, categoryIds);
            Assert.Contains(row.Registration.OrganizationId, organizationIds);
            if (row.Registration.ProviderId is not null)
                Assert.Contains(row.Registration.ProviderId.Value, providerIds);

            // RegistrationDate spread over two years before the start instant.
            Assert.InRange(row.Registration.RegistrationDate,
                StartUtc.AddHours(-17_520).UtcDateTime, StartUtc.UtcDateTime);
        }
    }

    // Projects every generated row (including children/transactions) to a
    // stable string so determinism can be compared with SequenceEqual.
    private static IEnumerable<string> Projection(IEnumerable<GeneratedRow> rows) =>
        rows.Select(r => string.Join('|',
            r.Entity.MainEntityId, r.Entity.Name, r.Entity.CategoryId,
            r.Entity.ExternalReference, r.Entity.CreatedAtUtc.ToString("O"),
            r.Registration.RegistrationId, r.Registration.MainEntityId, r.Registration.OrganizationId,
            r.Registration.ProviderId?.ToString() ?? "null", r.Registration.Status,
            r.Registration.RegistrationDate.ToString("O"), r.Registration.Notes,
            r.Registration.CreatedAtUtc.ToString("O"),
            string.Join(",", r.Children.Select(c =>
                $"{c.ChildRecordId}:{c.ChildType}:{c.Amount}:{c.RecordedAtUtc:O}")),
            string.Join(",", r.Transactions.Select(t =>
                $"{t.TransactionRecordId}:{t.TransactionType}:{t.Amount}:{t.TransactionDate:O}:{t.Reference}")),
            r.Grid.RegistrationId, r.Grid.MainEntityId, r.Grid.OrganizationId,
            r.Grid.ProviderId?.ToString() ?? "null", r.Grid.CategoryId, r.Grid.MainEntityName,
            r.Grid.CategoryName, r.Grid.OrganizationName, r.Grid.ProviderName ?? "null",
            r.Grid.Status, r.Grid.RegistrationDate.ToString("O"), r.Grid.ChildCount,
            r.Grid.TransactionTotal, r.Grid.LastUpdatedUtc.ToString("O")));

    private static void AssertContiguous(IEnumerable<long> ids, long expectedFirst, long expectedCount)
    {
        var ordered = ids.OrderBy(id => id).ToList();

        Assert.Equal(expectedCount, ordered.Count);
        Assert.Equal(expectedCount, ordered.Distinct().Count());
        Assert.Equal(expectedFirst, ordered.First());
        Assert.Equal(expectedFirst + expectedCount - 1, ordered.Last());
    }
}