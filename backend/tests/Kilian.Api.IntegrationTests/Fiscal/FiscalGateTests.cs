using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.SumUp;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The fiscal gate in the recorders (feature 012, T057; research R22): sale, cancellation and cash movement refuse a register that is not in operation with its code, record the
/// <c>Pending</c> fiscal receipt with its frozen request otherwise, and the stand-in middleware signs it. E2E host, automatic printer off.
/// </summary>
public sealed class FiscalGateTests : IDisposable
{
    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: false);

    public void Dispose() => _factory.Dispose();

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    private static async Task<JsonElement> Read(HttpResponseMessage r)
    {
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private async Task<(Guid Register, Guid Article)> SeedAsync(byte? status, bool printer = true)
    {
        var register = await FiscalTestData.SeedRegisterAsync(_factory, $"Kasse {Guid.NewGuid():N}");
        await FiscalTestData.FiscalizeAsync(_factory, register, status, withPrinter: printer);
        return (register, await SaleApi.SeedArticleAsync(_factory, 20m));
    }

    private async Task<HttpResponseMessage> Sell(Guid register, Guid article, Guid? id = null)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        return await SaleApi.RecordAsync(client, register, SaleApi.Sale(id ?? Guid.CreateVersion7(), SaleApi.Line(article, 2, 9.90m)));
    }

    private async Task<HttpResponseMessage> Deposit(Guid register, Guid? id = null)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        return await client.PostAsync(
            $"/api/pos/registers/{register}/cash-movements",
            SaleApi.Content(new JsonObject { ["id"] = (id ?? Guid.CreateVersion7()).ToString(), ["kind"] = "deposit", ["amount"] = 5m, ["reason"] = "T" }));
    }

    private static async Task Refused(HttpResponseMessage r, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(code, (await Read(r)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(null, "notFiscalized")]
    [InlineData((byte)0, "notFiscalized")]
    [InlineData((byte)1, "startReceiptMissing")]
    [InlineData((byte)3, "registerStopped")]
    public async Task ARegisterNotInOperation_IsRefusedWithItsCode_BySaleAndCashMovement(byte? status, string code)
    {
        var (register, article) = await SeedAsync(status);

        await Refused(await Sell(register, article), code);
        await Refused(await Deposit(register), code);
        Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, register));
    }

    [Fact]
    public async Task ARegisterWithoutAReceiptPrinter_IsRefused_NoReceiptPrinter()
    {
        var (register, article) = await SeedAsync(2, printer: false);

        await Refused(await Sell(register, article), "noReceiptPrinter");
    }

    [Fact]
    public async Task ASaleInOperation_RecordsAPendingReceipt_WithTheFrozenRequest_AndIsSigned()
    {
        var (register, article) = await SeedAsync(2);
        await _factory.CreateClient().PutAsync("/api/test/middleware", SaleApi.Content(new JsonObject { ["signing"] = "unreachable" }));
        var id = Guid.CreateVersion7();

        using var response = await Sell(register, article, id);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal((byte)0, await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @id", ("@id", id)));
        Assert.Equal(1, await Scalar<int>("SELECT PendingCount FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", register)));
        var body = JsonNode.Parse(await Scalar<string>("SELECT Body FROM FiscalRequests WHERE OperationId = @id", ("@id", id)))!.AsObject();
        Assert.Equal(0x4154_2000_0000_0001L, (long?)body["ftReceiptCase"]);
        Assert.Equal(id.ToString("D"), (string?)body["cbReceiptReference"]);
        var item = Assert.Single(body["cbChargeItems"]!.AsArray());
        Assert.Equal(19.80m, (decimal?)item!["Amount"]);
        Assert.Equal(19.80m, (decimal?)Assert.Single(body["cbPayItems"]!.AsArray())!["Amount"]);

        await _factory.CreateClient().PutAsync("/api/test/middleware", SaleApi.Content(new JsonObject { ["signing"] = "ok" }));
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @id", ("@id", id)) == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "Not signed in time.");
            await Task.Delay(100);
        }

        Assert.Equal(0, await Scalar<int>("SELECT PendingCount FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", register)));
    }

    [Fact]
    public async Task ACancellation_IsSignedAsAVoidWithTheOriginalsReference_AndADepositAsACashTransfer()
    {
        var (register, article) = await SeedAsync(2);
        var sold = Guid.CreateVersion7();
        using var sale = await Sell(register, article, sold);
        Assert.Equal(HttpStatusCode.Created, sale.StatusCode);
        var cancellationId = Guid.CreateVersion7();
        using var client = _factory.CreateClientAs(Caller.User);

        using var cancel = await client.PostAsync($"{SaleApi.TransactionUrl(register, sold)}/cancel", SaleApi.Content(new JsonObject { ["id"] = cancellationId.ToString() }));
        var depositId = Guid.CreateVersion7();
        using var deposit = await Deposit(register, depositId);

        Assert.Equal(HttpStatusCode.Created, cancel.StatusCode);
        var voided = JsonNode.Parse(await Scalar<string>("SELECT Body FROM FiscalRequests WHERE OperationId = @id", ("@id", cancellationId)))!.AsObject();
        Assert.Equal(sold.ToString("D"), (string?)voided["cbPreviousReceiptReference"]);
        Assert.Equal(0x4154_2000_0004_0001L, (long?)voided["ftReceiptCase"]);
        Assert.Equal(HttpStatusCode.Created, deposit.StatusCode);
        var transfer = JsonNode.Parse(await Scalar<string>("SELECT Body FROM FiscalRequests WHERE OperationId = @id", ("@id", depositId)))!.AsObject();
        Assert.Equal(0x4154_2000_0000_0002L, (long?)transfer["ftReceiptCase"]);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @id", ("@id", depositId)));
    }

    [Fact]
    public async Task ASaleWithATaxRateWithoutRksvCategory_IsRefused_AndRecordsNothing()
    {
        var (register, _) = await SeedAsync(2);
        var rate = await PosTestData.ExecuteInsertAsync(_factory, "INSERT INTO TaxRates (Id, Percentage, IsActive, RksvCategory) VALUES (@id, 7, 1, NULL)", ("@id", Guid.NewGuid()));
        var account = await PosTestData.SeedProceedsAccountAsync(_factory, 4777, rate);
        var article = await PosTestData.SeedArticleAsync(_factory, account);

        using var response = await Sell(register, article);

        await Refused(response, "missingRksvCategory");
        Assert.Equal(0, await PosTestData.CountTransactionsAsync(_factory, register));
    }
}

/// <summary>Card sales in the gate (feature 012, T057; research R22, FR-037, FR-038): a settled card sale is signed whatever the gate says; one settled from <c>unclear</c> is not printed.</summary>
public sealed class FiscalGateCardTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public FiscalGateCardTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    [Fact]
    public async Task ASettledCardSale_IsSignedAndQueuedForPrinting()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 12.00m);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);

        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints p JOIN RegisterTransactions t ON t.Id = p.TransactionId WHERE t.RegisterId = @r AND p.Automatic = 1", ("@r", setup.RegisterId)));
        var body = JsonNode.Parse(await Scalar<string>("SELECT TOP 1 Body FROM FiscalRequests q JOIN FiscalReceipts f ON f.TransactionId = q.TransactionId WHERE f.RegisterId = @r", ("@r", setup.RegisterId)))!.AsObject();
        Assert.Equal(12.00m, (decimal?)Assert.Single(body["cbPayItems"]!.AsArray())!["Amount"]);
    }

    [Fact]
    public async Task ACardSaleSettledFromUnclear_IsSignedButNotPrintedAutomatically()
    {
        var setup = await _api.SeedAsync();
        await _api.MakeUnclearAsync(setup);
        Assert.True(_api.Fake.CompleteCheckout(setup.ReaderId, SumUpCheckoutStatus.Successful));
        _api.Advance(TimeSpan.FromSeconds(30));
        await _api.Sweeper.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints p JOIN RegisterTransactions t ON t.Id = p.TransactionId WHERE t.RegisterId = @r", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task ACardPaymentThatSucceeds_WhileTheGateWouldRefuse_IsStillRecordedAndSigned_AndLogged()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 8.00m);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = NULL WHERE Id = @r", ("@r", setup.RegisterId));
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);

        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Contains(_api.Logs, l => l.Text.Contains("FiscalGate bypassed") && l.Text.Contains("noReceiptPrinter"));
    }
}
