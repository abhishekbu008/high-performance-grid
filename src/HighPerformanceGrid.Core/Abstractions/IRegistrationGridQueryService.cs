using HighPerformanceGrid.Core.Queries;
using HighPerformanceGrid.Core.Results;

namespace HighPerformanceGrid.Core.Abstractions;

/// <summary>
/// Read-side grid queries. All filtering, sorting and pagination execute
/// inside SQL Server against the RegistrationGrid read model.
/// Implementations must validate the spec against GridColumnCatalog before
/// building SQL and throw GridQueryValidationException on invalid input.
/// </summary>
public interface IRegistrationGridQueryService
{
    /// <summary>Queries one page of the grid (OFFSET/FETCH or keyset).</summary>
    Task<PagedResult<GridRowDto>> QueryAsync(GridQuerySpec spec, CancellationToken cancellationToken = default);

    /// <summary>Returns the single grid row for a RegistrationId, or null.</summary>
    Task<GridRowDto?> GetByRegistrationIdAsync(long registrationId, CancellationToken cancellationToken = default);
}