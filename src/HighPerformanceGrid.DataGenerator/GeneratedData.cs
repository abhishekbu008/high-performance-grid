namespace HighPerformanceGrid.DataGenerator;

// Row shapes mirroring dbo.MainEntity / dbo.MainEntityRegistration /
// dbo.ChildRecord / dbo.TransactionRecord / dbo.RegistrationGrid
// (see database/schema/02_create_tables.sql). DataTable column names in
// BulkTables mirror these property names 1:1 so SqlBulkCopy needs no
// explicit ColumnMappings.

public sealed record MainEntityRow(
    long MainEntityId,
    string Name,
    long CategoryId,
    string ExternalReference,
    DateTime CreatedAtUtc);

public sealed record RegistrationRow(
    long RegistrationId,
    long MainEntityId,
    long OrganizationId,
    long? ProviderId,
    string Status,
    DateTime RegistrationDate,
    string? Notes,
    DateTime CreatedAtUtc);

public sealed record ChildRecordRow(
    long ChildRecordId,
    long MainEntityId,
    string ChildType,
    string Description,
    decimal Amount,
    DateTime RecordedAtUtc,
    DateTime CreatedAtUtc);

public sealed record TransactionRecordRow(
    long TransactionRecordId,
    long MainEntityId,
    string TransactionType,
    decimal Amount,
    DateTime TransactionDate,
    string Reference,
    DateTime CreatedAtUtc);

public sealed record GridRow(
    long RegistrationId,
    long MainEntityId,
    long OrganizationId,
    long? ProviderId,
    long CategoryId,
    string MainEntityName,
    string CategoryName,
    string OrganizationName,
    string? ProviderName,
    string Status,
    DateTime RegistrationDate,
    int ChildCount,
    decimal TransactionTotal,
    DateTime LastUpdatedUtc);

/// One generated registration plus every row that depends on it.
/// One generated MainEntity per registration (1:1) keeps ChildCount /
/// TransactionTotal trivially consistent: the grid row's aggregates are
/// exactly this registration's own children/transactions.
public sealed record GeneratedRow(
    MainEntityRow Entity,
    RegistrationRow Registration,
    IReadOnlyList<ChildRecordRow> Children,
    IReadOnlyList<TransactionRecordRow> Transactions,
    GridRow Grid);

/// A reference row (category / organization / provider) the generator
/// attaches new registrations to. Loaded from the seeded database.
public sealed record ReferenceEntry(long Id, string Name);

public sealed record ReferenceCatalog(
    IReadOnlyList<ReferenceEntry> Categories,
    IReadOnlyList<ReferenceEntry> Organizations,
    IReadOnlyList<ReferenceEntry> Providers);

/// Highest existing identity value per table; generated rows continue from there.
public sealed record IdentityBases(long MainEntity, long Registration, long ChildRecord, long TransactionRecord);

public sealed record ResetCounts(long GridRows, long Registrations, long Children, long Transactions, long Entities);

public sealed record VerificationResult(
    long GeneratedRegistrations,
    long GeneratedGridRows,
    long TotalRegistrations,
    long TotalGridRows,
    long MismatchedGridRows);