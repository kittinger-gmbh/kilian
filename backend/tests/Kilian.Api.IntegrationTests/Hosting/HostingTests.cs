using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Hosting;

public sealed class HostingTests : IClassFixture<KilianFactory>
{
    // 'wasm-unsafe-eval' lets the self-hosted barcode decoder (camera scanner, research R17) compile its WebAssembly; it allows no eval of strings.
    // img-src blob: shows the receipt pictures and the chosen logo file, which the app loads through object URLs.
    private const string ExpectedCsp =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self' data: blob:; " +
        "connect-src 'self' https://login.microsoftonline.com; frame-src 'self' https://login.microsoftonline.com; " +
        "frame-ancestors 'self'; base-uri 'self'; form-action 'self'; object-src 'none'";

    private readonly KilianFactory _factory;

    public HostingTests(KilianFactory factory) => _factory = factory;

    [Fact]
    public async Task AppConfig_IsAnonymousAndReturnsConfiguredValues()
    {
        using var client = _factory.CreateClientAs(Caller.Anonymous);

        var response = await client.GetAsync("/app-config.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        Assert.Equal(KilianFactory.TenantId, root.GetProperty("tenantId").GetString());
        Assert.Equal(KilianFactory.ClientId, root.GetProperty("clientId").GetString());
        Assert.Equal($"api://{KilianFactory.ClientId}/access_as_user", root.GetProperty("apiScope").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("releaseVersion").GetString()));
        Assert.Equal("msal", root.GetProperty("authMode").GetString());
    }

    [Fact]
    public async Task HealthLive_Returns200()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task HealthReady_Returns200WhenConfigurationIsValid()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task HealthReady_Returns503WhenClientIdIsMissing()
    {
        using var factory = new KilianFactory("Development", new Dictionary<string, string?> { ["Auth:ClientId"] = null });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Theory]
    [InlineData("/app-config.json")]
    [InlineData("/health/live")]
    [InlineData("/")]
    [InlineData("/artikel")]
    [InlineData("/assets/app-abc123.js")]
    [InlineData("/assets/missing.js")]
    [InlineData("/api/unknown")]
    public async Task EveryResponse_CarriesSecurityHeaders(string path)
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync(path);

        Assert.Equal(ExpectedCsp, Single(response, "Content-Security-Policy"));
        Assert.Equal("max-age=31536000; includeSubDomains", Single(response, "Strict-Transport-Security"));
        Assert.Equal("nosniff", Single(response, "X-Content-Type-Options"));
        Assert.Equal("strict-origin-when-cross-origin", Single(response, "Referrer-Policy"));
        Assert.Equal("camera=(self), microphone=(), geolocation=()", Single(response, "Permissions-Policy"));
    }

    [Fact]
    public async Task MissingAsset_Returns404NotIndexHtml()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/assets/x.js");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("KILIAN-SPA-SHELL", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnknownClientRoute_FallsBackToIndexHtmlWithNoCache()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/artikel");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("KILIAN-SPA-SHELL", await response.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Root_ServesIndexHtmlWithNoCache()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("KILIAN-SPA-SHELL", await response.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/api/unknown")]
    [InlineData("/health/unknown")]
    [InlineData("/test-auth/token")]
    public async Task ReservedPrefixes_NeverReturnIndexHtml(string path)
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync(path);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("KILIAN-SPA-SHELL", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Assets_AreImmutablyCached()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/assets/app-abc123.js");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task ApiResponses_AreNoStore()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/unknown");

        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    private static string Single(HttpResponseMessage response, string name)
    {
        Assert.True(response.Headers.TryGetValues(name, out var values), $"Missing header {name}");
        return Assert.Single(values);
    }
}
