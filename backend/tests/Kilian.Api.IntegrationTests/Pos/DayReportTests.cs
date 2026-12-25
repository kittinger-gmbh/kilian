using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Fiscal;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The day report (feature 012, T107; spec FR-029, research R25): <c>closeDay</c> with <c>printReport</c> and <c>denominations</c> stores the non-zero counts, refuses a wrong sum or an unknown value
/// with 400 and closes nothing, prints a <c>Receipt</c> job named <c>KILIAN &lt;jobId&gt; T &lt;Datum&gt; &lt;Kassa&gt;</c> on the register's printer only and writes no <c>ReceiptPrints</c> row, reports
/// <c>failed</c> without undoing the closing when the printer is unavailable or missing; <c>printDayReport</c> prints a closed day again (404 for an open day, 409 <c>noReceiptPrinter</c>);
/// a monthly receipt recorded by the closing is named in <c>periodReceipt</c>. E2E host with the stand-in middleware and connector.
/// </summary>
public sealed class DayReportTests : IDisposable
{
    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: false);
    private readonly PrinterApi _printers;

    public DayReportTests() => _printers = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private sealed record Setup(Guid RegisterId, SeededPrinter Printer, Guid ArticleId, string RegisterName);

    private async Task<Setup> SeedAsync(bool connectPrinter = true, bool withPrinter = true)
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        if (withPrinter)
        {
            await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", register.RegisterId), ("@p", printer.Id));
        }
        else
        {
            await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = NULL WHERE Id = @r", ("@r", register.RegisterId));
        }

        if (connectPrinter)
        {
            await _printers.ReportState(printer, PrinterReportedStatus.Ready);
            _printers.SetConnected(printer.Id, true);
        }

        var name = await Scalar<string>("SELECT Name FROM Registers WHERE Id = @r", ("@r", register.RegisterId));
        return new Setup(register.RegisterId, printer, await SaleApi.SeedArticleAsync(_factory, 20m), name);
    }

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    private FakeLabelConnector Connector() => _factory.Services.GetRequiredService<FakeLabelConnector>();

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private async Task SellAsync(Setup setup, decimal price = 9.90m)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(setup.ArticleId, 1, price)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<HttpResponseMessage> CloseAsync(Setup setup, bool? printReport, JsonNode? denominations = null, decimal? counted = null)
    {
        var (balance, _, _) = await PosTestData.StateAsync(_factory, setup.RegisterId);
        var last = await Scalar<int>(
            "SELECT ISNULL(MAX(t.Number), 0) FROM RegisterTransactions t JOIN RegisterDays d ON d.Id = t.DayId WHERE t.RegisterId = @r AND d.Status = 1",
            ("@r", setup.RegisterId));
        var body = new JsonObject { ["counted"] = counted ?? balance, ["expectedLastNumber"] = last };
        if (printReport is { } print)
        {
            body["printReport"] = print;
        }

        if (denominations is not null)
        {
            body["denominations"] = denominations;
        }

        using var client = _factory.CreateClientAs(Caller.User);
        return await client.PostAsync($"/api/pos/registers/{setup.RegisterId}/closings", SaleApi.Content(body));
    }

    private static JsonArray Denominations(params (decimal Value, int Count)[] rows)
    {
        var array = new JsonArray();
        foreach (var (value, count) in rows)
        {
            array.Add(new JsonObject { ["value"] = value, ["count"] = count });
        }

        return array;
    }

    private Task<int> ClosingCount(Guid registerId) => Scalar<int>("SELECT COUNT(*) FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", registerId));

    // ------------------------------------------------------------------ denominations

    [Fact]
    public async Task TheClosing_StoresTheNonZeroCounts_OfTheDenominations()
    {
        var setup = await SeedAsync();
        await SellAsync(setup, 9.90m);
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 70.50m);

        using var response = await CloseAsync(
            setup,
            printReport: false,
            Denominations((50m, 1), (20m, 0), (10m, 2), (0.5m, 1)),
            counted: 70.50m);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var stored = JsonDocument.Parse(await Scalar<string>("SELECT Denominations FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", setup.RegisterId))).RootElement;
        Assert.Equal([50m, 10m, 0.5m], stored.EnumerateArray().Select(e => e.GetProperty("value").GetDecimal()).ToArray());
        Assert.Equal([1, 2, 1], stored.EnumerateArray().Select(e => e.GetProperty("count").GetInt32()).ToArray());
        Assert.Equal(JsonValueKind.Null, (await Read(response)).GetProperty("dayReport").ValueKind);
    }

    [Fact]
    public async Task AClosingWithoutDenominations_StoresNone()
    {
        var setup = await SeedAsync();
        await SellAsync(setup);

        using var response = await CloseAsync(setup, printReport: null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterDayClosings WHERE RegisterId = @r AND Denominations IS NULL", ("@r", setup.RegisterId)));
        Assert.Empty(Connector().ReceiptsOf(setup.Printer.Id));
    }

    [Theory]
    [InlineData("sumMismatch")]
    [InlineData("invalidValue")]
    [InlineData("invalidCount")]
    public async Task ABadDenominationList_Is400_AndNothingIsClosed(string error)
    {
        var setup = await SeedAsync();
        await SellAsync(setup);
        var (balance, _, _) = await PosTestData.StateAsync(_factory, setup.RegisterId);
        var list = error switch
        {
            "sumMismatch" => Denominations((10m, 1)),
            "invalidValue" => Denominations((3m, 1)),
            _ => Denominations((1m, 10000)),
        };

        using var response = await CloseAsync(setup, printReport: true, list, counted: balance);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await Read(response)).GetProperty("errors").GetProperty("denominations");
        Assert.Equal(error, errors[0].GetString());
        Assert.Equal(0, await ClosingCount(setup.RegisterId));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterStates WHERE RegisterId = @r AND OpenDayId IS NOT NULL", ("@r", setup.RegisterId)));
        Assert.Empty(Connector().ReceiptsOf(setup.Printer.Id));
    }

    // ------------------------------------------------------------------ printing

    [Fact]
    public async Task PrintReport_SendsAReceiptJobNamedForTheDay_ToTheRegistersPrinterOnly_AndWritesNoReceiptPrintsRow()
    {
        var setup = await SeedAsync();
        var other = await SeedAsync();
        await SellAsync(setup);

        using var response = await CloseAsync(setup, printReport: true);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Read(response);
        Assert.Equal("sent", body.GetProperty("dayReport").GetProperty("outcome").GetString());
        var job = Assert.Single(Connector().ReceiptsOf(setup.Printer.Id));
        var date = DateOnly.FromDateTime(DateTime.Parse(body.GetProperty("date").GetString()!, CultureInfo.InvariantCulture)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Equal($"KILIAN {job.JobId:D} T {date} {setup.RegisterName}", job.DocumentName);
        Assert.Single(job.Pages);
        Assert.Empty(Connector().ReceiptsOf(other.Printer.Id));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM PrintJobs WHERE PrinterId = @p", ("@p", setup.Printer.Id)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints p JOIN RegisterTransactions t ON t.Id = p.TransactionId WHERE t.RegisterId = @r AND p.Outcome = 1 AND p.Automatic = 0", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task AnUnavailablePrinter_StillClosesTheDay_AndReportsFailed()
    {
        var setup = await SeedAsync(connectPrinter: false);
        await SellAsync(setup);

        using var response = await CloseAsync(setup, printReport: true);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var report = (await Read(response)).GetProperty("dayReport");
        Assert.Equal("failed", report.GetProperty("outcome").GetString());
        Assert.Equal("printerUnavailable", report.GetProperty("reason").GetString());
        Assert.Equal(1, await ClosingCount(setup.RegisterId));
        Assert.Empty(Connector().ReceiptsOf(setup.Printer.Id));
    }

    [Fact]
    public async Task ARegisterWithoutAReceiptPrinter_StillClosesTheDay_AndReportsFailed()
    {
        // A fiscalized register needs a receipt printer to sell; the printer is removed afterwards.
        var setup = await SeedAsync();
        await SellAsync(setup);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = NULL WHERE Id = @r", ("@r", setup.RegisterId));

        using var response = await CloseAsync(setup, printReport: true);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("failed", (await Read(response)).GetProperty("dayReport").GetProperty("outcome").GetString());
        Assert.Equal(1, await ClosingCount(setup.RegisterId));
    }

    // ------------------------------------------------------------------ printDayReport

    private async Task<HttpResponseMessage> ReprintAsync(Guid registerId, string date, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        return await client.PostAsync($"/api/pos/registers/{registerId}/closings/{date}/day-report-prints", content: null);
    }

    private async Task<string> CloseAndDateAsync(Setup setup, bool printReport = false, JsonNode? denominations = null, decimal? counted = null)
    {
        using var response = await CloseAsync(setup, printReport, denominations, counted);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Read(response)).GetProperty("date").GetString()!;
    }

    [Fact]
    public async Task PrintDayReport_PrintsTheStoredReportOfAClosedDayAgain_WithItsDenominations()
    {
        var setup = await SeedAsync();
        await SellAsync(setup, 9.90m);
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 20m);
        var date = await CloseAndDateAsync(setup, denominations: Denominations((10m, 2)), counted: 20m);

        using var response = await ReprintAsync(setup.RegisterId, date);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("sent", (await Read(response)).GetProperty("outcome").GetString());
        var job = Assert.Single(Connector().ReceiptsOf(setup.Printer.Id));
        Assert.Equal(setup.RegisterName, job.DocumentName[(job.DocumentName.IndexOf(" T ", StringComparison.Ordinal) + 3 + 11)..]);
    }

    [Fact]
    public async Task PrintDayReport_OfAnOpenDayOrAnUnknownOne_Is404()
    {
        var setup = await SeedAsync();
        await SellAsync(setup);
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        using var open = await ReprintAsync(setup.RegisterId, today);
        using var unknown = await ReprintAsync(setup.RegisterId, "2001-01-01");
        using var bad = await ReprintAsync(setup.RegisterId, "gestern");
        using var otherRegister = await ReprintAsync(Guid.NewGuid(), today);

        Assert.Equal(HttpStatusCode.NotFound, open.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, bad.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, otherRegister.StatusCode);
    }

    [Fact]
    public async Task PrintDayReport_WithoutAReceiptPrinter_Is409_AndWithAnUnavailableOneAnswers200Failed()
    {
        var setup = await SeedAsync();
        await SellAsync(setup);
        var date = await CloseAndDateAsync(setup);

        _printers.SetConnected(setup.Printer.Id, false);
        using var unavailable = await ReprintAsync(setup.RegisterId, date);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = NULL WHERE Id = @r", ("@r", setup.RegisterId));
        using var none = await ReprintAsync(setup.RegisterId, date);

        Assert.Equal(HttpStatusCode.OK, unavailable.StatusCode);
        Assert.Equal("printerUnavailable", (await Read(unavailable)).GetProperty("reason").GetString());
        Assert.Equal(HttpStatusCode.Conflict, none.StatusCode);
        Assert.Equal("noReceiptPrinter", (await Read(none)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task PrintDayReport_IsForBothRoles_NoRoleIs403_AnonymousIs401()
    {
        var setup = await SeedAsync();
        await SellAsync(setup);
        var date = await CloseAndDateAsync(setup);

        using var user = await ReprintAsync(setup.RegisterId, date, Caller.User);
        using var admin = await ReprintAsync(setup.RegisterId, date, Caller.Admin);
        using var noRole = await ReprintAsync(setup.RegisterId, date, Caller.NoRole);
        using var anonymous = await ReprintAsync(setup.RegisterId, date, Caller.Anonymous);

        Assert.Equal(HttpStatusCode.OK, user.StatusCode);
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noRole.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    // ------------------------------------------------------------------ the period receipt of the closing

    [Fact]
    public async Task AClosingOnTheLastDayOfAMonth_NamesItsMonthlyReceipt_InPeriodReceipt()
    {
        var setup = await SeedAsync();
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET LastPeriodReceiptMonth = '2027-10-01' WHERE RegisterId = @r", ("@r", setup.RegisterId));
        _factory.Time.SetUtcNow(DateTimeOffset.Parse("2027-11-30T11:00:00Z"));
        await SellAsync(setup);

        using var response = await CloseAsync(setup, printReport: null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var period = (await Read(response)).GetProperty("periodReceipt");
        Assert.Equal("monthly", period.GetProperty("kind").GetString());
        Assert.Equal("2027-11-01", period.GetProperty("month").GetString());
        Assert.Equal(
            period.GetProperty("transactionId").GetGuid(),
            await Scalar<Guid>("SELECT Id FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 7", ("@r", setup.RegisterId)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE Id = @p AND Automatic = 1", ("@p", period.GetProperty("receiptPrint").GetProperty("id").GetGuid())));
    }

    [Fact]
    public async Task AClosingOnTheLastDayOfDecember_NamesItsYearlyReceipt_AndAnOrdinaryClosingNone()
    {
        var ordinary = await SeedAsync();
        var setup = await SeedAsync();
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET LastPeriodReceiptMonth = '2027-11-01' WHERE RegisterId = @r", ("@r", setup.RegisterId));
        _factory.Time.SetUtcNow(DateTimeOffset.Parse("2028-12-15T11:00:00Z"));
        await SellAsync(ordinary);
        using var plain = await CloseAsync(ordinary, printReport: null);
        Assert.Equal(JsonValueKind.Null, (await Read(plain)).GetProperty("periodReceipt").ValueKind);

        _factory.Time.SetUtcNow(DateTimeOffset.Parse("2028-12-31T11:00:00Z"));
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET LastPeriodReceiptMonth = '2028-11-01' WHERE RegisterId = @r", ("@r", setup.RegisterId));
        await SellAsync(setup);
        using var response = await CloseAsync(setup, printReport: null);

        Assert.Equal("yearly", (await Read(response)).GetProperty("periodReceipt").GetProperty("kind").GetString());
    }
}
