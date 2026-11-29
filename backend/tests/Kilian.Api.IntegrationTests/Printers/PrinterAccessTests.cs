using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Kilian.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// The printer's access (feature 011, US4, T067): replacing and removing a certificate takes effect at the next connector call, the store
/// follows, connections are closed, the certificate history records expiry dates (or <c>null</c>), refused connector attempts are visible to
/// Admins, and certificate expiry is shown to Admins only.
/// </summary>
public sealed class PrinterAccessTests : IDisposable
{
    private const string Url = "/api/printers";
    private const string PingUrl = "/api/printer-connector/ping";

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterAccessTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private TestPrinterCredentials Store => _factory.Services.GetRequiredService<TestPrinterCredentials>();

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string? ifMatch = null, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static StringContent CertificateBody(byte[] der) =>
        new(JsonSerializer.Serialize(new { certificate = Convert.ToBase64String(der) }), Encoding.UTF8, "application/json");

    private static string CertificateUrl(Guid id) => $"{Url}/{id:D}/certificate";

    private static async Task<string> ETagOf(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"{Url}/{id:D}");
        return response.Headers.ETag!.Tag;
    }

    private static DateTimeOffset NotAfterOf(System.Security.Cryptography.X509Certificates.X509Certificate2 certificate) =>
        new(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero);

    /// <summary>The certificate history values (<c>old</c>, <c>new</c>) of all changes, oldest first.</summary>
    private async Task<List<(JsonElement Old, JsonElement New)>> CertificateHistory(Guid printerId)
    {
        using var client = Admin();
        using var response = await client.GetAsync($"{Url}/{printerId:D}/history");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entries = (await ReadJson(response)).EnumerateArray().Reverse().ToList();
        var result = new List<(JsonElement Old, JsonElement New)>();
        foreach (var entry in entries)
        {
            foreach (var change in entry.GetProperty("changes").EnumerateArray())
            {
                if (change.GetProperty("field").GetString() == "certificate")
                {
                    result.Add((change.GetProperty("old").Clone(), change.GetProperty("new").Clone()));
                }
            }
        }

        return result;
    }

    private async Task<int> HistoryCountOf(Guid printerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return await db.HistoryEntries.AsNoTracking()
            .CountAsync(e => e.EntityType == HistoryEntityType.Printer && e.EntityId == printerId);
    }

    private async Task<DateTimeOffset?> RefusedAttemptAt(Guid printerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return (await db.PrinterStates.AsNoTracking().SingleAsync(s => s.PrinterId == printerId)).RefusedAttemptAt;
    }

    [Fact]
    public async Task ReplacingTheCertificate_RefusesTheOldInstallationAtOnce_AcceptsTheNewOne_ClosesConnections()
    {
        var printer = await _api.SeedPrinter("Lager Keller", isDefault: true);
        _api.SetConnected(printer.Id, true);
        using var oldInstallation = _api.ConnectorClient(printer);
        using var sanity = await oldInstallation.GetAsync(PingUrl);
        Assert.Equal(HttpStatusCode.OK, sanity.StatusCode);

        using var renewal = Admin();
        var newCertificate = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var replaced = await Send(renewal, HttpMethod.Put, CertificateUrl(printer.Id), await ETagOf(renewal, printer.Id), CertificateBody(TestCertificates.Der(newCertificate)));
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);

        using var refused = await oldInstallation.GetAsync(PingUrl);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        using var newInstallation = _api.ConnectorClient(new SeededPrinter(printer.Id, printer.Name, newCertificate));
        using var accepted = await newInstallation.GetAsync(PingUrl);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        using var details = await renewal.GetAsync($"{Url}/{printer.Id:D}");
        Assert.Equal("notConnected", (await ReadJson(details)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task ReplacingTheCertificate_WritesTheOldAndNewExpiryToHistory()
    {
        var printer = await _api.SeedPrinter("Lager Keller", isDefault: true, withCertificate: false);
        using var admin = Admin();
        var first = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var uploaded = await Send(admin, HttpMethod.Put, CertificateUrl(printer.Id), await ETagOf(admin, printer.Id), CertificateBody(TestCertificates.Der(first)));
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        var second = TestCertificates.Create(printer.Id, validity: TimeSpan.FromDays(400), now: _factory.Time.GetUtcNow());
        using var replaced = await Send(admin, HttpMethod.Put, CertificateUrl(printer.Id), await ETagOf(admin, printer.Id), CertificateBody(TestCertificates.Der(second)));
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);

        var history = await CertificateHistory(printer.Id);

        Assert.Equal(2, history.Count);
        Assert.Equal(JsonValueKind.Null, history[0].Old.ValueKind);
        Assert.Equal(NotAfterOf(first), DateTimeOffset.Parse(history[0].New.GetString()!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));
        Assert.Equal(history[0].New.GetString(), history[1].Old.GetString());
        Assert.Equal(NotAfterOf(second), DateTimeOffset.Parse(history[1].New.GetString()!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));
    }

    [Fact]
    public async Task RemovingTheCertificate_SetsNotSetUp_RemovesTheStoreEntry_WritesNullHistory_AndIsIdempotent()
    {
        var printer = await _api.SeedPrinter("Lager Keller", isDefault: true, withCertificate: false);
        using var admin = Admin();
        using var uploaded = await Send(admin, HttpMethod.Put, CertificateUrl(printer.Id), await ETagOf(admin, printer.Id), CertificateBody(TestCertificates.Der(TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow()))));
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        var displayName = $"kilian-printer-{printer.Id:D}";
        Assert.Contains(Store.Last, k => k.DisplayName == displayName);

        using var removed = await Send(admin, HttpMethod.Delete, CertificateUrl(printer.Id), await ETagOf(admin, printer.Id));

        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        var body = await ReadJson(removed);
        Assert.Equal("notSetUp", body.GetProperty("status").GetString());
        Assert.DoesNotContain(Store.Last, k => k.DisplayName == displayName);
        var history = await CertificateHistory(printer.Id);
        Assert.Equal(JsonValueKind.Null, history[^1].New.ValueKind);

        var countBefore = await HistoryCountOf(printer.Id);
        using var again = await Send(admin, HttpMethod.Delete, CertificateUrl(printer.Id), await ETagOf(admin, printer.Id));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("notSetUp", (await ReadJson(again)).GetProperty("status").GetString());
        Assert.Equal(countBefore, await HistoryCountOf(printer.Id));
    }

    [Fact]
    public async Task RemovingTheCertificate_WithoutIfMatch_Is428()
    {
        var printer = await _api.SeedPrinter("Lager Keller", isDefault: true);
        using var admin = Admin();

        using var response = await Send(admin, HttpMethod.Delete, CertificateUrl(printer.Id));

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
    }

    [Fact]
    public async Task RefusedConnectorAttempt_SetsRefusedAttemptAt_ShownToAdminsOnly()
    {
        var printer = await _api.SeedPrinter("Lager Keller", isDefault: true);
        var intruder = new SeededPrinter(printer.Id, printer.Name, TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow()));
        using var client = _api.ConnectorClient(intruder);

        using var refused = await client.GetAsync(PingUrl);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.NotNull(await RefusedAttemptAt(printer.Id));

        using var admin = Admin();
        using var adminView = await admin.GetAsync($"{Url}/{printer.Id:D}");
        Assert.True((await ReadJson(adminView)).TryGetProperty("refusedAttemptAt", out var shown) && shown.ValueKind == JsonValueKind.String);

        using var user = _factory.CreateClientAs(Caller.User);
        using var userView = await user.GetAsync($"{Url}/{printer.Id:D}");
        Assert.False((await ReadJson(userView)).TryGetProperty("refusedAttemptAt", out _));
    }

    [Fact]
    public async Task CertificateExpiry_IsShownToAdminsOnly()
    {
        var printer = await _api.SeedPrinter("Lager Keller", isDefault: true);
        using var admin = Admin();
        using var user = _factory.CreateClientAs(Caller.User);

        using var adminView = await admin.GetAsync($"{Url}/{printer.Id:D}");
        var adminBody = await ReadJson(adminView);
        Assert.True(adminBody.TryGetProperty("certificateNotAfter", out var notAfter));
        Assert.Equal(NotAfterOf(printer.Certificate!), DateTimeOffset.Parse(notAfter.GetString()!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));

        using var userView = await user.GetAsync($"{Url}/{printer.Id:D}");
        var userBody = await ReadJson(userView);
        Assert.False(userBody.TryGetProperty("certificateNotAfter", out _));
        Assert.False(userBody.TryGetProperty("certificate", out _));
    }
}
