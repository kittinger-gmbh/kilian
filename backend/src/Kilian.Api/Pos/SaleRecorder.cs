using System.Globalization;
using Kilian.Api.Articles;
using Kilian.Api.Auth;
using Kilian.Api.Customers;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.MovementReasons;
using Kilian.Api.Stock;
using Kilian.Api.StockLocations;
using Kilian.Api.SumUp;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>The result of <see cref="SaleRecorder.RecordAsync"/>: a refusal, or the id of the stored sale and whether this call created it.</summary>
internal sealed record SaleOutcome(DomainRefusal? Refusal, Guid? TransactionId, bool Created, int Number = 0, int LineCount = 0, PendingRefund? Refund = null);

/// <summary>A card refund that SumUp still has to be asked for (feature 013 R7): the row, the SumUp transaction, and whether the row is a resume (ask for the transaction first).</summary>
internal sealed record PendingRefund(Guid RefundId, string SumUpTransactionId, string? ClientTransactionId, bool Resume);

/// <summary>The card part of a sale (feature 013): the amount paid by card and the card payment that paid it.</summary>
internal sealed record CardPart(decimal Amount, Guid CardPaymentId);

/// <summary>How <see cref="SaleRecorder.RecordAsync"/> treats the sale (feature 013, research R5).</summary>
internal enum RecordMode
{
    /// <summary>A sale of the till: every refusal of 010 FR-028 applies.</summary>
    Normal,

    /// <summary>
    /// The sale of a card payment that SumUp reported successful: the money is taken, so no refusal applies except idempotency (FR-025). The
    /// sale is recorded on the business day of the payment and the payment moves to <c>succeeded</c> in the same transaction.
    /// </summary>
    CardSettled,
}

/// <summary>What <see cref="RecordMode.CardSettled"/> needs: the payment to settle, its day, and the SumUp identifiers to store on it.</summary>
internal sealed record CardSettlement(Guid CardPaymentId, Guid? DayId, string? SumUpTransactionId, string? TransactionCode);

/// <summary>
/// The read-only result of <see cref="SaleRecorder.CheckAsync"/>: a refusal, or the total of the basket and the day the sale would be
/// recorded on (<see cref="DayId"/> is <c>null</c> when that day does not exist yet).
/// </summary>
internal sealed record SaleCheck(DomainRefusal? Refusal, decimal Total, Guid? DayId);

/// <summary>
/// Finalizes a basket as a sale (research R6 to R8): one transaction inside the execution strategy (a deadlock runs it again), idempotent by
/// the client's transaction id, in the lock order register, state, articles (by id), location. The server recomputes every amount with
/// <see cref="PosMath"/> and ignores totals of the client; it stores the transaction, its lines (with name, EAN, tax rate and account copied),
/// the tax totals, one finalized <see cref="MovementType.Sale"/> movement with its ledger rows, and moves balance, turnover and number.
/// No call to another system happens inside the transaction (research R15, constraint 1).
/// </summary>
internal static class SaleRecorder
{
    private sealed record ArticleFacts(Guid Id, string Name, bool IsActive, Guid AccountId, Guid TaxRateId, decimal TaxPercentage);

    /// <summary>
    /// The validation of <c>given</c> against the discounted total (data-model "Validation codes": <c>belowTotal</c>, <c>notAllowed</c>). The
    /// discount itself is checked by <see cref="SaleDocument.Validate"/> (T119). Pure; call it with a request that passed that validation.
    /// Empty when there is no discount or no given amount.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> ValidateDiscount(SaleInput input)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (input.Discount is not { } discount || input.Lines is not { Count: > 0 } lines)
        {
            return errors;
        }

        var subtotal = lines.Sum(SaleDocument.LineTotalOf);
        if (input.Given is { } given)
        {
            var total = subtotal - DiscountAmount(discount, subtotal);
            if (total <= 0m)
            {
                errors["given"] = ["notAllowed"];
            }
            else if (given < total)
            {
                errors["given"] = ["belowTotal"];
            }
        }

        return errors;
    }

    /// <summary>The total of a valid basket after the transaction discount: what <see cref="RecordAsync"/> stores as <c>Total</c>.</summary>
    public static decimal TotalOf(SaleInput input)
    {
        var subtotal = input.Lines!.Sum(SaleDocument.LineTotalOf);
        return subtotal - (input.Discount is { } discount ? DiscountAmount(discount, subtotal) : 0m);
    }

    /// <summary>
    /// The read-only half of <see cref="RecordAsync"/> (feature 013 start): the register exists and is active, the day rules allow a sale now
    /// (no day is created), every article exists and is active. Takes no lock and writes nothing; the answer can be outdated a moment later,
    /// which is fine because the payment start repeats the register and day rules under the lock and the settled sale is never refused.
    /// </summary>
    public static async Task<SaleCheck> CheckAsync(
        Guid registerId,
        SaleInput input,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var register = await db.Registers.AsNoTracking().FirstOrDefaultAsync(r => r.Id == registerId, cancellationToken);
        var state = await db.RegisterStates.AsNoTracking().FirstOrDefaultAsync(r => r.RegisterId == registerId, cancellationToken);
        if (register is null || state is null)
        {
            return new SaleCheck(DomainRefusal.NotFound(), 0m, null);
        }

        if (!register.IsActive)
        {
            return new SaleCheck(PosRefusal.Refuse(PosRefusal.RegisterInactive), 0m, null);
        }

        DateOnly? openDate = null;
        if (state.OpenDayId is { } openId)
        {
            openDate = await db.RegisterDays.AsNoTracking().Where(d => d.Id == openId).Select(d => (DateOnly?)d.Date).FirstOrDefaultAsync(cancellationToken);
        }

        var today = clock.Today(time.GetUtcNow());
        var todayDay = await db.RegisterDays.AsNoTracking().Where(d => d.RegisterId == registerId && d.Date == today).FirstOrDefaultAsync(cancellationToken);
        var decision = DayRules.Decide(new DayState(openDate, todayDay?.Status), today);
        if (decision.Action == DayAction.Refuse)
        {
            return new SaleCheck(
                decision.Refusal == DayRefusal.DayNotClosed
                    ? PosRefusal.Refuse(PosRefusal.DayNotClosed, new Dictionary<string, object?> { ["date"] = decision.Date!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) })
                    : PosRefusal.Refuse(PosRefusal.DayClosed),
                0m,
                null);
        }

        var lines = input.Lines!;
        var articleIds = lines.Select(l => l.ArticleId).Distinct().ToList();
        var articles = await db.Articles.AsNoTracking().Where(a => articleIds.Contains(a.Id)).Select(a => new { a.Id, a.Name, a.IsActive }).ToListAsync(cancellationToken);
        var deleted = lines.FirstOrDefault(l => articles.All(a => a.Id != l.ArticleId));
        if (deleted is not null)
        {
            return new SaleCheck(
                PosRefusal.Refuse(PosRefusal.ArticleDeleted, new Dictionary<string, object?> { ["article"] = new Dictionary<string, object?> { ["id"] = deleted.ArticleId } }),
                0m,
                null);
        }

        var inactive = articles.FirstOrDefault(a => !a.IsActive);
        if (inactive is not null)
        {
            return new SaleCheck(
                PosRefusal.Refuse(
                    PosRefusal.ArticleInactive,
                    new Dictionary<string, object?> { ["article"] = new Dictionary<string, object?> { ["id"] = inactive.Id, ["name"] = inactive.Name } }),
                0m,
                null);
        }

        if (input.Customer is { } customer)
        {
            // Read only (feature 015, FR-028): the start of a card payment refuses a customer that cannot be linked; the settled sale is never refused.
            var status = await db.Customers.AsNoTracking().Where(c => c.Id == customer.Id).Select(c => (CustomerStatus?)c.Status).FirstOrDefaultAsync(cancellationToken);
            if (status is null)
            {
                return new SaleCheck(PosRefusal.Refuse(PosRefusal.CustomerNotFound), 0m, null);
            }

            if (status != CustomerStatus.Active)
            {
                return new SaleCheck(PosRefusal.Refuse(PosRefusal.CustomerInactive), 0m, null);
            }
        }

        return new SaleCheck(null, TotalOf(input), decision.Action == DayAction.UseDay ? todayDay!.Id : null);
    }

    /// <summary>The discount in euros of a valid discount input for the subtotal.</summary>
    private static decimal DiscountAmount(DiscountInput discount, decimal subtotal) =>
        discount.Kind == "percent" ? PosMath.PercentDiscount(subtotal, discount.Value!.Value) : discount.Value!.Value;

    /// <summary>Records the sale; the request passed validation (<see cref="SaleDocument.Validate"/>, <see cref="ValidateDiscount"/>).</summary>
    public static async Task<SaleOutcome> RecordAsync(
        Guid registerId,
        SaleInput input,
        CurrentUser actor,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILogger logger,
        CancellationToken cancellationToken,
        CardPart? card = null,
        RecordMode mode = RecordMode.Normal,
        CardSettlement? settlement = null)
    {
        var outcome = await db.InTransactionAsync(async transaction =>
        {

            // 1. Register, then its state: everything below is serialised per register (research R3).
            if (await RegisterLedger.LockAsync(db, registerId, cancellationToken) is not { } locked)
            {
                return new SaleOutcome(DomainRefusal.NotFound(), null, false);
            }

            var (register, state) = (locked.Register, locked.State);

            // 2. A repeat (same id) is answered with the stored sale, also when the register was deactivated since; another register's id is a conflict.
            var existing = await db.RegisterTransactions.AsNoTracking()
                .Where(t => t.Id == input.Id).Select(t => new { t.RegisterId, t.Kind }).FirstOrDefaultAsync(cancellationToken);
            if (existing is not null)
            {
                return existing.RegisterId == registerId && existing.Kind == TransactionKind.Sale
                    ? new SaleOutcome(null, input.Id, false)
                    : new SaleOutcome(PosRefusal.Refuse(PosRefusal.IdConflict), null, false);
            }

            var now = time.GetUtcNow();
            DayOutcome day;
            if (mode == RecordMode.CardSettled)
            {
                // Lock order register, state, card payment: the first writer settles, a loser records nothing (the payment is final then).
                var settled = await db.CardPayments
                    .Where(p => p.Id == settlement!.CardPaymentId && CardPaymentStateMachine.ActiveStatuses.Contains(p.Status))
                    .ExecuteUpdateAsync(
                        set => set
                            .SetProperty(p => p.Status, CardPaymentStatus.Succeeded)
                            .SetProperty(p => p.Progress, (CardPaymentProgress?)null)
                            .SetProperty(p => p.FailureCode, (string?)null)
                            .SetProperty(p => p.SumUpTransactionId, settlement!.SumUpTransactionId)
                            .SetProperty(p => p.TransactionCode, settlement!.TransactionCode)
                            .SetProperty(p => p.EndedAt, now),
                        cancellationToken);
                if (settled == 0)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return new SaleOutcome(null, null, false);
                }

                if (settlement!.DayId is { } storedDay)
                {
                    day = new DayOutcome(await db.RegisterDays.AsNoTracking().FirstAsync(d => d.Id == storedDay, cancellationToken), null);
                }
                else
                {
                    // No day was open at start: begin or use today's. The money is taken, so a day rule never refuses it (FR-025): an
                    // earlier day that is open now (midnight passed meanwhile) takes the sale instead.
                    day = await RegisterLedger.BeginDayAsync(db, state, now, clock, cancellationToken);
                    if (day.Refusal is not null && state.OpenDayId is { } openDayId)
                    {
                        day = new DayOutcome(await db.RegisterDays.AsNoTracking().FirstAsync(d => d.Id == openDayId, cancellationToken), null);
                    }

                    if (day.Refusal is { } dayRefusal)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return new SaleOutcome(PosRefusal.Adopt(dayRefusal), null, false);
                    }
                }
            }
            else
            {
                if (!register.IsActive)
                {
                    return new SaleOutcome(PosRefusal.Refuse(PosRefusal.RegisterInactive), null, false);
                }

                day = await RegisterLedger.BeginDayAsync(db, state, now, clock, cancellationToken);
                if (day.Refusal is { } dayRefusal)
                {
                    return new SaleOutcome(PosRefusal.Adopt(dayRefusal), null, false);
                }
            }

            // 3. The customer (after the register state, before the articles; research R6): a deactivated or anonymised one cannot be linked.
            // A card payment that SumUp settled records the sale anyway (FR-025): the money is taken.
            Customer? customer = null;
            if (input.Customer is { } customerInput)
            {
                customer = await db.LockAsync<Customer>(customerInput.Id, cancellationToken);
                if (customer is null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return new SaleOutcome(PosRefusal.Refuse(PosRefusal.CustomerNotFound), null, false);
                }

                if (customer.Status != CustomerStatus.Active && mode == RecordMode.Normal)
                {
                    return new SaleOutcome(PosRefusal.Refuse(PosRefusal.CustomerInactive), null, false);
                }

                if (customer.Status != CustomerStatus.Active)
                {
                    PosLog.SettledDespite(logger, registerId, PosRefusal.CustomerInactive, customer.Id);
                }
            }

            // 4. Articles in id order (one statement), then the location: a deleted article is gone, a deactivated one is refused.
            var lines = input.Lines!;
            var articleIds = lines.Select(l => l.ArticleId).Distinct().ToList();
            var lockedArticles = (await db.LockIdsAsync<Article>(articleIds, cancellationToken)).ToHashSet();
            var deleted = lines.FirstOrDefault(l => !lockedArticles.Contains(l.ArticleId));
            if (deleted is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new SaleOutcome(
                    PosRefusal.Refuse(PosRefusal.ArticleDeleted, new Dictionary<string, object?> { ["article"] = new Dictionary<string, object?> { ["id"] = deleted.ArticleId } }),
                    null,
                    false);
            }

            var facts = await db.Articles.AsNoTracking()
                .Where(a => articleIds.Contains(a.Id))
                .Select(a => new ArticleFacts(
                    a.Id,
                    a.Name,
                    a.IsActive,
                    a.Category!.ProceedsAccountId,
                    a.Category!.ProceedsAccount!.TaxRateId!.Value,
                    a.Category!.ProceedsAccount!.TaxRate!.Percentage))
                .ToDictionaryAsync(a => a.Id, cancellationToken);
            var inactive = lines.Select(l => facts[l.ArticleId]).FirstOrDefault(a => !a.IsActive);
            if (inactive is not null && mode == RecordMode.Normal)
            {
                return new SaleOutcome(
                    PosRefusal.Refuse(
                        PosRefusal.ArticleInactive,
                        new Dictionary<string, object?> { ["article"] = new Dictionary<string, object?> { ["id"] = inactive.Id, ["name"] = inactive.Name } }),
                    null,
                    false);
            }

            if (inactive is not null)
            {
                // FR-025: the money is taken, so the sale is recorded anyway; the log names why a cash sale would have been refused.
                PosLog.SettledDespite(logger, registerId, PosRefusal.ArticleInactive, inactive.Id);
            }

            await db.LockIdsAsync<StockLocation>([register.LocationId], cancellationToken);

            // 5. Recompute everything (research R7): line totals, the discount and its distribution, the total, the tax per rate.
            var lineTotals = lines.Select(SaleDocument.LineTotalOf).ToList();
            var subtotal = lineTotals.Sum();
            var discountAmount = input.Discount is { } discount ? DiscountAmount(discount, subtotal) : 0m;
            var shares = PosMath.Distribute(lineTotals, discountAmount);
            var total = subtotal - discountAmount;
            var cardAmount = card?.Amount ?? 0m;
            var cashPart = total - cardAmount;
            if (input.Given is { } given && (cashPart <= 0m || given < cashPart))
            {
                // Only reachable when the total differs from the one the request validation saw; the endpoint answers the same 400.
                await transaction.RollbackAsync(cancellationToken);
                return new SaleOutcome(
                    DomainRefusal.Validation(new Dictionary<string, string[]> { ["given"] = [cashPart <= 0m ? "notAllowed" : "belowTotal"] }),
                    null,
                    false);
            }

            // 6. The next number and the new balance; below 0,00 is refused.
            var booking = RegisterLedger.Book(state, cashEffect: cashPart, turnoverDelta: total);
            if (booking.Refusal is { } cashRefusal)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new SaleOutcome(PosRefusal.Adopt(cashRefusal), null, false);
            }

            var movement = NewMovement(register.LocationId, actor, now);
            var saleLines = new List<RegisterSaleLine>();
            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                var article = facts[line.ArticleId];
                var count = line.Count!.Value;
                saleLines.Add(new RegisterSaleLine
                {
                    Position = (short)index,
                    ArticleId = article.Id,
                    ArticleName = article.Name,
                    Ean = line.Ean,
                    Count = count,
                    UnitPrice = line.UnitPrice!.Value,
                    LineDiscount = SaleDocument.LineDiscountOf(line),
                    LineDiscountPercent = line.LineDiscountPercent,
                    LineDiscountSource = SourceOf(line, customer is not null),
                    CustomerDiscountEligible = line.CustomerDiscountEligible,
                    DistributedDiscount = shares[index],
                    LineTotal = lineTotals[index] - Math.Sign(count) * shares[index],
                    TaxRate = article.TaxPercentage,
                    TaxRateId = article.TaxRateId,
                    AccountId = article.AccountId,
                });
                movement.Lines.Add(new StockMovementLine
                {
                    Id = Guid.CreateVersion7(),
                    Position = (short)index,
                    ArticleId = article.Id,
                    ArticleName = article.Name,
                    Quantity = count,
                });
            }

            var transactionRow = new RegisterTransaction
            {
                Id = input.Id,
                RegisterId = registerId,
                Number = booking.Number,
                Kind = TransactionKind.Sale,
                DayId = day.Day!.Id,
                RecordedAt = now,
                RecordedById = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty,
                RecordedByName = actor.DisplayName,
                Amount = cashPart,
                BalanceAfter = booking.BalanceAfter,
                Subtotal = subtotal,
                CustomerId = customer?.Id,
                // The snapshot columns are all null without a customer, and with one the percent and amount are set (the level name may be null) (CK_RegisterTransactions_CustomerSnapshot); a customer without a level has no name (the level name stays NULL).
                CustomerDiscountLevelName = customer is null ? null : input.Customer!.DiscountLevelName,
                CustomerDiscountPercent = customer is null ? null : input.Customer!.DiscountPercent,
                CustomerDiscountAmount = customer is null ? null : saleLines.Where(l => l.LineDiscountSource == LineDiscountSource.CustomerDefault).Sum(l => l.LineDiscount),
                DiscountKind = input.Discount is null ? null : (input.Discount.Kind == "percent" ? DiscountKind.Percent : DiscountKind.Amount),
                DiscountValue = input.Discount?.Value,
                DiscountAmount = input.Discount is null ? null : discountAmount,
                Total = total,
                PaymentMethod = card is null ? PaymentMethod.Cash : (cashPart > 0m ? PaymentMethod.CashAndCard : PaymentMethod.Card),
                CardAmount = card?.Amount,
                CardPaymentId = card?.CardPaymentId,
                Given = input.Given,
                Change = input.Given is { } handedOver ? handedOver - cashPart : null,
                TurnoverAfter = booking.TurnoverAfter,
                StockMovementId = movement.Id,
            };
            foreach (var saleLine in saleLines)
            {
                saleLine.TransactionId = transactionRow.Id;
            }

            var taxTotals = saleLines
                .GroupBy(l => (l.TaxRateId, l.TaxRate))
                .Select(group =>
                {
                    var gross = group.Sum(l => l.LineTotal);
                    var split = PosMath.TaxFromGross(gross, group.Key.TaxRate);
                    return new RegisterSaleTaxTotal
                    {
                        TransactionId = transactionRow.Id,
                        TaxRateId = group.Key.TaxRateId,
                        TaxRate = group.Key.TaxRate,
                        Gross = gross,
                        Net = split.Net,
                        Tax = split.Tax,
                    };
                })
                .ToList();

            db.StockMovements.Add(movement);
            db.StockEntries.AddRange(MovementLedger.ForSale(movement));
            db.RegisterTransactions.Add(transactionRow);
            db.RegisterSaleLines.AddRange(saleLines);
            db.RegisterSaleTaxTotals.AddRange(taxTotals);
            await db.SaveChangesAsync(cancellationToken);
            if (customer is not null)
            {
                // Sales only (a cancellation does not move it). The customer row is locked; the later of two registers' times wins.
                var lastSaleAt = customer.LastSaleAt is { } previous && previous > now ? previous : now;
                await db.Customers.Where(c => c.Id == customer.Id).ExecuteUpdateAsync(set => set.SetProperty(c => c.LastSaleAt, lastSaleAt), cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return new SaleOutcome(null, transactionRow.Id, true, booking.Number, saleLines.Count);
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
            // Logged after the commit, once: a deadlock retry above runs the transaction again but not this.
            PosLog.Transaction(logger, registerId, outcome.Number, TransactionKind.Sale);
            PosLog.LineCount(logger, outcome.TransactionId!.Value, outcome.LineCount);
            if (input.Customer is not null)
            {
                // Only a customer sale: the 010 sale keeps its single log line.
                PosLog.SaleRecorded(logger, registerId, outcome.Number, customerLinked: true);
            }
        }

        return outcome;
    }

    /// <summary>
    /// The stored source of a line discount (feature 015): the customer default only with a percent (the CHECK requires it) and a customer;
    /// otherwise a discount, or an explicit 0 of a sale with a customer (the removal of the default, FR-027a), is entered; else none.
    /// </summary>
    private static LineDiscountSource SourceOf(SaleLineInput line, bool hasCustomer)
    {
        if (line.LineDiscountPercent is not null)
        {
            return line.LineDiscountSource == LineDiscountSource.CustomerDefault && hasCustomer ? LineDiscountSource.CustomerDefault : LineDiscountSource.Entered;
        }

        return line.LineDiscount is > 0m || (line.LineDiscount is not null && hasCustomer) ? LineDiscountSource.Entered : LineDiscountSource.None;
    }

    /// <summary>
    /// Cancels a whole sale (Storno; research R4/R8, FR-030a to FR-030f): one transaction in the lock order register, state, articles, location.
    /// A repeat of the cancellation id is answered with the stored cancellation. The cancellation is a new transaction on today's business day
    /// with the next number and the link <see cref="RegisterTransaction.CancelsTransactionId"/>; count, distributed discount and line total of
    /// every line and the tax totals are the original's negated (the line discount stays positive and applies with the sign of the count), and
    /// a <see cref="MovementType.Sale"/> movement with the reason "Storno" brings the stock back at the original's location. Deactivated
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
        CancellationToken cancellationToken,
        ISumUpClient? sumUp = null)
    {
        // A sale with a card part: the 010 checks and the refund row first (no SumUp call in a transaction), then SumUp, then the
        // cancellation and the status-guarded `succeeded` in one transaction (research R7).
        var outcome = await CancelCoreAsync(registerId, transactionId, cancellationId, actor, db, clock, time, logger, false, cancellationToken);
        if (outcome.Refund is not { } refund)
        {
            return outcome;
        }

        var refunded = await CardRefundRunner.ExecuteAsync(refund, sumUp!, db, time, logger, cancellationToken);
        return refunded is { } code
            ? new SaleOutcome(PosRefusal.CardRefundFailedRefusal(code), null, false)
            : await CancelCoreAsync(registerId, transactionId, cancellationId, actor, db, clock, time, logger, true, cancellationToken);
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
                return new SaleOutcome(PosRefusal.Refuse(PosRefusal.RegisterInactive), null, false);
            }

            // 4. The cancellation is recorded on today's day, whatever day the sale was on.
            var now = time.GetUtcNow();
            var day = await RegisterLedger.BeginDayAsync(db, state, now, clock, cancellationToken);
            if (day.Refusal is { } dayRefusal)
            {
                return new SaleOutcome(PosRefusal.Adopt(dayRefusal), null, false);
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
                return new SaleOutcome(PosRefusal.Adopt(cashRefusal), null, false);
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
            var lines = new List<RegisterSaleLine>();
            foreach (var line in originalLines)
            {
                lines.Add(new RegisterSaleLine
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
                });
                movement.Lines.Add(new StockMovementLine
                {
                    Id = Guid.CreateVersion7(),
                    Position = line.Position,
                    ArticleId = line.ArticleId,
                    ArticleName = line.ArticleName,
                    Quantity = -line.Count,
                });
            }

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

            db.StockMovements.Add(movement);
            db.StockEntries.AddRange(MovementLedger.ForSale(movement));
            db.RegisterTransactions.Add(cancellation);
            db.RegisterSaleLines.AddRange(lines);
            db.RegisterSaleTaxTotals.AddRange(taxTotals);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SaleOutcome(null, cancellationId, true, booking.Number, lines.Count);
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
        }

        return outcome;
    }

    /// <summary>The finalized sale movement of the register's location (data-model "Changed: StockMovements"); stamps are the person who finalized.</summary>
    private static StockMovement NewMovement(Guid locationId, CurrentUser actor, DateTimeOffset now, Guid? reasonId = null) => new()
    {
        Type = MovementType.Sale,
        Status = MovementStatus.Finalized,
        ReasonId = reasonId ?? MovementReason.SaleId,
        SourceLocationId = locationId,
        CreatedAt = now,
        CreatedById = actor.Id,
        CreatedByName = actor.DisplayName,
        LastChangedAt = now,
        LastChangedById = actor.Id,
        LastChangedByName = actor.DisplayName,
        FinalizedAt = now,
        FinalizedByName = actor.DisplayName,
        EffectiveAt = now,
    };
}
