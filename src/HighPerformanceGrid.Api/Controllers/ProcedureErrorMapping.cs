using Microsoft.Data.SqlClient;

namespace HighPerformanceGrid.Api.Controllers;

/// <summary>
/// Maps stored-procedure domain errors (stable THROW numbers 50001-50272,
/// see database/procedures/) to HTTP 400. Anything outside that range is an
/// unexpected infrastructure failure and stays a 500.
/// </summary>
internal static class ProcedureErrorMapping
{
    public const int MinDomainErrorNumber = 50001;
    public const int MaxDomainErrorNumber = 50272;

    public static bool IsDomainError(SqlException ex) =>
        ex.Number is >= MinDomainErrorNumber and <= MaxDomainErrorNumber;
}