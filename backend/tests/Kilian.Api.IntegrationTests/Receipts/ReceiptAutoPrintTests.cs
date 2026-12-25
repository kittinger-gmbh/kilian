using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Fiscal;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Receipts;

/// <summary>
/// The automatic receipt print, started by the server (feature 012, T052, T059; research R23): every recording that must print (sale, cancellation, special receipt; not deposits and
/// withdrawals, research R25) inserts exactly one <c>ReceiptPrints</c> row (<c>Automatic</c>, <c>Original</c>, <c>Queued</c>, no job) in its own transaction and answers
/// <c>receiptPrint {id, outcome}</c>; the <c>ReceiptAutoPrinter</c> of any host claims it once (<c>WHERE Outcome = 4</c>), waits up to 3 s for the signature and prints the original, or, without
/// signature, an outage receipt plus its Zweitschrift (two pages of one job, T090); a row older than 2 minutes expires without a job; the recovery poll finds a row whose signal was lost; and
/// <c>GET …/receipt-prints/{printId}</c> reports the state. The recording host prints nothing in these tests unless said (<c>Receipts:AutoPrint:Enabled</c>), so the queued row can be seen.
/// </summary>
public sealed class ReceiptAutoPrintTests : IDisposable
{
    private readonly List<IDisposable> _disposables = [];
    private readonly KilianFactory _factory;
    private readonly PrinterApi _printers;
    private readonly FiscalApi _fiscal;

    public ReceiptAutoPrintTests()
    {
        _factory = FiscalApi.NewE2EFactory(autoPrint: false);
        _printers = new PrinterApi(_factory);
        _fiscal = new FiscalApi(_factory);
    }

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        _factory.Dispose();
    }

    // ------------------------------------------------------------------ helpers

    private sealed record Setup(Guid RegisterId, SeededPrinter Printer, Guid ArticleId);

    /// <summary>A register in operation whose receipt printer is a TSP143 with a certificate; connected and ready on the relay of <paramref name="hosts"/> (default: the recording host).</summary>
    private async Task<Setup> SeedAsync(bool connectPrinter = true, params WebApplicationFactory<Program>[] hosts)
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", register.RegisterId), ("@p", printer.Id));
        if (connectPrinter)
        {
            await _printers.ReportState(printer, PrinterReportedStatus.Ready);
            _printers.SetConnected(printer.Id, true);
            foreach (var host in hosts)
            {
                Connect(host, printer.Id);
            }
        }

        var article = await SaleApi.SeedArticleAsync(_factory, 20m);
        return new Setup(register.RegisterId, printer, article);
    }

    private static void Connect(WebApplicationFactory<Program> host, Guid printerId)
    {
        ((TestLabelRelay)host.Services.GetRequiredService<ILabelRelay>()).SetConnected(printerId, true);
        host.Services.GetRequiredService<PrinterPresence>().Invalidate(printerId);
    }

    /// <summary>A second host on the same database whose automatic printer is on (own relay, own fake printer).</summary>
    private WebApplicationFactory<Program> NewPrintingHost()
    {
        var host = _factory.WithWebHostBuilder(builder => builder.UseSetting("Receipts:AutoPrint:Enabled", "true"));
        _disposables.Add(host);
        _ = host.Services;
        return host;
    }

    private async Task<JsonElement> SellAsync(Setup setup, Guid? id = null, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id ?? Guid.CreateVersion7(), SaleApi.Line(setup.ArticleId, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Read(response);
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private Task<T> Scalar<T>(string sql, params (string, object)[] parameters) => PosTestData.ScalarAsync<T>(_factory, sql, parameters);

    private Task<byte> OutcomeOf(Guid printId) => Scalar<byte>("SELECT Outcome FROM ReceiptPrints WHERE Id = @id", ("@id", printId));

    private static async Task WaitFor(Func<Task<bool>> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            await Task.Delay(100);
        }
    }

    // ------------------------------------------------------------------ the queued row

    [Fact]
    public async Task Sale_InsertsExactlyOneQueuedAutomaticPrint_InItsTransaction_AndAnswersTheReceiptPrint()
    {
        var setup = await SeedAsync();

        var sale = await SellAsync(setup);

        var print = sale.GetProperty("receiptPrint");
        Assert.Equal("queued", print.GetProperty("outcome").GetString());
        var rows = await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t", ("@t", sale.GetProperty("id").GetGuid()));
        Assert.Equal(1, rows);
        var id = print.GetProperty("id").GetGuid();
        Assert.True(await Scalar<bool>("SELECT Automatic FROM ReceiptPrints WHERE Id = @id", ("@id", id)));
        Assert.Equal((byte)1, await Scalar<byte>("SELECT Variant FROM ReceiptPrints WHERE Id = @id", ("@id", id)));
        Assert.Equal((byte)4, await OutcomeOf(id));
        Assert.Equal(setup.Printer.Id, await Scalar<Guid>("SELECT PrinterId FROM ReceiptPrints WHERE Id = @id", ("@id", id)));
        Assert.Equal(1, await Scalar<int>("SELECT CASE WHEN JobId IS NULL THEN 1 ELSE 0 END FROM ReceiptPrints WHERE Id = @id", ("@id", id)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM PrintJobs WHERE PrinterId = @p", ("@p", setup.Printer.Id)));
    }

    [Fact]
    public async Task Cancellation_InsertsOneQueuedAutomaticPrint_OfItsOwn()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);

        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.PostAsync(
            $"{SaleApi.TransactionUrl(setup.RegisterId, sale.GetProperty("id").GetGuid())}/cancel",
            SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString() }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var cancellation = await Read(response);
        Assert.Equal("queued", cancellation.GetProperty("receiptPrint").GetProperty("outcome").GetString());
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t", ("@t", cancellation.GetProperty("id").GetGuid())));
        Assert.Equal(2, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE PrinterId = @p AND Automatic = 1 AND Outcome = 4", ("@p", setup.Printer.Id)));
    }

    [Theory]
    [InlineData("deposit")]
    [InlineData("withdrawal")]
    public async Task CashMovement_InsertsNoPrint_AndAnswersNullReceiptPrint(string kind)
    {
        var setup = await SeedAsync();
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 50m);

        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.PostAsync(
            $"/api/pos/registers/{setup.RegisterId}/cash-movements",
            SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString(), ["kind"] = kind, ["amount"] = 10m, ["reason"] = "Test" }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Read(response);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("receiptPrint").ValueKind);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE PrinterId = @p", ("@p", setup.Printer.Id)));

        // Signed like every transaction: the receipt exists (the stand-in middleware may have answered already).
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t", ("@t", body.GetProperty("id").GetGuid())));
        Assert.Contains(body.GetProperty("fiscal").GetProperty("status").GetString(), new[] { "pending", "signed" });
    }

    [Fact]
    public async Task ARepeatedSale_AnswersTheSameReceiptPrint_AndInsertsNoSecondRow()
    {
        var setup = await SeedAsync();
        var id = Guid.CreateVersion7();

        var first = await SellAsync(setup, id);
        using var client = _factory.CreateClientAs(Caller.User);
        using var again = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(setup.ArticleId, 1, 9.90m)));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(first.GetProperty("receiptPrint").GetProperty("id").GetGuid(), (await Read(again)).GetProperty("receiptPrint").GetProperty("id").GetGuid());
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t", ("@t", id)));
    }

    // ------------------------------------------------------------------ claiming

    [Fact]
    public async Task TwoHostsOnOneDatabase_ClaimAQueuedRowOnce_ProducingOnePrintJob()
    {
        var hostB = NewPrintingHost();
        var hostC = NewPrintingHost();
        var setup = await SeedAsync(true, hostB, hostC);

        var sale = await SellAsync(setup);
        var printId = sale.GetProperty("receiptPrint").GetProperty("id").GetGuid();

        await WaitFor(async () => await OutcomeOf(printId) == 1);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM PrintJobs WHERE PrinterId = @p", ("@p", setup.Printer.Id)));
        var printed = hostB.Services.GetRequiredService<FakeLabelConnector>().ReceiptsOf(setup.Printer.Id).Count
            + hostC.Services.GetRequiredService<FakeLabelConnector>().ReceiptsOf(setup.Printer.Id).Count;
        Assert.Equal(1, printed);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t", ("@t", sale.GetProperty("id").GetGuid())));
    }

    [Fact]
    public async Task TheRecoveryPoll_PicksUpARowWhoseSignalWasLost()
    {
        // The recording host (printer off) never signals a host that prints; the second host has no channel message and finds the row by its poll.
        var hostB = NewPrintingHost();
        var setup = await SeedAsync(true, hostB);

        var sale = await SellAsync(setup);

        await WaitFor(async () => await OutcomeOf(sale.GetProperty("receiptPrint").GetProperty("id").GetGuid()) == 1);
        Assert.Single(hostB.Services.GetRequiredService<FakeLabelConnector>().ReceiptsOf(setup.Printer.Id));
    }

    // ------------------------------------------------------------------ signature and outage

    [Fact]
    public async Task WithTheSignatureAfterOneSecond_ItPrintsTheOriginalWithTheBelegnummer()
    {
        var hostB = NewPrintingHost();
        var setup = await SeedAsync(true, hostB);
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");

        var sale = await SellAsync(setup);
        await Task.Delay(1000);
        await _fiscal.SetFakeFiscalCloudAsync("ok");

        var printId = sale.GetProperty("receiptPrint").GetProperty("id").GetGuid();
        await WaitFor(async () => await OutcomeOf(printId) == 1);
        var receipt = Assert.Single(hostB.Services.GetRequiredService<FakeLabelConnector>().ReceiptsOf(setup.Printer.Id));
        Assert.Contains(" B ft", receipt.DocumentName);
        Assert.Equal((byte)1, await Scalar<byte>("SELECT Variant FROM ReceiptPrints WHERE Id = @id", ("@id", printId)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND OutageReceiptAt IS NOT NULL", ("@t", sale.GetProperty("id").GetGuid())));
    }

    [Fact]
    public async Task WithNoSignatureAfterThreeSeconds_ItMarksTheOutageReceipt_AndPrintsItTwice()
    {
        var hostB = NewPrintingHost();
        var setup = await SeedAsync(true, hostB);
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");

        var sale = await SellAsync(setup);

        var transactionId = sale.GetProperty("id").GetGuid();
        var printId = sale.GetProperty("receiptPrint").GetProperty("id").GetGuid();
        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Outcome = 1", ("@t", transactionId)) == 2, 30);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND OutageReceiptAt IS NOT NULL AND Status = 0", ("@t", transactionId)));
        Assert.Equal((byte)3, await Scalar<byte>("SELECT Variant FROM ReceiptPrints WHERE Id = @id", ("@id", printId)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Variant = 4", ("@t", transactionId)));
        var receipts = hostB.Services.GetRequiredService<FakeLabelConnector>().ReceiptsOf(setup.Printer.Id);
        var job = Assert.Single(receipts);
        Assert.Equal(2, job.Pages.Count);
        Assert.Contains(" B - ", job.DocumentName);
    }

    // ------------------------------------------------------------------ expiry

    [Fact]
    public async Task AQueuedRowOlderThanTwoMinutes_BecomesFailedExpired_WithoutAJob()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        var printId = sale.GetProperty("receiptPrint").GetProperty("id").GetGuid();

        // The worker was stopped meanwhile: the clock moves on before a host that prints starts.
        _factory.Time.Advance(TimeSpan.FromMinutes(3));
        var hostB = NewPrintingHost();
        Connect(hostB, setup.Printer.Id);

        await WaitFor(async () => await OutcomeOf(printId) == 2);
        Assert.Equal("expired", await Scalar<string>("SELECT Reason FROM ReceiptPrints WHERE Id = @id", ("@id", printId)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM PrintJobs WHERE PrinterId = @p", ("@p", setup.Printer.Id)));
        Assert.Empty(hostB.Services.GetRequiredService<FakeLabelConnector>().ReceiptsOf(setup.Printer.Id));
    }

    // ------------------------------------------------------------------ a failed print never changes the transaction

    [Fact]
    public async Task APrinterThatIsNotConnected_FailsThePrint_WithoutTouchingTheSale()
    {
        var hostB = NewPrintingHost();
        var setup = await SeedAsync(connectPrinter: false);

        var sale = await SellAsync(setup);

        var printId = sale.GetProperty("receiptPrint").GetProperty("id").GetGuid();
        await WaitFor(async () => await OutcomeOf(printId) == 2);
        Assert.Equal("printerUnavailable", await Scalar<string>("SELECT Reason FROM ReceiptPrints WHERE Id = @id", ("@id", printId)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM PrintJobs WHERE PrinterId = @p", ("@p", setup.Printer.Id)));
        Assert.Equal(1, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
        Assert.NotNull(hostB);
    }

    // ------------------------------------------------------------------ getReceiptPrint

    [Fact]
    public async Task GetReceiptPrint_ReturnsTheState_404ForAnotherRegisterAndAnUnknownPrint_403WithoutPosSell()
    {
        var setup = await SeedAsync();
        var other = await SeedAsync();
        var sale = await SellAsync(setup);
        var printId = sale.GetProperty("receiptPrint").GetProperty("id").GetGuid();
        using var client = _factory.CreateClientAs(Caller.User);

        using var found = await client.GetAsync($"/api/pos/registers/{setup.RegisterId}/receipt-prints/{printId}");
        using var foreign = await client.GetAsync($"/api/pos/registers/{other.RegisterId}/receipt-prints/{printId}");
        using var unknown = await client.GetAsync($"/api/pos/registers/{setup.RegisterId}/receipt-prints/{Guid.NewGuid()}");
        using var noRole = _factory.CreateClientAs(Caller.NoRole);
        using var forbidden = await noRole.GetAsync($"/api/pos/registers/{setup.RegisterId}/receipt-prints/{printId}");
        using var anonymous = _factory.CreateClientAs(Caller.Anonymous);
        using var unauthorized = await anonymous.GetAsync($"/api/pos/registers/{setup.RegisterId}/receipt-prints/{printId}");

        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        var body = await Read(found);
        Assert.Equal("queued", body.GetProperty("outcome").GetString());
        Assert.Equal("original", body.GetProperty("variant").GetString());
        Assert.Contains(body.GetProperty("fiscal").GetProperty("status").GetString(), new[] { "pending", "signed" });
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task GetReceiptPrint_FollowsThePrintToSent()
    {
        var hostB = NewPrintingHost();
        var setup = await SeedAsync(true, hostB);
        var sale = await SellAsync(setup);
        var printId = sale.GetProperty("receiptPrint").GetProperty("id").GetGuid();
        using var client = _factory.CreateClientAs(Caller.User);

        await WaitFor(async () =>
        {
            using var response = await client.GetAsync($"/api/pos/registers/{setup.RegisterId}/receipt-prints/{printId}");
            return (await Read(response)).GetProperty("outcome").GetString() == "sent";
        });

        using var final = await client.GetAsync($"/api/pos/registers/{setup.RegisterId}/receipt-prints/{printId}");
        var body = await Read(final);
        Assert.Equal("sent", body.GetProperty("outcome").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("duplicateOutcome").ValueKind);
        Assert.Equal("signed", body.GetProperty("fiscal").GetProperty("status").GetString());
    }
}
