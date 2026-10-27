using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Hosting;

public sealed class TestAuthEndpointTests
{
    private static KilianFactory Create(string environment, string? enableTestAuth) =>
        new(environment, new Dictionary<string, string?> { ["Testing:EnableTestAuth"] = enableTestAuth });

    [Theory]
    [InlineData("admin", "Admin")]
    [InlineData("user", "User")]
    [InlineData("norole", null)]
    public async Task Token_IsIssuedInE2EWithSwitch(string who, string? expectedRole)
    {
        using var factory = Create("E2E", "true");
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/test-auth/token?as={who}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var token = json.RootElement.GetProperty("accessToken").GetString();
        Assert.False(string.IsNullOrEmpty(token));
        var payload = token!.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var claims = JsonDocument.Parse(Convert.FromBase64String(payload));
        Assert.Equal(KilianFactory.ClientId, claims.RootElement.GetProperty("aud").GetString());
        Assert.Equal("access_as_user", claims.RootElement.GetProperty("scp").GetString());
        if (expectedRole is null)
        {
            Assert.False(claims.RootElement.TryGetProperty("roles", out _));
        }
        else
        {
            Assert.Equal(expectedRole, claims.RootElement.GetProperty("roles")[0].GetString());
        }
    }

    [Fact]
    public async Task Token_UnknownPersona_Returns400()
    {
        using var factory = Create("E2E", "true");
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/test-auth/token?as=root");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("E2E", null)]
    [InlineData("E2E", "false")]
    [InlineData("Development", "true")]
    [InlineData("Production", "true")]
    [InlineData("Production", null)]
    public async Task Token_Returns404WhenNotFullyEnabled(string environment, string? enable)
    {
        using var factory = Create(environment, enable);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/test-auth/token?as=admin");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("E2E", "true", "test")]
    [InlineData("E2E", null, "msal")]
    [InlineData("Development", "true", "msal")]
    [InlineData("Production", null, "msal")]
    public async Task AppConfig_AuthModeIsTestOnlyInFencedMode(string environment, string? enable, string expected)
    {
        using var factory = Create(environment, enable);
        using var client = factory.CreateClient();

        using var json = JsonDocument.Parse(await client.GetStringAsync("/app-config.json"));

        Assert.Equal(expected, json.RootElement.GetProperty("authMode").GetString());
    }
}
