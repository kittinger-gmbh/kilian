using System.Net;
using System.Text.Json;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.SumUp;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// A split payment between cash and card (feature 013, US4, T055; research R5): the cash part is entered first and the card charges exactly the
/// open amount; on success both parts are recorded (cash part on the balance and in <c>Amount</c>, card part in <c>CardAmount</c>), on decline
/// nothing is recorded. The cash part must be below the total and the amount handed over must not be below it.
/// </summary>
public sealed class CardPaymentSplitTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardPaymentSplitTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    [Fact]
    public async Task Start_SendsTheOpenAmount_AndStoresTheChange()
    {
        var setup = await _api.SeedAsync();

        using var response = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 47.30m, cashPart: 20.00m, given: 50.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        Assert.Equal(47.30m, json.GetProperty("total").GetDecimal());
        Assert.Equal(20.00m, json.GetProperty("cashPart").GetDecimal());
        Assert.Equal(27.30m, json.GetProperty("amount").GetDecimal());
        Assert.Equal(50.00m, json.GetProperty("given").GetDecimal());
        Assert.Equal(30.00m, json.GetProperty("change").GetDecimal());
        Assert.Equal(2730L, Assert.Single(_api.Fake.Calls, c => c.Operation == SumUpOperation.CreateCheckout).Cents);
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
    }

    [Fact]
    public async Task Success_RecordsCashPartOnTheBalance_AndCardPartOnTheTransaction()
    {
        var setup = await _api.SeedAsync();
        using var started = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 47.30m, cashPart: 20.00m, given: 50.00m));
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        _api.Advance(FakeSumUpClient.SuccessDelay);

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        var sale = json.GetProperty("sale");
        Assert.Equal("cashAndCard", sale.GetProperty("paymentMethod").GetString());
        Assert.Equal(20.00m, sale.GetProperty("amount").GetDecimal());
        Assert.Equal(27.30m, sale.GetProperty("cardAmount").GetDecimal());
        Assert.Equal(47.30m, sale.GetProperty("total").GetDecimal());
        Assert.Equal(50.00m, sale.GetProperty("given").GetDecimal());
        Assert.Equal(30.00m, sale.GetProperty("change").GetDecimal());
        Assert.Equal(27.30m, sale.GetProperty("card").GetProperty("amount").GetDecimal());
        Assert.Equal((20.00m, 1, 47.30m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
    }

    [Fact]
    public async Task CashPartNotBelowTheTotal_Returns400_NotBelowTotal()
    {
        var setup = await _api.SeedAsync();

        using var equal = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 47.30m, cashPart: 47.30m));
        using var above = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 47.30m, cashPart: 50.00m));

        Assert.Equal(HttpStatusCode.BadRequest, equal.StatusCode);
        Assert.Equal(["notBelowTotal"], Errors(await CardPaymentApi.ReadAsync(equal), "cashPart"));
        Assert.Equal(HttpStatusCode.BadRequest, above.StatusCode);
        Assert.Equal(["notBelowTotal"], Errors(await CardPaymentApi.ReadAsync(above), "cashPart"));
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task GivenBelowTheCashPart_Returns400_BelowCashPart()
    {
        var setup = await _api.SeedAsync();

        using var response = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 47.30m, cashPart: 20.00m, given: 19.99m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["belowCashPart"], Errors(await CardPaymentApi.ReadAsync(response), "given"));
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task GivenWithoutACashPart_Returns400_NotAllowed()
    {
        var setup = await _api.SeedAsync();

        using var response = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 47.30m, cashPart: 0m, given: 50.00m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notAllowed"], Errors(await CardPaymentApi.ReadAsync(response), "given"));
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task Decline_RecordsNothing_AndLeavesTheBalanceUnchanged()
    {
        var setup = await _api.SeedAsync();
        // The fake declines a card part of 11,00: 20,00 in cash and 11,00 on the card of a 31,00 sale.
        await _api.StartOkAsync(setup, 31.00m, cashPart: 20.00m);

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("failed", json.GetProperty("status").GetString());
        Assert.Equal("declined", json.GetProperty("failureCode").GetString());
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal((0m, 0, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
    }
}
