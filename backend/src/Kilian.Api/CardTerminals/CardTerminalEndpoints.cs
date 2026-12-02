using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Pos;
using Kilian.Api.SumUp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kilian.Api.CardTerminals;

/// <summary>
/// Card terminal administration (<c>/api/card-terminals</c>; feature 013, US3; research R3, R8, R9, R12). Each write first reads the row
/// with its <c>rowversion</c> (the <c>If-Match</c> check, <see cref="Preconditions"/>), calls SumUp or Key Vault outside any transaction,
/// and then saves once. The PIN leaves the server only in the two PIN endpoints (<c>Cache-Control: no-store</c>); no history entry or log
/// line holds it.
/// </summary>
public static class CardTerminalEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LoggerName = "Kilian.Api.CardTerminals";
    private const string NoStore = "no-store";

    /// <summary>The statuses of a card payment that keeps its terminal busy (R9).</summary>
    private static readonly CardPaymentStatus[] ActivePaymentStatuses =
        [CardPaymentStatus.Starting, CardPaymentStatus.Running, CardPaymentStatus.TimingOut, CardPaymentStatus.Unclear];

    public static IEndpointRouteBuilder MapCardTerminals(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/card-terminals");

        group.MapGet("/", ListTerminals)
            .WithName("listCardTerminals")
            .WithSummary("All card terminals by name with effective status and assigned registers")
            .Produces<CardTerminalResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.CardTerminalsManage);

        // The body is read by hand (see the printer endpoints): a typed body parameter would change route matching.
        group.MapPost("/", AddTerminal)
            .WithName("addCardTerminal")
            .WithSummary("Pair a SumUp Solo with its pairing code and try the menu lock once")
            .Produces<CardTerminalDetailsResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<CardTerminalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(CardTerminalInput)))
            .RequireAuthorization(Permissions.CardTerminalsManage);

        group.MapGet("/{id:guid}", GetTerminal)
            .WithName("getCardTerminal")
            .WithSummary("One terminal with status, menu lock and assigned registers; never the PIN")
            .Produces<CardTerminalDetailsResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.CardTerminalsManage);

        group.MapPut("/{id:guid}", RenameTerminal)
            .WithName("renameCardTerminal")
            .WithSummary("Rename (also at SumUp)")
            .Produces<CardTerminalDetailsResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<CardTerminalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(NameInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CardTerminalsManage);

        group.MapDelete("/{id:guid}", RemoveTerminal)
            .WithName("removeCardTerminal")
            .WithSummary("Unpair at SumUp, delete the PIN secret and the terminal")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<CardTerminalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CardTerminalsManage);

        group.MapPut("/{id:guid}/active", SetTerminalActive)
            .WithName("setCardTerminalActive")
            .WithSummary("Deactivate or reactivate")
            .Produces<CardTerminalDetailsResponse>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<CardTerminalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ActiveInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CardTerminalsManage);

        group.MapPost("/{id:guid}/menu-lock", RetryMenuLock)
            .WithName("activateMenuLock")
            .WithSummary("Try turning on the menu lock (\"Menüsperre erneut versuchen\" / \"Menüsperre aktivieren\")")
            .Produces<CardTerminalDetailsResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CardTerminalsManage);

        group.MapGet("/{id:guid}/pin", RevealPin)
            .WithName("revealCardTerminalPin")
            .WithSummary("Read the menu PIN (\"PIN anzeigen\"); recorded in the history")
            .Produces<CardTerminalPinResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<CardTerminalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .RequireAuthorization(Permissions.CardTerminalsPinView);

        group.MapPost("/{id:guid}/pin", RenewPin)
            .WithName("renewCardTerminalPin")
            .WithSummary("Generate a new PIN and set it on the terminal (\"PIN neu erzeugen\")")
            .Produces<CardTerminalPinResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<CardTerminalRefusalBody>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.CardTerminalsPinView)
            .RequireAuthorization(Permissions.CardTerminalsManage);

        group.MapGet("/{id:guid}/history", GetTerminalHistory)
            .WithName("getCardTerminalHistory")
            .WithSummary("All history entries of a terminal, newest first")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.CardTerminalsManage);

        return endpoints;
    }

    private static async Task<IResult> ListTerminals(
        KilianDbContext db,
        CardTerminalStatusService statuses,
        bool? includeInactive,
        string? search,
        CancellationToken cancellationToken)
    {
        var query = db.CardTerminals.AsNoTracking().AsQueryable();
        if (includeInactive is not true)
        {
            query = query.Where(t => t.IsActive);
        }

        var needle = search?.Trim();
        if (!string.IsNullOrEmpty(needle))
        {
            query = query.Where(t => t.Name.Contains(needle));
        }

        var terminals = await query.OrderBy(t => t.Name).ToListAsync(cancellationToken);
        var status = await statuses.StatusesAsync(terminals, cancellationToken);
        var assigned = await AssignedRegistersAsync(db, cancellationToken);
        var items = terminals.Select(t => CardTerminalResponses.Item(t, status[t.Id], assigned.GetValueOrDefault(t.Id) ?? [])).ToList();
        return Results.Ok(items);
    }

    private static async Task<IResult> AddTerminal(
        HttpContext context,
        KilianDbContext db,
        ISumUpClient sumUp,
        MenuLockService locks,
        CardTerminalStatusService statuses,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var request = context.Request;
        if (!request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var input = CardTerminalInput.From(root);
        var errors = input.ValidateNew().ToDictionary(e => e.Key, e => e.Value);
        var name = input.TrimmedName;
        if (errors.Count == 0 && await NameTakenAsync(db, null, name!, cancellationToken))
        {
            errors["name"] = ["duplicate"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var paired = await sumUp.PairReaderAsync(input.NormalizedPairingCode!, name!, cancellationToken);
        if (!paired.IsSuccess)
        {
            logger.LogInformation("CardTerminalChanged {Action} refused, {Code}", "Created", paired.Failure!.Code);
            return CardTerminalRefusal.Of(paired.Failure.Code);
        }

        var reader = paired.Value!;
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var terminal = new CardTerminal
        {
            Name = name!,
            ReaderId = reader.Id,
            DeviceIdentifier = reader.DeviceIdentifier,
            DeviceModel = reader.DeviceModel ?? "solo",
            IsActive = true,
        };
        db.CardTerminals.Add(terminal);
        db.HistoryEntries.Add(NewEntry(actor, time, terminal.Id, HistoryEvent.Created, CardTerminalHistory.Created(name!)));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            // A parallel pairing took the name: undo the pairing at SumUp and refuse as a duplicate.
            db.ChangeTracker.Clear();
            await sumUp.DeleteReaderAsync(reader.Id, cancellationToken);
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["duplicate"] }, statusCode: StatusCodes.Status400BadRequest);
        }

        logger.LogInformation("CardTerminalChanged {TerminalId} {Action} {UserOid}", terminal.Id, "Created", actor.Id);
        await RunLockAsync(db, locks, statuses, time, actor, terminal, logger, cancellationToken);

        var body = await DetailsAsync(terminal.Id, db, statuses, cancellationToken);
        context.Response.Headers.ETag = body!.Etag;
        return Results.Created($"/api/card-terminals/{terminal.Id:D}", body);
    }

    private static async Task<IResult> GetTerminal(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        CardTerminalStatusService statuses,
        CancellationToken cancellationToken) =>
        await OkDetailsAsync(context, id, db, statuses, cancellationToken);

    private static async Task<IResult> RenameTerminal(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ISumUpClient sumUp,
        CardTerminalStatusService statuses,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var terminal = await db.CardTerminals.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

        // Order (research R4): existence, If-Match presence, If-Match value, then the body.
        if (Preconditions.Check(context.Request, terminal?.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (!context.Request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(context.Request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        var input = CardTerminalInput.From(root);
        var errors = input.ValidateRename().ToDictionary(e => e.Key, e => e.Value);
        var name = input.TrimmedName;
        if (errors.Count == 0 && !string.Equals(name, terminal!.Name, StringComparison.Ordinal) && await NameTakenAsync(db, id, name!, cancellationToken))
        {
            errors["name"] = ["duplicate"];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        if (string.Equals(name, terminal!.Name, StringComparison.Ordinal))
        {
            return await OkDetailsAsync(context, id, db, statuses, cancellationToken);
        }

        // SumUp first: the name at the device changes before KILIAN saves it.
        var renamed = await sumUp.RenameReaderAsync(terminal.ReaderId, name!, cancellationToken);
        if (!renamed.IsSuccess)
        {
            logger.LogInformation("CardTerminalChanged {TerminalId} {Action} refused, {Code}", id, "Changed", renamed.Failure!.Code);
            return CardTerminalRefusal.Of(renamed.Failure.Code);
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var before = terminal.Name;
        terminal.Name = name!;
        db.HistoryEntries.Add(NewEntry(actor, time, id, HistoryEvent.Changed, CardTerminalHistory.Renamed(before, name!)));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await GoneAsync(db, id, cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            await sumUp.RenameReaderAsync(terminal.ReaderId, before, cancellationToken);
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["duplicate"] }, statusCode: StatusCodes.Status400BadRequest);
        }

        logger.LogInformation("CardTerminalChanged {TerminalId} {Action} {UserOid}", id, "Changed", actor.Id);
        return await OkDetailsAsync(context, id, db, statuses, cancellationToken);
    }

    private static async Task<IResult> RemoveTerminal(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ISumUpClient sumUp,
        IPinStore pins,
        CardTerminalStatusService statuses,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var terminal = await db.CardTerminals.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (Preconditions.Check(context.Request, terminal?.RowVersion) is { } refusal)
        {
            return refusal;
        }

        // A running payment is named first: it is the more urgent reason, and its terminal is assigned to a register anyway.
        if (await db.CardPayments.AnyAsync(p => p.TerminalId == id && ActivePaymentStatuses.Contains(p.Status), cancellationToken))
        {
            return CardTerminalRefusal.Of(CardTerminalRefusal.CardPaymentRunning);
        }

        var registers = await db.Registers.AsNoTracking().Where(r => r.CardTerminalId == id).OrderBy(r => r.Name).Select(r => r.Name)
            .ToListAsync(cancellationToken);
        if (registers.Count > 0)
        {
            logger.LogInformation("CardTerminalChanged {TerminalId} {Action} refused, {Code}", id, "Deleted", CardTerminalRefusal.TerminalAssigned);
            return CardTerminalRefusal.Assigned(registers);
        }

        // SumUp first; a reader SumUp no longer knows (404) counts as removed.
        var unpair = await sumUp.DeleteReaderAsync(terminal!.ReaderId, cancellationToken);
        if (!unpair.IsSuccess && !unpair.Failure!.Unpaired)
        {
            logger.LogInformation("CardTerminalChanged {TerminalId} {Action} refused, {Code}", id, "Deleted", unpair.Failure.Code);
            return CardTerminalRefusal.Of(unpair.Failure.Code);
        }

        await pins.DeleteAsync(id, cancellationToken);
        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.HistoryEntries.Add(NewEntry(actor, time, id, HistoryEvent.Deleted, CardTerminalHistory.Deleted(terminal.Name)));
        db.CardTerminals.Remove(terminal);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await GoneAsync(db, id, cancellationToken);
        }

        statuses.Forget(id);
        logger.LogInformation("CardTerminalChanged {TerminalId} {Action} {UserOid}", id, "Deleted", actor.Id);
        return Results.NoContent();
    }

    private static async Task<IResult> SetTerminalActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        CardTerminalStatusService statuses,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var terminal = await db.CardTerminals.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (Preconditions.Check(context.Request, terminal?.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (!context.Request.HasJsonContentType())
        {
            return JsonBody.UnsupportedMediaType();
        }

        if (await JsonBody.ReadObjectAsync(context.Request, cancellationToken) is not { } root)
        {
            return JsonBody.InvalidBody();
        }

        if (JsonBody.GetBoolean(root, "isActive") is not { } isActive)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["isActive"] = ["required"] });
        }

        if (isActive == terminal!.IsActive)
        {
            return await OkDetailsAsync(context, id, db, statuses, cancellationToken);
        }

        if (!isActive && await db.CardPayments.AnyAsync(p => p.TerminalId == id && ActivePaymentStatuses.Contains(p.Status), cancellationToken))
        {
            logger.LogInformation("CardTerminalChanged {TerminalId} {Action} refused, {Code}", id, "Deactivated", CardTerminalRefusal.CardPaymentRunning);
            return CardTerminalRefusal.Of(CardTerminalRefusal.CardPaymentRunning);
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        var before = terminal.IsActive;
        terminal.IsActive = isActive;
        db.HistoryEntries.Add(NewEntry(
            actor,
            time,
            id,
            isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated,
            CardTerminalHistory.Activation(before, isActive)));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await GoneAsync(db, id, cancellationToken);
        }

        statuses.Forget(id);
        logger.LogInformation("CardTerminalChanged {TerminalId} {Action} {UserOid}", id, isActive ? "Reactivated" : "Deactivated", actor.Id);
        return await OkDetailsAsync(context, id, db, statuses, cancellationToken);
    }

    private static async Task<IResult> RetryMenuLock(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        MenuLockService locks,
        IPinStore pins,
        CardTerminalStatusService statuses,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var terminal = await db.CardTerminals.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (Preconditions.Check(context.Request, terminal?.RowVersion) is { } refusal)
        {
            return refusal;
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        // One lock request (research R17). The stored PIN is set again when there is one (the device may still have it); otherwise a new one
        // is generated.
        var stored = terminal!.PinVersion is { } version ? await pins.ReadAsync(id, version, cancellationToken) : null;
        await RunLockAsync(db, locks, statuses, time, actor, terminal, logger, cancellationToken, stored);

        return await OkDetailsAsync(context, id, db, statuses, cancellationToken);
    }

    private static async Task<IResult> RevealPin(Guid id, HttpContext context, KilianDbContext db, IPinStore pins, TimeProvider time, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var terminal = await db.CardTerminals.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (terminal is null)
        {
            return Preconditions.NotFound();
        }

        if (terminal.PinVersion is not { } version || await pins.ReadAsync(id, version, cancellationToken) is not { } pin)
        {
            return CardTerminalRefusal.Of(CardTerminalRefusal.PinUnavailable);
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        db.HistoryEntries.Add(NewEntry(actor, time, id, HistoryEvent.PinViewed, CardTerminalHistory.None));
        await db.SaveChangesAsync(cancellationToken);
        loggers.CreateLogger(LoggerName).LogInformation("CardTerminalChanged {TerminalId} {Action} {UserOid}", id, "PinViewed", actor.Id);

        context.Response.Headers.CacheControl = NoStore;
        return Results.Ok(new CardTerminalPinResponse(pin));
    }

    private static async Task<IResult> RenewPin(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        MenuLockService locks,
        IPinStore pins,
        CardTerminalStatusService statuses,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var terminal = await db.CardTerminals.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (Preconditions.Check(context.Request, terminal?.RowVersion) is { } refusal)
        {
            return refusal;
        }

        if (terminal!.MenuLockSupport != MenuLockSupports.Supported || !terminal.MenuLockActive)
        {
            return CardTerminalRefusal.Of(CardTerminalRefusal.MenuLockUnavailable);
        }

        if (terminal.PinVersion is not { } previousVersion)
        {
            return CardTerminalRefusal.Of(CardTerminalRefusal.PinUnavailable);
        }

        var previous = await pins.ReadAsync(id, previousVersion, cancellationToken);
        var pin = MenuLockService.NewPin(previous);
        var attempt = await locks.SetLockAsync(terminal, pin, cancellationToken);
        if (attempt.Outcome != MenuLockOutcome.Supported)
        {
            // The old PIN stays valid at the device and in KILIAN (research R3); nothing is stored, also not an "unsupported" answer.
            logger.LogInformation("CardTerminalLock {TerminalId} {Outcome} {Code}", id, "renewFailed", attempt.Error ?? "unsupported");
            return CardTerminalRefusal.Of(CardTerminalRefusal.PinUnavailable);
        }

        var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
        MenuLockService.Apply(terminal, attempt);
        db.HistoryEntries.Add(NewEntry(actor, time, id, HistoryEvent.PinRenewed, CardTerminalHistory.None));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return await GoneAsync(db, id, cancellationToken);
        }

        statuses.Forget(id);
        logger.LogInformation("CardTerminalLock {TerminalId} {Outcome} {Code}", id, "renewed", "none");
        context.Response.Headers.CacheControl = NoStore;
        context.Response.Headers.ETag = ETags.Format(terminal.RowVersion);
        return Results.Ok(new CardTerminalPinResponse(pin));
    }

    private static async Task<IResult> GetTerminalHistory(Guid id, KilianDbContext db, CancellationToken cancellationToken) =>
        await HistoryEndpoints.GetHistory(HistoryEntityType.CardTerminal, id, db, cancellationToken);

    /// <summary>
    /// Runs one lock request with the PIN sequence (research R3) for <paramref name="terminal"/>, applies the table of research R17
    /// (<see cref="MenuLockService.Apply"/>) and saves the terminal with its history entry: <c>menuLockActivated</c> on success,
    /// <c>menuLockFailed</c> only when the answer proved nothing, none for "not supported". <paramref name="pin"/> is the PIN to set when
    /// given, otherwise a new one is generated. Never a PIN in an entry or a log line.
    /// </summary>
    private static async Task RunLockAsync(
        KilianDbContext db,
        MenuLockService locks,
        CardTerminalStatusService statuses,
        TimeProvider time,
        CurrentUser actor,
        CardTerminal terminal,
        ILogger logger,
        CancellationToken cancellationToken,
        string? pin = null)
    {
        var attempt = await locks.SetLockAsync(terminal, pin ?? MenuLockService.NewPin(null), cancellationToken);
        var previousError = terminal.MenuLockError;
        MenuLockService.Apply(terminal, attempt);
        switch (attempt.Outcome)
        {
            case MenuLockOutcome.Supported:
                db.HistoryEntries.Add(NewEntry(actor, time, terminal.Id, HistoryEvent.MenuLockActivated, CardTerminalHistory.LockError(previousError, null)));
                break;
            case MenuLockOutcome.Unproven:
                db.HistoryEntries.Add(NewEntry(actor, time, terminal.Id, HistoryEvent.MenuLockFailed, CardTerminalHistory.LockError(previousError, attempt.Error)));
                break;
        }

        await db.SaveChangesAsync(cancellationToken);
        statuses.Forget(terminal.Id);
        logger.LogInformation(
            "CardTerminalLock {TerminalId} {Outcome} {Code}",
            terminal.Id,
            attempt.Outcome switch
            {
                MenuLockOutcome.Supported => "activated",
                MenuLockOutcome.Unsupported => "unsupported",
                _ => "failed",
            },
            attempt.Error ?? "none");
    }

    /// <summary>The names of the registers per terminal (for the <c>registers</c> of the terminal responses).</summary>
    private static async Task<Dictionary<Guid, List<AssignedRegisterResponse>>> AssignedRegistersAsync(KilianDbContext db, CancellationToken cancellationToken)
    {
        var rows = await db.Registers.AsNoTracking().Where(r => r.CardTerminalId != null)
            .OrderBy(r => r.Name).Select(r => new { TerminalId = r.CardTerminalId!.Value, r.Id, r.Name })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.TerminalId).ToDictionary(g => g.Key, g => g.Select(r => new AssignedRegisterResponse(r.Id, r.Name)).ToList());
    }

    /// <summary>One terminal's details with its status, registers and stamps; null when the terminal does not exist.</summary>
    private static async Task<CardTerminalDetailsResponse?> DetailsAsync(Guid id, KilianDbContext db, CardTerminalStatusService statuses, CancellationToken cancellationToken)
    {
        var terminal = await db.CardTerminals.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (terminal is null)
        {
            return null;
        }

        var status = await statuses.StatusAsync(terminal, cancellationToken);
        var assigned = (await AssignedRegistersAsync(db, cancellationToken)).GetValueOrDefault(id) ?? [];
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.CardTerminal, id, showActor: true, cancellationToken);
        return CardTerminalResponses.Details(terminal, status, assigned, created, lastChanged);
    }

    /// <summary>200 with the details and their ETag, or 404 when the terminal does not exist.</summary>
    private static async Task<IResult> OkDetailsAsync(HttpContext context, Guid id, KilianDbContext db, CardTerminalStatusService statuses, CancellationToken cancellationToken)
    {
        var body = await DetailsAsync(id, db, statuses, cancellationToken);
        if (body is null)
        {
            return Preconditions.NotFound();
        }

        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    /// <summary>Another terminal has this name, ignoring case and surrounding spaces (the name is trimmed and the column collation ignores case).</summary>
    private static Task<bool> NameTakenAsync(KilianDbContext db, Guid? exceptId, string name, CancellationToken cancellationToken)
    {
        var query = db.CardTerminals.Where(t => t.Name == name);
        if (exceptId is { } except)
        {
            query = query.Where(t => t.Id != except);
        }

        return query.AnyAsync(cancellationToken);
    }

    private static async Task<IResult> GoneAsync(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.CardTerminals.AsNoTracking().AnyAsync(t => t.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();

    private static HistoryEntry NewEntry(CurrentUser actor, TimeProvider time, Guid id, HistoryEvent historyEvent, IReadOnlyList<HistoryChange> changes) =>
        new()
        {
            EntityType = HistoryEntityType.CardTerminal,
            EntityId = id,
            Event = historyEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        };
}
