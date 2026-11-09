using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.IntegrationTests.Hosting;

public sealed class JwtBearerMetadataTests
{
    private static KilianFactory Create(string environment, string? enableTestAuth) =>
        new(environment, new Dictionary<string, string?> { ["Testing:EnableTestAuth"] = enableTestAuth });

    private static JwtBearerOptions Options(KilianFactory factory) =>
        factory.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);

    [Fact]
    public async Task TestAuth_DoesNotFetchEntraMetadata_AndStillAcceptsTestTokens()
    {
        using var factory = Create("E2E", "true");
        using var client = factory.CreateClient();

        var options = Options(factory);
        Assert.Null(options.ConfigurationManager);
        Assert.Null(options.Authority);
        Assert.True(string.IsNullOrEmpty(options.MetadataAddress));
        Assert.Equal(KilianFactory.Issuer, options.TokenValidationParameters.ValidIssuer);

        using var json = JsonDocument.Parse(await client.GetStringAsync("/test-auth/token?as=admin"));
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", json.RootElement.GetProperty("accessToken").GetString());
        var response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public void WithoutTestAuth_UsesEntraMetadataFromAuthority()
    {
        using var factory = Create("Development", null);
        using var client = factory.CreateClient();

        var options = Options(factory);
        Assert.Equal(KilianFactory.Issuer, options.Authority);
        Assert.NotNull(options.ConfigurationManager);
    }
}
