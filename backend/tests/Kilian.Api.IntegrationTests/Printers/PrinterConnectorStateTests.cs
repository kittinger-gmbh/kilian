using System.Net;
using System.Text;
using System.Text.Json;
using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Printers;
using Kilian.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// The connector's negotiation and state report (feature 011, US1, T034; contracts/connector.md "State reporting", data-model.md "Effective
/// status"). A report is stored per printer and never changes the printer's ETag.
/// </summary>
public sealed class PrinterConnectorStateTests : IDisposable
{
    private const string Negotiate = "/api/printer-connector/negotiate";
    private const string State = "/api/printer-connector/state";
    private const string Printers = "/api/printers";

    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterConnectorStateTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private async Task<JsonElement> ListedPrinter(Guid id)
    {
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var response = await admin.GetAsync(Printers);
        return (await ReadJson(response)).EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == id);
    }

    private async Task<DateTimeOffset?> RefusedAt(Guid printerId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        return (await db.PrinterStates.AsNoTracking().SingleAsync(s => s.PrinterId == printerId)).RefusedAttemptAt;
    }

    [Fact]
    public async Task Negotiate_ReturnsAUrl_ForTheAssertedPrinter()
    {
        var printer = await _api.SeedPrinter("Laden");
        using var client = _api.ConnectorClient(printer);

        using var response = await client.GetAsync(Negotiate);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var url = (await ReadJson(response)).GetProperty("url").GetString();
        Assert.StartsWith("wss://", url);
    }

    [Fact]
    public async Task Negotiate_WithoutRelay_Is503()
    {
        using var factory = new KilianFactory("E2E", new Dictionary<string, string?>
        {
            ["Testing:EnableTestAuth"] = "true",
            ["LabelPrinting:Relay"] = "None",
            ["Printers:CredentialStore"] = "Test",
            ["Printers:PublicBaseUrl"] = PrinterApi.PublicBaseUrl,
            ["Testing:FakeLabelConnector"] = "false",
        });
        factory.Time.SetUtcNow(DateTimeOffset.UtcNow);
        var api = new PrinterApi(factory);
        var printer = await api.SeedPrinter("Laden");
        using var client = api.ConnectorClient(printer);

        using var response = await client.GetAsync(Negotiate);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task State_Report_IsStored_AndShownAsReady_WhenConnected()
    {
        var printer = await _api.SeedPrinter("Laden");
        _api.SetConnected(printer.Id, true);
        using var client = _api.ConnectorClient(printer);

        using var response = await client.PutAsync(State, Json("{\"status\":\"ready\",\"queue\":[]}"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var listed = await ListedPrinter(printer.Id);
        Assert.Equal("ready", listed.GetProperty("status").GetString());
        Assert.True(listed.GetProperty("available").GetBoolean());
        Assert.Equal(_factory.Time.GetUtcNow(), listed.GetProperty("statusReportedAt").GetDateTimeOffset());
    }

    [Theory]
    [InlineData("paused", "paused", true)]
    [InlineData("noLabels", "noLabels", true)]
    [InlineData("switchedOff", "switchedOff", false)]
    public async Task State_MapsToEffectiveStatus_AndAvailability(string reported, string expected, bool available)
    {
        var printer = await _api.SeedPrinter("Laden");
        _api.SetConnected(printer.Id, true);
        using var client = _api.ConnectorClient(printer);
        using var response = await client.PutAsync(State, Json($"{{\"status\":\"{reported}\",\"queue\":[]}}"));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var listed = await ListedPrinter(printer.Id);
        Assert.Equal(expected, listed.GetProperty("status").GetString());
        Assert.Equal(available, listed.GetProperty("available").GetBoolean());
    }

    [Fact]
    public async Task State_Error_ShowsTheMessage()
    {
        var printer = await _api.SeedPrinter("Laden");
        _api.SetConnected(printer.Id, true);
        using var client = _api.ConnectorClient(printer);
        using var response = await client.PutAsync(State, Json("{\"status\":\"error\",\"message\":\"Papierstau\",\"queue\":[]}"));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var listed = await ListedPrinter(printer.Id);
        Assert.Equal("error", listed.GetProperty("status").GetString());
        Assert.Equal("Papierstau", listed.GetProperty("statusMessage").GetString());
        Assert.True(listed.GetProperty("available").GetBoolean());
    }

    [Fact]
    public async Task State_ReportedButNotConnected_IsNotConnected_AndNotAvailable()
    {
        var printer = await _api.SeedPrinter("Laden");
        _api.SetConnected(printer.Id, false);
        using var client = _api.ConnectorClient(printer);
        using var response = await client.PutAsync(State, Json("{\"status\":\"ready\",\"queue\":[]}"));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var listed = await ListedPrinter(printer.Id);
        Assert.Equal("notConnected", listed.GetProperty("status").GetString());
        Assert.False(listed.GetProperty("available").GetBoolean());
    }

    [Fact]
    public async Task Connected_WithoutAnyReport_IsNotConnected()
    {
        var printer = await _api.SeedPrinter("Laden");
        _api.SetConnected(printer.Id, true);

        var listed = await ListedPrinter(printer.Id);
        Assert.Equal("notConnected", listed.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Report_NeverChangesThePrinterETag()
    {
        var printer = await _api.SeedPrinter("Laden");
        _api.SetConnected(printer.Id, true);
        using var admin = _factory.CreateClientAs(Caller.Admin);
        using var before = await admin.GetAsync($"{Printers}/{printer.Id:D}");
        var etag = before.Headers.ETag!.Tag;

        using var client = _api.ConnectorClient(printer);
        using var first = await client.PutAsync(State, Json("{\"status\":\"ready\",\"queue\":[]}"));
        using var second = await client.PutAsync(State, Json("{\"status\":\"error\",\"message\":\"Tür offen\",\"queue\":[]}"));
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);

        using var after = await admin.GetAsync($"{Printers}/{printer.Id:D}");
        Assert.Equal(etag, after.Headers.ETag!.Tag);
    }

    [Theory]
    [InlineData("{\"queue\":[]}", "status", "required")]
    [InlineData("{\"status\":\"bogus\",\"queue\":[]}", "status", "invalidValue")]
    [InlineData("{\"status\":\"ready\"}", "queue", "required")]
    public async Task State_InvalidBody_IsValidationProblem(string body, string field, string code)
    {
        var printer = await _api.SeedPrinter("Laden");
        using var client = _api.ConnectorClient(printer);

        using var response = await client.PutAsync(State, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], Errors(await ReadJson(response), field));
    }

    [Fact]
    public async Task State_MessageLongerThan200_IsTooLong()
    {
        var printer = await _api.SeedPrinter("Laden");
        using var client = _api.ConnectorClient(printer);
        var message = new string('m', 201);

        using var response = await client.PutAsync(State, Json($"{{\"status\":\"error\",\"message\":\"{message}\",\"queue\":[]}}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(response), "message"));
    }

    [Fact]
    public async Task State_QueueWithMoreThan50Entries_IsTooLong()
    {
        var printer = await _api.SeedPrinter("Laden");
        using var client = _api.ConnectorClient(printer);
        var entries = string.Join(",", Enumerable.Repeat("{\"handedOverAt\":\"2026-11-27T10:00:00Z\",\"labelCount\":1,\"state\":\"waiting\"}", 51));

        using var response = await client.PutAsync(State, Json($"{{\"status\":\"ready\",\"queue\":[{entries}]}}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(response), "queue"));
    }

    [Fact]
    public async Task State_ReceiptEntry_IsStored_AndShownWithoutLabelCount()
    {
        var printer = await _api.SeedPrinter("Kasse");
        _api.SetConnected(printer.Id, true);
        using var client = _api.ConnectorClient(printer);
        var handedOver = _factory.Time.GetUtcNow().AddMinutes(-1);
        var body = $"{{\"status\":\"ready\",\"queue\":[{{\"handedOverAt\":\"{handedOver:O}\",\"receipt\":\"Beleg ft1A3#42 – Kassa 1\",\"state\":\"waiting\"}}]}}";

        using var put = await client.PutAsync(State, Json(body));
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        using var user = _factory.CreateClientAs(Caller.User);
        using var details = await user.GetAsync($"{Printers}/{printer.Id:D}");
        var entry = (await ReadJson(details)).GetProperty("queue").EnumerateArray().Single();
        Assert.Equal("Beleg ft1A3#42 – Kassa 1", entry.GetProperty("receipt").GetString());
        Assert.Equal("waiting", entry.GetProperty("state").GetString());
        Assert.False(entry.TryGetProperty("labelCount", out _), "a receipt entry has no label count");
    }

    [Theory]
    [InlineData(",\"labelCount\":2,\"receipt\":\"Beleg ft1A3#42 – Kassa 1\"")]
    [InlineData("")]
    public async Task State_EntryWithBothOrNeitherLabelCountAndReceipt_IsInvalid(string fields)
    {
        var printer = await _api.SeedPrinter("Laden");
        using var client = _api.ConnectorClient(printer);
        var body = $"{{\"status\":\"ready\",\"queue\":[{{\"handedOverAt\":\"2026-11-27T10:00:00Z\",\"state\":\"waiting\"{fields}}}]}}";

        using var response = await client.PutAsync(State, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidValue"], Errors(await ReadJson(response), "queue"));
    }

    [Fact]
    public async Task State_ReceiptLongerThan120_IsInvalid()
    {
        var printer = await _api.SeedPrinter("Kasse");
        using var client = _api.ConnectorClient(printer);
        var receipt = new string('r', 121);
        var body = $"{{\"status\":\"ready\",\"queue\":[{{\"handedOverAt\":\"2026-11-27T10:00:00Z\",\"receipt\":\"{receipt}\",\"state\":\"waiting\"}}]}}";

        using var response = await client.PutAsync(State, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidValue"], Errors(await ReadJson(response), "queue"));
    }

    [Fact]
    public async Task State_BodyLargerThan16Kb_Is413()
    {
        var printer = await _api.SeedPrinter("Laden");
        using var client = _api.ConnectorClient(printer);
        var padding = new string('p', 17 * 1024);

        using var response = await client.PutAsync(State, Json($"{{\"status\":\"ready\",\"queue\":[],\"padding\":\"{padding}\"}}"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task State_WithRefusedAssertion_IsRefused_AndNothingIsStored()
    {
        var printer = await _api.SeedPrinter("Laden");
        _api.SetConnected(printer.Id, true);
        using var client = _factory.CreateClientAs(Caller.LabelConnector);
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            PrinterApi.AssertionHeader, PrinterApi.Assertion(printer.Id, TestCertificates.Create(printer.Id, now: _factory.Time.GetUtcNow()), _factory.Time.GetUtcNow()));

        using var response = await client.PutAsync(State, Json("{\"status\":\"ready\",\"queue\":[]}"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("notConnected", (await ListedPrinter(printer.Id)).GetProperty("status").GetString());
        Assert.NotNull(await RefusedAt(printer.Id));
    }
}
