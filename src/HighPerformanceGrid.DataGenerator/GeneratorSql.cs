using Microsoft.Data.SqlClient;

namespace HighPerformanceGrid.DataGenerator;

/// All SQL used by the runner: reference-catalog and identity-base loading,
/// reset/clean deletes, identity reseeding and post-load verification.
/// Table/column names are internal constants - nothing user-controlled is
/// interpolated; the generated-entity prefix is parameterized.
internal static class GeneratorSql
{
    public static async Task<ReferenceCatalog> LoadReferenceCatalogAsync(SqlConnection connection)
    {
        return new ReferenceCatalog(
            await LoadReferencesAsync(connection, "Category", "CategoryId"),
            await LoadReferencesAsync(connection, "Organization", "OrganizationId"),
            await LoadReferencesAsync(connection, "Provider", "ProviderId"));
    }

    private static async Task<IReadOnlyList<ReferenceEntry>> LoadReferencesAsync(
        SqlConnection connection, string table, string idColumn)
    {
        var entries = new List<ReferenceEntry>();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {idColumn}, Name FROM dbo.{table} ORDER BY {idColumn};";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            entries.Add(new ReferenceEntry(reader.GetInt64(0), reader.GetString(1)));
        return entries;
    }

    public static async Task<IdentityBases> LoadIdentityBasesAsync(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                (SELECT ISNULL(MAX(MainEntityId), 0)        FROM dbo.MainEntity),
                (SELECT ISNULL(MAX(RegistrationId), 0)      FROM dbo.MainEntityRegistration),
                (SELECT ISNULL(MAX(ChildRecordId), 0)       FROM dbo.ChildRecord),
                (SELECT ISNULL(MAX(TransactionRecordId), 0) FROM dbo.TransactionRecord);
            """;
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        return new IdentityBases(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3));
    }

    /// Deletes exactly the generator-created rows (MainEntity.Name LIKE
    /// 'GenEntity-%'), in FK-safe order. Seed rows are untouched.
    public static async Task<ResetCounts> ResetGeneratedDataAsync(SqlConnection connection)
    {
        const string prefix = RegistrationDataGenerator.EntityNamePrefix;

        long gridRows = await ExecuteDeleteAsync(connection, """
            DELETE g FROM dbo.RegistrationGrid g
            INNER JOIN dbo.MainEntityRegistration r ON r.RegistrationId = g.RegistrationId
            INNER JOIN dbo.MainEntity me ON me.MainEntityId = r.MainEntityId
            WHERE me.Name LIKE @prefix + '%';
            """, prefix);

        long registrations = await ExecuteDeleteAsync(connection, """
            DELETE r FROM dbo.MainEntityRegistration r
            INNER JOIN dbo.MainEntity me ON me.MainEntityId = r.MainEntityId
            WHERE me.Name LIKE @prefix + '%';
            """, prefix);

        long children = await ExecuteDeleteAsync(connection, """
            DELETE c FROM dbo.ChildRecord c
            INNER JOIN dbo.MainEntity me ON me.MainEntityId = c.MainEntityId
            WHERE me.Name LIKE @prefix + '%';
            """, prefix);

        long transactions = await ExecuteDeleteAsync(connection, """
            DELETE t FROM dbo.TransactionRecord t
            INNER JOIN dbo.MainEntity me ON me.MainEntityId = t.MainEntityId
            WHERE me.Name LIKE @prefix + '%';
            """, prefix);

        long entities = await ExecuteDeleteAsync(connection, """
            DELETE FROM dbo.MainEntity WHERE Name LIKE @prefix + '%';
            """, prefix);

        return new ResetCounts(gridRows, registrations, children, transactions, entities);
    }

    private static async Task<long> ExecuteDeleteAsync(SqlConnection connection, string sql, string prefix)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        // Reset/clean on million-row datasets legitimately runs for minutes;
        // the ADO.NET default of 30 s is too short for these bulk deletes.
        command.CommandTimeout = 600;
        command.Parameters.Add("@prefix", System.Data.SqlDbType.NVarChar, 50).Value = prefix;
        return await command.ExecuteNonQueryAsync();
    }

    /// SqlBulkCopy with KeepIdentity does NOT advance the identity seeds,
    /// so later application writes (stored procedures) would collide with
    /// the explicitly inserted IDs. Reseed every identity table to its
    /// current maximum after a load.
    public static async Task ReseedIdentitiesAsync(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @max bigint;

            SET @max = (SELECT ISNULL(MAX(MainEntityId), 0) FROM dbo.MainEntity);
            DBCC CHECKIDENT ('dbo.MainEntity', RESEED, @max);

            SET @max = (SELECT ISNULL(MAX(RegistrationId), 0) FROM dbo.MainEntityRegistration);
            DBCC CHECKIDENT ('dbo.MainEntityRegistration', RESEED, @max);

            SET @max = (SELECT ISNULL(MAX(ChildRecordId), 0) FROM dbo.ChildRecord);
            DBCC CHECKIDENT ('dbo.ChildRecord', RESEED, @max);

            SET @max = (SELECT ISNULL(MAX(TransactionRecordId), 0) FROM dbo.TransactionRecord);
            DBCC CHECKIDENT ('dbo.TransactionRecord', RESEED, @max);
            """;
        await command.ExecuteNonQueryAsync();
    }

    /// Count of generator-created entities currently in the database. Used
    /// to make verification delta-aware: an append run (--rows without
    /// --reset on a non-empty generated set) must end at
    /// previouslyGenerated + thisRun's RowCount, not thisRun's RowCount.
    public static async Task<long> CountGeneratedAsync(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM dbo.MainEntity WHERE Name LIKE @prefix + '%';";
        command.Parameters.Add("@prefix", System.Data.SqlDbType.NVarChar, 50)
            .Value = RegistrationDataGenerator.EntityNamePrefix;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    /// Set-based verification: generated counts must equal the requested
    /// row count, global grid/registration totals must match 1:1, and no
    /// generated grid row may disagree with its source aggregates.
    public static async Task<VerificationResult> VerifyAsync(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            ;WITH Gen AS
            (
                SELECT r.RegistrationId
                FROM dbo.MainEntityRegistration r
                INNER JOIN dbo.MainEntity me ON me.MainEntityId = r.MainEntityId
                WHERE me.Name LIKE @prefix + '%'
            ),
            ChildAgg AS
            (
                SELECT MainEntityId, COUNT(*) AS ChildCount
                FROM dbo.ChildRecord
                GROUP BY MainEntityId
            ),
            TxAgg AS
            (
                SELECT MainEntityId, SUM(Amount) AS TransactionTotal
                FROM dbo.TransactionRecord
                GROUP BY MainEntityId
            )
            SELECT
                (SELECT COUNT(*) FROM Gen) AS GeneratedRegistrations,
                (SELECT COUNT(*) FROM dbo.RegistrationGrid g
                 INNER JOIN Gen ON Gen.RegistrationId = g.RegistrationId) AS GeneratedGridRows,
                (SELECT COUNT(*) FROM dbo.MainEntityRegistration) AS TotalRegistrations,
                (SELECT COUNT(*) FROM dbo.RegistrationGrid) AS TotalGridRows,
                (SELECT COUNT(*)
                 FROM dbo.RegistrationGrid g
                 INNER JOIN dbo.MainEntity me ON me.MainEntityId = g.MainEntityId
                 LEFT JOIN ChildAgg ca ON ca.MainEntityId = g.MainEntityId
                 LEFT JOIN TxAgg ta ON ta.MainEntityId = g.MainEntityId
                 WHERE me.Name LIKE @prefix + '%'
                   AND (g.ChildCount <> ISNULL(ca.ChildCount, 0)
                        OR g.TransactionTotal <> ISNULL(ta.TransactionTotal, 0))) AS MismatchedGridRows;
            """;
        command.Parameters.Add("@prefix", System.Data.SqlDbType.NVarChar, 50)
            .Value = RegistrationDataGenerator.EntityNamePrefix;

        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        // COUNT(*) comes back as Int32 when it fits; normalize to Int64.
        return new VerificationResult(
            Convert.ToInt64(reader.GetValue(0)),
            Convert.ToInt64(reader.GetValue(1)),
            Convert.ToInt64(reader.GetValue(2)),
            Convert.ToInt64(reader.GetValue(3)),
            Convert.ToInt64(reader.GetValue(4)));
    }
}