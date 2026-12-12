using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// The database enforces the customer rules whatever the code does (feature 015, data-model.md). Written before the model and the migration
/// <c>AddCustomers</c> (T014, T015): the tables and constraints do not exist yet, so these tests fail until then.
/// </summary>
public sealed class CustomerSchemaTests : IClassFixture<KilianFactory>
{
    private const int CheckViolation = 547;
    private const int ForeignKeyViolation = 547;
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;
    private const int SequenceExhausted = 11728;

    private const string CardA = "2147391024715";
    private const string CardB = "2147391222357";

    private static int _nextProceedsNumber = 4300;
    private static int _nextAssetNumber = 2300;
    private static int _nextCustomerNumber = 1000;

    private readonly KilianFactory _factory;

    public CustomerSchemaTests(KilianFactory factory)
    {
        _factory = factory;
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    private static void AssertUnique(SqlException exception) =>
        Assert.True(
            exception.Number is UniqueIndexViolation or UniqueConstraintViolation,
            $"Expected a unique violation, got {exception.Number}: {exception.Message}");

    private Task<Guid> InsertCustomerAsync(
        string? firstName = "Anna",
        string? lastName = "Muster",
        string? card = null,
        byte status = 1,
        string? plz = null,
        int? number = null) =>
        PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO Customers (Id, Number, Status, FirstName, LastName, Plz, CardEan, CreatedAt) VALUES (@id, @n, @s, @f, @l, @plz, @card, SYSDATETIMEOFFSET())",
            ("@id", Guid.NewGuid()), ("@n", number ?? Interlocked.Increment(ref _nextCustomerNumber)), ("@s", status),
            ("@f", (object?)firstName ?? DBNull.Value), ("@l", (object?)lastName ?? DBNull.Value),
            ("@plz", (object?)plz ?? DBNull.Value), ("@card", (object?)card ?? DBNull.Value));

    private Task<Guid> InsertLevelAsync(string name, decimal percent, bool isDefault = false) =>
        PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO DiscountLevels (Id, Name, [Percent], IsDefault) VALUES (@id, @name, @p, @d)",
            ("@id", Guid.NewGuid()), ("@name", name), ("@p", percent), ("@d", isDefault));

    private async Task<(Guid TransactionId, Guid ArticleId, Guid TaxRate, Guid Account)> SeedSaleAsync(string name)
    {
        var taxRate = await PosTestData.SeedTaxRateAsync(_factory, 20m);
        var account = await PosTestData.SeedProceedsAccountAsync(_factory, (short)Interlocked.Increment(ref _nextProceedsNumber), taxRate);
        var articleId = await PosTestData.SeedArticleAsync(_factory, account, name);
        var asset = await PosTestData.SeedAssetAccountAsync(_factory, (short)Interlocked.Increment(ref _nextAssetNumber));
        var location = await PosTestData.SeedLocationAsync(_factory, $"Lager {name}");
        var registerId = await PosTestData.SeedRegisterAsync(_factory, location, asset, name);
        var dayId = await PosTestData.SeedDayAsync(_factory, registerId, new DateOnly(2026, 12, 11));
        var transactionId = await PosTestData.SeedTransactionAsync(_factory, registerId, dayId, number: 1, total: 9.90m);
        return (transactionId, articleId, taxRate, account);
    }

    private Task InsertLineAsync((Guid TransactionId, Guid ArticleId, Guid TaxRate, Guid Account) sale, int source, decimal lineDiscount, decimal? percent) =>
        PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO RegisterSaleLines (TransactionId, Position, ArticleId, ArticleName, [Count], UnitPrice, LineDiscount, DistributedDiscount, LineTotal, " +
            "TaxRate, TaxRateId, AccountId, LineDiscountSource, LineDiscountPercent) VALUES (@id, 0, @a, 'Zeile', 1.0, 0.10, @ld, 0, 0.10, 20, @t, @acc, @src, @pct)",
            ("@id", sale.TransactionId), ("@a", sale.ArticleId), ("@t", sale.TaxRate), ("@acc", sale.Account),
            ("@ld", lineDiscount), ("@src", (byte)source), ("@pct", (object?)percent ?? DBNull.Value));

    // ---- Customers ----

    [Fact]
    public async Task Customer_Active_WithNamesAndCard_IsAccepted() =>
        Assert.NotEqual(Guid.Empty, await InsertCustomerAsync(card: "2147391000009"));

    [Fact]
    public async Task Customer_Anonymised_WithoutNamesAndCard_IsAccepted() =>
        Assert.NotEqual(Guid.Empty, await InsertCustomerAsync(firstName: null, lastName: null, card: null, status: 3));

    [Fact]
    public async Task Customer_Anonymised_WithAName_IsRefused()
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertCustomerAsync(firstName: "Anna", lastName: null, card: null, status: 3));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public async Task Customer_Anonymised_WithACard_IsRefused()
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertCustomerAsync(firstName: null, lastName: null, card: "2147391000016", status: 3));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Customer_NotAnonymised_WithoutALastName_IsRefused(byte status)
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertCustomerAsync(lastName: null, card: "2147391000023", status: status));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public async Task Customer_NotAnonymised_WithoutACard_IsRefused()
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertCustomerAsync(card: null));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Theory]
    [InlineData("1010", "2147391000122", true)]
    [InlineData("9999", "2147391000139", true)]
    [InlineData("0123", "2147391000146", false)]
    [InlineData("12a4", "2147391000153", false)]
    [InlineData("123", "2147391000160", false)]
    public async Task Customer_Plz_MustBeFourDigitsNotStartingWithZero(string plz, string card, bool valid)
    {
        if (valid)
        {
            Assert.NotEqual(Guid.Empty, await InsertCustomerAsync(card: card, plz: plz));
        }
        else
        {
            var exception = await Assert.ThrowsAsync<SqlException>(() => InsertCustomerAsync(card: card, plz: plz));
            Assert.Equal(CheckViolation, exception.Number);
        }
    }

    [Fact]
    public async Task Customer_Card_IsUniqueAmongCustomers()
    {
        await InsertCustomerAsync(card: "2147391000030");

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertCustomerAsync(card: "2147391000030"));

        AssertUnique(exception);
    }

    [Fact]
    public async Task Customer_Number_IsUnique()
    {
        var number = Interlocked.Increment(ref _nextCustomerNumber);
        await InsertCustomerAsync(card: "2147391000047", number: number);

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertCustomerAsync(card: "2147391000054", number: number));

        AssertUnique(exception);
    }

    [Fact]
    public async Task Customer_ManyAnonymised_HaveNoCardAndDoNotCollide()
    {
        await InsertCustomerAsync(firstName: null, lastName: null, card: null, status: 3);
        await InsertCustomerAsync(firstName: null, lastName: null, card: null, status: 3);
    }

    [Fact]
    public async Task Customer_DiscountLevel_MustExist()
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() => PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO Customers (Id, Number, Status, FirstName, LastName, CardEan, DiscountLevelId, CreatedAt) VALUES (@id, @n, 1, 'A', 'B', '2147391000061', @l, SYSDATETIMEOFFSET())",
            ("@id", Guid.NewGuid()), ("@n", Interlocked.Increment(ref _nextCustomerNumber)), ("@l", Guid.NewGuid())));

        Assert.Equal(ForeignKeyViolation, exception.Number);
    }

    [Fact]
    public async Task DiscountLevel_InUse_CannotBeDeleted()
    {
        var level = await InsertLevelAsync("Verwendet", 5m);
        await PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO Customers (Id, Number, Status, FirstName, LastName, CardEan, DiscountLevelId, CreatedAt) VALUES (@id, @n, 1, 'A', 'B', '2147391000078', @l, SYSDATETIMEOFFSET())",
            ("@id", Guid.NewGuid()), ("@n", Interlocked.Increment(ref _nextCustomerNumber)), ("@l", level));

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "DELETE FROM DiscountLevels WHERE Id = @l", ("@l", level)));

        Assert.Equal(ForeignKeyViolation, exception.Number);
    }

    // ---- CustomerCardNumbers ----

    [Fact]
    public async Task CardNumber_InTheCustomerRange_IsAcceptedAndUnique()
    {
        await InsertCardNumberAsync(CardA);

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertCardNumberAsync(CardA));

        AssertUnique(exception);
    }

    [Theory]
    [InlineData("2100000000009")]
    [InlineData("4006381333931")]
    [InlineData("214739100001")]
    [InlineData("2147391ABCDEF")]
    public async Task CardNumber_OutsideTheCustomerRange_IsRefused(string ean)
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertCardNumberAsync(ean));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public async Task CardNumber_UnknownOrigin_IsRefused()
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertCardNumberAsync(CardB, origin: 3));

        Assert.Equal(CheckViolation, exception.Number);
    }

    private Task InsertCardNumberAsync(string ean, byte origin = 1) =>
        PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO CustomerCardNumbers (Ean, CustomerId, Origin, IssuedAt) VALUES (@e, NULL, @o, SYSDATETIMEOFFSET())",
            ("@e", ean), ("@o", origin));

    // ---- DiscountLevels ----

    [Fact]
    public async Task DiscountLevel_Name_IsUniqueCaseInsensitively()
    {
        await InsertLevelAsync("Stammkunde", 5m);

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertLevelAsync("STAMMKUNDE", 10m));

        AssertUnique(exception);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    public async Task DiscountLevel_PercentOutsideZeroToHundred_IsRefused(double percent)
    {
        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertLevelAsync($"Ausserhalb {percent}", (decimal)percent));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task DiscountLevel_PercentAtTheBounds_IsAccepted(double percent) =>
        Assert.NotEqual(Guid.Empty, await InsertLevelAsync($"Grenze {percent}", (decimal)percent));

    [Fact]
    public async Task DiscountLevel_OnlyOneDefault()
    {
        await PosTestData.ExecuteAsync(_factory, "UPDATE DiscountLevels SET IsDefault = 0");
        await InsertLevelAsync("Standard eins", 3m, isDefault: true);

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertLevelAsync("Standard zwei", 4m, isDefault: true));

        AssertUnique(exception);
        // Any number of non-default levels is fine.
        await InsertLevelAsync("Kein Standard eins", 1m);
        await InsertLevelAsync("Kein Standard zwei", 2m);
    }

    // ---- RegisterTransactions ----

    [Fact]
    public async Task Transaction_WithACustomerAndAFullSnapshot_IsAccepted()
    {
        var sale = await SeedSaleAsync("Kunde verknuepft");
        var customer = await InsertCustomerAsync(card: "2147391000085");

        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE RegisterTransactions SET CustomerId = @c, CustomerDiscountLevelName = 'Stamm', CustomerDiscountPercent = 5.00, CustomerDiscountAmount = 0.50 WHERE Id = @t",
            ("@c", customer), ("@t", sale.TransactionId));
    }

    [Fact]
    public async Task Transaction_WithACustomerAndNoLevelName_IsAccepted()
    {
        var sale = await SeedSaleAsync("Kunde ohne Stufe");
        var customer = await InsertCustomerAsync(card: "2147391000306");

        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE RegisterTransactions SET CustomerId = @c, CustomerDiscountLevelName = NULL, CustomerDiscountPercent = 0, CustomerDiscountAmount = 0 WHERE Id = @t",
            ("@c", customer), ("@t", sale.TransactionId));
    }

    [Fact]
    public async Task Transaction_WithACustomerAndNoPercent_IsRefused()
    {
        var sale = await SeedSaleAsync("Kunde ohne Prozent");
        var customer = await InsertCustomerAsync(card: "2147391000313");

        var exception = await Assert.ThrowsAsync<SqlException>(() => PosTestData.ExecuteAsync(
            _factory,
            "UPDATE RegisterTransactions SET CustomerId = @c, CustomerDiscountLevelName = 'S', CustomerDiscountPercent = NULL, CustomerDiscountAmount = 0 WHERE Id = @t",
            ("@c", customer), ("@t", sale.TransactionId)));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public async Task Transaction_WithACustomerButNoSnapshot_IsRefused()
    {
        var sale = await SeedSaleAsync("Kunde ohne Snapshot");
        var customer = await InsertCustomerAsync(card: "2147391000092");

        var exception = await Assert.ThrowsAsync<SqlException>(() => PosTestData.ExecuteAsync(
            _factory, "UPDATE RegisterTransactions SET CustomerId = @c WHERE Id = @t", ("@c", customer), ("@t", sale.TransactionId)));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public async Task Transaction_WithASnapshotButNoCustomer_IsRefused()
    {
        var sale = await SeedSaleAsync("Snapshot ohne Kunde");

        var exception = await Assert.ThrowsAsync<SqlException>(() => PosTestData.ExecuteAsync(
            _factory, "UPDATE RegisterTransactions SET CustomerDiscountPercent = 5.00 WHERE Id = @t", ("@t", sale.TransactionId)));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public async Task Transaction_CustomerMustExist()
    {
        var sale = await SeedSaleAsync("Kunde fehlt");

        var exception = await Assert.ThrowsAsync<SqlException>(() => PosTestData.ExecuteAsync(
            _factory,
            "UPDATE RegisterTransactions SET CustomerId = @c, CustomerDiscountLevelName = 'S', CustomerDiscountPercent = 5, CustomerDiscountAmount = 0 WHERE Id = @t",
            ("@c", Guid.NewGuid()), ("@t", sale.TransactionId)));

        Assert.Equal(ForeignKeyViolation, exception.Number);
    }

    [Fact]
    public async Task Customer_WithATransaction_CannotBeDeleted()
    {
        var sale = await SeedSaleAsync("Kunde mit Verkauf");
        var customer = await InsertCustomerAsync(card: "2147391000108");
        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE RegisterTransactions SET CustomerId = @c, CustomerDiscountLevelName = 'S', CustomerDiscountPercent = 5, CustomerDiscountAmount = 0 WHERE Id = @t",
            ("@c", customer), ("@t", sale.TransactionId));

        var exception = await Assert.ThrowsAsync<SqlException>(() =>
            PosTestData.ExecuteAsync(_factory, "DELETE FROM Customers WHERE Id = @c", ("@c", customer)));

        Assert.Equal(ForeignKeyViolation, exception.Number);
    }

    [Fact]
    public async Task Transaction_CustomerOnADeposit_IsRefused()
    {
        var asset = await PosTestData.SeedAssetAccountAsync(_factory, (short)Interlocked.Increment(ref _nextAssetNumber));
        var location = await PosTestData.SeedLocationAsync(_factory, "Lager Einlage");
        var registerId = await PosTestData.SeedRegisterAsync(_factory, location, asset, "Kasse Einlage");
        var dayId = await PosTestData.SeedDayAsync(_factory, registerId, new DateOnly(2026, 12, 11));
        var deposit = await PosTestData.SeedTransactionAsync(_factory, registerId, dayId, number: 1, total: 5m, kind: Kilian.Api.Pos.TransactionKind.Deposit);
        var customer = await InsertCustomerAsync(card: "2147391000115");

        var exception = await Assert.ThrowsAsync<SqlException>(() => PosTestData.ExecuteAsync(
            _factory,
            "UPDATE RegisterTransactions SET CustomerId = @c, CustomerDiscountLevelName = 'S', CustomerDiscountPercent = 5, CustomerDiscountAmount = 0 WHERE Id = @t",
            ("@c", customer), ("@t", deposit)));

        Assert.Equal(CheckViolation, exception.Number);
    }

    // ---- RegisterSaleLines ----

    [Fact]
    public async Task SaleLine_SourceNone_WithADiscount_IsRefused()
    {
        var sale = await SeedSaleAsync("Zeile Quelle null");

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertLineAsync(sale, source: 0, lineDiscount: 1m, percent: null));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public async Task SaleLine_SourceNone_WithAPercent_IsRefused()
    {
        var sale = await SeedSaleAsync("Zeile Quelle null Prozent");

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertLineAsync(sale, source: 0, lineDiscount: 0m, percent: 5m));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public async Task SaleLine_CustomerDefault_WithoutAPercent_IsRefused()
    {
        var sale = await SeedSaleAsync("Zeile Kundenrabatt");

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertLineAsync(sale, source: 2, lineDiscount: 0.01m, percent: null));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public async Task SaleLine_UnknownSource_IsRefused()
    {
        var sale = await SeedSaleAsync("Zeile Quelle drei");

        var exception = await Assert.ThrowsAsync<SqlException>(() => InsertLineAsync(sale, source: 3, lineDiscount: 0m, percent: null));

        Assert.Equal(CheckViolation, exception.Number);
    }

    [Fact]
    public async Task SaleLine_EnteredWithZeroDiscount_IsAnExplicitRemovalAndAccepted()
    {
        var sale = await SeedSaleAsync("Zeile Entfernt");

        await InsertLineAsync(sale, source: 1, lineDiscount: 0m, percent: null);
    }

    [Fact]
    public async Task SaleLine_OnePercentOfTenCent_IsStoredWithItsPercent()
    {
        var sale = await SeedSaleAsync("Zeile Ein Prozent");

        await InsertLineAsync(sale, source: 1, lineDiscount: 0m, percent: 1m);
    }

    [Fact]
    public async Task SaleLine_NewColumns_HaveDefaults()
    {
        var sale = await SeedSaleAsync("Zeile Standardwerte");
        await PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO RegisterSaleLines (TransactionId, Position, ArticleId, ArticleName, [Count], UnitPrice, LineDiscount, DistributedDiscount, LineTotal, " +
            "TaxRate, TaxRateId, AccountId) VALUES (@id, 0, @a, 'Zeile', 1.0, 0.10, 0, 0, 0.10, 20, @t, @acc)",
            ("@id", sale.TransactionId), ("@a", sale.ArticleId), ("@t", sale.TaxRate), ("@acc", sale.Account));

        var (source, percent, eligible) = await ReadLineDefaultsAsync(sale.TransactionId);

        Assert.Equal(0, source);
        Assert.Null(percent);
        Assert.True(eligible);
    }

    private async Task<(int Source, decimal? Percent, bool Eligible)> ReadLineDefaultsAsync(Guid transactionId)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT LineDiscountSource, LineDiscountPercent, CustomerDiscountEligible FROM RegisterSaleLines WHERE TransactionId = @t";
        command.Parameters.AddWithValue("@t", transactionId);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetByte(0), reader.IsDBNull(1) ? null : reader.GetDecimal(1), reader.GetBoolean(2));
    }

    // ---- Categories ----

    [Fact]
    public async Task Category_NoCustomerDiscount_DefaultsToFalse()
    {
        var taxRate = await PosTestData.SeedTaxRateAsync(_factory, 20m);
        var account = await PosTestData.SeedProceedsAccountAsync(_factory, (short)Interlocked.Increment(ref _nextProceedsNumber), taxRate);
        var id = Guid.NewGuid();
        await PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO Categories (Id, Name, ParentId, ProceedsAccountId, IsActive) VALUES (@id, 'Rabattkategorie', NULL, @a, 1)",
            ("@id", id), ("@a", account));

        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT NoCustomerDiscount FROM Categories WHERE Id = @id";
        command.Parameters.AddWithValue("@id", id);
        Assert.False((bool)(await command.ExecuteScalarAsync())!);
    }

    // ---- Sequences ----

    [Fact]
    public async Task CustomerCardCounter_StartsAtZero_AndStopsAtNinetyNineThousandNineHundredNinetyNine()
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT CAST(start_value AS int), CAST(minimum_value AS int), CAST(maximum_value AS int), is_cycling, is_cached FROM sys.sequences WHERE name = 'CustomerCardCounter'";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(0, reader.GetInt32(0));
        Assert.Equal(0, reader.GetInt32(1));
        Assert.Equal(99_999, reader.GetInt32(2));
        Assert.False(reader.GetBoolean(3));
        Assert.False(reader.GetBoolean(4));
    }

    [Fact]
    public async Task CustomerCardCounter_PastTheMaximum_FailsWithSequenceExhausted()
    {
        // A private copy of the sequence: the real one must not be consumed.
        await PosTestData.ExecuteAsync(_factory, "CREATE SEQUENCE ProbeSequence AS int START WITH 99998 MINVALUE 0 MAXVALUE 99999 NO CYCLE NO CACHE");
        await PosTestData.ExecuteAsync(_factory, "SELECT NEXT VALUE FOR ProbeSequence; SELECT NEXT VALUE FOR ProbeSequence");

        var exception = await Assert.ThrowsAsync<SqlException>(() => PosTestData.ExecuteAsync(_factory, "SELECT NEXT VALUE FOR ProbeSequence"));

        Assert.Equal(SequenceExhausted, exception.Number);
    }

    [Fact]
    public async Task CustomerNumbers_StartAtOne_AndAreNotCached()
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CAST(start_value AS int), is_cached FROM sys.sequences WHERE name = 'CustomerNumbers'";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(1, reader.GetInt32(0));
        Assert.False(reader.GetBoolean(1));
    }
}

/// <summary>
/// The backfill of the migration <c>AddCustomers</c> and its abort (plan Constraints): existing sale lines get <c>LineDiscountSource</c> 1 where
/// they carry a discount, and an article EAN inside the customer card range stops the migration with a clear message. Uses its own database,
/// migrated step by step.
/// </summary>
public sealed class CustomerMigrationTests : IDisposable
{
    private const string PreviousMigration = "20261201215310_AddMenuLockSupport";
    private const string TargetMigration = "AddCustomers";

    private readonly string _serverConnectionString;
    private readonly string _databaseName = "kilian_test_" + Guid.NewGuid().ToString("N");

    public CustomerMigrationTests()
    {
        _serverConnectionString = Environment.GetEnvironmentVariable(KilianFactory.SqlEnvironmentVariable) is { Length: > 0 } server
            ? server
            : throw new InvalidOperationException(
                $"The integration tests need a SQL Server: set the environment variable {KilianFactory.SqlEnvironmentVariable}. See CLAUDE.md.");
        Execute($"CREATE DATABASE [{_databaseName}]", _serverConnectionString);
    }

    private string DatabaseConnectionString =>
        new SqlConnectionStringBuilder(_serverConnectionString) { InitialCatalog = _databaseName }.ConnectionString;

    [Fact]
    public void Backfill_MarksDiscountedLinesAsEntered_AndTheOthersAsNone()
    {
        MigrateTo(PreviousMigration);
        var (transaction, article, taxRate, account) = SeedSale();
        InsertLine(transaction, article, taxRate, account, position: 0, lineDiscount: 2.00m);
        InsertLine(transaction, article, taxRate, account, position: 1, lineDiscount: 0m);

        MigrateTo(TargetMigration);

        Assert.Equal(1, Scalar<byte>("SELECT LineDiscountSource FROM RegisterSaleLines WHERE Position = 0"));
        Assert.Equal(0, Scalar<byte>("SELECT LineDiscountSource FROM RegisterSaleLines WHERE Position = 1"));
        Assert.Equal(2, Scalar<int>("SELECT COUNT(*) FROM RegisterSaleLines WHERE LineDiscountPercent IS NULL AND CustomerDiscountEligible = 1"));
        Assert.Equal(1, Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE CustomerId IS NULL"));
    }

    [Fact]
    public void Migration_WithAnArticleEanInTheCardRange_IsAbortedWithAClearMessage()
    {
        MigrateTo(PreviousMigration);
        var (_, article, _, _) = SeedSale();
        Execute($"INSERT INTO ArticleEans (Ean, ArticleId) VALUES ('2147391000009', '{article}')", DatabaseConnectionString);

        var exception = Assert.ThrowsAny<Exception>(() => MigrateTo(TargetMigration));

        var sql = Assert.IsType<SqlException>(exception is SqlException ? exception : exception.InnerException);
        Assert.Contains("2147391", sql.Message, StringComparison.Ordinal);
        Assert.Equal(0, Scalar<int>("SELECT COUNT(*) FROM sys.tables WHERE name = 'Customers'"));
    }

    private void MigrateTo(string migration)
    {
        using var db = new KilianDbContext(new DbContextOptionsBuilder<KilianDbContext>().UseSqlServer(DatabaseConnectionString).Options);
        db.GetService<IMigrator>().Migrate(migration);
    }

    private (Guid Transaction, Guid Article, Guid TaxRate, Guid Account) SeedSale()
    {
        var vendor = Guid.NewGuid();
        var rate = Guid.NewGuid();
        var account = Guid.NewGuid();
        var asset = Guid.NewGuid();
        var category = Guid.NewGuid();
        var article = Guid.NewGuid();
        var location = Guid.NewGuid();
        var register = Guid.NewGuid();
        var day = Guid.NewGuid();
        var transaction = Guid.NewGuid();
        Execute(
            $"INSERT INTO Vendors (Id, Name, CalculationFactor, IsActive) VALUES ('{vendor}', 'Lieferant', 2.00, 1); " +
            $"INSERT INTO TaxRates (Id, Percentage, IsActive) VALUES ('{rate}', 20, 1); " +
            $"INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES ('{account}', 4100, 'Konto', '{rate}', 1); " +
            $"INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES ('{asset}', 2100, 'Kasse', NULL, 1); " +
            $"INSERT INTO Categories (Id, Name, ParentId, ProceedsAccountId, IsActive) VALUES ('{category}', 'Kategorie', NULL, '{account}', 1); " +
            $"INSERT INTO Articles (Id, Name, VendorId, CategoryId, BuyingPrice, SellingPrice, IsActive) VALUES ('{article}', 'Artikel', '{vendor}', '{category}', 1.00, 2.00, 1); " +
            $"INSERT INTO StockLocations (Id, Name, IsActive) VALUES ('{location}', 'Lager', 1); " +
            $"INSERT INTO Registers (Id, Name, LocationId, AccountId, IsActive) VALUES ('{register}', 'Kasse', '{location}', '{asset}', 1); " +
            $"INSERT INTO RegisterDays (Id, RegisterId, Date, OpenedAt, OpeningBalance, Status) VALUES ('{day}', '{register}', '2026-12-01', SYSDATETIMEOFFSET(), 0.00, 1); " +
            $"INSERT INTO RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, BalanceAfter, Subtotal, Total, TurnoverAfter, PaymentMethod) " +
            $"VALUES ('{transaction}', '{register}', 1, 1, '{day}', SYSDATETIMEOFFSET(), '{Guid.NewGuid()}', 'Test', 9.90, 9.90, 9.90, 9.90, 9.90, 1)",
            DatabaseConnectionString);
        return (transaction, article, rate, account);
    }

    private void InsertLine(Guid transaction, Guid article, Guid taxRate, Guid account, int position, decimal lineDiscount) =>
        Execute(
            "INSERT INTO RegisterSaleLines (TransactionId, Position, ArticleId, ArticleName, [Count], UnitPrice, LineDiscount, DistributedDiscount, LineTotal, TaxRate, TaxRateId, AccountId) " +
            $"VALUES ('{transaction}', {position}, '{article}', 'Zeile', 1.0, 9.90, {lineDiscount.ToString(System.Globalization.CultureInfo.InvariantCulture)}, 0, 9.90, 20, '{taxRate}', '{account}')",
            DatabaseConnectionString);

    private T Scalar<T>(string sql)
    {
        using var connection = new SqlConnection(DatabaseConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (T)command.ExecuteScalar()!;
    }

    private static void Execute(string sql, string connectionString)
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
            Execute($"ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_databaseName}]", _serverConnectionString);
        }
        catch (SqlException)
        {
            // Best effort: a leftover kilian_test_* database must not fail the run.
        }
    }
}
