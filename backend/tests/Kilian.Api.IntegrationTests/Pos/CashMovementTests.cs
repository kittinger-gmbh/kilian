using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Deposits (Einlage) and withdrawals (Entnahme) of a register (FR-035, contract <c>recordCashMovement</c>, research R3/R5): the balance
/// changes by the amount, the number is taken from the register's sequence, a withdrawal above the balance is refused with
/// <c>insufficientCash</c>, the day rules and the register's state apply as to sales, a repeated client id answers 200 without a second
/// booking, and cash movements are not turnover (FR-033). Written before <c>CashMovementEndpoints</c> exists (T110): the endpoint answers 404
/// now, so every case that expects a booking or a validation code is red.
/// </summary>
public sealed class CashMovementTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public CashMovementTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private string CashUrl(Guid registerId) => $"/api/pos/registers/{registerId}/cash-movements";

    private static JsonObject Movement(Guid id, string kind, JsonNode? amount, JsonNode? reason) => new()
    {
        ["id"] = id.ToString(),
        ["kind"] = kind,
        ["amount"] = amount,
        ["reason"] = reason,
    };

    private static JsonObject Movement(Guid id, string kind, decimal amount, string reason) =>
        Movement(id, kind, JsonValue.Create(amount), JsonValue.Create(reason));

    private async Task<HttpResponseMessage> PostAsync(HttpClient client, Guid registerId, JsonNode body) =>
        await client.PostAsync(CashUrl(registerId), SaleApi.Content(body));

    /// <summary>A 400 with the field codes of the body (ValidationProblemDetails, <c>errors</c>).</summary>
    private static async Task<JsonElement> AssertValidationAsync(HttpResponseMessage response, string field, string code)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        var codes = json.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Contains(code, codes);
        return json;
    }

    /// <summary>A 409 with the expected <c>code</c>; returns the problem body for the members of the case.</summary>
    private static async Task<JsonElement> AssertRefusedAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(code, json.GetProperty("code").GetString());
        return json;
    }

    private static decimal Money(JsonElement element, string property) => element.GetProperty(property).GetDecimal();

    [Fact]
    public async Task Deposit_ChangesTheBalance_AndTakesTheNextNumber()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", 100.00m, "Wechselgeld"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(1, json.GetProperty("number").GetInt32());
        Assert.Equal("deposit", json.GetProperty("kind").GetString());
        Assert.Equal(100.00m, Money(json, "amount"));
        Assert.Equal(100.00m, Money(json, "balanceAfter"));
        Assert.Equal("Wechselgeld", json.GetProperty("reason").GetString());
        Assert.Equal(PosTestData.Today(_factory).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), json.GetProperty("businessDay").GetString());
        Assert.Equal((100.00m, 1, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task Withdrawal_ChangesTheBalance_NegativeAmount_AndTakesTheNextNumber()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", 100.00m, "Wechselgeld"))).StatusCode);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "withdrawal", 60.00m, "Bankeinzahlung"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(2, json.GetProperty("number").GetInt32());
        Assert.Equal("withdrawal", json.GetProperty("kind").GetString());
        Assert.Equal(-60.00m, Money(json, "amount"));
        Assert.Equal(40.00m, Money(json, "balanceAfter"));
        Assert.Equal((40.00m, 2, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task Withdrawal_AboveTheBalance_IsRefused_WithInsufficientCash_NamingTheBalance()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", 100.00m, "Wechselgeld"))).StatusCode);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "withdrawal", 150.00m, "Zu viel"));

        var json = await AssertRefusedAsync(response, "insufficientCash");
        Assert.Equal(100.00m, Money(json, "available"));
        Assert.Equal((100.00m, 1, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.Equal(1, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task Withdrawal_OfTheWholeBalance_LeavesZero()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 40.00m);
        using var client = _api.As(Caller.User);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "withdrawal", 40.00m, "Leer"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(0m, (await PosTestData.StateAsync(_factory, setup.RegisterId)).Balance);
    }

    [Fact]
    public async Task CashMovements_AreNotTurnover()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", 100.00m, "Wechselgeld"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "withdrawal", 40.00m, "Bank"))).StatusCode);

        Assert.Equal(0m, (await PosTestData.StateAsync(_factory, setup.RegisterId)).Turnover);
    }

    [Theory]
    [InlineData("0", "notPositive")]
    [InlineData("-5", "notPositive")]
    [InlineData("100000", "tooLarge")]
    [InlineData("1.001", "tooManyDecimals")]
    public async Task Amount_OutOfRule_IsRefused_WithItsCode(string amountJson, string code)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", JsonNode.Parse(amountJson), JsonValue.Create("Test")));

        await AssertValidationAsync(response, "amount", code);
        Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task Amount_Missing_IsRequired()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", null, JsonValue.Create("Test")));

        await AssertValidationAsync(response, "amount", "required");
    }

    [Fact]
    public async Task Reason_Missing_IsRequired()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", JsonValue.Create(10m), null));

        await AssertValidationAsync(response, "reason", "required");
    }

    [Fact]
    public async Task Reason_Empty_IsRequired()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", 10m, "   "));

        await AssertValidationAsync(response, "reason", "required");
    }

    [Fact]
    public async Task Reason_Above200Characters_IsTooLong()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", 10m, new string('x', 201)));

        await AssertValidationAsync(response, "reason", "tooLong");
    }

    [Fact]
    public async Task ClosedToday_IsRefused_WithDayClosed()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        await PosTestData.SeedDayAsync(_factory, setup.RegisterId, PosTestData.Today(_factory), status: 2);
        using var client = _api.As(Caller.User);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", 10m, "Test"));

        await AssertRefusedAsync(response, "dayClosed");
    }

    [Fact]
    public async Task EarlierDayStillOpen_IsRefused_WithDayNotClosed_NamingTheDay()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var yesterday = PosTestData.Today(_factory).AddDays(-1);
        var day = await PosTestData.SeedDayAsync(_factory, setup.RegisterId, yesterday);
        await PosTestData.SetOpenDayAsync(_factory, setup.RegisterId, day);
        using var client = _api.As(Caller.User);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", 10m, "Test"));

        var json = await AssertRefusedAsync(response, "dayNotClosed");
        Assert.Equal(yesterday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), json.GetProperty("date").GetString());
    }

    [Fact]
    public async Task InactiveRegister_IsRefused_WithRegisterInactive()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        await PosTestData.SetRegisterActiveAsync(_factory, setup.RegisterId, false);
        using var client = _api.As(Caller.User);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", 10m, "Test"));

        await AssertRefusedAsync(response, "registerInactive");
    }

    [Fact]
    public async Task RepeatedId_Answers200_WithoutASecondBooking()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);
        var id = Guid.CreateVersion7();
        var body = Movement(id, "deposit", 100.00m, "Wechselgeld");

        var first = await PostAsync(client, setup.RegisterId, body);
        var repeat = await PostAsync(client, setup.RegisterId, body);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(id, (await ArticleApi.ReadJson(repeat)).GetProperty("id").GetGuid());
        Assert.Equal((100.00m, 1, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.Equal(1, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task BodyAbove16Kb_IsRefused_With413()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);
        var body = Movement(Guid.CreateVersion7(), "deposit", 10m, new string('x', 20 * 1024));

        var response = await client.PostAsync(CashUrl(setup.RegisterId), new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Created)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task RecordCashMovement_ByCaller_NeedsPosSell(Caller caller, HttpStatusCode expected)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(caller);

        var response = await PostAsync(client, setup.RegisterId, Movement(Guid.CreateVersion7(), "deposit", 10m, "Test"));

        Assert.Equal(expected, response.StatusCode);
    }
}
