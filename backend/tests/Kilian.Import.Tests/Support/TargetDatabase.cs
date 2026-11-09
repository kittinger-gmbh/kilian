using Kilian.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Import.Tests.Support;

/// <summary>
/// A uniquely named kilian database on the <c>KILIAN_TEST_SQL</c> server, migrated the way the app does at startup
/// (or left unmigrated for the pending-migration tests). Dropped on dispose.
/// </summary>
public sealed class TargetDatabase : IAsyncDisposable
{
    private readonly DbContextOptions<KilianDbContext> _options;
    private bool _disposed;

    private TargetDatabase(string name, string connectionString)
    {
        Name = name;
        ConnectionString = connectionString;
        _options = new DbContextOptionsBuilder<KilianDbContext>().UseSqlServer(connectionString).Options;
    }

    /// <summary>The database name on the test server.</summary>
    public string Name { get; }

    /// <summary>The connection string of this database (the server's login, initial catalog set to <see cref="Name"/>).</summary>
    public string ConnectionString { get; }

    /// <summary>Creates a database with all kilian migrations applied.</summary>
    public static Task<TargetDatabase> CreateAsync() => CreateCoreAsync(migrate: true);

    /// <summary>Creates an empty database without any migration applied (a pending-migration target).</summary>
    public static Task<TargetDatabase> CreateUnmigratedAsync() => CreateCoreAsync(migrate: false);

    /// <summary>A context on this database. The caller disposes it.</summary>
    public KilianDbContext CreateContext() => new(_options);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await TestSql.DropDatabaseAsync(Name);
    }

    private static async Task<TargetDatabase> CreateCoreAsync(bool migrate)
    {
        var name = TestSql.CreateName("kilian_test");
        await TestSql.ExecuteAsync($"CREATE DATABASE [{name}]");
        var connectionString = new SqlConnectionStringBuilder(TestSql.ServerConnectionString)
        {
            InitialCatalog = name,
        }.ConnectionString;
        var target = new TargetDatabase(name, connectionString);

        if (migrate)
        {
            try
            {
                await using var context = target.CreateContext();
                await context.Database.MigrateAsync();
            }
            catch
            {
                await target.DisposeAsync();
                throw;
            }
        }

        return target;
    }
}
