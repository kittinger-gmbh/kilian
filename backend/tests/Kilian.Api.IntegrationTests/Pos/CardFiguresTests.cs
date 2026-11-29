using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Card payments in the overview and the day closing (feature 013, US5, T060; FR-032 to FR-034, research R5): the scenario day of the spec
/// (10,00 € cash, 25,00 € card, 5,00 € cash and 15,00 € card) shows cash and card separately, lists the card parts, compares the count with
/// cash only, and a closing stores the card figures in its snapshot. A closing snapshot written before the feature reads with zeros.
/// </summary>
public sealed class CardFiguresTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardFiguresTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static string OverviewUrl(Guid registerId) => $"/api/pos/registers/{registerId}/overview";

    private static string ClosingsUrl(Guid registerId) => $"/api/pos/registers/{registerId}/closings";

    private static JsonObject ClosingBody(decimal counted, int expectedLastNumber) => new()
    {
        ["counted"] = JsonValue.Create(counted),
        ["expectedLastNumber"] = JsonValue.Create(expectedLastNumber),
    };

    /// <summary>The scenario: a cash sale of 10,00 €, a card sale of 25,00 € and a split sale of 20,00 € (5,00 € cash, 15,00 € card).</summary>
    private async Task<CardPaymentApi.Setup> SeedScenarioAsync()
    {
        var setup = await _api.SeedAsync();
        using var client = _factory.CreateClientAs(Caller.User);

        var cash = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(setup.ArticleId, 1m, 10.00m)));
        Assert.Equal(HttpStatusCode.Created, cash.StatusCode);

        await _api.StartOkAsync(setup, 25.00m);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        var (card, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("succeeded", card.GetProperty("status").GetString());

        using var split = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 20.00m, cashPart: 5.00m));
        Assert.Equal(HttpStatusCode.Created, split.StatusCode);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        var (splitJson, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("succeeded", splitJson.GetProperty("status").GetString());
        return setup;
    }

    private async Task<JsonElement> GetJsonAsync(string url)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await CardPaymentApi.ReadAsync(response);
    }

    private static (string Method, int Count, decimal Total) Method(JsonElement element) =>
        (element.GetProperty("method").GetString()!, element.GetProperty("count").GetInt32(), element.GetProperty("total").GetDecimal());

    [Fact]
    public async Task Overview_ShowsCashAndCardSeparately_AndListsTheCardPayments()
    {
        var setup = await SeedScenarioAsync();
        var terminalName = await _api.Scalar<string>("SELECT Name FROM CardTerminals WHERE Id = @id", ("@id", setup.TerminalId));

        var json = await GetJsonAsync(OverviewUrl(setup.RegisterId));

        Assert.Equal(15.00m, json.GetProperty("balance").GetDecimal());
        var figures = json.GetProperty("day").GetProperty("figures");
        Assert.Equal(55.00m, figures.GetProperty("grossTurnover").GetDecimal());
        Assert.Equal(15.00m, figures.GetProperty("cashTurnover").GetDecimal());
        Assert.Equal(40.00m, figures.GetProperty("cardTurnover").GetDecimal());
        Assert.Equal(2, figures.GetProperty("cardCount").GetInt32());
        Assert.Equal(15.00m, figures.GetProperty("expectedBalance").GetDecimal());

        var methods = figures.GetProperty("paymentMethods").EnumerateArray().Select(Method).ToList();
        Assert.Equal(new[] { ("cash", 2, 15.00m), ("card", 2, 40.00m) }, methods.ToArray());

        var cardPayments = figures.GetProperty("cardPayments").EnumerateArray().ToList();
        Assert.Equal(2, cardPayments.Count);
        Assert.Equal(new[] { 2, 3 }, cardPayments.Select(p => p.GetProperty("number").GetInt32()).ToArray());
        Assert.Equal(new[] { 25.00m, 15.00m }, cardPayments.Select(p => p.GetProperty("amount").GetDecimal()).ToArray());
        Assert.All(cardPayments, p => Assert.Equal("sale", p.GetProperty("kind").GetString()));
        Assert.All(cardPayments, p => Assert.Equal(terminalName, p.GetProperty("terminalName").GetString()));
        Assert.All(cardPayments, p => Assert.StartsWith("FAKE", p.GetProperty("transactionCode").GetString()));
        Assert.All(cardPayments, p => Assert.NotEqual(default, p.GetProperty("recordedAt").GetDateTimeOffset()));
    }

    [Fact]
    public async Task Overview_TransactionsCarryThePaymentMethod()
    {
        var setup = await SeedScenarioAsync();

        var json = await GetJsonAsync(OverviewUrl(setup.RegisterId));

        var transactions = json.GetProperty("transactions").EnumerateArray().ToList();
        Assert.Equal(new[] { 3, 2, 1 }, transactions.Select(t => t.GetProperty("number").GetInt32()).ToArray());
        Assert.Equal(new[] { "cashAndCard", "card", "cash" }, transactions.Select(t => t.GetProperty("paymentMethod").GetString()).ToArray());
    }

    [Fact]
    public async Task Closing_StoresTheCardFiguresInItsSnapshot()
    {
        var setup = await SeedScenarioAsync();
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.PostAsync(ClosingsUrl(setup.RegisterId), SaleApi.Content(ClosingBody(15.00m, 3)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        var figures = json.GetProperty("figures");
        Assert.Equal(40.00m, figures.GetProperty("cardTurnover").GetDecimal());
        Assert.Equal(15.00m, figures.GetProperty("cashTurnover").GetDecimal());
        Assert.Equal(2, figures.GetProperty("cardCount").GetInt32());
        Assert.Equal(2, figures.GetProperty("cardPayments").GetArrayLength());

        var stored = await _api.Scalar<string>("SELECT Figures FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", setup.RegisterId));
        using var snapshot = JsonDocument.Parse(stored);
        Assert.Equal(40.00m, snapshot.RootElement.GetProperty("cardTurnover").GetDecimal());
        Assert.Equal(2, snapshot.RootElement.GetProperty("paymentMethods").GetArrayLength());
        Assert.Equal(2, snapshot.RootElement.GetProperty("cardPayments").GetArrayLength());
    }

    [Fact]
    public async Task ClosingSnapshotWrittenBeforeTheFeature_ReadsWithZeroCardFigures()
    {
        var setup = await _api.SeedAsync();
        var date = PosTestData.Today(_factory).AddDays(-2);
        var dayId = await PosTestData.SeedDayAsync(_factory, setup.RegisterId, date, status: 2);
        const string oldSnapshot = "{\"openingBalance\":0,\"salesCount\":1,\"grossTurnover\":9.90,\"returnsTotal\":0,\"cancellationsCount\":0," +
            "\"cancellationsTotal\":0,\"discountsTotal\":0,\"taxTotals\":[],\"deposits\":0,\"withdrawals\":0,\"expectedBalance\":9.90,\"lastNumber\":1}";
        await PosTestData.ExecuteInsertAsync(
            _factory,
            "INSERT INTO RegisterDayClosings (Id, DayId, RegisterId, Counted, Expected, LastNumber, Figures, ClosedAt, ClosedById, ClosedByName) " +
            "VALUES (@id, @d, @r, 9.90, 9.90, 1, @f, @c, @by, 'Test')",
            ("@id", Guid.NewGuid()), ("@d", dayId), ("@r", setup.RegisterId), ("@f", oldSnapshot),
            ("@c", DateTimeOffset.UtcNow), ("@by", Guid.NewGuid()));

        var json = await GetJsonAsync(ClosingsUrl(setup.RegisterId));

        var figures = json.GetProperty("items")[0].GetProperty("figures");
        Assert.Equal(9.90m, figures.GetProperty("grossTurnover").GetDecimal());
        Assert.Equal(0m, figures.GetProperty("cashTurnover").GetDecimal());
        Assert.Equal(0m, figures.GetProperty("cardTurnover").GetDecimal());
        Assert.Equal(0, figures.GetProperty("cardCount").GetInt32());
        Assert.Empty(figures.GetProperty("paymentMethods").EnumerateArray());
        Assert.Empty(figures.GetProperty("cardPayments").EnumerateArray());
    }
}
