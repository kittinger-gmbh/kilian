using Kilian.Api.Auth;
using Kilian.Api.CardTerminals;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Kilian.Api.Pos;
using Kilian.Api.Printers;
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
            .ProducesProblem(StatusCodes.Status404NotFound)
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
        PrinterPresence presence,
        ShopClock clock,
        TimeProvider time,
        CardTerminalStatusService statuses,
        Microsoft.Extensions.Options.IOptions<Receipts.ReceiptAutoPrintOptions> receiptOptions,
        Microsoft.Extensions.Options.IOptions<Fiscal.FiscalCloudOptions> cloud,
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
        var printers = new Dictionary<Guid, ReceiptPrinterRef?>();
        foreach (var printerId in registers.Where(r => r.ReceiptPrinterId is not null).Select(r => r.ReceiptPrinterId!.Value).Distinct())
        {
            printers[printerId] = await ReceiptPrinterRef.LoadAsync(db, presence, printerId, cancellationToken);
        }

        var fiscal = await Fiscal.RegisterFiscalSummary.LoadAsync(
            db,
            registers,
            register => register.ReceiptPrinterId is { } chosen && printers.GetValueOrDefault(chosen)?.Status == "ready",
            today,
            time.GetUtcNow(),
            receiptOptions.Value.Expiry,
            cloud.Value,
            cancellationToken);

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
                fiscal[register.Id],
                terminal is null ? null : CardTerminalResponses.Summary(terminal, terminalStatus[terminal.Id]),
                register.ReceiptPrinterId is { } chosen ? printers.GetValueOrDefault(chosen) : null);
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
        var outcome = await db.InTransactionAsync(async transaction =>
        {
            // The shared printers lock is held until the commit: a printer delete in parallel waits for this transaction and then sees the register.
            if (input.ReceiptPrinterId is { } chosenPrinter)
            {
                await db.LockPrintersSharedAsync(cancellationToken);
                if (await CheckReceiptPrinterAsync(db, chosenPrinter, cancellationToken) is { } printerRefusal)
                {
                    return new WriteOutcome(null, null, printerRefusal);
                }
            }

            // The location is locked before it is checked, so a deactivation in parallel waits and then sees this register.
            var (location, account, conflicts) = await LockReferencesAsync(db, input.LocationId!.Value, input.AccountId!.Value, cancellationToken);
            var terminal = await LockTerminalAsync(db, input.CardTerminalId, conflicts, cancellationToken);
            if (conflicts.Count == 0 && await db.Registers.AnyAsync(r => r.Name == name, cancellationToken))
            {
                conflicts["name"] = ["nameTaken"];
            }

            if (conflicts.Count > 0)
            {
                return new WriteOutcome(null, conflicts, null);
            }

            var register = new Register
            {
                Name = name,
                LocationId = location!.Id,
                AccountId = account!.Id,
                CardTerminalId = terminal?.Id,
                ReceiptPrinterId = input.ReceiptPrinterId,
            };
            db.Registers.Add(register);
            db.RegisterStates.Add(new RegisterState { RegisterId = register.Id });
            var printerName = input.ReceiptPrinterId is { } createdPrinter
                ? await db.Printers.AsNoTracking().Where(p => p.Id == createdPrinter).Select(p => p.Name).SingleAsync(cancellationToken)
                : null;
            var snapshot = new RegisterSnapshot(name, location.Name, AccountLabel(account), true, terminal?.Name, printerName);
            var actor = CurrentUser.From(context.User, loggers.CreateLogger<CurrentUser>());
            HistoryWriter.Add(db, HistoryEntityType.Register, register.Id, HistoryEvent.Created, actor, time.GetUtcNow(), RegisterHistory.Created(snapshot));
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new WriteOutcome(null, new Dictionary<string, string[]> { ["name"] = ["nameTaken"] }, null);
            }

            return new WriteOutcome(register, null, null);
        }, cancellationToken);

        if (outcome.Refusal is { } printerProblem)
        {
            return printerProblem;
        }

        if (outcome.Register is not { } created)
        {
            return Refused(logger, HistoryEvent.Created, outcome.Conflicts!);
        }

        logger.LogInformation("Register {RegisterId} {Event}", created.Id, HistoryEvent.Created);
        var body = await DetailsAsync(created, context, db, clock, time, loggers, cancellationToken);
        context.Response.Headers.ETag = body.Etag;
        return Results.Created($"/api/registers/{created.Id}", body);
    }

    private static Task<IResult> UpdateRegister(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        var prepared = new PreparedUpdate();
        return ResourceUpdatePipeline.UpdateAsync(context, db, time, loggers, id, Spec(db, id, context, clock, time, loggers), new UpdateSteps<Register, RegisterInput>
        {
            Read = async (request, ct) => await JsonBody.ReadObjectAsync(request, ct) is { } root ? RegisterInput.From(root) : null,
            Validate = input => input.Validate(),
            // Lock order: register (the load), state, then the new location and account. The refusals come before the diff.
            Check = async (_, register, input, ct) =>
            {
                var state = await db.LockStateAsync(id, ct)
                    ?? throw new InvalidOperationException($"Register {id} has no state row.");
                var name = input.TrimmedName!;
                var locationId = input.LocationId!.Value;
                var accountId = input.AccountId!.Value;
                prepared.Before = await SnapshotAsync(db, register, ct);

                if (accountId != register.AccountId && state.LastNumber > 0)
                {
                    logger.LogInformation("Register {RegisterId} {Event} refused, {Code}", id, HistoryEvent.Changed, "accountLocked");
                    return Results.Problem(statusCode: StatusCodes.Status409Conflict, extensions: new Dictionary<string, object?> { ["code"] = "accountLocked" });
                }

                // A newly chosen receipt printer is checked under the shared printers lock, held until the commit, so a delete of that printer
                // (exclusive) waits for this transaction and then sees the register (feature 012, research R12).
                if (input.ReceiptPrinterId is { } chosen && chosen != register.ReceiptPrinterId)
                {
                    await db.LockPrintersSharedAsync(ct);
                    if (await CheckReceiptPrinterAsync(db, chosen, ct) is { } printerRefusal)
                    {
                        return printerRefusal;
                    }
                }

                prepared.ReceiptPrinterName = input.ReceiptPrinterId is { } named && named != register.ReceiptPrinterId
                    ? await db.Printers.AsNoTracking().Where(p => p.Id == named).Select(p => p.Name).SingleAsync(ct)
                    : null;

                // Only a changed location or account is checked: an unchanged one may have been deactivated since.
                var conflicts = new Dictionary<string, string[]>();
                prepared.Location = null;
                prepared.Account = null;
                if (locationId != register.LocationId)
                {
                    prepared.Location = await db.LockAsync<StockLocation>(locationId, ct);
                    AddLocationConflict(conflicts, prepared.Location);
                }

                if (accountId != register.AccountId)
                {
                    prepared.Account = await db.LockAsync<ProceedsAccount>(accountId, ct);
                    AddAccountConflict(conflicts, prepared.Account);
                }

                // The terminal is checked only when the body changes it; an absent cardTerminalId keeps the current one.
                prepared.Terminal = input.CardTerminalSent && input.CardTerminalId != register.CardTerminalId
                    ? await LockTerminalAsync(db, input.CardTerminalId, conflicts, ct)
                    : null;
                prepared.NewTerminalId = input.CardTerminalSent ? input.CardTerminalId : register.CardTerminalId;

                if (conflicts.Count == 0 && name != register.Name && await db.Registers.AnyAsync(r => r.Id != id && r.Name == name, ct))
                {
                    conflicts["name"] = ["nameTaken"];
                }

                return conflicts.Count > 0 ? Refused(logger, HistoryEvent.Changed, conflicts) : null;
            },
            Apply = (register, input) =>
            {
                var before = prepared.Before!;
                var after = before with
                {
                    Name = input.TrimmedName!,
                    LocationName = prepared.Location?.Name ?? before.LocationName,
                    AccountLabel = prepared.Account is null ? before.AccountLabel : AccountLabel(prepared.Account),
                    CardTerminalName = prepared.NewTerminalId is null ? null : prepared.Terminal?.Name ?? before.CardTerminalName,
                    ReceiptPrinterName = input.ReceiptPrinterId == register.ReceiptPrinterId ? before.ReceiptPrinterName : prepared.ReceiptPrinterName,
                };
                var changes = RegisterHistory.Changed(before, after);
                if (changes.Count > 0)
                {
                    register.Name = input.TrimmedName!;
                    register.LocationId = input.LocationId!.Value;
                    register.AccountId = input.AccountId!.Value;
                    register.CardTerminalId = prepared.NewTerminalId;
                    register.ReceiptPrinterId = input.ReceiptPrinterId;
                }

                return changes;
            },
            OnUniqueViolation = () => Refused(logger, HistoryEvent.Changed, new Dictionary<string, string[]> { ["name"] = ["nameTaken"] }),
        }, cancellationToken);
    }

    private static Task<IResult> SetRegisterActive(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(LoggerName);
        RegisterSnapshot? before = null;
        return ResourceUpdatePipeline.SetActiveAsync(context, db, time, loggers, id, Spec(db, id, context, clock, time, loggers), new ActiveSteps<Register>
        {
            IsActive = register => register.IsActive,
            // Lock order: register (the load), state, location (reactivation only).
            Refuse = async (_, register, isActive, ct) =>
            {
                var state = await db.LockStateAsync(id, ct)
                    ?? throw new InvalidOperationException($"Register {id} has no state row.");
                if (!isActive && await db.CardPayments.AnyAsync(p => p.RegisterId == id && Pos.CardPaymentStateMachine.ActiveStatuses.Contains(p.Status), ct))
                {
                    logger.LogInformation("Register {RegisterId} {Event} refused, {Code}", id, HistoryEvent.Deactivated, Pos.PosRefusal.CardPaymentRunning);
                    return Pos.PosRefusal.Of(Pos.PosRefusal.CardPaymentRunning);
                }

                if (!isActive && state.OpenDayId is not null)
                {
                    logger.LogInformation("Register {RegisterId} {Event} refused, {Code}", id, HistoryEvent.Deactivated, "dayOpen");
                    return Results.Problem(statusCode: StatusCodes.Status409Conflict, extensions: new Dictionary<string, object?> { ["code"] = "dayOpen" });
                }

                if (isActive && await db.RegisterFiscalStates.AsNoTracking().AnyAsync(s => s.RegisterId == id && s.Status == Fiscal.RegisterFiscalStatus.Stopped, ct))
                {
                    // The stop receipt is irreversible (feature 012, T102): a stopped register can never be reactivated.
                    logger.LogInformation("Register {RegisterId} {Event} refused, {Code}", id, HistoryEvent.Reactivated, Pos.PosRefusal.RegisterStopped);
                    return Pos.PosRefusal.Of(Pos.PosRefusal.RegisterStopped);
                }

                if (isActive)
                {
                    // A register never sells from an inactive location, so reactivating needs the location active (locked, like on create).
                    var location = await db.LockAsync<StockLocation>(register.LocationId, ct);
                    if (location is not { IsActive: true })
                    {
                        logger.LogInformation("Register {RegisterId} {Event} refused, {Code}", id, HistoryEvent.Reactivated, "locationInactive");
                        return Results.Problem(
                            statusCode: StatusCodes.Status409Conflict,
                            extensions: new Dictionary<string, object?> { ["code"] = "locationInactive", ["name"] = location?.Name });
                    }
                }

                before = await SnapshotAsync(db, register, ct);
                return null;
            },
            Apply = (register, isActive) =>
            {
                var after = before! with { IsActive = isActive };
                register.IsActive = isActive;
                return isActive ? RegisterHistory.Reactivated(before!, after) : RegisterHistory.Deactivated(before!, after);
            },
        }, cancellationToken);
    }

    private static Task<IResult> DeleteRegister(
        Guid id,
        HttpContext context,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        RegisterSnapshot? snapshot = null;
        return ResourceUpdatePipeline.DeleteAsync(context, db, time, loggers, id, Spec(db, id, context, clock, time, loggers), new DeleteSteps<Register>
        {
            // Lock order: register (the load), then its state. The state row goes with the register.
            Refuse = async (_, logger, register, ct) =>
            {
                var state = await db.LockStateAsync(id, ct)
                    ?? throw new InvalidOperationException($"Register {id} has no state row.");
                if (state.LastNumber > 0)
                {
                    logger.LogInformation("Register {RegisterId} {Event} refused, {Code}", id, HistoryEvent.Deleted, "hasRegisterTransactions");
                    return Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        extensions: new Dictionary<string, object?> { ["code"] = "hasRegisterTransactions" });
                }

                snapshot = await SnapshotAsync(db, register, ct);
                db.RegisterStates.Remove(state);
                return null;
            },
            Deleted = _ => RegisterHistory.Deleted(snapshot!),
            // No reference is checked here; a foreign-key violation is a bug and propagates.
            OnForeignKey = (_, _, _) => Task.FromResult<IResult?>(null),
        }, cancellationToken);
    }

    /// <summary>The register is locked in the load (first in the lock order); the answer is the details with their ETag.</summary>
    private static ResourceSpec<Register> Spec(KilianDbContext db, Guid id, HttpContext context, ShopClock clock, TimeProvider time, ILoggerFactory loggers) => new()
    {
        EntityType = HistoryEntityType.Register,
        LogCategory = LoggerName,
        Load = (_, _, ct) => db.LockRegisterAsync(id, ct),
        Exists = (_, _, ct) => db.Registers.AsNoTracking().AnyAsync(r => r.Id == id, ct),
        RowVersion = register => register.RowVersion,
        Respond = (register, ct) => OkAsync(register, context, db, clock, time, loggers, ct),
        Log = (logger, registerId, registerEvent) => logger.LogInformation("Register {RegisterId} {Event}", registerId, registerEvent),
        InTransaction = true,
    };

    /// <summary>What the update's check found and the diff uses; every attempt of the transaction overwrites it.</summary>
    private sealed class PreparedUpdate
    {
        public RegisterSnapshot? Before { get; set; }

        public StockLocation? Location { get; set; }

        public ProceedsAccount? Account { get; set; }

        public CardTerminal? Terminal { get; set; }

        public Guid? NewTerminalId { get; set; }

        public string? ReceiptPrinterName { get; set; }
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

    /// <summary>
    /// Checks a chosen receipt printer: unknown is 404 <c>printerNotFound</c>, a label printer is 400 <c>notReceiptPrinter</c> under
    /// <c>receiptPrinterId</c>. Any status is accepted (spec FR-043). The caller holds the shared <c>printers</c> lock.
    /// </summary>
    private static async Task<IResult?> CheckReceiptPrinterAsync(KilianDbContext db, Guid printerId, CancellationToken cancellationToken)
    {
        var model = await db.Printers.AsNoTracking().Where(p => p.Id == printerId).Select(p => (PrinterModel?)p.Model).FirstOrDefaultAsync(cancellationToken);
        if (model is null)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                detail: "Der Drucker wurde nicht gefunden.",
                extensions: new Dictionary<string, object?> { ["code"] = "printerNotFound" });
        }

        return PrinterModels.TypeOf(model.Value) == PrinterType.Receipt
            ? null
            : Results.ValidationProblem(new Dictionary<string, string[]> { ["receiptPrinterId"] = ["notReceiptPrinter"] });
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
        var printerName = register.ReceiptPrinterId is { } printerId
            ? await db.Printers.AsNoTracking().Where(p => p.Id == printerId).Select(p => p.Name).FirstOrDefaultAsync(cancellationToken)
            : null;
        return new RegisterSnapshot(register.Name, locationName, AccountLabel(account), register.IsActive, terminalName, printerName);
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
        var receiptPrinter = await ReceiptPrinterRef.LoadAsync(db, context.RequestServices.GetRequiredService<PrinterPresence>(), register.ReceiptPrinterId, cancellationToken);
        var fiscal = (await Fiscal.RegisterFiscalSummary.LoadAsync(
            db,
            [register],
            _ => receiptPrinter?.Status == "ready",
            today,
            time.GetUtcNow(),
            context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<Receipts.ReceiptAutoPrintOptions>>().Value.Expiry,
            context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<Fiscal.FiscalCloudOptions>>().Value,
            cancellationToken))[register.Id];
        var response = RegisterResponse.From(register, location, account, state, openDay, todayDay, today, fiscal, terminalSummary, receiptPrinter);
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

    private static IResult Refused(ILogger logger, HistoryEvent historyEvent, Dictionary<string, string[]> errors)
    {
        logger.LogInformation("Register {Event} refused, {Code}", historyEvent, string.Join(",", errors.Select(e => $"{e.Key}:{e.Value[0]}")));

        // A terminal that is missing or inactive is a field error (400, data-model "Validation codes"); the other conflicts are 409.
        var status = errors.Keys.All(key => key == "cardTerminalId") ? StatusCodes.Status400BadRequest : StatusCodes.Status409Conflict;
        return Results.ValidationProblem(errors, statusCode: status);
    }

    private sealed record WriteOutcome(Register? Register, Dictionary<string, string[]>? Conflicts, IResult? Refusal);
}
