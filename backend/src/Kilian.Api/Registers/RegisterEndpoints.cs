using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.CardTerminals;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Pos;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Registers;

/// <summary>
/// Register master data (<c>/api/registers</c>; US4; FR-005 to FR-009a; research R3, R5, R6). Every write is one transaction that locks in
/// the order register, register state, location, account (see <see cref="RowLocks"/>): a location that is deactivated in parallel either
/// sees the register (and refuses) or is seen as inactive by the register (which refuses), never an active register on an inactive location.
/// The balance and the day status come from <see cref="RegisterState"/>, so sales do not change the ETag of the register row.
/// </summary>
public static class RegisterEndpoints
{
    private const string ProblemJson = "application/problem+json";
    private const string LoggerName = "Kilian.Api.Registers";

    public static IEndpointRouteBuilder MapRegisters(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/registers");

        group.MapGet("/", ListRegisters)
            .WithName("listRegisters")
            .WithSummary("All registers, any status, by name, with cash state and day status")
            .Produces<RegisterResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(Permissions.RegistersView);

        // The body is read by hand (see the vendor endpoints): a typed body parameter would change route matching.
        group.MapPost("/", CreateRegister)
            .WithName("createRegister")
            .WithSummary("Add an active register with balance 0,00")
            .Produces<RegisterDetails>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(RegisterInput)))
            .RequireAuthorization(Permissions.RegistersManage);

        group.MapGet("/{id:guid}", GetRegister)
            .WithName("getRegister")
            .WithSummary("One register with when (and, for managers, by whom) it was created and last changed")
            .Produces<RegisterDetails>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.RegistersView);

        group.MapPut("/{id:guid}", UpdateRegister)
            .WithName("updateRegister")
            .WithSummary("Change name, location, account; the account is fixed after the first transaction")
            .Produces<RegisterDetails>()
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ProblemJson)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<ValidationProblemDetails>(StatusCodes.Status409Conflict, ProblemJson)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(RegisterInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.RegistersManage);

        group.MapPut("/{id:guid}/active", SetRegisterActive)
            .WithName("setRegisterActive")
            .WithSummary("Deactivate (`false`) or reactivate (`true`) a register; deactivating is refused while a business day is open")
            .Produces<RegisterDetails>()
                        .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new RequestSizeLimitAttribute(JsonBody.MaxBytes), new JsonRequestBodyDocumentation(typeof(ActiveInput)), new IfMatchDocumentation())
            .RequireAuthorization(Permissions.RegistersManage);

        group.MapDelete("/{id:guid}", DeleteRegister)
            .WithName("deleteRegister")
            .WithSummary("Permanently delete a register without any transaction")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired)
            .WithMetadata(new IfMatchDocumentation())
            .RequireAuthorization(Permissions.RegistersManage);

        group.MapGet("/{id:guid}/history", GetRegisterHistory)
            .WithName("getRegisterHistory")
            .WithSummary("All history entries of a register, newest first")
            .Produces<HistoryEntryResponse[]>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization(Permissions.RegistersManage);

        return endpoints;
    }

    private static async Task<IResult> ListRegisters(
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        CardTerminalStatusService statuses,
        CancellationToken cancellationToken)
    {
        var registers = await db.Registers.AsNoTracking().OrderBy(r => r.Name).ToListAsync(cancellationToken);
        var terminalIds = registers.Where(r => r.CardTerminalId is not null).Select(r => r.CardTerminalId!.Value).Distinct().ToList();
        var terminals = await db.CardTerminals.AsNoTracking().Where(t => terminalIds.Contains(t.Id)).ToListAsync(cancellationToken);
        var terminalStatus = await statuses.StatusesAsync(terminals, cancellationToken);
        var locations = await db.StockLocations.AsNoTracking().ToDictionaryAsync(l => l.Id, l => new LocationRef(l.Id, l.Name, l.IsActive), cancellationToken);
        var accounts = (await db.ProceedsAccounts.AsNoTracking().Where(a => a.AccountNumber >= 2000 && a.AccountNumber <= 2999).ToListAsync(cancellationToken))
            .ToDictionary(a => a.Id, ProceedsAccountRef.From);
        var states = await db.RegisterStates.AsNoTracking().ToDictionaryAsync(s => s.RegisterId, cancellationToken);
        var today = clock.Today(time.GetUtcNow());
        var openDayIds = states.Values.Where(s => s.OpenDayId is not null).Select(s => s.OpenDayId!.Value).ToList();
        var openDays = await db.RegisterDays.AsNoTracking().Where(d => openDayIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, cancellationToken);
        var todayDays = await db.RegisterDays.AsNoTracking().Where(d => d.Date == today).ToDictionaryAsync(d => d.RegisterId, cancellationToken);

        return Results.Ok(registers.Select(register =>
        {
            var state = states[register.Id];
            RegisterDay? openDay = state.OpenDayId is { } openId ? openDays.GetValueOrDefault(openId) : null;
            var terminal = terminals.FirstOrDefault(t => t.Id == register.CardTerminalId);
            return RegisterResponse.From(
                register,
                locations[register.LocationId],
                accounts[register.AccountId],
                state,
                openDay,
                todayDays.GetValueOrDefault(register.Id),
                today,
                terminal is null ? null : CardTerminalResponses.Summary(terminal, terminalStatus[terminal.Id]));
        }));
    }

    private static async Task<IResult> GetRegister(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var register = await db.Registers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (register is null)
        {
            return Preconditions.NotFound();
        }

        return await OkAsync(register, context, db, clock, time, loggers, cancellationToken);
    }

    /// <summary>The register's history; a register without entries (inserted behind the API's back) has an empty one, not 404.</summary>
    private static async Task<IResult> GetRegisterHistory(Guid id, KilianDbContext db, CancellationToken cancellationToken)
    {
        var history = await HistoryEndpoints.GetHistory(HistoryEntityType.Register, id, db, cancellationToken);
        if (CodeOf(history) == StatusCodes.Status404NotFound && await db.Registers.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken))
        {
            return Results.Ok(Array.Empty<HistoryEntryResponse>());
        }

        return history;
    }

    private static int? CodeOf(IResult result) => (result as IStatusCodeHttpResult)?.StatusCode;

    private static async Task<IResult> CreateRegister(
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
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

        var input = RegisterInput.From(root);
        var errors = input.Validate();
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var name = input.TrimmedName!;
        var logger = loggers.CreateLogger(LoggerName);
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // The location is locked before it is checked, so a deactivation in parallel waits and then sees this register.
            var (location, account, conflicts) = await LockReferencesAsync(db, input.LocationId!.Value, input.AccountId!.Value, cancellationToken);
            var terminal = await LockTerminalAsync(db, input.CardTerminalId, conflicts, cancellationToken);
            if (conflicts.Count == 0 && await db.Registers.AnyAsync(r => r.Name == name, cancellationToken))
            {
                conflicts["name"] = ["nameTaken"];
            }

            if (conflicts.Count > 0)
            {
                return new WriteOutcome(null, conflicts);
            }

            var register = new Register { Name = name, LocationId = location!.Id, AccountId = account!.Id, CardTerminalId = terminal?.Id };
            db.Registers.Add(register);
            db.RegisterStates.Add(new RegisterState { RegisterId = register.Id });
            var snapshot = new RegisterSnapshot(name, location.Name, AccountLabel(account), true, terminal?.Name);
            db.HistoryEntries.Add(NewEntry(context, loggers, time, register.Id, HistoryEvent.Created, RegisterHistory.Created(snapshot)));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                return new WriteOutcome(null, new Dictionary<string, string[]> { ["name"] = ["nameTaken"] });
            }

            return new WriteOutcome(register, null);
        });

        if (outcome.Register is not { } created)
        {
            return Refused(logger, HistoryEvent.Created, outcome.Conflicts!);
        }

        logger.LogInformation("Register {RegisterId} {Event}", created.Id, HistoryEvent.Created);
        var body = await DetailsAsync(created, context, db, clock, time, loggers, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/registers/{created.Id}", body);
    }

    private static async Task<IResult> UpdateRegister(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Lock order: register, state, then the new location and account.
            var register = await db.LockRegisterAsync(id, cancellationToken);
            var request = context.Request;
            if (register is null)
            {
                return Preconditions.NotFound();
            }

            // Order (research R4): existence, If-Match presence, If-Match value, then the body.
            if (Preconditions.Check(request, register.RowVersion) is { } refusal)
            {
                return refusal;
            }

            if (!request.HasJsonContentType())
            {
                return JsonBody.UnsupportedMediaType();
            }

            if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root)
            {
                return JsonBody.InvalidBody();
            }

            var input = RegisterInput.From(root);
            var errors = input.Validate();
            if (errors.Count > 0)
            {
                return Results.ValidationProblem(errors);
            }

            var state = await db.LockStateAsync(id, cancellationToken)
                ?? throw new InvalidOperationException($"Register {id} has no state row.");
            var name = input.TrimmedName!;
            var locationId = input.LocationId!.Value;
            var accountId = input.AccountId!.Value;
            var before = await SnapshotAsync(db, register, cancellationToken);

            if (accountId != register.AccountId && state.LastNumber > 0)
            {
                logger.LogInformation("Register {RegisterId} {Event} refused, {Code}", id, HistoryEvent.Changed, "accountLocked");
                return Results.Problem(statusCode: StatusCodes.Status409Conflict, extensions: new Dictionary<string, object?> { ["code"] = "accountLocked" });
            }

            // Only a changed location or account is checked: an unchanged one may have been deactivated since.
            var conflicts = new Dictionary<string, string[]>();
            StockLocation? location = null;
            ProceedsAccount? account = null;
            if (locationId != register.LocationId)
            {
                location = await db.LockAsync<StockLocation>(locationId, cancellationToken);
                AddLocationConflict(conflicts, location);
            }

            if (accountId != register.AccountId)
            {
                account = await db.LockAsync<ProceedsAccount>(accountId, cancellationToken);
                AddAccountConflict(conflicts, account);
            }

            // The terminal is checked only when the body changes it; an absent cardTerminalId keeps the current one.
            var terminal = input.CardTerminalSent && input.CardTerminalId != register.CardTerminalId
                ? await LockTerminalAsync(db, input.CardTerminalId, conflicts, cancellationToken)
                : null;
            var newTerminalId = input.CardTerminalSent ? input.CardTerminalId : register.CardTerminalId;

            if (conflicts.Count == 0 && name != register.Name && await db.Registers.AnyAsync(r => r.Id != id && r.Name == name, cancellationToken))
            {
                conflicts["name"] = ["nameTaken"];
            }

            if (conflicts.Count > 0)
            {
                return Refused(logger, HistoryEvent.Changed, conflicts);
            }

            var after = before with
            {
                Name = name,
                LocationName = location?.Name ?? before.LocationName,
                AccountLabel = account is null ? before.AccountLabel : AccountLabel(account),
                CardTerminalName = newTerminalId is null ? null : terminal?.Name ?? before.CardTerminalName,
            };
            var changes = RegisterHistory.Changed(before, after);
            if (changes.Count == 0)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return await OkAsync(register, context, db, clock, time, loggers, cancellationToken);
            }

            register.Name = name;
            register.LocationId = locationId;
            register.AccountId = accountId;
            register.CardTerminalId = newTerminalId;
            db.HistoryEntries.Add(NewEntry(context, loggers, time, id, HistoryEvent.Changed, changes));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return await Gone(db, id, cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                return Refused(logger, HistoryEvent.Changed, new Dictionary<string, string[]> { ["name"] = ["nameTaken"] });
            }

            logger.LogInformation("Register {RegisterId} {Event}", id, HistoryEvent.Changed);
            return await OkAsync(register, context, db, clock, time, loggers, cancellationToken);
        });
    }

    private static async Task<IResult> SetRegisterActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            // Lock order: register, state, location (reactivation only).
            var register = await db.LockRegisterAsync(id, cancellationToken);
            var request = context.Request;
            if (register is null)
            {
                return Preconditions.NotFound();
            }

            if (Preconditions.Check(request, register.RowVersion) is { } refusal)
            {
                return refusal;
            }

            if (!request.HasJsonContentType())
            {
                return JsonBody.UnsupportedMediaType();
            }

            if (await JsonBody.ReadObjectAsync(request, cancellationToken) is not { } root || JsonBody.GetBoolean(root, "isActive") is not { } isActive)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["isActive"] = ["required"] });
            }

            if (register.IsActive == isActive)
            {
                // Nothing happened: no write, no history entry, same ETag.
                return await OkAsync(register, context, db, clock, time, loggers, cancellationToken);
            }

            var state = await db.LockStateAsync(id, cancellationToken)
                ?? throw new InvalidOperationException($"Register {id} has no state row.");
            if (!isActive && await db.CardPayments.AnyAsync(p => p.RegisterId == id && Pos.CardPaymentStateMachine.ActiveStatuses.Contains(p.Status), cancellationToken))
            {
                logger.LogInformation("Register {RegisterId} {Event} refused, {Code}", id, HistoryEvent.Deactivated, Pos.PosRefusal.CardPaymentRunning);
                return Pos.PosRefusal.Of(Pos.PosRefusal.CardPaymentRunning);
            }

            if (!isActive && state.OpenDayId is not null)
            {
                logger.LogInformation("Register {RegisterId} {Event} refused, {Code}", id, HistoryEvent.Deactivated, "dayOpen");
                return Results.Problem(statusCode: StatusCodes.Status409Conflict, extensions: new Dictionary<string, object?> { ["code"] = "dayOpen" });
            }

            if (isActive)
            {
                // A register never sells from an inactive location, so reactivating needs the location active (locked, like on create).
                var location = await db.LockAsync<StockLocation>(register.LocationId, cancellationToken);
                if (location is not { IsActive: true })
                {
                    logger.LogInformation("Register {RegisterId} {Event} refused, {Code}", id, HistoryEvent.Reactivated, "locationInactive");
                    return Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        extensions: new Dictionary<string, object?> { ["code"] = "locationInactive", ["name"] = location?.Name });
                }
            }

            var before = await SnapshotAsync(db, register, cancellationToken);
            var after = before with { IsActive = isActive };
            var changes = isActive ? RegisterHistory.Reactivated(before, after) : RegisterHistory.Deactivated(before, after);
            var storedEvent = isActive ? HistoryEvent.Reactivated : HistoryEvent.Deactivated;
            register.IsActive = isActive;
            db.HistoryEntries.Add(NewEntry(context, loggers, time, id, storedEvent, changes));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return await Gone(db, id, cancellationToken);
            }

            logger.LogInformation("Register {RegisterId} {Event}", id, storedEvent);
            return await OkAsync(register, context, db, clock, time, loggers, cancellationToken);
        });
    }

    private static async Task<IResult> DeleteRegister(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var register = await db.LockRegisterAsync(id, cancellationToken);
            if (register is null)
            {
                return Preconditions.NotFound();
            }

            if (Preconditions.Check(context.Request, register.RowVersion) is { } refusal)
            {
                return refusal;
            }

            var state = await db.LockStateAsync(id, cancellationToken)
                ?? throw new InvalidOperationException($"Register {id} has no state row.");
            if (state.LastNumber > 0)
            {
                logger.LogInformation("Register {RegisterId} {Event} refused, {Code}", id, HistoryEvent.Deleted, "hasRegisterTransactions");
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    extensions: new Dictionary<string, object?> { ["code"] = "hasRegisterTransactions" });
            }

            var snapshot = await SnapshotAsync(db, register, cancellationToken);
            db.HistoryEntries.Add(NewEntry(context, loggers, time, id, HistoryEvent.Deleted, RegisterHistory.Deleted(snapshot)));
            db.RegisterStates.Remove(state);
            db.Registers.Remove(register);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return await Gone(db, id, cancellationToken);
            }

            logger.LogInformation("Register {RegisterId} {Event}", id, HistoryEvent.Deleted);
            return Results.NoContent();
        });
    }

    /// <summary>Locks the location, then the account (both <c>UPDLOCK</c>) and reports what refuses them.</summary>
    private static async Task<(StockLocation? Location, ProceedsAccount? Account, Dictionary<string, string[]> Conflicts)> LockReferencesAsync(
        KilianDbContext db,
        Guid locationId,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        var conflicts = new Dictionary<string, string[]>();
        var location = await db.LockAsync<StockLocation>(locationId, cancellationToken);
        AddLocationConflict(conflicts, location);
        var account = await db.LockAsync<ProceedsAccount>(accountId, cancellationToken);
        AddAccountConflict(conflicts, account);
        return (location, account, conflicts);
    }

    private static void AddLocationConflict(Dictionary<string, string[]> conflicts, StockLocation? location)
    {
        if (location is null)
        {
            conflicts["locationId"] = ["notFound"];
        }
        else if (!location.IsActive)
        {
            conflicts["locationId"] = ["inactive"];
        }
    }

    private static void AddAccountConflict(Dictionary<string, string[]> conflicts, ProceedsAccount? account)
    {
        if (account is null)
        {
            conflicts["accountId"] = ["notFound"];
        }
        else if (!account.IsActive)
        {
            conflicts["accountId"] = ["inactive"];
        }
        else if (account.Kind != AccountKind.Asset)
        {
            // Registers book their cash on asset accounts (2000 to 2999); proceeds accounts belong to categories.
            conflicts["accountId"] = ["accountKind"];
        }
    }

    private static string AccountLabel(ProceedsAccount account) => RegisterSnapshot.AccountLabelOf(account.AccountNumber, account.Name);

    /// <summary>
    /// Locks the terminal of the register (inside the register's transaction) and checks it is active (feature 013). Returns <c>null</c>
    /// without an id; a missing or inactive terminal adds the field error <c>notFound</c> or <c>inactive</c> to <paramref name="conflicts"/>.
    /// </summary>
    private static async Task<CardTerminal?> LockTerminalAsync(KilianDbContext db, Guid? terminalId, Dictionary<string, string[]> conflicts, CancellationToken cancellationToken)
    {
        if (terminalId is not { } id)
        {
            return null;
        }

        var terminal = await db.LockAsync<CardTerminal>(id, cancellationToken);
        if (terminal is null)
        {
            conflicts["cardTerminalId"] = ["notFound"];
        }
        else if (!terminal.IsActive)
        {
            conflicts["cardTerminalId"] = ["inactive"];
        }

        return terminal;
    }

    /// <summary>The tracked attributes of the register with the names of its location and account, read from the database.</summary>
    private static async Task<RegisterSnapshot> SnapshotAsync(KilianDbContext db, Register register, CancellationToken cancellationToken)
    {
        var locationName = await db.StockLocations.AsNoTracking().Where(l => l.Id == register.LocationId).Select(l => l.Name).SingleAsync(cancellationToken);
        var account = await db.ProceedsAccounts.AsNoTracking().SingleAsync(a => a.Id == register.AccountId, cancellationToken);
        var terminalName = register.CardTerminalId is { } terminalId
            ? await db.CardTerminals.AsNoTracking().Where(t => t.Id == terminalId).Select(t => t.Name).SingleAsync(cancellationToken)
            : null;
        return new RegisterSnapshot(register.Name, locationName, AccountLabel(account), register.IsActive, terminalName);
    }

    private static async Task<RegisterDetails> DetailsAsync(
        Register register,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var location = await db.StockLocations.AsNoTracking().Where(l => l.Id == register.LocationId)
            .Select(l => new LocationRef(l.Id, l.Name, l.IsActive)).SingleAsync(cancellationToken);
        var account = ProceedsAccountRef.From(await db.ProceedsAccounts.AsNoTracking().SingleAsync(a => a.Id == register.AccountId, cancellationToken));
        var state = await db.RegisterStates.AsNoTracking().SingleAsync(s => s.RegisterId == register.Id, cancellationToken);
        var today = clock.Today(time.GetUtcNow());
        RegisterDay? openDay = state.OpenDayId is { } openId
            ? await db.RegisterDays.AsNoTracking().FirstOrDefaultAsync(d => d.Id == openId, cancellationToken)
            : null;
        var todayDay = await db.RegisterDays.AsNoTracking().FirstOrDefaultAsync(d => d.RegisterId == register.Id && d.Date == today, cancellationToken);
        var showActor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>()).Permissions.Contains(Permissions.RegistersManage);
        var (created, lastChanged) = await HistoryEndpoints.ReadStamps(db, HistoryEntityType.Register, register.Id, showActor, cancellationToken);
        var terminal = register.CardTerminalId is { } terminalId
            ? await db.CardTerminals.AsNoTracking().FirstOrDefaultAsync(t => t.Id == terminalId, cancellationToken)
            : null;
        var terminalSummary = terminal is null
            ? null
            : CardTerminalResponses.Summary(terminal, await context.RequestServices.GetRequiredService<CardTerminalStatusService>().StatusAsync(terminal, cancellationToken));
        var response = RegisterResponse.From(register, location, account, state, openDay, todayDay, today, terminalSummary);
        return RegisterDetails.From(response, created, lastChanged, state.LastNumber > 0);
    }

    /// <summary>200 with the details and their ETag.</summary>
    private static async Task<IResult> OkAsync(
        Register register,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var body = await DetailsAsync(register, context, db, clock, time, loggers, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Ok(body);
    }

    private static async Task<IResult> Gone(KilianDbContext db, Guid id, CancellationToken cancellationToken) =>
        await db.Registers.AsNoTracking().AnyAsync(r => r.Id == id, cancellationToken) ? Preconditions.PreconditionFailed() : Preconditions.NotFound();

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
            EntityType = HistoryEntityType.Register,
            EntityId = id,
            Event = historyEvent,
            OccurredAt = time.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        };
    }

    private static IResult Refused(ILogger logger, HistoryEvent historyEvent, Dictionary<string, string[]> errors)
    {
        logger.LogInformation("Register {Event} refused, {Code}", historyEvent, string.Join(",", errors.Select(e => $"{e.Key}:{e.Value[0]}")));

        // A terminal that is missing or inactive is a field error (400, data-model "Validation codes"); the other conflicts are 409.
        var status = errors.Keys.All(key => key == "cardTerminalId") ? StatusCodes.Status400BadRequest : StatusCodes.Status409Conflict;
        return Results.ValidationProblem(errors, statusCode: status);
    }

    private sealed record WriteOutcome(Register? Register, Dictionary<string, string[]>? Conflicts);
}
