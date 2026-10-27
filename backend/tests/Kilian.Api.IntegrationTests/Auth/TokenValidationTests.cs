using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.IdentityModel.Tokens;

namespace Kilian.Api.IntegrationTests.Auth;

public sealed class TokenValidationTests : IClassFixture<KilianFactory>
{
    private const string ProblemJson = "application/problem+json";

    private readonly KilianFactory _factory;

    public TokenValidationTests(KilianFactory factory) => _factory = factory;

    [Fact]
    public async Task NoToken_Returns401Problem()
    {
        using var client = _factory.CreateClientAs(Caller.Anonymous);

        var response = await client.GetAsync("/api/me");

        await AssertRejected(response);
    }

    [Fact]
    public async Task ExpiredToken_Returns401() =>
        await AssertRejected(await GetMe(_factory.Jwt.Mint(new TokenOptions { Lifetime = TimeSpan.FromMinutes(-10) })));

    [Fact]
    public async Task WrongAudience_Returns401() =>
        await AssertRejected(await GetMe(_factory.Jwt.Mint(new TokenOptions { Audience = "99999999-9999-9999-9999-999999999999" })));

    [Fact]
    public async Task WrongIssuer_Returns401() =>
        await AssertRejected(await GetMe(_factory.Jwt.Mint(new TokenOptions { Issuer = "https://evil.example.com/v2.0" })));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("other_scope")]
    public async Task MissingScope_Returns401(string? scope) =>
        await AssertRejected(await GetMe(_factory.Jwt.Mint(new TokenOptions { Scope = scope })));

    [Fact]
    public async Task ScopeAmongOthers_IsAccepted()
    {
        var response = await GetMe(_factory.Jwt.Mint(new TokenOptions { Scope = "profile access_as_user" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task TamperedSignature_Returns401()
    {
        using var otherKey = new TestJwt();
        var forged = otherKey.Mint(new TokenOptions());

        await AssertRejected(await GetMe(forged));

        var valid = _factory.Jwt.Mint(new TokenOptions());
        var parts = valid.Split('.');
        var signature = parts[2].ToCharArray();
        signature[10] = signature[10] == 'A' ? 'B' : 'A';
        await AssertRejected(await GetMe($"{parts[0]}.{parts[1]}.{new string(signature)}"));
    }

    [Fact]
    public async Task AlgNone_Returns401()
    {
        var valid = _factory.Jwt.Mint(new TokenOptions());
        var payload = valid.Split('.')[1];
        var header = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes("""{"alg":"none","typ":"JWT"}"""));

        await AssertRejected(await GetMe($"{header}.{payload}."));
    }

    [Fact]
    public async Task ValidToken_ReturnsIdAndName()
    {
        var response = await GetMe(_factory.Jwt.Mint(new TokenOptions()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("11111111-1111-1111-1111-111111111111", json.RootElement.GetProperty("id").GetString());
        Assert.Equal("Test Person", json.RootElement.GetProperty("displayName").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task EmptyName_FallsBackToPreferredUsername(string? name)
    {
        var response = await GetMe(_factory.Jwt.Mint(new TokenOptions { Name = name }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("test.person@example.com", json.RootElement.GetProperty("displayName").GetString());
    }

    private async Task<HttpResponseMessage> GetMe(string token)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.GetAsync("/api/me");
    }

    private static async Task AssertRejected(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Test Person", body);
        Assert.DoesNotContain("11111111-1111-1111-1111-111111111111", body);
        Assert.DoesNotContain("test.person@example.com", body);
    }
}
