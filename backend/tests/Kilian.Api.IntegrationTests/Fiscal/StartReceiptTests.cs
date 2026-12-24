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
/// The start receipt and the fiscal steps (feature 012, T049, T060, T061; spec FR-010, FR-016; research R5, R7, R22): <c>POST /api/registers/{id}/special-receipts</c> refuses a start
/// receipt whose preconditions fail with their codes, records a kind 5 transaction without business day (next number, balance untouched) with a <c>Pending</c> fiscal receipt, its frozen
/// request and an automatic print, signs it through the stand-in middleware and prints it on the fake printer; a second start receipt is refused and a repeated id answers the same
/// result. Before the start receipt every recorder refuses, the card start before the amount goes to SumUp. The steps and the settings are idempotent stamps with history, and the
/// warnings of <c>getRegisterFiscal</c> follow them. The host is an E2E host with every fake on (relay, label connector, middleware).
/// </summary>
public sealed class StartReceiptTests : IDisposable
{
    private const string Special = "/api/registers/{0}/special-receipts";

    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory();
    private readonly PrinterApi _printers;
    private readonly FiscalApi _fiscal;

    public StartReceiptTests()
    {
        _printers = new PrinterApi(_factory);
        _fiscal = new FiscalApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    // ------------------------------------------------------------------ helpers

    private sealed record Reg(Guid Id, SeededPrinter? Printer);

    /// <summary>A register that is connected to its queue (status 1) with the Kassen-ID of the stand-in middleware; the preconditions of the start receipt hold unless a test breaks one.</summary>
    private async Task<Reg> SeedConnectedAsync(bool withPrinter = true, byte? status = 1)
    {
        var id = await FiscalTestData.SeedRegisterAsync(_factory, $"Kasse {Guid.NewGuid():N}");
        await FiscalTestData.FiscalizeAsync(_factory, id, status, FakeFiscalCloud.CashBoxIdentification, withPrinter: false);
        SeededPrinter? printer = null;
        if (withPrinter)
        {
            printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
            await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", id), ("@p", printer.Id));
            await _printers.ReportState(printer, PrinterReportedStatus.Ready);
            _printers.SetConnected(printer.Id, true);
        }

        await SetScuAsync(true);
        return new Reg(id, printer);
    }

    private Task SetScuAsync(bool registered) =>
        PosTestData.ExecuteAsync(
            _factory,
            registered
                ? "UPDATE FiscalSettings SET ScuRegisteredAt = SYSDATETIMEOFFSET(), ScuRegisteredById = @by, ScuRegisteredByName = N'Test'"
                : "UPDATE FiscalSettings SET ScuRegisteredAt = NULL, ScuRegisteredById = NULL, ScuRegisteredByName = NULL WHERE @by IS NOT NULL",
            ("@by", Guid.NewGuid()));

    private async Task<HttpResponseMessage> PostSpecial(Guid registerId, JsonNode body, Caller caller = Caller.Admin)
    {
        using var client = _factory.CreateClientAs(caller);
        return await client.PostAsync(string.Format(Special, registerId), SaleApi.Content(body));
    }

    private static JsonObject Start(Guid? id = null) => new() { ["id"] = (id ?? Guid.CreateVersion7()).ToString(), ["kind"] = "start" };

    private static async Task<JsonElement> Read(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private Task<T> Scalar<T>(string sql, params (string, object)[] parameters) => PosTestData.ScalarAsync<T>(_factory, sql, parameters);

    private async Task AssertRefused(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, (await Read(response)).GetProperty("code").GetString());
    }

    private static async Task WaitFor(Func<Task<bool>> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            await Task.Delay(100);
        }
    }

    // ------------------------------------------------------------------ preconditions

    [Fact]
    public async Task Start_OfARegisterWithoutAQueue_IsRefused_NotFiscalized()
    {
        var id = await FiscalTestData.SeedRegisterAsync(_factory, $"Kasse {Guid.NewGuid():N}");
        await SetScuAsync(true);

        using var response = await PostSpecial(id, Start());

        await AssertRefused(response, "notFiscalized");
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r", ("@r", id)));
    }

    [Fact]
    public async Task Start_WithoutAReceiptPrinter_IsRefused_NoReceiptPrinter()
    {
        var register = await SeedConnectedAsync(withPrinter: false);

        using var response = await PostSpecial(register.Id, Start());

        await AssertRefused(response, "noReceiptPrinter");
    }

    [Fact]
    public async Task Start_WithoutCompleteCompanyData_IsRefused_CompanyProfileIncomplete()
    {
        var register = await SeedConnectedAsync();
        await PosTestData.ExecuteAsync(_factory, "DELETE FROM CompanyProfile");
        try
        {
            using var response = await PostSpecial(register.Id, Start());

            await AssertRefused(response, "companyProfileIncomplete");
        }
        finally
        {
            await FiscalTestData.EnsureCompanyProfileAsync(_factory);
        }
    }

    [Fact]
    public async Task Start_WhileAnActiveTaxRateHasNoRksvCategory_IsRefused_WithTheNames()
    {
        var register = await SeedConnectedAsync();
        var rate = await PosTestData.ExecuteInsertAsync(_factory, "INSERT INTO TaxRates (Id, Percentage, IsActive, RksvCategory) VALUES (@id, 7.5, 1, NULL)", ("@id", Guid.NewGuid()));
        try
        {
            using var response = await PostSpecial(register.Id, Start());

            await AssertRefused(response, "missingRksvCategory");
            var names = (await Read(response)).GetProperty("details").GetProperty("names").EnumerateArray().Select(e => e.GetString()).ToList();
            Assert.Contains("7,5 %", names);
        }
        finally
        {
            await PosTestData.ExecuteAsync(_factory, "UPDATE TaxRates SET IsActive = 0 WHERE Id = @id", ("@id", rate));
        }
    }

    [Fact]
    public async Task Start_WithoutTheScuStep_IsRefused_ScuStepMissing()
    {
        var register = await SeedConnectedAsync();
        await SetScuAsync(false);

        using var response = await PostSpecial(register.Id, Start());

        await AssertRefused(response, "scuStepMissing");
        await SetScuAsync(true);
    }

    [Fact]
    public async Task SpecialReceipts_NeedTheRightPermissions_AndAValidBody()
    {
        var register = await SeedConnectedAsync();

        using var user = await PostSpecial(register.Id, Start(), Caller.User);
        using var noRole = await PostSpecial(register.Id, Start(), Caller.NoRole);
        using var anonymous = await PostSpecial(register.Id, Start(), Caller.Anonymous);
        using var unknown = await PostSpecial(Guid.NewGuid(), Start());
        using var noId = await PostSpecial(register.Id, new JsonObject { ["kind"] = "start" });
        using var noKind = await PostSpecial(register.Id, new JsonObject { ["id"] = Guid.NewGuid().ToString() });
        using var badKind = await PostSpecial(register.Id, new JsonObject { ["id"] = Guid.NewGuid().ToString(), ["kind"] = "yearly" });

        Assert.Equal(HttpStatusCode.Forbidden, user.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noRole.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noId.StatusCode);
        Assert.Equal("required", (await Read(noId)).GetProperty("errors").GetProperty("id")[0].GetString());
        Assert.Equal("required", (await Read(noKind)).GetProperty("errors").GetProperty("kind")[0].GetString());
        Assert.Equal("invalidValue", (await Read(badKind)).GetProperty("errors").GetProperty("kind")[0].GetString());
        Assert.Equal(0, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r", ("@r", register.Id)));
    }

    // ------------------------------------------------------------------ the start receipt

    [Fact]
    public async Task Start_RecordsKind5_WithoutDay_AndAFiscalReceipt_ItsFrozenRequest_AndAnAutomaticPrint()
    {
        var register = await SeedConnectedAsync();
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        var id = Guid.CreateVersion7();

        using var response = await PostSpecial(register.Id, Start(id));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Read(response);
        Assert.Equal(id, body.GetProperty("transactionId").GetGuid());
        Assert.Equal(1, body.GetProperty("number").GetInt32());
        Assert.Equal("start", body.GetProperty("kind").GetString());
        Assert.Equal("pending", body.GetProperty("fiscal").GetProperty("status").GetString());
        Assert.Contains(body.GetProperty("receiptPrint").GetProperty("outcome").GetString(), new[] { "queued", "pending" });

        Assert.Equal((byte)5, await Scalar<byte>("SELECT Kind FROM RegisterTransactions WHERE Id = @id", ("@id", id)));
        Assert.Equal(1, await Scalar<int>("SELECT CASE WHEN DayId IS NULL THEN 1 ELSE 0 END FROM RegisterTransactions WHERE Id = @id", ("@id", id)));
        Assert.Equal(0m, await Scalar<decimal>("SELECT Amount FROM RegisterTransactions WHERE Id = @id", ("@id", id)));
        Assert.Equal((0m, 1, 0m), await PosTestData.StateAsync(_factory, register.Id));
        Assert.Equal(1, await Scalar<int>("SELECT CASE WHEN OpenDayId IS NULL THEN 1 ELSE 0 END FROM RegisterStates WHERE RegisterId = @r", ("@r", register.Id)));
        Assert.Equal((byte)2, await Scalar<byte>("SELECT Status FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", register.Id)));

        Assert.Equal((byte)0, await Scalar<byte>("SELECT Status FROM FiscalReceipts WHERE TransactionId = @id", ("@id", id)));
        Assert.Equal(1, await Scalar<int>("SELECT PendingCount FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", register.Id)));
        Assert.Equal((byte)1, await Scalar<byte>("SELECT Mode FROM FiscalRequests WHERE OperationId = @id", ("@id", id)));
        var requestBody = JsonNode.Parse(await Scalar<string>("SELECT Body FROM FiscalRequests WHERE OperationId = @id", ("@id", id)))!.AsObject();
        Assert.Equal(id.ToString("D"), (string?)requestBody["cbReceiptReference"]);
        Assert.Equal(0x4154_2000_0000_4001L, (long?)requestBody["ftReceiptCase"]);
        Assert.Empty(requestBody["cbChargeItems"]!.AsArray());
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM ReceiptPrints WHERE TransactionId = @id AND Automatic = 1 AND Variant IN (1, 3)", ("@id", id)));
    }

    [Fact]
    public async Task Start_IsSignedThroughTheStandInMiddleware_AndPrintedOnTheFakePrinter()
    {
        var register = await SeedConnectedAsync();
        var id = Guid.CreateVersion7();

        using var response = await PostSpecial(register.Id, Start(id));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await Read(response);
        Assert.Equal("signed", body.GetProperty("fiscal").GetProperty("status").GetString());
        Assert.StartsWith("ft", body.GetProperty("fiscal").GetProperty("receiptNumber").GetString());
        Assert.Equal(0, await Scalar<int>("SELECT PendingCount FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", register.Id)));

        var printId = body.GetProperty("receiptPrint").GetProperty("id").GetGuid();
        await WaitFor(async () => await Scalar<byte>("SELECT Outcome FROM ReceiptPrints WHERE Id = @id", ("@id", printId)) == 1);
        var printed = Assert.Single(_factory.Services.GetRequiredService<FakeLabelConnector>().ReceiptsOf(register.Printer!.Id));
        Assert.Contains(" B ft", printed.DocumentName);
    }

    [Fact]
    public async Task ASecondStartReceipt_IsRefused_StartReceiptExists_AndTheSameIdAnswersTheSameResult()
    {
        var register = await SeedConnectedAsync();
        var id = Guid.CreateVersion7();
        using var first = await PostSpecial(register.Id, Start(id));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var created = await Read(first);

        using var second = await PostSpecial(register.Id, Start());
        using var repeat = await PostSpecial(register.Id, Start(id));

        await AssertRefused(second, "startReceiptExists");
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        var again = await Read(repeat);
        Assert.Equal(created.GetProperty("transactionId").GetGuid(), again.GetProperty("transactionId").GetGuid());
        Assert.Equal(created.GetProperty("number").GetInt32(), again.GetProperty("number").GetInt32());
        Assert.Equal(created.GetProperty("receiptPrint").GetProperty("id").GetGuid(), again.GetProperty("receiptPrint").GetProperty("id").GetGuid());
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r", ("@r", register.Id)));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r", ("@r", register.Id)));
    }

    [Fact]
    public async Task TheIdOfAnotherRegistersTransaction_IsAConflict()
    {
        var first = await SeedConnectedAsync();
        var second = await SeedConnectedAsync();
        var id = Guid.CreateVersion7();
        using var created = await PostSpecial(first.Id, Start(id));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        using var response = await PostSpecial(second.Id, Start(id));

        await AssertRefused(response, "idConflict");
    }

    // ------------------------------------------------------------------ before the start receipt

    [Fact]
    public async Task BeforeTheStartReceipt_EveryRecorderRefuses_AndTheCardStartMakesNoSumUpCall()
    {
        var register = await SeedConnectedAsync();
        var article = await SaleApi.SeedArticleAsync(_factory, 20m);
        var day = await PosTestData.SeedDayAsync(_factory, register.Id, PosTestData.Today(_factory));
        var sold = await PosTestData.SeedTransactionAsync(_factory, register.Id, day, 1, 9.90m);
        using var user = _factory.CreateClientAs(Caller.User);

        using var sale = await SaleApi.RecordAsync(user, register.Id, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(article, 1, 9.90m)));
        using var cancel = await user.PostAsync($"{SaleApi.TransactionUrl(register.Id, sold)}/cancel", SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString() }));
        using var movement = await user.PostAsync(
            $"/api/pos/registers/{register.Id}/cash-movements",
            SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString(), ["kind"] = "deposit", ["amount"] = 5m, ["reason"] = "Test" }));
        using var nullReceipt = await PostSpecial(register.Id, new JsonObject { ["id"] = Guid.CreateVersion7().ToString(), ["kind"] = "null" });
        using var card = await user.PostAsync(
            $"/api/pos/registers/{register.Id}/card-payment",
            SaleApi.Content(CardPaymentApi.StartBody(Guid.CreateVersion7(), article, 9.90m)));

        await AssertRefused(sale, "startReceiptMissing");
        await AssertRefused(cancel, "startReceiptMissing");
        await AssertRefused(movement, "startReceiptMissing");
        await AssertRefused(nullReceipt, "startReceiptMissing");
        await AssertRefused(card, "startReceiptMissing");
        Assert.Empty(_factory.Services.GetRequiredService<FakeSumUpClient>().Calls);
        Assert.Equal(1, await PosTestData.CountTransactionsAsync(_factory, register.Id));
    }

    [Fact]
    public async Task Stop_WithAWrongConfirmation_IsRefusedAsConfirmationMismatch()
    {
        var register = await SeedConnectedAsync();
        using var start = await PostSpecial(register.Id, Start());
        Assert.Equal(HttpStatusCode.Created, start.StatusCode);

        using var stop = await PostSpecial(register.Id, new JsonObject { ["id"] = Guid.CreateVersion7().ToString(), ["kind"] = "stop", ["confirmation"] = "x" });

        Assert.Equal(HttpStatusCode.Conflict, stop.StatusCode);
        Assert.Equal("confirmationMismatch", (await Read(stop)).GetProperty("code").GetString());
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r", ("@r", register.Id)));
    }

    // ------------------------------------------------------------------ the steps and the settings

    [Fact]
    public async Task TheScuStep_IsStampedOnce_ForAllRegisters_AndShownInTheSettings()
    {
        await SetScuAsync(false);
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var user = _factory.CreateClientAs(Caller.User);

        using var before = await admin.GetAsync("/api/fiscal/settings");
        using var first = await admin.PutAsync("/api/fiscal/settings/scu-registered", null);
        await Task.Delay(50);
        using var second = await admin.PutAsync("/api/fiscal/settings/scu-registered", null);
        using var forbidden = await user.GetAsync("/api/fiscal/settings");
        using var forbiddenPut = await user.PutAsync("/api/fiscal/settings/scu-registered", null);

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.NotNull(before.Headers.ETag);
        var initial = await Read(before);
        Assert.Equal(JsonValueKind.Null, initial.GetProperty("scuRegistered").ValueKind);
        Assert.False(initial.TryGetProperty("middlewareConnection", out _));
        var stamped = (await Read(first)).GetProperty("scuRegistered");
        Assert.False(string.IsNullOrEmpty(stamped.GetProperty("by").GetString()));
        Assert.Equal(stamped.GetProperty("at").GetDateTimeOffset(), (await Read(second)).GetProperty("scuRegistered").GetProperty("at").GetDateTimeOffset());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenPut.StatusCode);
    }

    [Fact]
    public async Task FonRegistered_IsAnIdempotentStamp_WithOneHistoryEntry()
    {
        var register = await SeedConnectedAsync();
        using var admin = _factory.CreateClientAs(Caller.Admin);

        using var first = await admin.PutAsync($"/api/registers/{register.Id}/fiscal/steps/fonRegistered", null);
        await Task.Delay(50);
        using var second = await admin.PutAsync($"/api/registers/{register.Id}/fiscal/steps/fonRegistered", null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var stamp = (await Read(first)).GetProperty("steps").GetProperty("fonRegistered");
        Assert.Equal(stamp.GetProperty("at").GetDateTimeOffset(), (await Read(second)).GetProperty("steps").GetProperty("fonRegistered").GetProperty("at").GetDateTimeOffset());
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = 9 AND EntityId = @id AND Changes LIKE '%fonRegistered%'", ("@id", register.Id)));
    }

    [Fact]
    public async Task StartReceiptChecked_NeedsTheStartReceipt_IsIdempotent_AndClearsTheWarning()
    {
        var register = await SeedConnectedAsync();
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var missing = await admin.PutAsync($"/api/registers/{register.Id}/fiscal/steps/startReceiptChecked", null);
        await AssertRefused(missing, "startReceiptMissing");
        using var start = await PostSpecial(register.Id, Start());
        Assert.Equal(HttpStatusCode.Created, start.StatusCode);

        using var before = await admin.GetAsync($"/api/registers/{register.Id}/fiscal");
        using var first = await admin.PutAsync($"/api/registers/{register.Id}/fiscal/steps/startReceiptChecked", null);
        await Task.Delay(50);
        using var second = await admin.PutAsync($"/api/registers/{register.Id}/fiscal/steps/startReceiptChecked", null);
        using var after = await admin.GetAsync($"/api/registers/{register.Id}/fiscal");

        Assert.Contains("startReceiptUnchecked", (await Read(before)).GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
        var stamp = (await Read(first)).GetProperty("steps").GetProperty("startReceiptChecked");
        Assert.Equal(stamp.GetProperty("at").GetDateTimeOffset(), (await Read(second)).GetProperty("steps").GetProperty("startReceiptChecked").GetProperty("at").GetDateTimeOffset());
        Assert.DoesNotContain("startReceiptUnchecked", (await Read(after)).GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
        Assert.Equal(1, await Scalar<int>("SELECT COUNT(*) FROM HistoryEntries WHERE EntityType = 9 AND EntityId = @id AND Changes LIKE '%startReceiptChecked%'", ("@id", register.Id)));
    }

    [Fact]
    public async Task FonDeregistered_NeedsTheStopReceipt()
    {
        var register = await SeedConnectedAsync(status: 2);
        using var admin = _factory.CreateClientAs(Caller.Admin);

        using var refused = await admin.PutAsync($"/api/registers/{register.Id}/fiscal/steps/fonDeregistered", null);
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterFiscalStates SET Status = 3 WHERE RegisterId = @r", ("@r", register.Id));
        using var stamped = await admin.PutAsync($"/api/registers/{register.Id}/fiscal/steps/fonDeregistered", null);

        await AssertRefused(refused, "notStopped");
        Assert.Equal(HttpStatusCode.OK, stamped.StatusCode);
        Assert.Equal(JsonValueKind.Object, (await Read(stamped)).GetProperty("steps").GetProperty("fonDeregistered").ValueKind);
    }

    [Fact]
    public async Task TheSteps_AnswerNotFound_ForAnUnknownStepOrRegister_AndForbidden_ForAUser()
    {
        var register = await SeedConnectedAsync();
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var user = _factory.CreateClientAs(Caller.User);

        using var step = await admin.PutAsync($"/api/registers/{register.Id}/fiscal/steps/nonsense", null);
        using var unknown = await admin.PutAsync($"/api/registers/{Guid.NewGuid()}/fiscal/steps/fonRegistered", null);
        using var forbidden = await user.PutAsync($"/api/registers/{register.Id}/fiscal/steps/fonRegistered", null);
        using var overview = await admin.GetAsync($"/api/registers/{Guid.NewGuid()}/fiscal");
        using var overviewForbidden = await user.GetAsync($"/api/registers/{register.Id}/fiscal");

        Assert.Equal(HttpStatusCode.NotFound, step.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, overview.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, overviewForbidden.StatusCode);
    }

    [Fact]
    public async Task TheWarnings_OfTheFiscalOverview_FollowTheStamps()
    {
        var register = await SeedConnectedAsync(withPrinter: false);
        await SetScuAsync(false);
        using var admin = _factory.CreateClientAs(Caller.Admin);

        using var response = await admin.GetAsync($"/api/registers/{register.Id}/fiscal");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Read(response);
        Assert.Equal("connected", body.GetProperty("status").GetString());
        var warnings = body.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()).ToList();
        Assert.Contains("scuStepMissing", warnings);
        Assert.Contains("noReceiptPrinter", warnings);
        Assert.DoesNotContain("startReceiptUnchecked", warnings);
        await SetScuAsync(true);
        using var later = await admin.GetAsync($"/api/registers/{register.Id}/fiscal");
        Assert.DoesNotContain("scuStepMissing", (await Read(later)).GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
    }
}
