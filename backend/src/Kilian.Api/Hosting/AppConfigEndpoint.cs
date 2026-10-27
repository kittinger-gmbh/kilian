using Kilian.Api.Auth;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Hosting;

/// <summary>Public runtime configuration for the SPA (no secrets).</summary>
public sealed record AppConfig(string TenantId, string ClientId, string ApiScope, string ReleaseVersion, string AuthMode);

public static class AppConfigEndpoint
{
    public static IEndpointRouteBuilder MapAppConfig(this IEndpointRouteBuilder endpoints, bool testAuthEnabled)
    {
        endpoints.MapGet("/app-config.json", (IOptions<AuthOptions> options, HttpContext context) =>
        {
            var auth = options.Value;
            context.Response.Headers.CacheControl = "no-cache";
            return Results.Json(new AppConfig(
                auth.TenantId ?? string.Empty,
                auth.ClientId ?? string.Empty,
                auth.ApiScope,
                Environment.GetEnvironmentVariable("RELEASE_VERSION") is { Length: > 0 } version ? version : "dev",
                testAuthEnabled ? "test" : "msal"));
        })
            .WithName("getAppConfig")
            .Produces<AppConfig>()
            .AllowAnonymous();
        return endpoints;
    }
}
