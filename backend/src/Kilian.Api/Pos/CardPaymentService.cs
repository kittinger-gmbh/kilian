using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.SumUp;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>The result of <see cref="CardPaymentService.StartAsync"/>: a refusal (409 or 400), or the payment and whether this call created it.</summary>
internal sealed record CardStartOutcome(DomainRefusal? Refusal, CardPayment? Payment, bool Created);

/// <summary>
/// The life of a card payment (feature 013, research R4, R5, R9): <see cref="StartAsync"/> checks the sale, writes the intent row, asks SumUp
/// for the checkout and records nothing yet; <see cref="RefreshAsync"/> follows SumUp (at most once per 2 s per payment) and, when SumUp says
/// <c>successful</c>, settles: the status-guarded <c>succeeded</c> and the sale (<see cref="SaleRecorder"/> in <see cref="RecordMode.CardSettled"/>)
/// happen in one transaction. No SumUp call runs inside a database transaction; every status change is a status-guarded update, so a poll,
/// the sweeper and a second replica never apply a transition twice.
/// </summary>
internal sealed class CardPaymentService(
    KilianDbContext db,
    ISumUpClient sumUp,
    ShopClock clock,
    TimeProvider time,
    CardPaymentTiming timing,
    Fiscal.FiscalNotifier fiscal,
    ILogger<CardPaymentService> logger)
{
    /// <summary>The minimum time between two SumUp lookups of one payment (research R4).</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(2);

    /// <summary>How long a <c>starting</c> row may wait for SumUp's answer to the checkout before it counts as lost (data-model "State machine").</summary>
    public static readonly TimeSpan StartingGrace = TimeSpan.FromSeconds(30);

    /// <summary>How long after its end a payment is still returned by <c>getCurrentCardPayment</c>.</summary>
    public static readonly TimeSpan RecentFor = TimeSpan.FromMinutes(10);

    /// <summary>The minimum time between two SumUp lookups of an <c>unclear</c> payment (research R10).</summary>
    public static readonly TimeSpan UnclearInterval = TimeSpan.FromSeconds(30);

    /// <summary>How long after the deadline KILIAN waits for SumUp's final status before the payment is <c>unclear</c> (research R10).</summary>
    public static readonly TimeSpan TimingOutWindow = TimeSpan.FromSeconds(20);

    private const string RegisterIndex = "UX_CardPayments_ActivePerRegister";
    private const string TerminalIndex = "UX_CardPayments_ActivePerTerminal";

    private static readonly CardPaymentStatus[] Active = CardPaymentStateMachine.ActiveStatuses;

    /// <summary>The validation of the cash part and the amount given against the total of the basket (data-model "Validation codes").</summary>
    public static IReadOnlyDictionary<string, string[]> ValidateCash(decimal total, decimal? cashPart, decimal? given)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (total <= 0m)
        {
            errors["sale.lines"] = ["totalNotPositive"];
            return errors;
        }

        if (cashPart is not { } part)
        {
            errors["cashPart"] = ["required"];
            return errors;
        }

        if (part < 0m)
        {
            errors["cashPart"] = ["negative"];
        }
        else if (decimal.Round(part, 2) != part)
        {
            errors["cashPart"] = ["tooManyDecimals"];
        }
        else if (part >= total)
        {
            errors["cashPart"] = ["notBelowTotal"];
        }

        if (given is { } handedOver && !errors.ContainsKey("cashPart"))
        {
            if (part == 0m)
            {
                errors["given"] = ["notAllowed"];
            }
            else if (handedOver < part)
            {
                errors["given"] = ["belowCashPart"];
            }
        }

        return errors;
    }

    /// <summary>
    /// Starts a payment for a validated request. A repeat of the sale id answers the stored payment (not created). Refusals: the 010 refusals
    /// of <see cref="SaleRecorder.CheckAsync"/>, the card refusals (terminal missing, deactivated, lock off), <c>cardPaymentRunning</c> and
    /// <c>terminalBusy</c> (also from the unique indexes), and what SumUp answers to the checkout (the row then ends <c>failed</c>).
    /// </summary>
    public async Task<CardStartOutcome> StartAsync(Guid registerId, CardPaymentStart start, CurrentUser actor, CancellationToken cancellationToken)
    {
        var input = start.Sale!;
        var cashPart = start.CashPart!.Value;
        if (await db.CardPayments.AsNoTracking().FirstOrDefaultAsync(p => p.SaleId == input.Id, cancellationToken) is { } existing)
        {
            return ExistingOrConflict(registerId, existing);
        }

        if (await db.RegisterTransactions.AsNoTracking().AnyAsync(t => t.Id == input.Id, cancellationToken))
        {
            return new CardStartOutcome(PosRefusal.Refuse(PosRefusal.IdConflict), null, false);
        }

        var check = await SaleRecorder.CheckAsync(registerId, input, db, clock, time, cancellationToken);
        if (check.Refusal is { } checkRefusal)
        {
            return new CardStartOutcome(checkRefusal, null, false);
        }

        var register = await db.Registers.AsNoTracking().FirstAsync(r => r.Id == registerId, cancellationToken);
        var terminal = register.CardTerminalId is { } terminalId
            ? await db.CardTerminals.AsNoTracking().FirstOrDefaultAsync(t => t.Id == terminalId, cancellationToken)
            : null;
        if (terminal is null)
        {
            return new CardStartOutcome(PosRefusal.Refuse(PosRefusal.NoCardTerminal), null, false);
        }

        if (!terminal.IsActive)
        {
            return new CardStartOutcome(PosRefusal.Refuse(PosRefusal.TerminalInactive), null, false);
        }

        if (CardTerminals.CardTerminalStatusService.BlocksPayments(terminal))
        {
            return new CardStartOutcome(PosRefusal.Refuse(PosRefusal.MenuLockInactive), null, false);
        }

        var now = time.GetUtcNow();

        // Feature 012 (research R7, R22, spec FR-037): a monthly or yearly receipt that is due is recorded in its own locked transaction before the row below and before the amount
        // is sent (the only write ahead of the payment).
        await fiscal.NotifyAsync(await Fiscal.PeriodReceipts.RecordDueAsync(db, clock, registerId, now, cancellationToken), cancellationToken);

        var payment = new CardPayment
        {
            RegisterId = registerId,
            TerminalId = terminal.Id,
            TerminalName = terminal.Name,
            SaleId = input.Id,
            SaleRequest = new CardPaymentRequest(input with { PaymentMethod = null, Given = null }, cashPart, start.Given).ToJson(),
            Total = check.Total,
            CashPart = cashPart,
            Amount = check.Total - cashPart,
            Status = CardPaymentStatus.Starting,
            StartedAt = now,
            Deadline = now + timing.Timeout,
            StartedById = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty,
            StartedByName = actor.DisplayName,
        };

        DomainRefusal? refusal = null;
        try
        {
            await db.InTransactionAsync(async transaction =>
            {
                refusal = null;

                // Register, then its state (the closing, reopening and deactivation take the same locks), then the card payment.
                if (await RegisterLedger.LockAsync(db, registerId, cancellationToken) is not { } locked)
                {
                    refusal = DomainRefusal.NotFound();
                    return false;
                }

                if (!locked.Register.IsActive)
                {
                    refusal = await Fiscal.FiscalGate.InactiveRefusalAsync(db, registerId, cancellationToken);
                    return false;
                }

                // The day rules are applied, but no day is begun: a refused payment must leave nothing behind (the sale begins today's day when it settles).
                var (dayId, dayRefusal) = await RegisterLedger.PeekDayAsync(db, locked.State, now, clock, cancellationToken);
                if (dayRefusal is not null)
                {
                    refusal = dayRefusal;
                    return false;
                }

                if (await db.CardPayments.AnyAsync(p => p.RegisterId == registerId && Active.Contains(p.Status), cancellationToken))
                {
                    refusal = PosRefusal.Refuse(PosRefusal.CardPaymentRunning);
                    return false;
                }

                if (await db.CardPayments.AnyAsync(p => p.TerminalId == terminal.Id && Active.Contains(p.Status), cancellationToken))
                {
                    refusal = PosRefusal.Refuse(PosRefusal.TerminalBusy);
                    return false;
                }

                payment.DayId = dayId;
                db.CardPayments.Add(payment);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return true;
            }, cancellationToken);
        }
        catch (DbUpdateException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            if (await db.CardPayments.AsNoTracking().FirstOrDefaultAsync(p => p.SaleId == input.Id, cancellationToken) is { } raced)
            {
                return ExistingOrConflict(registerId, raced);
            }

            if (SqlErrors.IsUniqueViolation(exception, RegisterIndex))
            {
                return new CardStartOutcome(PosRefusal.Refuse(PosRefusal.CardPaymentRunning), null, false);
            }

            if (SqlErrors.IsUniqueViolation(exception, TerminalIndex))
            {
                return new CardStartOutcome(PosRefusal.Refuse(PosRefusal.TerminalBusy), null, false);
            }

            throw;
        }

        db.ChangeTracker.Clear();
        if (refusal is not null)
        {
            return new CardStartOutcome(refusal, null, false);
        }

        // SumUp is asked outside any transaction; the row is committed as "starting" so a crash here leaves a trace the sweeper resolves.
        var created = await sumUp.CreateCheckoutAsync(
            terminal.ReaderId,
            new CheckoutRequest(MinorUnits.ToCents(payment.Amount), $"KILIAN {register.Name} #{payment.Id}", payment.Id.ToString()),
            cancellationToken);
        if (created.IsSuccess)
        {
            var checkout = created.Value!;
            await db.CardPayments
                .Where(p => p.Id == payment.Id && p.Status == CardPaymentStatus.Starting)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(p => p.Status, CardPaymentStatus.Running)
                        .SetProperty(p => p.CheckoutId, checkout.CheckoutId)
                        .SetProperty(p => p.ClientTransactionId, checkout.ClientTransactionId),
                    cancellationToken);
            var running = await db.CardPayments.AsNoTracking().FirstAsync(p => p.Id == payment.Id, cancellationToken);
            CardPaymentLog.Started(logger, running.Id, registerId, running.TerminalId, running.Amount, CardPaymentResponse.StatusName(running.Status), 0);
            return new CardStartOutcome(null, running, true);
        }

        var code = created.Failure!.Code is PosRefusal.TerminalOffline or PosRefusal.TerminalBusy or PosRefusal.Configuration
            ? created.Failure.Code
            : PosRefusal.ServiceUnavailable;
        await db.CardPayments
            .Where(p => p.Id == payment.Id && p.Status == CardPaymentStatus.Starting)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(p => p.Status, CardPaymentStatus.Failed)
                    .SetProperty(p => p.FailureCode, code)
                    .SetProperty(p => p.EndedAt, time.GetUtcNow()),
                cancellationToken);
        CardPaymentLog.Started(logger, payment.Id, registerId, payment.TerminalId, payment.Amount, "failed:" + code, 0);
        return new CardStartOutcome(PosRefusal.Refuse(code), null, false);
    }

    /// <summary>
    /// The register's active payment, or the latest one that ended in the last 10 minutes, refreshed from SumUp; <c>null</c> when there is none.
    /// </summary>
    public async Task<CardPayment?> CurrentAsync(Guid registerId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var recent = now - RecentFor;
        var payment = await db.CardPayments.AsNoTracking()
            .Where(p => p.RegisterId == registerId && (Active.Contains(p.Status) || p.EndedAt >= recent))
            .OrderByDescending(p => p.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);
        return payment is not null && CardPaymentStateMachine.IsActive(payment.Status)
            ? await RefreshAsync(payment, cancellationToken)
            : payment;
    }

    /// <summary>
    /// Follows SumUp for an active payment and applies what it reports; returns the payment as stored afterwards. Does nothing (no SumUp
    /// call) within 2 seconds of the last lookup: the lookup slot is claimed with a guarded update, so concurrent callers ask SumUp once.
    /// A <c>starting</c> payment is left to <see cref="ResolveStaleStartAsync"/>.
    /// </summary>
    public async Task<CardPayment> RefreshAsync(CardPayment payment, CancellationToken cancellationToken)
    {
        if (payment.Status is not (CardPaymentStatus.Running or CardPaymentStatus.TimingOut or CardPaymentStatus.Unclear)
            || payment.CheckoutId is null
            || payment.TerminalId is null)
        {
            return payment;
        }

        var now = time.GetUtcNow();
        var due = now - CheckInterval;
        var dueUnclear = now - UnclearInterval;
        var claimed = await db.CardPayments
            .Where(p => p.Id == payment.Id && Active.Contains(p.Status) && (p.LastCheckedAt == null
                || (p.Status != CardPaymentStatus.Unclear && p.LastCheckedAt <= due)
                || (p.Status == CardPaymentStatus.Unclear && p.LastCheckedAt <= dueUnclear)))
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.LastCheckedAt, now), cancellationToken);
        if (claimed == 0)
        {
            return await ReloadAsync(payment.Id, cancellationToken) ?? payment;
        }

        // The caller's copy may be seconds old: decide on what is stored now (status, abort request).
        if (await ReloadAsync(payment.Id, cancellationToken) is not { } current || !CardPaymentStateMachine.IsActive(current.Status))
        {
            return await ReloadAsync(payment.Id, cancellationToken) ?? payment;
        }

        payment = current;
        var readerId = await db.CardTerminals.AsNoTracking().Where(t => t.Id == payment.TerminalId).Select(t => t.ReaderId).FirstOrDefaultAsync(cancellationToken);
        if (readerId is null)
        {
            return payment;
        }

        var checkout = await sumUp.GetCheckoutAsync(readerId, payment.CheckoutId!, cancellationToken);
        if (!checkout.IsSuccess)
        {
            CardPaymentLog.LookupFailed(logger, payment.Id, nameof(SumUpOperation.GetCheckout), checkout.Failure!.Code);
            await ApplyClockAsync(payment, readerId, now, cancellationToken);
            return await ReloadAsync(payment.Id, cancellationToken) ?? payment;
        }

        var state = checkout.Value!;
        switch (state.Status)
        {
            case SumUpCheckoutStatus.Successful:
                await SettleAsync(payment, state, cancellationToken);
                break;
            case SumUpCheckoutStatus.Failed:
                await EndAsync(payment, CardPaymentEvent.Failed, state.PaymentFailureReason, cancellationToken);
                break;
            case SumUpCheckoutStatus.Cancelled:
                await EndAsync(payment, CardPaymentEvent.Cancelled, null, cancellationToken);
                break;
            default:
                await StoreProgressAsync(payment, readerId, cancellationToken);
                await ApplyClockAsync(payment, readerId, now, cancellationToken);
                break;
        }

        return await ReloadAsync(payment.Id, cancellationToken) ?? payment;
    }

    /// <summary>
    /// The time-driven transitions (research R10), applied when SumUp has no final status: a <c>running</c> payment past its deadline becomes
    /// <c>timingOut</c> and the terminal is told to terminate (an error is ignored); a <c>timingOut</c> payment whose 20 s window elapsed becomes
    /// <c>unclear</c>. One step per call, so the lookup after the terminate still gets its chance to find the final status.
    /// </summary>
    private async Task ApplyClockAsync(CardPayment payment, string readerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (payment.Status == CardPaymentStatus.Running && now >= payment.Deadline)
        {
            var next = CardPaymentStateMachine.Next(payment.Status, CardPaymentEvent.DeadlinePassed, payment.AbortRequestedAt is not null);
            var moved = await db.CardPayments
                .Where(p => p.Id == payment.Id && p.Status == CardPaymentStatus.Running)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.Status, next), cancellationToken);
            if (moved > 0)
            {
                CardPaymentLog.TimingOut(logger, payment.Id, payment.RegisterId, payment.TerminalId);
                var terminated = await sumUp.TerminateAsync(readerId, cancellationToken);
                if (!terminated.IsSuccess)
                {
                    CardPaymentLog.LookupFailed(logger, payment.Id, nameof(SumUpOperation.Terminate), terminated.Failure!.Code);
                }
            }
        }
        else if (payment.Status == CardPaymentStatus.TimingOut && now >= payment.Deadline + TimingOutWindow)
        {
            var next = CardPaymentStateMachine.Next(payment.Status, CardPaymentEvent.WindowElapsed, payment.AbortRequestedAt is not null);
            var moved = await db.CardPayments
                .Where(p => p.Id == payment.Id && p.Status == CardPaymentStatus.TimingOut)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.Status, next).SetProperty(p => p.Progress, (CardPaymentProgress?)null), cancellationToken);
            if (moved > 0)
            {
                CardPaymentLog.Unclear(logger, payment.Id, payment.RegisterId, payment.TerminalId, payment.Amount);
            }
        }
    }

    /// <summary>The register's active payment as stored, without asking SumUp; <c>null</c> when there is none.</summary>
    public Task<CardPayment?> ActiveAsync(Guid registerId, CancellationToken cancellationToken) =>
        db.CardPayments.AsNoTracking()
            .Where(p => p.RegisterId == registerId && Active.Contains(p.Status))
            .OrderByDescending(p => p.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// "Zahlung abbrechen" (FR-027): only a <c>running</c> or <c>timingOut</c> payment whose terminal is still waiting for card, PIN or signature can
    /// be aborted (<c>abortNotPossible</c> otherwise, nothing is sent). The abort request is a status-guarded update, then the terminal is told to
    /// terminate; the status stays until SumUp confirms, and a <c>successful</c> from SumUp still wins. A payment that ended meanwhile is
    /// <c>noCardPayment</c>.
    /// </summary>
    public async Task<CardStartOutcome> AbortAsync(CardPayment payment, CancellationToken cancellationToken)
    {
        var notPossible = new CardStartOutcome(PosRefusal.Refuse(PosRefusal.AbortNotPossible), null, false);
        if (payment.Status is not (CardPaymentStatus.Running or CardPaymentStatus.TimingOut) || payment.CheckoutId is null || payment.TerminalId is null)
        {
            return notPossible;
        }

        var readerId = await db.CardTerminals.AsNoTracking().Where(t => t.Id == payment.TerminalId).Select(t => t.ReaderId).FirstOrDefaultAsync(cancellationToken);
        if (readerId is null)
        {
            return notPossible;
        }

        // The state the screen last saw can be a second old: ask the reader. If it cannot be asked, the stored progress decides.
        var reader = await sumUp.GetStatusAsync(readerId, cancellationToken);
        var progress = reader.IsSuccess ? ProgressOf(reader.Value!.State) : payment.Progress;
        if (reader.IsSuccess)
        {
            await StoreProgressAsync(payment, progress!.Value, cancellationToken);
        }

        if (progress == CardPaymentProgress.Processing)
        {
            return notPossible;
        }

        var now = time.GetUtcNow();
        var requested = await db.CardPayments
            .Where(p => p.Id == payment.Id && (p.Status == CardPaymentStatus.Running || p.Status == CardPaymentStatus.TimingOut) && p.AbortRequestedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.AbortRequestedAt, (DateTimeOffset?)now), cancellationToken);
        var current = await ReloadAsync(payment.Id, cancellationToken);
        if (current is null || !CardPaymentStateMachine.IsActive(current.Status))
        {
            return new CardStartOutcome(PosRefusal.Refuse(PosRefusal.NoCardPayment), null, false);
        }

        if (requested > 0)
        {
            CardPaymentLog.AbortRequested(logger, payment.Id, payment.RegisterId);
        }

        var terminated = await sumUp.TerminateAsync(readerId, cancellationToken);
        if (!terminated.IsSuccess)
        {
            CardPaymentLog.LookupFailed(logger, payment.Id, nameof(SumUpOperation.Terminate), terminated.Failure!.Code);
        }

        return new CardStartOutcome(null, current, false);
    }

    /// <summary>True when an Admin may resolve the payment: <c>unclear</c> and started at least 5 minutes ago.</summary>
    public bool CanResolve(CardPayment payment) =>
        payment.Status == CardPaymentStatus.Unclear && time.GetUtcNow() - payment.StartedAt >= CardPaymentResponse.ResolvableAfter;

    /// <summary>
    /// An Admin resolves an <c>unclear</c> payment (FR-020): SumUp is asked once more first. <c>successful</c> settles it and records the sale;
    /// otherwise the status-guarded update ends it <c>resolvedFailed</c> with the resolver and the time. SumUp not answering is
    /// <c>serviceUnavailable</c> (an Admin must not resolve blind); a payment that is no longer unclear is <c>notUnclear</c> (or returned as it
    /// is when it was settled meanwhile).
    /// </summary>
    public async Task<CardStartOutcome> ResolveAsync(CardPayment payment, CurrentUser actor, CancellationToken cancellationToken)
    {
        var unavailable = new CardStartOutcome(PosRefusal.Refuse(PosRefusal.ServiceUnavailable), null, false);
        var readerId = payment.TerminalId is null || payment.CheckoutId is null
            ? null
            : await db.CardTerminals.AsNoTracking().Where(t => t.Id == payment.TerminalId).Select(t => t.ReaderId).FirstOrDefaultAsync(cancellationToken);
        if (readerId is null)
        {
            return unavailable;
        }

        var checkout = await sumUp.GetCheckoutAsync(readerId, payment.CheckoutId!, cancellationToken);
        if (!checkout.IsSuccess)
        {
            CardPaymentLog.LookupFailed(logger, payment.Id, nameof(SumUpOperation.GetCheckout), checkout.Failure!.Code);
            return unavailable;
        }

        var state = checkout.Value!;
        if (state.Status == SumUpCheckoutStatus.Successful)
        {
            await SettleAsync(payment, state, cancellationToken);
            var settled = await ReloadAsync(payment.Id, cancellationToken);
            if (settled?.Status == CardPaymentStatus.Succeeded)
            {
                return new CardStartOutcome(null, settled, false);
            }

            // Successful but not recorded: only an amount that differs from the request may be resolved by hand; a transaction SumUp does not
            // name yet is retried.
            if (state.TotalAmount is not { } reported || reported == payment.Amount)
            {
                return unavailable;
            }
        }

        var now = time.GetUtcNow();
        var resolver = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty;
        var changed = await db.CardPayments
            .Where(p => p.Id == payment.Id && p.Status == CardPaymentStatus.Unclear)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(p => p.Status, CardPaymentStatus.ResolvedFailed)
                    .SetProperty(p => p.Progress, (CardPaymentProgress?)null)
                    .SetProperty(p => p.FailureCode, "resolvedFailed")
                    .SetProperty(p => p.ResolvedById, (Guid?)resolver)
                    .SetProperty(p => p.ResolvedByName, actor.DisplayName)
                    .SetProperty(p => p.ResolvedAt, (DateTimeOffset?)now)
                    .SetProperty(p => p.EndedAt, (DateTimeOffset?)now),
                cancellationToken);
        var current = await ReloadAsync(payment.Id, cancellationToken);
        if (changed > 0)
        {
            CardPaymentLog.ResolvedFailed(logger, payment.Id, payment.RegisterId, resolver);
            CardPaymentLog.Settled(logger, payment.Id, payment.RegisterId, payment.TerminalId, payment.Amount, CardPaymentResponse.StatusName(CardPaymentStatus.ResolvedFailed), (long)(now - payment.StartedAt).TotalMilliseconds);
            return new CardStartOutcome(null, current, false);
        }

        return current?.Status == CardPaymentStatus.Succeeded
            ? new CardStartOutcome(null, current, false)
            : new CardStartOutcome(PosRefusal.Refuse(PosRefusal.NotUnclear), null, false);
    }

    /// <summary>
    /// A <c>starting</c> row older than 30 seconds without a checkout id (a crash during the create call) ends <c>failed</c> with
    /// <c>serviceUnavailable</c>. Returns whether this call changed it.
    /// </summary>
    public async Task<bool> ResolveStaleStartAsync(CardPayment payment, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        if (payment.Status != CardPaymentStatus.Starting || now - payment.StartedAt < StartingGrace)
        {
            return false;
        }

        var changed = await db.CardPayments
            .Where(p => p.Id == payment.Id && p.Status == CardPaymentStatus.Starting && p.CheckoutId == null)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(p => p.Status, CardPaymentStatus.Failed)
                    .SetProperty(p => p.FailureCode, PosRefusal.ServiceUnavailable)
                    .SetProperty(p => p.EndedAt, now),
                cancellationToken);
        if (changed > 0)
        {
            CardPaymentLog.Settled(logger, payment.Id, payment.RegisterId, payment.TerminalId, payment.Amount, "failed:" + PosRefusal.ServiceUnavailable, (long)(now - payment.StartedAt).TotalMilliseconds);
        }

        return changed > 0;
    }

    private static CardStartOutcome ExistingOrConflict(Guid registerId, CardPayment existing) =>
        existing.RegisterId == registerId
            ? new CardStartOutcome(null, existing, false)
            : new CardStartOutcome(PosRefusal.Refuse(PosRefusal.IdConflict), null, false);

    private Task<CardPayment?> ReloadAsync(Guid id, CancellationToken cancellationToken) =>
        db.CardPayments.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    private async Task StoreProgressAsync(CardPayment payment, string readerId, CancellationToken cancellationToken)
    {
        if (payment.Status != CardPaymentStatus.Running)
        {
            return;
        }

        var status = await sumUp.GetStatusAsync(readerId, cancellationToken);
        if (!status.IsSuccess)
        {
            CardPaymentLog.LookupFailed(logger, payment.Id, nameof(SumUpOperation.GetStatus), status.Failure!.Code);
            return;
        }

        await StoreProgressAsync(payment, ProgressOf(status.Value!.State), cancellationToken);
    }

    private Task<int> StoreProgressAsync(CardPayment payment, CardPaymentProgress progress, CancellationToken cancellationToken) =>
        db.CardPayments
            .Where(p => p.Id == payment.Id && p.Status == CardPaymentStatus.Running)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.Progress, (CardPaymentProgress?)progress), cancellationToken);

    /// <summary>The reader state mapped to a progress (contracts/sumup.md): anything else while a checkout runs is <c>processing</c>.</summary>
    internal static CardPaymentProgress ProgressOf(string? state) => state?.ToUpperInvariant() switch
    {
        "WAITING_FOR_CARD" or "SELECTING_TIP" => CardPaymentProgress.WaitingForCard,
        "WAITING_FOR_PIN" => CardPaymentProgress.WaitingForPin,
        "WAITING_FOR_SIGNATURE" => CardPaymentProgress.WaitingForSignature,
        _ => CardPaymentProgress.Processing,
    };

    private async Task EndAsync(CardPayment payment, CardPaymentEvent e, string? reason, CancellationToken cancellationToken)
    {
        var abortRequested = payment.AbortRequestedAt is not null;
        var next = CardPaymentStateMachine.Next(payment.Status, e, abortRequested);
        if (next == payment.Status)
        {
            return;
        }

        var code = next switch
        {
            CardPaymentStatus.Aborted => "aborted",
            CardPaymentStatus.TimedOut => "timedOut",
            _ when e == CardPaymentEvent.Cancelled => "aborted",
            _ => "declined",
        };
        var now = time.GetUtcNow();
        var changed = await db.CardPayments
            .Where(p => p.Id == payment.Id && p.Status == payment.Status)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(p => p.Status, next)
                    .SetProperty(p => p.Progress, (CardPaymentProgress?)null)
                    .SetProperty(p => p.FailureCode, code)
                    .SetProperty(p => p.EndedAt, now),
                cancellationToken);
        if (changed > 0)
        {
            CardPaymentLog.Declined(logger, payment.Id, reason);
            CardPaymentLog.Settled(logger, payment.Id, payment.RegisterId, payment.TerminalId, payment.Amount, CardPaymentResponse.StatusName(next), (long)(now - payment.StartedAt).TotalMilliseconds);
        }
    }

    private async Task SettleAsync(CardPayment payment, SumUpCheckoutState state, CancellationToken cancellationToken)
    {
        // FR-029: never record a sale for another amount than the one that was requested; an Admin looks at it.
        if (state.TotalAmount is { } reported && reported != payment.Amount)
        {
            var moved = await db.CardPayments
                .Where(p => p.Id == payment.Id && (p.Status == CardPaymentStatus.Starting || p.Status == CardPaymentStatus.Running || p.Status == CardPaymentStatus.TimingOut))
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.Status, CardPaymentStatus.Unclear), cancellationToken);
            if (moved > 0)
            {
                CardPaymentLog.AmountMismatch(logger, payment.Id, payment.Amount, reported);
            }

            return;
        }

        var found = await sumUp.FindTransactionAsync(payment.ClientTransactionId ?? string.Empty, cancellationToken);
        if (!found.IsSuccess || found.Value is null)
        {
            // The checkout is successful but SumUp has no transaction to name yet: the next lookup tries again.
            CardPaymentLog.LookupFailed(logger, payment.Id, nameof(SumUpOperation.FindTransaction), found.Failure?.Code ?? "notFound");
            return;
        }

        var stored = CardPaymentRequest.Read(payment.SaleRequest);
        var actor = new CurrentUser(payment.StartedById.ToString(), payment.StartedByName, null, []);
        var outcome = await SaleRecorder.RecordAsync(
            payment.RegisterId,
            stored.Sale with { Given = stored.Given },
            actor,
            db,
            clock,
            time,
            logger,
            fiscal,
            cancellationToken,
            new CardPart(payment.Amount, payment.Id),
            RecordMode.CardSettled,
            new CardSettlement(payment.Id, payment.DayId, found.Value.Id, found.Value.TransactionCode, found.Value.CardType, found.Value.CardLast4));
        if (outcome.Refusal is { } refusal)
        {
            CardPaymentLog.SettleFailed(logger, payment.Id, payment.RegisterId, PosRefusal.CodeOf(refusal) ?? "unknown");
            return;
        }

        if (outcome.Created)
        {
            var now = time.GetUtcNow();
            CardPaymentLog.Settled(logger, payment.Id, payment.RegisterId, payment.TerminalId, payment.Amount, CardPaymentResponse.StatusName(CardPaymentStatus.Succeeded), (long)(now - payment.StartedAt).TotalMilliseconds);
        }
    }
}
