using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Labels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Printers;

/// <summary>
/// Printer master data and status (<c>/api/printers</c>; feature 011, US1; research R3, R5, R8). Every write runs in
/// <see cref="Microsoft.EntityFrameworkCore.DbContext.Database"/>'s execution strategy with one transaction that first takes the
/// <c>printers</c> application lock (<see cref="RowLocks.LockPrintersAsync"/>). A status report never changes the printer row, so it never
/// changes the ETag (<see cref="PrinterState"/>).
/// </summary>
public static class PrinterEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LoggerName = "Kilian.Api.Printers";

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
        var printers = await db.Printers.AsNoTracking().OrderBy(p => p.Name).ToListAsync(cancellationToken);
        var states = await db.PrinterStates.AsNoTracking().ToDictionaryAsync(s => s.PrinterId, cancellationToken);
        var items = new List<PrinterResponse>(printers.Count);
        foreach (var printer in printers)
        {
            var connected = await presence.IsConnectedAsync(printer.Id, cancellationToken);
            items.Add(ToListItem(printer, states.GetValueOrDefault(printer.Id), connected, admin));
        }

        return Results.Ok(items);
    }

    private static async Task<IResult> CreatePrinter(
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var input = PrinterInput.From(root);
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var name = input.TrimmedName!;
        var model = input.ParsedModel!.Value;
        var logger = loggers.CreateLogger(LoggerName);
        var labelModels = Enum.GetValues<PrinterModel>().Where(m => PrinterModels.TypeOf(m) == PrinterType.Label).ToArray();

        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.LockPrintersAsync(cancellationToken);

            if (await db.Printers.AnyAsync(p => p.Name == name, cancellationToken))
            {
                return new WriteOutcome(null, Duplicate(), null);
            }

            var printer = new Printer
            {
                Name = name,
                Model = model,

                // The first label printer becomes the default (FR-013); a new printer never has a certificate yet.
                IsDefault = !await db.Printers.AnyAsync(p => labelModels.Contains(p.Model), cancellationToken),
            };
            db.Printers.Add(printer);
            db.PrinterStates.Add(new PrinterState { PrinterId = printer.Id });
            var snapshot = new PrinterSnapshot(name, model.ToString(), printer.IsDefault);
            db.HistoryEntries.Add(NewEntry(context, loggers, time, printer.Id, HistoryEvent.Created, PrinterHistory.Created(snapshot)));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                return new WriteOutcome(null, Duplicate(), null);
            }

            return new WriteOutcome(printer.Id, null, null);
        });

        if (outcome.Id is not { } id)
        {
            logger.LogInformation("Printer {Event} refused, {Code}", HistoryEvent.Created, "duplicate");
            return Results.ValidationProblem(outcome.Errors!, statusCode: StatusCodes.Status409Conflict);
        }

        logger.LogInformation("Printer {PrinterId} {Event}", id, HistoryEvent.Created);
        var details = await DetailsAsync(id, context, db, presence, loggers, cancellationToken);
        context.Response.Headers.ETag = details.ETag;
        return Results.Created($"/api/printers/{id:D}", details.Body);
    }

    /// <summary>The printer's history; a printer without entries (inserted behind the API's back) has an empty one, not 404.</summary>
    private static async Task<IResult> GetPrinterHistory(Guid id, KilianDbContext db, CancellationToken cancellationToken)
    {
        var history = await HistoryEndpoints.GetHistory(HistoryEntityType.Printer, id, db, cancellationToken);
        if (history is IStatusCodeHttpResult { StatusCode: StatusCodes.Status404NotFound } && await db.Printers.AsNoTracking().AnyAsync(p => p.Id == id, cancellationToken))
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
        if (!await db.Printers.AsNoTracking().AnyAsync(p => p.Id == id, cancellationToken))
        {
            return Preconditions.NotFound();
        }

        var details = await DetailsAsync(id, context, db, presence, loggers, cancellationToken);
        context.Response.Headers.ETag = details.ETag;
        return Results.Ok(details.Body);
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
        var logger = loggers.CreateLogger(LoggerName);
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.LockPrintersAsync(cancellationToken);

            var printer = await db.Printers.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

            // Order (research R4): existence, If-Match presence, If-Match value, then the body.
            if (Preconditions.Check(context.Request, printer?.RowVersion) is { } refusal)
            {
                return new WriteOutcome(null, null, refusal);
            }

            var request = context.Request;
            if (!request.HasJsonContentType())
            {
                return new WriteOutcome(null, null, JsonBody.UnsupportedMediaType());
            }

            if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
            {
                return new WriteOutcome(null, null, JsonBody.InvalidBody());
            }

            var input = PrinterInput.From(root);
            var errors = input.Validate().ToDictionary(e => e.Key, e => e.Value);

            // The model is fixed: a missing (already reported by Validate) or different value is refused before the rename is considered.
            if (JsonBody.GetString(root, "model") is { } sentModel && sentModel != printer!.Model.ToString())
            {
                errors["model"] = ["notChangeable"];
            }

            var name = input.TrimmedName;
            if (errors.Count == 0 && name != printer!.Name && await db.Printers.AnyAsync(p => p.Id != id && p.Name == name, cancellationToken))
            {
                return new WriteOutcome(null, Duplicate(), null);
            }

            if (errors.Count > 0)
            {
                return new WriteOutcome(null, errors, null);
            }

            var before = new PrinterSnapshot(printer!.Name, printer.Model.ToString(), printer.IsDefault);
            var changes = PrinterHistory.Changed(before, before with { Name = name! });
            if (changes.Count == 0)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return new WriteOutcome(id, null, null);
            }

            printer.Name = name!;
            db.HistoryEntries.Add(NewEntry(context, loggers, time, id, HistoryEvent.Changed, changes));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return new WriteOutcome(null, null, await Gone(db, id, cancellationToken));
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                return new WriteOutcome(null, Duplicate(), null);
            }

            logger.LogInformation("Printer {PrinterId} {Event}", id, HistoryEvent.Changed);
            return new WriteOutcome(id, null, null);
        });

        if (outcome.Refusal is { } refusal)
        {
            return refusal;
        }

        if (outcome.Errors is { } conflicts)
        {
            // A duplicate name is a conflict (409); every other code is a validation failure (400).
            var status = conflicts.Keys.SequenceEqual(["name"]) && conflicts["name"].SequenceEqual(["duplicate"])
                ? StatusCodes.Status409Conflict
                : StatusCodes.Status400BadRequest;
            logger.LogInformation("Printer {PrinterId} {Event} refused, {Code}", id, HistoryEvent.Changed, string.Join(",", conflicts.Select(e => $"{e.Key}:{e.Value[0]}")));
            return Results.ValidationProblem(conflicts, statusCode: status);
        }

        var details = await DetailsAsync(outcome.Id!.Value, context, db, presence, loggers, cancellationToken);
        context.Response.Headers.ETag = details.ETag;
        return Results.Ok(details.Body);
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
        var logger = loggers.CreateLogger(LoggerName);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.LockPrintersAsync(cancellationToken);

            var printer = await db.Printers.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

            // Order (research R4): existence, If-Match presence, If-Match value, then the body.
            if (Preconditions.Check(context.Request, printer?.RowVersion) is { } refusal)
            {
                return new WriteOutcome(null, null, refusal);
            }

            var request = context.Request;
            if (!request.HasJsonContentType())
            {
                return new WriteOutcome(null, null, JsonBody.UnsupportedMediaType());
            }

            if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
            {
                return new WriteOutcome(null, null, JsonBody.InvalidBody());
            }

            if (JsonBody.GetString(root, "certificate") is not { Length: > 0 } encoded)
            {
                return new WriteOutcome(null, CertificateError("required"), null);
            }

            var file = new byte[encoded.Length];
            if (!Convert.TryFromBase64String(encoded, file, out var length))
            {
                return new WriteOutcome(null, CertificateError(PrinterCertificateErrors.Invalid), null);
            }

            var now = time.GetUtcNow();
            var parsed = PrinterCertificate.Parse(file.AsSpan(0, length).ToArray(), id, now);
            if (!parsed.Ok)
            {
                return new WriteOutcome(null, CertificateError(parsed.Error!), null);
            }

            if (await db.Printers.AnyAsync(p => p.Id != id && p.CertificateThumbprint == parsed.Thumbprint, cancellationToken))
            {
                return new WriteOutcome(null, CertificateError(PrinterCertificateErrors.InUse), null);
            }

            var changes = PrinterHistory.CertificateChanged(printer!.CertificateNotAfter, parsed.NotAfter);
            printer.CertificateDer = parsed.Der;
            printer.CertificateThumbprint = parsed.Thumbprint;
            printer.CertificateNotAfter = parsed.NotAfter;
            printer.CertificateUploadedAt = now;

            // The old installation's report no longer counts (data-model.md): reset the state with the certificate.
            var state = await db.PrinterStates.FirstOrDefaultAsync(s => s.PrinterId == id, cancellationToken);
            if (state is null)
            {
                db.PrinterStates.Add(new PrinterState { PrinterId = id });
            }
            else
            {
                state.Status = null;
                state.Message = null;
                state.ReportedAt = null;
                state.Queue = "[]";
                state.QueueMore = 0;
            }

            db.HistoryEntries.Add(NewEntry(context, loggers, time, id, HistoryEvent.Changed, changes));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return new WriteOutcome(null, null, await Gone(db, id, cancellationToken));
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                return new WriteOutcome(null, CertificateError(PrinterCertificateErrors.InUse), null);
            }

            if (await SyncCredentialsAsync(db, credentials, logger, cancellationToken) is { } unavailable)
            {
                return new WriteOutcome(null, null, unavailable);
            }

            await transaction.CommitAsync(cancellationToken);
            return new WriteOutcome(id, null, null);
        });

        if (outcome.Refusal is { } failure)
        {
            return failure;
        }

        if (outcome.Errors is { } errors)
        {
            var status = errors["certificate"].SequenceEqual([PrinterCertificateErrors.InUse]) ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
            logger.LogInformation("Printer {PrinterId} certificateUploaded refused, {Code}", id, errors["certificate"][0]);
            return Results.ValidationProblem(errors, statusCode: status);
        }

        // After the commit: cut off the old installation at once (research R5). A failure here must not undo the stored certificate.
        await CutOffAsync(id, relay, presence, logger, cancellationToken);
        logger.LogInformation("PrinterChanged {PrinterId} certificateUploaded", id);
        var details = await DetailsAsync(id, context, db, presence, loggers, cancellationToken);
        context.Response.Headers.ETag = details.ETag;
        return Results.Ok(details.Body);
    }

    /// <summary>
    /// Desired state (research R3): the complete <c>keyCredentials</c> list from ALL printers, written inside the transaction before the commit.
    /// Returns the 503 refusal when the identity provider refuses, so the caller rolls back.
    /// </summary>
    private static async Task<IResult?> SyncCredentialsAsync(KilianDbContext db, IPrinterCredentialStore credentials, ILogger logger, CancellationToken cancellationToken)
    {
        var desired = PrinterKeyCredentials.Build(
            (await db.Printers.AsNoTracking().Where(p => p.CertificateDer != null).ToListAsync(cancellationToken))
            .Select(p => (p.Id, p.CertificateDer!, NotBeforeOf(p.CertificateDer!), p.CertificateNotAfter!.Value, p.CertificateThumbprint!)));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await credentials.ReplaceAllAsync(desired, cancellationToken);
        }
        catch (PrinterCredentialStoreException exception)
        {
            logger.LogWarning(exception, "PrinterCertificateSync {Count} {DurationMs} {Outcome}", desired.Count, stopwatch.ElapsedMilliseconds, "failed");
            return IdentityProviderUnavailable();
        }

        logger.LogInformation("PrinterCertificateSync {Count} {DurationMs} {Outcome}", desired.Count, stopwatch.ElapsedMilliseconds, "ok");
        return null;
    }

    /// <summary>After a commit: closes the printer's Web PubSub connections and drops its cached presence. A failure must not undo the commit.</summary>
    private static async Task CutOffAsync(Guid id, ILabelRelay relay, PrinterPresence presence, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            await relay.CloseConnectionsAsync(id, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Printer {PrinterId} connections could not be closed", id);
        }

        presence.Invalidate(id);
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
        var logger = loggers.CreateLogger(LoggerName);
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.LockPrintersAsync(cancellationToken);

            var printer = await db.Printers.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (Preconditions.Check(context.Request, printer?.RowVersion) is { } refusal)
            {
                return new WriteOutcome(null, null, refusal);
            }

            if (printer!.IsDefault)
            {
                // Idempotent: nothing happens, no history entry, same ETag.
                return new WriteOutcome(id, null, null);
            }

            var previous = await db.Printers.FirstOrDefaultAsync(p => p.IsDefault && p.Id != id, cancellationToken);
            try
            {
                if (previous is not null)
                {
                    // Cleared first and saved on its own: the filtered unique index allows only one default row at any statement.
                    var before = new PrinterSnapshot(previous.Name, previous.Model.ToString(), true);
                    previous.IsDefault = false;
                    db.HistoryEntries.Add(NewEntry(context, loggers, time, previous.Id, HistoryEvent.Changed, PrinterHistory.Changed(before, before with { IsDefault = false })));
                    await db.SaveChangesAsync(cancellationToken);
                }

                var old = new PrinterSnapshot(printer.Name, printer.Model.ToString(), false);
                printer.IsDefault = true;
                db.HistoryEntries.Add(NewEntry(context, loggers, time, id, HistoryEvent.Changed, PrinterHistory.Changed(old, old with { IsDefault = true })));
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return new WriteOutcome(null, null, await Gone(db, id, cancellationToken));
            }

            logger.LogInformation("Printer {PrinterId} {Event} isDefault", id, HistoryEvent.Changed);
            return new WriteOutcome(id, null, null);
        });

        if (outcome.Refusal is { } failure)
        {
            return failure;
        }

        var details = await DetailsAsync(id, context, db, presence, loggers, cancellationToken);
        context.Response.Headers.ETag = details.ETag;
        return Results.Ok(details.Body);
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
        var logger = loggers.CreateLogger(LoggerName);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.LockPrintersAsync(cancellationToken);

            var printer = await db.Printers.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (Preconditions.Check(context.Request, printer?.RowVersion) is { } refusal)
            {
                return new WriteOutcome(null, null, refusal);
            }

            if (printer!.CertificateDer is null)
            {
                // Idempotent: already withdrawn, nothing is written.
                return new WriteOutcome(id, null, null);
            }

            var changes = PrinterHistory.CertificateChanged(printer.CertificateNotAfter, null);
            printer.CertificateDer = null;
            printer.CertificateThumbprint = null;
            printer.CertificateNotAfter = null;
            printer.CertificateUploadedAt = null;

            var state = await db.PrinterStates.FirstOrDefaultAsync(s => s.PrinterId == id, cancellationToken);
            if (state is null)
            {
                db.PrinterStates.Add(new PrinterState { PrinterId = id });
            }
            else
            {
                state.Status = null;
                state.Message = null;
                state.ReportedAt = null;
                state.Queue = "[]";
                state.QueueMore = 0;
            }

            db.HistoryEntries.Add(NewEntry(context, loggers, time, id, HistoryEvent.Changed, changes));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return new WriteOutcome(null, null, await Gone(db, id, cancellationToken));
            }

            if (await SyncCredentialsAsync(db, credentials, logger, cancellationToken) is { } unavailable)
            {
                return new WriteOutcome(null, null, unavailable);
            }

            await transaction.CommitAsync(cancellationToken);
            return new WriteOutcome(id, null, null);
        });

        if (outcome.Refusal is { } failure)
        {
            return failure;
        }

        await CutOffAsync(id, relay, presence, logger, cancellationToken);
        logger.LogInformation("PrinterChanged {PrinterId} certificateRemoved", id);
        var details = await DetailsAsync(id, context, db, presence, loggers, cancellationToken);
        context.Response.Headers.ETag = details.ETag;
        return Results.Ok(details.Body);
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
        var logger = loggers.CreateLogger(LoggerName);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var labelModels = Enum.GetValues<PrinterModel>().Where(m => PrinterModels.TypeOf(m) == PrinterType.Label).ToArray();
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.LockPrintersAsync(cancellationToken);

            var printer = await db.Printers.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (Preconditions.Check(context.Request, printer?.RowVersion) is { } refusal)
            {
                return new WriteOutcome(null, null, refusal);
            }

            // The default is deleted only when it is the last label printer (FR-014, data-model.md).
            if (printer!.IsDefault && await db.Printers.AnyAsync(p => p.Id != id && labelModels.Contains(p.Model), cancellationToken))
            {
                return new WriteOutcome(null, null, DefaultPrinterRefusal());
            }

            var hadCertificate = printer.CertificateDer is not null;
            db.Printers.Remove(printer);

            // The state row goes with the printer (cascade); the history entries are deleted with it (FR-005a).
            await db.HistoryEntries
                .Where(e => e.EntityType == HistoryEntityType.Printer && e.EntityId == id)
                .ExecuteDeleteAsync(cancellationToken);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return new WriteOutcome(null, null, await Gone(db, id, cancellationToken));
            }

            if (hadCertificate && await SyncCredentialsAsync(db, credentials, logger, cancellationToken) is { } unavailable)
            {
                return new WriteOutcome(null, null, unavailable);
            }

            await transaction.CommitAsync(cancellationToken);
            return new WriteOutcome(id, null, null);
        });

        if (outcome.Refusal is { } failure)
        {
            if (failure is IStatusCodeHttpResult { StatusCode: StatusCodes.Status409Conflict })
            {
                logger.LogInformation("Printer {PrinterId} deleted refused, {Code}", id, "defaultPrinter");
            }

            return failure;
        }

        // A pending job of this printer is not moved: it expires as notReached (research R7).
        await CutOffAsync(id, relay, presence, logger, cancellationToken);
        logger.LogInformation("PrinterChanged {PrinterId} deleted", id);
        return Results.NoContent();
    }

    private static IResult DefaultPrinterRefusal() =>
        Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            detail: "Der Standarddrucker kann nicht gelöscht werden, solange es andere Etikettendrucker gibt.",
            extensions: new Dictionary<string, object?> { ["code"] = "defaultPrinter" });

    /// <summary>The start of validity of a stored certificate (Graph's <c>startDateTime</c>); only the public DER is read.</summary>
    private static DateTimeOffset NotBeforeOf(byte[] der)
    {
        using var certificate = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificate(der);
        return new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero);
    }

    private static Dictionary<string, string[]> CertificateError(string code) => new() { ["certificate"] = [code] };

    private static IResult IdentityProviderUnavailable() =>
        Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            detail: "Microsoft Entra ist derzeit nicht erreichbar. Es wurde nichts geändert.",
            extensions: new Dictionary<string, object?> { ["code"] = "identityProviderUnavailable" });

    /// <summary>The 409 field error of a duplicate name (ignoring case, the collation of the column).</summary>
    private static Dictionary<string, string[]> Duplicate() => new() { ["name"] = ["duplicate"] };

    /// <summary>The details with their ETag; reads after the transaction, so the rowversion is the committed one.</summary>
    private static async Task<(PrinterDetailsResponse Body, string ETag)> DetailsAsync(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        PrinterPresence presence,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var printer = await db.Printers.AsNoTracking().SingleAsync(p => p.Id == id, cancellationToken);
        var state = await db.PrinterStates.AsNoTracking().SingleOrDefaultAsync(s => s.PrinterId == id, cancellationToken);
        var connected = await presence.IsConnectedAsync(id, cancellationToken);
        var admin = IsAdmin(context, loggers);
        var view = PrinterView.Of(printer, state, connected);
        var options = context.RequestServices.GetRequiredService<IOptions<PrintersOptions>>().Value;

        var body = new PrinterDetailsResponse(
            printer.Id,
            printer.Name,
            printer.Model.ToString(),
            PrinterResponseValues.Label,
            printer.IsDefault,
            view.Status,
            view.Message,
            view.ReportedAt,
            view.Available,
            admin ? printer.CertificateNotAfter : null,
            connected && state is not null ? PrinterQueueJson.Read(state.Queue) : Array.Empty<PrinterQueueEntry>(),
            connected && state is not null ? state.QueueMore : 0,
            admin ? PrinterSetupOf(printer, options, context) : null,
            admin ? CertificateOf(printer) : null,
            admin ? state?.RefusedAttemptAt : null);
        return (body, ETags.Format(printer.RowVersion));
    }

    private static PrinterResponse ToListItem(Printer printer, PrinterState? state, bool connected, bool admin)
    {
        var view = PrinterView.Of(printer, state, connected);
        return new PrinterResponse(
            printer.Id,
            printer.Name,
            printer.Model.ToString(),
            PrinterResponseValues.Label,
            printer.IsDefault,
            view.Status,
            view.Message,
            view.ReportedAt,
            view.Available,
            admin ? printer.CertificateNotAfter : null);
    }

    /// <summary>The install command of a printer (contracts/openapi.yaml, <c>PrinterSetup</c>); the queue name stays a placeholder.</summary>
    private static PrinterSetup PrinterSetupOf(Printer printer, PrintersOptions options, HttpContext context)
    {
        var baseUrl = string.IsNullOrWhiteSpace(options.PublicBaseUrl)
            ? $"{context.Request.Scheme}://{context.Request.Host}"
            : options.PublicBaseUrl.Trim().TrimEnd('/');
        var tenant = options.TenantId ?? string.Empty;
        var kilianClient = options.KilianClientId ?? string.Empty;
        var connectorClient = options.ConnectorClientId ?? string.Empty;
        var command = ".\\install.ps1"
            + $" -PrinterId {printer.Id:D}"
            + $" -KilianBaseUrl {baseUrl}"
            + $" -TenantId {tenant}"
            + $" -KilianClientId {kilianClient}"
            + $" -ConnectorClientId {connectorClient}"
            + " -PrinterName \"<Druckerwarteschlange>\"";
        return new PrinterSetup(
            printer.Id,
            tenant,
            connectorClient,
            kilianClient.Length == 0 ? string.Empty : $"api://{kilianClient}/.default",
            baseUrl,
            command);
    }

    private static PrinterCertificateResponse? CertificateOf(Printer printer) =>
        printer.CertificateThumbprint is { } thumbprint && printer.CertificateNotAfter is { } notAfter && printer.CertificateUploadedAt is { } uploadedAt
            ? new PrinterCertificateResponse(thumbprint, notAfter, uploadedAt)
            : null;

    private static bool IsAdmin(HttpContext context, ILoggerFactory loggers) =>
        CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.PrintersManage);

    private static async Task<IResult> Gone(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.Printers.AsNoTracking().AnyAsync(p => p.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();

    private static HistoryEntry NewEntry(
        HttpContext context,
        ILoggerFactory loggers,
        TimeProvider time,
        Guid id,
        HistoryEvent historyEvent,
        IReadOnlyList<HistoryChange> changes)
    {
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        return new HistoryEntry
        {
            EntityType = HistoryEntityType.Printer,
            EntityId = id,
            Event = historyEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        };
    }

    /// <summary>What the list and details show for a printer's status, computed on every read (data-model.md, effective status).</summary>
    private sealed record PrinterView(string Status, string? Message, DateTimeOffset? ReportedAt, bool Available)
    {
        public static PrinterView Of(Printer printer, PrinterState? state, bool connected)
        {
            // Without a first report the printer is connected but "not connected" for the status (data-model.md).
            var reported = state?.ReportedAt is null ? null : state.Status;
            var effective = PrinterStatus.Effective(printer.CertificateDer is not null, connected, reported);
            var shown = effective is not EffectivePrinterStatus.NotSetUp and not EffectivePrinterStatus.NotConnected;
            return new PrinterView(
                PrinterResponseValues.StatusName(effective),
                effective == EffectivePrinterStatus.Error ? state?.Message : null,
                shown ? state?.ReportedAt : null,
                PrinterStatus.IsAvailable(effective));
        }
    }

    private sealed record WriteOutcome(Guid? Id, Dictionary<string, string[]>? Errors, IResult? Refusal);
}
