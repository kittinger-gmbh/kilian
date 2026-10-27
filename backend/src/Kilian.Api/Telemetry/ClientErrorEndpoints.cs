using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Kilian.Api.Auth;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kilian.Api.Telemetry;

/// <summary><c>POST /api/client-errors</c>: frontend errors end up in the structured log (research R13).</summary>
public static class ClientErrorEndpoints
{
    public const string RateLimitPolicy = "client-errors";
    public const int MaxBodyBytes = 16 * 1024;
    public const int ReportsPerMinute = 20;

    public static IServiceCollection AddClientErrorReporting(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst("oid")?.Value ?? string.Empty,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = ReportsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
        });

    /// <summary>Rejects over-long bodies of size-limited endpoints before binding (413).</summary>
    public static IApplicationBuilder UseRequestBodyLimit(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize is { } max)
            {
                if (context.Request.ContentLength > max)
                {
                    context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    return;
                }

                var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
                if (feature is { IsReadOnly: false })
                {
                    feature.MaxRequestBodySize = max;
                }
            }

            await next(context);
        });

    public static IEndpointRouteBuilder MapClientErrors(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/client-errors", async (HttpRequest request, ClaimsPrincipal user, ILoggerFactory loggers, CancellationToken cancellationToken) =>
            {
                // Read by hand: a typed body parameter adds a content-type route constraint, which would let the
                // "/api/{**path}" fallback answer 404 instead of 415.
                if (!request.HasJsonContentType())
                {
                    return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                ClientErrorReport? report;
                try
                {
                    report = await request.ReadFromJsonAsync<ClientErrorReport>(cancellationToken);
                }
                catch (JsonException)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { [string.Empty] = ["The request body is not a valid client error report."] });
                }

                if (report is null)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { [string.Empty] = ["The request body is required."] });
                }

                var errors = report.Validate();
                if (errors.Count > 0)
                {
                    return Results.ValidationProblem(errors);
                }

                loggers.CreateLogger("Kilian.Api.ClientErrors").LogWarning(
                    "Client error reported by {UserOid} on {Route} (release {ReleaseVersion}, trace {TraceId}) at {OccurredAt}: {Message}\n{Stack}",
                    user.FindFirst("oid")?.Value,
                    report.Route,
                    report.ReleaseVersion,
                    report.TraceId,
                    report.OccurredAt,
                    report.Message,
                    report.Stack);
                return Results.Accepted();
            })
            .WithName("reportClientError")
            .WithSummary("Report a frontend error for telemetry")
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .Produces(StatusCodes.Status429TooManyRequests)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(ClientErrorReport)))
            .RequireRateLimiting(RateLimitPolicy)
            .RequireAuthorization(AuthExtensions.HasRolePolicy);
        return endpoints;
    }
}
