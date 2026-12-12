using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Labels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Printers;

/// <summary>
/// Printer master data and status (<c>/api/printers</c>; feature 011, US1): routes, OpenAPI metadata and the HTTP answers. The rules and
/// transactions are in <see cref="PrinterService"/>, the read models in <see cref="PrinterQueries"/>.
/// </summary>
public static class PrinterEndpoints
{
    private const string ProblemJson = "application/problem+json";

    /// <summary>The body limit of the certificate upload: the file (at most 16 KB) as base64 inside JSON.</summary>
    private const int CertificateBodyMaxBytes = 32 * 1024;

    public static IEndpointRouteBuilder MapPrinters(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/printers");

        group.MapGet("/", ListPrinters)
            .WithName("listPrinters")
            .WithSummary("All printers by name, with type, default mark and effective status")
            .Produces<PrinterResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.PrintersView);

        // The body is read by hand (see the register endpoints): a typed body parameter would change route matching.
        group.MapPost("/", CreatePrinter)
            .WithName("createPrinter")
            .WithSummary("Add a printer and its device; the first label printer becomes the default")
            .Produces<PrinterDetailsResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(PrinterInput)))
            .RequireAuthorization(Permissions.PrintersManage);

        group.MapGet("/{id:guid}", GetPrinter)
            .WithName("getPrinter")
            .WithSummary("One printer with status and queue; for Admins also setup data, certificate and refused attempts")
            .Produces<PrinterDetailsResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.PrintersView);

        group.MapPut("/{id:guid}", UpdatePrinter)
            .WithName("updatePrinter")
            .WithSummary("Rename a printer (the model cannot change)")
            .Produces<PrinterDetailsResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(PrinterInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.PrintersManage);

        // The body is read by hand; the file is base64 inside JSON, so the limit is 32 KB (the decoded file is at most 16 KB).
        group.MapPut("/{id:guid}/certificate", UploadCertificate)
            .WithName("uploadPrinterCertificate")
            .WithSummary("Set or replace the printer's certificate (\"Zertifikat hochladen\" / \"Zugang erneuern\")")
            .Produces<PrinterDetailsResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithMetadata(new RequestSizeLimitAttribute(CertificateBodyMaxBytes), new JsonRequestBodyDocumentation(typeof(CertificateUpload)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.PrintersManage);

        group.MapGet("/{id:guid}/history", GetPrinterHistory)
            .WithName("getPrinterHistory")
            .WithSummary("All setup history entries of a printer, newest first (name, model, default, certificate)")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.PrintersManage);

        group.MapPut("/{id:guid}/default", SetDefaultPrinter)
            .WithName("setDefaultPrinter")
            .WithSummary("Make this label printer the default; the previous default loses the mark in the same transaction")
            .Produces<PrinterDetailsResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.PrintersManage);

        group.MapDelete("/{id:guid}/certificate", RemoveCertificate)
            .WithName("removePrinterCertificate")
            .WithSummary("Withdraw the printer's access (\"Zugang entziehen\")")
            .Produces<PrinterDetailsResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.PrintersManage);

        group.MapDelete("/{id:guid}", DeletePrinter)
            .WithName("deletePrinter")
            .WithSummary("Delete a printer, remove its certificate from Entra and close its connections")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.PrintersManage);

        // A creation, not a change of the printer: no If-Match, no printers lock (research R6). Users and Admins.
        group.MapPost("/{id:guid}/queue/clear", ClearQueue)
            .WithName("clearPrinterQueue")
            .WithSummary("Remove every KILIAN job from the printer's local queue and wait for the result (at most about 10 s)")
            .Produces<QueueClearResult>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireAuthorization(Permissions.PrintersQueueClear);

        return endpoints;
    }

    private static async Task<IResult> ListPrinters(
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var admin = IsAdmin(context, loggers);
        return Results.Ok(await PrinterQueries.ListAsync(db, presence, admin, cancellationToken));
    }

    private static async Task<IResult> CreatePrinter(
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var outcome = await PrinterService.CreateAsync(ToRequest(context.Request), context.User, db, time, loggers, cancellationToken);
        if (outcome.Refusal is { } refusal)
        {
            return ToResult(refusal);
        }

        if (outcome.Id is not { } id)
        {
            // A duplicate name is a conflict (409); every other code is a validation failure (400).
            return Results.ValidationProblem(outcome.Errors!, statusCode: IsDuplicate(outcome.Errors!) ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest);
        }

        var details = await DetailsAsync(id, context, db, presence, loggers, cancellationToken);
        context.Response.Headers.ETag = details.ETag;
        return Results.Created($"/api/printers/{id:D}", details.Body);
    }

    /// <summary>The printer's history; a printer without entries (inserted behind the API's back) has an empty one, not 404.</summary>
    private static async Task<IResult> GetPrinterHistory(Guid id, KilianDbContext db, CancellationToken cancellationToken)
    {
        var history = await HistoryEndpoints.GetHistory(HistoryEntityType.Printer, id, db, cancellationToken);
        if (history is IStatusCodeHttpResult { StatusCode: StatusCodes.Status404NotFound } && await PrinterQueries.ExistsAsync(db, id, cancellationToken))
        {
            return Results.Ok(Array.Empty<HistoryEntryResponse>());
        }

        return history;
    }

    private static async Task<IResult> ClearQueue(
        Guid id,
        HttpContext context,
        PrinterCommandService commands,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        return await commands.ClearQueueAsync(id, actor.Id, cancellationToken);
    }

    private static async Task<IResult> GetPrinter(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        if (!await PrinterQueries.ExistsAsync(db, id, cancellationToken))
        {
            return Preconditions.NotFound();
        }

        return await DetailsOkAsync(id, context, db, presence, loggers, cancellationToken);
    }

    private static async Task<IResult> UpdatePrinter(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var outcome = await PrinterService.UpdateAsync(id, ToRequest(context.Request), context.User, db, time, loggers, cancellationToken);
        if (outcome.Refusal is { } refusal)
        {
            return ToResult(refusal);
        }

        if (outcome.Errors is { } conflicts)
        {
            // A duplicate name is a conflict (409); every other code is a validation failure (400).
            return Results.ValidationProblem(conflicts, statusCode: IsDuplicate(conflicts) ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest);
        }

        return await DetailsOkAsync(outcome.Id!.Value, context, db, presence, loggers, cancellationToken);
    }

    private static async Task<IResult> UploadCertificate(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        ILabelRelay relay,
        IPrinterCredentialStore credentials,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await PrinterService.UploadCertificateAsync(id, ToRequest(context.Request), context.User, db, presence, relay, credentials, time, loggers, cancellationToken);
        if (outcome.Refusal is { } failure)
        {
            return ToResult(failure);
        }

        if (outcome.Errors is { } errors)
        {
            var status = errors["certificate"].SequenceEqual([PrinterCertificateErrors.InUse]) ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
            return Results.ValidationProblem(errors, statusCode: status);
        }

        return await DetailsOkAsync(id, context, db, presence, loggers, cancellationToken);
    }

    private static async Task<IResult> SetDefaultPrinter(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var outcome = await PrinterService.SetDefaultAsync(id, ToRequest(context.Request), context.User, db, time, loggers, cancellationToken);
        if (outcome.Refusal is { } failure)
        {
            return ToResult(failure);
        }

        return await DetailsOkAsync(id, context, db, presence, loggers, cancellationToken);
    }

    private static async Task<IResult> RemoveCertificate(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        ILabelRelay relay,
        IPrinterCredentialStore credentials,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await PrinterService.RemoveCertificateAsync(id, ToRequest(context.Request), context.User, db, presence, relay, credentials, time, loggers, cancellationToken);
        if (outcome.Refusal is { } failure)
        {
            return ToResult(failure);
        }

        return await DetailsOkAsync(id, context, db, presence, loggers, cancellationToken);
    }

    private static async Task<IResult> DeletePrinter(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        ILabelRelay relay,
        IPrinterCredentialStore credentials,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await PrinterService.DeleteAsync(id, ToRequest(context.Request), db, presence, relay, credentials, loggers, cancellationToken);
        return outcome.Refusal is { } failure ? ToResult(failure) : Results.NoContent();
    }

    /// <summary>The <c>If-Match</c> header and the body of the request, handed to the service without the request itself.</summary>
    private static PrinterRequest ToRequest(HttpRequest request) =>
        new(request.Headers.IfMatch.ToString(), request.HasJsonContentType(), cancellationToken => JsonBody.ReadObjectAsync(request, cancellationToken));

    private static IResult ToResult(PrinterRefusal refusal) =>
        refusal.Domain is { } domain
            ? domain.ToResult()
            : refusal.Problem switch
            {
                PrinterProblem.PreconditionRequired => Results.Problem(statusCode: StatusCodes.Status428PreconditionRequired),
                PrinterProblem.UnsupportedMediaType => JsonBody.UnsupportedMediaType(),
                PrinterProblem.InvalidBody => JsonBody.InvalidBody(),
                PrinterProblem.DefaultPrinter => Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    detail: "Der Standarddrucker kann nicht gelöscht werden, solange es andere Etikettendrucker gibt.",
                    extensions: new Dictionary<string, object?> { ["code"] = "defaultPrinter" }),
                _ => Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    detail: "Microsoft Entra ist derzeit nicht erreichbar. Es wurde nichts geändert.",
                    extensions: new Dictionary<string, object?> { ["code"] = "identityProviderUnavailable" }),
            };

    private static bool IsDuplicate(Dictionary<string, string[]> errors) =>
        errors.Keys.SequenceEqual(["name"]) && errors["name"].SequenceEqual(["duplicate"]);

    private static async Task<IResult> DetailsOkAsync(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var details = await DetailsAsync(id, context, db, presence, loggers, cancellationToken);
        context.Response.Headers.ETag = details.ETag;
        return Results.Ok(details.Body);
    }

    private static Task<(PrinterDetailsResponse Body, string ETag)> DetailsAsync(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var options = context.RequestServices.GetRequiredService<IOptions<PrintersOptions>>().Value;
        var baseUrl = $"{context.Request.Scheme}://{context.Request.Host}";
        return PrinterQueries.DetailsAsync(id, db, presence, options, baseUrl, IsAdmin(context, loggers), cancellationToken);
    }

    private static bool IsAdmin(HttpContext context, ILoggerFactory loggers) =>
        CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.PrintersManage);
}
