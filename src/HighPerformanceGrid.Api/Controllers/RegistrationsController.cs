using HighPerformanceGrid.Api.Requests;
using HighPerformanceGrid.Core.Abstractions;
using HighPerformanceGrid.Core.Commands;
using HighPerformanceGrid.Core.Queries;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace HighPerformanceGrid.Api.Controllers;

/// <summary>
/// Registration grid endpoints. Reads hit the denormalized RegistrationGrid
/// (single-table SELECT, no join explosion); writes go through the Phase 4
/// stored procedures that keep the source table and the read model in ONE
/// transaction. Error contract: parser/validator errors and procedure THROWs
/// (50001-50272) map to 400; unknown registration id maps to 404 on GET.
/// </summary>
[ApiController]
[Route("api/registrations")]
public sealed class RegistrationsController(
    IRegistrationGridQueryService queryService,
    IRegistrationWriteService writeService) : ControllerBase
{
    /// <summary>Queries one page of the grid (OFFSET/FETCH or keyset).</summary>
    [HttpGet]
    public async Task<IActionResult> Query([FromQuery] GridQueryRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var spec = GridQueryRequestParser.Parse(
                request.Search,
                request.SearchColumns,
                request.Sort,
                request.Filter,
                request.Page,
                request.PageSize,
                request.IncludeTotal,
                request.AfterDate,
                request.AfterId);

            return Ok(await queryService.QueryAsync(spec, cancellationToken));
        }
        catch (GridQueryValidationException ex)
        {
            return BadRequest(new { errors = ex.Errors });
        }
    }

    /// <summary>Returns the single grid row for a registration, or 404.</summary>
    [HttpGet("{id:long}")]
    public async Task<IActionResult> GetById(long id, CancellationToken cancellationToken)
    {
        var row = await queryService.GetByRegistrationIdAsync(id, cancellationToken);
        return row is null ? NotFound() : Ok(row);
    }

    /// <summary>Creates a registration + its grid row; returns 201 with the new id.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] RegistrationCreateRequest request, CancellationToken cancellationToken)
    {
        if (request.RegistrationDate == default)
            return BadRequest(new { error = "RegistrationDate is required." });

        try
        {
            var registrationId = await writeService.CreateAsync(new RegistrationCreateCommand(
                request.MainEntityId,
                request.OrganizationId,
                request.ProviderId,
                request.Status ?? string.Empty,
                request.RegistrationDate,
                request.Notes), cancellationToken);

            return CreatedAtAction(nameof(GetById), new { id = registrationId }, new { registrationId });
        }
        catch (SqlException ex) when (ProcedureErrorMapping.IsDomainError(ex))
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>Updates status / registration date / notes.</summary>
    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(long id, [FromBody] RegistrationUpdateRequest request, CancellationToken cancellationToken)
    {
        if (request.RegistrationDate == default)
            return BadRequest(new { error = "RegistrationDate is required." });

        try
        {
            await writeService.UpdateAsync(new RegistrationUpdateCommand(
                id, request.Status ?? string.Empty, request.RegistrationDate, request.Notes), cancellationToken);

            return NoContent();
        }
        catch (SqlException ex) when (ProcedureErrorMapping.IsDomainError(ex))
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>Moves the registration to another organization.</summary>
    [HttpPut("{id:long}/organization")]
    public async Task<IActionResult> ReassignOrganization(long id, [FromBody] OrganizationReassignRequest request, CancellationToken cancellationToken)
    {
        try
        {
            await writeService.ReassignOrganizationAsync(id, request.OrganizationId, cancellationToken);
            return NoContent();
        }
        catch (SqlException ex) when (ProcedureErrorMapping.IsDomainError(ex))
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>Assigns a provider to the registration.</summary>
    [HttpPut("{id:long}/provider")]
    public async Task<IActionResult> AssignProvider(long id, [FromBody] ProviderAssignRequest request, CancellationToken cancellationToken)
    {
        try
        {
            await writeService.AssignProviderAsync(id, request.ProviderId, cancellationToken);
            return NoContent();
        }
        catch (SqlException ex) when (ProcedureErrorMapping.IsDomainError(ex))
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>Clears the assigned provider.</summary>
    [HttpDelete("{id:long}/provider")]
    public async Task<IActionResult> UnassignProvider(long id, CancellationToken cancellationToken)
    {
        try
        {
            await writeService.UnassignProviderAsync(id, cancellationToken);
            return NoContent();
        }
        catch (SqlException ex) when (ProcedureErrorMapping.IsDomainError(ex))
        {
            return BadRequest(new { error = ex.Message });
        }
    }
}