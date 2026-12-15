namespace HighPerformanceGrid.DataGenerator;

/// Deterministic synthetic row generation. Every value derives from the row
/// number n via modular arithmetic - no RNG, fully reproducible. The formulas
/// mirror database/seed/01_seed_reference_and_demo_data.sql, scaled to
/// arbitrary volumes (the seed script itself stops at 1000 registrations;
/// large datasets come from this generator, per its header comment).
///
/// Generation is synchronous (IEnumerable) on purpose: SqlBulkCopy is the
/// bottleneck, and a lazy sync iterator avoids async-iterator overhead at
/// 10M-row scale. Batching is the caller's concern.
public sealed class RegistrationDataGenerator
{
    /// Prefix marking generator-created MainEntity rows; --reset/--clean
    /// delete exactly these (seed rows use 'Entity-').
    public const string EntityNamePrefix = "GenEntity-";

    private static readonly string[] Statuses = ["Active", "Pending", "Suspended", "Closed"];
    private static readonly string[] TransactionTypes = ["Sale", "Refund", "Adjustment", "Fee"];

    // Two years expressed in hours - keeps generated RegistrationDate values
    // inside a realistic, sortable window.
    private const long HoursPerTwoYears = 17_520;

    private readonly ReferenceCatalog _catalog;
    private readonly IdentityBases _bases;
    private readonly DateTimeOffset _startUtc;

    public RegistrationDataGenerator(ReferenceCatalog catalog, IdentityBases bases, DateTimeOffset startUtc)
    {
        _catalog = catalog;
        _bases = bases;
        // Truncate to milliseconds so DATETIME2(3) values round-trip exactly.
        _startUtc = startUtc.AddTicks(-startUtc.Ticks % TimeSpan.TicksPerMillisecond);
    }

    /// Yields rows in batches of at most batchSize (last batch may be smaller).
    public IEnumerable<IReadOnlyList<GeneratedRow>> Batches(long rowCount, int batchSize)
    {
        List<GeneratedRow> batch = new(batchSize);
        for (long n = 1; n <= rowCount; n++)
        {
            batch.Add(CreateRow(n));
            if (batch.Count == batchSize)
            {
                yield return batch;
                batch = new List<GeneratedRow>(batchSize);
            }
        }

        if (batch.Count > 0)
            yield return batch;
    }

    /// Total ChildRecord rows generated for rowCount registrations (sum of n % 5).
    public static long TotalChildren(long rowCount) => ChildrenBefore(rowCount + 1);

    /// Total TransactionRecord rows generated for rowCount registrations (sum of n % 4).
    public static long TotalTransactions(long rowCount) => TransactionsBefore(rowCount + 1);

    // Sum of (m % 5) for m = 1..n-1, closed form (partial loop runs <= 4 times).
    private static long ChildrenBefore(long n)
    {
        long fullCycles = (n - 1) / 5;
        long partial = 0;
        for (long m = fullCycles * 5 + 1; m <= n - 1; m++)
            partial += m % 5;
        return fullCycles * 10 + partial; // 1+2+3+4+0 = 10 per full cycle
    }

    // Sum of (m % 4) for m = 1..n-1, closed form (partial loop runs <= 3 times).
    private static long TransactionsBefore(long n)
    {
        long fullCycles = (n - 1) / 4;
        long partial = 0;
        for (long m = fullCycles * 4 + 1; m <= n - 1; m++)
            partial += m % 4;
        return fullCycles * 6 + partial; // 1+2+3+0 = 6 per full cycle
    }

    private GeneratedRow CreateRow(long n)
    {
        var category = _catalog.Categories[(int)((n * 5) % _catalog.Categories.Count)];
        var organization = _catalog.Organizations[(int)((n * 13) % _catalog.Organizations.Count)];
        var provider = n % 3 == 0 ? null : _catalog.Providers[(int)((n * 17) % _catalog.Providers.Count)];

        long entityId = _bases.MainEntity + n;
        long registrationId = _bases.Registration + n;
        var registrationDate = _startUtc.AddHours(-((n * 8) % HoursPerTwoYears));

        var entity = new MainEntityRow(
            entityId,
            $"{EntityNamePrefix}{n:D7}",
            category.Id,
            $"EXTG-{n:D8}",
            _startUtc.UtcDateTime);

        var registration = new RegistrationRow(
            registrationId,
            entityId,
            organization.Id,
            provider?.Id,
            Statuses[(int)(n % 4)],
            registrationDate.UtcDateTime,
            $"Generated registration {n}",
            _startUtc.UtcDateTime);

        // Children: n % 5 per registration (0-4), ids continue globally so
        // they never collide with existing or previously generated rows.
        int childCount = (int)(n % 5);
        long childIdBase = _bases.ChildRecord + 1 + ChildrenBefore(n);
        var children = new List<ChildRecordRow>(childCount);
        for (int k = 1; k <= childCount; k++)
        {
            children.Add(new ChildRecordRow(
                childIdBase + k - 1,
                entityId,
                $"ChildType-{(k % 3) + 1}",
                $"Generated child of entity {entityId} #{k}",
                (decimal)((n * 37 + k * 11) % 500 + 10),
                _startUtc.AddHours(-((entityId + k) % HoursPerTwoYears)).UtcDateTime,
                _startUtc.UtcDateTime));
        }

        // Transactions: n % 4 per registration (0-3).
        int transactionCount = (int)(n % 4);
        long transactionIdBase = _bases.TransactionRecord + 1 + TransactionsBefore(n);
        var transactions = new List<TransactionRecordRow>(transactionCount);
        decimal transactionTotal = 0m;
        for (int k = 1; k <= transactionCount; k++)
        {
            var amount = (decimal)((n * 91 + k * 13) % 2000 + 5);
            transactionTotal += amount;
            transactions.Add(new TransactionRecordRow(
                transactionIdBase + k - 1,
                entityId,
                TransactionTypes[(int)((n + k) % 4)],
                amount,
                _startUtc.AddDays(-((n * 3 + k) % 365)).UtcDateTime,
                $"TXNG-{entityId}-{k}",
                _startUtc.UtcDateTime));
        }

        // Grid row is consistent by construction: the generated entity is
        // 1:1 with this registration, so its aggregates are exactly the
        // children/transactions created above.
        var grid = new GridRow(
            registrationId,
            entityId,
            organization.Id,
            provider?.Id,
            category.Id,
            entity.Name,
            category.Name,
            organization.Name,
            provider?.Name,
            registration.Status,
            registration.RegistrationDate,
            childCount,
            transactionTotal,
            _startUtc.UtcDateTime);

        return new GeneratedRow(entity, registration, children, transactions, grid);
    }
}