using System.Data;
using Microsoft.Data.SqlClient;

namespace HighPerformanceGrid.DataGenerator;

/// SqlBulkCopy wrapper. KeepIdentity preserves the explicit identity values
/// produced by the generator (deterministic IDs); SqlBulkCopy issues
/// SET IDENTITY_INSERT ON automatically for identity destinations.
/// Callers flush small DataTable batches and Clear() them between batches,
/// so memory stays flat regardless of total row count.
internal sealed class BulkLoader
{
    private readonly SqlConnection _connection;
    private readonly int _batchSize;

    public BulkLoader(SqlConnection connection, int batchSize)
    {
        _connection = connection;
        _batchSize = batchSize;
    }

    public async Task FlushAsync(string destinationTable, DataTable data, CancellationToken cancellationToken = default)
    {
        if (data.Rows.Count == 0)
            return;

        // Note: Microsoft.Data.SqlClient only exposes the connection-based
        // constructor with three arguments (options + external transaction);
        // passing null for the transaction is the documented usage.
        using var bulkCopy = new SqlBulkCopy(_connection, SqlBulkCopyOptions.KeepIdentity, null)
        {
            DestinationTableName = destinationTable,
            BatchSize = _batchSize,
        };

        // Column names on the DataTable mirror the destination columns 1:1,
        // so no explicit ColumnMappings are required.
        await bulkCopy.WriteToServerAsync(data, cancellationToken);
    }
}