using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Kilian.Api.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Kilian.Api.Hosting.TestAuth;

/// <summary>Throw-away signing key generated in memory at startup; registered only in the fenced E2E mode.</summary>
public sealed class TestAuthSigningKey : IDisposable
{
    private readonly RSA _rsa = RSA.Create(2048);

    public TestAuthSigningKey()
    {
        Key = new RsaSecurityKey(_rsa) { KeyId = "kilian-test-auth" };
    }

    public SecurityKey Key { get; }

    public void Dispose() => _rsa.Dispose();
}

public sealed class TestTokenIssuer(TestAuthSigningKey signingKey)
{
    private static readonly Dictionary<string, (string Oid, string Name, string[] Roles)> Personas =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["admin"] = ("aaaaaaaa-0000-0000-0000-000000000001", "Test Admin", ["Admin"]),
            ["user"] = ("aaaaaaaa-0000-0000-0000-000000000002", "Test User", ["User"]),
            ["norole"] = ("aaaaaaaa-0000-0000-0000-000000000003", "Test NoRole", []),
        };

    public static bool IsKnown(string? persona) => persona is not null && Personas.ContainsKey(persona);

    public string Issue(string persona, string tenantId, string clientId)
    {
        if (!Personas.TryGetValue(persona, out var p))
        {
            throw new ArgumentException("Unknown test persona.", nameof(persona));
        }

        var claims = new List<Claim>
        {
            new("oid", p.Oid),
            new("name", p.Name),
            new("preferred_username", $"{persona.ToLowerInvariant()}@test.invalid"),
            new("scp", AuthOptions.ScopeName),
        };
        if (p.Roles.Length > 0)
        {
            // Entra emits app roles as a JSON array, even for a single role.
            claims.Add(new Claim("roles", System.Text.Json.JsonSerializer.Serialize(p.Roles), JsonClaimValueTypes.JsonArray));
        }

        var now = DateTime.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = $"https://login.microsoftonline.com/{tenantId}/v2.0",
            Audience = clientId,
            NotBefore = now.AddMinutes(-1),
            Expires = now.AddHours(1),
            SigningCredentials = new SigningCredentials(signingKey.Key, SecurityAlgorithms.RsaSha256),
        };
        var handler = new JwtSecurityTokenHandler();
        handler.OutboundClaimTypeMap.Clear();
        return handler.WriteToken(handler.CreateJwtSecurityToken(descriptor));
    }
}

public static class TestAuthExtensions
{
    /// <summary>Registers the test key and trusts it in the JWT bearer handler. No-op unless the fence is fully open.</summary>
    /// <returns><c>true</c> when test auth is enabled.</returns>
    public static bool AddTestAuth(IServiceCollection services, IConfiguration configuration, string environmentName)
    {
        if (!TestAuthGuard.Validate(configuration, environmentName))
        {
            return false;
        }

        var key = new TestAuthSigningKey();
        services.AddSingleton(key);
        services.AddSingleton<TestTokenIssuer>();
        services.AddSingleton<FakeLabelConnector>();
        services.AddHostedService(provider => provider.GetRequiredService<FakeLabelConnector>());
        services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            var parameters = options.TokenValidationParameters;
            parameters.IssuerSigningKeys = (parameters.IssuerSigningKeys ?? []).Append(key.Key).ToArray();

            // Registered after AddJwtBearer's own post-configure, so the OIDC ConfigurationManager already exists here. Drop it:
            // the test key is the only signer, and the handler must not fetch Entra metadata (it can stall requests for seconds).
            options.ConfigurationManager = null;
            options.Authority = null;
            options.MetadataAddress = null!;
        });
        return true;
    }

    public static IEndpointRouteBuilder MapTestAuth(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/test-auth/token", (string? @as, TestTokenIssuer issuer, IOptions<AuthOptions> options, HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!TestTokenIssuer.IsKnown(@as))
            {
                return Results.BadRequest(new { error = "Query parameter 'as' must be admin, user or norole." });
            }

            var auth = options.Value;
            if (!auth.TryValidate(out _))
            {
                return Results.Problem("Auth configuration is invalid.");
            }

            return Results.Json(new
            {
                accessToken = issuer.Issue(@as!, auth.TenantId!, auth.ClientId!),
                expiresIn = 3600,
            });
        }).AllowAnonymous();

        // The E2E fake label connector (research R12): what it recorded, and what the printer answers next.
        endpoints.MapGet("/api/test/label-jobs", (FakeLabelConnector connector) =>
        {
            var jobs = connector.Jobs.Select(job => new
            {
                jobId = job.JobId,
                labels = job.Labels.Select(label => new { ean = label.Ean, price = label.Price }),
            });
            return Results.Ok(new { jobs });
        }).AllowAnonymous();

        endpoints.MapPost("/api/test/label-printer", (FakeLabelPrinterRequest? request, FakeLabelConnector connector) =>
        {
            if (!FakeLabelConnector.TryParseState(request?.State, out var state))
            {
                return Results.BadRequest(new { error = "Field 'state' must be ok, offline, paused or noResult." });
            }

            connector.PrinterState = state;
            return Results.Ok(new { state = request!.State });
        }).AllowAnonymous();
        return endpoints;
    }
}

/// <summary>The body of <c>POST /api/test/label-printer</c>.</summary>
public sealed record FakeLabelPrinterRequest(string? State);
