using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Kilian.Api.SumUp;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// Card payments in the fiscal path (feature 012, T070, T076; research R22, spec FR-036 to FR-039): the sale of a settled card payment is signed and printed by the server whoever
/// finalizes it (a poll or 013's sweeper, no browser), the fiscal refusals come before the amount is sent to the terminal, a payment that succeeded is recorded even when the gate
/// would refuse now, a sale settled from <c>unclear</c> is signed but not printed, a cancellation with a card refund is signed only after the refund, and the card data SumUp reports
/// is stored, shown in the details and never logged. The period receipts (T097) are recorded at the start and again at the settle. E2E host with 013's fake SumUp client and the automatic printer on.
/// </summary>
public sealed class CardPaymentFiscalTests : IDisposable
{
    private const long CardPayItemCase = 0x4154_2000_0000_0002;
    private const long CashPayItemCase = 0x4154_2000_0000_0001;

    private readonly KilianFactory _factory;
    private readonly CardPaymentApi _api;
    private readonly PrinterApi _printers;

    public CardPaymentFiscalTests()
    {
        _factory = FiscalApi.NewE2EFactory(autoPrint: true, extra: new Dictionary<string, string?> { ["CardPayments:SweepIntervalSeconds"] = "0" });
        _factory.LogProvider = new CapturingLoggerProvider();
        _api = new CardPaymentApi(_factory);
        _printers = new PrinterApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    /// <summary>A register with a terminal and an article whose receipt printer is a connected, ready TSP143 (the fake connector prints into it).</summary>
    private async Task<(CardPaymentApi.Setup Setup, SeededPrinter Printer)> SeedAsync()
    {
        var setup = await _api.SeedAsync();
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", setup.RegisterId), ("@p", printer.Id));
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(printer.Id, true);
        return (setup, printer);
    }

    private async Task WaitForAsync(Func<Task<bool>> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            await Task.Delay(100);
        }
    }

    private async Task<JsonObject> RequestBodyOf(Guid transactionId) =>
        JsonNode.Parse(await Scalar<string>("SELECT Body FROM FiscalRequests WHERE TransactionId = @id", ("@id", transactionId)))!.AsObject();

    private async Task<int> NotPrintedAsync(Guid registerId)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.GetAsync("/api/registers");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var register = json.RootElement.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == registerId);
        return register.GetProperty("fiscal").GetProperty("receiptsNotPrinted").GetInt32();
    }

    private async Task<HttpResponseMessage> CancelAsync(Guid registerId, Guid saleId, Guid cancellationId)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        return await client.PostAsync(
            $"{SaleApi.TransactionUrl(registerId, saleId)}/cancel",
            SaleApi.Content(new JsonObject { ["id"] = cancellationId.ToString() }));
    }

    // ------------------------------------------------------------------ settled sales are signed and printed by the server

    [Fact]
    public async Task ACardSaleSettledByPolling_IsSignedWithTheCardPayItem_AndPrintedOnce_AndTheResponseNamesBoth()
    {
        var (setup, printer) = await SeedAsync();
        var saleId = Guid.CreateVersion7();
        await _api.StartOkAsync(setup, 27.30m, saleId);
        _api.Advance(FakeSumUpClient.SuccessDelay);

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        Assert.Equal(saleId, json.GetProperty("transactionId").GetGuid());
        var print = json.GetProperty("receiptPrint");
        Assert.Contains(print.GetProperty("outcome").GetString(), new[] { "queued", "pending", "sent" });
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @id", ("@id", saleId)));
        var payItem = Assert.Single((await RequestBodyOf(saleId))["cbPayItems"]!.AsArray())!;
        Assert.Equal(27.30m, (decimal?)payItem["Amount"]);
        Assert.Equal(CardPayItemCase, (long?)payItem["ftPayItemCase"]);

        var printId = print.GetProperty("id").GetGuid();
        await WaitForAsync(async () => await Scalar<byte>("SELECT Outcome FROM ReceiptPrints WHERE Id = @id", ("@id", printId)) == 1);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 1", ("@t", saleId)));
        Assert.Single(_factory.Services.GetRequiredService<FakeLabelConnector>().ReceiptsOf(printer.Id));
        await WaitForAsync(async () => await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @id", ("@id", saleId)) == 1);
    }

    [Fact]
    public async Task ASplitSaleSettledByTheSweeper_WithoutAnyBrowser_IsSignedWithCashAndCardItems_AndPrintedOnce()
    {
        var (setup, printer) = await SeedAsync();
        var saleId = Guid.CreateVersion7();
        using var started = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(saleId, setup.ArticleId, 20.00m, cashPart: 5.00m, given: 50.00m));
        Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        _api.Advance(FakeSumUpClient.SuccessDelay);

        await _api.Sweeper.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @id", ("@id", saleId)));
        var payItems = (await RequestBodyOf(saleId))["cbPayItems"]!.AsArray();
        Assert.Contains(payItems, item => (long?)item!["ftPayItemCase"] == CashPayItemCase && (decimal?)item["Amount"] == 50.00m);
        Assert.Contains(payItems, item => (long?)item!["ftPayItemCase"] == CardPayItemCase && (decimal?)item["Amount"] == 15.00m);
        await WaitForAsync(async () => await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 1 AND Outcome = 1", ("@t", saleId)) == 1);
        Assert.Single(_factory.Services.GetRequiredService<FakeLabelConnector>().ReceiptsOf(printer.Id));
        Assert.Equal(0, await NotPrintedAsync(setup.RegisterId));
    }

    // ------------------------------------------------------------------ the fiscal refusals come before the amount is sent

    [Theory]
    [InlineData("notFiscalized")]
    [InlineData("startReceiptMissing")]
    [InlineData("registerStopped")]
    [InlineData("noReceiptPrinter")]
    public async Task AStartOnARegisterThatIsNotInOperation_Is409WithTheFiscalCode_NoPaymentRow_AndNoSumUpCall(string code)
    {
        var (setup, _) = await SeedAsync();
        switch (code)
        {
            case "notFiscalized":
                await PosTestData.ExecuteAsync(_factory, "DELETE FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId));
                break;
            case "startReceiptMissing":
                await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET Status = 1 WHERE RegisterId = @r", ("@r", setup.RegisterId));
                break;
            case "registerStopped":
                await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET Status = 3 WHERE RegisterId = @r", ("@r", setup.RegisterId));
                break;
            default:
                await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = NULL WHERE Id = @r", ("@r", setup.RegisterId));
                break;
        }

        using var response = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(Guid.CreateVersion7(), setup.ArticleId, 12.00m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
        Assert.Equal(0, await _api.PaymentRows(setup.RegisterId));
        Assert.DoesNotContain(_api.Fake.Calls, call => call.ReaderId == setup.ReaderId && call.Operation is SumUpOperation.CreateCheckout);
    }

    // ------------------------------------------------------------------ the period receipts (T097)

    [Fact]
    public async Task AMonthlyReceiptDueAtStart_IsRecordedBeforeTheCardPaymentsRow()
    {
        var (setup, _) = await SeedAsync();
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET LastPeriodReceiptMonth = '2027-10-01' WHERE RegisterId = @r", ("@r", setup.RegisterId));
        _factory.Time.SetUtcNow(DateTimeOffset.Parse("2027-12-02T09:00:00Z"));

        await _api.StartOkAsync(setup, 12.00m);

        Assert.Equal(1, await _api.PaymentRows(setup.RegisterId));
        var receiptNumber = await Scalar<int>("SELECT Number FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 7", ("@r", setup.RegisterId));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts f JOIN RegisterTransactions t ON t.Id = f.TransactionId WHERE t.RegisterId = @r AND t.Kind = 7", ("@r", setup.RegisterId)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints p JOIN RegisterTransactions t ON t.Id = p.TransactionId WHERE t.RegisterId = @r AND t.Kind = 7 AND p.Automatic = 1", ("@r", setup.RegisterId)));
        Assert.Equal("2027-11-01", await Scalar<string>("SELECT CONVERT(varchar(10), LastPeriodReceiptMonth, 23) FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId)));

        // The sale of the payment follows the receipt in the chain.
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);
        Assert.True(receiptNumber < await Scalar<int>("SELECT Number FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 1", ("@r", setup.RegisterId)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 7", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task APaymentAcrossMidnightAtMonthEnd_RecordsTheMonthlyReceiptFirst_ThenTheSale()
    {
        var (setup, _) = await SeedAsync();
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET LastPeriodReceiptMonth = '2027-10-01' WHERE RegisterId = @r", ("@r", setup.RegisterId));

        // 30 November, Vienna 23:59:59 (UTC+1): the open day is 30 November; the payment settles after midnight.
        _factory.Time.SetUtcNow(DateTimeOffset.Parse("2027-11-30T22:50:00Z"));
        using (var client = _factory.CreateClientAs(Caller.User))
        {
            using var first = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(setup.ArticleId, 1, 5.00m)));
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        }

        _factory.Time.SetUtcNow(DateTimeOffset.Parse("2027-11-30T22:59:59Z"));
        var saleId = Guid.CreateVersion7();
        await _api.StartOkAsync(setup, 8.00m, saleId);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 7", ("@r", setup.RegisterId)));
        _api.Advance(FakeSumUpClient.SuccessDelay);

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        var receiptNumber = await Scalar<int>("SELECT Number FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 7", ("@r", setup.RegisterId));
        var saleNumber = await Scalar<int>("SELECT Number FROM RegisterTransactions WHERE Id = @id", ("@id", saleId));
        Assert.True(receiptNumber < saleNumber, "The November receipt comes before the sale in the receipt chain.");
        Assert.Equal(
            "2027-11-30",
            await Scalar<string>("SELECT CONVERT(varchar(10), d.Date, 23) FROM RegisterTransactions t JOIN RegisterDays d ON d.Id = t.DayId WHERE t.Id = @id", ("@id", saleId)));
    }

    // ------------------------------------------------------------------ a payment that succeeded is always recorded (013 FR-025)

    [Fact]
    public async Task TheReceiptPrinterRemovedDuringARunningPayment_StillRecordsAndSigns_LogsTheBypass_AndPrintsNothing()
    {
        var (setup, _) = await SeedAsync();
        var saleId = Guid.CreateVersion7();
        await _api.StartOkAsync(setup, 8.00m, saleId);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = NULL WHERE Id = @r", ("@r", setup.RegisterId));
        _api.Advance(FakeSumUpClient.SuccessDelay);

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @id", ("@id", saleId)));
        Assert.Contains(_api.Logs, l => l.Text.Contains("FiscalGate bypassed") && l.Text.Contains("noReceiptPrinter"));
        await WaitForAsync(async () => await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @id", ("@id", saleId)) == 1);

        // No printer: no automatic print, and "Beleg drucken" answers noReceiptPrinter; the sale counts as not printed.
        Assert.Equal(JsonValueKind.Null, json.GetProperty("receiptPrint").ValueKind);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t", ("@t", saleId)));
        using var client = _factory.CreateClientAs(Caller.User);
        using var print = await client.PostAsync(
            $"{SaleApi.TransactionUrl(setup.RegisterId, saleId)}/receipt-prints",
            SaleApi.Content(new JsonObject { ["printId"] = Guid.CreateVersion7().ToString() }));
        Assert.Equal(HttpStatusCode.Conflict, print.StatusCode);
        Assert.Equal("noReceiptPrinter", CardPaymentApi.Code(await CardPaymentApi.ReadAsync(print)));
        Assert.Equal(1, await NotPrintedAsync(setup.RegisterId));
    }

    // ------------------------------------------------------------------ settled from unclear: signed, not printed

    [Fact]
    public async Task APaymentUnclearThenSucceeded_BySumUpsRecheck_IsSigned_HasNoAutomaticPrint_AndCountsAsNotPrinted()
    {
        var (setup, _) = await SeedAsync();
        await _api.MakeUnclearAsync(setup);
        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Successful));
        _api.Advance(TimeSpan.FromSeconds(30));

        await _api.Sweeper.RunOnceAsync(CancellationToken.None);

        var transactionId = await Scalar<Guid>("SELECT Id FROM RegisterTransactions WHERE RegisterId = @r", ("@r", setup.RegisterId));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @id", ("@id", transactionId)));
        await WaitForAsync(async () => await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @id", ("@id", transactionId)) == 1);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t", ("@t", transactionId)));
        Assert.Equal(1, await NotPrintedAsync(setup.RegisterId));

        var (json, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        Assert.Equal(transactionId, json.GetProperty("transactionId").GetGuid());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("receiptPrint").ValueKind);
    }

    [Fact]
    public async Task APaymentUnclearThenSucceeded_ByAnAdminsResolve_IsSigned_HasNoAutomaticPrint_AndCountsAsNotPrinted()
    {
        var (setup, _) = await SeedAsync();
        var (paymentId, _, unclearETag) = await _api.MakeUnclearAsync(setup);
        _api.Advance(TimeSpan.FromMinutes(5));
        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Successful));

        using var response = await _api.ResolveAsync(setup.RegisterId, paymentId, unclearETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("receiptPrint").ValueKind);
        var transactionId = json.GetProperty("transactionId").GetGuid();
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @id", ("@id", transactionId)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t", ("@t", transactionId)));
        Assert.Equal(1, await NotPrintedAsync(setup.RegisterId));
    }

    [Fact]
    public async Task APaymentThatWasOnlyTimingOut_AndThenSucceeds_IsStillPrinted()
    {
        var (setup, _) = await SeedAsync();
        await _api.StartOkAsync(setup, 0.99m);
        _api.Fake.UpdateReader(setup.ReaderId, "OFFLINE", null, null);
        _api.Advance(TimeSpan.FromSeconds(60));
        var (timingOut, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("timingOut", timingOut.GetProperty("status").GetString());
        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Successful));
        _api.Advance(TimeSpan.FromSeconds(5));

        var (json, _) = await _api.PollAsync(setup.RegisterId);

        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, json.GetProperty("receiptPrint").ValueKind);
    }

    // ------------------------------------------------------------------ cancellation with a card refund

    [Fact]
    public async Task ACardCancellation_IsSignedAndPrintedAfterTheRefund_AndTheResponseNamesTheReceiptPrint()
    {
        var (setup, _) = await SeedAsync();
        var saleId = Guid.CreateVersion7();
        await _api.StartOkAsync(setup, 25.00m, saleId);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);
        var cancellationId = Guid.CreateVersion7();

        using var response = await CancelAsync(setup.RegisterId, saleId, cancellationId);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await CardPaymentApi.ReadAsync(response);
        Assert.NotEqual(JsonValueKind.Null, json.GetProperty("receiptPrint").ValueKind);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @id", ("@id", cancellationId)));
        var body = await RequestBodyOf(cancellationId);
        Assert.Equal(saleId.ToString("D"), (string?)body["cbPreviousReceiptReference"]);
        Assert.Equal(-25.00m, (decimal?)Assert.Single(body["cbPayItems"]!.AsArray())!["Amount"]);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 1", ("@t", cancellationId)));
    }

    [Fact]
    public async Task AFailedRefund_RecordsSignsAndPrintsNothing()
    {
        var (setup, _) = await SeedAsync();
        var saleId = Guid.CreateVersion7();
        await _api.StartOkAsync(setup, 13.00m, saleId);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);
        var receipts = await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r", ("@r", setup.RegisterId));
        var prints = await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints", []);

        using var response = await CancelAsync(setup.RegisterId, saleId, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("cardRefundFailed", CardPaymentApi.Code(await CardPaymentApi.ReadAsync(response)));
        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal(receipts, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(prints, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints", []));
    }

    [Fact]
    public async Task AResumedPendingRefund_IsSignedOnce()
    {
        var (setup, _) = await SeedAsync();
        var saleId = Guid.CreateVersion7();
        await _api.StartOkAsync(setup, 25.00m, saleId);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);
        var cancellationId = Guid.CreateVersion7();
        var paymentId = await Scalar<Guid>("SELECT CardPaymentId FROM RegisterTransactions WHERE Id = @s", ("@s", saleId));
        await PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO CardRefunds (Id, OriginalTransactionId, CancellationId, CardPaymentId, Amount, Status, RequestedAt, RequestedById, RequestedByName) " +
            "VALUES (@id, @s, @c, @p, 25.00, 1, @at, @by, N'Test')",
            ("@id", Guid.CreateVersion7()), ("@s", saleId), ("@c", cancellationId), ("@p", paymentId), ("@at", _factory.Time.GetUtcNow()), ("@by", Guid.NewGuid()));
        _api.Advance(TimeSpan.FromSeconds(31));

        await _api.Sweeper.RunOnceAsync(CancellationToken.None);
        await _api.Sweeper.RunOnceAsync(CancellationToken.None);

        Assert.Equal(2, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @id", ("@id", cancellationId)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalRequests WHERE TransactionId = @id", ("@id", cancellationId)));
    }

    // ------------------------------------------------------------------ the card data

    [Fact]
    public async Task TheCardData_IsStored_ShownInTheDetailsCardPart_AndAbsentFromEveryLogRecord()
    {
        var (setup, _) = await SeedAsync();
        var saleId = Guid.CreateVersion7();
        await _api.StartOkAsync(setup, 31.00m, saleId);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);
        await WaitForAsync(async () => await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Outcome <> 4 AND Outcome <> 0", ("@t", saleId)) == 1);

        Assert.Equal("VISA", await Scalar<string>("SELECT CardType FROM CardPayments WHERE SaleId = @s", ("@s", saleId)));
        Assert.Equal("4242", await Scalar<string>("SELECT CardLast4 FROM CardPayments WHERE SaleId = @s", ("@s", saleId)));
        using var client = _factory.CreateClientAs(Caller.User);
        using var details = await client.GetAsync(SaleApi.TransactionUrl(setup.RegisterId, saleId));
        var card = (await CardPaymentApi.ReadAsync(details)).GetProperty("card");
        Assert.Equal("VISA", card.GetProperty("cardType").GetString());
        Assert.Equal("4242", card.GetProperty("cardLast4").GetString());
        // Standalone words, so that four digits inside a generated id (a GUID, a number) cannot match by accident.
        var cardWords = new System.Text.RegularExpressions.Regex(@"(?<![\w-])(4242|VISA)(?![\w-])");
        Assert.DoesNotContain(_api.Logs, log => cardWords.IsMatch(log.Text) || log.Values.Values.Any(v => cardWords.IsMatch(v)));
    }
}
