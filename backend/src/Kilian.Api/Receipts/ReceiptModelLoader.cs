using System.Text.Json;
using Kilian.Api.Company;
using Kilian.Api.Data;
using Kilian.Api.Fiscal;
using Kilian.Api.Hosting;
using Kilian.Api.Pos;
using Kilian.Api.TaxRates;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Receipts;

/// <summary>
/// Builds the <see cref="ReceiptModel"/> of a recorded transaction from stored data only (feature 012, spec FR-024): the company profile version, register name and
/// Kassen-ID snapshotted on the fiscal receipt, the sale lines as stored, the amounts of the transaction and the signature as returned by the cloud cashbox. A reprint therefore
/// reproduces the original even after the company data or an article changed.
/// </summary>
internal static class ReceiptModelLoader
{
    /// <summary>The wording of the signature caption of a receipt printed without a signature (RKSV § 17, spec FR-017).</summary>
    public const string OutageCaption = "Sicherheitseinrichtung ausgefallen";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record TextSignature(string? Caption, string? Data);

    /// <summary>
    /// The model of <paramref name="transactionId"/>, or <c>null</c> when the transaction or its fiscal receipt does not exist. With <paramref name="outage"/> the signature
    /// is the outage caption alone, whatever the stored state (the receipt was handed out before it was signed).
    /// </summary>
    public static async Task<ReceiptModel?> LoadAsync(
        KilianDbContext db,
        ShopClock clock,
        Guid transactionId,
        ReceiptCopyKind copy,
        bool outage,
        CancellationToken cancellationToken)
    {
        var transaction = await db.RegisterTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == transactionId, cancellationToken);
        var fiscal = await db.FiscalReceipts.AsNoTracking().FirstOrDefaultAsync(f => f.TransactionId == transactionId, cancellationToken);
        if (transaction is null || fiscal is null)
        {
            return null;
        }

        var version = await db.CompanyProfileVersions.AsNoTracking().FirstAsync(v => v.Id == fiscal.CompanyProfileVersionId, cancellationToken);
        var kassenId = fiscal.CashBoxIdentification
            ?? await db.Registers.AsNoTracking().Where(r => r.Id == transaction.RegisterId).Select(r => r.CashBoxIdentification).FirstOrDefaultAsync(cancellationToken)
            ?? string.Empty;

        var lines = new List<ReceiptLine>();
        if (transaction.Kind is TransactionKind.Sale or TransactionKind.Cancellation)
        {
            var stored = await db.RegisterSaleLines.AsNoTracking().Where(l => l.TransactionId == transactionId).OrderBy(l => l.Position).ToListAsync(cancellationToken);
            var rateIds = stored.Where(l => l.TaxRateId is not null).Select(l => l.TaxRateId!.Value).Distinct().ToList();
            var categories = await db.TaxRates.AsNoTracking().Where(r => rateIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.RksvCategory, cancellationToken);
            foreach (var line in stored)
            {
                lines.Add(new ReceiptLine
                {
                    Name = line.ArticleName,
                    Quantity = line.Count,
                    UnitPrice = line.UnitPrice,
                    Discount = Math.Sign(line.Count) * line.LineDiscount,
                    DiscountedTotal = line.LineTotal,
                    TaxRate = line.TaxRate,
                    // A line on a Verrechnungskonto has no rate (feature 017, research R12).
                    TaxMarker = line.TaxRateId is { } rateId && line.TaxRate is { } rate
                        ? Marker(categories.GetValueOrDefault(rateId), rate)
                        : ReceiptLayout.ClearingMarker,
                });
            }
        }

        string? cancelsNumber = null;
        if (transaction.CancelsTransactionId is { } cancelsId)
        {
            cancelsNumber = await db.FiscalReceipts.AsNoTracking().Where(f => f.TransactionId == cancelsId).Select(f => f.ReceiptIdentification).FirstOrDefaultAsync(cancellationToken);
        }

        var card = await LoadCardPartAsync(db, transaction, cancellationToken);
        var discount = transaction.DiscountAmount ?? 0m;
        return new ReceiptModel
        {
            Kind = KindOf(transaction.Kind),
            Copy = copy,
            Company = new ReceiptCompany
            {
                Name = version.Name,
                AddressLines = Address(version),
                Uid = version.VatId,
                Phone = version.Phone,
                Email = version.Email,
                Website = version.Website,
                HeaderText = version.HeaderText,
                FooterText = version.FooterText,
                LogoPbm = version.LogoPbm,
            },
            RegisterName = fiscal.RegisterName,
            KassenId = kassenId,
            ReceiptNumber = outage ? null : fiscal.ReceiptIdentification,
            Moment = clock.ToShopTime(transaction.RecordedAt),
            CancelsReceiptNumber = cancelsNumber,
            Reason = transaction.Reason,
            Lines = lines,
            TransactionDiscount = transaction.Kind == TransactionKind.Cancellation ? -discount : discount,
            Total = transaction.Kind is TransactionKind.Deposit or TransactionKind.Withdrawal ? transaction.Amount : transaction.Total ?? 0m,
            Given = transaction.Given,
            Change = transaction.Change,
            CashPart = card is null ? null : transaction.Amount,
            CardAmount = card is null ? null : transaction.CardAmount,
            CardCode = card?.Code,
            CardBrand = card?.Brand,
            CardLast4 = card?.Last4,
            IsRefund = card is not null && transaction.Kind == TransactionKind.Cancellation,
            Signature = SignatureOf(fiscal, outage),
        };
    }

    private sealed record CardPart(string? Code, string? Brand, string? Last4);

    /// <summary>
    /// The card data of a sale or cancellation with a card part (spec FR-032): the payment of the sale, or, for a cancellation, the original payment
    /// that the refund belongs to (<c>CardRefunds.CardPaymentId</c>); <c>null</c> without a card part. A payment that cannot be found still gives a
    /// card part, without code and card.
    /// </summary>
    private static async Task<CardPart?> LoadCardPartAsync(KilianDbContext db, RegisterTransaction transaction, CancellationToken cancellationToken)
    {
        if (transaction.Kind is not (TransactionKind.Sale or TransactionKind.Cancellation) || transaction.CardAmount is null)
        {
            return null;
        }

        var paymentId = transaction.CardPaymentId;
        if (paymentId is null && transaction.CardRefundId is { } refundId)
        {
            paymentId = await db.CardRefunds.AsNoTracking().Where(r => r.Id == refundId).Select(r => (Guid?)r.CardPaymentId).FirstOrDefaultAsync(cancellationToken);
        }

        if (paymentId is null)
        {
            return new CardPart(null, null, null);
        }

        var payment = await db.CardPayments.AsNoTracking().Where(p => p.Id == paymentId)
            .Select(p => new CardPart(p.TransactionCode, p.CardType, p.CardLast4)).FirstOrDefaultAsync(cancellationToken);
        return payment ?? new CardPart(null, null, null);
    }

    private static ReceiptSignature? SignatureOf(FiscalReceipt fiscal, bool outage)
    {
        if (outage || fiscal.Status == FiscalReceiptStatus.Pending)
        {
            return new ReceiptSignature { Caption = OutageCaption };
        }

        return new ReceiptSignature
        {
            QrData = fiscal.QrData,
            Caption = fiscal.SignatureCaption,
            TextLines = TextLines(fiscal.TextSignatures),
        };
    }

    /// <summary>The printable lines of the stored text signatures (<c>Startbeleg</c>, <c>Sammelbeleg von … bis …</c>): caption and data on one line.</summary>
    private static List<string> TextLines(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return (JsonSerializer.Deserialize<List<TextSignature>>(json, Json) ?? [])
                .Select(t => string.Join(' ', new[] { t.Caption, t.Data }.Where(part => !string.IsNullOrWhiteSpace(part))))
                .Where(line => line.Length > 0)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static List<string> Address(CompanyProfileVersion version)
    {
        var lines = new List<string> { version.Street, $"{version.PostalCode} {version.Town}".Trim() };
        if (!string.IsNullOrWhiteSpace(version.Country) && version.Country != "Österreich")
        {
            lines.Add(version.Country);
        }

        return lines.Where(line => line.Length > 0).ToList();
    }

    /// <summary>The marker A to E of the RKSV category (data-model "Marker"); a rate without one is mapped by its percentage like <see cref="FiscalGate"/> does.</summary>
    private static string Marker(RksvCategory? category, decimal percentage) => (category ?? percentage switch
    {
        20m => RksvCategory.Normal,
        10m => RksvCategory.Reduced1,
        13m => RksvCategory.Reduced2,
        0m => RksvCategory.Zero,
        _ => RksvCategory.Special,
    }) switch
    {
        RksvCategory.Normal => "A",
        RksvCategory.Reduced1 => "B",
        RksvCategory.Reduced2 => "C",
        RksvCategory.Zero => "D",
        _ => "E",
    };

    /// <summary>The receipt kind of a transaction kind.</summary>
    public static ReceiptKind KindOf(TransactionKind kind) => kind switch
    {
        TransactionKind.Sale => ReceiptKind.Sale,
        TransactionKind.Cancellation => ReceiptKind.Cancellation,
        TransactionKind.Deposit => ReceiptKind.Deposit,
        TransactionKind.Withdrawal => ReceiptKind.Withdrawal,
        TransactionKind.Start => ReceiptKind.Start,
        TransactionKind.Null => ReceiptKind.Null,
        TransactionKind.Monthly => ReceiptKind.Monthly,
        TransactionKind.Yearly => ReceiptKind.Yearly,
        _ => ReceiptKind.Stop,
    };
}
