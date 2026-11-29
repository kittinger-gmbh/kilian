using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>One transaction of a business day as the day figures see it (a row of <c>RegisterTransactions</c>).</summary>
/// <param name="Number">The register-wide number of the transaction.</param>
/// <param name="Kind">The kind of the transaction.</param>
/// <param name="Amount">The signed effect on the balance.</param>
/// <param name="DiscountAmount">The transaction discount in euros (positive); <c>null</c> without one.</param>
public sealed record FigureTransaction(int Number, TransactionKind Kind, decimal Amount, decimal? DiscountAmount, decimal? Total = null, decimal? CardAmount = null);

/// <summary>The sales or refunds of one payment method of a day (a split sale counts under both methods).</summary>
/// <param name="Method"><c>cash</c> or <c>card</c>.</param>
/// <param name="Count">The number of sales with a part of this method.</param>
/// <param name="Total">The signed sum of the parts of this method (sales and cancellations).</param>
public sealed record PaymentMethodFigure(string Method, int Count, decimal Total);

/// <summary>One sale line of a day as the day figures see it (a row of <c>RegisterSaleLines</c> with the kind of its transaction).</summary>
/// <param name="Kind">The kind of the transaction the line belongs to (sale or cancellation).</param>
/// <param name="Count">The count; negative for a return line (or for every line of a cancellation).</param>
/// <param name="LineTotal">The sign-aware line total after the line and distributed discounts.</param>
/// <param name="LineDiscount">The line discount in euros, kept positive.</param>
public sealed record FigureLine(TransactionKind Kind, decimal Count, decimal LineTotal, decimal LineDiscount);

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
    /// <summary>The cash part of sales and cancellations (card parts excluded).</summary>
    public decimal CashTurnover { get; init; }

    /// <summary>The card part of sales and cancellations (refunds negative).</summary>
    public decimal CardTurnover { get; init; }

    /// <summary>The number of sales with a card part.</summary>
    public int CardCount { get; init; }

    /// <summary>Cash and card figures; a split sale counts under both.</summary>
    public IReadOnlyList<PaymentMethodFigure> PaymentMethods { get; init; } = [];
}

/// <summary>
/// The figures of a business day (FR-036, research R15a). <see cref="Compute"/> is pure and works on in-memory rows; <see cref="LoadAsync"/>
/// reads the day's rows with three plain queries (transactions, sale lines, tax totals) and feeds them to <see cref="Compute"/>. Also used for
/// the snapshot a closing stores (FR-042).
/// </summary>
public static class DayFigures
{
    /// <summary>Gross turnover is the sum of sale and cancellation amounts (cancellations are negative), returns the negative sale lines.</summary>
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

        return new DayFiguresResponse(
            OpeningBalance: openingBalance,
            SalesCount: rows.Count(t => t.Kind == TransactionKind.Sale),
            GrossTurnover: rows.Where(t => t.Kind is TransactionKind.Sale or TransactionKind.Cancellation).Sum(t => t.Amount),
            ReturnsTotal: lineRows.Where(l => l.Kind == TransactionKind.Sale && l.Count < 0m).Sum(l => l.LineTotal),
            CancellationsCount: rows.Count(t => t.Kind == TransactionKind.Cancellation),
            CancellationsTotal: rows.Where(t => t.Kind == TransactionKind.Cancellation).Sum(t => t.Amount),
            DiscountsTotal: discounts,
            TaxTotals: taxes,
            Deposits: rows.Where(t => t.Kind == TransactionKind.Deposit).Sum(t => t.Amount),
            Withdrawals: rows.Where(t => t.Kind == TransactionKind.Withdrawal).Sum(t => t.Amount),
            ExpectedBalance: openingBalance + rows.Sum(t => t.Amount),
            LastNumber: rows.Count == 0 ? 0 : rows.Max(t => t.Number));
    }

    /// <summary>The figures of the day with this id (its opening balance and rows). The day must exist.</summary>
    public static async Task<DayFiguresResponse> LoadAsync(KilianDbContext db, Guid dayId, CancellationToken cancellationToken)
    {
        var openingBalance = await db.RegisterDays.AsNoTracking().Where(d => d.Id == dayId).Select(d => d.OpeningBalance).FirstAsync(cancellationToken);
        var transactions = await db.RegisterTransactions.AsNoTracking().Where(t => t.DayId == dayId)
            .Select(t => new FigureTransaction(t.Number, t.Kind, t.Amount, t.DiscountAmount)).ToListAsync(cancellationToken);
        var lines = await (
            from line in db.RegisterSaleLines.AsNoTracking()
            join transaction in db.RegisterTransactions.AsNoTracking() on line.TransactionId equals transaction.Id
            where transaction.DayId == dayId
            select new FigureLine(transaction.Kind, line.Count, line.LineTotal, line.LineDiscount)).ToListAsync(cancellationToken);
        var taxTotals = await (
            from tax in db.RegisterSaleTaxTotals.AsNoTracking()
            join transaction in db.RegisterTransactions.AsNoTracking() on tax.TransactionId equals transaction.Id
            where transaction.DayId == dayId
            select new FigureTaxTotal(tax.TaxRate, tax.Gross, tax.Net, tax.Tax)).ToListAsync(cancellationToken);

        return Compute(openingBalance, transactions, lines, taxTotals);
    }

    /// <summary>+1 for a sale, −1 for a cancellation (its discounts are reversed), 0 for the other kinds.</summary>
    private static decimal Sign(TransactionKind kind) => kind switch
    {
        TransactionKind.Sale => 1m,
        TransactionKind.Cancellation => -1m,
        _ => 0m,
    };
}
