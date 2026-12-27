using System.Globalization;
using Kilian.Api.Articles;
using Kilian.Api.Auth;
using Kilian.Api.Categories;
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

/// <summary>The result of <see cref="SaleRecorder.RecordAsync"/>: a refusal, or the id of the stored sale and whether this call created it.</summary>
internal sealed record SaleOutcome(DomainRefusal? Refusal, Guid? TransactionId, bool Created, int Number = 0, int LineCount = 0, PendingRefund? Refund = null, FiscalNotice? Notice = null);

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
internal sealed record CardSettlement(Guid CardPaymentId, Guid? DayId, string? SumUpTransactionId, string? TransactionCode, string? CardType = null, string? CardLast4 = null);

/// <summary>
/// The read-only result of <see cref="SaleRecorder.CheckAsync"/>: a refusal, or the total of the basket and the day the sale would be
/// recorded on (<see cref="DayId"/> is <c>null</c> when that day does not exist yet).
/// </summary>
internal sealed record SaleCheck(DomainRefusal? Refusal, decimal Total, Guid? DayId);

/// <summary>
/// Finalizes a basket as a sale (research R6 to R8): one transaction inside the execution strategy (a deadlock runs it again), idempotent by
/// the client's transaction id, in the lock order register, state, articles (by id), location. The server recomputes every amount with
/// <see cref="PosMath"/> and ignores totals of the client; it stores the transaction, its lines (with name, EAN, tax rate and account copied),
/// the tax totals, one finalized <see cref="MovementType.Sale"/> movement (one line per article) with the ledger rows of the articles that
/// have stock (commission articles have none, feature 017), and moves balance, turnover and number.
/// No call to another system happens inside the transaction (research R15, constraint 1).
/// </summary>
internal static partial class SaleRecorder
{
    private sealed record ArticleFacts(Guid Id, string Name, bool IsActive, bool IsCommission, Guid? AccountId, Guid? TaxRateId, decimal? TaxPercentage);

    /// <summary>Records the sale; the request passed validation (<see cref="SaleDocument.Validate"/>, <see cref="ValidateDiscount"/>).</summary>
    public static async Task<SaleOutcome> RecordAsync(
        Guid registerId,
        SaleInput input,
        CurrentUser actor,
        KilianDbContext db,
        ShopClock clock,
        TimeProvider time,
        ILogger logger,
        FiscalNotifier fiscal,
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
            GateEntry gate;
            var settledFromUnclear = false;
            if (mode == RecordMode.CardSettled)
            {
                // Lock order register, state, fiscal state, card payment (feature 012, research R22): the money is taken, so the gate never refuses here.
                gate = (await FiscalGate.EnterAsync(db, register, state, now, clock, refuse: false, cancellationToken)).Entry;

                // The first writer settles, a loser records nothing (the payment is final then). A payment that was unclear is signed but not printed (FR-038).
                var payment = await db.LockAsync<CardPayment>(settlement!.CardPaymentId, cancellationToken);
                if (payment is null || !CardPaymentStateMachine.ActiveStatuses.Contains(payment.Status))
                {
                    return new SaleOutcome(null, null, false);
                }

                settledFromUnclear = payment.Status == CardPaymentStatus.Unclear;
                db.Entry(payment).State = EntityState.Detached;
                var settled = await db.CardPayments
                    .Where(p => p.Id == settlement!.CardPaymentId && CardPaymentStateMachine.ActiveStatuses.Contains(p.Status))
                    .ExecuteUpdateAsync(
                        set => set
                            .SetProperty(p => p.Status, CardPaymentStatus.Succeeded)
                            .SetProperty(p => p.Progress, (CardPaymentProgress?)null)
                            .SetProperty(p => p.FailureCode, (string?)null)
                            .SetProperty(p => p.SumUpTransactionId, settlement!.SumUpTransactionId)
                            .SetProperty(p => p.TransactionCode, settlement!.TransactionCode)
                            .SetProperty(p => p.CardType, settlement!.CardType)
                            .SetProperty(p => p.CardLast4, settlement!.CardLast4)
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
                        return new SaleOutcome(dayRefusal, null, false);
                    }
                }
            }
            else
            {
                if (!register.IsActive)
                {
                    return new SaleOutcome(await FiscalGate.InactiveRefusalAsync(db, registerId, cancellationToken), null, false);
                }

                var (normalGate, gateRefusal) = await FiscalGate.EnterAsync(db, register, state, now, clock, refuse: true, cancellationToken);
                if (gateRefusal is not null)
                {
                    return new SaleOutcome(gateRefusal, null, false);
                }

                gate = normalGate;
                day = await RegisterLedger.BeginDayAsync(db, state, now, clock, cancellationToken);
                if (day.Refusal is { } dayRefusal)
                {
                    return new SaleOutcome(dayRefusal, null, false);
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

            var facts = await LoadArticleFactsAsync(db, articleIds, cancellationToken);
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

            // Only commission articles may be on several lines; a settled card payment is recorded as it is.
            if (mode == RecordMode.Normal && HasRepeatedNormalArticle(lines, facts))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new SaleOutcome(DuplicateArticle("lines"), null, false);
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
                return new SaleOutcome(cashRefusal, null, false);
            }

            var movement = NewMovement(register.LocationId, actor, now);
            var saleLines = new List<RegisterSaleLine>();
            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                var article = facts[line.ArticleId];
                var count = line.Count!.Value;
                // Only the built-in category itself has no account, and no article is in it (feature 017).
                if (article.AccountId is not { } accountId)
                {
                    throw new InvalidOperationException($"Article {article.Id}: its category has no account.");
                }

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
                    // Both null on a Verrechnungskonto, which is not the same as 0 % (research R5).
                    TaxRate = article.TaxPercentage,
                    TaxRateId = article.TaxRateId,
                    AccountId = accountId,
                });
            }

            movement.Lines.AddRange(MovementLinesOf(saleLines));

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

            var taxTotals = TaxTotalsOf(transactionRow.Id, saleLines);

            var fiscalRecord = await FiscalGate.RecordAsync(db, gate, register, transactionRow, saleLines, autoPrint: !settledFromUnclear, logger, cancellationToken);
            if (fiscalRecord.Refusal is { } fiscalRefusal)
            {
                return new SaleOutcome(fiscalRefusal, null, false);
            }

            db.StockMovements.Add(movement);
            db.StockEntries.AddRange(MovementLedger.ForSale(movement, facts.Values.Where(a => a.IsCommission).Select(a => a.Id).ToHashSet()));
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
            return new SaleOutcome(null, transactionRow.Id, true, booking.Number, saleLines.Count, Notice: fiscalRecord.Notice);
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

            await fiscal.NotifyAsync(outcome.Notice, cancellationToken);
        }

        return outcome;
    }

    /// <summary>
    /// The lines of the sale movement: one per article with the summed count, also when that sum is 0 (feature 017, FR-015), at the
    /// position of the article's first line. Without repeats this is one movement line per sale line.
    /// </summary>
    internal static List<StockMovementLine> MovementLinesOf(IReadOnlyList<RegisterSaleLine> lines) =>
        lines
            .GroupBy(line => line.ArticleId)
            .Select(group => new StockMovementLine
            {
                Id = Guid.CreateVersion7(),
                Position = group.First().Position,
                ArticleId = group.Key,
                ArticleName = group.First().ArticleName,
                Quantity = group.Sum(line => line.Count),
            })
            .ToList();

    /// <summary>The tax totals per rate. A line without a tax rate (Verrechnungskonto) is in none of them (research R5).</summary>
    internal static List<RegisterSaleTaxTotal> TaxTotalsOf(Guid transactionId, IReadOnlyList<RegisterSaleLine> lines) =>
        lines
            .Where(line => line.TaxRateId is not null)
            .GroupBy(line => line.RequireTaxRate())
            .Select(group =>
            {
                var gross = group.Sum(line => line.LineTotal);
                var split = PosMath.TaxFromGross(gross, group.Key.Percentage);
                return new RegisterSaleTaxTotal
                {
                    TransactionId = transactionId,
                    TaxRateId = group.Key.Id,
                    TaxRate = group.Key.Percentage,
                    Gross = gross,
                    Net = split.Net,
                    Tax = split.Tax,
                };
            })
            .ToList();

    /// <summary>The current names, state, category kind and account of the articles, by id.</summary>
    private static async Task<Dictionary<Guid, ArticleFacts>> LoadArticleFactsAsync(KilianDbContext db, List<Guid> articleIds, CancellationToken cancellationToken)
    {
        var rows = await db.Articles.AsNoTracking()
            .Where(a => articleIds.Contains(a.Id))
            .Select(a => new
            {
                a.Id,
                a.Name,
                a.IsActive,
                Category = a.Category!,
                a.Category!.ProceedsAccount!.TaxRateId,
                Percentage = (decimal?)a.Category!.ProceedsAccount!.TaxRate!.Percentage,
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(
            a => a.Id,
            a => new ArticleFacts(
                a.Id, a.Name, a.IsActive, CommissionCategory.IsCommission(a.Category), a.Category.ProceedsAccountId, a.TaxRateId, a.Percentage));
    }

    /// <summary>Whether an article outside "Kommissionsware" is on more than one line (research R8).</summary>
    private static bool HasRepeatedNormalArticle(IReadOnlyList<SaleLineInput> lines, IReadOnlyDictionary<Guid, ArticleFacts> facts) =>
        lines.GroupBy(line => line.ArticleId).Any(group => group.Count() > 1 && !facts[group.Key].IsCommission);

    private static DomainRefusal DuplicateArticle(string field) =>
        DomainRefusal.Validation(new Dictionary<string, string[]> { [field] = ["duplicateArticle"] });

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
