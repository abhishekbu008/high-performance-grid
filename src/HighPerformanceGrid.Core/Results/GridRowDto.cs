namespace HighPerformanceGrid.Core.Results;

/// <summary>
/// One grid row. Contract: exactly one row per RegistrationId - the grid
/// queries the denormalized RegistrationGrid read model, which enforces 1:1
/// with MainEntityRegistration (no fan-out joins, no DISTINCT).
/// </summary>
public sealed record GridRowDto(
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
    decimal TransactionTotal);