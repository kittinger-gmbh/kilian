using Kilian.Api.Auth;
using Microsoft.AspNetCore.StaticFiles;

namespace Kilian.Api.Hosting;

/// <summary>Static file caching and the SPA fallback (research R10/R12).</summary>
public static class StaticAssetCaching
{
    private static readonly string[] ReservedPrefixes = ["/api", "/assets", "/health", "/test-auth"];

    public static IApplicationBuilder UseSpaStaticFiles(this IApplicationBuilder app)
    {
        app.UseDefaultFiles();
        return app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                context.Context.Response.Headers.CacheControl =
                    context.Context.Request.Path.StartsWithSegments("/assets")
                        ? "public, max-age=31536000, immutable"
                        : "no-cache";
            },
        });
    }

    /// <summary>
    /// Anonymous 404 for unmatched requests under the reserved non-API prefixes (e.g. a missing asset). Without it the
    /// fallback authorization policy would answer 401. Must run after static files and before authorization.
    /// </summary>
    public static IApplicationBuilder UseReservedPathNotFound(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint() is null
                && ReservedPrefixes.Where(prefix => prefix != "/api").Any(prefix => context.Request.Path.StartsWithSegments(prefix)))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next(context);
        });

    /// <summary>Unknown non-reserved GET paths get <c>index.html</c>; reserved prefixes get a real 404.</summary>
    public static IEndpointRouteBuilder MapSpaFallback(this IEndpointRouteBuilder endpoints)
    {
        // Not anonymous: unknown API routes answer 401 to anonymous callers, 403 to callers without a role (deny by default)
        // and 404 to everyone else.
        endpoints.MapFallback("/api/{**path}", context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }).RequireAuthorization(AuthExtensions.HasRolePolicy);
        endpoints.MapFallback(async context =>
        {
            var env = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
            var file = env.WebRootFileProvider.GetFileInfo("index.html");
            var reserved = ReservedPrefixes.Any(prefix => context.Request.Path.StartsWithSegments(prefix));
            if (reserved || !file.Exists || !(HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.Headers.CacheControl = "no-cache";
            await context.Response.SendFileAsync(file, context.RequestAborted);
        }).AllowAnonymous();
        return endpoints;
    }
}
