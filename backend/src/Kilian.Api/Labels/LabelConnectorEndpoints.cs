using Kilian.Api.Auth;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Kilian.Api.Labels;

/// <summary>
/// The endpoints of the label connector (contracts/openapi.yaml, contracts/connector.md): negotiate the relay URL, fetch a job (single use)
/// and report its result. App-only token with the app role <c>LabelConnector</c>; a user token gets 403.
/// </summary>
public static class LabelConnectorEndpoints
{
    /// <summary>Request size limit of the result body.</summary>
    public const int MaxResultBytes = 1024;

    private static readonly string[] FailureReasons = ["printerOffline", "printerPaused", "paperOut", "printerError"];

    public static IEndpointRouteBuilder MapLabelConnector(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/label-connector");

        group.MapGet("/negotiate", Negotiate)
            .WithName("negotiateLabelConnector")
            .WithSummary("Web PubSub client URL for the connector")
            .Produces<ConnectorNegotiation>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .RequireAuthorization(AuthExtensions.LabelConnectorPolicy);

        group.MapGet("/jobs/{id:guid}", FetchJob)
            .WithName("fetchLabelJob")
            .WithSummary("Take a pending job and get its label images (single use)")
            .Produces(StatusCodes.Status200OK, contentType: "application/json")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status410Gone)
            .RequireAuthorization(AuthExtensions.LabelConnectorPolicy);

        group.MapPost("/jobs/{id:guid}/result", ReportResult)
            .WithName("reportLabelJobResult")
            .WithSummary("Report the outcome of a fetched job")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .WithMetadata(new RequestSizeLimitAttribute(MaxResultBytes), new JsonRequestBodyDocumentation(typeof(ConnectorJobResult)))
            .RequireAuthorization(AuthExtensions.LabelConnectorPolicy);

        return endpoints;
    }

    private static async Task<IResult> Negotiate(ILabelRelay relay, CancellationToken cancellationToken) =>
        await relay.ConnectUrlAsync(cancellationToken) is { } url
            ? Results.Ok(new ConnectorNegotiation(url))
            : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);

    private static async Task<IResult> FetchJob(Guid id, HttpContext context, LabelPrintService service, CancellationToken cancellationToken)
    {
        if (await service.FetchAsync(id, cancellationToken) is not { } document)
        {
            return Results.StatusCode(StatusCodes.Status410Gone);
        }

        context.Response.Headers.ContentEncoding = "gzip";
        return Results.Bytes(document, "application/json");
    }

    private static async Task<IResult> ReportResult(Guid id, HttpContext context, LabelPrintService service, CancellationToken cancellationToken)
    {
        if (!context.Request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(context.Request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var outcome = JsonBody.GetString(root, "outcome");
        var reason = JsonBody.GetString(root, "reason");
        var errors = new Dictionary<string, string[]>();
        if (outcome is null)
        {
            errors["outcome"] = ["required"];
        }
        else if (outcome is not ("sent" or "failed"))
        {
            errors["outcome"] = ["invalidValue"];
        }
        else if (outcome == "failed")
        {
            if (reason is null)
            {
                errors["reason"] = ["required"];
            }
            else if (!FailureReasons.Contains(reason))
            {
                errors["reason"] = ["invalidValue"];
            }
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        return await service.ReportAsync(id, outcome == "sent", outcome == "sent" ? null : reason, cancellationToken)
            ? Results.NoContent()
            : Results.Problem(statusCode: StatusCodes.Status409Conflict);
    }
}
