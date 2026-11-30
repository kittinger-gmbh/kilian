using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace Kilian.Api.IntegrationTests.Support;

public enum Caller
{
    Anonymous,
    NoRole,
    User,
    Admin,

    /// <summary>The label connector: an app-only token (no scope, <c>idtyp = app</c>) with the app role <c>LabelConnector</c>.</summary>
    LabelConnector,
}

/// <summary>Options for a minted test token. Defaults produce a valid token for the given factory ids.</summary>
public sealed record TokenOptions
{
    public string? Oid { get; init; } = "11111111-1111-1111-1111-111111111111";
    public string? Name { get; init; } = "Test Person";
    public string? PreferredUsername { get; init; } = "test.person@example.com";
    public IReadOnlyList<string> Roles { get; init; } = [];
    public string? Scope { get; init; } = "access_as_user";

    /// <summary>The <c>idtyp</c> claim; Entra sets <c>app</c> on app-only tokens.</summary>
    public string? IdentityType { get; init; }
    public string Audience { get; init; } = KilianFactory.ClientId;
    public string Issuer { get; init; } = KilianFactory.Issuer;
    public TimeSpan Lifetime { get; init; } = TimeSpan.FromMinutes(30);
}

/// <summary>Generates an RSA test key and mints real signed JWTs.</summary>
public sealed class TestJwt : IDisposable
{
    private readonly RSA _rsa = RSA.Create(2048);

    public TestJwt()
    {
        SigningKey = new RsaSecurityKey(_rsa) { KeyId = "integration-test-key" };
    }

    public SecurityKey SigningKey { get; }

    public string Mint(TokenOptions? options = null) => Mint(options, SigningKey);

    public static string Mint(TokenOptions? options, SecurityKey key)
    {
        options ??= new TokenOptions();
        var now = DateTime.UtcNow;
        var claims = new List<Claim>();
        void Add(string type, string? value)
        {
            if (value is not null)
            {
                claims.Add(new Claim(type, value));
            }
        }

        Add("oid", options.Oid);
        Add("name", options.Name);
        Add("preferred_username", options.PreferredUsername);
        Add("scp", options.Scope);
        Add("idtyp", options.IdentityType);
        if (options.Roles.Count > 0)
        {
            // Entra emits app roles as a JSON array, even for a single role.
            claims.Add(new Claim("roles", System.Text.Json.JsonSerializer.Serialize(options.Roles), JsonClaimValueTypes.JsonArray));
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = options.Issuer,
            Audience = options.Audience,
            NotBefore = now.AddMinutes(-1),
            IssuedAt = now.AddMinutes(-1),
            // Expires must be after NotBefore; negative lifetimes produce an already expired token.
            Expires = now.Add(options.Lifetime) > now.AddMinutes(-1) ? now.Add(options.Lifetime) : now.AddMinutes(-1).AddSeconds(1),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        };
        var handler = new JwtSecurityTokenHandler { SetDefaultTimesOnTokenCreation = false };
        handler.OutboundClaimTypeMap.Clear();
        return handler.WriteToken(handler.CreateJwtSecurityToken(descriptor));
    }

    public static TokenOptions For(Caller caller) => caller switch
    {
        Caller.User => new TokenOptions { Roles = ["User"] },
        Caller.Admin => new TokenOptions { Roles = ["Admin"] },
        Caller.LabelConnector => new TokenOptions
        {
            Oid = null,
            Name = null,
            PreferredUsername = null,
            Scope = null,
            IdentityType = "app",
            Roles = ["LabelConnector"],
        },
        _ => new TokenOptions(),
    };

    public void Dispose() => _rsa.Dispose();
}
