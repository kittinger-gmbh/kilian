using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The stop receipt (feature 012, T101/T102; spec Story 7, research R7): <c>kind: stop</c> needs <c>fiscal.manage</c> and the register's name (trimmed, ignoring case), no open day and no
/// running card payment; it records kind 9, signed and printed, and ends the register for good: inactive, fiscal status <c>Stopped</c>, every later recording, special receipt and card start
/// is <c>registerStopped</c>, reactivation is refused, and only now the FinanzOnline deregistration can be marked. E2E host with the stand-in middleware.
/// </summary>
public sealed class StopReceiptTests : IDisposable
{
    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: false);
    private readonly PrinterApi _printers;
    private readonly CardPaymentApi _card;

    public StopReceiptTests()
    {
        _printers = new PrinterApi(_factory);
        _card = new CardPaymentApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    private sealed record Setup(Guid RegisterId, string Name, Guid ArticleId);

    private async Task<Setup> SeedAsync()
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", register.RegisterId), ("@p", printer.Id));
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(printer.Id, true);
        var name = await Scalar<string>("SELECT Name FROM Registers WHERE Id = @r", ("@r", register.RegisterId));
        return new Setup(register.RegisterId, name, await SaleApi.SeedArticleAsync(_factory, 20m));
    }

    private async Task<HttpResponseMessage> StopAsync(Setup setup, string? confirmation, Guid? id = null, Caller caller = Caller.Admin)
    {
        var body = new JsonObject { ["id"] = (id ?? Guid.CreateVersion7()).ToString(), ["kind"] = "stop" };
        if (confirmation is not null)
        {
            body["confirmation"] = confirmation;
        }

        using var client = _factory.CreateClientAs(caller);
        return await client.PostAsync($"/api/registers/{setup.RegisterId}/special-receipts", SaleApi.Content(body));
    }

    private async Task SellAsync(Setup setup)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(setup.ArticleId, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task CloseDayAsync(Setup setup)
    {
        var (balance, _, _) = await PosTestData.StateAsync(_factory, setup.RegisterId);
        var last = await Scalar<int>(
            "SELECT ISNULL(MAX(t.Number), 0) FROM RegisterTransactions t JOIN RegisterDays d ON d.Id = t.DayId WHERE t.RegisterId = @r AND d.Status = 1",
            ("@r", setup.RegisterId));
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.PostAsync($"/api/pos/registers/{setup.RegisterId}/closings", SaleApi.Content(new JsonObject { ["counted"] = balance, ["expectedLastNumber"] = last }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private static async Task<string> CodeOf(HttpResponseMessage response) => (await Read(response)).GetProperty("code").GetString()!;

    private Task<int> StopReceipts(Guid registerId) => Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 9", ("@r", registerId));

    private async Task<Setup> StoppedAsync()
    {
        var setup = await SeedAsync();
        using var response = await StopAsync(setup, setup.Name);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return setup;
    }

    // ------------------------------------------------------------------ refusals

    [Fact]
    public async Task TheStopReceipt_NeedsFiscalManage()
    {
        var setup = await SeedAsync();

        using var response = await StopAsync(setup, setup.Name, caller: Caller.User);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, await StopReceipts(setup.RegisterId));
    }

    [Theory]
    [InlineData("Andere Kassa")]
    [InlineData("")]
    [InlineData(null)]
    public async Task AWrongOrMissingConfirmation_IsRefusedWithConfirmationMismatch(string? confirmation)
    {
        var setup = await SeedAsync();

        using var response = await StopAsync(setup, confirmation);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("confirmationMismatch", await CodeOf(response));
        Assert.Equal(0, await StopReceipts(setup.RegisterId));
        Assert.Equal((byte)2, await Scalar<byte>("SELECT Status FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task AnOpenDay_IsRefusedWithDayOpen()
    {
        var setup = await SeedAsync();
        await SellAsync(setup);

        using var response = await StopAsync(setup, setup.Name);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("dayOpen", await CodeOf(response));
        Assert.Equal(0, await StopReceipts(setup.RegisterId));
    }

    [Fact]
    public async Task ARunningCardPayment_IsRefusedWithCardPaymentRunning()
    {
        var setup = await SeedAsync();
        await FiscalTestData.InsertCardPaymentAsync(_factory, setup.RegisterId, status: 2);

        using var response = await StopAsync(setup, setup.Name);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("cardPaymentRunning", await CodeOf(response));
        Assert.Equal(0, await StopReceipts(setup.RegisterId));
    }

    // ------------------------------------------------------------------ the stop

    [Fact]
    public async Task TheStopReceipt_IsRecordedSignedAndPrinted_AndTheRegisterIsStoppedAndInactive()
    {
        var setup = await SeedAsync();
        await SellAsync(setup);
        await CloseDayAsync(setup);
        var (balanceBefore, _, _) = await PosTestData.StateAsync(_factory, setup.RegisterId);

        using var response = await StopAsync(setup, $"  {setup.Name.ToUpperInvariant()} ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Read(response);
        Assert.Equal("stop", body.GetProperty("kind").GetString());
        Assert.Equal("signed", body.GetProperty("fiscal").GetProperty("status").GetString());
        var id = body.GetProperty("transactionId").GetGuid();
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE Id = @id AND Kind = 9 AND DayId IS NULL AND Amount = 0", ("@id", id)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @id AND Automatic = 1", ("@id", id)));
        Assert.Equal((byte)3, await Scalar<byte>("SELECT Status FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(0, await Scalar<int>("SELECT CAST(IsActive AS int) FROM Registers WHERE Id = @r", ("@r", setup.RegisterId)));
        var (balanceAfter, _, _) = await PosTestData.StateAsync(_factory, setup.RegisterId);
        Assert.Equal(balanceBefore, balanceAfter);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM HistoryEntries WHERE EntityId = @r AND Changes LIKE '%stopReceipt%'", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task ARepeatedStop_WithTheSameId_AnswersTheStoredReceipt()
    {
        var setup = await SeedAsync();
        var id = Guid.CreateVersion7();
        using var first = await StopAsync(setup, setup.Name, id);

        using var repeat = await StopAsync(setup, setup.Name, id);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(1, await StopReceipts(setup.RegisterId));
    }

    [Fact]
    public async Task AnotherStop_IsRefusedAsRegisterStopped()
    {
        var setup = await StoppedAsync();

        using var response = await StopAsync(setup, setup.Name);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("registerStopped", await CodeOf(response));
        Assert.Equal(1, await StopReceipts(setup.RegisterId));
    }

    // ------------------------------------------------------------------ after the stop

    [Fact]
    public async Task AfterTheStop_EverySaleCashMovementAndSpecialReceiptIsRegisterStopped()
    {
        var setup = await StoppedAsync();
        using var client = _factory.CreateClientAs(Caller.User);
        using var admin = _factory.CreateClientAs(Caller.Admin);

        using var sale = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(setup.ArticleId, 1, 9.90m)));
        using var deposit = await client.PostAsync(
            $"/api/pos/registers/{setup.RegisterId}/cash-movements",
            SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString(), ["kind"] = "deposit", ["amount"] = 10m, ["reason"] = "Wechselgeld" }));
        using var nullReceipt = await client.PostAsync(
            $"/api/registers/{setup.RegisterId}/special-receipts",
            SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString(), ["kind"] = "null" }));
        using var start = await admin.PostAsync(
            $"/api/registers/{setup.RegisterId}/special-receipts",
            SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString(), ["kind"] = "start" }));

        foreach (var response in new[] { sale, deposit, nullReceipt, start })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("registerStopped", await CodeOf(response));
        }

        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 9", ("@r", setup.RegisterId)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind IN (1, 3, 5, 6)", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task AfterTheStop_ACardPaymentCannotStart()
    {
        var setup = await StoppedAsync();

        using var response = await _card.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 12.00m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("registerStopped", CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
    }

    [Fact]
    public async Task AStoppedRegister_CannotBeReactivated()
    {
        var setup = await StoppedAsync();
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var get = await admin.GetAsync($"/api/registers/{setup.RegisterId}");
        var etag = get.Headers.ETag!.Tag;
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/registers/{setup.RegisterId}/active") { Content = SaleApi.Content(new JsonObject { ["isActive"] = true }) };
        request.Headers.TryAddWithoutValidation("If-Match", etag);

        using var response = await admin.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("registerStopped", await CodeOf(response));
        Assert.Equal(0, await Scalar<int>("SELECT CAST(IsActive AS int) FROM Registers WHERE Id = @r", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task TheDeregistrationStep_IsAllowedOnlyAfterTheStop()
    {
        var setup = await SeedAsync();
        using var admin = _factory.CreateClientAs(Caller.Admin);

        using var before = await admin.PutAsync($"/api/registers/{setup.RegisterId}/fiscal/steps/fonDeregistered", content: null);
        using var stop = await StopAsync(setup, setup.Name);
        using var after = await admin.PutAsync($"/api/registers/{setup.RegisterId}/fiscal/steps/fonDeregistered", content: null);

        Assert.Equal(HttpStatusCode.Conflict, before.StatusCode);
        Assert.Equal("notStopped", await CodeOf(before));
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.Equal(JsonValueKind.Object, (await Read(after)).GetProperty("steps").GetProperty("fonDeregistered").ValueKind);
    }
}
