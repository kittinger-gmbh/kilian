using Kilian.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// The backfill of the migration <c>AddLabelPrinting</c> (FR-005, SC-005, data-model.md "Migration backfill"): legacy EANs are numbered by the
/// history of their article, and the earliest added EAN of each article becomes its main EAN. Uses its own database, migrated step by step.
/// </summary>
public sealed class MainEanMigrationTests : IDisposable
{
    private const string PreviousMigration = "20261101104518_DropMovementNumber";
    private const string TargetMigration = "AddLabelPrinting";

    private readonly string _serverConnectionString;
    private readonly string _databaseName = "kilian_test_" + Guid.NewGuid().ToString("N");

    // Article A: history decides. Entry 1 (later in time, lower id) adds Ean B; entry 2 (earlier in time, higher id) adds C and then A.
    // D has no history row and ranks last.
    private const string A_C = "4006381333931";
    private const string A_A = "96385074";
    private const string A_B = "0036000291452";
    private const string A_D = "5000000000017";

    // Article B: no history at all, so the EANs rank by their value.
    private const string B_Low = "11111115";
    private const string B_High = "4006381333948";

    // Article D: two EANs in the same entry, the array index decides; plus a removal and another field that must be ignored.
    private const string D_Second = "22222222";
    private const string D_First = "33333331";

    private const string NewEan = "55667788";

    public MainEanMigrationTests()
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
    public void Backfill_NumbersEansByHistory_AndMarksTheEarliestAsMain()
    {
        var articleA = Guid.NewGuid();
        var articleB = Guid.NewGuid();
        var articleC = Guid.NewGuid();
        var articleD = Guid.NewGuid();

        using (var db = CreateContext())
        {
            db.GetService<IMigrator>().Migrate(PreviousMigration);
        }

        var parents = SeedParents();
        Seed(articleA, parents, A_A, A_B, A_C, A_D);
        Seed(articleB, parents, B_High, B_Low);
        Seed(articleC, parents);
        Seed(articleD, parents, D_Second, D_First);

        var t0 = new DateTimeOffset(2026, 1, 10, 8, 0, 0, TimeSpan.Zero);
        AddHistory(articleA, t0.AddHours(5), Added(A_B));
        AddHistory(articleA, t0, Added(A_C), Added(A_A));
        // A removal and an unrelated field never rank an EAN.
        AddHistory(articleA, t0.AddHours(-1), "{\"field\":\"name\",\"old\":\"x\",\"new\":\"y\"}", $"{{\"field\":\"ean\",\"old\":{{\"ean\":\"{A_D}\",\"isCustom\":false}},\"new\":null}}");
        AddHistory(articleD, t0, Added(D_First), Added(D_Second));

        using (var db = CreateContext())
        {
            db.GetService<IMigrator>().Migrate(TargetMigration);
        }

        // Every article with EANs has exactly one main EAN; articles without EANs have none.
        Assert.Equal(1, MainCount(articleA));
        Assert.Equal(1, MainCount(articleB));
        Assert.Equal(1, MainCount(articleD));
        Assert.Equal(0, Scalar<int>("SELECT COUNT(*) FROM ArticleEans WHERE ArticleId = @a", ("@a", articleC)));
        Assert.Equal(
            0,
            Scalar<int>("SELECT COUNT(*) FROM (SELECT ArticleId FROM ArticleEans GROUP BY ArticleId HAVING SUM(CAST(IsMain AS int)) <> 1) x"));

        // The earliest added EAN by history is the main EAN.
        Assert.Equal(A_C, MainEan(articleA));
        Assert.Equal(B_Low, MainEan(articleB));
        Assert.Equal(D_First, MainEan(articleD));

        // The order follows OccurredAt, then entry Id, then the array index; EANs without a history row come last, by value.
        Assert.Equal([A_C, A_A, A_B, A_D], OrderedEans(articleA));
        Assert.Equal([B_Low, B_High], OrderedEans(articleB));
        Assert.Equal([D_First, D_Second], OrderedEans(articleD));

        // A newly inserted EAN continues above all backfilled numbers and is not main.
        var highest = Scalar<long>("SELECT MAX(AddedOrder) FROM ArticleEans");
        Execute(DatabaseConnectionString, $"INSERT INTO ArticleEans (Ean, ArticleId) VALUES ('{NewEan}', '{articleC}')");
        Assert.True(Scalar<long>("SELECT AddedOrder FROM ArticleEans WHERE Ean = @e", ("@e", NewEan)) > highest);
        Assert.False(Scalar<bool>("SELECT IsMain FROM ArticleEans WHERE Ean = @e", ("@e", NewEan)));
    }

    private KilianDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<KilianDbContext>().UseSqlServer(DatabaseConnectionString).Options);

    private static string Added(string ean) =>
        $"{{\"field\":\"ean\",\"old\":null,\"new\":{{\"ean\":\"{ean}\",\"isCustom\":false}}}}";

    private (Guid Vendor, Guid Category) SeedParents()
    {
        var vendor = Guid.NewGuid();
        var rate = Guid.NewGuid();
        var account = Guid.NewGuid();
        var category = Guid.NewGuid();
        Execute(DatabaseConnectionString,
            $"INSERT INTO Vendors (Id, Name, CalculationFactor, IsActive) VALUES ('{vendor}', 'Lieferant', 2.00, 1); " +
            $"INSERT INTO TaxRates (Id, Percentage, IsActive) VALUES ('{rate}', 20, 1); " +
            $"INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES ('{account}', 4100, 'Konto', '{rate}', 1); " +
            $"INSERT INTO Categories (Id, Name, ParentId, ProceedsAccountId, IsActive) VALUES ('{category}', 'Kategorie', NULL, '{account}', 1)");
        return (vendor, category);
    }

    private void Seed(Guid article, (Guid Vendor, Guid Category) parents, params string[] eans)
    {
        Execute(DatabaseConnectionString,
            $"INSERT INTO Articles (Id, Name, VendorId, CategoryId, BuyingPrice, SellingPrice, IsActive) VALUES ('{article}', 'Artikel', '{parents.Vendor}', '{parents.Category}', 1.00, 2.00, 1)");
        foreach (var ean in eans)
        {
            Execute(DatabaseConnectionString, $"INSERT INTO ArticleEans (Ean, ArticleId) VALUES ('{ean}', '{article}')");
        }
    }

    private void AddHistory(Guid article, DateTimeOffset occurredAt, params string[] changes)
    {
        using var connection = new SqlConnection(DatabaseConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO HistoryEntries (EntityType, EntityId, Event, OccurredAt, ActorId, ActorName, Changes) " +
            "VALUES (4, @a, 1, @t, 'actor-1', 'Tester', @c)";
        command.Parameters.AddWithValue("@a", article);
        command.Parameters.AddWithValue("@t", occurredAt);
        command.Parameters.AddWithValue("@c", "[" + string.Join(",", changes) + "]");
        command.ExecuteNonQuery();
    }

    private int MainCount(Guid article) =>
        Scalar<int>("SELECT COUNT(*) FROM ArticleEans WHERE ArticleId = @a AND IsMain = 1", ("@a", article));

    private string MainEan(Guid article) =>
        Scalar<string>("SELECT Ean FROM ArticleEans WHERE ArticleId = @a AND IsMain = 1", ("@a", article));

    private string[] OrderedEans(Guid article)
    {
        using var connection = new SqlConnection(DatabaseConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Ean FROM ArticleEans WHERE ArticleId = @a ORDER BY AddedOrder";
        command.Parameters.AddWithValue("@a", article);
        using var reader = command.ExecuteReader();
        var result = new List<string>();
        while (reader.Read())
        {
            result.Add(reader.GetString(0));
        }

        return [.. result];
    }

    private T Scalar<T>(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = new SqlConnection(DatabaseConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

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
