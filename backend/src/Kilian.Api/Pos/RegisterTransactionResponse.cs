using Kilian.Api.Data;
using Kilian.Api.ProceedsAccounts;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>The <c>TransactionRef</c> schema: another transaction of the register (a sale and its cancellation).</summary>
public sealed record TransactionRef(Guid Id, int Number);

/// <summary>The register of a transaction as shown inside it.</summary>
public sealed record TransactionRegisterRef(Guid Id, string Name);

/// <summary>The <c>SaleLine</c> schema; the article name, EAN, tax rate and account are the copies taken at finalize.</summary>
public sealed record SaleLineResponse(
    int Position,
    Guid ArticleId,
    string ArticleName,
    string? Ean,
    decimal Count,
    decimal UnitPrice,
    decimal LineDiscount,
    decimal DistributedDiscount,
    decimal LineTotal,
    decimal TaxRate,
    ProceedsAccountRef Account);

/// <summary>The <c>TaxTotal</c> schema: gross, net and tax of one tax rate.</summary>
public sealed record TaxTotalResponse(decimal TaxRate, decimal Gross, decimal Net, decimal Tax);

/// <summary>The transaction discount: how it was entered and the euros it resulted in.</summary>
public sealed record TransactionDiscountResponse(string Kind, decimal Value, decimal Amount);

/// <summary>
/// The <c>RegisterTransactionDetails</c> schema of the API contract (a <c>RegisterTransaction</c> plus the register, the business day and, for
/// sales and cancellations, lines, totals, tax totals, payment and the stock movement). Sale-only members are <c>null</c> for cash movements.
/// </summary>
public sealed record RegisterTransactionDetails(
    Guid Id,
    int Number,
    string Kind,
    DateTimeOffset RecordedAt,
    string RecordedBy,
    decimal Amount,
    decimal BalanceAfter,
    string? Reason,
    int? LineCount,
    TransactionRef? CancelledBy,
    TransactionRef? Cancels,
    TransactionRegisterRef Register,
    DateOnly BusinessDay,
    IReadOnlyList<SaleLineResponse> Lines,
    decimal? Subtotal,
    TransactionDiscountResponse? Discount,
    decimal? Total,
    IReadOnlyList<TaxTotalResponse> TaxTotals,
    string? PaymentMethod,
    decimal? Given,
    decimal? Change,
    decimal? TurnoverAfter,
    Guid? StockMovementId)
{
    /// <summary>The contract's <c>TransactionKind</c> value.</summary>
    public static string KindName(TransactionKind kind) => kind switch
    {
        TransactionKind.Sale => "sale",
        TransactionKind.Cancellation => "cancellation",
        TransactionKind.Deposit => "deposit",
        _ => "withdrawal",
    };

    /// <summary>
    /// Reads one transaction of the register with everything it shows, or <c>null</c> when the register has no such transaction. Plain reads
    /// outside any transaction: a stored transaction never changes (nothing updates it).
    /// </summary>
    public static async Task<RegisterTransactionDetails?> LoadAsync(
        KilianDbContext db,
        Guid registerId,
        Guid transactionId,
        CancellationToken cancellationToken)
    {
        var row = await db.RegisterTransactions.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == transactionId && t.RegisterId == registerId, cancellationToken);
        if (row is null)
        {
            return null;
        }

        var registerName = await db.Registers.AsNoTracking().Where(r => r.Id == registerId).Select(r => r.Name).FirstAsync(cancellationToken);
        var businessDay = await db.RegisterDays.AsNoTracking().Where(d => d.Id == row.DayId).Select(d => d.Date).FirstAsync(cancellationToken);
        var lines = await db.RegisterSaleLines.AsNoTracking().Where(l => l.TransactionId == row.Id).OrderBy(l => l.Position).ToListAsync(cancellationToken);
        var accountIds = lines.Select(l => l.AccountId).Distinct().ToList();
        var accounts = (await db.ProceedsAccounts.AsNoTracking().Where(a => accountIds.Contains(a.Id)).ToListAsync(cancellationToken))
            .ToDictionary(a => a.Id, ProceedsAccountRef.From);
        var taxTotals = await db.RegisterSaleTaxTotals.AsNoTracking().Where(t => t.TransactionId == row.Id)
            .OrderBy(t => t.TaxRate).ToListAsync(cancellationToken);
        var cancelledBy = await db.RegisterTransactions.AsNoTracking().Where(t => t.CancelsTransactionId == row.Id)
            .Select(t => new TransactionRef(t.Id, t.Number)).FirstOrDefaultAsync(cancellationToken);
        TransactionRef? cancels = null;
        if (row.CancelsTransactionId is { } cancelsId)
        {
            cancels = await db.RegisterTransactions.AsNoTracking().Where(t => t.Id == cancelsId)
                .Select(t => new TransactionRef(t.Id, t.Number)).FirstOrDefaultAsync(cancellationToken);
        }

        var isSaleKind = row.Kind is TransactionKind.Sale or TransactionKind.Cancellation;
        return new RegisterTransactionDetails(
            row.Id,
            row.Number,
            KindName(row.Kind),
            row.RecordedAt,
            row.RecordedByName,
            row.Amount,
            row.BalanceAfter,
            row.Reason,
            isSaleKind ? lines.Count : null,
            cancelledBy,
            cancels,
            new TransactionRegisterRef(registerId, registerName),
            businessDay,
            lines.Select(l => new SaleLineResponse(
                l.Position, l.ArticleId, l.ArticleName, l.Ean?.Trim(), l.Count, l.UnitPrice, l.LineDiscount, l.DistributedDiscount, l.LineTotal, l.TaxRate, accounts[l.AccountId])).ToList(),
            row.Subtotal,
            row.DiscountKind is { } kind
                ? new TransactionDiscountResponse(kind == DiscountKind.Percent ? "percent" : "amount", row.DiscountValue!.Value, row.DiscountAmount!.Value)
                : null,
            row.Total,
            taxTotals.Select(t => new TaxTotalResponse(t.TaxRate, t.Gross, t.Net, t.Tax)).ToList(),
            row.PaymentMethod is null ? null : "cash",
            row.Given,
            row.Change,
            row.TurnoverAfter,
            row.StockMovementId);
    }
}
