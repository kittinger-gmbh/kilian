using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Printers;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The log lines of the fiscal path against plan Principle III (feature 012, T112): the cloud client logs the operation, the HTTP status and the duration only, never
/// headers, bodies or credentials; the signing worker logs its queue, operation, failure kind and status only; the structured events of the fiscal path carry short
/// values, and no receipt content, amount, article name or card data. <c>FiscalGate bypassed</c> (the card sale that succeeded while the gate would refuse) carries the
/// register and the code only. Each check runs over the captured log records of a real scenario, so the checks are not vacuous.
/// </summary>
public sealed class FiscalLogTests : IDisposable
{
    private const string ArticleMarker = "LOGMARK Artikel";
    /// <summary>The template of a message (the logger adds it to every structured line); it is not a value.</summary>
    private const string Template = "{OriginalFormat}";

    private static readonly Regex CloudCallLine = new(
        @"^Fiscal cloud call (echo|sign|journal) (answered \d{3}|timed out|failed without an answer) after \d+ ms$",
        RegexOptions.CultureInvariant);

    private static readonly string[] CloudKeys = ["Operation", "StatusCode", "ElapsedMs"];
    private static readonly string[] WorkerKeys = ["QueueId", "OperationId", "Kind", "StatusCode"];

    private readonly KilianFactory _factory;
    private readonly CardPaymentApi _api;
    private readonly PrinterApi _printers;
    private readonly FiscalApi _fiscal;

    public FiscalLogTests()
    {
        _factory = FiscalApi.NewE2EFactory(autoPrint: true, extra: new Dictionary<string, string?> { ["CardPayments:SweepIntervalSeconds"] = "0" });
        _factory.LogProvider = new CapturingLoggerProvider();
        _api = new CardPaymentApi(_factory);
        _printers = new PrinterApi(_factory);
        _fiscal = new FiscalApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    private IEnumerable<CapturedLog> Logs => ((CapturingLoggerProvider)_factory.LogProvider!).Entries;

    private static bool IsCategory(CapturedLog log, string name) => log.Category.EndsWith(name, StringComparison.Ordinal);

    /// <summary>The fiscal lines: the fiscal events and the cloud and worker lines (their text starts with the event name).</summary>
    private IEnumerable<CapturedLog> FiscalLines => Logs.Where(log =>
        log.Text.StartsWith("Fiscal", StringComparison.Ordinal) || log.Text.Contains("fiscalQueue", StringComparison.Ordinal));

    /// <summary>The text and the structured values of a line (without the template).</summary>
    private static string AllText(CapturedLog log) =>
        log.Text + " " + string.Join(' ', log.Values.Where(v => v.Key != Template).Select(v => v.Key + "=" + v.Value));

    private static void AssertKeysWithin(CapturedLog log, string[] allowed) =>
        Assert.All(log.Values.Keys.Where(key => key != Template), key => Assert.Contains(key, allowed));

    private async Task WaitForAsync(Func<Task<bool>> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            await Task.Delay(100);
        }
    }

    private Task<T> Scalar<T>(string sql, params (string, object)[] p) => PosTestData.ScalarAsync<T>(_factory, sql, p);

    private async Task<CardPaymentApi.Setup> SeedAsync()
    {
        var setup = await _api.SeedAsync();
        var printer = await _printers.SeedPrinter($"Bondrucker {Guid.NewGuid():N}", isDefault: false, withCertificate: true, model: PrinterModel.TSP143);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = @p WHERE Id = @r", ("@r", setup.RegisterId), ("@p", printer.Id));
        await _printers.ReportState(printer, PrinterReportedStatus.Ready);
        _printers.SetConnected(printer.Id, true);
        return setup;
    }

    /// <summary>Connects a spare register to a fiskaltrust queue (<c>PUT .../fiscal/queue</c>): the queue probe sends the echo and the status journal, which carries the key.</summary>
    private async Task ConnectSpareRegisterAsync()
    {
        var registerId = await FiscalTestData.SeedRegisterAsync(_factory, $"Kasse {Guid.NewGuid():N}");
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var current = await admin.GetAsync($"/api/registers/{registerId:D}");
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/registers/{registerId:D}/fiscal/queue")
        {
            Content = SaleApi.Content(new JsonObject { ["queueId"] = Guid.NewGuid().ToString() }),
        };
        request.Headers.TryAddWithoutValidation("If-Match", current.Headers.ETag!.Tag);
        using var connected = await admin.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, connected.StatusCode);
    }

    /// <summary>A cash sale and a card sale, with a distinctive article name and amounts, both signed; then the connection status (echo and journal).</summary>
    private async Task<CardPaymentApi.Setup> RunScenarioAsync()
    {
        var setup = await SeedAsync();
        await ConnectSpareRegisterAsync();
        var marked = await SaleApi.SeedArticleAsync(_factory, 20m, ArticleMarker);

        using (var user = _factory.CreateClientAs(Caller.User))
        {
            using var sold = await SaleApi.RecordAsync(user, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(marked, 3, 12.37m)));
            Assert.True(sold.IsSuccessStatusCode, $"The sale was refused: {(int)sold.StatusCode}");
        }

        var card = Guid.CreateVersion7();
        using (var started = await _api.StartAsync(setup.RegisterId, CardPaymentApi.StartBody(card, setup.ArticleId, 27.30m)))
        {
            Assert.Equal(HttpStatusCode.Created, started.StatusCode);
        }

        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);
        await WaitForAsync(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r AND Status = 1", ("@r", setup.RegisterId)) == 2);

        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var connection = await admin.GetAsync("/api/fiscal/connection");
        Assert.Equal(HttpStatusCode.OK, connection.StatusCode);
        return setup;
    }

    // ------------------------------------------------------------------ the cloud client

    [Fact]
    public async Task FiscalCloudClient_LogsOperationStatusAndDuration_AndNothingElse()
    {
        await RunScenarioAsync();

        var lines = Logs.Where(log => IsCategory(log, nameof(FiscalCloudClient))).ToList();

        // Non-vacuity: echo, sign and journal were each logged, once per call.
        foreach (var operation in new[] { "echo", "sign", "journal" })
        {
            Assert.Contains(lines, log => log.Text.StartsWith($"Fiscal cloud call {operation} answered ", StringComparison.Ordinal));
        }

        Assert.All(lines, log =>
        {
            Assert.Matches(CloudCallLine, log.Text);
            AssertKeysWithin(log, CloudKeys);
            Assert.True(long.TryParse(log.Values.GetValueOrDefault("ElapsedMs"), out var ms) && ms >= 0);
            Assert.DoesNotContain("x-", log.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("{", AllText(log), StringComparison.Ordinal);
        });
        Assert.All(lines.Where(log => log.Text.Contains("answered", StringComparison.Ordinal)), log =>
        {
            Assert.True(int.TryParse(log.Values.GetValueOrDefault("StatusCode"), NumberStyles.None, CultureInfo.InvariantCulture, out var status) && status is >= 100 and < 600);
        });
    }

    [Fact]
    public async Task FiscalCloudClient_WhenTheCloudIsUnreachable_LogsTheFailureWithoutTheException()
    {
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        await RunScenarioUnsignedAsync();

        var lines = Logs.Where(log => IsCategory(log, nameof(FiscalCloudClient))).ToList();

        Assert.Contains(lines, log => log.Text.Contains("failed without an answer", StringComparison.Ordinal));
        Assert.All(lines, log =>
        {
            Assert.Matches(CloudCallLine, log.Text);
            AssertKeysWithin(log, CloudKeys);
            Assert.DoesNotContain("Exception", AllText(log), StringComparison.Ordinal);
            Assert.DoesNotContain("http", AllText(log), StringComparison.OrdinalIgnoreCase);
        });
    }

    /// <summary>A card sale and a cash sale while the cloud is unreachable: nothing is signed, the failures are logged.</summary>
    private async Task RunScenarioUnsignedAsync()
    {
        var setup = await SeedAsync();
        using var user = _factory.CreateClientAs(Caller.User);
        using var sold = await SaleApi.RecordAsync(user, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(setup.ArticleId, 1, 9.90m)));
        Assert.True(sold.IsSuccessStatusCode);
        await WaitForAsync(async () => Logs.Any(log => IsCategory(log, nameof(FiscalSigningWorker))));
    }

    // ------------------------------------------------------------------ the signing worker

    [Fact]
    public async Task FiscalSigningWorker_WhenASignFails_LogsOperationKindAndStatusOnly()
    {
        await _fiscal.SetFakeFiscalCloudAsync("unreachable");
        await RunScenarioUnsignedAsync();

        var lines = Logs.Where(log => IsCategory(log, nameof(FiscalSigningWorker))).ToList();

        Assert.Contains(lines, log => log.Values.ContainsKey("Kind") && log.Values.ContainsKey("OperationId"));
        Assert.All(lines, log =>
        {
            AssertKeysWithin(log, WorkerKeys);
            Assert.DoesNotContain("{", AllText(log), StringComparison.Ordinal);
            Assert.DoesNotContain("cbPayItems", AllText(log), StringComparison.Ordinal);
            Assert.DoesNotContain("ftCashBoxID", AllText(log), StringComparison.Ordinal);
            Assert.DoesNotContain(ArticleMarker, AllText(log), StringComparison.Ordinal);
        });

        // Let the worker finish, so that the scenario ends in a signed state.
        await _fiscal.SetFakeFiscalCloudAsync("ok");
        await WaitForAsync(async () => await Scalar<int>("SELECT COUNT(*) FROM FiscalReceipts WHERE Status = 1") >= 1);
    }

    // ------------------------------------------------------------------ the gate and the events

    [Fact]
    public async Task FiscalGateBypassed_IsLoggedWithTheRegisterAndTheCodeOnly()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 8.00m);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Registers SET ReceiptPrinterId = NULL WHERE Id = @r", ("@r", setup.RegisterId));
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.PollAsync(setup.RegisterId);

        var bypass = Assert.Single(Logs, log => log.Text.StartsWith("FiscalGate bypassed ", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, bypass.Level);
        Assert.Equal(setup.RegisterId.ToString(), bypass.Values.GetValueOrDefault("RegisterId"), ignoreCase: true);
        Assert.Equal("noReceiptPrinter", bypass.Values.GetValueOrDefault("Code"));
        AssertKeysWithin(bypass, ["RegisterId", "Code"]);
        Assert.Equal(2, bypass.Values.Count(v => v.Key != Template));
    }

    [Fact]
    public async Task FiscalLines_CarryNoReceiptContentAmountsNamesOrBodies()
    {
        await RunScenarioAsync();

        var lines = FiscalLines.ToList();

        // Non-vacuity: the fiscal path logged real lines.
        Assert.NotEmpty(lines);
        Assert.All(lines, log =>
        {
            Assert.True(log.Text.Length <= 200, "A fiscal log line is too long for a bare event.");
            var text = AllText(log);
            Assert.DoesNotContain(ArticleMarker, text, StringComparison.Ordinal);
            Assert.DoesNotContain("12,37", text, StringComparison.Ordinal);
            Assert.DoesNotContain("12.37", text, StringComparison.Ordinal);
            Assert.DoesNotContain("27,30", text, StringComparison.Ordinal);
            Assert.DoesNotContain("27.30", text, StringComparison.Ordinal);
            Assert.DoesNotContain("cbPayItems", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ftReceiptIdentification", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ftCashBoxID", text, StringComparison.Ordinal);
            Assert.All(log.Values.Where(v => v.Key != Template).Select(v => v.Value), value => Assert.True(value.Length <= 64, "A fiscal log value is too long for an identifier or a code."));
        });
    }
}
