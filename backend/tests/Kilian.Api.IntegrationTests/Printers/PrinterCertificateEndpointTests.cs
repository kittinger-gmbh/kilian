using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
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

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// <c>PUT /api/printers/{id}/certificate</c> (feature 011, US1, T033; research R3, R5, R10): the checks, the credential store kept in step with
/// the database inside the transaction, the reset of the reported state, the closed connections and the history entry.
/// </summary>
public sealed class PrinterCertificateEndpointTests : IDisposable
{
    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterCertificateEndpointTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private TestPrinterCredentials Store => _factory.Services.GetRequiredService<TestPrinterCredentials>();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static string Url(Guid id) => $"/api/printers/{id:D}/certificate";

    private static StringContent Body(byte[] file) =>
        new(JsonSerializer.Serialize(new { certificate = Convert.ToBase64String(file) }), Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static async Task<string> ETagOf(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"/api/printers/{id:D}");
        return response.Headers.ETag!.Tag;
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, string? ifMatch, HttpContent content)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, Url(id)) { Content = content };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> Upload(HttpClient client, Guid id, byte[] file) =>
        await Put(client, id, await ETagOf(client, id), Body(file));

    private static X509Certificate2 CreateWithValidity(Guid printerId, DateTimeOffset notBefore, DateTimeOffset notAfter, string? subject = null)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(subject ?? $"CN=kilian-printer-{printerId:D}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(notBefore, notAfter);
    }

    private async Task<(Printer Printer, PrinterState State, List<(string Event, string Changes)> History)> Load(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var printer = await db.Printers.AsNoTracking().SingleAsync(p => p.Id == id);
        var state = await db.PrinterStates.AsNoTracking().SingleAsync(s => s.PrinterId == id);
        var history = (await db.HistoryEntries.AsNoTracking()
            .Where(e => e.EntityType == Kilian.Api.History.HistoryEntityType.Printer && e.EntityId == id)
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.Id).ToListAsync())
            .Select(e => (e.Event.ToString(), e.Changes)).ToList();
        return (printer, state, history);
    }

    [Fact]
    public async Task Upload_StoresThumbprintNotAfterAndUploadedAt()
    {
        var printer = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        using var certificate = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();

        using var response = await Upload(client, printer.Id, TestCertificates.Der(certificate));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        var body = await ReadJson(response);
        var shown = body.GetProperty("certificate");
        Assert.Equal(TestCertificates.ThumbprintSha1(certificate), shown.GetProperty("thumbprint").GetString());
        Assert.Equal("notConnected", body.GetProperty("status").GetString());

        var stored = await Load(printer.Id);
        Assert.Equal(TestCertificates.ThumbprintSha1(certificate), stored.Printer.CertificateThumbprint);
        Assert.Equal(TestCertificates.Der(certificate), stored.Printer.CertificateDer);
        Assert.Equal(new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero), stored.Printer.CertificateNotAfter);
        Assert.Equal(_factory.Time.GetUtcNow(), stored.Printer.CertificateUploadedAt);
    }

    [Fact]
    public async Task Upload_AcceptsPem()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var certificate = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();

        using var response = await Upload(client, printer.Id, Encoding.ASCII.GetBytes(TestCertificates.Pem(certificate)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Upload_ChangesTheETag()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var certificate = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();
        var before = await ETagOf(client, printer.Id);

        using var response = await Put(client, printer.Id, before, Body(TestCertificates.Der(certificate)));

        Assert.NotEqual(before, response.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task Upload_BodyLargerThan32Kb_Is413()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var client = Admin();
        var padding = new string('a', 33 * 1024);
        using var content = new StringContent($"{{\"certificate\":\"{padding}\"}}", Encoding.UTF8, "application/json");

        using var response = await Put(client, printer.Id, await ETagOf(client, printer.Id), content);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, Store.Calls);
    }

    [Fact]
    public async Task Upload_FileOf20Kb_IsInvalid_NotTooLarge()
    {
        // Within the 32 KB body limit but above the 16 KB file limit of research R10.
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var client = Admin();

        using var response = await Upload(client, printer.Id, new byte[20 * 1024]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["certificateInvalid"], Errors(await ReadJson(response), "certificate"));
    }

    [Fact]
    public async Task Upload_Garbage_IsCertificateInvalid()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var client = Admin();

        using var response = await Upload(client, printer.Id, Encoding.ASCII.GetBytes("not a certificate"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["certificateInvalid"], Errors(await ReadJson(response), "certificate"));
        Assert.Equal(0, Store.Calls);
    }

    [Fact]
    public async Task Upload_NotBase64_IsCertificateInvalid()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var client = Admin();
        using var content = new StringContent("{\"certificate\":\"***\"}", Encoding.UTF8, "application/json");

        using var response = await Put(client, printer.Id, await ETagOf(client, printer.Id), content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["certificateInvalid"], Errors(await ReadJson(response), "certificate"));
    }

    [Fact]
    public async Task Upload_MissingCertificate_IsRequired()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var client = Admin();
        using var content = new StringContent("{}", Encoding.UTF8, "application/json");

        using var response = await Put(client, printer.Id, await ETagOf(client, printer.Id), content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "certificate"));
    }

    [Fact]
    public async Task Upload_WithPrivateKey_IsCertificateInvalid()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var certificate = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();

        using var response = await Upload(client, printer.Id, certificate.Export(X509ContentType.Pfx));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["certificateInvalid"], Errors(await ReadJson(response), "certificate"));
    }

    [Fact]
    public async Task Upload_Expired_IsCertificateExpired()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        var now = DateTimeOffset.UtcNow;
        using var certificate = CreateWithValidity(printer.Id, now.AddDays(-10), now.AddDays(-1));
        using var client = Admin();

        using var response = await Upload(client, printer.Id, certificate.RawData);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["certificateExpired"], Errors(await ReadJson(response), "certificate"));
    }

    [Fact]
    public async Task Upload_NotYetValid_IsCertificateExpired()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        var now = DateTimeOffset.UtcNow;
        using var certificate = CreateWithValidity(printer.Id, now.AddDays(1), now.AddDays(100));
        using var client = Admin();

        using var response = await Upload(client, printer.Id, certificate.RawData);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["certificateExpired"], Errors(await ReadJson(response), "certificate"));
    }

    [Fact]
    public async Task Upload_OfAnotherPrintersSubject_IsCertificateWrongPrinter()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var certificate = TestCertificates.Create(Guid.NewGuid(), now: _factory.Time.GetUtcNow());
        using var client = Admin();

        using var response = await Upload(client, printer.Id, TestCertificates.Der(certificate));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["certificateWrongPrinter"], Errors(await ReadJson(response), "certificate"));
    }

    [Fact]
    public async Task Upload_ValidForMoreThan3Years_IsCertificateTooLong()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        var now = DateTimeOffset.UtcNow;
        using var certificate = CreateWithValidity(printer.Id, now.AddDays(-1), now.AddDays(4 * 366));
        using var client = Admin();

        using var response = await Upload(client, printer.Id, certificate.RawData);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["certificateTooLong"], Errors(await ReadJson(response), "certificate"));
    }

    [Fact]
    public async Task Upload_SameCertificateOnAnotherPrinter_IsCertificateInUse()
    {
        var first = await _api.SeedPrinter("Laden", isDefault: true);
        var second = await _api.SeedPrinter("Lager", withCertificate: false);

        // The certificate is named for the second printer but its thumbprint is already stored at the first one.
        using var certificate = TestCertificates.Create(second.Id, now: _factory.Time.GetUtcNow());
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            var row = await db.Printers.SingleAsync(p => p.Id == first.Id);
            row.CertificateThumbprint = TestCertificates.ThumbprintSha1(certificate);
            await db.SaveChangesAsync();
        }

        using var client = Admin();
        using var response = await Upload(client, second.Id, TestCertificates.Der(certificate));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["certificateInUse"], Errors(await ReadJson(response), "certificate"));
        Assert.Null((await Load(second.Id)).Printer.CertificateThumbprint);
        Assert.Equal(0, Store.Calls);
    }

    [Fact]
    public async Task Upload_Unknown_Is404()
    {
        using var client = Admin();
        using var certificate = TestCertificates.Create(Guid.NewGuid(), now: _factory.Time.GetUtcNow());

        using var response = await Put(client, Guid.NewGuid(), "\"AAAAAAAAAAA=\"", Body(certificate.RawData));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Upload_WithoutIfMatch_Is428()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var certificate = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();

        using var response = await Put(client, printer.Id, null, Body(certificate.RawData));

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal(0, Store.Calls);
    }

    [Fact]
    public async Task Upload_WithStaleIfMatch_Is412()
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var certificate = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();
        var stale = await ETagOf(client, printer.Id);
        using var first = await Put(client, printer.Id, stale, Body(certificate.RawData));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var second = await Put(client, printer.Id, stale, Body(certificate.RawData));

        Assert.Equal(HttpStatusCode.PreconditionFailed, second.StatusCode);
    }

    [Fact]
    public async Task Upload_KeepsExactlyOneStoreEntryPerPrinterWithACertificate()
    {
        var first = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        var second = await _api.SeedPrinter("Lager", withCertificate: false);
        using var client = Admin();
        using var certificate1 = TestCertificates.Create(first.Id, now: _factory.Time.GetUtcNow());
        using var certificate1Renewed = TestCertificates.Create(first.Id, now: _factory.Time.GetUtcNow());
        using var certificate2 = TestCertificates.Create(second.Id, now: _factory.Time.GetUtcNow());

        (await Upload(client, first.Id, certificate1.RawData)).Dispose();
        Assert.Equal([$"kilian-printer-{first.Id:D}"], Store.Last.Select(c => c.DisplayName));

        (await Upload(client, second.Id, certificate2.RawData)).Dispose();
        Assert.Equal(
            new[] { first.Id, second.Id }.Order().Select(id => $"kilian-printer-{id:D}"),
            Store.Last.Select(c => c.DisplayName));

        // Replacing a certificate keeps one entry for that printer, with the new thumbprint.
        (await Upload(client, first.Id, certificate1Renewed.RawData)).Dispose();
        Assert.Equal(2, Store.Last.Count);
        var entry = Store.Last.Single(c => c.DisplayName == $"kilian-printer-{first.Id:D}");
        Assert.Equal(Convert.ToBase64String(certificate1Renewed.GetCertHash()), entry.CustomKeyIdentifier);
        Assert.Equal(Convert.ToBase64String(certificate1Renewed.RawData), entry.Key);
    }

    [Fact]
    public async Task Upload_WritesTheDesiredListFromAllPrintersInTheDatabase()
    {
        // The seeded printer has a certificate the store has never seen: the write must still contain it (desired state).
        var existing = await _api.SeedPrinter("Laden", isDefault: true);
        var target = await _api.SeedPrinter("Lager", withCertificate: false);
        using var certificate = TestCertificates.Create(target.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();

        (await Upload(client, target.Id, certificate.RawData)).Dispose();

        Assert.Equal(2, Store.Last.Count);
        Assert.Contains(Store.Last, c => c.DisplayName == $"kilian-printer-{existing.Id:D}");
    }

    [Fact]
    public async Task Upload_WhenTheStoreThrows_Is503_AndNothingChanged()
    {
        var printer = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        _api.SetConnected(printer.Id, true);
        await _api.ReportState(printer, PrinterReportedStatus.Ready);
        using var certificate = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();
        var etag = await ETagOf(client, printer.Id);
        var before = await Load(printer.Id);
        Store.Failure = new PrinterCredentialStoreException("Graph answered 500.");

        using var response = await Put(client, printer.Id, etag, Body(certificate.RawData));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("identityProviderUnavailable", problem.GetProperty("code").GetString());

        var after = await Load(printer.Id);
        Assert.Null(after.Printer.CertificateThumbprint);
        Assert.Null(after.Printer.CertificateDer);
        Assert.Equal(before.Printer.RowVersion, after.Printer.RowVersion);
        Assert.Equal(before.State.Status, after.State.Status);
        Assert.Equal(before.State.ReportedAt, after.State.ReportedAt);
        Assert.Equal(before.History.Count, after.History.Count);
        Assert.Equal(etag, await ETagOf(client, printer.Id));

        // The connection is untouched, and a retry after the store recovers works.
        Assert.True(await _factory.Services.GetRequiredService<ILabelRelay>().IsConnectedAsync(printer.Id, CancellationToken.None));
        Store.Failure = null;
        using var retry = await Put(client, printer.Id, etag, Body(certificate.RawData));
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
    }

    [Fact]
    public async Task Upload_ResetsTheReportedState()
    {
        var printer = await _api.SeedPrinter("Laden", isDefault: true);
        await _api.ReportState(printer, PrinterReportedStatus.Error, [new FakeQueueEntry(_factory.Time.GetUtcNow(), 3, "waiting")]);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            var row = await db.PrinterStates.SingleAsync(s => s.PrinterId == printer.Id);
            row.Message = "Papierstau";
            row.QueueMore = 4;
            await db.SaveChangesAsync();
        }

        using var replacement = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();
        (await Upload(client, printer.Id, replacement.RawData)).Dispose();

        var state = (await Load(printer.Id)).State;
        Assert.Null(state.Status);
        Assert.Null(state.Message);
        Assert.Null(state.ReportedAt);
        Assert.Equal("[]", state.Queue);
        Assert.Equal(0, state.QueueMore);
    }

    [Fact]
    public async Task Upload_ClosesTheConnections()
    {
        var printer = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        _api.SetConnected(printer.Id, true);
        using var certificate = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();

        using var response = await Upload(client, printer.Id, certificate.RawData);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(await _factory.Services.GetRequiredService<ILabelRelay>().IsConnectedAsync(printer.Id, CancellationToken.None));
        Assert.False(await _factory.Services.GetRequiredService<PrinterPresence>().IsConnectedAsync(printer.Id, CancellationToken.None));
        Assert.Equal("notConnected", (await ReadJson(response)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Upload_WritesAChangedHistoryEntryWithTheExpiryAsIso8601()
    {
        var printer = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        using var certificate = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();

        (await Upload(client, printer.Id, certificate.RawData)).Dispose();

        var history = (await Load(printer.Id)).History;
        var entry = Assert.Single(history);
        Assert.Equal("Changed", entry.Event);
        using var changes = JsonDocument.Parse(entry.Changes);
        var change = changes.RootElement.EnumerateArray().Single();
        Assert.Equal("certificate", change.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.Null, change.GetProperty("old").ValueKind);
        Assert.Equal(new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero), IsoInstant(change.GetProperty("new")));
    }

    [Fact]
    public async Task Upload_Replacing_RecordsOldAndNewExpiry()
    {
        var printer = await _api.SeedPrinter("Laden", isDefault: true);
        var oldNotAfter = (await Load(printer.Id)).Printer.CertificateNotAfter!.Value;
        var now = DateTimeOffset.UtcNow;
        using var replacement = CreateWithValidity(printer.Id, now.AddDays(-1), now.AddDays(400));
        using var client = Admin();

        (await Upload(client, printer.Id, replacement.RawData)).Dispose();

        var entry = Assert.Single((await Load(printer.Id)).History);
        using var changes = JsonDocument.Parse(entry.Changes);
        var change = changes.RootElement.EnumerateArray().Single();
        Assert.Equal(oldNotAfter, IsoInstant(change.GetProperty("old")));
        Assert.Equal(new DateTimeOffset(replacement.NotAfter.ToUniversalTime(), TimeSpan.Zero), IsoInstant(change.GetProperty("new")));
    }

    /// <summary>A history value: the expiry as ISO 8601 date-time string (data-model.md), compared as an instant.</summary>
    private static DateTimeOffset IsoInstant(JsonElement value) =>
        DateTimeOffset.Parse(value.GetString()!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
}
