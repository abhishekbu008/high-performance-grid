using System.Data;

namespace HighPerformanceGrid.DataGenerator;

/// DataTable schemas for the bulk-copy targets. Column names mirror the
/// destination table columns 1:1 (via nameof on the row records), so
/// SqlBulkCopy needs no explicit ColumnMappings. Nullable columns are
/// typed non-nullable and receive DBNull.Value for null values.
/// Public so UnitTests can assert the schema/record mirroring.
public static class BulkTables
{
    public static DataTable CreateEntities()
    {
        var table = new DataTable("MainEntity");
        table.Columns.Add(nameof(MainEntityRow.MainEntityId), typeof(long));
        table.Columns.Add(nameof(MainEntityRow.Name), typeof(string));
        table.Columns.Add(nameof(MainEntityRow.CategoryId), typeof(long));
        table.Columns.Add(nameof(MainEntityRow.ExternalReference), typeof(string));
        table.Columns.Add(nameof(MainEntityRow.CreatedAtUtc), typeof(DateTime));
        return table;
    }

    public static DataTable CreateRegistrations()
    {
        var table = new DataTable("MainEntityRegistration");
        table.Columns.Add(nameof(RegistrationRow.RegistrationId), typeof(long));
        table.Columns.Add(nameof(RegistrationRow.MainEntityId), typeof(long));
        table.Columns.Add(nameof(RegistrationRow.OrganizationId), typeof(long));
        table.Columns.Add(nameof(RegistrationRow.ProviderId), typeof(long));
        table.Columns.Add(nameof(RegistrationRow.Status), typeof(string));
        table.Columns.Add(nameof(RegistrationRow.RegistrationDate), typeof(DateTime));
        table.Columns.Add(nameof(RegistrationRow.Notes), typeof(string));
        table.Columns.Add(nameof(RegistrationRow.CreatedAtUtc), typeof(DateTime));
        return table;
    }

    public static DataTable CreateChildren()
    {
        var table = new DataTable("ChildRecord");
        table.Columns.Add(nameof(ChildRecordRow.ChildRecordId), typeof(long));
        table.Columns.Add(nameof(ChildRecordRow.MainEntityId), typeof(long));
        table.Columns.Add(nameof(ChildRecordRow.ChildType), typeof(string));
        table.Columns.Add(nameof(ChildRecordRow.Description), typeof(string));
        table.Columns.Add(nameof(ChildRecordRow.Amount), typeof(decimal));
        table.Columns.Add(nameof(ChildRecordRow.RecordedAtUtc), typeof(DateTime));
        table.Columns.Add(nameof(ChildRecordRow.CreatedAtUtc), typeof(DateTime));
        return table;
    }

    public static DataTable CreateTransactions()
    {
        var table = new DataTable("TransactionRecord");
        table.Columns.Add(nameof(TransactionRecordRow.TransactionRecordId), typeof(long));
        table.Columns.Add(nameof(TransactionRecordRow.MainEntityId), typeof(long));
        table.Columns.Add(nameof(TransactionRecordRow.TransactionType), typeof(string));
        table.Columns.Add(nameof(TransactionRecordRow.Amount), typeof(decimal));
        table.Columns.Add(nameof(TransactionRecordRow.TransactionDate), typeof(DateTime));
        table.Columns.Add(nameof(TransactionRecordRow.Reference), typeof(string));
        table.Columns.Add(nameof(TransactionRecordRow.CreatedAtUtc), typeof(DateTime));
        return table;
    }

    public static DataTable CreateGrid()
    {
        var table = new DataTable("RegistrationGrid");
        table.Columns.Add(nameof(GridRow.RegistrationId), typeof(long));
        table.Columns.Add(nameof(GridRow.MainEntityId), typeof(long));
        table.Columns.Add(nameof(GridRow.OrganizationId), typeof(long));
        table.Columns.Add(nameof(GridRow.ProviderId), typeof(long));
        table.Columns.Add(nameof(GridRow.CategoryId), typeof(long));
        table.Columns.Add(nameof(GridRow.MainEntityName), typeof(string));
        table.Columns.Add(nameof(GridRow.CategoryName), typeof(string));
        table.Columns.Add(nameof(GridRow.OrganizationName), typeof(string));
        table.Columns.Add(nameof(GridRow.ProviderName), typeof(string));
        table.Columns.Add(nameof(GridRow.Status), typeof(string));
        table.Columns.Add(nameof(GridRow.RegistrationDate), typeof(DateTime));
        table.Columns.Add(nameof(GridRow.ChildCount), typeof(int));
        table.Columns.Add(nameof(GridRow.TransactionTotal), typeof(decimal));
        table.Columns.Add(nameof(GridRow.LastUpdatedUtc), typeof(DateTime));
        return table;
    }
}