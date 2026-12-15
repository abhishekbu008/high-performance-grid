namespace HighPerformanceGrid.Core.Commands;

/// <summary>
/// Input for dbo.usp_MainEntityRegistration_Insert.
/// Validation is owned by the stored procedure (THROW 50001-50005 / 50101-50104);
/// Core stays persistence-ignorant and imposes no rules of its own.
/// </summary>
public sealed record RegistrationCreateCommand(
    long MainEntityId,
    long OrganizationId,
    long? ProviderId,
    string Status,
    DateTime RegistrationDate,
    string? Notes);

/// <summary>Input for dbo.usp_MainEntityRegistration_Update.</summary>
public sealed record RegistrationUpdateCommand(
    long RegistrationId,
    string Status,
    DateTime RegistrationDate,
    string? Notes);