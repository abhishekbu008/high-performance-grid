using System.Data.Common;

namespace HighPerformanceGrid.Core.Abstractions;

/// <summary>
/// Creates database connections. Implemented in Infrastructure with
/// Microsoft.Data.SqlClient; Core stays free of provider-specific types.
/// </summary>
public interface ISqlConnectionFactory
{
    DbConnection CreateConnection();
}