namespace HighPerformanceGrid.Api.Requests;

/// <summary>Body for POST /api/registrations. Field validation is owned by
/// usp_MainEntityRegistration_Insert (THROW 50001-50005 -> HTTP 400).</summary>
public sealed class RegistrationCreateRequest
{
    public long MainEntityId { get; set; }
    public long OrganizationId { get; set; }
    public long? ProviderId { get; set; }
    public string? Status { get; set; }
    public DateTime RegistrationDate { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Body for PUT /api/registrations/{id}.</summary>
public sealed class RegistrationUpdateRequest
{
    public string? Status { get; set; }
    public DateTime RegistrationDate { get; set; }
    public string? Notes { get; set; }
}

/// <summary>Body for PUT /api/registrations/{id}/organization.</summary>
public sealed class OrganizationReassignRequest
{
    public long OrganizationId { get; set; }
}

/// <summary>Body for PUT /api/registrations/{id}/provider.</summary>
public sealed class ProviderAssignRequest
{
    public long ProviderId { get; set; }
}