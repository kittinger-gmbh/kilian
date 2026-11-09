using Kilian.Api.Auth;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Kilian.Api.Labels;

/// <summary>
/// <c>POST /api/label-prints</c> (contracts/openapi.yaml, research R8, R9): prints labels for one or more articles as one job and waits
/// for the outcome (at most about 20 s). Permission <c>labels.print</c>; the body is read by hand and limited to 64 KB.
/// </summary>
public static class LabelPrintingEndpoints
{
    /// <summary>Request size limit of the print body (500 items).</summary>
    public const int MaxBodyBytes = 64 * 1024;

    private const string ProblemJson = "application/problem+json";

    public static IEndpointRouteBuilder MapLabelPrinting(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/label-prints", CreateLabelPrint)
            .WithName("createLabelPrint")
            .WithSummary("Print labels for one or more articles as one job and wait for the outcome")
            .Produces<LabelPrintResult>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Produces(StatusCodes.Status413PayloadTooLarge)
            .Produces(StatusCodes.Status415UnsupportedMediaType)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBodyBytes), new JsonRequestBodyDocumentation(typeof(LabelPrintRequest)))
            .RequireAuthorization(Permissions.LabelsPrint);
        return endpoints;
    }

    private static async Task<IResult> CreateLabelPrint(HttpContext context, LabelPrintService service, CancellationToken cancellationToken)
    {
        if (!context.Request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(context.Request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var parsed = LabelPrintInput.Parse(root);
        if (parsed.Error is { } error)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { [error.Field] = [error.Code] });
        }

        var actor = context.User.FindFirst("oid")?.Value ?? string.Empty;
        return await service.PrintAsync(parsed.Value!, actor, cancellationToken);
    }
}
