using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.Receipts;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Pos;

/// <summary>The <c>TransactionRef</c> schema: another transaction of the register (a sale and its cancellation).</summary>
public sealed record TransactionRef(Guid Id, int Number);

/// <summary>The register of a transaction as shown inside it.</summary>
public sealed record TransactionRegisterRef(Guid Id, string Name);

/// <summary>
/// The <c>SaleLine</c> schema; the article name, EAN, tax rate and account are the copies taken at finalize. The last three members are the
/// customer fields of feature 015 (<c>SaleLineCustomerFields</c>): the percent, the source (<c>none</c>, <c>entered</c>, <c>customer</c>) and
/// the eligibility recorded when the line was added.
/// </summary>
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
    decimal? TaxRate,
    ProceedsAccountRef Account,
    decimal? LineDiscountPercent,
    string LineDiscountSource,
    bool CustomerDiscountEligible)
{
    /// <summary>The contract's <c>LineDiscountSourceStored</c> value of a stored source.</summary>
    public static string SourceName(Pos.LineDiscountSource source) => source switch
    {
        Pos.LineDiscountSource.Entered => "entered",
        Pos.LineDiscountSource.CustomerDefault => "customer",
        _ => "none",
    };
}

/// <summary>The <c>CustomerLink</c> schema: the customer of a transaction list row, with the status as it is now.</summary>
public sealed record CustomerLinkResponse(Guid Id, string DisplayName, string Status)
{
    /// <summary>The link of a customer as it is now; an anonymised customer shows its anonymised name.</summary>
    public static CustomerLinkResponse From(Customers.Customer customer) =>
        new(customer.Id, Customers.CustomerSummary.DisplayNameOf(customer), Customers.CustomerHistory.StatusName(customer.Status));

    /// <summary>A link for a customer row that no longer exists (should not happen: the sale references it).</summary>
    public static CustomerLinkResponse Missing(Guid id) => new(id, "Anonymisierter Kunde", "anonymised");
}

/// <summary>
/// The <c>SaleCustomer</c> schema: the customer link plus the snapshot the sale or cancellation stored (the discount percent and level name
/// as the till showed them, and the customer discount total in euros).
/// </summary>
public sealed record SaleCustomerResponse(
    Guid Id,
    string DisplayName,
    string Status,
    decimal DiscountPercent,
    string? DiscountLevelName,
    decimal CustomerDiscount);

/// <summary>The <c>TaxTotal</c> schema: gross, net and tax of one tax rate.</summary>
public sealed record TaxTotalResponse(decimal TaxRate, decimal Gross, decimal Net, decimal Tax);

/// <summary>The transaction discount: how it was entered and the euros it resulted in.</summary>
public sealed record TransactionDiscountResponse(string Kind, decimal Value, decimal Amount);

/// <summary>The <c>CardPart</c> schema (feature 013): the card part of a sale or cancellation (negative on a cancellation) with the terminal, SumUp's receipt code and, since feature 012, the card brand and last four digits SumUp reported (<c>null</c> when it reported none).</summary>
public sealed record CardPartResponse(decimal Amount, string TerminalName, string? TransactionCode, DateTimeOffset PaidAt, string? CardType = null, string? CardLast4 = null);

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
    decimal? CardAmount,
    CardPartResponse? Card,
    decimal? TurnoverAfter,
    Guid? StockMovementId,
    TransactionFiscal? Fiscal,
    ReceiptPrintRef? ReceiptPrint,
    ReceiptPrintSummary Prints,
    ReceiptPrintSummary Print)
{
    /// <summary>Sales and cancellations: the line totals of the return lines (as in the transaction list); <c>null</c> for cash movements.</summary>
    public decimal? ReturnsTotal { get; init; }

    /// <summary>Sales and cancellations: the transaction discount plus the line discounts (as in the transaction list); <c>null</c> for cash movements.</summary>
    public decimal? DiscountsTotal { get; init; }

    /// <summary>Sales and cancellations: the customer of the transaction with the snapshot it stored; <c>null</c> without customer and for cash movements.</summary>
    public SaleCustomerResponse? Customer { get; init; }

    /// <summary>
    /// The sum of the lines on a Verrechnungskonto (feature 017), which are in no tax total: <see cref="Total"/> is the gross of
    /// <see cref="TaxTotals"/> plus this. <c>null</c> without such lines.
    /// </summary>
    public decimal? ClearingTotal { get; init; }

    /// <summary>The contract's <c>PaymentMethod</c> value of a stored payment method (<c>cash</c>, <c>card</c>, <c>cashAndCard</c>); <c>null</c> for cash movements.</summary>
    public static string? PaymentMethodName(Pos.PaymentMethod? method) => method switch
    {
        null => null,
        Pos.PaymentMethod.Card => "card",
        Pos.PaymentMethod.CashAndCard => "cashAndCard",
        _ => "cash",
    };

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
        if (row is null || row.DayId is null)
        {
            // The special receipts (kinds 5 to 9) have no business day and are listed in the Fiskalisierung tab only (research R25).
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

        CardPartResponse? card = null;
        if (row.CardPaymentId is { } cardPaymentId && row.CardAmount is { } cardAmount)
        {
            card = await db.CardPayments.AsNoTracking().Where(p => p.Id == cardPaymentId)
                .Select(p => new CardPartResponse(cardAmount, p.TerminalName, p.TransactionCode, p.EndedAt ?? row.RecordedAt, p.CardType, p.CardLast4))
                .FirstOrDefaultAsync(cancellationToken);
        }

        var fiscalReceipt = await db.FiscalReceipts.AsNoTracking().FirstOrDefaultAsync(f => f.TransactionId == row.Id, cancellationToken);
        var prints = await db.ReceiptPrints.AsNoTracking().Where(p => p.TransactionId == row.Id).ToListAsync(cancellationToken);
        var automaticPrint = prints.Where(p => p.Automatic).OrderBy(p => p.RequestedAt).ThenBy(p => p.Id).FirstOrDefault();

        var isSaleKind = row.Kind is TransactionKind.Sale or TransactionKind.Cancellation;
        SaleCustomerResponse? customer = null;
        if (isSaleKind && row.CustomerId is { } customerId)
        {
            var linked = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken);
            var link = linked is null ? CustomerLinkResponse.Missing(customerId) : CustomerLinkResponse.From(linked);
            customer = new SaleCustomerResponse(
                link.Id,
                link.DisplayName,
                link.Status,
                row.CustomerDiscountPercent ?? 0m,
                row.CustomerDiscountLevelName,
                row.CustomerDiscountAmount ?? 0m);
        }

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
                l.Position, l.ArticleId, l.ArticleName, l.Ean?.Trim(), l.Count, l.UnitPrice, l.LineDiscount, l.DistributedDiscount, l.LineTotal, l.TaxRate, accounts[l.AccountId],
                l.LineDiscountPercent, SaleLineResponse.SourceName(l.LineDiscountSource), l.CustomerDiscountEligible)).ToList(),
            row.Subtotal,
            row.DiscountKind is { } kind
                ? new TransactionDiscountResponse(kind == DiscountKind.Percent ? "percent" : "amount", row.DiscountValue!.Value, row.DiscountAmount!.Value)
                : null,
            row.Total,
            taxTotals.Select(t => new TaxTotalResponse(t.TaxRate, t.Gross, t.Net, t.Tax)).ToList(),
            row.Kind == TransactionKind.Cancellation && row.CardAmount is not null
                ? (row.Amount == 0m ? "card" : "cashAndCard")
                : PaymentMethodName(row.PaymentMethod),
            row.Given,
            row.Change,
            row.CardAmount,
            card,
            row.TurnoverAfter,
            row.StockMovementId,
            fiscalReceipt is null ? null : TransactionFiscal.From(fiscalReceipt),
            automaticPrint is null ? null : ReceiptPrintRef.From(automaticPrint),
            ReceiptPrintSummary.From(prints),
            ReceiptPrintSummary.From(prints))
        {
            ReturnsTotal = isSaleKind ? lines.Where(l => DayFigures.IsReturnLine(row.Kind, l.Count)).Sum(l => l.LineTotal) : null,
            DiscountsTotal = isSaleKind ? DayFigures.Sign(row.Kind) * ((row.DiscountAmount ?? 0m) + lines.Sum(l => l.LineDiscount)) : null,
            Customer = customer,
            ClearingTotal = lines.Any(l => l.TaxRateId is null) ? lines.Where(l => l.TaxRateId is null).Sum(l => l.LineTotal) : null,
        };
    }
}

/// <summary>
/// The <c>RegisterTransaction</c> schema: one row of the overview's transaction list (the journal fields, the line count, the cancellation
/// links and, for sales and cancellations, the total, returns and discounts; lines and payment only in <see cref="RegisterTransactionDetails"/>).
/// </summary>
public sealed record RegisterTransactionSummary(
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
    string? PaymentMethod,
    ReceiptPrintSummary Print)
{
    /// <summary>Sales and cancellations: the total, cash part plus card part (negative on a cancellation); <c>null</c> for cash movements.</summary>
    public decimal? Total { get; init; }

    /// <summary>Sales and cancellations: the line totals of the return lines (negative on a sale, positive on a cancellation that reverts them); <c>null</c> for cash movements.</summary>
    public decimal? ReturnsTotal { get; init; }

    /// <summary>Sales and cancellations: the transaction discount plus the line discounts (positive on a sale, negative on a cancellation); <c>null</c> for cash movements.</summary>
    public decimal? DiscountsTotal { get; init; }

    /// <summary>Sales and cancellations: the customer of the transaction (<c>CustomerLink</c>); <c>null</c> without customer and for cash movements.</summary>
    public CustomerLinkResponse? Customer { get; init; }

    /// <summary>
    /// The rows of one page of a business day, in the given order, with the line count of each sale or cancellation and the links between a
    /// sale and its cancellation (both directions, also when the other side is on another page).
    /// </summary>
    public static async Task<List<RegisterTransactionSummary>> ForRowsAsync(
        KilianDbContext db,
        IReadOnlyList<RegisterTransaction> rows,
        CancellationToken cancellationToken)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var lines = await db.RegisterSaleLines.AsNoTracking().Where(l => ids.Contains(l.TransactionId))
            .Select(l => new { l.TransactionId, l.Count, l.LineTotal, l.LineDiscount })
            .ToListAsync(cancellationToken);
        var linesOf = lines.ToLookup(l => l.TransactionId);

        var customerIds = rows.Where(r => r.CustomerId is not null).Select(r => r.CustomerId!.Value).Distinct().ToList();
        var customers = customerIds.Count == 0
            ? new Dictionary<Guid, Customers.Customer>()
            : await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);

        var cancelledBy = await db.RegisterTransactions.AsNoTracking()
            .Where(t => t.CancelsTransactionId != null && ids.Contains(t.CancelsTransactionId.Value))
            .Select(t => new { Target = t.CancelsTransactionId!.Value, Ref = new TransactionRef(t.Id, t.Number) })
            .ToDictionaryAsync(x => x.Target, x => x.Ref, cancellationToken);

        var cancelTargets = rows.Where(r => r.CancelsTransactionId is not null).Select(r => r.CancelsTransactionId!.Value).ToList();
        var cancels = await db.RegisterTransactions.AsNoTracking().Where(t => cancelTargets.Contains(t.Id))
            .Select(t => new TransactionRef(t.Id, t.Number))
            .ToDictionaryAsync(t => t.Id, cancellationToken);

        // Feature 012 (research R25): every row carries its print status, so the review offers "Beleg drucken" or "Belegkopie drucken".
        var prints = (await db.ReceiptPrints.AsNoTracking().Where(p => ids.Contains(p.TransactionId)).ToListAsync(cancellationToken))
            .GroupBy(p => p.TransactionId)
            .ToDictionary(g => g.Key, g => ReceiptPrintSummary.From(g.ToList()));

        return rows.Select(row =>
        {
            var isSaleKind = row.Kind is TransactionKind.Sale or TransactionKind.Cancellation;
            var own = linesOf[row.Id].ToList();
            return new RegisterTransactionSummary(
            row.Id,
            row.Number,
            RegisterTransactionDetails.KindName(row.Kind),
            row.RecordedAt,
            row.RecordedByName,
            row.Amount,
            row.BalanceAfter,
            row.Reason,
            isSaleKind ? own.Count : null,
            cancelledBy.GetValueOrDefault(row.Id),
            row.CancelsTransactionId is { } target ? cancels.GetValueOrDefault(target) : null,
            RegisterTransactionDetails.PaymentMethodName(row.PaymentMethod),
            prints.GetValueOrDefault(row.Id) ?? ReceiptPrintSummary.From([]))
            {
                Total = isSaleKind ? row.Total ?? row.Amount : null,
                ReturnsTotal = isSaleKind ? own.Where(l => DayFigures.IsReturnLine(row.Kind, l.Count)).Sum(l => l.LineTotal) : null,
                DiscountsTotal = isSaleKind
                    ? DayFigures.Sign(row.Kind) * ((row.DiscountAmount ?? 0m) + own.Sum(l => l.LineDiscount))
                    : null,
                Customer = isSaleKind && row.CustomerId is { } customerId
                    ? customers.TryGetValue(customerId, out var linked) ? CustomerLinkResponse.From(linked) : CustomerLinkResponse.Missing(customerId)
                    : null,
            };
        }).ToList();
    }
}
