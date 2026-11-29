using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.SumUp;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>The result of <see cref="CardPaymentService.StartAsync"/>: a refusal (409 or 400), or the payment and whether this call created it.</summary>
internal sealed record CardStartOutcome(IResult? Refusal, CardPayment? Payment, bool Created);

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
    ILogger<CardPaymentService> logger)
{
    /// <summary>The minimum time between two SumUp lookups of one payment (research R4).</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(2);

    /// <summary>How long a <c>starting</c> row may wait for SumUp's answer to the checkout before it counts as lost (data-model "State machine").</summary>
    public static readonly TimeSpan StartingGrace = TimeSpan.FromSeconds(30);

    /// <summary>How long after its end a payment is still returned by <c>getCurrentCardPayment</c>.</summary>
    public static readonly TimeSpan RecentFor = TimeSpan.FromMinutes(10);

    /// <summary>The nominal time a payment may take before KILIAN gives up (research R10).</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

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
            return new CardStartOutcome(PosRefusal.Of(PosRefusal.IdConflict), null, false);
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
            return new CardStartOutcome(PosRefusal.Of(PosRefusal.NoCardTerminal), null, false);
        }

        if (!terminal.IsActive)
        {
            return new CardStartOutcome(PosRefusal.Of(PosRefusal.TerminalInactive), null, false);
        }

        if (!terminal.MenuLockActive)
        {
            return new CardStartOutcome(PosRefusal.Of(PosRefusal.MenuLockInactive), null, false);
        }

        var now = time.GetUtcNow();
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
            Deadline = now + Timeout,
            StartedById = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty,
            StartedByName = actor.DisplayName,
        };

        IResult? refusal = null;
        try
        {
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                refusal = null;
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

                // Register, then its state (the closing, reopening and deactivation take the same locks), then the card payment.
                if (await RegisterLedger.LockAsync(db, registerId, cancellationToken) is not { } locked)
                {
                    refusal = Preconditions.NotFound();
                    return;
                }

                if (!locked.Register.IsActive)
                {
                    refusal = PosRefusal.Of(PosRefusal.RegisterInactive);
                    return;
                }

                var day = await RegisterLedger.BeginDayAsync(db, locked.State, now, clock, cancellationToken);
                if (day.Refusal is { } dayRefusal)
                {
                    refusal = dayRefusal;
                    return;
                }

                if (await db.CardPayments.AnyAsync(p => p.RegisterId == registerId && Active.Contains(p.Status), cancellationToken))
                {
                    refusal = PosRefusal.Of(PosRefusal.CardPaymentRunning);
                    return;
                }

                if (await db.CardPayments.AnyAsync(p => p.TerminalId == terminal.Id && Active.Contains(p.Status), cancellationToken))
                {
                    refusal = PosRefusal.Of(PosRefusal.TerminalBusy);
                    return;
                }

                payment.DayId = day.Day!.Id;
                db.CardPayments.Add(payment);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            });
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
                return new CardStartOutcome(PosRefusal.Of(PosRefusal.CardPaymentRunning), null, false);
            }

            if (SqlErrors.IsUniqueViolation(exception, TerminalIndex))
            {
                return new CardStartOutcome(PosRefusal.Of(PosRefusal.TerminalBusy), null, false);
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
        return new CardStartOutcome(PosRefusal.Of(code), null, false);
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
        var claimed = await db.CardPayments
            .Where(p => p.Id == payment.Id && Active.Contains(p.Status) && (p.LastCheckedAt == null || p.LastCheckedAt <= due))
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.LastCheckedAt, now), cancellationToken);
        if (claimed == 0)
        {
            return await ReloadAsync(payment.Id, cancellationToken) ?? payment;
        }

        var readerId = await db.CardTerminals.AsNoTracking().Where(t => t.Id == payment.TerminalId).Select(t => t.ReaderId).FirstOrDefaultAsync(cancellationToken);
        if (readerId is null)
        {
            return await ReloadAsync(payment.Id, cancellationToken) ?? payment;
        }

        var checkout = await sumUp.GetCheckoutAsync(readerId, payment.CheckoutId, cancellationToken);
        if (!checkout.IsSuccess)
        {
            CardPaymentLog.LookupFailed(logger, payment.Id, nameof(SumUpOperation.GetCheckout), checkout.Failure!.Code);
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
                break;
        }

        return await ReloadAsync(payment.Id, cancellationToken) ?? payment;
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
            : new CardStartOutcome(PosRefusal.Of(PosRefusal.IdConflict), null, false);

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

        var progress = ProgressOf(status.Value!.State);
        await db.CardPayments
            .Where(p => p.Id == payment.Id && p.Status == CardPaymentStatus.Running)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.Progress, (CardPaymentProgress?)progress), cancellationToken);
    }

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
            cancellationToken,
            new CardPart(payment.Amount, payment.Id),
            RecordMode.CardSettled,
            new CardSettlement(payment.Id, payment.DayId, found.Value.Id, found.Value.TransactionCode));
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
