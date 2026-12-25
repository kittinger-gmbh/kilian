using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The null receipt (feature 012, T084; spec US5, FR-016, FR-019; research R7): <c>POST /api/registers/{id}/special-receipts</c> with <c>kind: null</c> records a kind 6 transaction
/// without business day and with amount 0, never touching balance, turnover or <c>OpenDayId</c>, with no payment method and no card data. It works with a closed day and with a
/// missing closing of an earlier day, is signed and printed, and is refused before the start receipt and after the stop receipt. The inputs of the special receipt and of the cash
/// movement refuse unknown properties (<c>unknownProperty</c>).
/// </summary>
public sealed class NullReceiptTests : IDisposable
{
    private const string Special = "/api/registers/{0}/special-receipts";

    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory();
    private readonly PrinterApi _printers;

    public NullReceiptTests() => _printers = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    // ------------------------------------------------------------------ helpers

    private sealed record Reg(Guid Id, SeededPrinter Printer);

    /// <summary>A register in operation (the start receipt is posted and signed) with a ready receipt printer.</summary>
    private async Task<Reg> SeedInOperationAsync(byte status = 1)
    {
        var id = await FiscalTestData.SeedRegisterAsync(_factory, $"Kasse {Guid.NewGuid():N}");
        await FiscalTestData.FiscalizeAsync(_factory, id, status, FakeFiscalCloud.CashBoxIdentification, withPrinter: false);
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", id), ("@p", printer.Id));
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(printer.Id, true);
        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE FiscalSettings SET ScuRegisteredAt = SYSDATETIMEOFFSET(), ScuRegisteredById = @by, ScuRegisteredByName = N'Test'",
            ("@by", Guid.NewGuid()));
        if (status == 1)
        {
            using var start = await PostSpecial(id, Body("start"), Caller.Admin);
            Assert.Equal(HttpStatusCode.Created, start.StatusCode);
        }

        return new Reg(id, printer);
    }

    private static JsonObject Body(string kind, Guid? id = null) => new() { ["id"] = (id ?? Guid.CreateVersion7()).ToString(), ["kind"] = kind };

    private async Task<HttpResponseMessage> PostSpecial(Guid registerId, JsonNode body, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        return await client.PostAsync(string.Format(Special, registerId), SaleApi.Content(body));
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private Task<T> Scalar<T>(string sql, params (string, object)[] parameters) => PosTestData.ScalarAsync<T>(_factory, sql, parameters);

    private static async Task WaitFor(Func<Task<bool>> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            await Task.Delay(100);
        }
    }

    private async Task AssertRefused(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, (await Read(response)).GetProperty("code").GetString());
    }

    // ------------------------------------------------------------------ the null receipt

    [Fact]
    public async Task Null_RecordsKind6_WithAmountZero_WithoutDay_AndLeavesBalanceTurnoverAndOpenDayAlone()
    {
        var register = await SeedInOperationAsync();
        var day = await PosTestData.SeedDayAsync(_factory, register.Id, PosTestData.Today(_factory));
        await PosTestData.SetOpenDayAsync(_factory, register.Id, day);
        await PosTestData.SetBalanceAsync(_factory, register.Id, 50m);
        var before = await PosTestData.StateAsync(_factory, register.Id);
        var id = Guid.CreateVersion7();

        using var response = await PostSpecial(register.Id, Body("null", id));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Read(response);
        Assert.Equal(id, body.GetProperty("transactionId").GetGuid());
        Assert.Equal("null", body.GetProperty("kind").GetString());
        Assert.Equal(before.LastNumber + 1, body.GetProperty("number").GetInt32());
        Assert.Equal((byte)6, await Scalar<byte>("SELECT Kind FROM RegisterTransactions WHERE Id = @id", ("@id", id)));
        Assert.Equal(0m, await Scalar<decimal>("SELECT Amount FROM RegisterTransactions WHERE Id = @id", ("@id", id)));
        Assert.Equal(1, await Scalar<int>("SELECT CASE WHEN DayId IS NULL THEN 1 ELSE 0 END FROM RegisterTransactions WHERE Id = @id", ("@id", id)));
        Assert.Equal(1, await Scalar<int>(
            "SELECT CASE WHEN PaymentMethod IS NULL AND CardAmount IS NULL AND Given IS NULL AND Change IS NULL THEN 1 ELSE 0 END FROM RegisterTransactions WHERE Id = @id",
            ("@id", id)));
        var after = await PosTestData.StateAsync(_factory, register.Id);
        Assert.Equal(before.Balance, after.Balance);
        Assert.Equal(before.Turnover, after.Turnover);
        Assert.Equal(before.LastNumber + 1, after.LastNumber);
        Assert.Equal(day, await Scalar<Guid>("SELECT OpenDayId FROM RegisterStates WHERE RegisterId = @r", ("@r", register.Id)));
        var requestBody = JsonNode.Parse(await Scalar<string>("SELECT Body FROM FiscalRequests WHERE OperationId = @id", ("@id", id)))!.AsObject();
        Assert.Equal(0x4154_2000_0000_2000L, (long?)requestBody["ftReceiptCase"]);
    }

    [Fact]
    public async Task Null_IsAllowed_WhenTodaysDayIsClosed()
    {
        var register = await SeedInOperationAsync();
        var day = await PosTestData.SeedDayAsync(_factory, register.Id, PosTestData.Today(_factory), status: 2);

        using var response = await PostSpecial(register.Id, Body("null"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, await Scalar<int>("SELECT CASE WHEN OpenDayId IS NULL THEN 1 ELSE 0 END FROM RegisterStates WHERE RegisterId = @r", ("@r", register.Id)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterDays WHERE Id = @d AND Status = 2", ("@d", day)));
    }

    [Fact]
    public async Task Null_IsAllowed_WhileAnEarlierDayIsNotClosed()
    {
        var register = await SeedInOperationAsync();
        var yesterday = await PosTestData.SeedDayAsync(_factory, register.Id, PosTestData.Today(_factory).AddDays(-1));
        await PosTestData.SetOpenDayAsync(_factory, register.Id, yesterday);

        using var response = await PostSpecial(register.Id, Body("null"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(yesterday, await Scalar<Guid>("SELECT OpenDayId FROM RegisterStates WHERE RegisterId = @r", ("@r", register.Id)));
    }

    [Fact]
    public async Task Null_IsSignedAndPrinted_AndARepeatedIdAnswersTheSameReceipt()
    {
        var register = await SeedInOperationAsync();
        var id = Guid.CreateVersion7();

        using var first = await PostSpecial(register.Id, Body("null", id));
        using var repeat = await PostSpecial(register.Id, Body("null", id));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var body = await Read(first);
        Assert.Equal("signed", body.GetProperty("fiscal").GetProperty("status").GetString());
        var printId = body.GetProperty("receiptPrint").GetProperty("id").GetGuid();
        await WaitFor(async () => await Scalar<byte>("SELECT Outcome FROM ReceiptPrints WHERE Id = @id", ("@id", printId)) == 1);
        // The start receipt and the null receipt were printed.
        Assert.Equal(2, _factory.Services.GetRequiredService<FakeLabelConnector>().ReceiptsOf(register.Printer.Id).Count);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(id, (await Read(repeat)).GetProperty("transactionId").GetGuid());
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE Kind = 6 AND RegisterId = @r", ("@r", register.Id)));
    }

    [Fact]
    public async Task Null_BeforeTheStartReceipt_IsRefused_StartReceiptMissing()
    {
        var register = await SeedInOperationAsync(status: 1);
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET Status = 1 WHERE RegisterId = @r", ("@r", register.Id));

        using var response = await PostSpecial(register.Id, Body("null"));

        await AssertRefused(response, "startReceiptMissing");
    }

    [Fact]
    public async Task Null_AfterTheStopReceipt_IsRefused_RegisterStopped()
    {
        var register = await SeedInOperationAsync();
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET Status = 3 WHERE RegisterId = @r", ("@r", register.Id));

        using var response = await PostSpecial(register.Id, Body("null"));

        await AssertRefused(response, "registerStopped");
    }

    // ------------------------------------------------------------------ strict inputs

    [Fact]
    public async Task ASpecialReceiptBody_WithLinesOrAmount_IsRefused_UnknownProperty()
    {
        var register = await SeedInOperationAsync();
        var withLines = Body("null");
        withLines["lines"] = new JsonArray();
        var withAmount = Body("null");
        withAmount["amount"] = 5m;

        using var lines = await PostSpecial(register.Id, withLines);
        using var amount = await PostSpecial(register.Id, withAmount);

        Assert.Equal(HttpStatusCode.BadRequest, lines.StatusCode);
        Assert.Equal("unknownProperty", (await Read(lines)).GetProperty("errors").GetProperty("lines")[0].GetString());
        Assert.Equal(HttpStatusCode.BadRequest, amount.StatusCode);
        Assert.Equal("unknownProperty", (await Read(amount)).GetProperty("errors").GetProperty("amount")[0].GetString());
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE Kind = 6 AND RegisterId = @r", ("@r", register.Id)));
    }

    [Fact]
    public async Task ACashMovementBody_WithLines_IsRefused_UnknownProperty()
    {
        var register = await SeedInOperationAsync();
        var movement = new JsonObject
        {
            ["id"] = Guid.CreateVersion7().ToString(),
            ["kind"] = "deposit",
            ["amount"] = 5m,
            ["reason"] = "Test",
            ["lines"] = new JsonArray(),
        };
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.PostAsync($"/api/pos/registers/{register.Id}/cash-movements", SaleApi.Content(movement));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("unknownProperty", (await Read(response)).GetProperty("errors").GetProperty("lines")[0].GetString());
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE Kind = 3 AND RegisterId = @r", ("@r", register.Id)));
    }
}
