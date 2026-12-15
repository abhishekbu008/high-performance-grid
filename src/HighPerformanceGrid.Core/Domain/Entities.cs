namespace HighPerformanceGrid.Core.Domain;

// =====================================================================
// Durable entity POCOs mirroring the normalized source tables
// (see database/schema/02_create_tables.sql). Persistence-ignorant:
// no attributes, no base classes, BCL types only. Core has ZERO
// external dependencies by design.
// =====================================================================

/// <summary>Classification bucket for main entities.</summary>
public sealed class Category
{
    public long CategoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

/// <summary>Business organization registrations belong to.</summary>
public sealed class Organization
{
    public long OrganizationId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Region { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

/// <summary>Service provider; belongs to organizations via OrganizationProvider (M:N).</summary>
public sealed class Provider
{
    public long ProviderId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Specialty { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

/// <summary>M:N link: a provider can belong to multiple organizations and vice versa.</summary>
public sealed class OrganizationProvider
{
    public long OrganizationProviderId { get; set; }
    public long OrganizationId { get; set; }
    public long ProviderId { get; set; }
    public DateTime AssignedAtUtc { get; set; }
}

/// <summary>The primary business object; has many registrations, child records and transactions.</summary>
public sealed class MainEntity
{
    public long MainEntityId { get; set; }
    public string Name { get; set; } = string.Empty;
    public Category? Category { get; set; }
    public long CategoryId { get; set; }
    public string? ExternalReference { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

/// <summary>
/// A registration. RegistrationId is the unique grid identity.
/// One MainEntity can have registrations with DIFFERENT Organizations;
/// ProviderId is nullable (assignment is optional).
/// </summary>
public sealed class MainEntityRegistration
{
    public long RegistrationId { get; set; }
    public long MainEntityId { get; set; }
    public long OrganizationId { get; set; }
    public long? ProviderId { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime RegistrationDate { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

/// <summary>One-to-many from MainEntity. Never joined into the grid; the grid shows the maintained ChildCount aggregate.</summary>
public sealed class ChildRecord
{
    public long ChildRecordId { get; set; }
    public long MainEntityId { get; set; }
    public string? ChildType { get; set; }
    public string? Description { get; set; }
    public decimal Amount { get; set; }
    public DateTime RecordedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>One-to-many from MainEntity. Never joined into the grid; the grid shows the maintained TransactionTotal aggregate.</summary>
public sealed class TransactionRecord
{
    public long TransactionRecordId { get; set; }
    public long MainEntityId { get; set; }
    public string TransactionType { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime TransactionDate { get; set; }
    public string? Reference { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}