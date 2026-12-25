using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The day closing during a device failure (feature 012, T093; spec FR-019): before a closing with an open outage of kind device failure the closing tries a null receipt in its own
/// transaction, reports its outcome in <c>nullReceipt</c> and closes whatever came of it. A still failing device leaves the outage open (<c>failed</c>), a working one ends it
/// (<c>ended</c>). 013's refusal while a card payment runs comes first and attempts nothing; an "unreachable" outage and a register without an outage attempt nothing. E2E host with the stand-in
/// middleware, whose signing is switched with <c>PUT /api/test/middleware</c>.
/// </summary>
public sealed class DayClosingOutageTests : IDisposable
{
    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: false);
    private readonly PrinterApi _printers;
    private readonly FiscalApi _fiscal;

    public DayClosingOutageTests()
    {
        _printers = new PrinterApi(_factory);
        _fiscal = new FiscalApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    private static async Task WaitFor(Func<Task<bool>> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            await Task.Delay(100);
        }
    }

    private sealed record Setup(Guid RegisterId, Guid ArticleId);

    private async Task<Setup> SeedAsync()
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", register.RegisterId), ("@p", printer.Id));
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(printer.Id, true);
        return new Setup(register.RegisterId, await SaleApi.SeedArticleAsync(_factory, 20m));
    }

    private async Task SellAsync(Setup setup)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(setup.ArticleId, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    /// <summary>A sale while the middleware answers with a device failure: the stand-in connector signs it, the outage opens.</summary>
    private async Task<Guid> OpenDeviceFailureAsync(Setup setup)
    {
        await _fiscal.SetFakeFiscalCloudAsync("deviceFailed");
        await SellAsync(setup);
        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r AND EndedAt IS NULL AND Kind = 1", ("@r", setup.RegisterId)) == 1);
        return await Scalar<Guid>("SELECT Id FROM FiscalOutages WHERE RegisterId = @r", ("@r", setup.RegisterId));
    }

    private async Task<HttpResponseMessage> CloseAsync(Setup setup)
    {
        var (balance, _, _) = await PosTestData.StateAsync(_factory, setup.RegisterId);
        var last = await Scalar<int>(
            "SELECT ISNULL(MAX(t.Number), 0) FROM RegisterTransactions t JOIN RegisterDays d ON d.Id = t.DayId WHERE t.RegisterId = @r AND d.Status = 1",
            ("@r", setup.RegisterId));
        using var client = _factory.CreateClientAs(Caller.User);
        return await client.PostAsync($"/api/pos/registers/{setup.RegisterId}/closings", SaleApi.Content(new JsonObject { ["counted"] = balance, ["expectedLastNumber"] = last }));
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    [Fact]
    public async Task AClosingDuringADeviceFailure_TriesANullReceipt_ReportsItStillFailed_AndClosesAnyway()
    {
        var setup = await SeedAsync();
        var outage = await OpenDeviceFailureAsync(setup);

        using var response = await CloseAsync(setup);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Read(response);
        var nullReceipt = body.GetProperty("nullReceipt");
        Assert.Equal("failed", nullReceipt.GetProperty("outcome").GetString());
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 6 AND Id = @t", ("@r", setup.RegisterId), ("@t", nullReceipt.GetProperty("transactionId").GetGuid())));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE Id = @o AND EndedAt IS NULL", ("@o", outage)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterDays WHERE RegisterId = @r AND Status = 2", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task AClosingWhileTheDeviceWorksAgain_EndsTheOutageWithItsNullReceipt()
    {
        var setup = await SeedAsync();
        var outage = await OpenDeviceFailureAsync(setup);
        await _fiscal.SetFakeFiscalCloudAsync("ok");

        using var response = await CloseAsync(setup);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var nullReceipt = (await Read(response)).GetProperty("nullReceipt");
        Assert.Equal("ended", nullReceipt.GetProperty("outcome").GetString());
        Assert.Equal(nullReceipt.GetProperty("transactionId").GetGuid(), await Scalar<Guid>("SELECT EndedByTransactionId FROM FiscalOutages WHERE Id = @o", ("@o", outage)));
    }

    [Fact]
    public async Task AClosingWithARunningCardPayment_IsRefusedFirst_AndAttemptsNoNullReceipt()
    {
        var setup = await SeedAsync();
        await OpenDeviceFailureAsync(setup);
        await FiscalTestData.InsertCardPaymentAsync(_factory, setup.RegisterId, status: 2);

        using var response = await CloseAsync(setup);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("cardPaymentRunning", (await Read(response)).GetProperty("code").GetString());
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 6", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task AClosingWithoutAnOutage_AttemptsNoNullReceipt()
    {
        var setup = await SeedAsync();
        await SellAsync(setup);

        using var response = await CloseAsync(setup);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Read(response);
        Assert.True(!body.TryGetProperty("nullReceipt", out var none) || none.ValueKind == JsonValueKind.Null);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 6", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task AClosingDuringAnUnreachableOutage_AttemptsNoNullReceipt()
    {
        var setup = await SeedAsync();
        await SellAsync(setup);
        await PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO FiscalOutages (Id, RegisterId, Kind, StartedAt, AffectedCount) VALUES (NEWID(), @r, 2, SYSDATETIMEOFFSET(), 0)",
            ("@r", setup.RegisterId));

        using var response = await CloseAsync(setup);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 6", ("@r", setup.RegisterId)));
    }
}
