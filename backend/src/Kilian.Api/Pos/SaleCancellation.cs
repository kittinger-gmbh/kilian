using System.Globalization;
using Kilian.Api.Articles;
using Kilian.Api.Auth;
using Kilian.Api.Customers;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting;
using Kilian.Api.MovementReasons;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Kilian.Api.SumUp;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

internal static partial class SaleRecorder
{
    /// <summary>
    /// Cancels a whole sale (Storno; research R4/R8, FR-030a to FR-030f): one transaction in the lock order register, state, articles, location.
    /// A repeat of the cancellation id is answered with the stored cancellation. The cancellation is a new transaction on today's business day
    /// with the next number and the link <see cref="RegisterTransaction.CancelsTransactionId"/>; count, distributed discount and line total of
    /// every line and the tax totals are the original's negated (the line discount stays positive and applies with the sign of the count), and
    /// a <see cref="MovementType.Sale"/> movement with the reason "Storno" brings the stock back at the original's location (commission
    /// articles have no stock, feature 017). Deactivated
    /// articles do not block; an inactive location does. The unique filtered index on <c>CancelsTransactionId</c> is the last guard.
    /// </summary>
    public static async Task<SaleOutcome> CancelAsync(
        Guid registerId,
        Guid transactionId,
        Guid cancellationId,
        CurrentUser actor,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILogger logger,
        FiscalNotifier fiscal,
        CancellationToken cancellationToken,
        ISumUpClient? sumUp = null)
    {
        // A sale with a card part: the 010 checks and the refund row first (no SumUp call in a transaction), then SumUp, then the
        // cancellation and the status-guarded `succeeded` in one transaction (research R7).
        var outcome = await CancelCoreAsync(registerId, transactionId, cancellationId, actor, db, clock, time, logger, fiscal, false, cancellationToken);
        if (outcome.Refund is not { } refund)
        {
            return outcome;
        }

        var refunded = await CardRefundRunner.ExecuteAsync(refund, sumUp!, db, time, logger, cancellationToken);
        return refunded is { } code
            ? new SaleOutcome(PosRefusal.CardRefundFailedRefusal(code), null, false)
            : await CancelCoreAsync(registerId, transactionId, cancellationId, actor, db, clock, time, logger, fiscal, true, cancellationToken);
    }

    private static async Task<SaleOutcome> CancelCoreAsync(
        Guid registerId,
        Guid transactionId,
        Guid cancellationId,
        CurrentUser actor,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILogger logger,
        FiscalNotifier fiscal,
        bool refunded,
        CancellationToken cancellationToken)
    {
        PendingRefund? pendingFacts = null;
        var outcome = await db.InTransactionAsync(async transaction =>
        {
            pendingFacts = null;

            // 1. Register, then its state: everything below is serialised per register (research R3). Rows of the journal are immutable.
            if (await RegisterLedger.LockAsync(db, registerId, cancellationToken) is not { } locked)
            {
                return new SaleOutcome(DomainRefusal.NotFound(), null, false);
            }

            var (register, state) = (locked.Register, locked.State);

            // 2. A repeat (same id) is answered with the stored cancellation of this sale; any other use of the id is a conflict.
            var existing = await db.RegisterTransactions.AsNoTracking()
                .Where(t => t.Id == cancellationId).Select(t => new { t.RegisterId, t.Kind, t.CancelsTransactionId }).FirstOrDefaultAsync(cancellationToken);
            if (existing is not null)
            {
                return existing.RegisterId == registerId && existing.Kind == TransactionKind.Cancellation && existing.CancelsTransactionId == transactionId
                    ? new SaleOutcome(null, cancellationId, false)
                    : new SaleOutcome(PosRefusal.Refuse(PosRefusal.IdConflict), null, false);
            }

            // 3. The sale to cancel.
            var original = await db.RegisterTransactions.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == transactionId && t.RegisterId == registerId, cancellationToken);
            if (original is null)
            {
                return new SaleOutcome(DomainRefusal.NotFound(), null, false);
            }

            if (original.Kind == TransactionKind.Cancellation)
            {
                return new SaleOutcome(PosRefusal.Refuse(PosRefusal.IsCancellation), null, false);
            }

            if (original.Kind != TransactionKind.Sale)
            {
                return new SaleOutcome(PosRefusal.Refuse(PosRefusal.NotASale), null, false);
            }

            var cancelledBy = await db.RegisterTransactions.AsNoTracking().Where(t => t.CancelsTransactionId == transactionId)
                .Select(t => new { t.Id, t.Number }).FirstOrDefaultAsync(cancellationToken);
            if (cancelledBy is not null)
            {
                return new SaleOutcome(
                    PosRefusal.Refuse(
                        PosRefusal.AlreadyCancelled,
                        new Dictionary<string, object?> { ["cancellation"] = new Dictionary<string, object?> { ["id"] = cancelledBy.Id, ["number"] = cancelledBy.Number } }),
                    null,
                    false);
            }

            CardRefund? refund = null;
            if (original.CardAmount is not null)
            {
                // Feature 017, until phase 10: a line without a tax rate cannot be signed; say so before SumUp pays anything back.
                if (!refunded && await db.RegisterSaleLines.AsNoTracking().AnyAsync(l => l.TransactionId == transactionId && l.TaxRateId == null, cancellationToken))
                {
                    throw FiscalGate.CannotSignWithoutTaxRate($"Cancellation of transaction {transactionId}");
                }

                if (original.CardPaymentId is not { } cardPaymentId
                    || await db.CardPayments.AsNoTracking().Where(p => p.Id == cardPaymentId).Select(p => new { p.SumUpTransactionId, p.ClientTransactionId })
                        .FirstOrDefaultAsync(cancellationToken) is not { SumUpTransactionId: { } sumUpTransactionId } cardPayment)
                {
                    return new SaleOutcome(PosRefusal.CardRefundFailedRefusal("notRefundable"), null, false);
                }

                refund = await db.CardRefunds.AsNoTracking().FirstOrDefaultAsync(r => r.OriginalTransactionId == transactionId, cancellationToken);
                if (refund is not null && (refund.CancellationId != cancellationId && refund.Status != CardRefundStatus.Failed))
                {
                    // Another cancellation of this sale is refunding or has refunded it.
                    return new SaleOutcome(PosRefusal.Refuse(PosRefusal.AlreadyCancelled), null, false);
                }

                pendingFacts = new PendingRefund(refund?.Id ?? Guid.Empty, sumUpTransactionId!, cardPayment.ClientTransactionId, Resume: false);
            }

            if (!register.IsActive)
            {
                return new SaleOutcome(await FiscalGate.InactiveRefusalAsync(db, registerId, cancellationToken), null, false);
            }

            // Feature 012: the gate refuses before a card refund is asked for; once SumUp has refunded (second pass) the cancellation is recorded whatever the gate says.
            var now = time.GetUtcNow();
            var (gate, gateRefusal) = await FiscalGate.EnterAsync(db, register, state, now, clock, refuse: !refunded, cancellationToken);
            if (gateRefusal is not null)
            {
                return new SaleOutcome(gateRefusal, null, false);
            }

            // 4. The cancellation is recorded on today's day, whatever day the sale was on.
            var day = await RegisterLedger.BeginDayAsync(db, state, now, clock, cancellationToken);
            if (day.Refusal is { } dayRefusal)
            {
                return new SaleOutcome(dayRefusal, null, false);
            }

            // 5. Articles in id order (they are kept even when deactivated), then the location of the original sale's movement.
            var originalLines = await db.RegisterSaleLines.AsNoTracking().Where(l => l.TransactionId == transactionId)
                .OrderBy(l => l.Position).ToListAsync(cancellationToken);
            await db.LockIdsAsync<Article>(originalLines.Select(l => l.ArticleId).Distinct().ToList(), cancellationToken);
            var locationId = await db.StockMovements.AsNoTracking().Where(m => m.Id == original.StockMovementId)
                .Select(m => m.SourceLocationId).FirstAsync(cancellationToken) ?? register.LocationId;
            var location = await db.LockAsync<StockLocation>(locationId, cancellationToken);
            if (location is null || !location.IsActive)
            {
                return new SaleOutcome(
                    PosRefusal.Refuse(PosRefusal.LocationInactive, new Dictionary<string, object?> { ["location"] = location?.Name }),
                    null,
                    false);
            }

            // 6. The next number and the balance after paying the total back; below 0,00 is refused.
            var amount = -original.Amount;
            var cardAmount = -original.CardAmount;
            var booking = RegisterLedger.Book(state, cashEffect: amount, turnoverDelta: amount + (cardAmount ?? 0m));
            if (booking.Refusal is { } cashRefusal)
            {
                return new SaleOutcome(cashRefusal, null, false);
            }

            if (pendingFacts is not null && !refunded && refund is not { Status: CardRefundStatus.Succeeded })
            {
                // The checks passed; nothing of the cancellation is kept (no day, no number). Only the refund row, then SumUp is asked.
                db.ChangeTracker.Clear();
                var resume = refund is { Status: CardRefundStatus.Pending };
                var refundId = refund?.Id ?? Guid.CreateVersion7();
                if (refund is null)
                {
                    db.CardRefunds.Add(new CardRefund
                    {
                        Id = refundId,
                        OriginalTransactionId = transactionId,
                        CancellationId = cancellationId,
                        CardPaymentId = original.CardPaymentId!.Value,
                        Amount = original.CardAmount!.Value,
                        Status = CardRefundStatus.Pending,
                        RequestedAt = now,
                        RequestedById = Guid.TryParse(actor.Id, out var requester) ? requester : Guid.Empty,
                        RequestedByName = actor.DisplayName,
                    });
                    await db.SaveChangesAsync(cancellationToken);
                }
                else if (!resume)
                {
                    // A failed refund is retried with the new cancellation id.
                    var requestedById = Guid.TryParse(actor.Id, out var retrier) ? retrier : Guid.Empty;
                    await db.CardRefunds.Where(r => r.Id == refundId && r.Status == CardRefundStatus.Failed).ExecuteUpdateAsync(
                        set => set
                            .SetProperty(r => r.CancellationId, cancellationId)
                            .SetProperty(r => r.Status, CardRefundStatus.Pending)
                            .SetProperty(r => r.FailureCode, (string?)null)
                            .SetProperty(r => r.EndedAt, (DateTimeOffset?)null)
                            .SetProperty(r => r.RequestedAt, now)
                            .SetProperty(r => r.RequestedById, requestedById)
                            .SetProperty(r => r.RequestedByName, actor.DisplayName),
                        cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                return new SaleOutcome(null, null, false, Refund: pendingFacts with { RefundId = refundId, Resume = resume });
            }

            if (pendingFacts is not null)
            {
                if (refund is null || refund.CancellationId != cancellationId)
                {
                    return new SaleOutcome(PosRefusal.Refuse(PosRefusal.AlreadyCancelled), null, false);
                }

                if (refund.Status == CardRefundStatus.Failed)
                {
                    return new SaleOutcome(PosRefusal.CardRefundFailedRefusal(refund.FailureCode ?? "serviceUnavailable"), null, false);
                }
            }

            var movement = NewMovement(locationId, actor, now, MovementReason.ReversalId);
            var lines = CancellationLines(cancellationId, originalLines);
            movement.Lines.AddRange(MovementLinesOf(lines));

            var taxTotals = (await db.RegisterSaleTaxTotals.AsNoTracking().Where(t => t.TransactionId == transactionId).ToListAsync(cancellationToken))
                .Select(t => new RegisterSaleTaxTotal
                {
                    TransactionId = cancellationId,
                    TaxRateId = t.TaxRateId,
                    TaxRate = t.TaxRate,
                    Gross = -t.Gross,
                    Net = -t.Net,
                    Tax = -t.Tax,
                })
                .ToList();

            var cancellation = new RegisterTransaction
            {
                Id = cancellationId,
                RegisterId = registerId,
                Number = booking.Number,
                Kind = TransactionKind.Cancellation,
                DayId = day.Day!.Id,
                RecordedAt = now,
                RecordedById = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty,
                RecordedByName = actor.DisplayName,
                Amount = amount,
                BalanceAfter = booking.BalanceAfter,
                Subtotal = -original.Subtotal,
                CustomerId = original.CustomerId,
                CustomerDiscountLevelName = original.CustomerDiscountLevelName,
                CustomerDiscountPercent = original.CustomerDiscountPercent,
                CustomerDiscountAmount = original.CustomerDiscountAmount,
                DiscountKind = original.DiscountKind,
                DiscountValue = original.DiscountValue,
                DiscountAmount = original.DiscountAmount,
                Total = amount + (cardAmount ?? 0m),
                CardAmount = cardAmount,
                CardRefundId = refund?.Id,
                TurnoverAfter = booking.TurnoverAfter,
                CancelsTransactionId = transactionId,
                StockMovementId = movement.Id,
            };

            if (refund is { Status: CardRefundStatus.Pending })
            {
                // The status-guarded `succeeded` and the cancellation belong together (research R7).
                var succeededAt = now;
                var changed = await db.CardRefunds.Where(r => r.Id == refund.Id && r.Status == CardRefundStatus.Pending).ExecuteUpdateAsync(
                    set => set.SetProperty(r => r.Status, CardRefundStatus.Succeeded).SetProperty(r => r.EndedAt, succeededAt),
                    cancellationToken);
                if (changed == 0)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return new SaleOutcome(PosRefusal.Refuse(PosRefusal.AlreadyCancelled), null, false);
                }
            }

            var fiscalRecord = await FiscalGate.RecordAsync(db, gate, register, cancellation, lines, autoPrint: true, logger, cancellationToken);
            if (fiscalRecord.Refusal is { } fiscalRefusal)
            {
                return new SaleOutcome(fiscalRefusal, null, false);
            }

            db.StockMovements.Add(movement);
            var commissionArticleIds = (await LoadArticleFactsAsync(db, originalLines.Select(l => l.ArticleId).Distinct().ToList(), cancellationToken))
                .Values.Where(a => a.IsCommission).Select(a => a.Id).ToHashSet();
            db.StockEntries.AddRange(MovementLedger.ForSale(movement, commissionArticleIds));
            db.RegisterTransactions.Add(cancellation);
            db.RegisterSaleLines.AddRange(lines);
            db.RegisterSaleTaxTotals.AddRange(taxTotals);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SaleOutcome(null, cancellationId, true, booking.Number, lines.Count, Notice: fiscalRecord.Notice);
        }, cancellationToken);

        if (outcome.Refusal is { } refusal)
        {
            if (PosRefusal.CodeOf(refusal) is { } code)
            {
                PosLog.Refused(logger, registerId, code);
            }
        }
        else if (outcome.Created)
        {
            PosLog.Transaction(logger, registerId, outcome.Number, TransactionKind.Cancellation);
            PosLog.LineCount(logger, outcome.TransactionId!.Value, outcome.LineCount);
            await fiscal.NotifyAsync(outcome.Notice, cancellationToken);
        }

        return outcome;
    }

    /// <summary>The lines of a cancellation: the sale's lines with count, distributed discount and line total negated.</summary>
    internal static List<RegisterSaleLine> CancellationLines(Guid cancellationId, IReadOnlyList<RegisterSaleLine> originalLines) =>
        originalLines
            .Select(line => new RegisterSaleLine
            {
                TransactionId = cancellationId,
                Position = line.Position,
                ArticleId = line.ArticleId,
                ArticleName = line.ArticleName,
                Ean = line.Ean,
                Count = -line.Count,
                UnitPrice = line.UnitPrice,
                LineDiscount = line.LineDiscount,
                LineDiscountPercent = line.LineDiscountPercent,
                LineDiscountSource = line.LineDiscountSource,
                CustomerDiscountEligible = line.CustomerDiscountEligible,
                DistributedDiscount = -line.DistributedDiscount,
                LineTotal = -line.LineTotal,
                TaxRate = line.TaxRate,
                TaxRateId = line.TaxRateId,
                AccountId = line.AccountId,
            })
            .ToList();
}
