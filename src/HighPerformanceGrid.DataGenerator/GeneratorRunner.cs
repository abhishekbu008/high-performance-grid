using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace HighPerformanceGrid.DataGenerator;

/// Orchestration: parse options, resolve the connection, load the reference
/// catalog and identity bases, optionally reset/clean previously generated
/// rows, then stream deterministic batches through SqlBulkCopy, reseed
/// identities and verify the result. Exit codes: 0 success, 1 runtime
/// error, 2 usage error.
public static class GeneratorRunner
{
    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Any(a => a is "-h" or "--help"))
        {
            Usage.Print();
            return 0;
        }

        GeneratorOptions options;
        try
        {
            options = GeneratorOptions.Parse(args);
        }
        catch (GeneratorUsageException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            Usage.Print();
            return 2;
        }

        string connectionString;
        try
        {
            connectionString = ConnectionResolver.Resolve(options.ConnectionOverride);
        }
        catch (InvalidOperationException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }

        await using var connection = new SqlConnection(connectionString);
        try
        {
            await connection.OpenAsync();
        }
        catch (SqlException ex)
        {
            Console.Error.WriteLine($"error: cannot open SQL connection ({ex.Message})");
            return 1;
        }

        try
        {
            return await RunGenerationAsync(connection, options);
        }
        catch (SqlException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> RunGenerationAsync(SqlConnection connection, GeneratorOptions options)
    {
        var stopwatch = Stopwatch.StartNew();

        Console.WriteLine("HighPerformanceGrid DataGenerator");
        Console.WriteLine($"Profile {options.ProfileLabel}: {options.RowCount:N0} registrations | batch size {options.BatchSize:N0} | reset: {(options.Reset ? "yes" : "no")}");

        var catalog = await GeneratorSql.LoadReferenceCatalogAsync(connection);
        if (catalog.Categories.Count == 0 || catalog.Organizations.Count == 0 || catalog.Providers.Count == 0)
        {
            Console.Error.WriteLine("error: reference data is missing. Run database/apply-all.ps1 first (seed 01 must populate Category/Organization/Provider).");
            return 1;
        }
        Console.WriteLine($"Reference data: {catalog.Categories.Count} categories, {catalog.Organizations.Count} organizations, {catalog.Providers.Count} providers.");

        var bases = await GeneratorSql.LoadIdentityBasesAsync(connection);
        Console.WriteLine($"Identity bases: MainEntity={bases.MainEntity:N0}, Registration={bases.Registration:N0}, ChildRecord={bases.ChildRecord:N0}, TransactionRecord={bases.TransactionRecord:N0}");

        if (options.Reset || options.Clean)
        {
            var deleted = await GeneratorSql.ResetGeneratedDataAsync(connection);
            Console.WriteLine($"Reset: deleted {deleted.GridRows:N0} grid rows, {deleted.Registrations:N0} registrations, {deleted.Children:N0} child records, {deleted.Transactions:N0} transaction records, {deleted.Entities:N0} entities.");

            if (options.Clean)
            {
                Console.WriteLine("Clean mode: nothing generated. Done.");
                return 0;
            }
        }

        return await LoadBatchesAsync(connection, options, catalog, bases, stopwatch);
    }

    private static async Task<int> LoadBatchesAsync(
        SqlConnection connection,
        GeneratorOptions options,
        ReferenceCatalog catalog,
        IdentityBases bases,
        Stopwatch stopwatch)
    {
        var loader = new BulkLoader(connection, options.BatchSize);
        var entities = BulkTables.CreateEntities();
        var registrations = BulkTables.CreateRegistrations();
        var children = BulkTables.CreateChildren();
        var transactions = BulkTables.CreateTransactions();
        var grid = BulkTables.CreateGrid();

        var generator = new RegistrationDataGenerator(catalog, bases, DateTimeOffset.UtcNow);
        var expectedChildren = RegistrationDataGenerator.TotalChildren(options.RowCount);
        var expectedTransactions = RegistrationDataGenerator.TotalTransactions(options.RowCount);
        var expectedRows = options.RowCount * 3 + expectedChildren + expectedTransactions;

        long rowsWritten = 0;
        Console.WriteLine("Bulk loading...");

        foreach (var batch in generator.Batches(options.RowCount, options.BatchSize))
        {
            long batchChildren = 0;
            long batchTransactions = 0;

            foreach (var row in batch)
            {
                var entity = row.Entity;
                var registration = row.Registration;
                var gridRow = row.Grid;

                AddRow(entities, entity.MainEntityId, entity.Name, entity.CategoryId, entity.ExternalReference, entity.CreatedAtUtc);
                AddRow(registrations, registration.RegistrationId, registration.MainEntityId, registration.OrganizationId,
                    registration.ProviderId, registration.Status, registration.RegistrationDate, registration.Notes, registration.CreatedAtUtc);
                foreach (var child in row.Children)
                    AddRow(children, child.ChildRecordId, child.MainEntityId, child.ChildType, child.Description,
                        child.Amount, child.RecordedAtUtc, child.CreatedAtUtc);
                foreach (var transaction in row.Transactions)
                    AddRow(transactions, transaction.TransactionRecordId, transaction.MainEntityId, transaction.TransactionType,
                        transaction.Amount, transaction.TransactionDate, transaction.Reference, transaction.CreatedAtUtc);
                AddRow(grid, gridRow.RegistrationId, gridRow.MainEntityId, gridRow.OrganizationId, gridRow.ProviderId,
                    gridRow.CategoryId, gridRow.MainEntityName, gridRow.CategoryName, gridRow.OrganizationName,
                    gridRow.ProviderName, gridRow.Status, gridRow.RegistrationDate, gridRow.ChildCount,
                    gridRow.TransactionTotal, gridRow.LastUpdatedUtc);

                batchChildren += row.Children.Count;
                batchTransactions += row.Transactions.Count;
            }

            // FK-safe order: entities first, then registrations and their
            // children/transactions, grid last (no FKs on the read model).
            await loader.FlushAsync("dbo.MainEntity", entities);
            await loader.FlushAsync("dbo.MainEntityRegistration", registrations);
            await loader.FlushAsync("dbo.ChildRecord", children);
            await loader.FlushAsync("dbo.TransactionRecord", transactions);
            await loader.FlushAsync("dbo.RegistrationGrid", grid);

            entities.Clear();
            registrations.Clear();
            children.Clear();
            transactions.Clear();
            grid.Clear();

            rowsWritten += (long)batch.Count * 3 + batchChildren + batchTransactions;
            PrintProgress(rowsWritten, expectedRows, stopwatch.Elapsed);
        }

        Console.WriteLine();
        var rate = rowsWritten / Math.Max(stopwatch.Elapsed.TotalSeconds, 1e-9);
        Console.WriteLine($"Bulk load complete in {stopwatch.Elapsed:hh\\:mm\\:ss} ({rowsWritten:N0} rows, {rate:N0} rows/s).");

        await GeneratorSql.ReseedIdentitiesAsync(connection);

        var verification = await GeneratorSql.VerifyAsync(connection);
        PrintVerification(verification, options.RowCount);

        var ok = verification.GeneratedRegistrations == options.RowCount
            && verification.GeneratedGridRows == options.RowCount
            && verification.TotalGridRows == verification.TotalRegistrations
            && verification.MismatchedGridRows == 0;

        if (!ok)
        {
            Console.Error.WriteLine("error: verification failed - see the counts above.");
            return 1;
        }

        return 0;
    }

    private static void AddRow(DataTable table, params object?[] values)
    {
        var row = table.NewRow();
        for (int i = 0; i < values.Length; i++)
            row[i] = values[i] is null ? DBNull.Value : values[i];
        table.Rows.Add(row);
    }

    private static void PrintProgress(long rowsWritten, long expectedRows, TimeSpan elapsed)
    {
        var rate = elapsed.TotalSeconds > 0 ? rowsWritten / elapsed.TotalSeconds : 0;
        Console.Write($"\r  {rowsWritten,12:N0} / {expectedRows,12:N0} rows ({rate:N0} rows/s, {elapsed:mm\\:ss})");
    }

    private static void PrintVerification(VerificationResult result, long expectedGenerated)
    {
        Console.WriteLine("Verification:");
        Console.WriteLine($"  generated registrations : {result.GeneratedRegistrations:N0} (expected {expectedGenerated:N0})");
        Console.WriteLine($"  generated grid rows     : {result.GeneratedGridRows:N0} (expected {expectedGenerated:N0})");
        Console.WriteLine($"  total registrations     : {result.TotalRegistrations:N0}");
        Console.WriteLine($"  total grid rows         : {result.TotalGridRows:N0}");
        Console.WriteLine($"  aggregate mismatches    : {result.MismatchedGridRows:N0}");
    }
}