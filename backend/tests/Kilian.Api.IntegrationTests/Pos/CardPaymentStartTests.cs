using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.SumUp;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Starting a card payment (feature 013, US1, T035; research R5): <c>POST /api/pos/registers/{id}/card-payment</c> checks the sale like
/// <c>recordSale</c>, keeps it on the server, sends the open amount to the terminal and records nothing yet; every refusal of 010 and of the
/// card checks is a 409 with its code; the cash part and the amount given are validated.
/// </summary>
public sealed class CardPaymentStartTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardPaymentStartTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private async Task<JsonElement> AssertRefusedAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        Assert.Equal(code, CardPaymentApi.Code(json));
        return json;
    }

    [Fact]
    public async Task ValidSale_Returns201Running_WithTheCheckoutInCents_AndRecordsNothing()
    {
        var setup = await _api.SeedAsync();
        var saleId = Guid.CreateVersion7();

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(saleId, setup.ArticleId, 47.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        var paymentId = json.GetProperty("id").GetGuid();
        Assert.Equal("running", json.GetProperty("status").GetString());
        Assert.True(json.GetProperty("active").GetBoolean());
        Assert.Equal(saleId, json.GetProperty("saleId").GetGuid());
        Assert.Equal(47.00m, json.GetProperty("total").GetDecimal());
        Assert.Equal(47.00m, json.GetProperty("amount").GetDecimal());
        Assert.Equal(0m, json.GetProperty("cashPart").GetDecimal());
        Assert.False(json.GetProperty("abortRequested").GetBoolean());
        Assert.Equal(setup.TerminalId, json.GetProperty("terminal").GetProperty("id").GetGuid());
        Assert.Equal(_factory.Time.GetUtcNow() + TimeSpan.FromSeconds(60), json.GetProperty("deadline").GetDateTimeOffset());

        // The basket is returned as sent so the screen can restore it.
        var basket = json.GetProperty("sale");
        Assert.Equal(setup.ArticleId, basket.GetProperty("lines")[0].GetProperty("articleId").GetGuid());

        var checkout = Assert.Single(_api.Fake.Calls, c => c.Operation == SumUpOperation.CreateCheckout && c.ReaderId == setup.ReaderId);
        Assert.Equal(4700L, checkout.Cents);
        Assert.Equal(paymentId.ToString(), checkout.ForeignTransactionId);

        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal((0m, 0, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        // No business day is begun by a start (it would stay behind when SumUp refuses); the sale gets today's day when it settles.
        Assert.Equal(DBNull.Value, await _api.Scalar<object>("SELECT DayId FROM CardPayments WHERE Id = @id", ("@id", paymentId)));
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM RegisterDays WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal("cb", await _api.Scalar<string>("SELECT CASE WHEN CheckoutId IS NOT NULL AND ClientTransactionId IS NOT NULL THEN 'cb' ELSE 'x' END FROM CardPayments WHERE Id = @id", ("@id", paymentId)));
    }

    [Fact]
    public async Task SameSaleId_AgainReturns200_WithTheSamePayment_AndNoSecondCheckout()
    {
        var setup = await _api.SeedAsync();
        var saleId = Guid.CreateVersion7();
        using var first = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(saleId, setup.ArticleId, 47.00m));
        var firstJson = await CardPaymentApi.ReadAsync(first);

        using var second = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(saleId, setup.ArticleId, 47.00m));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(firstJson.GetProperty("id").GetGuid(), (await CardPaymentApi.ReadAsync(second)).GetProperty("id").GetGuid());
        Assert.Equal(1, _api.CallCount(setup.ReaderId, SumUpOperation.CreateCheckout));
        Assert.Equal(1, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task SaleIdOfAnotherRegister_IsRefused_WithIdConflict()
    {
        var first = await _api.SeedAsync();
        var second = await _api.SeedAsync();
        var saleId = Guid.CreateVersion7();
        using var started = await _api.StartAsync(first.RegisterId, CardPaymentApi.StartBody(saleId, first.ArticleId, 5.00m));
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);

        using var response = await _api.StartAsync(second.RegisterId, CardPaymentApi.StartBody(saleId, second.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "idConflict");
    }

    [Fact]
    public async Task InactiveRegister_IsRefused_WithRegisterInactive_AndNoRow()
    {
        var setup = await _api.SeedAsync();
        await PosTestData.SetRegisterActiveAsync(_factory, setup.RegisterId, false);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "registerInactive");
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task DayClosedToday_IsRefused_WithDayClosed_AndNoRow()
    {
        var setup = await _api.SeedAsync();
        await PosTestData.SeedDayAsync(_factory, setup.RegisterId, PosTestData.Today(_factory), status: 2);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "dayClosed");
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
        Assert.DoesNotContain(_api.Fake.Calls, c => c.Operation == SumUpOperation.CreateCheckout);
    }

    [Fact]
    public async Task EarlierDayStillOpen_IsRefused_WithDayNotClosed_AndNoRow()
    {
        var setup = await _api.SeedAsync();
        var yesterday = PosTestData.Today(_factory).AddDays(-1);
        var day = await PosTestData.SeedDayAsync(_factory, setup.RegisterId, yesterday);
        await PosTestData.SetOpenDayAsync(_factory, setup.RegisterId, day);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        var json = await AssertRefusedAsync(response, "dayNotClosed");
        Assert.Equal(yesterday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), json.GetProperty("date").GetString());
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task DeactivatedArticle_IsRefused_WithArticleInactive_AndNoRow()
    {
        var setup = await _api.SeedAsync();
        await PosTestData.SetArticleActiveAsync(_factory, setup.ArticleId, false);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        var json = await AssertRefusedAsync(response, "articleInactive");
        Assert.Equal(setup.ArticleId, json.GetProperty("article").GetProperty("id").GetGuid());
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task DeletedArticle_IsRefused_WithArticleDeleted_AndNoRow()
    {
        var setup = await _api.SeedAsync();
        await PosTestData.DeleteArticleAsync(_factory, setup.ArticleId);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "articleDeleted");
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task RegisterWithoutTerminal_IsRefused_WithNoCardTerminal()
    {
        var setup = await _api.SeedAsync(assignTerminal: false);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "noCardTerminal");
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task InactiveTerminal_IsRefused_WithTerminalInactive()
    {
        var setup = await _api.SeedAsync();
        await PosTestData.ExecuteAsync(_factory, "UPDATE CardTerminals SET IsActive = 0 WHERE Id = @id", ("@id", setup.TerminalId));

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "terminalInactive");
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task SupportedTerminalWithTheLockOff_IsRefused_WithMenuLockInactive()
    {
        var setup = await _api.SeedAsync();
        await PosTestData.ExecuteAsync(_factory, "UPDATE CardTerminals SET MenuLockActive = 0 WHERE Id = @id", ("@id", setup.TerminalId));
        var calls = _api.CallCount(setup.ReaderId, SumUpOperation.SetMenuLock);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "menuLockInactive");
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
        Assert.Equal(calls, _api.CallCount(setup.ReaderId, SumUpOperation.SetMenuLock));
        var status = await _api.GetTerminalAsync(setup.RegisterId);
        Assert.Equal("lockInactive", status.GetProperty("terminal").GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("unsupported")]
    [InlineData("unknown")]
    public async Task TerminalWithoutProvenLockSupport_IsOnline_AndTheCardPaymentStarts(string support)
    {
        var setup = await _api.SeedAsync();
        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE CardTerminals SET MenuLockActive = 0, PinVersion = NULL, MenuLockSupport = @s WHERE Id = @id",
            ("@id", setup.TerminalId), ("@s", support));
        var status = await _api.GetTerminalAsync(setup.RegisterId);
        Assert.Equal("online", status.GetProperty("terminal").GetProperty("status").GetString());

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(0, _api.CallCount(setup.ReaderId, SumUpOperation.SetMenuLock));
    }

    [Fact]
    public async Task SupportedTerminalWithTheLockOn_Starts_WithoutALockRequest()
    {
        var setup = await _api.SeedAsync();

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(0, _api.CallCount(setup.ReaderId, SumUpOperation.SetMenuLock));
    }

    [Fact]
    public async Task OfflineReader_IsRefused_WithTerminalOffline_AndTheRowEndsFailed()
    {
        var setup = await _api.SeedAsync();
        _api.Fake.UpdateReader(setup.ReaderId, "OFFLINE", null, null);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "terminalOffline");
        Assert.Equal((byte)6, await _api.StatusOf(setup.RegisterId));
        Assert.Equal("terminalOffline", await _api.Scalar<string>("SELECT FailureCode FROM CardPayments WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
    }

    [Fact]
    public async Task BusyReader_IsRefused_WithTerminalBusy_AndTheRowEndsFailed()
    {
        var setup = await _api.SeedAsync();
        await _api.Fake.CreateCheckoutAsync(setup.ReaderId, new CheckoutRequest(500, "someone else", "x"), CancellationToken.None);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "terminalBusy");
        Assert.Equal((byte)6, await _api.StatusOf(setup.RegisterId));
        Assert.Equal("terminalBusy", await _api.Scalar<string>("SELECT FailureCode FROM CardPayments WHERE RegisterId = @r", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task SumUpDown_IsRefused_WithServiceUnavailable_AndTheRowEndsFailed()
    {
        var setup = await _api.SeedAsync();
        _api.Fake.InjectFailure(SumUpOperation.CreateCheckout, 503);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "serviceUnavailable");
        Assert.Equal((byte)6, await _api.StatusOf(setup.RegisterId));
        Assert.Equal("serviceUnavailable", await _api.Scalar<string>("SELECT FailureCode FROM CardPayments WHERE RegisterId = @r", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task AfterAFailedStart_TheRegisterCanStartAgain()
    {
        var setup = await _api.SeedAsync();
        _api.Fake.UpdateReader(setup.ReaderId, "OFFLINE", null, null);
        using var failed = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));
        Assert.Equal(HttpStatusCode.Conflict, failed.StatusCode);
        _api.Fake.UpdateReader(setup.ReaderId, "ONLINE", null, null);

        using var again = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task SecondStartOnTheSameRegister_WhileOneRuns_IsRefused_WithCardPaymentRunning()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "cardPaymentRunning");
        Assert.Equal(1, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task StartOnAnotherRegister_WhileTheSharedTerminalIsInUse_IsRefused_WithTerminalBusy()
    {
        var first = await _api.SeedAsync();
        var second = await _api.SeedSharingAsync(first);
        await _api.StartOkAsync(first, 47.00m);

        using var response = await _api.StartAsync(second.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), second.ArticleId, 5.00m));

        await AssertRefusedAsync(response, "terminalBusy");
        Assert.Equal(0, await _api.PaymentRows(second.RegisterId));
    }

    [Fact]
    public async Task UnknownRegister_Returns404()
    {
        var setup = await _api.SeedAsync();

        using var response = await _api.StartAsync(Guid.NewGuid(), CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task TotalNotPositive_Returns400()
    {
        var setup = await _api.SeedAsync();

        using var response = await _api.StartAsync(
            setup.RegisterId,
            CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m, count: -1m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("totalNotPositive", Errors(await CardPaymentApi.ReadAsync(response), "sale.lines"));
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }

    [Theory]
    [InlineData(-1.00, "negative")]
    [InlineData(1.005, "tooManyDecimals")]
    [InlineData(10.00, "notBelowTotal")]
    [InlineData(12.00, "notBelowTotal")]
    public async Task CashPart_IsValidated(double cashPart, string code)
    {
        var setup = await _api.SeedAsync();

        using var response = await _api.StartAsync(
            setup.RegisterId,
            CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 10.00m, cashPart: (decimal)cashPart));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await CardPaymentApi.ReadAsync(response), "cashPart"));
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
    }

    [Fact]
    public async Task MissingCashPart_Returns400_Required()
    {
        var setup = await _api.SeedAsync();
        var body = CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 10.00m);
        body.Remove("cashPart");

        using var response = await _api.StartAsync(setup.RegisterId, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await CardPaymentApi.ReadAsync(response), "cashPart"));
    }

    [Fact]
    public async Task Given_IsValidated_AgainstTheCashPart()
    {
        var setup = await _api.SeedAsync();

        using var withoutCash = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 10.00m, cashPart: 0m, given: 5.00m));
        using var below = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 10.00m, cashPart: 4.00m, given: 3.00m));

        Assert.Equal(HttpStatusCode.BadRequest, withoutCash.StatusCode);
        Assert.Equal(["notAllowed"], Errors(await CardPaymentApi.ReadAsync(withoutCash), "given"));
        Assert.Equal(HttpStatusCode.BadRequest, below.StatusCode);
        Assert.Equal(["belowCashPart"], Errors(await CardPaymentApi.ReadAsync(below), "given"));
    }

    [Fact]
    public async Task SplitStart_SendsOnlyTheOpenAmount_ToTheTerminal()
    {
        var setup = await _api.SeedAsync();

        using var response = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 20.00m, cashPart: 5.50m, given: 10.00m));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        Assert.Equal(14.50m, json.GetProperty("amount").GetDecimal());
        Assert.Equal(4.50m, json.GetProperty("change").GetDecimal());
        Assert.Equal(1450L, Assert.Single(_api.Fake.Calls, c => c.Operation == SumUpOperation.CreateCheckout).Cents);
    }

    [Fact]
    public async Task Anonymous_Returns401()
    {
        var setup = await _api.SeedAsync();

        using var response = await _api.StartAsync(
            setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 5.00m), Caller.Anonymous);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task NotJson_Returns415_AndAnArrayBody_Returns400()
    {
        var setup = await _api.SeedAsync();
        using var client = _factory.CreateClientAs(Caller.User);

        using var text = await client.PostAsync(CardPaymentApi.Url(setup.RegisterId), new StringContent("x", System.Text.Encoding.UTF8, "text/plain"));
        using var array = await client.PostAsync(CardPaymentApi.Url(setup.RegisterId), SaleApi.Content(new JsonArray()));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, text.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, array.StatusCode);
    }
}
