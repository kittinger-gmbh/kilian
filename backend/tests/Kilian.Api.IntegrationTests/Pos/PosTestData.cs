using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Kilian.Api.StockLocations;
using System.Runtime.ExceptionServices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Seeds the point-of-sale fixtures directly in the database of a <see cref="KilianFactory"/> (plan: the backend tests create registers
/// without the admin screens). Entities are inserted through <see cref="KilianDbContext"/>; rows whose constraints are what a test checks
/// are inserted with SQL so the test does not depend on the mapping.
/// </summary>
public static class PosTestData
{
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

        return await ExecuteInsertAsync(
            factory,
            "INSERT INTO TaxRates (Id, Percentage, IsActive) VALUES (@id, @p, 1)",
            ("@id", Guid.NewGuid()), ("@p", percentage));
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

    /// <summary>An open business day of a register (SQL).</summary>
    public static Task<Guid> SeedDayAsync(KilianFactory factory, Guid registerId, DateOnly date) =>
        ExecuteInsertAsync(
            factory,
            "INSERT INTO RegisterDays (Id, RegisterId, Date, OpenedAt, OpeningBalance, Status) " +
            "VALUES (@id, @r, @d, SYSDATETIMEOFFSET(), 0.00, 1)",
            ("@id", Guid.NewGuid()), ("@r", registerId), ("@d", date.ToDateTime(TimeOnly.MinValue)));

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
            "INSERT INTO RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, " +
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
}
