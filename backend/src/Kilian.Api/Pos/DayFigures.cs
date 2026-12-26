using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>One transaction of a business day as the day figures see it (a row of <c>RegisterTransactions</c>).</summary>
/// <param name="Number">The register-wide number of the transaction.</param>
/// <param name="Kind">The kind of the transaction.</param>
/// <param name="Amount">The signed effect on the balance.</param>
/// <param name="DiscountAmount">The transaction discount in euros (positive); <c>null</c> without one.</param>
/// <param name="Total">Sales and cancellations: the cash part plus the card part; <c>null</c> on rows written before card payments (then the amount is the total).</param>
/// <param name="CardAmount">Sales: the card part; cancellations: the negated card part; <c>null</c> without one.</param>
/// <param name="RecordedAt">The server time of the recording.</param>
/// <param name="CardTerminalName">The terminal of the card part (the sale's payment, also for a cancellation); <c>null</c> without a card part.</param>
/// <param name="CardTransactionCode">The SumUp transaction code of the card part; <c>null</c> without one.</param>
public sealed record FigureTransaction(
    int Number,
    TransactionKind Kind,
    decimal Amount,
    decimal? DiscountAmount,
    decimal? Total = null,
    decimal? CardAmount = null,
    DateTimeOffset? RecordedAt = null,
    string? CardTerminalName = null,
    string? CardTransactionCode = null);

/// <summary>The sales or refunds of one payment method of a day (a split sale counts under both methods).</summary>
/// <param name="Method"><c>cash</c> or <c>card</c>.</param>
/// <param name="Count">The number of sales with a part of this method.</param>
/// <param name="Total">The signed sum of the parts of this method (sales and cancellations).</param>
public sealed record PaymentMethodFigure(string Method, int Count, decimal Total);

/// <summary>One card part of a day: a sale or a cancellation with a card part (refunds negative), listed in transaction order.</summary>
/// <param name="RecordedAt">The server time of the recording.</param>
/// <param name="Number">The number of the transaction.</param>
/// <param name="Kind"><c>sale</c> or <c>cancellation</c>.</param>
/// <param name="Amount">The card part, negative for a cancellation.</param>
/// <param name="TerminalName">The name of the terminal that took the payment.</param>
/// <param name="TransactionCode">The SumUp transaction code; <c>null</c> when none was stored.</param>
public sealed record CardPaymentFigure(DateTimeOffset RecordedAt, int Number, string Kind, decimal Amount, string TerminalName, string? TransactionCode);

/// <summary>One sale line of a day as the day figures see it (a row of <c>RegisterSaleLines</c> with the kind of its transaction).</summary>
/// <param name="Kind">The kind of the transaction the line belongs to (sale or cancellation).</param>
/// <param name="Count">The count; negative for a return line (or for every line of a cancellation).</param>
/// <param name="LineTotal">The sign-aware line total after the line and distributed discounts.</param>
/// <param name="LineDiscount">The line discount in euros, kept positive.</param>
/// <param name="IsClearing">A line without a tax rate, on a Verrechnungskonto (feature 017).</param>
public sealed record FigureLine(TransactionKind Kind, decimal Count, decimal LineTotal, decimal LineDiscount, bool IsClearing = false);

/// <summary>One tax total row of a day as the day figures see it (a row of <c>RegisterSaleTaxTotals</c>; cancellations are negative).</summary>
public sealed record FigureTaxTotal(decimal TaxRate, decimal Gross, decimal Net, decimal Tax);

/// <summary>
/// The <c>DayFigures</c> schema of the API contract (FR-036, FR-042): the figures of one business day. Money is signed where it is an effect
/// on the cash (turnover, returns, cancellations, withdrawals); discounts are positive amounts; <see cref="LastNumber"/> is the number of
/// the day's latest transaction and the number a closing expects (<c>expectedLastNumber</c>).
/// </summary>
public sealed record DayFiguresResponse(
    decimal OpeningBalance,
    int SalesCount,
    decimal GrossTurnover,
    decimal ReturnsTotal,
    int CancellationsCount,
    decimal CancellationsTotal,
    decimal DiscountsTotal,
    IReadOnlyList<TaxTotalResponse> TaxTotals,
    decimal Deposits,
    decimal Withdrawals,
    decimal ExpectedBalance,
    int LastNumber)
{
    /// <summary>
    /// The amounts on a Verrechnungskonto (feature 017, research R6): no turnover, but part of the payments, so that
    /// <see cref="GrossTurnover"/> plus this equals <see cref="CashTurnover"/> plus <see cref="CardTurnover"/>. <c>null</c> on a day without
    /// such lines, also for closings stored before.
    /// </summary>
    public decimal? ClearingTotal { get; init; }

    /// <summary>The cash part of sales and cancellations (card parts excluded).</summary>
    public decimal CashTurnover { get; init; }

    /// <summary>The card part of sales and cancellations (refunds negative).</summary>
    public decimal CardTurnover { get; init; }

    /// <summary>The gross sum of the sales (cash part plus card part, all payment methods); <see cref="GrossTurnover"/> less <see cref="CancellationsGross"/>.</summary>
    public decimal SalesGross { get; init; }

    /// <summary>The gross sum of the cancellations (cash part plus card part, all payment methods; negative).</summary>
    public decimal CancellationsGross { get; init; }

    /// <summary>The number of sales with a card part.</summary>
    public int CardCount { get; init; }

    /// <summary>Cash and card figures; a split sale counts under both.</summary>
    public IReadOnlyList<PaymentMethodFigure> PaymentMethods { get; init; } = [];

    /// <summary>The card parts of the day in transaction order (sales and cancellations).</summary>
    public IReadOnlyList<CardPaymentFigure> CardPayments { get; init; } = [];
}

/// <summary>
/// The figures of a business day (FR-036, research R15a). <see cref="Compute"/> is pure and works on in-memory rows; <see cref="LoadAsync"/>
/// reads the day's rows with three plain queries (transactions, sale lines, tax totals) and feeds them to <see cref="Compute"/>. Also used for
/// the snapshot a closing stores (FR-042).
/// </summary>
public static class DayFigures
{
    /// <summary>
    /// Gross turnover is the sum of sale and cancellation totals (cancellations are negative) without the lines on a Verrechnungskonto
    /// (feature 017), returns the return lines net of cancellations (<see cref="IsReturnLine"/>).
    /// </summary>
    public static DayFiguresResponse Compute(
        decimal openingBalance,
        IEnumerable<FigureTransaction> transactions,
        IEnumerable<FigureLine> lines,
        IEnumerable<FigureTaxTotal> taxTotals)
    {
        var rows = transactions.ToList();
        var lineRows = lines.ToList();

        var discounts =
            rows.Sum(t => Sign(t.Kind) * (t.DiscountAmount ?? 0m))
            + lineRows.Sum(l => Sign(l.Kind) * l.LineDiscount);

        var taxes = taxTotals
            .GroupBy(t => t.TaxRate)
            .OrderBy(g => g.Key)
            .Select(g => new TaxTotalResponse(g.Key, g.Sum(t => t.Gross), g.Sum(t => t.Net), g.Sum(t => t.Tax)))
            .ToList();

        var turnover = rows.Where(t => t.Kind is TransactionKind.Sale or TransactionKind.Cancellation).ToList();
        // Money collected for consignors (feature 017, research R6): taken out of the turnover figures, not out of the payments.
        var clearingLines = lineRows.Where(l => l.IsClearing).ToList();
        decimal Clearing(TransactionKind kind) => clearingLines.Where(l => l.Kind == kind).Sum(l => l.LineTotal);
        decimal Turnover(TransactionKind kind) => turnover.Where(t => t.Kind == kind).Sum(t => t.Total ?? t.Amount) - Clearing(kind);
        var salesGross = Turnover(TransactionKind.Sale);
        var cancellationsGross = Turnover(TransactionKind.Cancellation);

        var cashTurnover = turnover.Sum(t => t.Amount);
        var cardTurnover = turnover.Sum(t => t.CardAmount ?? 0m);
        var cashCount = turnover.Count(t => t.Kind == TransactionKind.Sale && t.Amount != 0m);
        var cardCount = rows.Count(t => t.Kind == TransactionKind.Sale && (t.CardAmount ?? 0m) > 0m);

        var cardPayments = turnover
            .Where(t => (t.CardAmount ?? 0m) != 0m)
            .OrderBy(t => t.Number)
            .Select(t => new CardPaymentFigure(
                t.RecordedAt ?? default,
                t.Number,
                t.Kind == TransactionKind.Sale ? "sale" : "cancellation",
                t.CardAmount ?? 0m,
                t.CardTerminalName ?? "",
                t.CardTransactionCode))
            .ToList();

        return new DayFiguresResponse(
            OpeningBalance: openingBalance,
            SalesCount: rows.Count(t => t.Kind == TransactionKind.Sale),
            GrossTurnover: salesGross + cancellationsGross,
            ReturnsTotal: lineRows.Where(l => IsReturnLine(l.Kind, l.Count)).Sum(l => l.LineTotal),
            CancellationsCount: rows.Count(t => t.Kind == TransactionKind.Cancellation),
            CancellationsTotal: rows.Where(t => t.Kind == TransactionKind.Cancellation).Sum(t => t.Amount),
            DiscountsTotal: discounts,
            TaxTotals: taxes,
            Deposits: rows.Where(t => t.Kind == TransactionKind.Deposit).Sum(t => t.Amount),
            Withdrawals: rows.Where(t => t.Kind == TransactionKind.Withdrawal).Sum(t => t.Amount),
            ExpectedBalance: openingBalance + rows.Sum(t => t.Amount),
            LastNumber: rows.Count == 0 ? 0 : rows.Max(t => t.Number))
        {
            CashTurnover = cashTurnover,
            CardTurnover = cardTurnover,
            SalesGross = salesGross,
            CancellationsGross = cancellationsGross,
            ClearingTotal = clearingLines.Count == 0 ? null : clearingLines.Sum(l => l.LineTotal),
            CardCount = cardCount,
            PaymentMethods =
            [
                new PaymentMethodFigure("cash", cashCount, cashTurnover),
                new PaymentMethodFigure("card", cardCount, cardTurnover),
            ],
            CardPayments = cardPayments,
        };
    }

    /// <summary>The figures of the day with this id (its opening balance and rows). The day must exist.</summary>
    public static async Task<DayFiguresResponse> LoadAsync(KilianDbContext db, Guid dayId, CancellationToken cancellationToken)
    {
        var openingBalance = await db.RegisterDays.AsNoTracking().Where(d => d.Id == dayId).Select(d => d.OpeningBalance).FirstAsync(cancellationToken);

        // One query for the transactions with the card details: a sale's payment is its CardPaymentId, a cancellation's the payment of its refund.
        var transactionRows = await (
            from transaction in db.RegisterTransactions.AsNoTracking()
            where transaction.DayId == dayId
            join refund in db.CardRefunds.AsNoTracking() on transaction.CardRefundId equals refund.Id into refunds
            from refund in refunds.DefaultIfEmpty()
            join payment in db.CardPayments.AsNoTracking() on transaction.CardPaymentId ?? refund.CardPaymentId equals payment.Id into payments
            from payment in payments.DefaultIfEmpty()
            select new
            {
                transaction.Number,
                transaction.Kind,
                transaction.Amount,
                transaction.DiscountAmount,
                transaction.Total,
                transaction.CardAmount,
                transaction.RecordedAt,
                TerminalName = payment.TerminalName,
                TransactionCode = payment.TransactionCode,
            }).ToListAsync(cancellationToken);
        var transactions = transactionRows.Select(row => new FigureTransaction(
            row.Number,
            row.Kind,
            row.Amount,
            row.DiscountAmount,
            row.Total,
            row.CardAmount,
            row.RecordedAt,
            row.TerminalName,
            row.TransactionCode)).ToList();
        var lines = await (
            from line in db.RegisterSaleLines.AsNoTracking()
            join transaction in db.RegisterTransactions.AsNoTracking() on line.TransactionId equals transaction.Id
            where transaction.DayId == dayId
            select new FigureLine(transaction.Kind, line.Count, line.LineTotal, line.LineDiscount, line.TaxRateId == null)).ToListAsync(cancellationToken);
        var taxTotals = await (
            from tax in db.RegisterSaleTaxTotals.AsNoTracking()
            join transaction in db.RegisterTransactions.AsNoTracking() on tax.TransactionId equals transaction.Id
            where transaction.DayId == dayId
            select new FigureTaxTotal(tax.TaxRate, tax.Gross, tax.Net, tax.Tax)).ToListAsync(cancellationToken);

        return Compute(openingBalance, transactions, lines, taxTotals);
    }

    /// <summary>+1 for a sale, −1 for a cancellation (its discounts are reversed), 0 for the other kinds.</summary>
    /// <summary>
    /// A return line, net of cancellations: a negative line of a sale, or a positive line of a cancellation (the cancelled return, whose
    /// line total reverts it). Shared by the day figures and the receipt list, so the receipts' returns add up to <c>returnsTotal</c>.
    /// </summary>
    public static bool IsReturnLine(TransactionKind kind, decimal count) =>
        kind == TransactionKind.Sale ? count < 0m : kind == TransactionKind.Cancellation && count > 0m;

    /// <summary>The sign of a transaction's sale figures: +1 for a sale, −1 for a cancellation, 0 for cash movements.</summary>
    public static decimal Sign(TransactionKind kind) => kind switch
    {
        TransactionKind.Sale => 1m,
        TransactionKind.Cancellation => -1m,
        _ => 0m,
    };
}
