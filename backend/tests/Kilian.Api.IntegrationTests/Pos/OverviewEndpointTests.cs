using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Pos;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The register overview (<c>getRegisterOverview</c>, FR-036, contract) and the transaction details (<c>getRegisterTransaction</c>, FR-030e):
/// figures against a hand calculation, the expected balance, the <c>date</c> parameter, paging (50, newest first), refusals of bad
/// parameters, the cancellation links and the permissions. Cash movements are seeded with SQL.
/// </summary>
public sealed class OverviewEndpointTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public OverviewEndpointTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private static string OverviewUrl(Guid registerId, string query = "") => $"/api/pos/registers/{registerId}/overview{query}";

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private DateOnly Today => PosTestData.Today(_factory);

    /// <summary>Inserts a deposit or withdrawal on the day and moves the register's balance and last number (SQL).</summary>
    private static async Task SeedCashMovementAsync(KilianFactory factory, Guid registerId, Guid dayId, int number, TransactionKind kind, decimal amount)
    {
        var (balance, _, _) = await PosTestData.StateAsync(factory, registerId);
        await PosTestData.ExecuteInsertAsync(
            factory,
            "INSERT INTO RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, BalanceAfter, Reason) " +
            "VALUES (@id, @r, @n, @k, @d, SYSDATETIMEOFFSET(), @by, 'Test', @amount, @after, 'Test')",
            ("@id", Guid.NewGuid()), ("@r", registerId), ("@n", number), ("@k", (byte)kind), ("@d", dayId), ("@by", Guid.NewGuid()),
            ("@amount", amount), ("@after", balance + amount));
        await PosTestData.ExecuteAsync(
            factory,
            "UPDATE RegisterStates SET Balance = @b, LastNumber = @n WHERE RegisterId = @r",
            ("@r", registerId), ("@b", balance + amount), ("@n", number));
    }

    /// <summary>Inserts the cancellation of a sale on the day with the negated amount and moves the state (SQL).</summary>
    private static async Task SeedCancellationAsync(KilianFactory factory, Guid registerId, Guid dayId, int number, Guid saleId, decimal saleTotal)
    {
        var (balance, _, turnover) = await PosTestData.StateAsync(factory, registerId);
        await PosTestData.ExecuteInsertAsync(
            factory,
            "INSERT INTO RegisterTransactions (Id, RegisterId, Number, Kind, DayId, RecordedAt, RecordedById, RecordedByName, Amount, BalanceAfter, " +
            "Subtotal, Total, TurnoverAfter, CancelsTransactionId) " +
            "VALUES (@id, @r, @n, 2, @d, SYSDATETIMEOFFSET(), @by, 'Test', @amount, @after, @amount, @amount, @turnover, @cancels)",
            ("@id", Guid.NewGuid()), ("@r", registerId), ("@n", number), ("@d", dayId), ("@by", Guid.NewGuid()),
            ("@amount", -saleTotal), ("@after", balance - saleTotal), ("@turnover", turnover - saleTotal), ("@cancels", saleId));
        await PosTestData.ExecuteAsync(
            factory,
            "UPDATE RegisterStates SET Balance = @b, LastNumber = @n, TurnoverTotal = @t WHERE RegisterId = @r",
            ("@r", registerId), ("@b", balance - saleTotal), ("@n", number), ("@t", turnover - saleTotal));
    }

    /// <summary>
    /// The hand-calculated sale of the scenario: two candles (20 %) at 4,50 € with 1,00 € line discount and one cookbook (10 %) at 10,00 €,
    /// 10 % transaction discount (1,80 €). Total 16,20 €; per rate 20 %: gross 7,20 €, 10 %: gross 9,00 €.
    /// </summary>
    private static JsonObject ScenarioSale(Guid id, Guid candle, Guid book)
    {
        var sale = SaleApi.Sale(id, SaleApi.Line(candle, 2m, 4.50m, lineDiscount: 1.00m), SaleApi.Line(book, 1m, 10.00m));
        sale["discount"] = new JsonObject { ["kind"] = "percent", ["value"] = 10 };
        return sale;
    }

    [Fact]
    public async Task Overview_ShowsTheFiguresOfTheDay_MatchingTheHandCalculation()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Stumpenkerze"));
        var book = await SaleApi.SeedArticleAsync(_factory, 10m, SaleApi.UniqueName("Kochbuch"));
        using var client = _api.As(Caller.User);
        var sale = await SaleApi.RecordAsync(client, setup.RegisterId, ScenarioSale(Guid.CreateVersion7(), candle, book));
        Assert.Equal(HttpStatusCode.Created, sale.StatusCode);
        var returned = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, -1m, 4.50m)));
        Assert.Equal(HttpStatusCode.Created, returned.StatusCode);
        var dayId = await PosTestData.ScalarAsync<Guid>(_factory, "SELECT OpenDayId FROM RegisterStates WHERE RegisterId = @r", ("@r", setup.RegisterId));
        await SeedCashMovementAsync(_factory, setup.RegisterId, dayId, 3, TransactionKind.Deposit, 20.00m);
        await SeedCashMovementAsync(_factory, setup.RegisterId, dayId, 4, TransactionKind.Withdrawal, -10.00m);

        var response = await client.GetAsync(OverviewUrl(setup.RegisterId));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(21.70m, json.GetProperty("balance").GetDecimal());
        Assert.Equal("open", json.GetProperty("dayStatus").GetString());
        var day = json.GetProperty("day");
        Assert.Equal(Iso(Today), day.GetProperty("date").GetString());
        Assert.Equal("open", day.GetProperty("status").GetString());
        Assert.False(day.GetProperty("canReopen").GetBoolean());
        Assert.Equal(JsonValueKind.Null, day.GetProperty("closingId").ValueKind);

        var figures = day.GetProperty("figures");
        Assert.Equal(0.00m, figures.GetProperty("openingBalance").GetDecimal());
        Assert.Equal(2, figures.GetProperty("salesCount").GetInt32());
        Assert.Equal(11.70m, figures.GetProperty("grossTurnover").GetDecimal());
        Assert.Equal(-4.50m, figures.GetProperty("returnsTotal").GetDecimal());
        Assert.Equal(0, figures.GetProperty("cancellationsCount").GetInt32());
        Assert.Equal(0.00m, figures.GetProperty("cancellationsTotal").GetDecimal());
        Assert.Equal(2.80m, figures.GetProperty("discountsTotal").GetDecimal());
        Assert.Equal(20.00m, figures.GetProperty("deposits").GetDecimal());
        Assert.Equal(-10.00m, figures.GetProperty("withdrawals").GetDecimal());
        Assert.Equal(21.70m, figures.GetProperty("expectedBalance").GetDecimal());
        Assert.Equal(4, figures.GetProperty("lastNumber").GetInt32());

        // Tax totals per rate, ordered by rate: 10 % (gross 9,00 €) and 20 % (gross 7,20 € − 4,50 € = 2,70 €).
        var taxTotals = figures.GetProperty("taxTotals").EnumerateArray().ToList();
        Assert.Equal(2, taxTotals.Count);
        Assert.Equal((10m, 9.00m, 8.18m, 0.82m), Tax(taxTotals[0]));
        Assert.Equal((20m, 2.70m, 2.25m, 0.45m), Tax(taxTotals[1]));

        // Transactions newest first, each with its number and kind; the sale shows its line count.
        Assert.Equal(4, json.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, json.GetProperty("page").GetInt32());
        var transactions = json.GetProperty("transactions").EnumerateArray().ToList();
        Assert.Equal(new[] { 4, 3, 2, 1 }, transactions.Select(t => t.GetProperty("number").GetInt32()).ToList());
        Assert.Equal(new[] { "withdrawal", "deposit", "sale", "sale" }, transactions.Select(t => t.GetProperty("kind").GetString()).ToList());
        Assert.Equal(2, transactions[3].GetProperty("lineCount").GetInt32());

        // Each receipt carries its total, returns and discounts; they add up to the day figures. Cash movements carry none.
        Assert.Equal((16.20m, 0.00m, 2.80m), Receipt(transactions[3]));
        Assert.Equal((-4.50m, -4.50m, 0.00m), Receipt(transactions[2]));
        Assert.Equal(JsonValueKind.Null, transactions[1].GetProperty("total").ValueKind);
        Assert.Equal(JsonValueKind.Null, transactions[1].GetProperty("returnsTotal").ValueKind);
        Assert.Equal(JsonValueKind.Null, transactions[1].GetProperty("discountsTotal").ValueKind);
    }

    private static (decimal Total, decimal Returns, decimal Discounts) Receipt(JsonElement element) =>
        (element.GetProperty("total").GetDecimal(), element.GetProperty("returnsTotal").GetDecimal(), element.GetProperty("discountsTotal").GetDecimal());

    private static (decimal Rate, decimal Gross, decimal Net, decimal Tax) Tax(JsonElement element) =>
        (element.GetProperty("taxRate").GetDecimal(), element.GetProperty("gross").GetDecimal(), element.GetProperty("net").GetDecimal(), element.GetProperty("tax").GetDecimal());

    [Fact]
    public async Task Overview_ForAnotherDay_ShowsThatDayOnly()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var yesterday = Today.AddDays(-1);
        var dayId = await PosTestData.SeedDayAsync(_factory, setup.RegisterId, yesterday, status: 2);
        await SeedCashMovementAsync(_factory, setup.RegisterId, dayId, 1, TransactionKind.Deposit, 50.00m);
        using var client = _api.As(Caller.User);

        var response = await client.GetAsync(OverviewUrl(setup.RegisterId, $"?date={Iso(yesterday)}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(50.00m, json.GetProperty("balance").GetDecimal());
        Assert.Equal("none", json.GetProperty("dayStatus").GetString());
        var day = json.GetProperty("day");
        Assert.Equal(Iso(yesterday), day.GetProperty("date").GetString());
        Assert.Equal("closed", day.GetProperty("status").GetString());
        Assert.False(day.GetProperty("canReopen").GetBoolean());
        Assert.Equal(50.00m, day.GetProperty("figures").GetProperty("deposits").GetDecimal());
        Assert.Equal(50.00m, day.GetProperty("figures").GetProperty("expectedBalance").GetDecimal());
        Assert.Equal(1, json.GetProperty("totalCount").GetInt32());
        Assert.Equal("deposit", json.GetProperty("transactions")[0].GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Overview_DateWithoutDay_HasNoDayAndNoTransactions()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);

        var response = await client.GetAsync(OverviewUrl(setup.RegisterId, $"?date={Iso(Today.AddDays(-2))}"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("day").ValueKind);
        Assert.Equal(0, json.GetProperty("totalCount").GetInt32());
        Assert.Empty(json.GetProperty("transactions").EnumerateArray());
    }

    [Theory]
    [InlineData("?date=2026-02-30", "date")]
    [InlineData("?date=yesterday", "date")]
    [InlineData("?page=0", "page")]
    [InlineData("?group=everything", "group")]
    public async Task Overview_InvalidParameter_Is400WithTheField(string query, string field)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);

        var response = await client.GetAsync(OverviewUrl(setup.RegisterId, query));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ArticleApi.ReadJson(response);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), $"No error for {field}.");
    }

    [Fact]
    public async Task Overview_Group_FiltersTheTransactionsAndTheirCount_NotTheFigures()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var dayId = await PosTestData.SeedDayAsync(_factory, setup.RegisterId, Today, status: 1);
        await PosTestData.SetOpenDayAsync(_factory, setup.RegisterId, dayId);
        await SeedCashMovementAsync(_factory, setup.RegisterId, dayId, 1, TransactionKind.Deposit, 20.00m);
        await SeedCashMovementAsync(_factory, setup.RegisterId, dayId, 2, TransactionKind.Withdrawal, -5.00m);
        await SeedCashMovementAsync(_factory, setup.RegisterId, dayId, 3, TransactionKind.Deposit, 1.00m);

        using var client = _api.As(Caller.User);
        var movements = await ArticleApi.ReadJson(await client.GetAsync(OverviewUrl(setup.RegisterId, "?group=cashMovements")));
        var receipts = await ArticleApi.ReadJson(await client.GetAsync(OverviewUrl(setup.RegisterId, "?group=receipts")));
        var all = await ArticleApi.ReadJson(await client.GetAsync(OverviewUrl(setup.RegisterId)));

        Assert.Equal(3, movements.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, movements.GetProperty("transactions").GetArrayLength());
        Assert.Equal(0, receipts.GetProperty("totalCount").GetInt32());
        Assert.Empty(receipts.GetProperty("transactions").EnumerateArray());
        Assert.Equal(3, all.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            all.GetProperty("day").GetProperty("figures").GetProperty("deposits").GetDecimal(),
            receipts.GetProperty("day").GetProperty("figures").GetProperty("deposits").GetDecimal());
    }

    [Fact]
    public async Task Overview_Transactions_NewestFirst_FiftyPerPage()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var dayId = await PosTestData.SeedDayAsync(_factory, setup.RegisterId, Today, status: 1);
        await PosTestData.SetOpenDayAsync(_factory, setup.RegisterId, dayId);
        for (var number = 1; number <= 55; number++)
        {
            await SeedCashMovementAsync(_factory, setup.RegisterId, dayId, number, TransactionKind.Deposit, 1.00m);
        }

        using var client = _api.As(Caller.User);
        var first = await ArticleApi.ReadJson(await client.GetAsync(OverviewUrl(setup.RegisterId)));
        var second = await ArticleApi.ReadJson(await client.GetAsync(OverviewUrl(setup.RegisterId, "?page=2")));

        Assert.Equal(55, first.GetProperty("totalCount").GetInt32());
        var firstNumbers = first.GetProperty("transactions").EnumerateArray().Select(t => t.GetProperty("number").GetInt32()).ToList();
        Assert.Equal(50, firstNumbers.Count);
        Assert.Equal(55, firstNumbers[0]);
        Assert.Equal(6, firstNumbers[^1]);
        Assert.Equal(2, second.GetProperty("page").GetInt32());
        var secondNumbers = second.GetProperty("transactions").EnumerateArray().Select(t => t.GetProperty("number").GetInt32()).ToList();
        Assert.Equal(new[] { 5, 4, 3, 2, 1 }, secondNumbers);

        // The day's last number is the closing's expected last number; the balance is the expected balance.
        var figures = first.GetProperty("day").GetProperty("figures");
        Assert.Equal(55, figures.GetProperty("lastNumber").GetInt32());
        Assert.Equal(55.00m, first.GetProperty("balance").GetDecimal());
        Assert.Equal(55.00m, figures.GetProperty("expectedBalance").GetDecimal());
    }

    [Fact]
    public async Task TransactionDetails_OfASale_ShowsLinesTaxTotalsAndTheCancellationLink()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m, SaleApi.UniqueName("Stumpenkerze"));
        var book = await SaleApi.SeedArticleAsync(_factory, 10m, SaleApi.UniqueName("Kochbuch"));
        var saleId = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        var sale = await SaleApi.RecordAsync(client, setup.RegisterId, ScenarioSale(saleId, candle, book));
        Assert.Equal(HttpStatusCode.Created, sale.StatusCode);
        var dayId = await PosTestData.ScalarAsync<Guid>(_factory, "SELECT OpenDayId FROM RegisterStates WHERE RegisterId = @r", ("@r", setup.RegisterId));
        await SeedCancellationAsync(_factory, setup.RegisterId, dayId, 2, saleId, 16.20m);
        var cancellationId = await PosTestData.TransactionIdOfNumberAsync(_factory, setup.RegisterId, 2);

        var details = await ArticleApi.ReadJson(await client.GetAsync(SaleApi.TransactionUrl(setup.RegisterId, saleId)));

        Assert.Equal("sale", details.GetProperty("kind").GetString());
        Assert.Equal(Iso(Today), details.GetProperty("businessDay").GetString());
        Assert.Equal(setup.RegisterId, details.GetProperty("register").GetProperty("id").GetGuid());
        Assert.Equal("cash", details.GetProperty("paymentMethod").GetString());
        Assert.Equal(18.00m, details.GetProperty("subtotal").GetDecimal());
        Assert.Equal(16.20m, details.GetProperty("total").GetDecimal());
        Assert.Equal(2, details.GetProperty("lineCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, details.GetProperty("cancels").ValueKind);
        var cancelledBy = details.GetProperty("cancelledBy");
        Assert.Equal(cancellationId, cancelledBy.GetProperty("id").GetGuid());
        Assert.Equal(2, cancelledBy.GetProperty("number").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, details.GetProperty("stockMovementId").ValueKind);

        var lines = details.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(2, lines.Count);
        Assert.StartsWith("Stumpenkerze", lines[0].GetProperty("articleName").GetString());
        Assert.Equal(2m, lines[0].GetProperty("count").GetDecimal());
        Assert.Equal(4.50m, lines[0].GetProperty("unitPrice").GetDecimal());
        Assert.Equal(1.00m, lines[0].GetProperty("lineDiscount").GetDecimal());
        Assert.Equal(0.80m, lines[0].GetProperty("distributedDiscount").GetDecimal());
        Assert.Equal(7.20m, lines[0].GetProperty("lineTotal").GetDecimal());
        Assert.Equal(20m, lines[0].GetProperty("taxRate").GetDecimal());
        Assert.Equal("proceeds", lines[0].GetProperty("account").GetProperty("kind").GetString());

        var taxTotals = details.GetProperty("taxTotals").EnumerateArray().ToList();
        Assert.Equal(2, taxTotals.Count);
        Assert.Equal((10m, 9.00m, 8.18m, 0.82m), Tax(taxTotals[0]));
        Assert.Equal((20m, 7.20m, 6.00m, 1.20m), Tax(taxTotals[1]));

        // The cancellation shows the link back and the negated amount.
        var cancellation = await ArticleApi.ReadJson(await client.GetAsync(SaleApi.TransactionUrl(setup.RegisterId, cancellationId)));
        Assert.Equal("cancellation", cancellation.GetProperty("kind").GetString());
        Assert.Equal(-16.20m, cancellation.GetProperty("amount").GetDecimal());
        Assert.Equal(saleId, cancellation.GetProperty("cancels").GetProperty("id").GetGuid());
        Assert.Equal(1, cancellation.GetProperty("cancels").GetProperty("number").GetInt32());
        Assert.Equal(JsonValueKind.Null, cancellation.GetProperty("cancelledBy").ValueKind);
    }

    [Fact]
    public async Task TransactionDetails_OfAnotherRegister_Is404()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var other = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        var saleId = Guid.CreateVersion7();
        using var client = _api.As(Caller.User);
        Assert.Equal(HttpStatusCode.Created, (await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(saleId, SaleApi.Line(candle, 1m, 4.50m)))).StatusCode);

        var response = await client.GetAsync(SaleApi.TransactionUrl(other.RegisterId, saleId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task Overview_ByCaller_NeedsPosSell(Caller caller, HttpStatusCode expected)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(caller);

        var response = await client.GetAsync(OverviewUrl(setup.RegisterId));

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Overview_OfAnUnknownRegister_Is404()
    {
        using var client = _api.As(Caller.User);

        var response = await client.GetAsync(OverviewUrl(Guid.CreateVersion7()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
