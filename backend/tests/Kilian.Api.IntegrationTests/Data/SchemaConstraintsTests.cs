using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Data;

/// <summary>The database itself enforces the master data rules (data-model.md), whatever the API does.</summary>
public sealed class SchemaConstraintsTests : IClassFixture<KilianFactory>
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int CheckViolation = 547;
    private const int ForeignKeyViolation = 547;

    private readonly KilianFactory _factory;

    public SchemaConstraintsTests(KilianFactory factory)
    {
        _factory = factory;
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    private SqlConnection Open()
    {
        var connection = new SqlConnection(_factory.ConnectionString);
        connection.Open();
        return connection;
    }

    private void Run(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.ExecuteNonQuery();
    }

    private static SqlException Fails(Action action) => Assert.Throws<SqlException>(action);

    private static void AssertUnique(SqlException exception) =>
        Assert.True(exception.Number is UniqueIndexViolation or UniqueConstraintViolation, $"Expected a unique violation, got {exception.Number}: {exception.Message}");

    private Guid InsertTaxRate(string percentage)
    {
        var id = Guid.NewGuid();
        Run($"INSERT INTO TaxRates (Id, Percentage, IsActive) VALUES (@id, {percentage}, 1)", ("@id", id));
        return id;
    }

    private Guid InsertAccount(int number, string name, Guid taxRateId)
    {
        var id = Guid.NewGuid();
        Run(
            "INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES (@id, @n, @name, @t, 1)",
            ("@id", id), ("@n", number), ("@name", name), ("@t", taxRateId));
        return id;
    }

    private Guid InsertCategory(string name, Guid accountId, Guid? parentId)
    {
        var id = Guid.NewGuid();
        Run(
            "INSERT INTO Categories (Id, Name, ParentId, ProceedsAccountId, IsActive) VALUES (@id, @name, @p, @a, 1)",
            ("@id", id), ("@name", name), ("@p", (object?)parentId ?? DBNull.Value), ("@a", accountId));
        return id;
    }

    [Fact]
    public void TaxRatePercentage_IsUnique_20And20_00Collide()
    {
        InsertTaxRate("20");

        AssertUnique(Fails(() => InsertTaxRate("20.00")));
    }

    [Theory]
    [InlineData("-0.01")]
    [InlineData("100.01")]
    public void TaxRatePercentage_OutsideZeroToHundred_IsRefused(string value)
    {
        var exception = Fails(() => InsertTaxRate(value));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("100")]
    public void TaxRatePercentage_ZeroAndHundred_AreAccepted(string value) => InsertTaxRate(value);

    [Theory]
    [InlineData(3999)]
    [InlineData(5000)]
    public void AccountNumber_OutsideRange_IsRefused(int number)
    {
        var rate = InsertTaxRate((13 + (number % 10)).ToString() + ".5");

        var exception = Fails(() => InsertAccount(number, "Außerhalb " + number, rate));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public void AccountNumber_BoundariesAreAccepted_AndUnique()
    {
        var rate = InsertTaxRate("10.5");
        InsertAccount(4000, "Untergrenze", rate);
        InsertAccount(4999, "Obergrenze", rate);

        AssertUnique(Fails(() => InsertAccount(4000, "Anderer Name", rate)));
    }

    [Fact]
    public void AccountName_IsUniqueIgnoringCapitalisation()
    {
        var rate = InsertTaxRate("7.7");
        InsertAccount(4100, "Erlöse 20 %", rate);

        AssertUnique(Fails(() => InsertAccount(4101, "erlöse 20 %", rate)));
    }

    [Fact]
    public void CategoryNames_AreUniquePerParent_IncludingTopLevel()
    {
        var rate = InsertTaxRate("5.5");
        var account = InsertAccount(4200, "Kategorien", rate);

        InsertCategory("Wohnen", account, null);
        AssertUnique(Fails(() => InsertCategory("wohnen", account, null)));

        var parentA = InsertCategory("Garten", account, null);
        var parentB = InsertCategory("Küche", account, null);
        InsertCategory("Zubehör", account, parentA);
        InsertCategory("Zubehör", account, parentB);
        AssertUnique(Fails(() => InsertCategory("Zubehör", account, parentA)));
    }

    [Fact]
    public void ForeignKeys_AreNoAction_DeletingAReferencedRowFails()
    {
        var rate = InsertTaxRate("1.5");
        var account = InsertAccount(4300, "Referenziert", rate);
        var parent = InsertCategory("Eltern", account, null);
        InsertCategory("Kind", account, parent);

        Assert.Equal(ForeignKeyViolation, Fails(() => Run("DELETE FROM TaxRates WHERE Id = @id", ("@id", rate))).Number);
        Assert.Equal(ForeignKeyViolation, Fails(() => Run("DELETE FROM ProceedsAccounts WHERE Id = @id", ("@id", account))).Number);
        Assert.Equal(ForeignKeyViolation, Fails(() => Run("DELETE FROM Categories WHERE Id = @id", ("@id", parent))).Number);
    }

    [Fact]
    public void HistoryEntries_Exists_AndVendorHistoryEntries_DoesNot()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT (SELECT COUNT(*) FROM sys.tables WHERE name = 'HistoryEntries'), (SELECT COUNT(*) FROM sys.tables WHERE name = 'VendorHistoryEntries')";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());

        Assert.Equal(1, reader.GetInt32(0));
        Assert.Equal(0, reader.GetInt32(1));
    }
}
