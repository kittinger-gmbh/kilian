using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Pos;
using Kilian.Api.Registers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kilian.Api.Fiscal;

/// <summary>
/// The monthly and yearly receipts that fall due (feature 012, T097; research R7, spec FR-037). They are special receipts of kind 7 (monthly) and 8 (yearly, December) without a business
/// day, with the next numbers of the register and one automatic print row each, recorded like a sale: <c>FiscalReceipts</c> <c>Pending</c>, a frozen <c>Normal</c> request and
/// <c>PendingCount</c>. <see cref="PeriodReceiptRule"/> decides which months are due; <c>LastPeriodReceiptMonth</c> moves with each receipt, in the same transaction.
/// <para>
/// Two entries: <see cref="RecordInTransactionAsync"/> runs inside a recorder's locked transaction (the gate calls it before every recording, the closing on the last day of a month), and
/// <see cref="RecordDueAsync"/> runs in a transaction of its own (a card payment's start, before the amount is sent to the terminal). Both keep the lock order
/// <c>Registers → RegisterStates → RegisterFiscalStates</c>. Nothing here calls out of the process; the doorbell and the print signals are the caller's (<see cref="FiscalNotifier"/>).
/// </para>
/// </summary>
internal static class PeriodReceipts
{
    /// <summary>
    /// Records what is due for <paramref name="registerId"/> at <paramref name="now"/> in a transaction of its own and returns what to tell <see cref="FiscalNotifier"/> after the
    /// commit (<c>null</c> when nothing was recorded). A register that is not in operation records nothing: the caller's own checks refuse it.
    /// </summary>
    public static async Task<FiscalNotice?> RecordDueAsync(KilianDbContext db, ShopClock clock, Guid registerId, DateTimeOffset now, CancellationToken cancellationToken) =>
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (await RegisterLedger.LockAsync(db, registerId, cancellationToken) is not { } locked)
            {
                return null;
            }

            var fiscalState = await db.LockAsync<RegisterFiscalState>(registerId, cancellationToken);
            var notice = await RecordInTransactionAsync(db, clock, locked.Register, locked.State, fiscalState, now, closingDay: false, cancellationToken);
            if (notice is null)
            {
                return null;
            }

            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return notice;
        });

    /// <summary>
    /// Adds the due receipts to the context of the caller's transaction (register, state and fiscal state locked, in that order); the caller saves. <c>null</c> when nothing is due, the
    /// register is not in operation, or there is no company data to snapshot.
    /// </summary>
    public static async Task<FiscalNotice?> RecordInTransactionAsync(
        KilianDbContext db,
        ShopClock clock,
        Register register,
        RegisterState state,
        RegisterFiscalState? fiscalState,
        DateTimeOffset now,
        bool closingDay,
        CancellationToken cancellationToken)
    {
        if (fiscalState is not { Status: RegisterFiscalStatus.InOperation } || register.FiscalQueueId is not { } queueId)
        {
            return null;
        }

        var startedAt = await db.RegisterTransactions.AsNoTracking()
            .Where(t => t.RegisterId == register.Id && t.Kind == TransactionKind.Start)
            .Select(t => (DateTimeOffset?)t.RecordedAt).FirstOrDefaultAsync(cancellationToken);
        var due = PeriodReceiptRule.Due(
            fiscalState.LastPeriodReceiptMonth,
            startedAt is { } start ? PeriodReceiptRule.FirstOfMonth(clock.Today(start)) : null,
            clock.Today(now),
            closingDay);
        if (due.Count == 0 || await FiscalGate.CurrentProfileVersionAsync(db, cancellationToken) is null)
        {
            return null;
        }

        var printIds = new List<Guid>();
        var count = 0;
        foreach (var month in due)
        {
            var booking = RegisterLedger.BookSpecial(state);
            var receipt = new RegisterTransaction
            {
                Id = Guid.CreateVersion7(),
                RegisterId = register.Id,
                Number = booking.Number,
                Kind = PeriodReceiptRule.IsYearly(month) ? TransactionKind.Yearly : TransactionKind.Monthly,
                DayId = null,
                RecordedAt = now,
                RecordedById = Guid.Empty,
                RecordedByName = "System",
                Amount = 0m,
                BalanceAfter = booking.BalanceAfter,
            };
            var recorded = await FiscalGate.RecordAsync(db, new GateEntry(fiscalState, CanSign: true, Refuse: true, Bypassed: null), register, receipt, [], autoPrint: true, NullLogger.Instance, cancellationToken);
            if (recorded.Refusal is not null)
            {
                state.LastNumber--;
                break;
            }

            db.RegisterTransactions.Add(receipt);
            fiscalState.LastPeriodReceiptMonth = month;
            count++;
            if (recorded.Notice?.PrintId is { } printId)
            {
                printIds.Add(printId);
            }
        }

        return count == 0 ? null : new FiscalNotice(queueId, null, printIds);
    }
}
