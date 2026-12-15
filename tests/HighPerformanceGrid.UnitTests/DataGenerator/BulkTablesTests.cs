using System.Data;
using HighPerformanceGrid.DataGenerator;

namespace HighPerformanceGrid.UnitTests.DataGenerator;

/// Guards the SqlBulkCopy name-based mapping: every DataTable column must
/// mirror its row record's property names and types exactly. A mismatch
/// would otherwise fail at runtime inside the bulk load instead of here.
public class BulkTablesTests
{
    [Fact]
    public void Entities_table_mirrors_MainEntityRow() =>
        AssertMirrors<MainEntityRow>(BulkTables.CreateEntities());

    [Fact]
    public void Registrations_table_mirrors_RegistrationRow() =>
        AssertMirrors<RegistrationRow>(BulkTables.CreateRegistrations());

    [Fact]
    public void Children_table_mirrors_ChildRecordRow() =>
        AssertMirrors<ChildRecordRow>(BulkTables.CreateChildren());

    [Fact]
    public void Transactions_table_mirrors_TransactionRecordRow() =>
        AssertMirrors<TransactionRecordRow>(BulkTables.CreateTransactions());

    [Fact]
    public void Grid_table_mirrors_GridRow() =>
        AssertMirrors<GridRow>(BulkTables.CreateGrid());

    private static void AssertMirrors<TRecord>(DataTable table)
    {
        var columnNames = table.Columns.Cast<DataColumn>()
            .Select(c => c.ColumnName)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        var propertyNames = typeof(TRecord).GetProperties()
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(propertyNames, columnNames);

        foreach (DataColumn column in table.Columns)
        {
            var property = typeof(TRecord).GetProperty(column.ColumnName);
            Assert.NotNull(property);

            // Nullable record properties (e.g. ProviderId, ProviderName) map
            // to non-nullable columns that receive DBNull.Value for nulls.
            var expectedType = Nullable.GetUnderlyingType(property!.PropertyType) ?? property.PropertyType;
            Assert.Equal(expectedType, column.DataType);
        }
    }
}