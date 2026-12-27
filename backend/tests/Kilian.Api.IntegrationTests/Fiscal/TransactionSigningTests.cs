using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Fiscal;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// Every 010 recording is signed (feature 012, T069; spec FR-001 to FR-003, research R4, R5): a sale, cancellation, deposit and withdrawal each insert exactly one <c>Pending</c>
/// <c>FiscalReceipts</c> row with the frozen request of their case in the recording's own transaction; the <c>sign</c> doorbell rings after the commit, never before; a repeated
/// finalize (010 FR-029) inserts nothing more; the stand-in middleware completes the rows of every queue in number order; and the responses carry <c>fiscal.status = pending</c>
/// and <c>receiptPrint</c> while the details later show <c>signed</c> with the receipt number. E2E host, automatic printer off.
/// </summary>
public sealed class TransactionSigningTests : IDisposable
{
    private const long SaleCase = 0x4154_2000_0000_0001;
    private const long VoidSaleCase = 0x4154_2000_0004_0001;
    private const long PaymentTransferCase = 0x4154_2000_0000_0002;

    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: false);
    private readonly FiscalApi _fiscal;

    public TransactionSigningTests() => _fiscal = new FiscalApi(_factory);

    public void Dispose() => _factory.Dispose();

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private sealed record Setup(Guid RegisterId, Guid ArticleId, Guid QueueId);

    private async Task<Setup> SeedAsync()
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var article = await SaleApi.SeedArticleAsync(_factory, 20m);
        var queue = await Scalar<Guid>("SELECT FiscalQueueId FROM Registers WHERE Id = @r", ("@r", register.RegisterId));
        return new Setup(register.RegisterId, article, queue);
    }

    private async Task<HttpResponseMessage> SellAsync(Setup setup, Guid id)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        return await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(setup.ArticleId, 2, 9.90m)));
    }

    private async Task<HttpResponseMessage> CancelAsync(Setup setup, Guid saleId, Guid id)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        return await client.PostAsync(
            $"{SaleApi.TransactionUrl(setup.RegisterId, saleId)}/cancel",
            SaleApi.Content(new JsonObject { ["id"] = id.ToString() }));
    }

    private async Task<HttpResponseMessage> MoveCashAsync(Setup setup, Guid id, string kind)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        return await client.PostAsync(
            $"/api/pos/registers/{setup.RegisterId}/cash-movements",
            SaleApi.Content(new JsonObject { ["id"] = id.ToString(), ["kind"] = kind, ["amount"] = 5m, ["reason"] = "Test" }));
    }

    private async Task WaitSignedAsync(Guid transactionId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @id", ("@id", transactionId)) == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "Not signed in time.");
            await Task.Delay(100);
        }
    }

    // ------------------------------------------------------------------ one pending row with the frozen body

    [Fact]
    public async Task ASale_InsertsOnePendingReceipt_WithTheFrozenSaleRequest()
    {
        var setup = await SeedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        var id = Guid.CreateVersion7();

        using var response = await SellAsync(setup, id);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await AssertOnePendingAsync(id, SaleCase, setup.QueueId);
        var body = await BodyOf(id);
        Assert.Equal(id.ToString("D"), (string?)body["cbReceiptReference"]);
        Assert.Equal(19.80m, (decimal?)Assert.Single(body["cbChargeItems"]!.AsArray())!["Amount"]);
        Assert.Null(body["cbPreviousReceiptReference"]);
    }

    [Fact]
    public async Task ACancellation_InsertsOnePendingVoid_WhoseRequestCarriesThePreviousReceiptReference()
    {
        var setup = await SeedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        var sale = Guid.CreateVersion7();
        var cancellation = Guid.CreateVersion7();
        (await SellAsync(setup, sale)).Dispose();

        using var response = await CancelAsync(setup, sale, cancellation);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await AssertOnePendingAsync(cancellation, VoidSaleCase, setup.QueueId);
        var body = await BodyOf(cancellation);
        Assert.Equal(sale.ToString("D"), (string?)body["cbPreviousReceiptReference"]);
        Assert.Equal(-19.80m, (decimal?)Assert.Single(body["cbChargeItems"]!.AsArray())!["Amount"]);
    }

    [Theory]
    [InlineData("deposit")]
    [InlineData("withdrawal")]
    public async Task ACashMovement_InsertsOnePendingPaymentTransfer(string kind)
    {
        var setup = await SeedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 50m);
        var id = Guid.CreateVersion7();

        using var response = await MoveCashAsync(setup, id, kind);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await AssertOnePendingAsync(id, PaymentTransferCase, setup.QueueId);
        var body = await BodyOf(id);
        Assert.Equal(id.ToString("D"), (string?)body["cbReceiptReference"]);
        Assert.Null(body["cbPreviousReceiptReference"]);
    }

    private async Task AssertOnePendingAsync(Guid id, long receiptCase, Guid queueId)
    {
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE TransactionId = @id", ("@id", id)));
        Assert.Equal((byte)0, await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @id", ("@id", id)));
        Assert.Equal(receiptCase, await Scalar<long>("SELECT ReceiptCase FROM FiscalReceipts WHERE TransactionId = @id", ("@id", id)));
        Assert.Equal(queueId, await Scalar<Guid>("SELECT QueueId FROM FiscalReceipts WHERE TransactionId = @id", ("@id", id)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalRequests WHERE OperationId = @id AND TransactionId = @id", ("@id", id)));
        var body = await BodyOf(id);
        Assert.Equal(receiptCase, (long?)body["ftReceiptCase"]);
        Assert.Equal(queueId.ToString("D"), (string?)body["ftQueueID"]);
    }

    private async Task<JsonObject> BodyOf(Guid id) =>
        JsonNode.Parse(await Scalar<string>("SELECT Body FROM FiscalRequests WHERE OperationId = @id", ("@id", id)))!.AsObject();

    // ------------------------------------------------------------------ Verrechnungskonto (feature 017, T066, research R13)

    private const long ClearingCase = 0x4154_2000_0000_0067;
    private const long ReturnFlag = 0x0002L << 16;
    private static int _clearingNumber = 3500;

    private async Task<Guid> ClearingArticleAsync()
    {
        var account = await PosTestData.SeedClearingAccountAsync(_factory, (short)Interlocked.Increment(ref _clearingNumber));
        var category = await PosTestData.SeedCommissionCategoryAsync(_factory, account);
        return await PosTestData.SeedCommissionArticleAsync(_factory, category, SaleApi.UniqueName("Karte"));
    }

    [Fact]
    public async Task ASaleWithOnlyVerrechnungLines_AndAReturnOfOne_IsSignedWithVatRateZero_NeverAMissingCategory()
    {
        var setup = await SeedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        var card = await ClearingArticleAsync();
        var id = Guid.CreateVersion7();
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await SaleApi.RecordAsync(
            client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(card, 2m, 5.00m), SaleApi.Line(card, -1m, 3.00m)));

        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {text}");
        await AssertOnePendingAsync(id, SaleCase, setup.QueueId);
        var items = (await BodyOf(id))["cbChargeItems"]!.AsArray();
        Assert.Equal(
            [(10.00m, 0m, ClearingCase), (-3.00m, 0m, ClearingCase | ReturnFlag)],
            items.Select(i => ((decimal)i!["Amount"]!, (decimal)i["VATRate"]!, (long)i["ftChargeItemCase"]!)));
        await _fiscal.SetFakeFiscalCloudAsync("ok");
        await WaitSignedAsync(id);
    }

    // ------------------------------------------------------------------ the worker is signalled after the commit

    [Fact]
    public async Task TheWorker_SendsOnlyAfterTheCommit_NeverBefore()
    {
        var setup = await SeedAsync();
        var seenAtCall = new List<int>();

        // READPAST skips rows that another connection still holds an exclusive lock on: an uncommitted insert is not counted. The hook runs while the cloud call is in flight.
        _fiscal.Cloud.BeforeAnswer = (call, _) =>
        {
            seenAtCall.Add(PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM FiscalReceipts WITH (READPAST) WHERE RegisterId = @r", ("@r", setup.RegisterId)).GetAwaiter().GetResult());
            return Task.CompletedTask;
        };

        var id = Guid.CreateVersion7();
        (await SellAsync(setup, id)).Dispose();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @id", ("@id", id)) == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "The sale was not signed.");
            await Task.Delay(50);
        }

        Assert.NotEmpty(seenAtCall);
        Assert.All(seenAtCall, count => Assert.Equal(1, count));
    }

    // ------------------------------------------------------------------ idempotent finalize

    [Fact]
    public async Task ARepeatedFinalize_CreatesNoSecondReceipt_NoSecondRequest_AndNoSecondPendingCount()
    {
        var setup = await SeedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        var id = Guid.CreateVersion7();

        (await SellAsync(setup, id)).Dispose();
        using var again = await SellAsync(setup, id);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalRequests WHERE TransactionId = @id", ("@id", id)));
        Assert.Equal(1, await Scalar<int>("SELECT PendingCount FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task ARepeatedCancellation_CreatesNoSecondReceipt()
    {
        var setup = await SeedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        var sale = Guid.CreateVersion7();
        var cancellation = Guid.CreateVersion7();
        (await SellAsync(setup, sale)).Dispose();
        (await CancelAsync(setup, sale, cancellation)).Dispose();

        using var again = await CancelAsync(setup, sale, cancellation);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(2, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalRequests WHERE TransactionId = @id", ("@id", cancellation)));
    }

    // ------------------------------------------------------------------ signing in number order, two queues

    [Fact]
    public async Task SigningThroughTheFakeRelay_CompletesRowsInNumberOrder_AcrossTwoRegistersOnTwoQueues()
    {
        var first = await SeedAsync();
        var second = await SeedAsync();
        Assert.NotEqual(first.QueueId, second.QueueId);
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");

        var ids = new List<(Setup Setup, Guid Id)>();
        for (var i = 0; i < 4; i++)
        {
            foreach (var setup in new[] { first, second })
            {
                var id = Guid.CreateVersion7();
                (await SellAsync(setup, id)).Dispose();
                ids.Add((setup, id));
            }
        }

        await _fiscal.SetFakeFiscalCloudAsync("ok");
        foreach (var (_, id) in ids)
        {
            await WaitSignedAsync(id);
        }

        foreach (var setup in new[] { first, second })
        {
            // The stand-in counts per queue in the order it signs: ftReceiptIdentification is "ft{hex}#{counter}", so the counters read in number order are 1, 2, 3, 4.
            var counters = new List<int>();
            foreach (var (owner, id) in ids.Where(x => x.Setup == setup))
            {
                var identification = await Scalar<string>("SELECT ReceiptIdentification FROM FiscalReceipts WHERE TransactionId = @id", ("@id", id));
                counters.Add(int.Parse(identification[(identification.IndexOf('#') + 1)..], System.Globalization.CultureInfo.InvariantCulture));
                Assert.Equal(owner.QueueId, await Scalar<Guid>("SELECT QueueId FROM FiscalReceipts WHERE TransactionId = @id", ("@id", id)));
            }

            Assert.Equal([1, 2, 3, 4], counters);
            Assert.Equal(0, await Scalar<int>("SELECT PendingCount FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        }
    }

    // ------------------------------------------------------------------ what the responses show

    [Fact]
    public async Task TheResponse_ShowsPending_WithTheReceiptPrint_AndTheDetailsLaterShowSignedWithTheReceiptNumber()
    {
        var setup = await SeedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        var id = Guid.CreateVersion7();

        using var response = await SellAsync(setup, id);

        var recorded = await Read(response);
        Assert.Equal("pending", recorded.GetProperty("fiscal").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, recorded.GetProperty("fiscal").GetProperty("receiptNumber").ValueKind);
        Assert.Equal("queued", recorded.GetProperty("receiptPrint").GetProperty("outcome").GetString());
        Assert.NotEqual(Guid.Empty, recorded.GetProperty("receiptPrint").GetProperty("id").GetGuid());

        await _fiscal.SetFakeFiscalCloudAsync("ok");
        await WaitSignedAsync(id);
        using var client = _factory.CreateClientAs(Caller.User);
        using var details = await client.GetAsync(SaleApi.TransactionUrl(setup.RegisterId, id));
        var fiscal = (await Read(details)).GetProperty("fiscal");
        Assert.Equal("signed", fiscal.GetProperty("status").GetString());
        Assert.StartsWith("ft", fiscal.GetProperty("receiptNumber").GetString());
        Assert.Equal(FakeFiscalCloud.CashBoxIdentification, fiscal.GetProperty("cashBoxIdentification").GetString());
    }

    [Fact]
    public async Task ACashMovement_AnswersFiscalPending_AndNoReceiptPrint()
    {
        var setup = await SeedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 20m);

        using var response = await MoveCashAsync(setup, Guid.CreateVersion7(), "withdrawal");

        var body = await Read(response);
        Assert.Equal("pending", body.GetProperty("fiscal").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("receiptPrint").ValueKind);
    }
}
