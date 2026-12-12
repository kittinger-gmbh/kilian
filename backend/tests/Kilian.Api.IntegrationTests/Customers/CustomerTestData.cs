using Kilian.Api.Customers;
using Kilian.Api.Data;
using Kilian.Api.DiscountLevels;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Customers;

/// <summary>
/// Seeds the customer fixtures directly in the database of a <see cref="KilianFactory"/> (feature 015, T008). Customers, card numbers and
/// discount levels are inserted through <see cref="KilianDbContext"/>; sales go through <see cref="PosTestData"/> and are then completed with
/// the customer snapshot in SQL, so the database's own CHECK constraints are what the test sees.
/// </summary>
public static class CustomerTestData
{
    private static int _nextCustomerNumber = 5000;
    private static int _nextProceedsNumber = 4600;
    private static int _nextAssetNumber = 2600;

    /// <summary>
    /// A customer (active by default). <paramref name="cardEan"/> also records the card in <c>CustomerCardNumbers</c>, as the application
    /// does. An anonymised customer keeps no personal data and no card (database CHECK).
    /// </summary>
    public static async Task<Guid> SeedCustomerAsync(
        KilianFactory factory,
        string firstName = "Anna",
        string lastName = "Muster",
        string? cardEan = null,
        Guid? discountLevelId = null,
        CustomerStatus status = CustomerStatus.Active,
        DateTimeOffset? lastSaleAt = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var anonymised = status == CustomerStatus.Anonymised;
        var createdAt = factory.Time.GetUtcNow();
        var customer = new Customer
        {
            Number = Interlocked.Increment(ref _nextCustomerNumber),
            Status = status,
            FirstName = anonymised ? null : firstName,
            LastName = anonymised ? null : lastName,
            Street = anonymised ? null : "Hauptstraße",
            HouseNumber = anonymised ? null : "5",
            Plz = anonymised ? null : "6020",
            Place = anonymised ? null : "Innsbruck",
            Email = anonymised ? null : "anna.muster@example.test",
            Phone = anonymised ? null : "+43 512 000000",
            DiscountLevelId = discountLevelId,
            CardEan = anonymised ? null : cardEan,
            CreatedAt = createdAt,
            LastSaleAt = lastSaleAt,
        };
        db.Set<Customer>().Add(customer);
        if (customer.CardEan is { } ean)
        {
            db.Set<CustomerCardNumber>().Add(new CustomerCardNumber
            {
                Ean = ean,
                CustomerId = customer.Id,
                Origin = CardNumberOrigin.Generated,
                IssuedAt = createdAt,
            });
        }

        await db.SaveChangesAsync();
        return customer.Id;
    }

    /// <summary>A discount level. The name is unique per database, so a generated name is used unless one is given.</summary>
    public static async Task<Guid> SeedDiscountLevelAsync(
        KilianFactory factory,
        decimal percent = 5m,
        string? name = null,
        bool isDefault = false)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var level = new DiscountLevel
        {
            Name = name ?? $"Stammkunde {Guid.NewGuid():N}",
            Percent = percent,
            IsDefault = isDefault,
        };
        db.Set<DiscountLevel>().Add(level);
        await db.SaveChangesAsync();
        return level.Id;
    }

    /// <summary>
    /// A sale of <paramref name="total"/> euros linked to the customer, with the snapshot the till takes (level name, percent, amount).
    /// <paramref name="recordedAt"/> moves the sale in time (retention tests); <c>LastSaleAt</c> of the customer is moved along, never back.
    /// </summary>
    public static async Task<Guid> SeedSaleForCustomerAsync(
        KilianFactory factory,
        Guid customerId,
        decimal total = 9.90m,
        DateTimeOffset? recordedAt = null,
        string levelName = "Stammkunde",
        decimal discountPercent = 0m,
        decimal discountAmount = 0m)
    {
        var at = recordedAt ?? factory.Time.GetUtcNow();
        var taxRate = await PosTestData.SeedTaxRateAsync(factory, 20m);
        var account = await PosTestData.SeedProceedsAccountAsync(factory, (short)Interlocked.Increment(ref _nextProceedsNumber), taxRate);
        await PosTestData.SeedArticleAsync(factory, account, $"Artikel {Guid.NewGuid():N}");
        var asset = await PosTestData.SeedAssetAccountAsync(factory, (short)Interlocked.Increment(ref _nextAssetNumber));
        var location = await PosTestData.SeedLocationAsync(factory, $"Lager {Guid.NewGuid():N}");
        var registerId = await PosTestData.SeedRegisterAsync(factory, location, asset, $"Kasse {Guid.NewGuid():N}");
        var dayId = await PosTestData.SeedDayAsync(factory, registerId, DateOnly.FromDateTime(at.UtcDateTime));
        var transactionId = await PosTestData.SeedTransactionAsync(factory, registerId, dayId, number: 1, total: total);

        // The snapshot columns are all set or all NULL (CHECK); CustomerId only for Sale and Cancellation.
        await PosTestData.ExecuteAsync(
            factory,
            "UPDATE RegisterTransactions SET CustomerId = @c, CustomerDiscountLevelName = @n, CustomerDiscountPercent = @p, " +
            "CustomerDiscountAmount = @a, RecordedAt = @at WHERE Id = @id",
            ("@id", transactionId), ("@c", customerId), ("@n", levelName), ("@p", discountPercent), ("@a", discountAmount), ("@at", at));
        await PosTestData.ExecuteAsync(
            factory,
            "UPDATE Customers SET LastSaleAt = CASE WHEN LastSaleAt IS NULL OR LastSaleAt < @at THEN @at ELSE LastSaleAt END WHERE Id = @c",
            ("@c", customerId), ("@at", at));
        return transactionId;
    }

    /// <summary>
    /// The cancellation of a linked sale (feature 015, US4): same register, day and customer snapshot as the sale, negated amounts, the
    /// next number of the register. Returns the cancellation's id.
    /// </summary>
    public static Task<Guid> SeedCancellationForCustomerAsync(KilianFactory factory, Guid saleId, DateTimeOffset? recordedAt = null) =>
        PosTestData.ExecuteInsertAsync(
            factory,
            "INSERT INTO RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, BalanceAfter, " +
            "Subtotal, Total, TurnoverAfter, CancelsTransactionId, CustomerId, CustomerDiscountLevelName, CustomerDiscountPercent, CustomerDiscountAmount) " +
            "SELECT @id, s.RegisterId, (SELECT ISNULL(MAX(n.Number), 0) + 1 FROM RegisterTransactions n WHERE n.RegisterId = s.RegisterId), 2, " +
            "s.DayId, @at, @by, 'Test', -s.Amount, 0, -s.Subtotal, -s.Total, 0, s.Id, s.CustomerId, s.CustomerDiscountLevelName, " +
            "s.CustomerDiscountPercent, s.CustomerDiscountAmount FROM RegisterTransactions s WHERE s.Id = @sale",
            ("@id", Guid.NewGuid()), ("@sale", saleId), ("@at", recordedAt ?? factory.Time.GetUtcNow()), ("@by", Guid.NewGuid()));
}
