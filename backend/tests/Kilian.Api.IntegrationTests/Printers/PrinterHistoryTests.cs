using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Kilian.TestSupport;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// <c>GET /api/printers/{id}/history</c> (feature 011, contracts/openapi.yaml getPrinterHistory): Admins (<c>printers.manage</c>) only, newest
/// first, and the <c>certificate</c> value is the expiry as ISO 8601 date-time (data-model.md, FR-005a).
/// </summary>
public sealed class PrinterHistoryTests : IDisposable
{
    private const string Url = "/api/printers";

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterHistoryTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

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

    private static string HistoryUrl(Guid id) => $"{Url}/{id:D}/history";

    [Fact]
    public async Task History_IsNewestFirst_AfterCreateAndRename()
    {
        using var client = Admin();
        using var created = await Send(client, HttpMethod.Post, Url, content: Json(new { name = "Laden", model = "LW450" }));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await ReadJson(created)).GetProperty("id").GetGuid();
        var etag = (await Send(client, HttpMethod.Get, $"{Url}/{id:D}")).Headers.ETag!.Tag;
        using var renamed = await Send(client, HttpMethod.Put, $"{Url}/{id:D}", etag, Json(new { name = "Laden Nord", model = "LW450" }));
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        using var response = await client.GetAsync(HistoryUrl(id));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entries = (await ReadJson(response)).EnumerateArray().ToList();
        Assert.Equal(2, entries.Count);
        Assert.Equal("Changed", entries[0].GetProperty("event").GetString());
        Assert.Equal("Created", entries[1].GetProperty("event").GetString());
        var nameChange = entries[0].GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == "name");
        Assert.Equal("Laden Nord", nameChange.GetProperty("new").GetString());
    }

    [Fact]
    public async Task History_CertificateValueIsTheExpiryAsIso8601DateTime()
    {
        var printer = await _api.SeedPrinter("Laden", isDefault: true, withCertificate: false);
        using var certificate = TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow());
        using var client = Admin();
        var etag = (await Send(client, HttpMethod.Get, $"{Url}/{printer.Id:D}")).Headers.ETag!.Tag;
        var body = Json(new { certificate = Convert.ToBase64String(TestCertificates.Der(certificate)) });
        using var uploaded = await Send(client, HttpMethod.Put, $"{Url}/{printer.Id:D}/certificate", etag, body);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);

        using var response = await client.GetAsync(HistoryUrl(printer.Id));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entries = (await ReadJson(response)).EnumerateArray().ToList();
        var change = entries[0].GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == "certificate");
        Assert.Equal(JsonValueKind.Null, change.GetProperty("old").ValueKind);
        var shown = change.GetProperty("new");
        Assert.Equal(JsonValueKind.String, shown.ValueKind);
        var expiry = DateTimeOffset.Parse(shown.GetString()!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
        Assert.Equal(new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero), expiry);
        Assert.DoesNotContain("gültig", shown.GetString());
    }

    [Fact]
    public async Task History_OfAPrinterWithoutEntries_IsEmptyNotNotFound()
    {
        var printer = await _api.SeedPrinter("Laden", isDefault: true);
        using var client = Admin();

        using var response = await client.GetAsync(HistoryUrl(printer.Id));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await ReadJson(response)).EnumerateArray());
    }

    [Fact]
    public async Task History_UnknownPrinter_Is404()
    {
        using var client = Admin();

        using var response = await client.GetAsync(HistoryUrl(Guid.CreateVersion7()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task History_ForAUser_Is403()
    {
        var printer = await _api.SeedPrinter("Laden", isDefault: true);
        using var user = _factory.CreateClientAs(Caller.User);

        using var response = await user.GetAsync(HistoryUrl(printer.Id));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task History_Anonymous_Is401()
    {
        var printer = await _api.SeedPrinter("Laden", isDefault: true);
        using var anonymous = _factory.CreateClientAs(Caller.Anonymous);

        using var response = await anonymous.GetAsync(HistoryUrl(printer.Id));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
