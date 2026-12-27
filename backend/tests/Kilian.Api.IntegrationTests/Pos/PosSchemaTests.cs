using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Pos;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The database enforces the point-of-sale rules whatever the code does (data-model "Changed"/"New", research R2, R3, R4, R14). Written before
/// the migration <c>AddPointOfSale</c> (T019): the tables and constraints do not exist yet, so these tests fail until then.
/// </summary>
public sealed class PosSchemaTests : IClassFixture<KilianFactory>
{
    private const int CheckViolation = 547;
    private const int ForeignKeyViolation = 547;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    private readonly KilianFactory _factory;

    public PosSchemaTests(KilianFactory factory)
    {
        _factory = factory;
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    private static void AssertUnique(SqlException exception) =>
        Assert.True(
            exception.Number is UniqueIndexViolation or UniqueConstraintViolation,
            $"Expected a unique violation, got {exception.Number}: {exception.Message}");

    private static void AssertCheckOrForeignKey(SqlException exception) =>
        Assert.True(
            exception.Number is CheckViolation or ForeignKeyViolation,
            $"Expected a check or foreign key violation, got {exception.Number}: {exception.Message}");

    private static short _nextAccountNumber = 2100;

    private static short UniqueAccountNumber() => _nextAccountNumber++;

    private async Task<(Guid RegisterId, Guid DayId)> SeedRegisterWithDayAsync(string name)
    {
        var account = await PosTestData.SeedAssetAccountAsync(_factory, UniqueAccountNumber());
        var location = await PosTestData.SeedLocationAsync(_factory, $"Lager {name}");
        var registerId = await PosTestData.SeedRegisterAsync(_factory, location, account, name);
        var dayId = await PosTestData.SeedDayAsync(_factory, registerId, new DateOnly(2026, 11, 13));
        return (registerId, dayId);
    }

    [Fact]
    public async Task RegisterStateBalance_BelowZero_IsRefused()
    {
        var account = await PosTestData.SeedAssetAccountAsync(_factory, UniqueAccountNumber());
        var location = await PosTestData.SeedLocationAsync(_factory, "Lager Saldo");
        var registerId = await PosTestData.SeedRegisterAsync(_factory, location, account, "Saldo negativ");

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "UPDATE RegisterStates SET Balance = -0.01 WHERE RegisterId = @r", ("@r", registerId)));

        AssertCheckOrForeignKey(exception);
    }

    [Fact]
    public async Task RegisterNumber_IsUniquePerRegister()
    {
        var (registerId, dayId) = await SeedRegisterWithDayAsync("Nummer eindeutig");
        await PosTestData.SeedTransactionAsync(_factory, registerId, dayId, number: 1, total: 9.90m);

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.SeedTransactionAsync(_factory, registerId, dayId, number: 1, total: 5.00m));

        AssertUnique(exception);
    }

    [Fact]
    public async Task Cancellation_IsUniquePerSale_SoASaleIsCancelledAtMostOnce()
    {
        var (registerId, dayId) = await SeedRegisterWithDayAsync("Storno einmal");
        var sale = await PosTestData.SeedTransactionAsync(_factory, registerId, dayId, number: 1, total: 9.90m);
        await PosTestData.SeedTransactionAsync(
            _factory, registerId, dayId, number: 2, total: -9.90m, cancels: sale, kind: TransactionKind.Cancellation);

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.SeedTransactionAsync(
                _factory, registerId, dayId, number: 3, total: -9.90m, cancels: sale, kind: TransactionKind.Cancellation));

        AssertUnique(exception);
    }

    [Theory]
    [InlineData(2700, false, true)]
    [InlineData(4020, true, true)]
    [InlineData(3000, false, true)]
    [InlineData(3001, true, false)]
    [InlineData(2701, true, false)]
    [InlineData(4021, false, false)]
    public async Task ProceedsAccounts_RangeAndTaxRuleAreEnforced(short number, bool withTaxRate, bool accepted)
    {
        var taxRate = await PosTestData.SeedTaxRateAsync(_factory, 20m);
        var sql = withTaxRate
            ? "INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES (@id, @n, @name, @t, 1)"
            : "INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES (@id, @n, @name, NULL, 1)";
        var parameters = withTaxRate
            ? new (string, object)[] { ("@id", Guid.NewGuid()), ("@n", number), ("@name", $"Konto {number}"), ("@t", taxRate) }
            : new (string, object)[] { ("@id", Guid.NewGuid()), ("@n", number), ("@name", $"Konto {number}") };

        if (accepted)
        {
            await PosTestData.ExecuteInsertAsync(_factory, sql, parameters);
        }
        else
        {
            var exception = await Assert.ThrowsAsync<SqlException>(() => PosTestData.ExecuteInsertAsync(_factory, sql, parameters));
            AssertCheckOrForeignKey(exception);
        }
    }

    [Fact]
    public async Task RegisterName_IsUniqueIgnoringCase()
    {
        var account = await PosTestData.SeedAssetAccountAsync(_factory, UniqueAccountNumber());
        var location = await PosTestData.SeedLocationAsync(_factory, "Lager Groß");
        await PosTestData.SeedRegisterAsync(_factory, location, account, "Kasse Eins");

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.SeedRegisterAsync(_factory, location, account, "kasse eins"));

        AssertUnique(exception);
    }

    [Fact]
    public async Task ArticleReferencedByASaleLine_CannotBeDeleted()
    {
        var taxRate = await PosTestData.SeedTaxRateAsync(_factory, 20m);
        var account = await PosTestData.SeedProceedsAccountAsync(_factory, 4100, taxRate);
        var articleId = await PosTestData.SeedArticleAsync(_factory, account, "Verkauft");
        var (registerId, dayId) = await SeedRegisterWithDayAsync("Artikel verkauft");
        var transactionId = await PosTestData.SeedTransactionAsync(_factory, registerId, dayId, number: 1, total: 9.90m);
        await PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO RegisterSaleLines (TransactionId, Position, ArticleId, ArticleName, [Count], UnitPrice, LineDiscount, " +
            "DistributedDiscount, LineTotal, TaxRate, TaxRateId, AccountId) VALUES (@id, 0, @a, 'Verkauft', 1.0, 9.90, 0, 0, 9.90, 20, @t, @acc)",
            ("@id", transactionId), ("@a", articleId), ("@t", taxRate), ("@acc", account));

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "DELETE FROM Articles WHERE Id = @a", ("@a", articleId)));

        Assert.Equal(ForeignKeyViolation, exception.Number);
    }

    [Fact]
    public async Task AccountReferencedByASaleLine_CannotBeDeleted()
    {
        var taxRate = await PosTestData.SeedTaxRateAsync(_factory, 20m);
        var proceeds = await PosTestData.SeedProceedsAccountAsync(_factory, 4140, taxRate);
        var articleId = await PosTestData.SeedArticleAsync(_factory, proceeds, "Konto verkauft");
        // A second account that only the sale line refers to.
        var lineAccount = await PosTestData.SeedProceedsAccountAsync(_factory, 4141, taxRate);
        await SeedSaleWithLineAsync("Konto verkauft", articleId, taxRate, lineAccount);

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "DELETE FROM ProceedsAccounts WHERE Id = @a", ("@a", lineAccount)));

        Assert.Equal(ForeignKeyViolation, exception.Number);
    }

    [Fact]
    public async Task TaxRateReferencedOnlyByASaleLine_CannotBeDeleted()
    {
        var taxRate = await PosTestData.SeedTaxRateAsync(_factory, 20m);
        var proceeds = await PosTestData.SeedProceedsAccountAsync(_factory, 4150, taxRate);
        var articleId = await PosTestData.SeedArticleAsync(_factory, proceeds, "Satz verkauft");
        // A rate that no account refers to, only the sale line.
        var lineRate = await PosTestData.SeedTaxRateAsync(_factory, 7.5m);
        await SeedSaleWithLineAsync("Satz verkauft", articleId, lineRate, proceeds);

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "DELETE FROM TaxRates WHERE Id = @r", ("@r", lineRate)));

        Assert.Equal(ForeignKeyViolation, exception.Number);
    }

    [Fact]
    public async Task AccountReferencedByARegister_CannotBeDeleted()
    {
        var account = await PosTestData.SeedAssetAccountAsync(_factory, UniqueAccountNumber());
        var location = await PosTestData.SeedLocationAsync(_factory, "Lager Konto");
        await PosTestData.SeedRegisterAsync(_factory, location, account, "Kasse Konto");

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "DELETE FROM ProceedsAccounts WHERE Id = @a", ("@a", account)));

        Assert.Equal(ForeignKeyViolation, exception.Number);
    }

    [Fact]
    public async Task LocationReferencedByARegister_CannotBeDeleted()
    {
        var account = await PosTestData.SeedAssetAccountAsync(_factory, UniqueAccountNumber());
        var location = await PosTestData.SeedLocationAsync(_factory, "Lager Standort");
        await PosTestData.SeedRegisterAsync(_factory, location, account, "Kasse Standort");

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "DELETE FROM StockLocations WHERE Id = @l", ("@l", location)));

        Assert.Equal(ForeignKeyViolation, exception.Number);
    }

    private async Task<Guid> SeedSaleWithLineAsync(string registerName, Guid articleId, Guid taxRateId, Guid accountId)
    {
        var (registerId, dayId) = await SeedRegisterWithDayAsync(registerName);
        var transactionId = await PosTestData.SeedTransactionAsync(_factory, registerId, dayId, number: 1, total: 9.90m);
        await PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO RegisterSaleLines (TransactionId, Position, ArticleId, ArticleName, [Count], UnitPrice, LineDiscount, " +
            "DistributedDiscount, LineTotal, TaxRate, TaxRateId, AccountId) VALUES (@id, 0, @a, 'Zeile', 1.0, 9.90, 0, 0, 9.90, 20, @t, @acc)",
            ("@id", transactionId), ("@a", articleId), ("@t", taxRateId), ("@acc", accountId));
        return transactionId;
    }

    [Fact]
    public async Task RegisterWithTransactions_CannotBeDeleted()
    {
        var (registerId, dayId) = await SeedRegisterWithDayAsync("Kasse mit Umsatz");
        await PosTestData.SeedTransactionAsync(_factory, registerId, dayId, number: 1, total: 9.90m);

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "DELETE FROM Registers WHERE Id = @r", ("@r", registerId)));

        Assert.Equal(ForeignKeyViolation, exception.Number);
    }

    [Fact]
    public async Task DeletingARegisterWithoutTransactions_CascadesOnlyToItsState()
    {
        var account = await PosTestData.SeedAssetAccountAsync(_factory, UniqueAccountNumber());
        var location = await PosTestData.SeedLocationAsync(_factory, "Lager Kaskade");
        var registerId = await PosTestData.SeedRegisterAsync(_factory, location, account, "Kasse Kaskade");

        await PosTestData.ExecuteAsync(_factory, "DELETE FROM Registers WHERE Id = @r", ("@r", registerId));

        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM RegisterStates WHERE RegisterId = @r";
        command.Parameters.AddWithValue("@r", registerId);
        Assert.Equal(0, (int)(await command.ExecuteScalarAsync())!);
    }
}
