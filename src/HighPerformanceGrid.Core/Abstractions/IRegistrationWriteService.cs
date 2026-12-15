using HighPerformanceGrid.Core.Commands;

namespace HighPerformanceGrid.Core.Abstractions;

/// <summary>
/// Write side for registrations. Implementations delegate to the Phase 4
/// stored procedures, which write the source table AND the RegistrationGrid
/// read model inside ONE transaction (they can never drift apart in a
/// committed unit of work). Procedure THROW numbers 50001-50272 signal
/// validation / not-found / integrity failures; the API maps them to 400.
/// </summary>
public interface IRegistrationWriteService
{
    /// <summary>Creates a registration (+ its grid row); returns the new RegistrationId.</summary>
    Task<long> CreateAsync(RegistrationCreateCommand command, CancellationToken cancellationToken = default);

    /// <summary>Updates status / registration date / notes.</summary>
    Task UpdateAsync(RegistrationUpdateCommand command, CancellationToken cancellationToken = default);

    /// <summary>Moves the registration to another organization.</summary>
    Task ReassignOrganizationAsync(long registrationId, long organizationId, CancellationToken cancellationToken = default);

    /// <summary>Assigns a provider to the registration.</summary>
    Task AssignProviderAsync(long registrationId, long providerId, CancellationToken cancellationToken = default);

    /// <summary>Clears the assigned provider.</summary>
    Task UnassignProviderAsync(long registrationId, CancellationToken cancellationToken = default);
}