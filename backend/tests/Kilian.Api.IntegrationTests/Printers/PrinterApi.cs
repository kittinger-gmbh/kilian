using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Kilian.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>A printer seeded by a test: its id, name and, with a certificate, the certificate with its private key (the fake installation signs with it).</summary>
public sealed record SeededPrinter(Guid Id, string Name, X509Certificate2? Certificate);

/// <summary>
/// Shared helpers of the printer tests (feature 011, T014): seeding printers directly in the database with a generated certificate, the
/// connector client of one printer (connector app token plus a fresh <c>Kilian-Printer-Assertion</c> per call), the presence of the test
/// relay and the state a printer reports. Printer rows are created here, not through the admin screens, so each story's tests stay independent.
/// </summary>
internal sealed class PrinterApi(KilianFactory factory)
{
    /// <summary>The public base URL of the test host; the assertion audience is this plus <c>/api/printer-connector</c>.</summary>
    public const string PublicBaseUrl = "https://kilian.test";

    public const string AssertionHeader = "Kilian-Printer-Assertion";

    /// <summary>The client id of the connector app registration in the test configuration (shown in the install command).</summary>
    public const string ConnectorClientId = "44444444-4444-4444-4444-444444444444";

    /// <summary>The audience of the printer assertion (contracts/connector.md).</summary>
    public const string Audience = PublicBaseUrl + "/api/printer-connector";

    /// <summary>How long a printer assertion is valid after <c>iat</c> (research R2).</summary>
    public static readonly TimeSpan AssertionLifetime = TimeSpan.FromSeconds(120);

    /// <summary>
    /// The factory of the printer tests: E2E with the test-auth switch, the test relay (presence and rings in memory), the test credential
    /// store, no in-process fake connector, and the public base URL of <see cref="PublicBaseUrl"/>. The clock starts at the real time, so
    /// the generated certificates (valid from one day before now) are valid at the time the host checks them.
    /// </summary>
    public static KilianFactory NewFactory()
    {
        var created = new KilianFactory("E2E", new Dictionary<string, string?>
        {
            ["Testing:EnableTestAuth"] = "true",
            ["LabelPrinting:Relay"] = "Test",
            ["Printers:CredentialStore"] = "Test",
            ["Printers:PublicBaseUrl"] = PublicBaseUrl,
            ["Printers:TenantId"] = KilianFactory.TenantId,
            ["Printers:KilianClientId"] = KilianFactory.ClientId,
            ["Printers:ConnectorClientId"] = ConnectorClientId,
            ["Testing:FakeLabelConnector"] = "false",
        });
        created.Time.SetUtcNow(DateTimeOffset.UtcNow);
        return created;
    }

    public KilianFactory Factory => factory;

    /// <summary>
    /// Inserts a printer (label model) with its <c>PrinterStates</c> row directly. With <paramref name="withCertificate"/> the printer gets a
    /// generated certificate <c>CN=kilian-printer-&lt;id&gt;</c>; the returned printer keeps its private key for the assertions.
    /// </summary>
    public async Task<SeededPrinter> SeedPrinter(string name, bool isDefault = false, bool withCertificate = true, Guid? fixedId = null, PrinterModel model = PrinterModel.LW450)
    {
        var id = fixedId ?? Guid.CreateVersion7();
        var certificate = withCertificate ? TestCertificates.Create(id, now: factory.Time.GetUtcNow()) : null;
        var now = factory.Time.GetUtcNow();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        db.Printers.Add(new Printer
        {
            Id = id,
            Name = name,
            Model = model,
            IsDefault = isDefault,
            CertificateDer = certificate is null ? null : TestCertificates.Der(certificate),
            CertificateThumbprint = certificate is null ? null : TestCertificates.ThumbprintSha1(certificate),
            CertificateNotAfter = certificate is null ? null : new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero),
            CertificateUploadedAt = certificate is null ? null : now,
        });
        db.PrinterStates.Add(new PrinterState { PrinterId = id });
        await db.SaveChangesAsync();
        return new SeededPrinter(id, name, certificate);
    }

    /// <summary>
    /// An HTTP client that acts as the printer's installation: the connector app token (<see cref="Caller.LabelConnector"/>) and a fresh
    /// <c>Kilian-Printer-Assertion</c> signed with the printer's certificate on every request. Without a certificate the header is omitted.
    /// </summary>
    public HttpClient ConnectorClient(SeededPrinter printer) => ConnectorClient(printer, factory);

    /// <summary>The same installation, talking to <paramref name="host"/>: a host derived from the factory with <c>WithWebHostBuilder</c> (same database, own services).</summary>
    public HttpClient ConnectorClient(SeededPrinter printer, Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host)
    {
        var client = host.CreateDefaultClient(new PrinterAssertionHandler(printer.Id, printer.Certificate, factory.Time));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Jwt.Mint(TestJwt.For(Caller.LabelConnector)));
        return client;
    }

    /// <summary>The printer assertion (JWS, RS256 with the certificate's key) as contracts/connector.md describes it, issued at <paramref name="now"/>.</summary>
    public static string Assertion(Guid printerId, X509Certificate2 certificate, DateTimeOffset now)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Audience = Audience,
            IssuedAt = now.UtcDateTime,
            Expires = now.Add(AssertionLifetime).UtcDateTime,
            Claims = new Dictionary<string, object> { ["sub"] = printerId.ToString("D") },
            SigningCredentials = new X509SigningCredentials(certificate),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>Presence of a printer on the test relay; the presence cache of the host is dropped at once.</summary>
    public void SetConnected(Guid printerId, bool connected)
    {
        var relay = factory.Services.GetRequiredService<ILabelRelay>() as TestLabelRelay
            ?? throw new InvalidOperationException("The printer tests need the test label relay.");
        relay.SetConnected(printerId, connected);
        factory.Services.GetRequiredService<PrinterPresence>().Invalidate(printerId);
    }

    /// <summary>Writes what a printer reports, as the state report of the connector would (<c>PrinterStates</c>, <c>ReportedAt</c> = the host clock).</summary>
    public async Task ReportState(SeededPrinter printer, PrinterReportedStatus status, IReadOnlyList<FakeQueueEntry>? queue = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var row = await db.PrinterStates.FindAsync(printer.Id)
            ?? throw new InvalidOperationException($"Printer {printer.Id} has no state row.");
        row.Status = status;
        row.ReportedAt = factory.Time.GetUtcNow();
        row.Queue = JsonSerializer.Serialize(queue ?? [], new JsonSerializerOptions(JsonSerializerDefaults.Web));
        row.QueueMore = 0;
        await db.SaveChangesAsync();
    }

    /// <summary>Adds a fresh printer assertion to every request of a connector client.</summary>
    private sealed class PrinterAssertionHandler(Guid printerId, X509Certificate2? certificate, TimeProvider time) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Remove(AssertionHeader);
            if (certificate is not null)
            {
                request.Headers.TryAddWithoutValidation(AssertionHeader, Assertion(printerId, certificate, time.GetUtcNow()));
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
