using System.Globalization;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Fiscal;

/// <summary>The body of <c>POST /api/registers/{id}/fiscal/exports</c> (documentation type; the body is read by hand).</summary>
public sealed record FiscalExportInput(DateOnly From, DateOnly To);

/// <summary>
/// The DEP export endpoints of the Admin (feature 012, T125 variant B; research R9, R26; permission <c>fiscal.manage</c>). The export is made in the fiskaltrust portal: <c>requestFiscalExport</c>
/// answers 409 <c>exportViaPortal</c>, <c>markFiscalExportDone</c> records that it was made (status <c>externalPortal</c>, no content) and resets the quarterly reminder.
/// </summary>
public static class FiscalExportEndpoints
{
    private const string ProblemJson = "application/problem+json";

    public static IEndpointRouteBuilder MapFiscalExports(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/registers/{id:guid}/fiscal/exports", Request)
            .WithName("requestFiscalExport")
            .WithSummary("KILIAN does not create the DEP export: always 409 exportViaPortal (the export is made in the fiskaltrust portal)")
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<FiscalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(FiscalExportInput)))
            .RequireAuthorization(Permissions.FiscalManage);

        endpoints.MapPost("/api/registers/{id:guid}/fiscal/exports/done", MarkDone)
            .WithName("markFiscalExportDone")
            .WithSummary("Record that the DEP export of the register for a period (at most 400 days) was made in the fiskaltrust portal")
            .Produces<FiscalExportResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<FiscalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(FiscalExportInput)))
            .RequireAuthorization(Permissions.FiscalManage);

        return endpoints;
    }

    private static async Task<IResult> Request(Guid id, HttpContext context, KilianDbContext db, CancellationToken cancellationToken)
    {
        var (_, _, problem) = await ReadPeriodAsync(context, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        return await db.Registers.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken)
            ? FiscalRefusal.Of(FiscalRefusal.ExportViaPortal)
            : Preconditions.NotFound();
    }

    private static async Task<IResult> MarkDone(Guid id, HttpContext context, FiscalExportService exports, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var (from, to, problem) = await ReadPeriodAsync(context, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await exports.MarkDoneAsync(id, from!.Value, to!.Value, actor, cancellationToken);
        return outcome.Refusal ?? Results.Created($"/api/registers/{id}/fiscal/exports/{outcome.Export!.Id}", outcome.Export);
    }

    private static async Task<(DateOnly? From, DateOnly? To, IResult? Problem)> ReadPeriodAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return (null, null, JsonBody.UnsupportedMediaType());
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return (null, null, JsonBody.InvalidBody());
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var from = ReadDate(root, "from", errors);
        var to = ReadDate(root, "to", errors);
        foreach (var name in JsonBody.Unknown(root, "from", "to"))
        {
            errors[name] = ["unknownProperty"];
        }

        if (errors.Count == 0 && to < from)
        {
            errors["to"] = ["beforeFrom"];
        }

        return errors.Count > 0 ? (null, null, Results.ValidationProblem(errors)) : (from, to, null);
    }

    private static DateOnly? ReadDate(System.Text.Json.JsonElement root, string name, Dictionary<string, string[]> errors)
    {
        if (JsonBody.GetString(root, name) is not { } text)
        {
            errors[name] = ["required"];
            return null;
        }

        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            errors[name] = ["invalidValue"];
            return null;
        }

        return date;
    }
}
