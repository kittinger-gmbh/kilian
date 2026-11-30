using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Printers;

/// <summary>
/// The authorization matrix of the printer endpoints (feature 011, US1, T032): no token, user, admin, connector app token, and the printer
/// assertion on the connector endpoints (research R2, R11).
/// </summary>
/// <remarks>
/// Rows of the queue endpoints (T077) are in. TODO rows for the job endpoints of US2 (<c>GET /api/printer-connector/jobs/{id}</c> and its
/// result), to add when they are covered here.
/// </remarks>
public sealed class PrinterAuthMatrixTests : IDisposable
{
    private readonly KilianFactory _factory = PrinterApi.NewFactory();
    private readonly PrinterApi _api;

    public PrinterAuthMatrixTests() => _api = new PrinterApi(_factory);

    public void Dispose() => _factory.Dispose();

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static async Task AssertPrinterAssertionInvalid(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("printerAssertionInvalid", (await ReadJson(response)).GetProperty("code").GetString());
    }

    private HttpClient ConnectorToken() => _factory.CreateClientAs(Caller.LabelConnector);

    /// <summary>Every printer endpoint that exists now, with a method, a URL and a body (the ids are of <paramref name="printer"/>).</summary>
    private static IEnumerable<(HttpMethod Method, string Url, string? Body)> PrinterEndpoints(Guid printerId) =>
    [
        (HttpMethod.Get, "/api/printers", null),
        (HttpMethod.Post, "/api/printers", "{\"name\":\"Neu\",\"model\":\"LW450\"}"),
        (HttpMethod.Get, $"/api/printers/{printerId:D}", null),
        (HttpMethod.Put, $"/api/printers/{printerId:D}", "{\"name\":\"Neu\",\"model\":\"LW450\"}"),
        (HttpMethod.Put, $"/api/printers/{printerId:D}/default", null),
        (HttpMethod.Put, $"/api/printers/{printerId:D}/certificate", "{\"certificate\":\"AAAA\"}"),
        (HttpMethod.Delete, $"/api/printers/{printerId:D}/certificate", null),
        (HttpMethod.Delete, $"/api/printers/{printerId:D}", null),
        (HttpMethod.Post, $"/api/printers/{printerId:D}/queue/clear", null),
    ];

    /// <summary>Every printer-connector endpoint that exists now (the test probe only exists with test auth, which the printer host has).</summary>
    private static IEnumerable<(HttpMethod Method, string Url, string? Body)> ConnectorEndpoints() =>
    [
        (HttpMethod.Get, "/api/printer-connector/negotiate", null),
        (HttpMethod.Put, "/api/printer-connector/state", "{\"status\":\"ready\",\"queue\":[]}"),
        (HttpMethod.Get, "/api/printer-connector/ping", null),
        (HttpMethod.Post, $"/api/printer-connector/commands/{Guid.Empty:D}/result", "{\"outcome\":\"failed\"}"),
    ];

    private static HttpRequestMessage Request((HttpMethod Method, string Url, string? Body) endpoint, string? assertion = null)
    {
        var request = new HttpRequestMessage(endpoint.Method, endpoint.Url)
        {
            Content = endpoint.Body is null ? null : Json(endpoint.Body),
        };
        if (assertion is not null)
        {
            request.Headers.TryAddWithoutValidation(PrinterApi.AssertionHeader, assertion);
        }

        return request;
    }

    [Fact]
    public async Task NoToken_Is401_OnEveryPrinterEndpoint()
    {
        var printer = await _api.SeedPrinter("Laden");
        using var anonymous = _factory.CreateClient();
        foreach (var endpoint in PrinterEndpoints(printer.Id).Concat(ConnectorEndpoints()))
        {
            using var response = await anonymous.SendAsync(Request(endpoint));
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{endpoint.Method} {endpoint.Url} answered {(int)response.StatusCode}.");
        }
    }

    [Fact]
    public async Task User_ListAndDetails_Are200_WithoutAdminFields()
    {
        var printer = await _api.SeedPrinter("Laden");
        using var user = _factory.CreateClientAs(Caller.User);

        using var list = await user.GetAsync("/api/printers");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var first = (await ReadJson(list)).EnumerateArray().Single();
        AssertNoAdminFields(first);

        using var details = await user.GetAsync($"/api/printers/{printer.Id:D}");
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        AssertNoAdminFields(await ReadJson(details));
    }

    private static void AssertNoAdminFields(JsonElement printer)
    {
        Assert.False(printer.TryGetProperty("setup", out _), "setup must be admin only");
        Assert.False(printer.TryGetProperty("certificate", out _), "certificate must be admin only");
        Assert.False(printer.TryGetProperty("refusedAttemptAt", out _), "refusedAttemptAt must be admin only");
        Assert.False(printer.TryGetProperty("certificateNotAfter", out _), "certificateNotAfter must be admin only");
    }

    [Fact]
    public async Task User_WriteRequests_Are403()
    {
        var printer = await _api.SeedPrinter("Laden");
        using var user = _factory.CreateClientAs(Caller.User);

        using var create = await user.PostAsync("/api/printers", Json("{\"name\":\"Neu\",\"model\":\"LW450\"}"));
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);

        using var rename = await Send(user, HttpMethod.Put, $"/api/printers/{printer.Id:D}", "{\"name\":\"Neu\",\"model\":\"LW450\"}");
        Assert.Equal(HttpStatusCode.Forbidden, rename.StatusCode);

        foreach (var endpoint in PrinterEndpoints(printer.Id).Where(e => e.Method != HttpMethod.Get && e.Method != HttpMethod.Post && e.Url.Length > $"/api/printers/{printer.Id:D}".Length))
        {
            var request = Request(endpoint);
            request.Headers.TryAddWithoutValidation("If-Match", "\"0000000000000001\"");
            using var response = await user.SendAsync(request);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{endpoint.Method} {endpoint.Url} answered {(int)response.StatusCode} for a user.");
        }

        using var delete = await user.SendAsync(Request((HttpMethod.Delete, $"/api/printers/{printer.Id:D}", null)));
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, string body)
    {
        var request = new HttpRequestMessage(method, url) { Content = Json(body) };
        request.Headers.TryAddWithoutValidation("If-Match", "\"0000000000000001\"");
        return client.SendAsync(request);
    }

    [Fact]
    public async Task ConnectorToken_Is403_OnEveryPrinterEndpoint_AndOnLabelPrints()
    {
        var printer = await _api.SeedPrinter("Laden");
        using var connector = ConnectorToken();
        foreach (var endpoint in PrinterEndpoints(printer.Id))
        {
            using var response = await connector.SendAsync(Request(endpoint));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using var labelPrint = await connector.PostAsync("/api/label-prints", Json("{}"));
        Assert.Equal(HttpStatusCode.Forbidden, labelPrint.StatusCode);
    }

    [Fact]
    public async Task UserToken_Is403_OnEveryConnectorEndpoint()
    {
        var printer = await _api.SeedPrinter("Laden");
        using var user = _factory.CreateClientAs(Caller.User);
        var assertion = PrinterApi.Assertion(printer.Id, printer.Certificate!, _factory.Time.GetUtcNow());
        foreach (var endpoint in ConnectorEndpoints())
        {
            using var response = await user.SendAsync(Request(endpoint, assertion));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Fact]
    public async Task ConnectorToken_WithoutAssertion_Is403PrinterAssertionInvalid()
    {
        using var connector = ConnectorToken();
        foreach (var endpoint in ConnectorEndpoints())
        {
            using var response = await connector.SendAsync(Request(endpoint));
            await AssertPrinterAssertionInvalid(response);
        }
    }

    [Fact]
    public async Task ConnectorToken_WithInvalidAssertion_Is403PrinterAssertionInvalid()
    {
        var printer = await _api.SeedPrinter("Laden");
        var expired = PrinterApi.Assertion(printer.Id, printer.Certificate!, _factory.Time.GetUtcNow() - TimeSpan.FromMinutes(10));
        using var connector = ConnectorToken();
        foreach (var endpoint in ConnectorEndpoints())
        {
            using var response = await connector.SendAsync(Request(endpoint, expired));
            await AssertPrinterAssertionInvalid(response);
        }
    }

    [Fact]
    public async Task ConnectorToken_WithValidAssertion_ReachesTheConnectorEndpoints()
    {
        var printer = await _api.SeedPrinter("Laden");
        using var client = _api.ConnectorClient(printer);
        using var negotiate = await client.GetAsync("/api/printer-connector/negotiate");
        Assert.Equal(HttpStatusCode.OK, negotiate.StatusCode);

        using var state = await client.PutAsync("/api/printer-connector/state", Json("{\"status\":\"ready\",\"queue\":[]}"));
        Assert.Equal(HttpStatusCode.NoContent, state.StatusCode);

        // An unknown command is a 409, not a refusal of the caller.
        using var command = await client.PostAsync($"/api/printer-connector/commands/{Guid.NewGuid():D}/result", Json("{\"outcome\":\"failed\"}"));
        Assert.Equal(HttpStatusCode.Conflict, command.StatusCode);
    }

    [Theory]
    [InlineData(Caller.User)]
    [InlineData(Caller.Admin)]
    public async Task UserAndAdmin_MayClearTheQueue_SoAnUnavailablePrinterAnswers409Not403(Caller caller)
    {
        var printer = await _api.SeedPrinter("Laden", withCertificate: false);
        using var client = _factory.CreateClientAs(caller);

        using var response = await client.PostAsync($"/api/printers/{printer.Id:D}/queue/clear", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task OtherCallers_AreRefusedOnClear_WithoutTheQueueClearPermission()
    {
        var printer = await _api.SeedPrinter("Laden");
        using var anonymous = _factory.CreateClient();
        using var noToken = await anonymous.PostAsync($"/api/printers/{printer.Id:D}/queue/clear", null);
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);

        using var connector = ConnectorToken();
        using var token = await connector.PostAsync($"/api/printers/{printer.Id:D}/queue/clear", null);
        Assert.Equal(HttpStatusCode.Forbidden, token.StatusCode);
    }
}
