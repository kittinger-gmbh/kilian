using Microsoft.Data.SqlClient;

namespace Kilian.Import.Legacy;

/// <summary>
/// Restores a legacy backup, read from a file on the staging server, into a new database named
/// <c>kilian_legacy_&lt;guid&gt;</c> on that server (research R1, R2). Dispose drops the database again; the backup
/// file is never touched. Connection strings are never logged.
/// </summary>
public sealed class LegacyRestore : IAsyncDisposable
{
    /// <summary>The data folder of the SQL Server container; the restored files are written here.</summary>
    public const string DataFolder = "/var/opt/mssql/data";

    private const string NamePrefix = "kilian_legacy_";

    private readonly string _masterConnectionString;
    private bool _disposed;

    private LegacyRestore(string databaseName, string connectionString, string masterConnectionString)
    {
        DatabaseName = databaseName;
        ConnectionString = connectionString;
        _masterConnectionString = masterConnectionString;
    }

    /// <summary>The name of the restored database.</summary>
    public string DatabaseName { get; }

    /// <summary>The connection string of the restored database, with the same server and login as the staging connection.</summary>
    public string ConnectionString { get; }

    /// <summary>
    /// Restores the backup at <paramref name="backupPath"/> (a path on the staging server) into a new database.
    /// </summary>
    /// <param name="stagingConnectionString">The staging server; the database is restored there. The initial catalog is ignored.</param>
    /// <param name="backupPath">The server-side path of the <c>.bak</c> file.</param>
    /// <param name="cancellationToken">Cancels the restore.</param>
    /// <returns>The restored database; dispose it to drop it.</returns>
    public static async Task<LegacyRestore> RestoreAsync(
        string stagingConnectionString,
        string backupPath,
        CancellationToken cancellationToken = default)
    {
        var master = new SqlConnectionStringBuilder(stagingConnectionString) { InitialCatalog = "master" }.ConnectionString;
        var databaseName = NamePrefix + Guid.NewGuid().ToString("N");

        var files = await ListFilesAsync(master, backupPath, cancellationToken);
        var moves = files
            .Select((file, index) => $"MOVE N'{Escape(file.LogicalName)}' TO N'{DataFolder}/{databaseName}_{index + 1}.{Extension(file.Type)}'");
        var sql = $"RESTORE DATABASE [{databaseName}] FROM DISK = N'{Escape(backupPath)}' WITH {string.Join(", ", moves)}, RECOVERY";

        await using var connection = new SqlConnection(master);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 600 };
        await command.ExecuteNonQueryAsync(cancellationToken);

        var connectionString = new SqlConnectionStringBuilder(stagingConnectionString) { InitialCatalog = databaseName }.ConnectionString;
        return new LegacyRestore(databaseName, connectionString, master);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(_masterConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            $"IF DB_ID(N'{DatabaseName}') IS NOT NULL BEGIN ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{DatabaseName}]; END",
            connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<List<(string LogicalName, string Type)>> ListFilesAsync(
        string masterConnectionString,
        string backupPath,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(masterConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand($"RESTORE FILELISTONLY FROM DISK = N'{Escape(backupPath)}'", connection)
        {
            CommandTimeout = 600,
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var logicalNameOrdinal = reader.GetOrdinal("LogicalName");
        var typeOrdinal = reader.GetOrdinal("Type");

        var files = new List<(string LogicalName, string Type)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            files.Add((reader.GetString(logicalNameOrdinal), reader.GetString(typeOrdinal).Trim()));
        }

        return files;
    }

    private static string Extension(string fileType) => fileType switch
    {
        "D" => "mdf",
        "L" => "ldf",
        _ => throw new InvalidOperationException("Die Sicherung enthält einen nicht unterstützten Dateityp."),
    };

    private static string Escape(string value) => value.Replace("'", "''", StringComparison.Ordinal);
}
