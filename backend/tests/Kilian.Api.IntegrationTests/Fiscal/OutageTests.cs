using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// Outages and late signing (feature 012, T089, T122; spec US6, FR-017 to FR-020; research R5, R6, R26): the race and recovery tests of the outage handling. A double-signed, lost or out-of-order
/// receipt breaks the RKSV chain, so the order of the catch-up, the lookup before the late request, the single closing null receipt (also when two workers store the last result at the
/// same time), the one open outage per register and <c>PendingCount</c> are tested against the database. The signing worker is stepped by hand (<see cref="FiscalSigningWorker.RunPassAsync"/>)
/// or its steps are played one at a time (<see cref="FiscalRequestService"/>); <see cref="FakeFiscalCloud"/> answers like fiskaltrust (stored responses by operation id, lookup, late flag).
/// The background loop of the E2E host is switched off here.
/// </summary>
public sealed class OutageTests : IAsyncLifetime
{
    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: false, extra: FiscalApi.ManualWorker);
    private readonly FiscalApi _api;
    private readonly PrinterApi _printers;

    public OutageTests()
    {
        _api = new FiscalApi(_factory);
        _printers = new PrinterApi(_factory);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        _factory.Dispose();
        return Task.CompletedTask;
    }

    private FakeFiscalCloud Cloud => _api.Cloud;

    // ------------------------------------------------------------------ helpers

    private sealed record Setup(Guid RegisterId, Guid QueueId, Guid ArticleId, SeededPrinter Printer);

    /// <summary>A register in operation (queue, ready receipt printer on a TSP143) and an article.</summary>
    private async Task<Setup> SeedAsync()
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", register.RegisterId), ("@p", printer.Id));
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(printer.Id, true);
        var queue = await Scalar<Guid>("SELECT FiscalQueueId FROM Registers WHERE Id = @r", ("@r", register.RegisterId));
        return new Setup(register.RegisterId, queue, await SaleApi.SeedArticleAsync(_factory, 20m), printer);
    }

    private async Task<Guid> SellAsync(Setup setup)
    {
        var id = Guid.CreateVersion7();
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(setup.ArticleId, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    private async Task<Guid> NullReceiptAsync(Setup setup)
    {
        var id = Guid.CreateVersion7();
        using var client = _factory.CreateClientAs(Caller.User);
        using var response = await client.PostAsync(
            $"/api/registers/{setup.RegisterId}/special-receipts",
            SaleApi.Content(new JsonObject { ["id"] = id.ToString(), ["kind"] = "null" }));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    private Task<T> Scalar<T>(string sql, params (string, object)[] parameters) => PosTestData.ScalarAsync<T>(_factory, sql, parameters);

    /// <summary>The outage mark of the 3 s rule for a receipt, as the print does it (no 3 s wait).</summary>
    private async Task<bool> MarkAsync(Guid transactionId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<OutageService>().MarkReceiptAsync(transactionId, "middlewareTimeout", CancellationToken.None);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private sealed record Handed(Guid OperationId, string Mode, string Body);

    /// <summary>One <c>next</c>: the request claimed, or <c>null</c> when nothing is to be sent.</summary>
    private async Task<Handed?> NextRequestAsync(Guid queueId)
    {
        using var scope = _factory.Services.CreateScope();
        var outcome = await scope.ServiceProvider.GetRequiredService<FiscalRequestService>().NextAsync(queueId, CancellationToken.None);
        return outcome.Document is { } document ? new Handed(document.OperationId, document.Mode, document.Body) : null;
    }

    private async Task<FiscalResultOutcome> PostAsync(Guid operationId, FiscalResultInput answer)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FiscalRequestService>().ResultAsync(operationId, answer, CancellationToken.None);
    }

    /// <summary>What the cloud answered to a call: the HTTP status, the body and the result as the worker would hand it to <see cref="FiscalRequestService.ResultAsync"/>.</summary>
    private sealed record CloudAnswer(int HttpStatus, string? Body, FiscalResultInput Input);

    /// <summary>One sign call through the real client to the fake cloud (a body, its <c>x-operation-id</c>), as the worker makes it.</summary>
    private async Task<CloudAnswer> SignAsync(string body, Guid operationId)
    {
        using var scope = _factory.Services.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<FiscalCloudClient>();
        try
        {
            var response = await client.SignAsync(body, operationId, CancellationToken.None);
            return new CloudAnswer(response.StatusCode, response.Body, FiscalResultInput.Answered(response.StatusCode, response.Body));
        }
        catch (FiscalCloudException exception) when (exception.Kind == FiscalCloudErrorKind.BadRequest)
        {
            return new CloudAnswer(exception.StatusCode!.Value, exception.ResponseBody, FiscalResultInput.Answered(exception.StatusCode.Value, exception.ResponseBody ?? string.Empty));
        }
        catch (FiscalCloudException)
        {
            return new CloudAnswer(0, null, FiscalResultInput.Unreachable("timeout"));
        }
    }

    /// <summary>The sign calls the cloud received from <paramref name="since"/> on, with the mode read from the receipt case flags (lookup <c>0x8000</c>, late <c>0x0001</c>).</summary>
    private List<(Guid OperationId, string Mode, string Queue)> CallsSince(int since) =>
        Cloud.Calls.Where(call => call.Path == "sign").Skip(since).Select(call => (call.OperationId, ModeOf(call.Body), call.Queue)).ToList();

    private static string ModeOf(string body)
    {
        var receiptCase = JsonNode.Parse(body)!["ftReceiptCase"]!.GetValue<ulong>();
        return (receiptCase & (0x8000UL << 16)) != 0 ? "lookup" : (receiptCase & (0x0001UL << 16)) != 0 ? "late" : "normal";
    }

    private int SignCallCount => Cloud.Calls.Count(call => call.Path == "sign");

    /// <summary>One pass of the signing worker over every queue, to the end. Returns the sign calls it made (operation, mode) for <paramref name="queueId"/> in order.</summary>
    private async Task<List<(Guid OperationId, string Mode)>> RunWorkerAsync(Guid queueId)
    {
        var before = SignCallCount;
        await _api.Worker.RunPassAsync(CancellationToken.None);
        return CallsSince(before).Where(call => call.Queue == queueId.ToString("D")).Select(call => (call.OperationId, call.Mode)).ToList();
    }

    private async Task<(byte Status, DateTimeOffset? OutageReceiptAt, Guid? OutageId)> ReceiptAsync(Guid transactionId)
    {
        var status = await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @t", ("@t", transactionId));
        var at = await Scalar<object>("SELECT OutageReceiptAt FROM FiscalReceipts WHERE TransactionId = @t", ("@t", transactionId));
        var outage = await Scalar<object>("SELECT OutageId FROM FiscalReceipts WHERE TransactionId = @t", ("@t", transactionId));
        return (status, at is DBNull ? null : (DateTimeOffset)at, outage is DBNull ? null : (Guid)outage);
    }

    private async Task AssertPendingCountAsync(Guid registerId)
    {
        var counted = await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r AND Status = 0", ("@r", registerId));
        Assert.Equal(counted, await Scalar<int>("SELECT PendingCount FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", registerId)));
    }

    private Task<int> OpenOutagesAsync(Guid registerId) =>
        Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r AND EndedAt IS NULL", ("@r", registerId));

    private async Task<HttpResponseMessage> PostPrintAsync(Setup setup, Guid transactionId)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        return await client.PostAsync(
            $"/api/pos/registers/{setup.RegisterId}/transactions/{transactionId}/receipt-prints",
            SaleApi.Content(new JsonObject { ["printId"] = Guid.CreateVersion7().ToString() }));
    }

    private async Task<string> NormalBodyAsync(Guid transactionId) =>
        await Scalar<string>("SELECT Body FROM FiscalRequests WHERE OperationId = @t", ("@t", transactionId));

    // ------------------------------------------------------------------ 3 s mark against a late result

    [Fact]
    public async Task AResultBeforeTheThreeSecondMark_SignsInTime_AndNoOutageReceiptIsMarked()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        var normal = await NormalBodyAsync(sale);

        // The print request waits for the signature; the result comes at about 2 s (well inside the 3 s).
        var printing = PostPrintAsync(setup, sale);
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.Equal(FiscalResultOutcome.Stored, await PostAsync(sale, (await SignAsync(normal, sale)).Input));

        using var print = await printing;
        var body = await ReadAsync(print);
        Assert.Equal("original", body.GetProperty("variant").GetString());
        var receipt = await ReceiptAsync(sale);
        Assert.Equal((byte)1, receipt.Status);
        Assert.Null(receipt.OutageReceiptAt);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        await AssertPendingCountAsync(setup.RegisterId);
    }

    [Fact]
    public async Task AfterTheMark_TheNormalResultIsAcceptedOnlyAsAReplay200()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        var normal = await NormalBodyAsync(sale);
        var signedBeforeTimeout = await SignAsync(normal, sale); // the cloud signed, KILIAN never saw the answer
        using var print = await PostPrintAsync(setup, sale);
        Assert.Equal("outageOriginal", (await ReadAsync(print)).GetProperty("variant").GetString());
        Assert.Equal(1, await OpenOutagesAsync(setup.RegisterId));

        var replay = await SignAsync(normal, sale);
        Assert.Equal(200, replay.HttpStatus);
        var result = await PostAsync(sale, replay.Input);

        Assert.Equal(FiscalResultOutcome.Stored, result);
        var receipt = await ReceiptAsync(sale);
        Assert.Equal((byte)1, receipt.Status);
        Assert.Equal(signedBeforeTimeout.Body, await Scalar<string>("SELECT ResponseBody FROM FiscalRequests WHERE OperationId = @t", ("@t", sale)));
        await AssertPendingCountAsync(setup.RegisterId);
    }

    [Fact]
    public async Task AfterTheMark_ANormalResultWith201_IsNotAccepted_TheReceiptGoesToLookup()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        var normal = await NormalBodyAsync(sale);
        using var print = await PostPrintAsync(setup, sale);
        Assert.Equal("outageOriginal", (await ReadAsync(print)).GetProperty("variant").GetString());

        var result = await PostAsync(sale, (await SignAsync(normal, sale)).Input);

        Assert.Equal(FiscalResultOutcome.Stored, result);
        Assert.Equal((byte)0, (await ReceiptAsync(sale)).Status);
        var next = await NextRequestAsync(setup.QueueId);
        Assert.Equal("lookup", next!.Mode);
        Assert.Equal(FiscalOperationIds.Lookup(sale), next.OperationId);
        await AssertPendingCountAsync(setup.RegisterId);
    }

    // ------------------------------------------------------------------ catch-up order and the lookup

    [Fact]
    public async Task FiveOutageRowsAcrossTwoQueues_AreSignedInNumberOrder_PerQueue()
    {
        var first = await SeedAsync();
        var second = await SeedAsync();
        var firstSales = new List<Guid>();
        var secondSales = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            firstSales.Add(await SellAsync(first));
            if (i < 2)
            {
                secondSales.Add(await SellAsync(second));
            }
        }

        foreach (var id in firstSales.Concat(secondSales))
        {
            Assert.True(await MarkAsync(id));
        }

        var before = SignCallCount;
        await _api.Worker.RunPassAsync(CancellationToken.None);
        var calls = CallsSince(before);
        var handedFirst = calls.Where(call => call.Queue == first.QueueId.ToString("D")).Select(call => (call.OperationId, call.Mode)).ToList();
        var handedSecond = calls.Where(call => call.Queue == second.QueueId.ToString("D")).Select(call => (call.OperationId, call.Mode)).ToList();

        // Per row lookup then late; the rows of a queue come in number order.
        Assert.Equal(firstSales.SelectMany(s => new[] { FiscalOperationIds.Lookup(s), FiscalOperationIds.Late(s) }), handedFirst.Take(6).Select(h => h.OperationId));
        Assert.Equal(secondSales.SelectMany(s => new[] { FiscalOperationIds.Lookup(s), FiscalOperationIds.Late(s) }), handedSecond.Take(4).Select(h => h.OperationId));
        foreach (var id in firstSales.Concat(secondSales))
        {
            Assert.Equal((byte)2, (await ReceiptAsync(id)).Status);
        }

        await AssertPendingCountAsync(first.RegisterId);
        await AssertPendingCountAsync(second.RegisterId);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE Status = 0 AND RegisterId IN (@a, @b)", ("@a", first.RegisterId), ("@b", second.RegisterId)));
    }

    [Fact]
    public async Task Lookup_Found_SignsTheRowAsSigned_AndNoLateRequestIsCreated()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        var original = await SignAsync(await NormalBodyAsync(sale), sale); // signed, the answer was lost
        Assert.True(await MarkAsync(sale));

        var handed = await RunWorkerAsync(setup.QueueId);

        Assert.Equal("lookup", handed[0].Mode);
        var receipt = await ReceiptAsync(sale);
        Assert.Equal((byte)1, receipt.Status);
        Assert.Equal(JsonNode.Parse(original.Body!)!["ftReceiptIdentification"]!.GetValue<string>(), await Scalar<string>("SELECT ReceiptIdentification FROM FiscalReceipts WHERE TransactionId = @t", ("@t", sale)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM FiscalRequests WHERE TransactionId = @t AND Mode = 3", ("@t", sale)));
        await AssertPendingCountAsync(setup.RegisterId);
    }

    [Fact]
    public async Task Lookup_NotFound_SendsTheLateRequestWithTheOriginalMoment_AndSignsLate()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        var normal = JsonNode.Parse(await NormalBodyAsync(sale))!.AsObject();
        Assert.True(await MarkAsync(sale));

        var handed = await RunWorkerAsync(setup.QueueId);

        Assert.Equal(["lookup", "late"], handed.Take(2).Select(h => h.Mode));
        Assert.Equal((byte)2, (await ReceiptAsync(sale)).Status);
        var late = JsonNode.Parse(await Scalar<string>("SELECT Body FROM FiscalRequests WHERE OperationId = @o", ("@o", FiscalOperationIds.Late(sale))))!.AsObject();
        Assert.Equal((string?)normal["cbReceiptMoment"], (string?)late["cbReceiptMoment"]);
        Assert.Equal((long)normal["ftReceiptCase"]! | (0x0001L << 16), (long)late["ftReceiptCase"]!);
        var lookup = JsonNode.Parse(await Scalar<string>("SELECT Body FROM FiscalRequests WHERE OperationId = @o", ("@o", FiscalOperationIds.Lookup(sale))))!.AsObject();
        Assert.Equal((long)normal["ftReceiptCase"]! | (0x8000L << 16), (long)lookup["ftReceiptCase"]!);
        await AssertPendingCountAsync(setup.RegisterId);
    }

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "fiskaltrust", name));

    [Theory]
    [InlineData(400)]
    [InlineData(404)]
    public async Task Lookup_AnsweredWithAProblemBodyWithoutFtState_IsClosedAsNotFound_AndNextHandsOutTheLateRequest(int httpStatus)
    {
        // Recorded in spike S1: a lookup of an unknown receipt is answered with HTTP 400 and a problem body that has no ftState.
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        Assert.True(await MarkAsync(sale));
        var lookup = await NextRequestAsync(setup.QueueId);
        Assert.Equal("lookup", lookup!.Mode);

        var result = await PostAsync(lookup.OperationId, FiscalResultInput.Answered(httpStatus, Fixture("lookup-not-found.response.json")));

        Assert.Equal(FiscalResultOutcome.Stored, result);
        Assert.Equal((byte)0, (await ReceiptAsync(sale)).Status);
        Assert.Equal(httpStatus, await Scalar<short>("SELECT HttpStatus FROM FiscalRequests WHERE OperationId = @o AND CompletedAt IS NOT NULL", ("@o", lookup.OperationId)));
        var late = await NextRequestAsync(setup.QueueId);
        Assert.Equal("late", late!.Mode);
        Assert.Equal(FiscalOperationIds.Late(sale), late.OperationId);
    }

    [Fact]
    public async Task ANormalRequest_AnsweredWith400AndTheSameBody_IsNotClosedAsNotFound()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);

        var result = await PostAsync(sale, FiscalResultInput.Answered(400, Fixture("lookup-not-found.response.json")));

        Assert.Equal(FiscalResultOutcome.Stored, result);
        Assert.Equal((byte)0, (await ReceiptAsync(sale)).Status);
    }

    // ------------------------------------------------------------------ the closing null receipt

    [Fact]
    public async Task WhenTheLastOutageRowIsSigned_TheClosingNullReceiptIsCreatedOnce_AndEndsTheOutageWhenSigned()
    {
        var setup = await SeedAsync();
        var sales = new[] { await SellAsync(setup), await SellAsync(setup) };
        foreach (var sale in sales)
        {
            Assert.True(await MarkAsync(sale));
        }

        var outage = (await ReceiptAsync(sales[0])).OutageId;
        Assert.NotNull(outage);
        Assert.Equal(2, await Scalar<int>("SELECT AffectedCount FROM FiscalOutages WHERE Id = @o", ("@o", outage!.Value)));

        await RunWorkerAsync(setup.QueueId);

        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 6", ("@r", setup.RegisterId)));
        var closing = await Scalar<Guid>("SELECT Id FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 6", ("@r", setup.RegisterId));
        Assert.Equal((byte)1, (await ReceiptAsync(closing)).Status);
        Assert.Equal(closing, await Scalar<Guid>("SELECT EndedByTransactionId FROM FiscalOutages WHERE Id = @o", ("@o", outage.Value)));
        Assert.Equal(0, await OpenOutagesAsync(setup.RegisterId));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Automatic = 1", ("@t", closing)));
        await AssertPendingCountAsync(setup.RegisterId);
    }

    [Fact]
    public async Task TwoWorkersStoringTheLastResultAtOnce_CreateExactlyOneClosingNullReceipt()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        Assert.True(await MarkAsync(sale));

        var lookup = (await NextRequestAsync(setup.QueueId))!;
        Assert.Equal(FiscalResultOutcome.Stored, await PostAsync(lookup.OperationId, (await SignAsync(lookup.Body, lookup.OperationId)).Input));

        var late = (await NextRequestAsync(setup.QueueId))!;
        Assert.Equal("late", late.Mode);
        var answer = (await SignAsync(late.Body, late.OperationId)).Input;

        var responses = await Task.WhenAll(Task.Run(() => PostAsync(late.OperationId, answer)), Task.Run(() => PostAsync(late.OperationId, answer)));

        Assert.All(responses, r => Assert.Equal(FiscalResultOutcome.Stored, r));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND Kind = 6", ("@r", setup.RegisterId)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r AND ReceiptCase & 65535 = 8192", ("@r", setup.RegisterId)));
        await AssertPendingCountAsync(setup.RegisterId);
    }

    // ------------------------------------------------------------------ device failure

    [Fact]
    public async Task ADeviceFailure_OpensAnOutageOnTheFirstFailedResponse_AStillFailedNullReceiptLeavesItOpen_ASuccessfulOneEndsIt()
    {
        var setup = await SeedAsync();
        Cloud.Mode = FakeFiscalCloudMode.DeviceFailed;
        var sale = await SellAsync(setup);

        await RunWorkerAsync(setup.QueueId);

        Assert.Equal((byte)3, (await ReceiptAsync(sale)).Status);
        Assert.Equal(1, await OpenOutagesAsync(setup.RegisterId));
        var outage = await Scalar<Guid>("SELECT Id FROM FiscalOutages WHERE RegisterId = @r AND EndedAt IS NULL", ("@r", setup.RegisterId));
        Assert.Equal((byte)1, await Scalar<byte>("SELECT Kind FROM FiscalOutages WHERE Id = @o", ("@o", outage)));
        Assert.Equal(1, await Scalar<int>("SELECT AffectedCount FROM FiscalOutages WHERE Id = @o", ("@o", outage)));
        Assert.Equal(outage, (await ReceiptAsync(sale)).OutageId);
        Assert.Equal(outage, await Scalar<Guid>("SELECT OpenOutageId FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId)));

        var stillFailed = await NullReceiptAsync(setup);
        await RunWorkerAsync(setup.QueueId);
        Assert.Equal((byte)3, (await ReceiptAsync(stillFailed)).Status);
        Assert.Equal(1, await OpenOutagesAsync(setup.RegisterId));

        Cloud.Mode = FakeFiscalCloudMode.Ok;
        var recovered = await NullReceiptAsync(setup);
        await RunWorkerAsync(setup.QueueId);

        Assert.Equal((byte)1, (await ReceiptAsync(recovered)).Status);
        Assert.Equal(0, await OpenOutagesAsync(setup.RegisterId));
        Assert.Equal(recovered, await Scalar<Guid>("SELECT EndedByTransactionId FROM FiscalOutages WHERE Id = @o", ("@o", outage)));
        Assert.Equal(1, await Scalar<int>("SELECT CASE WHEN OpenOutageId IS NULL THEN 1 ELSE 0 END FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        await AssertPendingCountAsync(setup.RegisterId);
    }

    [Fact]
    public async Task AnUnreachableOutageFollowedByADeviceFailure_KeepsOneOutage()
    {
        var setup = await SeedAsync();
        var first = await SellAsync(setup);
        Assert.True(await MarkAsync(first));
        var outage = (await ReceiptAsync(first)).OutageId!.Value;
        var second = await SellAsync(setup);

        // The second sale reaches the middleware, whose signature device has failed.
        Cloud.Mode = FakeFiscalCloudMode.DeviceFailed;
        var secondBody = await NormalBodyAsync(second);
        Assert.Equal(FiscalResultOutcome.Stored, await PostAsync(second, (await SignAsync(secondBody, second)).Input));

        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal((byte)2, await Scalar<byte>("SELECT Kind FROM FiscalOutages WHERE Id = @o", ("@o", outage)));
        Assert.Equal(2, await Scalar<int>("SELECT AffectedCount FROM FiscalOutages WHERE Id = @o", ("@o", outage)));
        Assert.Equal(outage, (await ReceiptAsync(second)).OutageId);
        Assert.Contains("scuFailed", await Scalar<string>("SELECT Cause FROM FiscalOutages WHERE Id = @o", ("@o", outage)));
        Assert.Contains("middlewareTimeout", await Scalar<string>("SELECT Cause FROM FiscalOutages WHERE Id = @o", ("@o", outage)));
    }

    // ------------------------------------------------------------------ the unprinted cash movement is signed normally

    [Fact]
    public async Task AnUnprintedCashMovement_StaysPending_AndIsSignedWithoutTheLateFlagInQueueOrder()
    {
        var setup = await SeedAsync();
        var movement = Guid.CreateVersion7();
        using (var client = _factory.CreateClientAs(Caller.User))
        {
            await SellAsync(setup); // opens the day and gives cash
            using var response = await client.PostAsync(
                $"/api/pos/registers/{setup.RegisterId}/cash-movements",
                SaleApi.Content(new JsonObject { ["id"] = movement.ToString(), ["kind"] = "deposit", ["amount"] = 5m, ["reason"] = "Test" }));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        var handed = await RunWorkerAsync(setup.QueueId);

        Assert.All(handed, h => Assert.Equal("normal", h.Mode));
        var receipt = await ReceiptAsync(movement);
        Assert.Equal((byte)1, receipt.Status);
        Assert.Null(receipt.OutageReceiptAt);
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r", ("@r", setup.RegisterId)));
    }

    // ------------------------------------------------------------------ SC-003

    [Fact]
    public async Task AfterRecovery_NoRowIsPendingTenMinutesLater_With100OutageRows()
    {
        var setup = await SeedAsync();
        var sales = new List<Guid>();
        for (var i = 0; i < 100; i++)
        {
            sales.Add(await SellAsync(setup));
        }

        foreach (var sale in sales)
        {
            Assert.True(await MarkAsync(sale));
        }

        Assert.Equal(100, await Scalar<int>("SELECT PendingCount FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        _factory.Time.Advance(TimeSpan.FromMinutes(10));

        await RunWorkerAsync(setup.QueueId);

        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r AND Status = 0", ("@r", setup.RegisterId)));
        Assert.Equal(0, await Scalar<int>("SELECT PendingCount FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(100, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r AND Status = 2", ("@r", setup.RegisterId)));
        Assert.Equal(0, await OpenOutagesAsync(setup.RegisterId));
        Assert.Null(await NextRequestAsync(setup.QueueId));
    }
}

/// <summary>
/// A card sale that is settled while the cloud cashbox does not answer (feature 012, T089; spec FR-017, edge cases "card payment succeeds while the security device is down"): 013's sweeper
/// records it, the automatic printer prints the outage original and the Zweitschrift as two pages of one job, and it is signed late like a cash sale once the middleware is back, with the
/// closing null receipt. E2E host with the fake SumUp client, the fake printer and the fake cloud cashbox.
/// </summary>
public sealed class OutageCardSaleTests : IDisposable
{
    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: true, extra: new Dictionary<string, string?> { ["CardPayments:SweepIntervalSeconds"] = "0" });
    private readonly CardPaymentApi _cards;
    private readonly PrinterApi _printers;
    private readonly FiscalApi _fiscal;

    public OutageCardSaleTests()
    {
        _cards = new CardPaymentApi(_factory);
        _printers = new PrinterApi(_factory);
        _fiscal = new FiscalApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    private static async Task WaitForAsync(Func<Task<bool>> condition, int seconds = 30)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task ACardSale_SettledDuringUnreachable_IsPrintedAsOutageOriginalPlusZweitschrift_AndSignedLateLikeACashSale()
    {
        var setup = await _cards.SeedAsync();
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", setup.RegisterId), ("@p", printer.Id));
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(printer.Id, true);
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        var saleId = Guid.CreateVersion7();
        await _cards.StartOkAsync(setup, 12.40m, saleId);
        _cards.Advance(FakeSumUpClient.SuccessDelay);

        await _cards.Sweeper.RunOnceAsync(CancellationToken.None);

        // Printed by the automatic printer: one job of two pages, two rows (variants 3 and 4).
        await WaitForAsync(async () => await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Outcome = 1", ("@t", saleId)) == 2);
        var jobs = _factory.Services.GetRequiredService<FakeLabelConnector>().ReceiptsOf(printer.Id);
        var job = Assert.Single(jobs);
        Assert.Equal(2, job.Pages.Count);
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Variant = 3", ("@t", saleId)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t AND Variant = 4", ("@t", saleId)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r AND EndedAt IS NULL AND Kind = 2", ("@r", setup.RegisterId)));

        // The cloud is back: the sale is signed late, the closing null receipt follows and ends the outage; nothing is printed again for the sale.
        await _fiscal.SetFakeFiscalCloudAsync("ok");
        await WaitForAsync(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r AND EndedAt IS NOT NULL", ("@r", setup.RegisterId)) == 1);
        Assert.Equal((byte)2, await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @t", ("@t", saleId)));
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r AND Status = 0", ("@r", setup.RegisterId)));
        Assert.Equal(0, await Scalar<int>("SELECT PendingCount FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(2, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @t", ("@t", saleId)));
    }
}
