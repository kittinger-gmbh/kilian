using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Kilian.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// Privacy of the printers (feature 011, T083; principles III and IV; research R2, R9; data-model.md "PrinterCommands"): no response body
/// and no log line carries a certificate's DER or PEM text or a private key. The actor's <c>oid</c> is logged in the audit line of a queue
/// clear only (<c>PrinterQueueCleared</c>, as the label print line does for its job); the request log scope carries it too (telemetry). The
/// actor's id of a command is purged with the command row after 24 h. Names are not in scope: the history shows the name of the person who
/// changed a printer, as every history does.
/// </summary>
public sealed class PrinterPrivacyTests : IDisposable
{
    private const string LogCategory = "Kilian.Api.Printers";
    private const string ActorName = "Privacy Drucker";
    private const string ActorUsername = "privacy.drucker@example.com";
    private const string ActorOid = "c3f1a2b4-7d6e-4a8b-9f0c-1e2d3c4b5a69";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static readonly TokenOptions Actor = TestJwt.For(Caller.Admin) with
    {
        Oid = ActorOid,
        Name = ActorName,
        PreferredUsername = ActorUsername,
    };

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterPrivacyTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(string Category, string Text)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capture(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class Capture(string category, ConcurrentQueue<(string Category, string Text)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                entries.Enqueue((category, formatter(state, exception) + exception));
        }
    }

    /// <summary>The bytes that must never leave the host in a body or a log line: the certificate as DER and as PEM, and its private key.</summary>
    private static IReadOnlyList<string> Secrets(X509Certificate2 certificate)
    {
        using var rsa = certificate.GetRSAPrivateKey() ?? throw new InvalidOperationException("The test certificate has no private key.");
        return
        [
            Convert.ToBase64String(TestCertificates.Der(certificate)),
            Convert.ToBase64String(rsa.ExportPkcs8PrivateKey()),
            "PRIVATE KEY",
            "BEGIN CERTIFICATE",
        ];
    }

    private static HttpClient Bearer(HttpClient client, KilianFactory factory, TokenOptions options)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Jwt.Mint(options));
        return client;
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static string ClearUrl(Guid printerId) => $"/api/printers/{printerId:D}/queue/clear";

    private static string ResultUrl(Guid commandId) => $"/api/printer-connector/commands/{commandId:D}/result";

    private async Task<HttpResponseMessage> CreatePrinter(HttpClient admin, string name)
    {
        return await admin.PostAsync("/api/printers", Json(JsonSerializer.Serialize(new { name, model = "LW450" })));
    }

    private static async Task<Guid> IdOf(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("id").GetGuid();
    }

    /// <summary>Uploads a certificate of the printer (<c>If-Match</c> with the ETag it was read with).</summary>
    private static async Task<HttpResponseMessage> UploadCertificate(HttpClient admin, Guid printerId, string etag, X509Certificate2 certificate)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/printers/{printerId:D}/certificate")
        {
            Content = Json(JsonSerializer.Serialize(new { certificate = Convert.ToBase64String(TestCertificates.Der(certificate)) })),
        };
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        return await admin.SendAsync(request);
    }

    private async Task<string> EtagOf(HttpClient client, Guid printerId)
    {
        using var response = await client.GetAsync($"/api/printers/{printerId:D}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag?.ToString() ?? throw new InvalidOperationException("No ETag on the printer.");
    }

    /// <summary>Creates a printer with a certificate, connected and reporting <c>ready</c>; returns it with its private key.</summary>
    private async Task<SeededPrinter> ReadyPrinterWithCertificate(HttpClient admin, string name)
    {
        using var created = await CreatePrinter(admin, name);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = await IdOf(created);
        var certificate = TestCertificates.Create(id, now: _factory.Time.GetUtcNow());
        using var uploaded = await UploadCertificate(admin, id, await EtagOf(admin, id), certificate);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);

        var printer = new SeededPrinter(id, name, certificate);
        _api.SetConnected(id, true);
        using var connector = _api.ConnectorClient(printer);
        using var state = await connector.PutAsync("/api/printer-connector/state", Json("{\"status\":\"ready\",\"queue\":[]}"));
        Assert.Equal(HttpStatusCode.NoContent, state.StatusCode);
        return printer;
    }

    /// <summary>Starts a queue clear as the actor, lets the connector answer <c>done</c> and returns the command id and the response.</summary>
    private async Task<(Guid CommandId, HttpResponseMessage Response)> ClearAsActor(HttpClient admin, SeededPrinter printer)
    {
        var request = admin.PostAsync(ClearUrl(printer.Id), null);
        var deadline = DateTime.UtcNow + Patience;
        Guid? commandId = null;
        while (commandId is null)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            commandId = await db.PrinterCommands.AsNoTracking()
                .Where(c => c.PrinterId == printer.Id && c.Status == PrinterCommandStatus.Pending)
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync();
            if (commandId is null)
            {
                Assert.True(DateTime.UtcNow < deadline, "The clear did not store a pending command.");
                await Task.Delay(50);
            }
        }

        using var connector = _api.ConnectorClient(printer);
        using (var result = await connector.PostAsync(ResultUrl(commandId.Value), Json("{\"outcome\":\"done\",\"removedJobs\":1,\"removedLabels\":2}")))
        {
            Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        }

        return (commandId.Value, await request.WaitAsync(Patience));
    }

    [Fact]
    public async Task ResponseBodies_CarryNoCertificateBytes_NoPrivateKey_AndNoActorOid()
    {
        using var admin = Bearer(_factory.CreateClient(), _factory, Actor);
        using var user = _factory.CreateClientAs(Caller.User);
        var bodies = new List<string>();

        using var created = await CreatePrinter(admin, "Privacy Lager");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        bodies.Add(await created.Content.ReadAsStringAsync());
        var id = await IdOf(created);

        var certificate = TestCertificates.Create(id, now: _factory.Time.GetUtcNow());
        using (var uploaded = await UploadCertificate(admin, id, await EtagOf(admin, id), certificate))
        {
            Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
            bodies.Add(await uploaded.Content.ReadAsStringAsync());
        }

        using (var duplicate = await CreatePrinter(admin, "privacy lager"))
        {
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            bodies.Add(await duplicate.Content.ReadAsStringAsync());
        }

        bodies.Add(await admin.GetStringAsync($"/api/printers/{id:D}"));
        bodies.Add(await admin.GetStringAsync("/api/printers"));
        bodies.Add(await admin.GetStringAsync($"/api/printers/{id:D}/history"));
        bodies.Add(await user.GetStringAsync($"/api/printers/{id:D}"));
        bodies.Add(await user.GetStringAsync("/api/printers"));

        var secrets = Secrets(certificate);
        Assert.All(bodies, body =>
        {
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, body);
            }

            Assert.DoesNotContain(ActorOid, body);
        });
    }

    [Fact]
    public async Task ServiceLogs_CarryNoCertificateBytes_NoPrivateKey_AndNoActorOid()
    {
        var logs = new CapturingLoggerProvider();
        ((Microsoft.Extensions.Logging.LoggerFactory)_factory.Services.GetRequiredService<ILoggerFactory>()).AddProvider(logs);
        using var admin = Bearer(_factory.CreateClient(), _factory, Actor);

        var printer = await ReadyPrinterWithCertificate(admin, "Privacy Logs");
        var (_, response) = await ClearAsActor(admin, printer);
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var lines = logs.Entries.Where(entry => entry.Category == LogCategory).Select(entry => entry.Text).ToList();
        var secrets = Secrets(printer.Certificate!);
        Assert.All(lines, line =>
        {
            foreach (var secret in secrets)
            {
                Assert.DoesNotContain(secret, line);
            }

        });

        // The oid is in the audit line of the clear only; the lines are captured (the state change and the clear are in them).
        Assert.Contains(lines, line => line.StartsWith("PrinterChanged ", StringComparison.Ordinal));
        var withActor = lines.Where(line => line.Contains(ActorOid, StringComparison.Ordinal)).ToList();
        Assert.Single(withActor);
        Assert.StartsWith("PrinterQueueCleared ", withActor[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ActorId_OfAClearCommand_IsPurgedWithTheRow_After24Hours()
    {
        using var admin = Bearer(_factory.CreateClient(), _factory, Actor);
        var printer = await ReadyPrinterWithCertificate(admin, "Privacy Purge");

        var (firstCommand, first) = await ClearAsActor(admin, printer);
        first.Dispose();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            Assert.Equal(1, await db.PrinterCommands.CountAsync(c => c.ActorId == ActorOid));
        }

        // Older than 24 h: the next command purges the row, and with it the actor's id.
        _factory.Time.Advance(TimeSpan.FromHours(25));
        var (secondCommand, second) = await ClearAsActor(admin, printer);
        second.Dispose();

        await using var check = _factory.Services.CreateAsyncScope();
        var database = check.ServiceProvider.GetRequiredService<KilianDbContext>();
        Assert.Equal(0, await database.PrinterCommands.CountAsync(c => c.Id == firstCommand));
        Assert.Equal(new[] { secondCommand }, await database.PrinterCommands.Where(c => c.ActorId == ActorOid).Select(c => c.Id).ToListAsync());
    }
}
