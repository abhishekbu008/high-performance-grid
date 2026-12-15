using System.Data;
using Dapper;
using HighPerformanceGrid.Core.Abstractions;
using HighPerformanceGrid.Core.Commands;

namespace HighPerformanceGrid.Infrastructure.Writes;

/// <summary>
/// Write side: every mutation goes through the Phase 4 stored procedures,
/// which maintain MainEntityRegistration AND RegistrationGrid inside ONE
/// transaction (source + read model can never drift apart in a committed
/// unit of work). Validation is owned by the procedures (THROW 50001-50272);
/// the API maps those error numbers to HTTP 400.
/// </summary>
public sealed class RegistrationWriteRepository(ISqlConnectionFactory connectionFactory) : IRegistrationWriteService
{
    public async Task<long> CreateAsync(RegistrationCreateCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var connection = connectionFactory.CreateConnection();

        // OUTPUT parameter: the procedure assigns the new identity via SCOPE_IDENTITY().
        var parameters = new DynamicParameters();
        parameters.Add("@MainEntityId", command.MainEntityId, DbType.Int64);
        parameters.Add("@OrganizationId", command.OrganizationId, DbType.Int64);
        parameters.Add("@ProviderId", command.ProviderId, DbType.Int64);
        parameters.Add("@Status", command.Status, DbType.String, size: 30);
        parameters.Add("@RegistrationDate", command.RegistrationDate, DbType.DateTime2);
        parameters.Add("@Notes", command.Notes, DbType.String, size: 500);
        parameters.Add("@RegistrationId", dbType: DbType.Int64, direction: ParameterDirection.Output);

        await connection.ExecuteAsync(new CommandDefinition(
            "dbo.usp_MainEntityRegistration_Insert", parameters,
            commandType: CommandType.StoredProcedure, cancellationToken: cancellationToken)).ConfigureAwait(false);

        return parameters.Get<long>("@RegistrationId");
    }

    public async Task UpdateAsync(RegistrationUpdateCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var connection = connectionFactory.CreateConnection();

        await connection.ExecuteAsync(new CommandDefinition(
            "dbo.usp_MainEntityRegistration_Update",
            new { command.RegistrationId, Status = command.Status, RegistrationDate = command.RegistrationDate, Notes = command.Notes },
            commandType: CommandType.StoredProcedure, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task ReassignOrganizationAsync(long registrationId, long organizationId, CancellationToken cancellationToken = default)
    {
        await using var connection = connectionFactory.CreateConnection();

        await connection.ExecuteAsync(new CommandDefinition(
            "dbo.usp_MainEntityRegistration_ReassignOrganization",
            new { RegistrationId = registrationId, OrganizationId = organizationId },
            commandType: CommandType.StoredProcedure, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task AssignProviderAsync(long registrationId, long providerId, CancellationToken cancellationToken = default)
    {
        await using var connection = connectionFactory.CreateConnection();

        await connection.ExecuteAsync(new CommandDefinition(
            "dbo.usp_MainEntityRegistration_AssignProvider",
            new { RegistrationId = registrationId, ProviderId = providerId },
            commandType: CommandType.StoredProcedure, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task UnassignProviderAsync(long registrationId, CancellationToken cancellationToken = default)
    {
        await using var connection = connectionFactory.CreateConnection();

        await connection.ExecuteAsync(new CommandDefinition(
            "dbo.usp_MainEntityRegistration_UnassignProvider",
            new { RegistrationId = registrationId },
            commandType: CommandType.StoredProcedure, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }
}