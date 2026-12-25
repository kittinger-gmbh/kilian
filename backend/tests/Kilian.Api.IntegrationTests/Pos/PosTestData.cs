using System.Runtime.ExceptionServices;
using Kilian.Api.Categories;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Kilian.Api.StockLocations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Seeds the point-of-sale fixtures directly in the database of a <see cref="KilianFactory"/> (plan: the backend tests create registers
/// without the admin screens). Entities are inserted through <see cref="KilianDbContext"/>; rows whose constraints are what a test checks
/// are inserted with SQL so the test does not depend on the mapping.
/// </summary>
public static class PosTestData
{
    /// <summary>SQL Server's error number for "chosen as the deadlock victim".</summary>
    private const int DeadlockVictim = 1205;

    /// <summary>How often a read is tried before a deadlock is passed on to the test.</summary>
    private const int ReadAttempts = 3;

    /// <summary>A stock location (active).</summary>
    public static async Task<Guid> SeedLocationAsync(KilianFactory factory, string name)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var location = new StockLocation { Name = name };
        db.Set<StockLocation>().Add(location);
        await db.SaveChangesAsync();
        return location.Id;
    }

    /// <summary>A register on a location with an asset account, state row included (balance 0,00).</summary>
    public static async Task<Guid> SeedRegisterAsync(KilianFactory factory, Guid locationId, Guid accountId, string name = "Kasse 1")
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var register = new Register { Name = name, LocationId = locationId, AccountId = accountId };
        db.Set<Register>().Add(register);
        db.Set<RegisterState>().Add(new RegisterState { RegisterId = register.Id });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException sql)
        {
            // Tests assert the database's own error, not the EF wrapper.
            ExceptionDispatchInfo.Capture(sql).Throw();
        }

        return register.Id;
    }

    /// <summary>
    /// A register as <see cref="SeedRegisterAsync"/> makes it, put in operation (feature 012, T058): a receipt printer, a fiscal queue and a fiscal state "in operation"
    /// (<see cref="Fiscal.FiscalTestData.FiscalizeAsync"/>). The point-of-sale suites sell on such registers; the gate refuses an unfiscalized one.
    /// </summary>
    public static async Task<Guid> SeedFiscalizedRegisterAsync(KilianFactory factory, Guid locationId, Guid accountId, string name = "Kasse 1")
    {
        var registerId = await SeedRegisterAsync(factory, locationId, accountId, name);
        await Fiscal.FiscalTestData.FiscalizeAsync(factory, registerId);
        return registerId;
    }

    /// <summary>An asset account (2000 to 2999, no tax rate), inserted with SQL so the test sees the database's own rules.</summary>
    public static Task<Guid> SeedAssetAccountAsync(KilianFactory factory, short number) =>
        ExecuteInsertAsync(
            factory,
            "INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES (@id, @n, @name, NULL, 1)",
            ("@id", Guid.NewGuid()), ("@n", number), ("@name", $"Kasse {number}"));

    /// <summary>A proceeds account (4000 to 4999) with a tax rate.</summary>
    public static Task<Guid> SeedProceedsAccountAsync(KilianFactory factory, short number, Guid taxRateId) =>
        ExecuteInsertAsync(
            factory,
            "INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES (@id, @n, @name, @t, 1)",
            ("@id", Guid.NewGuid()), ("@n", number), ("@name", $"Erlöse {number}"), ("@t", taxRateId));

    /// <summary>The active tax rate with this percentage; created when it does not exist yet (the percentage is unique).</summary>
    public static async Task<Guid> SeedTaxRateAsync(KilianFactory factory, decimal percentage)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using (var select = connection.CreateCommand())
        {
            select.CommandText = "SELECT TOP 1 Id FROM TaxRates WHERE Percentage = @p";
            select.Parameters.AddWithValue("@p", percentage);
            if (await select.ExecuteScalarAsync() is Guid existing)
            {
                return existing;
            }
        }

        // Feature 012: a tax rate that sells needs its RKSV category (20 normal, 10 reduced 1, 13 reduced 2, 0 zero, else special), like the migration maps them.
        var category = percentage switch { 20m => 1, 10m => 2, 13m => 3, 0m => 4, _ => 5 };
        return await ExecuteInsertAsync(
            factory,
            "INSERT INTO TaxRates (Id, Percentage, IsActive, RksvCategory) VALUES (@id, @p, 1, @c)",
            ("@id", Guid.NewGuid()), ("@p", percentage), ("@c", category));
    }

    /// <summary>A vendor, category on the given proceeds account, and an active article priced 9,90 euros.</summary>
    public static async Task<Guid> SeedArticleAsync(KilianFactory factory, Guid accountId, string name = "Artikel")
    {
        var vendorId = await ExecuteInsertAsync(
            factory,
            "INSERT INTO Vendors (Id, CalculationFactor, IsActive, Name) VALUES (@id, 1.00, 1, @name)",
            ("@id", Guid.NewGuid()), ("@name", $"Lieferant {Guid.NewGuid():N}"));
        var categoryId = await ExecuteInsertAsync(
            factory,
            "INSERT INTO Categories (Id, IsActive, Name, ParentId, ProceedsAccountId) VALUES (@id, 1, @name, NULL, @a)",
            ("@id", Guid.NewGuid()), ("@name", $"Kategorie {Guid.NewGuid():N}"), ("@a", accountId));
        return await ExecuteInsertAsync(
            factory,
            "INSERT INTO Articles (Id, Name, VendorId, CategoryId, BuyingPrice, SellingPrice, IsActive) " +
            "VALUES (@id, @name, @v, @c, 5.00, 9.90, 1)",
            ("@id", Guid.NewGuid()), ("@name", name), ("@v", vendorId), ("@c", categoryId));
    }

    /// <summary>A Verrechnungskonto (3000 to 3999, no tax rate; feature 017).</summary>
    public static Task<Guid> SeedClearingAccountAsync(KilianFactory factory, short number) =>
        ExecuteInsertAsync(
            factory,
            "INSERT INTO ProceedsAccounts (Id, AccountNumber, Name, TaxRateId, IsActive) VALUES (@id, @n, @name, NULL, 1)",
            ("@id", Guid.NewGuid()), ("@n", number), ("@name", $"Verrechnung {number}"));

    /// <summary>A commission subcategory (beneath "Kommissionsware", feature 017) on a proceeds account or Verrechnungskonto.</summary>
    public static Task<Guid> SeedCommissionCategoryAsync(KilianFactory factory, Guid accountId, string? name = null, bool noCustomerDiscount = false) =>
        ExecuteInsertAsync(
            factory,
            "INSERT INTO Categories (Id, IsActive, Name, ParentId, ProceedsAccountId, NoCustomerDiscount) VALUES (@id, 1, @name, @p, @a, @d)",
            ("@id", Guid.NewGuid()), ("@name", name ?? $"Kommission {Guid.NewGuid():N}"), ("@p", Category.CommissionId), ("@a", accountId),
            ("@d", noCustomerDiscount));

    /// <summary>A vendor and an active commission article in a commission subcategory; either price may be missing (feature 017).</summary>
    public static async Task<Guid> SeedCommissionArticleAsync(
        KilianFactory factory,
        Guid categoryId,
        string name = "Kommissionsartikel",
        decimal? buyingPrice = null,
        decimal? sellingPrice = null)
    {
        var vendorId = await ExecuteInsertAsync(
            factory,
            "INSERT INTO Vendors (Id, CalculationFactor, IsActive, Name) VALUES (@id, 1.00, 1, @name)",
            ("@id", Guid.NewGuid()), ("@name", $"Lieferant {Guid.NewGuid():N}"));
        return await ExecuteInsertAsync(
            factory,
            "INSERT INTO Articles (Id, Name, VendorId, CategoryId, BuyingPrice, SellingPrice, IsActive) " +
            "VALUES (@id, @name, @v, @c, @buying, @selling, 1)",
            ("@id", Guid.NewGuid()), ("@name", name), ("@v", vendorId), ("@c", categoryId),
            ("@buying", (object?)buyingPrice ?? DBNull.Value), ("@selling", (object?)sellingPrice ?? DBNull.Value));
    }

    /// <summary>A business day of a register (SQL): open (status 1, the default) or closed (status 2).</summary>
    public static Task<Guid> SeedDayAsync(KilianFactory factory, Guid registerId, DateOnly date, byte status = 1) =>
        ExecuteInsertAsync(
            factory,
            "INSERT INTO RegisterDays (Id, RegisterId, Date, OpenedAt, OpeningBalance, Status) " +
            "VALUES (@id, @r, @d, SYSDATETIMEOFFSET(), 0.00, @s)",
            ("@id", Guid.NewGuid()), ("@r", registerId), ("@d", date.ToDateTime(TimeOnly.MinValue)), ("@s", status));

    /// <summary>
    /// A sale transaction of <paramref name="total"/> euros with the given number (SQL). A cancellation of <paramref name="cancels"/> when set.
    /// </summary>
    public static Task<Guid> SeedTransactionAsync(
        KilianFactory factory,
        Guid registerId,
        Guid dayId,
        int number,
        decimal total,
        Guid? cancels = null,
        TransactionKind kind = TransactionKind.Sale) =>
        ExecuteInsertAsync(
            factory,
            kind is TransactionKind.Deposit or TransactionKind.Withdrawal
                ? "INSERT INTO RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, BalanceAfter, Reason) " +
                  "VALUES (@id, @r, @n, @k, @d, SYSDATETIMEOFFSET(), @by, 'Test', CASE WHEN @k = 3 THEN ABS(@amount) ELSE -ABS(@amount) END, ABS(@amount), 'Test')"
                : "INSERT INTO RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, " +
                  "BalanceAfter, Subtotal, Total, TurnoverAfter, PaymentMethod, CancelsTransactionId) " +
                  "VALUES (@id, @r, @n, @k, @d, SYSDATETIMEOFFSET(), @by, 'Test', @amount, ABS(@amount), @amount, @amount, @amount, " +
                  "CASE WHEN @k = 1 THEN 1 ELSE NULL END, @cancels)",
            ("@id", Guid.NewGuid()), ("@r", registerId), ("@n", number), ("@k", (byte)kind), ("@d", dayId), ("@by", Guid.NewGuid()),
            ("@amount", total), ("@cancels", (object?)cancels ?? DBNull.Value));

    /// <summary>Runs an insert with the given parameters and returns the id (the first parameter named <c>@id</c>).</summary>
    public static async Task<Guid> ExecuteInsertAsync(KilianFactory factory, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
        return (Guid)parameters.First(p => p.Name == "@id").Value;
    }

    /// <summary>Runs any statement (a delete, a count).</summary>
    public static async Task ExecuteAsync(KilianFactory factory, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Today's date of the shop (Europe/Vienna) at the factory's fixed clock (<see cref="KilianFactory.Time"/>).</summary>
    public static DateOnly Today(KilianFactory factory) =>
        new ShopClock(Options.Create(new ShopOptions())).Today(factory.Time.GetUtcNow());

    /// <summary>Makes <paramref name="dayId"/> the open day of the register (SQL, the state row's <c>OpenDayId</c>).</summary>
    public static Task SetOpenDayAsync(KilianFactory factory, Guid registerId, Guid? dayId) =>
        ExecuteAsync(factory, "UPDATE RegisterStates SET OpenDayId = @d WHERE RegisterId = @r", ("@r", registerId), ("@d", (object?)dayId ?? DBNull.Value));

    /// <summary>Sets the cash balance of the register (SQL), for tests that need cash before the sale.</summary>
    public static Task SetBalanceAsync(KilianFactory factory, Guid registerId, decimal balance) =>
        ExecuteAsync(factory, "UPDATE RegisterStates SET Balance = @b WHERE RegisterId = @r", ("@r", registerId), ("@b", balance));

    /// <summary>Activates or deactivates the register (SQL).</summary>
    public static Task SetRegisterActiveAsync(KilianFactory factory, Guid registerId, bool isActive) =>
        ExecuteAsync(factory, "UPDATE Registers SET IsActive = @a WHERE Id = @r", ("@r", registerId), ("@a", isActive));

    /// <summary>Activates or deactivates the article (SQL).</summary>
    public static Task SetArticleActiveAsync(KilianFactory factory, Guid articleId, bool isActive) =>
        ExecuteAsync(factory, "UPDATE Articles SET IsActive = @a WHERE Id = @id", ("@id", articleId), ("@a", isActive));

    /// <summary>Renames the article (SQL), for tests that check a copy taken at finalize.</summary>
    public static Task RenameArticleAsync(KilianFactory factory, Guid articleId, string name) =>
        ExecuteAsync(factory, "UPDATE Articles SET Name = @name WHERE Id = @id", ("@id", articleId), ("@name", name));

    /// <summary>Deletes the article (SQL); only for an article that no transaction refers to.</summary>
    public static Task DeleteArticleAsync(KilianFactory factory, Guid articleId) =>
        ExecuteAsync(factory, "DELETE FROM Articles WHERE Id = @id", ("@id", articleId));

    /// <summary>The proceeds account of the article's category (SQL).</summary>
    public static Task<Guid> ProceedsAccountOfArticleAsync(KilianFactory factory, Guid articleId) =>
        ScalarAsync<Guid>(
            factory,
            "SELECT c.ProceedsAccountId FROM Articles a JOIN Categories c ON c.Id = a.CategoryId WHERE a.Id = @id",
            ("@id", articleId));

    /// <summary>The register state row: balance, last number and turnover total (SQL).</summary>
    public static Task<(decimal Balance, int LastNumber, decimal Turnover)> StateAsync(KilianFactory factory, Guid registerId) =>
        ReadAsync<(decimal Balance, int LastNumber, decimal Turnover)>(
            factory,
            "SELECT Balance, LastNumber, TurnoverTotal FROM RegisterStates WHERE RegisterId = @r",
            async reader =>
            {
                Assert.True(await reader.ReadAsync(), "The register has no state row.");
                return (reader.GetDecimal(0), reader.GetInt32(1), reader.GetDecimal(2));
            },
            ("@r", registerId));

    /// <summary>The number of transactions recorded for the register (SQL).</summary>
    public static Task<int> CountTransactionsAsync(KilianFactory factory, Guid registerId) =>
        ScalarAsync<int>(factory, "SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r", ("@r", registerId));

    /// <summary>The number of finalized sale stock movements (type 4) whose source is the location (SQL).</summary>
    public static Task<int> CountSaleMovementsAsync(KilianFactory factory, Guid locationId) =>
        ScalarAsync<int>(factory, "SELECT COUNT(*) FROM StockMovements WHERE Type = 4 AND SourceLocationId = @l", ("@l", locationId));

    /// <summary>The stock of an article at a location: the sum of its ledger rows (SQL).</summary>
    public static Task<decimal> StockOfAsync(KilianFactory factory, Guid articleId, Guid locationId) =>
        ScalarAsync<decimal>(
            factory,
            "SELECT CAST(COALESCE(SUM(Delta), 0) AS decimal(18,3)) FROM StockEntries WHERE ArticleId = @a AND LocationId = @l",
            ("@a", articleId), ("@l", locationId));

    /// <summary>A finalized delivery of the article into the location, so the stock exists before a sale (through the 005 test helper).</summary>
    public static async Task<Guid> SeedStockAsync(KilianFactory factory, Guid articleId, Guid locationId, decimal quantity)
    {
        var vendorId = await ScalarAsync<Guid>(factory, "SELECT VendorId FROM Articles WHERE Id = @id", ("@id", articleId));
        return await new StockApi(factory).InsertFinalizedDelivery(vendorId, articleId, locationId, quantity);
    }

    /// <summary>
    /// Runs a query that returns one value (SQL). It is repeated when it is a deadlock victim (see <see cref="ReadAsync{T}"/>), so a
    /// batch that writes must be one transaction.
    /// </summary>
    public static Task<T> ScalarAsync<T>(KilianFactory factory, string sql, params (string Name, object Value)[] parameters) =>
        RetryDeadlockVictimAsync(async () =>
        {
            await using var connection = new SqlConnection(factory.ConnectionString);
            await connection.OpenAsync();
            await using var command = CreateCommand(connection, sql, parameters);
            return (T)(await command.ExecuteScalarAsync())!;
        });

    /// <summary>
    /// Runs a query of the test and maps its rows. SQL Server can choose such a read as the victim of a deadlock with a background
    /// worker of the app (error 1205); then it is run again, on a new connection, up to <see cref="ReadAttempts"/> times. The
    /// victim's transaction is rolled back, and <paramref name="map"/> starts from nothing each time. Every other error is passed on
    /// at once. Only the test's own reads come through here: a deadlock inside an API request still fails the test.
    /// </summary>
    private static Task<T> ReadAsync<T>(
        KilianFactory factory, string sql, Func<SqlDataReader, Task<T>> map, params (string Name, object Value)[] parameters) =>
        RetryDeadlockVictimAsync(async () =>
        {
            await using var connection = new SqlConnection(factory.ConnectionString);
            await connection.OpenAsync();
            await using var command = CreateCommand(connection, sql, parameters);
            await using var reader = await command.ExecuteReaderAsync();
            return await map(reader);
        });

    private static async Task<T> RetryDeadlockVictimAsync<T>(Func<Task<T>> read)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await read();
            }
            catch (SqlException exception) when (exception.Number == DeadlockVictim && attempt < ReadAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt));
            }
        }
    }

    private static SqlCommand CreateCommand(SqlConnection connection, string sql, (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    /// <summary>One stored register transaction (SQL row of <c>RegisterTransactions</c>).</summary>
    public sealed record TransactionRow(
        Guid Id,
        Guid RegisterId,
        int Number,
        byte Kind,
        Guid DayId,
        decimal Amount,
        decimal BalanceAfter,
        decimal? Subtotal,
        decimal? Total,
        decimal? Given,
        decimal? Change,
        decimal? TurnoverAfter,
        Guid? StockMovementId,
        Guid? CancelsTransactionId);

    /// <summary>One stored sale line (SQL row of <c>RegisterSaleLines</c>).</summary>
    public sealed record SaleLineRow(
        short Position,
        Guid ArticleId,
        string ArticleName,
        string? Ean,
        decimal Count,
        decimal UnitPrice,
        decimal LineDiscount,
        decimal DistributedDiscount,
        decimal LineTotal,
        decimal TaxRate,
        Guid TaxRateId,
        Guid AccountId);

    /// <summary>One stored tax total of a transaction (SQL row of <c>RegisterSaleTaxTotals</c>).</summary>
    public sealed record TaxTotalRow(Guid TaxRateId, decimal TaxRate, decimal Gross, decimal Net, decimal Tax);

    /// <summary>One stored stock movement header (SQL row of <c>StockMovements</c>).</summary>
    public sealed record MovementRow(byte Type, byte Status, Guid? ReasonId, Guid? SourceLocationId, DateTimeOffset? EffectiveAt);

    /// <summary>A transaction by its id (SQL).</summary>
    public static Task<TransactionRow> TransactionAsync(KilianFactory factory, Guid transactionId) =>
        ReadAsync(
            factory,
            "SELECT Id, RegisterId, Number, Kind, DayId, Amount, BalanceAfter, Subtotal, Total, Given, [Change], TurnoverAfter, " +
            "StockMovementId, CancelsTransactionId FROM RegisterTransactions WHERE Id = @id",
            async reader =>
            {
                Assert.True(await reader.ReadAsync(), $"No transaction {transactionId}.");
                return new TransactionRow(
                    reader.GetGuid(0),
                    reader.GetGuid(1),
                    reader.GetInt32(2),
                    reader.GetByte(3),
                    reader.GetGuid(4),
                    reader.GetDecimal(5),
                    reader.GetDecimal(6),
                    Optional<decimal>(reader, 7),
                    Optional<decimal>(reader, 8),
                    Optional<decimal>(reader, 9),
                    Optional<decimal>(reader, 10),
                    Optional<decimal>(reader, 11),
                    Optional<Guid>(reader, 12),
                    Optional<Guid>(reader, 13));
            },
            ("@id", transactionId));

    /// <summary>The id of the transaction with this number of the register (SQL).</summary>
    public static Task<Guid> TransactionIdOfNumberAsync(KilianFactory factory, Guid registerId, int number) =>
        ScalarAsync<Guid>(factory, "SELECT Id FROM RegisterTransactions WHERE RegisterId = @r AND Number = @n", ("@r", registerId), ("@n", number));

    /// <summary>The lines of a transaction in basket order (SQL).</summary>
    public static Task<List<SaleLineRow>> SaleLinesAsync(KilianFactory factory, Guid transactionId) =>
        ReadAsync(
            factory,
            "SELECT Position, ArticleId, ArticleName, Ean, [Count], UnitPrice, LineDiscount, DistributedDiscount, LineTotal, TaxRate, TaxRateId, AccountId " +
            "FROM RegisterSaleLines WHERE TransactionId = @t ORDER BY Position",
            async reader =>
            {
                var rows = new List<SaleLineRow>();
                while (await reader.ReadAsync())
                {
                    rows.Add(new SaleLineRow(
                        reader.GetInt16(0),
                        reader.GetGuid(1),
                        reader.GetString(2),
                        reader.IsDBNull(3) ? null : reader.GetString(3).TrimEnd(),
                        reader.GetDecimal(4),
                        reader.GetDecimal(5),
                        reader.GetDecimal(6),
                        reader.GetDecimal(7),
                        reader.GetDecimal(8),
                        reader.GetDecimal(9),
                        reader.GetGuid(10),
                        reader.GetGuid(11)));
                }

                return rows;
            },
            ("@t", transactionId));

    /// <summary>The tax totals of a transaction, by rate (SQL).</summary>
    public static Task<List<TaxTotalRow>> TaxTotalsAsync(KilianFactory factory, Guid transactionId) =>
        ReadAsync(
            factory,
            "SELECT TaxRateId, TaxRate, Gross, Net, Tax FROM RegisterSaleTaxTotals WHERE TransactionId = @t ORDER BY TaxRate",
            async reader =>
            {
                var rows = new List<TaxTotalRow>();
                while (await reader.ReadAsync())
                {
                    rows.Add(new TaxTotalRow(reader.GetGuid(0), reader.GetDecimal(1), reader.GetDecimal(2), reader.GetDecimal(3), reader.GetDecimal(4)));
                }

                return rows;
            },
            ("@t", transactionId));

    /// <summary>A stock movement header by id (SQL).</summary>
    public static Task<MovementRow> MovementAsync(KilianFactory factory, Guid movementId) =>
        ReadAsync(
            factory,
            "SELECT Type, Status, ReasonId, SourceLocationId, EffectiveAt FROM StockMovements WHERE Id = @m",
            async reader =>
            {
                Assert.True(await reader.ReadAsync(), $"No stock movement {movementId}.");
                return new MovementRow(
                    reader.GetByte(0),
                    reader.GetByte(1),
                    Optional<Guid>(reader, 2),
                    Optional<Guid>(reader, 3),
                    Optional<DateTimeOffset>(reader, 4));
            },
            ("@m", movementId));

    private static T? Optional<T>(SqlDataReader reader, int ordinal) where T : struct =>
        reader.IsDBNull(ordinal) ? null : (T)reader.GetValue(ordinal);
}
