using Microsoft.Data.SqlClient;

namespace Kilian.Import.Target;

/// <summary>
/// Creates every connection to the target. The optional configurator sets the access token callback for Azure SQL (research R3); the
/// connection string itself never carries credentials on that path.
/// </summary>
public static class TargetConnection
{
    /// <summary>Creates a connection to the target, configured by <paramref name="configure"/> when given.</summary>
    /// <param name="connectionString">The target connection string.</param>
    /// <param name="configure">Sets up the connection, for example its token callback.</param>
    public static SqlConnection Create(string connectionString, Action<SqlConnection>? configure)
    {
        var connection = new SqlConnection(connectionString);
        configure?.Invoke(connection);
        return connection;
    }
}
