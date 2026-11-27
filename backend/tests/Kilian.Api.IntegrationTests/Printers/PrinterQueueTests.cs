using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Kilian.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// The printer queue and its clearing (feature 011, US5, T073; research R4, R6; data-model.md "PrinterCommands"): the queue a state report
/// stores and <c>GET /api/printers/{id}</c> shows, <c>POST /api/printers/{id}/queue/clear</c> with its command lifecycle (Pending, Done,
/// Failed, Expired by conditional updates), the connector's result endpoint, the log line and the 24 h purge. The connector is played by the test.
/// </summary>
public sealed class PrinterQueueTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterQueueTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string ClearUrl(Guid printerId) => $"/api/printers/{printerId:D}/queue/clear";

    private static string ResultUrl(Guid commandId) => $"/api/printer-connector/commands/{commandId:D}/result";

    private TestLabelRelay Relay(KilianFactory? factory = null) => (TestLabelRelay)(factory ?? _factory).Services.GetRequiredService<ILabelRelay>();

    private async Task<SeededPrinter> ReadyPrinter(string name = "Laden")
    {
        var printer = await _api.SeedPrinter(name);
        _api.SetConnected(printer.Id, true);
        await _api.ReportState(printer, PrinterReportedStatus.Ready);
        return printer;
    }

    private async Task<PrinterCommand?> Command(Guid commandId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return await db.PrinterCommands.AsNoTracking().FirstOrDefaultAsync(c => c.Id == commandId);
    }

    private async Task<PrinterCommand> WaitForPendingCommand(Guid printerId, Task<HttpResponseMessage> request)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (DateTime.UtcNow < deadline)
        {
            if (request.IsCompleted)
            {
                using var early = await request;
                throw new InvalidOperationException($"The request ended with {(int)early.StatusCode} before a command was stored.");
            }

            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            if (await db.PrinterCommands.AsNoTracking().Where(c => c.PrinterId == printerId && c.Status == PrinterCommandStatus.Pending).OrderByDescending(c => c.CreatedAt).FirstOrDefaultAsync() is { } row)
            {
                return row;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("No printer command appeared.");
    }

    // ------------------------------------------------------------------ the queue in the details

    [Fact]
    public async Task StateWithAQueue_IsShownInTheDetails_OldestFirstWithMore()
    {
        var printer = await ReadyPrinter();
        using var connector = _api.ConnectorClient(printer);
        var first = _factory.Time.GetUtcNow().AddMinutes(-3);
        var second = first.AddMinutes(1);
        var body = $"{{\"status\":\"ready\",\"queue\":[" +
            $"{{\"handedOverAt\":\"{first:O}\",\"labelCount\":24,\"state\":\"printing\"}}," +
            $"{{\"handedOverAt\":\"{second:O}\",\"labelCount\":3,\"state\":\"waiting\"}}],\"queueMore\":7}}";

        using var put = await connector.PutAsync("/api/printer-connector/state", Json(body));
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        using var user = _factory.CreateClientAs(Caller.User);
        using var details = await user.GetAsync($"/api/printers/{printer.Id:D}");
        var json = await ReadJson(details);
        var queue = json.GetProperty("queue").EnumerateArray().ToArray();
        Assert.Equal(2, queue.Length);
        Assert.Equal(24, queue[0].GetProperty("labelCount").GetInt32());
        Assert.Equal("printing", queue[0].GetProperty("state").GetString());
        Assert.Equal(3, queue[1].GetProperty("labelCount").GetInt32());
        Assert.Equal(7, json.GetProperty("queueMore").GetInt32());
        Assert.False(queue[0].TryGetProperty("jobId", out _), "the job id is not exposed to browsers");
    }

    [Fact]
    public async Task QueueIsEmpty_WhenThePrinterIsNotConnected()
    {
        var printer = await _api.SeedPrinter("Laden");
        await _api.ReportState(printer, PrinterReportedStatus.Ready, [new FakeQueueEntry(_factory.Time.GetUtcNow(), 5, "waiting")]);
        _api.SetConnected(printer.Id, false);

        using var user = _factory.CreateClientAs(Caller.User);
        using var details = await user.GetAsync($"/api/printers/{printer.Id:D}");
        var json = await ReadJson(details);

        Assert.Equal("notConnected", json.GetProperty("status").GetString());
        Assert.Empty(json.GetProperty("queue").EnumerateArray());
    }

    // ------------------------------------------------------------------ clear: the lifecycle

    [Theory]
    [InlineData(Caller.User)]
    [InlineData(Caller.Admin)]
    public async Task Clear_StoresAPendingCommand_AndRingsThePrinter_ThenAnswersDone(Caller caller)
    {
        var printer = await ReadyPrinter();
        using var client = _factory.CreateClientAs(caller);
        var request = client.PostAsync(ClearUrl(printer.Id), null);

        var command = await WaitForPendingCommand(printer.Id, request);

        Assert.Equal(PrinterCommandStatus.Pending, command.Status);
        Assert.Equal(PrinterCommandKind.ClearQueue, command.Command);
        Assert.Equal(printer.Id, command.PrinterId);
        Assert.Equal("11111111-1111-1111-1111-111111111111", command.ActorId);
        Assert.Equal([command.Id], Relay().CommandRingsFor(printer.Id));

        using var connector = _api.ConnectorClient(printer);
        using (var result = await connector.PostAsync(ResultUrl(command.Id), Json("{\"outcome\":\"done\",\"removedJobs\":2,\"removedLabels\":27}")))
        {
            Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        }

        using var response = await request.WaitAsync(Patience);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJson(response);
        Assert.Equal("done", body.GetProperty("outcome").GetString());
        Assert.Equal(2, body.GetProperty("removedJobs").GetInt32());
        Assert.Equal(27, body.GetProperty("removedLabels").GetInt32());
        var stored = await Command(command.Id);
        Assert.Equal(PrinterCommandStatus.Done, stored!.Status);
        Assert.Equal(2, stored.RemovedJobs);
        Assert.Equal(27, stored.RemovedLabels);
        Assert.NotNull(stored.CompletedAt);
    }

    [Fact]
    public async Task Clear_WhenTheConnectorReportsFailed_AnswersFailed()
    {
        var printer = await ReadyPrinter();
        using var user = _factory.CreateClientAs(Caller.User);
        var request = user.PostAsync(ClearUrl(printer.Id), null);
        var command = await WaitForPendingCommand(printer.Id, request);

        using var connector = _api.ConnectorClient(printer);
        using (var result = await connector.PostAsync(ResultUrl(command.Id), Json("{\"outcome\":\"failed\"}")))
        {
            Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        }

        using var response = await request.WaitAsync(Patience);
        var body = await ReadJson(response);
        Assert.Equal("failed", body.GetProperty("outcome").GetString());
        Assert.False(body.TryGetProperty("removedJobs", out _));
        Assert.Equal(PrinterCommandStatus.Failed, (await Command(command.Id))!.Status);
    }

    [Fact]
    public async Task Clear_WithoutAResultWithin10Seconds_AnswersUnknown_AndTheRowExpires_AndALateResultIs409()
    {
        var printer = await ReadyPrinter();
        using var user = _factory.CreateClientAs(Caller.User);
        var request = user.PostAsync(ClearUrl(printer.Id), null);
        var command = await WaitForPendingCommand(printer.Id, request);

        _factory.Time.Advance(TimeSpan.FromSeconds(11));

        using var response = await request.WaitAsync(Patience);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("unknown", (await ReadJson(response)).GetProperty("outcome").GetString());
        var stored = await Command(command.Id);
        Assert.Equal(PrinterCommandStatus.Expired, stored!.Status);
        Assert.NotNull(stored.CompletedAt);

        using var connector = _api.ConnectorClient(printer);
        using var late = await connector.PostAsync(ResultUrl(command.Id), Json("{\"outcome\":\"done\",\"removedJobs\":1,\"removedLabels\":1}"));
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal(PrinterCommandStatus.Expired, (await Command(command.Id))!.Status);
    }

    [Fact]
    public async Task Result_AfterDone_Is409()
    {
        var printer = await ReadyPrinter();
        using var user = _factory.CreateClientAs(Caller.User);
        var request = user.PostAsync(ClearUrl(printer.Id), null);
        var command = await WaitForPendingCommand(printer.Id, request);
        using var connector = _api.ConnectorClient(printer);
        using (var first = await connector.PostAsync(ResultUrl(command.Id), Json("{\"outcome\":\"done\",\"removedJobs\":0,\"removedLabels\":0}")))
        {
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        }

        using var again = await connector.PostAsync(ResultUrl(command.Id), Json("{\"outcome\":\"failed\"}"));

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        (await request.WaitAsync(Patience)).Dispose();
        Assert.Equal(PrinterCommandStatus.Done, (await Command(command.Id))!.Status);
    }

    [Fact]
    public async Task Result_FromAnotherPrintersInstallation_Is409_AndLeavesTheCommandPending()
    {
        var printer = await ReadyPrinter("Laden");
        var other = await ReadyPrinter("Lager");
        using var user = _factory.CreateClientAs(Caller.User);
        var request = user.PostAsync(ClearUrl(printer.Id), null);
        var command = await WaitForPendingCommand(printer.Id, request);

        using var intruder = _api.ConnectorClient(other);
        using (var response = await intruder.PostAsync(ResultUrl(command.Id), Json("{\"outcome\":\"done\",\"removedJobs\":1,\"removedLabels\":1}")))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }

        Assert.Equal(PrinterCommandStatus.Pending, (await Command(command.Id))!.Status);
        using var unknown = await intruder.PostAsync(ResultUrl(Guid.NewGuid()), Json("{\"outcome\":\"failed\"}"));
        Assert.Equal(HttpStatusCode.Conflict, unknown.StatusCode);

        using var owner = _api.ConnectorClient(printer);
        using (var done = await owner.PostAsync(ResultUrl(command.Id), Json("{\"outcome\":\"failed\"}")))
        {
            Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);
        }

        (await request.WaitAsync(Patience)).Dispose();
    }

    [Theory]
    [InlineData("{}", "outcome", "required")]
    [InlineData("{\"outcome\":\"bogus\"}", "outcome", "invalidValue")]
    [InlineData("{\"outcome\":\"done\"}", "removedJobs", "required")]
    [InlineData("{\"outcome\":\"done\",\"removedJobs\":1}", "removedLabels", "required")]
    [InlineData("{\"outcome\":\"done\",\"removedJobs\":-1,\"removedLabels\":0}", "removedJobs", "invalidValue")]
    public async Task Result_WithAnInvalidBody_Is400(string body, string field, string code)
    {
        var printer = await ReadyPrinter();
        using var connector = _api.ConnectorClient(printer);

        using var response = await connector.PostAsync(ResultUrl(Guid.NewGuid()), Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], (await ReadJson(response)).GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    // ------------------------------------------------------------------ clear: refusals

    [Theory]
    [InlineData(false, true, "notSetUp")]
    [InlineData(true, false, "notConnected")]
    public async Task Clear_OfAnUnavailablePrinter_Is409PrinterUnavailable_AndStoresNothing(bool withCertificate, bool connected, string status)
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: withCertificate);
        _api.SetConnected(printer.Id, connected && withCertificate);
        using var user = _factory.CreateClientAs(Caller.User);

        using var response = await user.PostAsync(ClearUrl(printer.Id), null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await ReadJson(response);
        Assert.Equal("printerUnavailable", body.GetProperty("code").GetString());
        Assert.Equal(status, body.GetProperty("printerStatus").GetString());
        Assert.Empty(Relay().CommandRingsFor(printer.Id));
        using var scope = _factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<KilianDbContext>().PrinterCommands.AnyAsync());
    }

    [Fact]
    public async Task Clear_OfASwitchedOffPrinter_Is409()
    {
        var printer = await _api.SeedPrinter("Laden");
        _api.SetConnected(printer.Id, true);
        await _api.ReportState(printer, PrinterReportedStatus.SwitchedOff);
        using var user = _factory.CreateClientAs(Caller.User);

        using var response = await user.PostAsync(ClearUrl(printer.Id), null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("switchedOff", (await ReadJson(response)).GetProperty("printerStatus").GetString());
    }

    [Fact]
    public async Task Clear_OfAnUnknownPrinter_Is404()
    {
        using var user = _factory.CreateClientAs(Caller.User);

        using var response = await user.PostAsync(ClearUrl(Guid.NewGuid()), null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ------------------------------------------------------------------ log, purge, history

    [Fact]
    public async Task Clear_LogsPrinterQueueCleared_WithTheUserOid()
    {
        var printer = await _api.SeedPrinter("Laden");
        var logs = new CapturingLogProvider();
        using var host = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        ((TestLabelRelay)host.Services.GetRequiredService<ILabelRelay>()).SetConnected(printer.Id, true);
        await _api.ReportState(printer, PrinterReportedStatus.Ready);
        using var user = host.CreateClient();
        user.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _factory.Jwt.Mint(TestJwt.For(Caller.User)));
        var request = user.PostAsync(ClearUrl(printer.Id), null);
        var command = await WaitForPendingCommand(printer.Id, request);
        using var connector = _api.ConnectorClient(printer, host);

        using (var result = await connector.PostAsync(ResultUrl(command.Id), Json("{\"outcome\":\"done\",\"removedJobs\":2,\"removedLabels\":9}")))
        {
            Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        }

        (await request.WaitAsync(Patience)).Dispose();
        var line = Assert.Single(logs.Messages, m => m.Contains("PrinterQueueCleared"));
        Assert.Contains(printer.Id.ToString(), line);
        Assert.Contains("done", line);
        Assert.Contains("UserOid=11111111-1111-1111-1111-111111111111", line);
    }

    [Fact]
    public async Task CommandRowsOlderThan24Hours_ArePurgedOnInsert()
    {
        var printer = await ReadyPrinter();
        var oldId = Guid.NewGuid();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            db.PrinterCommands.Add(new PrinterCommand
            {
                Id = oldId,
                PrinterId = printer.Id,
                Command = PrinterCommandKind.ClearQueue,
                CreatedAt = _factory.Time.GetUtcNow() - TimeSpan.FromHours(25),
                ActorId = "old-actor",
                Status = PrinterCommandStatus.Done,
            });
            await db.SaveChangesAsync();
        }

        using var user = _factory.CreateClientAs(Caller.User);
        var request = user.PostAsync(ClearUrl(printer.Id), null);
        var command = await WaitForPendingCommand(printer.Id, request);

        Assert.Null(await Command(oldId));
        Assert.NotNull(await Command(command.Id));
        _factory.Time.Advance(TimeSpan.FromSeconds(11));
        (await request.WaitAsync(Patience)).Dispose();
    }

    [Fact]
    public async Task Clear_WritesNoHistoryEntry()
    {
        var printer = await ReadyPrinter();
        using var user = _factory.CreateClientAs(Caller.User);
        var request = user.PostAsync(ClearUrl(printer.Id), null);
        var command = await WaitForPendingCommand(printer.Id, request);
        using var connector = _api.ConnectorClient(printer);
        (await connector.PostAsync(ResultUrl(command.Id), Json("{\"outcome\":\"done\",\"removedJobs\":1,\"removedLabels\":2}"))).Dispose();
        (await request.WaitAsync(Patience)).Dispose();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        Assert.False(await db.HistoryEntries.AnyAsync(e => e.EntityId == printer.Id));
    }

    [Fact]
    public async Task TheFakeConnector_RemovesItsKilianEntries_AndKeepsTheForeignJobs()
    {
        using var factory = new KilianFactory("E2E", new Dictionary<string, string?>
        {
            ["Testing:EnableTestAuth"] = "true",
            ["LabelPrinting:Relay"] = "Test",
            ["Printers:CredentialStore"] = "Test",
            ["Printers:PublicBaseUrl"] = PrinterApi.PublicBaseUrl,
        });
        factory.Time.SetUtcNow(DateTimeOffset.UtcNow);
        var api = new PrinterApi(factory);
        var printer = await api.SeedPrinter("Laden");
        using var anonymous = factory.CreateClient();
        using (var set = await anonymous.PostAsync(
            $"/api/test/printers/{printer.Id:D}/fake",
            Json("{\"connected\":true,\"status\":\"ready\",\"queue\":[{\"labelCount\":24,\"state\":\"waiting\"},{\"labelCount\":3,\"state\":\"waiting\"}],\"foreignJobs\":1}")))
        {
            Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        }

        using var user = factory.CreateClientAs(Caller.User);
        using var response = await user.PostAsync(ClearUrl(printer.Id), null).WaitAsync(Patience);

        var body = await ReadJson(response);
        Assert.Equal("done", body.GetProperty("outcome").GetString());
        Assert.Equal(2, body.GetProperty("removedJobs").GetInt32());
        Assert.Equal(27, body.GetProperty("removedLabels").GetInt32());
        var fake = await ReadJson(await anonymous.GetAsync($"/api/test/printers/{printer.Id:D}/queue"));
        Assert.Empty(fake.GetProperty("queue").EnumerateArray());
        Assert.Equal(1, fake.GetProperty("foreignJobs").GetInt32());
        var details = await ReadJson(await user.GetAsync($"/api/printers/{printer.Id:D}"));
        Assert.Empty(details.GetProperty("queue").EnumerateArray());
    }

    private sealed class CapturingLogProvider : ILoggerProvider
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capture(Messages);

        public void Dispose()
        {
        }

        private sealed class Capture(System.Collections.Concurrent.ConcurrentQueue<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                messages.Enqueue(formatter(state, exception));
        }
    }
}
