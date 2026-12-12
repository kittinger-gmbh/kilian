using Kilian.Api.Customers;
using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Customers;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Kilian.Api.IntegrationTests.Customers.CustomerApi;

namespace Kilian.Api.IntegrationTests.Maintenance;

/// <summary>
/// The retention sweep (feature 015, US5, FR-046a, FR-046b, SC-008, R1): on the day the three Vienna calendar years end a customer with
/// sales is anonymised and one without is deleted, the day before nothing happens; the history shows "automatisch" and holds no personal
/// data; a later sale restarts the period; a second run changes nothing; one failing customer does not stop the others. A fresh database
/// per test, because the sweep looks at every customer. Written before the sweep (T101): these tests fail until then.
/// </summary>
public sealed class RetentionSweepTests
{
    private static readonly DateTimeOffset DueDay = new(2029, 3, 14, 12, 0, 0, TimeSpan.Zero); // 3 years after KilianFactory.FixedNow (a Vienna date)
    private static readonly DateTimeOffset DayBefore = new(2029, 3, 13, 12, 0, 0, TimeSpan.Zero);
    private const string AnonymisedEvent = "13";

    private static async Task<Guid> Seed(KilianFactory factory, string firstName = "Anna", string lastName = "Muster", Kilian.Api.Customers.CustomerStatus status = Kilian.Api.Customers.CustomerStatus.Active) =>
        (await SeedWithCard(factory, firstName, lastName, null, status)).Id;

    private static KilianFactory NewFactory()
    {
        var factory = new KilianFactory();
        _ = factory.CreateClient(); // migrates the database
        return factory;
    }

    private static async Task<(RetentionSweepResult Result, CapturingLoggerProvider Logs)> SweepAsync(KilianFactory factory)
    {
        var logs = new CapturingLoggerProvider();
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(logs));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var result = await CustomerRetention.SweepAsync(db, factory.Time, loggers.CreateLogger("Kilian.Api.Maintenance"));
        return (result, logs);
    }

    private static Task<int> Rows(KilianFactory factory, Guid id) => Scalar<int>(factory, "SELECT COUNT(*) FROM Customers WHERE Id = @id", ("@id", id));

    private static Task<byte> StatusOf(KilianFactory factory, Guid id) => Scalar<byte>(factory, "SELECT Status FROM Customers WHERE Id = @id", ("@id", id));

    [Fact]
    public async Task OnTheDueDate_ACustomerWithSalesIsAnonymised_AndOneWithoutIsDeleted()
    {
        using var factory = NewFactory();
        var withSales = await Seed(factory, "Anna", "Mitumsatz");
        await CustomerTestData.SeedSaleForCustomerAsync(factory, withSales, recordedAt: KilianFactory.FixedNow);
        var without = await Seed(factory, "Bernd", "Ohneumsatz");
        factory.Time.SetUtcNow(DueDay);

        var (result, logs) = await SweepAsync(factory);

        Assert.Equal(new RetentionSweepResult(Anonymised: 1, Deleted: 1, Failed: 0), result);
        Assert.Equal((byte)CustomerStatus.Anonymised, await StatusOf(factory, withSales));
        Assert.Equal(0, await Rows(factory, without));
        Assert.Contains(logs.Entries, e => e.Text == "Retention 1 1" && e.Values["Anonymised"] == "1" && e.Values["Deleted"] == "1");
    }

    [Fact]
    public async Task TheDayBefore_NothingHappens()
    {
        using var factory = NewFactory();
        var withSales = await Seed(factory, "Anna", "Mitumsatz");
        await CustomerTestData.SeedSaleForCustomerAsync(factory, withSales, recordedAt: KilianFactory.FixedNow);
        var without = await Seed(factory, "Bernd", "Ohneumsatz");
        factory.Time.SetUtcNow(DayBefore);

        var (result, _) = await SweepAsync(factory);

        Assert.Equal(new RetentionSweepResult(0, 0, 0), result);
        Assert.Equal((byte)CustomerStatus.Active, await StatusOf(factory, withSales));
        Assert.Equal(1, await Rows(factory, without));
    }

    [Fact]
    public async Task TheDueDateIsAViennaDate_NotAUtcDate()
    {
        using var factory = NewFactory();
        var without = await Seed(factory, "Bernd", "Ohneumsatz");

        // 2029-03-13 23:30 UTC is already 14 March in Vienna (CET): due. 22:30 UTC is still 13 March: not yet.
        factory.Time.SetUtcNow(new DateTimeOffset(2029, 3, 13, 22, 30, 0, TimeSpan.Zero));
        Assert.Equal(0, (await SweepAsync(factory)).Result.Deleted);
        factory.Time.SetUtcNow(new DateTimeOffset(2029, 3, 13, 23, 30, 0, TimeSpan.Zero));
        Assert.Equal(1, (await SweepAsync(factory)).Result.Deleted);
        Assert.Equal(0, await Rows(factory, without));
    }

    [Fact]
    public async Task TheHistoryShowsTheSystemActor_AndNothingPersonalReachesTheHistoryOrTheLog()
    {
        using var factory = NewFactory();
        var lastName = "Geheim" + Guid.NewGuid().ToString("N");
        var id = await Seed(factory, "Anna", lastName);
        await CustomerTestData.SeedSaleForCustomerAsync(factory, id, recordedAt: KilianFactory.FixedNow);
        await PosTestData.ExecuteAsync(
            factory,
            "INSERT INTO HistoryEntries (EntityType, EntityId, Event, OccurredAt, ActorId, ActorName, Changes) VALUES (12, @id, 2, @at, 'u', 'Benutzer', @changes)",
            ("@id", id), ("@at", KilianFactory.FixedNow), ("@changes", $"[{{\"field\":\"lastName\",\"old\":null,\"new\":\"{lastName}\"}}]"));
        factory.Time.SetUtcNow(DueDay);

        var (_, logs) = await SweepAsync(factory);

        Assert.Equal(1, await Scalar<int>(factory, $"SELECT COUNT(*) FROM HistoryEntries WHERE EntityId = @id AND Event = {AnonymisedEvent} AND ActorId = 'system' AND ActorName = 'automatisch'", ("@id", id)));
        Assert.Equal(0, await Scalar<int>(factory, "SELECT COUNT(*) FROM HistoryEntries WHERE EntityId = @id AND Changes LIKE '%' + @needle + '%'", ("@id", id), ("@needle", lastName)));
        Assert.DoesNotContain(logs.Entries, e => e.Text.Contains(lastName) || e.Text.Contains("Anna"));
    }

    [Fact]
    public async Task ASaleAfterTheSweepWindow_RestartsThePeriod()
    {
        using var factory = NewFactory();
        var id = await Seed(factory, "Anna", "Treu");
        await CustomerTestData.SeedSaleForCustomerAsync(factory, id, recordedAt: KilianFactory.FixedNow);
        await CustomerTestData.SeedSaleForCustomerAsync(factory, id, recordedAt: new DateTimeOffset(2028, 6, 1, 10, 0, 0, TimeSpan.Zero));

        factory.Time.SetUtcNow(DueDay); // three years after the first sale, but only nine months after the last
        Assert.Equal(new RetentionSweepResult(0, 0, 0), (await SweepAsync(factory)).Result);
        Assert.Equal((byte)CustomerStatus.Active, await StatusOf(factory, id));

        factory.Time.SetUtcNow(new DateTimeOffset(2031, 6, 1, 10, 0, 0, TimeSpan.Zero));
        Assert.Equal(1, (await SweepAsync(factory)).Result.Anonymised);
    }

    [Fact]
    public async Task ASecondRun_ChangesNothing()
    {
        using var factory = NewFactory();
        var withSales = await Seed(factory);
        await CustomerTestData.SeedSaleForCustomerAsync(factory, withSales, recordedAt: KilianFactory.FixedNow);
        _ = await Seed(factory);
        factory.Time.SetUtcNow(DueDay);
        Assert.Equal(new RetentionSweepResult(1, 1, 0), (await SweepAsync(factory)).Result);
        var entries = await Scalar<int>(factory, "SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = 12");

        var (second, logs) = await SweepAsync(factory);

        Assert.Equal(new RetentionSweepResult(0, 0, 0), second);
        Assert.Equal(entries, await Scalar<int>(factory, "SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = 12"));
        Assert.Contains(logs.Entries, e => e.Text == "Retention 0 0");
    }

    [Fact]
    public async Task OneFailingCustomer_DoesNotStopTheOthers_AndIsCounted()
    {
        using var factory = NewFactory();
        var first = await Seed(factory, "Anna", "Eins");
        var failing = await Seed(factory, "Boris", "Zwei");
        var last = await Seed(factory, "Clara", "Drei");
        // Deleting the customer starts with its history: a trigger that refuses that delete makes exactly this customer fail.
        await PosTestData.ExecuteAsync(
            factory,
            "INSERT INTO HistoryEntries (EntityType, EntityId, Event, OccurredAt, ActorId, ActorName, Changes) VALUES (12, @id, 2, @at, 'u', 'Benutzer', '[]')",
            ("@id", failing), ("@at", KilianFactory.FixedNow));
        await PosTestData.ExecuteAsync(
            factory,
            $"CREATE TRIGGER TR_RetentionTestFailure ON HistoryEntries AFTER DELETE AS BEGIN IF EXISTS (SELECT 1 FROM deleted WHERE EntityId = '{failing}') THROW 50001, 'injected', 1; END");
        factory.Time.SetUtcNow(DueDay);

        var (result, logs) = await SweepAsync(factory);

        Assert.Equal(new RetentionSweepResult(Anonymised: 0, Deleted: 2, Failed: 1), result);
        Assert.True(result.HasFailures);
        Assert.Equal(0, await Rows(factory, first));
        Assert.Equal(1, await Rows(factory, failing));
        Assert.Equal(0, await Rows(factory, last));
        Assert.Contains(logs.Entries, e => e.Level == LogLevel.Error && e.Values.TryGetValue("CustomerId", out var logged) && logged == failing.ToString());
        Assert.DoesNotContain(logs.Entries, e => e.Text.Contains("Boris") || e.Text.Contains("Zwei"));
    }

    [Fact]
    public async Task AnAnonymisedCustomer_IsLeftAlone()
    {
        using var factory = NewFactory();
        var id = await Seed(factory, "x", "y", CustomerStatus.Anonymised);
        await CustomerTestData.SeedSaleForCustomerAsync(factory, id, recordedAt: KilianFactory.FixedNow);
        factory.Time.SetUtcNow(DueDay);

        var (result, _) = await SweepAsync(factory);

        Assert.Equal(new RetentionSweepResult(0, 0, 0), result);
        Assert.Equal(1, await Rows(factory, id));
    }
}
