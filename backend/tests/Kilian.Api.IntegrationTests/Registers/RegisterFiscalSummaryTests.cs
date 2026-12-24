using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Fiscal;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;

namespace Kilian.Api.IntegrationTests.Registers;

/// <summary>
/// <c>RegisterFiscalSummary</c> on the register list that <c>/kassa</c> reads (feature 012, T079; research R25, spec FR-022a, FR-038): the fiscal status, whether the start receipt was
/// checked, the open outage, whether the receipt printer is ready, and <c>receiptsNotPrinted</c>, the sales and cancellations of today without a printed original (failed or expired
/// automatic print, none after "Ergebnis unklar"). A print that is still queued or pending is on its way and does not count; deposits, withdrawals and earlier days never do.
/// </summary>
public sealed class RegisterFiscalSummaryTests : IDisposable
{
    private readonly KilianFactory _factory = FiscalApi.NewE2EFactory(autoPrint: false);
    private readonly PrinterApi _printers;

    public RegisterFiscalSummaryTests() => _printers = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    private sealed record Setup(Guid RegisterId, Guid ArticleId, Guid PrinterId);

    /// <summary>A register in operation whose receipt printer is a TSP143, connected and ready.</summary>
    private async Task<Setup> SeedAsync(bool ready = true)
    {
        var register = await SaleApi.SeedRegisterAsync(_factory);
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", register.RegisterId), ("@p", printer.Id));
        if (ready)
        {
            await _printers.ReportState(printer, PrinterReportedStatus.Ready);
            _printers.SetConnected(printer.Id, true);
        }

        return new Setup(register.RegisterId, await SaleApi.SeedArticleAsync(_factory, 20m), printer.Id);
    }

    private async Task<Guid> SellAsync(Setup setup)
    {
        using var client = _factory.CreateClientAs(Caller.User);
        var id = Guid.CreateVersion7();
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(setup.ArticleId, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    private async Task<JsonElement> TileAsync(Guid registerId, Caller caller = Caller.User)
    {
        using var client = _factory.CreateClientAs(caller);
        using var response = await client.GetAsync("/api/registers");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == registerId).GetProperty("fiscal").Clone();
    }

    private Task SetPrintOutcomeAsync(Guid transactionId, byte outcome, string? reason = null) =>
        PosTestData.ExecuteAsync(
            _factory,
            "UPDATE ReceiptPrints SET Outcome = @o, Reason = @r WHERE TransactionId = @t",
            ("@t", transactionId), ("@o", outcome), ("@r", (object?)reason ?? DBNull.Value));

    // ------------------------------------------------------------------ status

    [Theory]
    [InlineData(null, "notFiscalized")]
    [InlineData((byte)0, "notFiscalized")]
    [InlineData((byte)1, "connected")]
    [InlineData((byte)2, "inOperation")]
    [InlineData((byte)3, "stopped")]
    public async Task TheStatus_FollowsTheFiscalState(byte? state, string expected)
    {
        var setup = await SeedAsync();
        await PosTestData.ExecuteAsync(_factory, "DELETE FROM RegisterFiscalStates WHERE RegisterId = @r", ("@r", setup.RegisterId));
        if (state is { } value)
        {
            await PosTestData.ExecuteAsync(_factory, "INSERT INTO RegisterFiscalStates (RegisterId, Status, PendingCount) VALUES (@r, @s, 0)", ("@r", setup.RegisterId), ("@s", value));
        }

        var tile = await TileAsync(setup.RegisterId);

        Assert.Equal(expected, tile.GetProperty("status").GetString());
        Assert.False(tile.GetProperty("startReceiptChecked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, tile.GetProperty("outageSince").ValueKind);
        Assert.Equal(JsonValueKind.Null, tile.GetProperty("outageKind").ValueKind);
        Assert.Equal(0, tile.GetProperty("receiptsNotPrinted").GetInt32());
    }

    [Fact]
    public async Task TheStartReceiptIsChecked_OnceItCarriesTheStamp()
    {
        var setup = await SeedAsync();
        var queue = await Scalar<Guid>("SELECT FiscalQueueId FROM Registers WHERE Id = @r", ("@r", setup.RegisterId));
        var version = await FiscalTestData.EnsureCompanyProfileAsync(_factory);
        var start = await FiscalTestData.InsertTransactionAsync(_factory, setup.RegisterId, 90, kind: 5, dayId: null, amount: 0m);
        await FiscalTestData.SeedFiscalReceiptAsync(_factory, start, setup.RegisterId, queue, version, 90, status: 1, receiptIdentification: "ft1#1");
        Assert.False((await TileAsync(setup.RegisterId)).GetProperty("startReceiptChecked").GetBoolean());

        await PosTestData.ExecuteAsync(
            _factory,
            "UPDATE FiscalReceipts SET CheckedAt = SYSDATETIMEOFFSET(), CheckedById = @by, CheckedByName = N'Admin' WHERE TransactionId = @t",
            ("@t", start), ("@by", Guid.NewGuid()));

        Assert.True((await TileAsync(setup.RegisterId)).GetProperty("startReceiptChecked").GetBoolean());
    }

    [Fact]
    public async Task AnOpenOutage_ShowsItsStartAndKind_AnEndedOneDoesNot()
    {
        var setup = await SeedAsync();
        var started = _factory.Time.GetUtcNow().AddMinutes(-5);
        await FiscalTestData.SeedOutageAsync(_factory, setup.RegisterId, started.AddDays(-2), started.AddDays(-1));

        var quiet = await TileAsync(setup.RegisterId);
        Assert.Equal(JsonValueKind.Null, quiet.GetProperty("outageSince").ValueKind);

        await FiscalTestData.SeedOutageAsync(_factory, setup.RegisterId, started, null);

        var open = await TileAsync(setup.RegisterId);
        Assert.Equal(started, open.GetProperty("outageSince").GetDateTimeOffset());
        Assert.Equal("deviceFailed", open.GetProperty("outageKind").GetString());
    }

    // ------------------------------------------------------------------ the printer

    [Fact]
    public async Task PrinterReady_IsTrueForAReadyPrinter_FalseForANotConnectedOneAndWithoutAPrinter()
    {
        var ready = await SeedAsync(ready: true);
        var offline = await SeedAsync(ready: false);
        var none = await SeedAsync(ready: true);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = NULL WHERE Id = @r", ("@r", none.RegisterId));

        Assert.True((await TileAsync(ready.RegisterId)).GetProperty("printerReady").GetBoolean());
        Assert.False((await TileAsync(offline.RegisterId)).GetProperty("printerReady").GetBoolean());
        Assert.False((await TileAsync(none.RegisterId)).GetProperty("printerReady").GetBoolean());

        await _printers.ReportState(new SeededPrinter(ready.PrinterId, "x", null), PrinterReportedStatus.Paused);
        Assert.False((await TileAsync(ready.RegisterId)).GetProperty("printerReady").GetBoolean());
    }

    // ------------------------------------------------------------------ receipts not printed

    [Fact]
    public async Task ASaleWhoseAutomaticPrintFailedOrExpired_Counts_UntilItIsPrinted()
    {
        var setup = await SeedAsync();
        var failed = await SellAsync(setup);
        var expired = await SellAsync(setup);
        var printed = await SellAsync(setup);
        await SetPrintOutcomeAsync(failed, 2, "printerUnavailable");
        await SetPrintOutcomeAsync(expired, 2, "expired");
        await SetPrintOutcomeAsync(printed, 1);

        Assert.Equal(2, (await TileAsync(setup.RegisterId)).GetProperty("receiptsNotPrinted").GetInt32());

        using var client = _factory.CreateClientAs(Caller.User);
        using var reprint = await client.PostAsync(
            $"{SaleApi.TransactionUrl(setup.RegisterId, failed)}/receipt-prints",
            SaleApi.Content(new JsonObject { ["printId"] = Guid.CreateVersion7().ToString() }));
        Assert.Equal(HttpStatusCode.OK, reprint.StatusCode);

        Assert.Equal(1, (await TileAsync(setup.RegisterId)).GetProperty("receiptsNotPrinted").GetInt32());
    }

    [Fact]
    public async Task AQueuedOrPendingPrintIsOnItsWay_UntilItIsOlderThanTheExpiry()
    {
        var setup = await SeedAsync();
        var queued = await SellAsync(setup);
        var pending = await SellAsync(setup);
        await SetPrintOutcomeAsync(pending, 0);

        Assert.Equal(0, (await TileAsync(setup.RegisterId)).GetProperty("receiptsNotPrinted").GetInt32());

        _factory.Time.Advance(TimeSpan.FromMinutes(3));

        Assert.Equal(2, (await TileAsync(setup.RegisterId)).GetProperty("receiptsNotPrinted").GetInt32());
        Assert.NotEqual(queued, pending);
    }

    [Fact]
    public async Task ASaleWithoutAnyPrint_AndACancellation_Count_ButDepositsWithdrawalsAndUnknownOutcomesDoNot()
    {
        var setup = await SeedAsync();
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 40m);
        var noPrint = await SellAsync(setup);
        await PosTestData.ExecuteAsync(_factory, "DELETE FROM ReceiptPrints WHERE TransactionId = @t", ("@t", noPrint));
        var unknown = await SellAsync(setup);
        await SetPrintOutcomeAsync(unknown, 3);
        using var client = _factory.CreateClientAs(Caller.User);
        using var cancel = await client.PostAsync(
            $"{SaleApi.TransactionUrl(setup.RegisterId, unknown)}/cancel",
            SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString() }));
        Assert.Equal(HttpStatusCode.Created, cancel.StatusCode);
        await PosTestData.ExecuteAsync(_factory, "UPDATE ReceiptPrints SET Outcome = 2, Reason = N'expired' WHERE TransactionId <> @u AND TransactionId <> @n", ("@u", unknown), ("@n", noPrint));
        foreach (var kind in new[] { "deposit", "withdrawal" })
        {
            using var movement = await client.PostAsync(
                $"/api/pos/registers/{setup.RegisterId}/cash-movements",
                SaleApi.Content(new JsonObject { ["id"] = Guid.CreateVersion7().ToString(), ["kind"] = kind, ["amount"] = 5m, ["reason"] = "Test" }));
            Assert.Equal(HttpStatusCode.Created, movement.StatusCode);
        }

        // The sale without a row and the cancellation (failed above) count; the sale with an unknown outcome does not.
        Assert.Equal(2, (await TileAsync(setup.RegisterId)).GetProperty("receiptsNotPrinted").GetInt32());
    }

    [Fact]
    public async Task OnlyTodaysSalesCount_AndEachRegisterCountsItsOwn()
    {
        var setup = await SeedAsync();
        var other = await SeedAsync();
        var earlier = await SellAsync(setup);
        await SellAsync(other);
        await SetPrintOutcomeAsync(earlier, 2, "expired");
        var yesterday = PosTestData.Today(_factory).AddDays(-1).ToDateTime(TimeOnly.MinValue);
        var dayId = (await PosTestData.TransactionAsync(_factory, earlier)).DayId;
        await PosTestData.ExecuteAsync(_factory, "UPDATE RegisterDays SET Date = @d, Status = 2 WHERE Id = @id", ("@d", yesterday), ("@id", dayId));

        Assert.Equal(0, (await TileAsync(setup.RegisterId)).GetProperty("receiptsNotPrinted").GetInt32());
        Assert.Equal(0, (await TileAsync(other.RegisterId)).GetProperty("receiptsNotPrinted").GetInt32());
    }

    [Fact]
    public async Task TheSingleRegisterAnswersTheSameSummary()
    {
        var setup = await SeedAsync();
        var sale = await SellAsync(setup);
        await SetPrintOutcomeAsync(sale, 2, "expired");
        using var client = _factory.CreateClientAs(Caller.User);

        using var response = await client.GetAsync($"/api/registers/{setup.RegisterId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var fiscal = json.RootElement.GetProperty("fiscal");
        Assert.Equal("inOperation", fiscal.GetProperty("status").GetString());
        Assert.Equal(1, fiscal.GetProperty("receiptsNotPrinted").GetInt32());
        Assert.True(fiscal.GetProperty("printerReady").GetBoolean());
    }
}
