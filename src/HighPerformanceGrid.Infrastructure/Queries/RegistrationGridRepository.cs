using Dapper;
using HighPerformanceGrid.Core.Abstractions;
using HighPerformanceGrid.Core.Queries;
using HighPerformanceGrid.Core.Results;

namespace HighPerformanceGrid.Infrastructure.Queries;

/// <summary>
/// Read-side grid queries against the RegistrationGrid read model.
/// RCSI is enabled on the database, so plain SELECTs get a consistent
/// snapshot without locks - no NOLOCK hints anywhere.
/// </summary>
public sealed class RegistrationGridRepository(ISqlConnectionFactory connectionFactory) : IRegistrationGridQueryService
{
    public async Task<PagedResult<GridRowDto>> QueryAsync(GridQuerySpec spec, CancellationToken cancellationToken = default)
    {
        var errors = GridQuerySpecValidator.Validate(spec);
        if (errors.Count > 0)
            throw new GridQueryValidationException(errors);

        var (pageSql, pageParameters) = GridSqlBuilder.BuildPageQuery(spec);
        (string? countSql, DynamicParameters? countParameters) = spec.IncludeTotal
            ? GridSqlBuilder.BuildCountQuery(spec)
            : (null, null);

        await using var connection = connectionFactory.CreateConnection();

        // The page SQL fetches PageSize + 1 rows: the extra row is a probe
        // that tells us whether more rows exist beyond this page, for both
        // OFFSET/FETCH and keyset seeks. Trim it before returning.
        var fetched = (await connection.QueryAsync<GridRowDto>(
            new CommandDefinition(pageSql, pageParameters, cancellationToken: cancellationToken)).ConfigureAwait(false)).AsList();

        var hasNextPage = fetched.Count > spec.PageSize;
        if (hasNextPage)
            fetched = fetched.Take(spec.PageSize).ToList();

        long? totalCount = countSql is null
            ? null
            : await connection.ExecuteScalarAsync<long>(
                new CommandDefinition(countSql, countParameters, cancellationToken: cancellationToken)).ConfigureAwait(false);

        return new PagedResult<GridRowDto>
        {
            Items = fetched,
            // Keyset pages have no meaningful page number; report 1.
            Page = spec.After is null ? spec.Page : 1,
            PageSize = spec.PageSize,
            TotalCount = totalCount,
            HasNextPage = hasNextPage
        };
    }

    public async Task<GridRowDto?> GetByRegistrationIdAsync(long registrationId, CancellationToken cancellationToken = default)
    {
        if (registrationId < 1)
            throw new ArgumentOutOfRangeException(nameof(registrationId), "RegistrationId must be positive.");

        var (sql, parameters) = GridSqlBuilder.BuildByIdQuery(registrationId);

        await using var connection = connectionFactory.CreateConnection();
        return await connection.QueryFirstOrDefaultAsync<GridRowDto>(
            new CommandDefinition(sql, parameters, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }
}