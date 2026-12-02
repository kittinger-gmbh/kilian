using Kilian.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kilian.Api.IntegrationTests.Data;

/// <summary>
/// The migration <c>AddMenuLockSupport</c> (feature 013, research R17, data-model.md): the support column is backfilled from the lock state
/// and error of the existing terminals, the firmware errors are cleared, the CHECK rejects other values, the default is <c>unknown</c>, and
/// <c>Down</c> restores the earlier model. Uses its own database, migrated step by step.
/// </summary>
public sealed class MenuLockSupportMigrationTests : IDisposable
{
    private const string PreviousMigration = "CardPaymentDayOptional";
    private const string TargetMigration = "AddMenuLockSupport";
    private const int CheckViolation = 547;

    private readonly string _serverConnectionString;
    private readonly string _databaseName = "kilian_test_" + Guid.NewGuid().ToString("N");

    public MenuLockSupportMigrationTests()
    {
        _serverConnectionString = Environment.GetEnvironmentVariable(Support.KilianFactory.SqlEnvironmentVariable) is { Length: > 0 } server
            ? server
            : throw new InvalidOperationException(
                $"The integration tests need a SQL Server: set the environment variable {Support.KilianFactory.SqlEnvironmentVariable}. See CLAUDE.md.");
        Execute(_serverConnectionString, $"CREATE DATABASE [{_databaseName}]");
    }

    private string DatabaseConnectionString =>
        new SqlConnectionStringBuilder(_serverConnectionString) { InitialCatalog = _databaseName }.ConnectionString;

    [Fact]
    public void Backfill_DerivesTheSupportFromTheLockStateAndError_AndClearsTheFirmwareErrors()
    {
        Migrate(PreviousMigration);
        InsertTerminal("Aktiv", active: true, error: null);
        InsertTerminal("Firmware", active: false, error: "unsupportedFirmware");
        InsertTerminal("Modell", active: false, error: "unsupportedModel");
        InsertTerminal("Offline", active: false, error: "readerOffline");
        InsertTerminal("Nichts", active: false, error: null);

        Migrate(TargetMigration);

        Assert.Equal(("supported", null), Row("Aktiv"));
        Assert.Equal(("unsupported", null), Row("Firmware"));
        Assert.Equal(("unsupported", null), Row("Modell"));
        Assert.Equal(("unknown", "readerOffline"), Row("Offline"));
        Assert.Equal(("unknown", null), Row("Nichts"));
    }

    [Fact]
    public void Check_RejectsValuesOtherThanTheThreeSupportStates_AndTheDefaultIsUnknown()
    {
        Migrate(TargetMigration);

        Execute(DatabaseConnectionString, InsertSql("Standard", active: false, error: null));
        Assert.Equal("unknown", Scalar<string>("SELECT MenuLockSupport FROM CardTerminals WHERE Name = 'Standard'"));

        foreach (var accepted in new[] { "supported", "unsupported", "unknown" })
        {
            Execute(DatabaseConnectionString, InsertSql("Wert " + accepted, active: false, error: null, support: accepted));
        }

        var rejected = Assert.Throws<SqlException>(() =>
            Execute(DatabaseConnectionString, InsertSql("Falsch", active: false, error: null, support: "maybe")));
        Assert.Equal(CheckViolation, rejected.Number);
        var empty = Assert.Throws<SqlException>(() =>
            Execute(DatabaseConnectionString, "UPDATE CardTerminals SET MenuLockSupport = '' WHERE Name = 'Standard'"));
        Assert.Equal(CheckViolation, empty.Number);
    }

    [Fact]
    public void Down_DropsTheColumnAndTheCheck_AndRestoresTheModel()
    {
        Migrate(TargetMigration);

        Migrate(PreviousMigration);

        Assert.Equal(0, Scalar<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('CardTerminals') AND name = 'MenuLockSupport'"));
        Assert.Equal(0, Scalar<int>("SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID('CardTerminals') AND definition LIKE '%MenuLockSupport%'"));
        Assert.Equal(1, Scalar<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('CardTerminals') AND name = 'MenuLockError'"));
        Migrate(TargetMigration);
        Assert.Equal(1, Scalar<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('CardTerminals') AND name = 'MenuLockSupport'"));
    }

    private void Migrate(string migration)
    {
        using var db = new KilianDbContext(new DbContextOptionsBuilder<KilianDbContext>().UseSqlServer(DatabaseConnectionString).Options);
        db.GetService<IMigrator>().Migrate(migration);
    }

    private static string InsertSql(string name, bool active, string? error, string? support = null) =>
        "INSERT INTO CardTerminals (Id, Name, ReaderId, DeviceModel, MenuLockActive, MenuLockError, IsActive" +
        (support is null ? "" : ", MenuLockSupport") + ") VALUES (" +
        $"'{Guid.NewGuid()}', '{name}', 'rdr_{name}', 'solo', {(active ? 1 : 0)}, {(error is null ? "NULL" : $"'{error}'")}, 1" +
        (support is null ? "" : $", '{support}'") + ")";

    private void InsertTerminal(string name, bool active, string? error) =>
        Execute(DatabaseConnectionString, InsertSql(name, active, error));

    private (string Support, string? Error) Row(string name)
    {
        using var connection = new SqlConnection(DatabaseConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT MenuLockSupport, MenuLockError FROM CardTerminals WHERE Name = @n";
        command.Parameters.AddWithValue("@n", name);
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        return (reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    private T Scalar<T>(string sql)
    {
        using var connection = new SqlConnection(DatabaseConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (T)command.ExecuteScalar()!;
    }

    private static void Execute(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        try
        {
            SqlConnection.ClearAllPools();
            Execute(_serverConnectionString, $"ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_databaseName}]");
        }
        catch (SqlException)
        {
            // Best effort: a leftover kilian_test_* database must not fail the run.
        }
    }
}
