using System.Data.Common;
using HighPerformanceGrid.Core.Abstractions;
using Microsoft.Data.SqlClient;

namespace HighPerformanceGrid.Infrastructure.Data;

/// <summary>
/// Creates SqlConnection instances from a fixed connection string.
/// The string is supplied by the host (environment variable
/// ConnectionStrings__HighPerformanceGrid or dotnet user-secrets);
/// it is never stored in committed configuration files.
/// </summary>
public sealed class SqlConnectionFactory(string connectionString) : ISqlConnectionFactory
{
    public DbConnection CreateConnection() => new SqlConnection(connectionString);
}