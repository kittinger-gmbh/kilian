using System.Buffers.Binary;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Fiscal;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Kilian.Api.SumUp;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Receipts;

/// <summary>
/// "Beleg drucken" (feature 012, T071, T077; spec FR-023, FR-025, FR-027, FR-038; research R6, R25): <c>POST …/transactions/{tid}/receipt-prints</c> is idempotent by <c>printId</c>, prints the
/// original when no original is known to have succeeded (the first manual print after a failed or expired automatic one) and a copy otherwise, answers a printer that is not ready
/// with <c>failed</c>/<c>printerUnavailable</c> and no job, routes the job only to the register's receipt printer, marks and double-prints a receipt that is still unsigned after 3 s,
/// prints the original of a card sale settled from <c>unclear</c> and of a deposit, and never interleaves receipts of two registers on one printer. E2E host, automatic printer off
/// unless a test says otherwise.
/// </summary>
public sealed class ReceiptPrintTests : IDisposable
{
    private readonly List<IDisposable> _disposables = [];
    private readonly KilianFactory _factory;
    private readonly PrinterApi _printers;
    private readonly FiscalApi _fiscal;
    private readonly CardPaymentApi _cards;

    public ReceiptPrintTests()
    {
        _factory = FiscalApi.NewE2EFactory(autoPrint: false, extra: new Dictionary<string, string?> { ["CardPayments:SweepIntervalSeconds"] = "0" });
        _factory.LogProvider = new CapturingLoggerProvider();
        _printers = new PrinterApi(_factory);
        _fiscal = new FiscalApi(_factory);
        _cards = new CardPaymentApi(_factory);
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

    private async Task<Setup> SeedAsync(KilianFactory? factory = null, bool connectPrinter = true)
    {
        factory ??= _factory;
        var printers = new PrinterApi(factory);
        var register = await SaleApi.SeedRegisterAsync(factory);
        var printer = await printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", register.RegisterId), ("@p", printer.Id));
        if (connectPrinter)
        {
            await printers.ReportState(printer, PrinterReportedStatus.Ready);
            printers.SetConnected(printer.Id, true);
        }

        return new Setup(register.RegisterId, printer, await SaleApi.SeedArticleAsync(factory, 20m));
    }

    private async Task<Guid> SellAsync(Setup setup, KilianFactory? factory = null)
    {
        using var client = (factory ?? _factory).CreateClientAs(Caller.User);
        var id = Guid.CreateVersion7();
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(setup.ArticleId, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    private async Task<HttpResponseMessage> PostPrintAsync(Guid registerId, Guid transactionId, Guid? printId, Caller caller = Caller.User, KilianFactory? factory = null)
    {
        using var client = (factory ?? _factory).CreateClientAs(caller);
        var body = new JsonObject();
        if (printId is { } id)
        {
            body["printId"] = id.ToString();
        }

        return await client.PostAsync($"{SaleApi.TransactionUrl(registerId, transactionId)}/receipt-prints", SaleApi.Content(body));
    }

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private Task<T> Scalar<T>(string sql, params (string, object)[] parameters) => PosTestData.ScalarAsync<T>(_factory, sql, parameters);

    private FakeLabelConnector Connector(KilianFactory? factory = null) => (factory ?? _factory).Services.GetRequiredService<FakeLabelConnector>();

    private Task FailAutomaticAsync(Guid transactionId, string reason = "expired") =>
        PosTestData.ExecuteAsync(_factory, "UPDATE ReceiptPrints SET Outcome = 2, Reason = @r WHERE TransactionId = @t AND Automatic = 1", ("@t", transactionId), ("@r", reason));

    private async Task<JsonElement> DetailsAsync(Guid registerId, Guid transactionId)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.GetAsync(SaleApi.TransactionUrl(registerId, transactionId));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Read(response);
    }

    // ------------------------------------------------------------------ original or copy

    [Fact]
    public async Task TheFirstManualPrint_AfterAFailedAutomaticOne_IsTheOriginal_TheNextIsACopy()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        await FailAutomaticAsync(sale, "printerUnavailable");

        using var first = await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7());
        using var second = await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var original = await Read(first);
        Assert.Equal("sent", original.GetProperty("outcome").GetString());
        Assert.Equal("original", original.GetProperty("variant").GetString());
        Assert.Contains(original.GetProperty("fiscal").GetProperty("status").GetString(), new[] { "pending", "signed" });
        var copy = await Read(second);
        Assert.Equal("sent", copy.GetProperty("outcome").GetString());
        Assert.Equal("copy", copy.GetProperty("variant").GetString());
        Assert.Equal(2, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 0", ("@t", sale)));
        Assert.Equal((byte)1, await Scalar<byte>("SELECT TOP 1 Variant FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 0 ORDER BY RequestedAt, Variant", ("@t", sale)));
        Assert.False(string.IsNullOrWhiteSpace(await Scalar<string>("SELECT TOP 1 RequestedByName FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 0", ("@t", sale))));
        Assert.Equal(2, Connector().ReceiptsOf(setup.Printer.Id).Count);
    }

    [Fact]
    public async Task AfterAnExpiredAutomaticPrint_TheFirstManualPrintIsTheOriginal()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        await FailAutomaticAsync(sale, "expired");

        using var response = await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7());

        Assert.Equal("original", (await Read(response)).GetProperty("variant").GetString());
    }

    [Fact]
    public async Task WhenTheOriginalsOutcomeIsUnknown_TheNextPrintIsACopy()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        await PosTestData.ExecuteAsync(_factory, "UPDATE ReceiptPrints SET Outcome = 3 WHERE TransactionId = @t AND Automatic = 1", ("@t", sale));

        using var response = await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7());

        Assert.Equal("copy", (await Read(response)).GetProperty("variant").GetString());
    }

    [Fact]
    public async Task ADepositsBelegDrucken_PrintsItsOriginal_AndItsDetailsShowThePrint()
    {
        var setup = await SeedAsync();
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 30m);
        var id = Guid.CreateVersion7();
        using var client = _factory.CreateClientAs(Caller.User);
        using var recorded = await client.PostAsync(
            $"/api/pos/registers/{setup.RegisterId}/cash-movements",
            SaleApi.Content(new JsonObject { ["id"] = id.ToString(), ["kind"] = "deposit", ["amount"] = 5m, ["reason"] = "Wechselgeld" }));
        Assert.Equal(HttpStatusCode.Created, recorded.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Read(recorded)).GetProperty("receiptPrint").ValueKind);

        using var response = await PostPrintAsync(setup.RegisterId, id, Guid.CreateVersion7());

        var body = await Read(response);
        Assert.Equal("sent", body.GetProperty("outcome").GetString());
        Assert.Equal("original", body.GetProperty("variant").GetString());
        var prints = (await DetailsAsync(setup.RegisterId, id)).GetProperty("prints");
        Assert.Equal("printed", prints.GetProperty("status").GetString());
        Assert.Equal(0, prints.GetProperty("copies").GetInt32());
    }

    // ------------------------------------------------------------------ copies, records and the summary (T104)

    private static async Task WaitFor(Func<Task<bool>> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            await Task.Delay(100);
        }
    }

    /// <summary>The height and the pixel rows of a binary PBM (<c>P4</c>, 576 px wide, 72 bytes per row).</summary>
    private static (int Height, byte[] Rows) Pbm(byte[] pbm)
    {
        var headerEnd = 0;
        for (var newlines = 0; newlines < 2; headerEnd++)
        {
            if (pbm[headerEnd] == (byte)'\n')
            {
                newlines++;
            }
        }

        var size = System.Text.Encoding.ASCII.GetString(pbm, 3, headerEnd - 4).Split(' ');
        Assert.Equal("576", size[0]);
        return (int.Parse(size[1], System.Globalization.CultureInfo.InvariantCulture), pbm[headerEnd..]);
    }

    [Fact]
    public async Task ACopy_CarriesTheSameNumberPaymentPartsAndQrCode_AsTheOriginal_ApartFromTheBands()
    {
        var setup = await SeedAsync();
        var sale = Guid.CreateVersion7();
        using (var client = _factory.CreateClientAs(Caller.User))
        {
            using var recorded = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.WithGiven(SaleApi.Sale(sale, SaleApi.Line(setup.ArticleId, 1, 9.90m)), 20m));
            Assert.Equal(HttpStatusCode.Created, recorded.StatusCode);
        }

        await WaitFor(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND Status = 1", ("@t", sale)) == 1);
        (await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7())).Dispose();
        (await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7())).Dispose();

        // ReceiptsOf lists the newest first: the copy, then the original.
        var jobs = Connector().ReceiptsOf(setup.Printer.Id);
        Assert.Equal(2, jobs.Count);
        var (copyHeight, copyRows) = Pbm(Assert.Single(jobs[0].Pages));
        var (originalHeight, originalRows) = Pbm(Assert.Single(jobs[1].Pages));
        const int band = 48;
        const int rowBytes = 72;
        Assert.Equal(originalHeight + 2 * band, copyHeight - 24);
        Assert.Equal(originalRows, copyRows[(band * rowBytes)..((band + originalHeight) * rowBytes)]);
        Assert.Contains(copyRows[..(band * rowBytes)], b => b != 0);
        Assert.Contains(copyRows[((band + originalHeight) * rowBytes)..((2 * band + originalHeight) * rowBytes)], b => b != 0);
        Assert.Contains(originalRows, b => b != 0);
    }

    [Fact]
    public async Task EveryPrint_IsRecordedWithItsVariant_ThePerson_AutomaticOrNot_AndTheOutcome()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);

        (await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7(), Caller.User)).Dispose();
        (await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7(), Caller.Admin)).Dispose();

        // The automatic row was recorded when the sale was (the automatic printer is off here: it is still queued, requested by nobody in particular).
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 1 AND Outcome = 4", ("@t", sale)));
        Assert.Equal(2, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 0 AND Outcome = 1 AND RequestedById IS NOT NULL AND LEN(RequestedByName) > 0", ("@t", sale)));
        // The clock of the host stands still, so the two rows share their RequestedAt: the order is checked by count (one original, one copy), not by sorting.
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 0 AND Variant = 1", ("@t", sale)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 0 AND Variant = 2", ("@t", sale)));
        Assert.Equal(2, await Scalar<int>("SELECT COUNT(DISTINCT JobId) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 0 AND JobId IS NOT NULL", ("@t", sale)));
    }

    [Fact]
    public async Task ThePrintSummary_CountsTheCopies_ButNotAFailedOne()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        (await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7())).Dispose();
        (await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7())).Dispose();
        (await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7())).Dispose();
        _printers.SetConnected(setup.Printer.Id, false);
        (await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7())).Dispose();

        var prints = (await DetailsAsync(setup.RegisterId, sale)).GetProperty("prints");

        Assert.Equal("printed", prints.GetProperty("status").GetString());
        Assert.Equal(2, prints.GetProperty("copies").GetInt32());
        Assert.Equal(4, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 0", ("@t", sale)));
    }

    // ------------------------------------------------------------------ idempotence

    [Fact]
    public async Task TheSamePrintId_PrintsOnce_AndAnswersTheStoredOutcome()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        var printId = Guid.CreateVersion7();

        using var first = await PostPrintAsync(setup.RegisterId, sale, printId);
        using var again = await PostPrintAsync(setup.RegisterId, sale, printId);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal((await Read(first)).GetRawText(), (await Read(again)).GetRawText());
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE Id = @id", ("@id", printId)));
        Assert.Single(Connector().ReceiptsOf(setup.Printer.Id));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM PrintJobs WHERE PrinterId = @p", ("@p", setup.Printer.Id)));
    }

    [Fact]
    public async Task APrintIdOfAnotherTransaction_IsAnIdConflict()
    {
        var setup = await SeedAsync();
        var first = await SellAsync(setup);
        var second = await SellAsync(setup);
        var printId = Guid.CreateVersion7();
        (await PostPrintAsync(setup.RegisterId, first, printId)).Dispose();

        using var response = await PostPrintAsync(setup.RegisterId, second, printId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("idConflict", CardPaymentApi.Code(await Read(response)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE Id = @id", ("@id", printId)));
    }

    // ------------------------------------------------------------------ the printer

    [Fact]
    public async Task APrinterThatIsNotReady_AnswersFailedPrinterUnavailable_WithItsStatus_AndStoresNoJob()
    {
        var setup = await SeedAsync(connectPrinter: false);
        var sale = await SellAsync(setup);
        await FailAutomaticAsync(sale, "printerUnavailable");
        var printId = Guid.CreateVersion7();

        using var response = await PostPrintAsync(setup.RegisterId, sale, printId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Read(response);
        Assert.Equal("failed", body.GetProperty("outcome").GetString());
        Assert.Equal("printerUnavailable", body.GetProperty("reason").GetString());
        Assert.Equal("notConnected", body.GetProperty("printerStatus").GetString());
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM PrintJobs WHERE PrinterId = @p", ("@p", setup.Printer.Id)));
        Assert.Equal((byte)2, await Scalar<byte>("SELECT Outcome FROM ReceiptPrints WHERE Id = @id", ("@id", printId)));
        Assert.Equal(1, await Scalar<int>("SELECT CASE WHEN JobId IS NULL THEN 1 ELSE 0 END FROM ReceiptPrints WHERE Id = @id", ("@id", printId)));

        // The failed print is recorded and counts as not printed; a retry on a ready printer prints the original.
        var prints = (await DetailsAsync(setup.RegisterId, sale)).GetProperty("prints");
        Assert.Equal("failed", prints.GetProperty("status").GetString());
        await _printers.ReportState(setup.Printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(setup.Printer.Id, true);
        using var retry = await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7());
        Assert.Equal("original", (await Read(retry)).GetProperty("variant").GetString());
    }

    [Fact]
    public async Task ARegisterWithoutAReceiptPrinter_Is409NoReceiptPrinter_AndRecordsNoPrint()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = NULL WHERE Id = @r", ("@r", setup.RegisterId));
        var printId = Guid.CreateVersion7();

        using var response = await PostPrintAsync(setup.RegisterId, sale, printId);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("noReceiptPrinter", CardPaymentApi.Code(await Read(response)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE Id = @id", ("@id", printId)));
    }

    [Fact]
    public async Task TheJob_GoesOnlyToTheRegistersReceiptPrinter()
    {
        var setup = await SeedAsync();
        var other = await SeedAsync();
        var label = await _printers.SeedPrinter($"Etiketten {Guid.NewGuid():N}", isDefault: false, withCertificate: true);
        await _printers.ReportState(label, PrinterReportedStatus.Ready);
        _printers.SetConnected(label.Id, true);
        var sale = await SellAsync(setup);

        using var response = await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7());

        Assert.Equal("sent", (await Read(response)).GetProperty("outcome").GetString());
        Assert.Single(Connector().ReceiptsOf(setup.Printer.Id));
        Assert.Empty(Connector().ReceiptsOf(other.Printer.Id));
        Assert.Empty(Connector().ReceiptsOf(label.Id));
        var relay = (TestLabelRelay)_factory.Services.GetRequiredService<ILabelRelay>();
        Assert.Single(relay.RingsFor(setup.Printer.Id));
        Assert.Empty(relay.RingsFor(other.Printer.Id));
        Assert.Empty(relay.RingsFor(label.Id));
    }

    // ------------------------------------------------------------------ an unsigned receipt

    [Fact]
    public async Task AReceiptStillUnsignedAfterThreeSeconds_IsMarkedAsOutageReceipt_AndPrintedWithItsZweitschrift()
    {
        var setup = await SeedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        var sale = await SellAsync(setup);
        await FailAutomaticAsync(sale);

        using var response = await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7());

        var body = await Read(response);
        Assert.Equal("sent", body.GetProperty("outcome").GetString());
        Assert.Equal("outageOriginal", body.GetProperty("variant").GetString());
        Assert.Equal("sent", body.GetProperty("duplicateOutcome").GetProperty("outcome").GetString());
        Assert.True(body.GetProperty("fiscal").GetProperty("outageReceipt").GetBoolean());
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @t AND OutageReceiptAt IS NOT NULL AND Status = 0", ("@t", sale)));
        Assert.Equal(2, Assert.Single(Connector().ReceiptsOf(setup.Printer.Id)).Pages.Count);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Variant = 4 AND Automatic = 0", ("@t", sale)));
    }

    // ------------------------------------------------------------------ a card sale settled from unclear

    [Fact]
    public async Task ACardSaleSettledFromUnclear_PrintsItsOriginal_OnBelegDrucken()
    {
        var card = await _cards.SeedAsync();
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", card.RegisterId), ("@p", printer.Id));
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(printer.Id, true);
        await _cards.MakeUnclearAsync(card);
        Assert.True(_cards.Fake.CompleteCheckout(card.ReaderId, SumUpCheckoutStatus.Successful));
        _cards.Advance(TimeSpan.FromSeconds(30));
        await _cards.Sweeper.RunOnceAsync(CancellationToken.None);
        var transactionId = await Scalar<Guid>("SELECT Id FROM RegisterTransactions WHERE RegisterId = @r", ("@r", card.RegisterId));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t", ("@t", transactionId)));

        using var response = await PostPrintAsync(card.RegisterId, transactionId, Guid.CreateVersion7());

        var body = await Read(response);
        Assert.Equal("sent", body.GetProperty("outcome").GetString());
        Assert.Equal("original", body.GetProperty("variant").GetString());
        var prints = (await DetailsAsync(card.RegisterId, transactionId)).GetProperty("prints");
        Assert.Equal("printed", prints.GetProperty("status").GetString());
    }

    // ------------------------------------------------------------------ one printer, two registers (SC-007)

    [Fact]
    public async Task TwoRegistersOnOnePrinter_TwentyAlternatingAutomaticPrints_AreTwentyJobsInOrder_NeverInterleaved()
    {
        using var printing = FiscalApi.NewE2EFactory(autoPrint: true);
        var first = await SeedAsync(printing);
        var second = await SeedAsync(printing);
        await PosTestData.ExecuteAsync(printing, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", second.RegisterId), ("@p", first.Printer.Id));

        var sales = new List<Guid>();
        for (var i = 0; i < 10; i++)
        {
            sales.Add(await SellAsync(first, printing));
            sales.Add(await SellAsync(second with { Printer = first.Printer }, printing));
        }

        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (await PosTestData.ScalarAsync<int>(printing, "SELECT COUNT(*) FROM ReceiptPrints WHERE PrinterId = @p AND Outcome = 1", ("@p", first.Printer.Id)) < 20)
        {
            Assert.True(DateTime.UtcNow < deadline, "The prints did not finish in time.");
            await Task.Delay(100);
        }

        // ReceiptsOf lists newest first; the order the printer printed in is the reverse.
        var recorded = Connector(printing).ReceiptsOf(first.Printer.Id).Reverse().ToList();
        var rung = ((TestLabelRelay)printing.Services.GetRequiredService<ILabelRelay>()).RingsFor(first.Printer.Id);
        Assert.Equal(20, recorded.Count);
        Assert.Equal(20, recorded.Select(r => r.JobId).Distinct().Count());
        Assert.Equal(rung, recorded.Select(r => r.JobId).ToList());
        Assert.All(recorded, receipt => Assert.Single(receipt.Pages));
        Assert.Equal(20, await PosTestData.ScalarAsync<int>(printing, "SELECT COUNT(*) FROM PrintJobs WHERE PrinterId = @p", ("@p", first.Printer.Id)));
        Assert.Equal(20, await PosTestData.ScalarAsync<int>(printing, "SELECT COUNT(DISTINCT JobId) FROM ReceiptPrints WHERE PrinterId = @p", ("@p", first.Printer.Id)));
    }

    // ------------------------------------------------------------------ the receipt image

    [Fact]
    public async Task GetReceiptImage_ReturnsAPng_576PixelsWide()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.GetAsync($"{SaleApi.TransactionUrl(setup.RegisterId, sale)}/receipt");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        var png = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(0x89, png[0]);
        Assert.Equal("PNG", System.Text.Encoding.ASCII.GetString(png, 1, 3));
        Assert.Equal(576, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)));
    }

    // ------------------------------------------------------------------ errors and roles

    [Fact]
    public async Task ARequestWithoutAPrintId_Is400_AndATransactionOfAnotherRegisterOrAnUnknownOne_Is404()
    {
        var setup = await SeedAsync();
        var other = await SeedAsync();
        var sale = await SellAsync(setup);

        using var missing = await PostPrintAsync(setup.RegisterId, sale, null);
        using var foreign = await PostPrintAsync(other.RegisterId, sale, Guid.CreateVersion7());
        using var unknown = await PostPrintAsync(setup.RegisterId, Guid.CreateVersion7(), Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 0", ("@t", sale)));
    }

    [Fact]
    public async Task Roles_BothUserAndAdminMayPrint_NoRoleIs403_AnonymousIs401()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);

        using var user = await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7(), Caller.User);
        using var admin = await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7(), Caller.Admin);
        using var noRole = await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7(), Caller.NoRole);
        using var anonymous = await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7(), Caller.Anonymous);

        Assert.Equal(HttpStatusCode.OK, user.StatusCode);
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noRole.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task TheLogs_ContainNoReceiptContentsOrAmounts()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        (await PostPrintAsync(setup.RegisterId, sale, Guid.CreateVersion7())).Dispose();

        Assert.DoesNotContain(
            ((CapturingLoggerProvider)_factory.LogProvider!).Entries,
            log => log.Category.StartsWith("Kilian.Api.Receipts", StringComparison.Ordinal) && (log.Text.Contains("9,90") || log.Text.Contains("9.90")));
    }
}
