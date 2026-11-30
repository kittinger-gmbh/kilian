using Microsoft.Data.SqlClient;

namespace Kilian.Import.Tests.Support;

/// <summary>
/// Access to the SQL Server named by <c>KILIAN_TEST_SQL</c>. Without it every integration test fails; none is skipped.
/// </summary>
public static class TestSql
{
    /// <summary>The environment variable holding the server connection string (no database: master is used).</summary>
    public const string EnvironmentVariable = "KILIAN_TEST_SQL";

    /// <summary>The connection string of the test server, as given in the environment.</summary>
    /// <exception cref="InvalidOperationException">The variable is not set.</exception>
    public static string ServerConnectionString =>
        Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException(
                $"{EnvironmentVariable} is not set. The import integration tests need a SQL Server (see the quickstart).");

    /// <summary>Creates a unique database name with the given prefix; only letters, digits and underscores.</summary>
    /// <param name="prefix">The prefix, for example <c>kilian_test</c>.</param>
    public static string CreateName(string prefix) => $"{prefix}_{Guid.NewGuid():N}";

    /// <summary>The connection string of the test server, switched to the master database.</summary>
    public static string MasterConnectionString() => new SqlConnectionStringBuilder(ServerConnectionString)
    {
        InitialCatalog = "master",
    }.ConnectionString;

    /// <summary>Runs a statement against master on the test server.</summary>
    /// <param name="sql">The statement.</param>
    public static async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(MasterConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 300 };
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Whether a database with the given name exists on the test server.</summary>
    /// <param name="name">The database name.</param>
    public static async Task<bool> DatabaseExistsAsync(string name)
    {
        await using var connection = new SqlConnection(MasterConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT CASE WHEN DB_ID(@name) IS NULL THEN 0 ELSE 1 END", connection);
        command.Parameters.AddWithValue("@name", name);
        return Convert.ToInt32(await command.ExecuteScalarAsync()) == 1;
    }

    /// <summary>Drops a database if it exists. Pools to it are cleared first; open connections are rolled back.</summary>
    /// <param name="name">The database name, as created by <see cref="CreateName"/>.</param>
    public static async Task DropDatabaseAsync(string name)
    {
        SqlConnection.ClearAllPools();
        await ExecuteAsync(
            $"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END");
    }

    /// <summary>
    /// Deletes a file on the test server from T-SQL (<c>xp_delete_files</c>, then <c>xp_delete_file</c>). Failing is fine: the file is only
    /// disk clutter, so any error is ignored.
    /// </summary>
    /// <param name="path">The server-side path.</param>
    public static async Task TryDeleteFileAsync(string path)
    {
        foreach (var procedure in new[] { "xp_delete_files", "xp_delete_file" })
        {
            try
            {
                var command = procedure == "xp_delete_files" ? $"EXEC master.sys.xp_delete_files N'{path}'" : $"EXEC master.sys.xp_delete_file 0, N'{path}'";
                await ExecuteAsync(command);
                return;
            }
            catch (SqlException)
            {
                // Try the next procedure.
            }
        }
    }
}
