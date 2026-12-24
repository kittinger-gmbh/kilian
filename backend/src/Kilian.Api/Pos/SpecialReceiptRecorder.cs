using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>The result of <see cref="SpecialReceiptRecorder.RecordStartAsync"/>: a refusal, or the id of the stored receipt and whether this call created it.</summary>
internal sealed record SpecialReceiptOutcome(IResult? Refusal, Guid? TransactionId, bool Created, int Number = 0, FiscalNotice? Notice = null);

/// <summary>
/// Records special receipts (feature 012, T060; research R7). Today only the <b>start receipt</b>; the null receipt and the stop receipt follow with their stories (US5, US7) and are
/// refused by the endpoint until then. A special receipt is a <c>RegisterTransactions</c> row of kind 5 to 9 without a business day, with amount 0 and the next number: it never touches
/// <c>OpenDayId</c>, the balance or the turnover. It runs in the lock order <c>Registers → RegisterStates → RegisterFiscalStates</c> inside one transaction in the execution strategy,
/// idempotent by the client's id, and calls nothing outside the process; the doorbell and the print signal come after the commit (<see cref="FiscalNotifier"/>).
/// </summary>
internal static class SpecialReceiptRecorder
{
    /// <summary>
    /// Creates the start receipt. Refusals (409, <see cref="FiscalRefusal"/> codes): <c>startReceiptExists</c>, <c>notFiscalized</c> (no queue connected), <c>noReceiptPrinter</c>,
    /// <c>companyProfileIncomplete</c>, <c>missingRksvCategory</c> (<c>details.names</c>), <c>scuStepMissing</c>. The register then counts as in operation (the receipt is recorded; its
    /// signature follows in queue order before every later receipt).
    /// </summary>
    public static Task<SpecialReceiptOutcome> RecordStartAsync(
        Guid registerId,
        Guid id,
        CurrentUser actor,
        KilianDbContext db,
        TimeProvider time,
        ShopClock clock,
        ILogger logger,
        FiscalNotifier fiscal,
        CancellationToken cancellationToken) =>
        RecordAsync(TransactionKind.Start, registerId, id, actor, db, time, clock, logger, fiscal, null, cancellationToken);

    /// <summary>
    /// Creates the null receipt (US5, spec FR-016, FR-019): kind 6, amount 0, no day. It needs only the gate (a register in operation: <c>startReceiptMissing</c>, <c>registerStopped</c>,
    /// <c>notFiscalized</c>, <c>noReceiptPrinter</c>, <c>companyProfileIncomplete</c>), not an open or closed day, so it also works with a closed day or a missing closing of an earlier day.
    /// </summary>
    public static Task<SpecialReceiptOutcome> RecordNullAsync(
        Guid registerId,
        Guid id,
        CurrentUser actor,
        KilianDbContext db,
        TimeProvider time,
        ShopClock clock,
        ILogger logger,
        FiscalNotifier fiscal,
        CancellationToken cancellationToken) =>
        RecordAsync(TransactionKind.Null, registerId, id, actor, db, time, clock, logger, fiscal, null, cancellationToken);

    /// <summary>
    /// Creates the stop receipt (US7, spec Story 7, research R7): kind 9, signed and printed, then the register is inactive and its fiscal status <c>Stopped</c>, for good. Refusals (409): the
    /// register's own gate codes (<c>registerStopped</c> after a stop), <c>confirmationMismatch</c> (the register's name, trimmed and ignoring case; a missing value does not match),
    /// <c>dayOpen</c>, <c>cardPaymentRunning</c>. Due monthly and yearly receipts are recorded first, like before any recording.
    /// </summary>
    public static Task<SpecialReceiptOutcome> RecordStopAsync(
        Guid registerId,
        Guid id,
        string? confirmation,
        CurrentUser actor,
        KilianDbContext db,
        TimeProvider time,
        ShopClock clock,
        ILogger logger,
        FiscalNotifier fiscal,
        CancellationToken cancellationToken) =>
        RecordAsync(TransactionKind.Stop, registerId, id, actor, db, time, clock, logger, fiscal, confirmation ?? string.Empty, cancellationToken);

    private static async Task<SpecialReceiptOutcome> RecordAsync(
        TransactionKind kind,
        Guid registerId,
        Guid id,
        CurrentUser actor,
        KilianDbContext db,
        TimeProvider time,
        ShopClock clock,
        ILogger logger,
        FiscalNotifier fiscal,
        string? confirmation,
        CancellationToken cancellationToken)
    {
        var outcome = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            if (await RegisterLedger.LockAsync(db, registerId, cancellationToken) is not { } locked)
            {
                return new SpecialReceiptOutcome(Preconditions.NotFound(), null, false);
            }

            var (register, state) = (locked.Register, locked.State);

            // A repeat (same id) is answered with the stored receipt; another register's id, or another kind, is a conflict.
            var existing = await db.RegisterTransactions.AsNoTracking()
                .Where(t => t.Id == id).Select(t => new { t.RegisterId, t.Kind }).FirstOrDefaultAsync(cancellationToken);
            if (existing is not null)
            {
                return existing.RegisterId == registerId && existing.Kind == kind
                    ? new SpecialReceiptOutcome(null, id, false)
                    : new SpecialReceiptOutcome(PosRefusal.Of(PosRefusal.IdConflict), null, false);
            }

            GateEntry gate;
            RegisterFiscalState? fiscalState;
            if (kind == TransactionKind.Start)
            {
                fiscalState = await db.LockAsync<RegisterFiscalState>(registerId, cancellationToken);
                if (await CheckStartPreconditionsAsync(db, register, fiscalState, cancellationToken) is { } refusal)
                {
                    return new SpecialReceiptOutcome(refusal, null, false);
                }

                gate = new GateEntry(fiscalState, CanSign: true, Refuse: true, Bypassed: null);
            }
            else
            {
                var (entered, gateRefusal) = await FiscalGate.EnterAsync(db, register, state, time.GetUtcNow(), clock, refuse: true, cancellationToken);
                if (gateRefusal is not null)
                {
                    return new SpecialReceiptOutcome(gateRefusal.ToResult(), null, false);
                }

                gate = entered;
                fiscalState = entered.State;
            }

            if (kind == TransactionKind.Stop)
            {
                if (!string.Equals(confirmation?.Trim(), register.Name.Trim(), StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(confirmation))
                {
                    return new SpecialReceiptOutcome(FiscalRefusal.Of(FiscalRefusal.ConfirmationMismatch), null, false);
                }

                if (state.OpenDayId is not null)
                {
                    return new SpecialReceiptOutcome(FiscalRefusal.Of(FiscalRefusal.DayOpen), null, false);
                }

                if (await db.CardPayments.AnyAsync(p => p.RegisterId == registerId && CardPaymentStateMachine.ActiveStatuses.Contains(p.Status), cancellationToken))
                {
                    return new SpecialReceiptOutcome(PosRefusal.Of(PosRefusal.CardPaymentRunning), null, false);
                }
            }

            var now = time.GetUtcNow();
            var booking = RegisterLedger.BookSpecial(state);
            var receipt = new RegisterTransaction
            {
                Id = id,
                RegisterId = registerId,
                Number = booking.Number,
                Kind = kind,
                DayId = null,
                RecordedAt = now,
                RecordedById = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty,
                RecordedByName = actor.DisplayName,
                Amount = 0m,
                BalanceAfter = booking.BalanceAfter,
            };

            var recorded = await FiscalGate.RecordAsync(db, gate, register, receipt, [], autoPrint: true, logger, cancellationToken);
            if (recorded.Refusal is { } recordRefusal)
            {
                return new SpecialReceiptOutcome(recordRefusal.ToResult(), null, false);
            }

            if (kind == TransactionKind.Start)
            {
                fiscalState!.Status = RegisterFiscalStatus.InOperation;
            }
            else if (kind == TransactionKind.Stop)
            {
                // Irreversible: no recording, no special receipt, no reactivation after this (spec Story 7; the reactivation guard is in RegisterEndpoints).
                fiscalState!.Status = RegisterFiscalStatus.Stopped;
                register.IsActive = false;
                db.HistoryEntries.Add(new History.HistoryEntry
                {
                    EntityType = History.HistoryEntityType.Register,
                    EntityId = registerId,
                    Event = History.HistoryEvent.Deactivated,
                    OccurredAt = now,
                    ActorId = actor.Id,
                    ActorName = actor.DisplayName,
                    Changes = System.Text.Json.JsonSerializer.Serialize(
                        History.HistoryChange.Changed(
                            [("isActive", System.Text.Json.Nodes.JsonValue.Create(true)), ("stopReceipt", null)],
                            [("isActive", System.Text.Json.Nodes.JsonValue.Create(false)), ("stopReceipt", System.Text.Json.Nodes.JsonValue.Create(booking.Number))]),
                        History.HistoryEndpoints.Json),
                });
            }

            db.RegisterTransactions.Add(receipt);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
            {
                // The filtered unique index on kind 5 is the last guard against a second start receipt.
                db.ChangeTracker.Clear();
                return new SpecialReceiptOutcome(FiscalRefusal.Of(FiscalRefusal.StartReceiptExists), null, false);
            }

            await transaction.CommitAsync(cancellationToken);
            return new SpecialReceiptOutcome(null, id, true, booking.Number, recorded.Notice);
        });

        if (outcome.Refusal is { } refused)
        {
            if (PosRefusal.CodeOf(refused) is { } code)
            {
                PosLog.Refused(logger, registerId, code);
            }

            return outcome;
        }

        if (outcome.Created)
        {
            PosLog.Transaction(logger, registerId, outcome.Number, kind);
            await fiscal.NotifyAsync(outcome.Notice, cancellationToken);
        }

        return outcome;
    }

    /// <summary>The start receipt's preconditions in the order of research R7; <c>null</c> when all hold. Reads under the locks of the caller's transaction.</summary>
    private static async Task<IResult?> CheckStartPreconditionsAsync(
        KilianDbContext db,
        Registers.Register register,
        RegisterFiscalState? fiscalState,
        CancellationToken cancellationToken)
    {
        if (fiscalState?.Status == RegisterFiscalStatus.Stopped)
        {
            return FiscalRefusal.Of(PosRefusal.RegisterStopped);
        }

        if (await db.RegisterTransactions.AsNoTracking().AnyAsync(t => t.RegisterId == register.Id && t.Kind == TransactionKind.Start, cancellationToken))
        {
            return FiscalRefusal.Of(FiscalRefusal.StartReceiptExists);
        }

        if (fiscalState is null || fiscalState.Status == RegisterFiscalStatus.NotFiscalized || register.FiscalQueueId is null)
        {
            return FiscalRefusal.Of(PosRefusal.NotFiscalized);
        }

        if (register.ReceiptPrinterId is not { } printerId || !await db.Printers.AsNoTracking().AnyAsync(p => p.Id == printerId, cancellationToken))
        {
            return FiscalRefusal.Of(PosRefusal.NoReceiptPrinter);
        }

        var company = await db.CompanyProfile.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        if (company is null || company.Name.Length == 0 || company.Street.Length == 0 || company.PostalCode.Length == 0 || company.Town.Length == 0)
        {
            return FiscalRefusal.Of(PosRefusal.CompanyProfileIncomplete);
        }

        var uncategorized = await db.TaxRates.AsNoTracking().Where(r => r.IsActive && r.RksvCategory == null).OrderBy(r => r.Percentage)
            .Select(r => r.Percentage).ToListAsync(cancellationToken);
        if (uncategorized.Count > 0)
        {
            return FiscalRefusal.Of(
                PosRefusal.MissingRksvCategory,
                new Dictionary<string, object?> { ["names"] = uncategorized.Select(FiscalGate.PercentName).ToList() });
        }

        var scuRegistered = await db.FiscalSettings.AsNoTracking().Select(s => s.ScuRegisteredAt).FirstOrDefaultAsync(cancellationToken);
        return scuRegistered is null ? FiscalRefusal.Of("scuStepMissing") : null;
    }
}
