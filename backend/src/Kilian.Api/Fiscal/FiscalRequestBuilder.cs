using System.Globalization;
using System.Text;
using System.Text.Json;
using Kilian.Api.Pos;
using Kilian.Api.TaxRates;

namespace Kilian.Api.Fiscal;

/// <summary>
/// One sale line as the builder needs it (filled by the recorders from <c>RegisterSaleLine</c> and the tax rate's RKSV category). A line on a
/// Verrechnungskonto (feature 017) has neither <paramref name="TaxRate"/> nor <paramref name="Category"/>.
/// </summary>
public sealed record FiscalRequestLine(string Name, string ProductNumber, decimal Count, decimal LineTotal, decimal? TaxRate, RksvCategory? Category);

/// <summary>The data of one transaction the builder turns into a receipt request (feature 012, research R4).</summary>
public sealed record FiscalRequestInput(
    Guid QueueId,
    Guid RegisterId,
    Guid TransactionId,
    DateTimeOffset RecordedAt,
    TransactionKind Kind,
    PaymentMethod? PaymentMethod,
    decimal Amount,
    decimal? Given,
    decimal? Change,
    decimal? CardAmount,
    IReadOnlyList<FiscalRequestLine> Lines,
    Guid? CancelsTransactionId,
    FiscalRequestMode Mode);

/// <summary>A request cannot be built; <see cref="Code"/> is the stable error code.</summary>
public sealed class FiscalRequestException(string code, string message, IReadOnlyList<string>? details = null) : Exception(message)
{
    public string Code { get; } = code;

    public IReadOnlyList<string> Details { get; } = details ?? [];
}

/// <summary>
/// Builds the PosSystem API v2 receipt request of a transaction (pure; research R4 and R22). Values are the v2 cases
/// <c>0x4154_2000_gggg_txcc</c>. The v0 fallback table is not built here: TODO spike S1 (T007) decides whether the v0 helper is needed; if so,
/// add it as a separate table next to the v2 one, selected by the cloud cashbox's reported API version (research R3).
/// The cashbox id is a placeholder the connector replaces (research R4 "Common fields"). <c>cbUser</c> and card details are never sent.
/// </summary>
public static class FiscalRequestBuilder
{
    /// <summary>The <c>ftCashBoxID</c> the connector replaces with the real one.</summary>
    public const string CashBoxPlaceholder = "00000000-0000-0000-0000-000000000000";

    private const long Country = 0x4154_2000_0000_0000;

    private const long SaleCase = Country | 0x0001;
    private const long PaymentTransferCase = Country | 0x0002;
    private const long NullCase = Country | 0x2000;
    private const long MonthlyCase = Country | 0x2012;
    private const long YearlyCase = Country | 0x2013;
    private const long StartCase = Country | 0x4001;
    private const long StopCase = Country | 0x4002;

    /// <summary>Receipt flag IsVoid (gggg 0004).</summary>
    private const long VoidReceiptFlag = 0x0004L << 16;

    /// <summary>Receipt flag for late signing (gggg 0001).</summary>
    private const long LateFlag = 0x0001L << 16;

    /// <summary>ReceiptRequest flag (gggg 8000): ask whether the receipt was already signed (research R6).</summary>
    private const long LookupFlag = 0x8000L << 16;

    /// <summary>Charge item flag IsVoid (gggg 0001), research R4.</summary>
    private const long VoidChargeFlag = 0x0001L << 16;

    /// <summary>Charge item flag for return lines (gggg 0002), research R4; the docs list 0002 as the training flag (S1 checks).</summary>
    private const long ReturnChargeFlag = 0x0002L << 16;

    private const long GoodsChargeItem = Country | 0x0010;

    /// <summary>
    /// A line on a Verrechnungskonto (feature 017, research R13): "not own sales" with zero VAT, sent with <c>VATRate</c> 0.
    /// <para>
    /// UNCONFIRMED: the combined value is derived from the documented digits, no fiskaltrust page lists it, and the sandbox check (T014) has
    /// not confirmed that it is accepted and counted in the 0 % group. If it is not, use the fallback <c>0x4154_2000_0000_0017</c> (goods,
    /// zero rate), which 0 % sales already use.
    /// </para>
    /// </summary>
    private const long ClearingChargeItem = Country | 0x0067;
    private const long CashTransferChargeItem = Country | 0x00A8;
    private const long CashPayItem = Country | 0x0001;
    private const long CardPayItem = Country | 0x0002;
    private const long ChangePayItem = Country | 0x0020_0001;

    private sealed record Charge(string Description, string ProductNumber, decimal Quantity, decimal Amount, decimal VatRate, long Case);

    private sealed record Pay(string Description, decimal Amount, long Case);

    /// <summary>The <c>ftReceiptCase</c> of a transaction kind in a request mode (what <see cref="Build"/> writes; stored on <c>FiscalReceipts.ReceiptCase</c>).</summary>
    public static long ReceiptCaseOf(TransactionKind kind, FiscalRequestMode mode) =>
        ReceiptCase(kind) | ModeFlag(mode) | (kind == TransactionKind.Cancellation ? VoidReceiptFlag : 0);

    /// <summary>
    /// The body of the lookup or late request of a receipt (research R6): the frozen <paramref name="normalBody"/> with the mode's flag added to <c>ftReceiptCase</c> and everything else
    /// unchanged, so the original <c>cbReceiptReference</c> and <c>cbReceiptMoment</c> stay. Never rebuilt from the data, so a changed tax category or company setting cannot alter it.
    /// </summary>
    public static string WithMode(string normalBody, FiscalRequestMode mode)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(normalBody)?.AsObject() ?? throw new InvalidOperationException("The stored request is not an object.");
        var current = (long)node["ftReceiptCase"]!.AsValue().GetValue<ulong>();
        node["ftReceiptCase"] = current | ModeFlag(mode);
        return node.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>Builds the request JSON for <paramref name="input"/>.</summary>
    /// <exception cref="FiscalRequestException"><c>missingRksvCategory</c> (Details: the article names), <c>unbalanced</c> or <c>missingPreviousReference</c>.</exception>
    public static string Build(FiscalRequestInput input)
    {
        var receiptCase = ReceiptCase(input.Kind) | ModeFlag(input.Mode);
        var charges = new List<Charge>();
        var pays = new List<Pay>();

        switch (input.Kind)
        {
            case TransactionKind.Sale or TransactionKind.Cancellation:
                var isVoid = input.Kind == TransactionKind.Cancellation;
                if (isVoid && input.CancelsTransactionId is null)
                    throw new FiscalRequestException("missingPreviousReference", "A cancellation needs the cancelled transaction.");
                var missing = input.Lines.Where(l => l.TaxRate is not null && l.Category is null).Select(l => l.Name).ToList();
                if (missing.Count > 0)
                    throw new FiscalRequestException("missingRksvCategory", "Tax rates without RKSV category: " + string.Join(", ", missing), missing);
                foreach (var line in input.Lines)
                {
                    var flag = isVoid ? VoidChargeFlag : line.Count < 0 ? ReturnChargeFlag : 0;
                    var chargeCase = line.TaxRate is null ? ClearingChargeItem : GoodsChargeItem | CategoryDigit(line.Category!.Value);
                    charges.Add(new Charge(line.Name, line.ProductNumber, line.Count, line.LineTotal, line.TaxRate ?? 0, chargeCase | flag));
                }

                AddPayments(input, pays);
                if (isVoid)
                    receiptCase |= VoidReceiptFlag;
                break;
            case TransactionKind.Deposit or TransactionKind.Withdrawal:
                charges.Add(new Charge(input.Kind == TransactionKind.Deposit ? "Einlage" : "Entnahme", "", 1, input.Amount, 0, CashTransferChargeItem));
                pays.Add(new Pay("Bar", input.Amount, CashPayItem));
                break;
        }

        if (charges.Sum(c => c.Amount) != pays.Sum(p => p.Amount))
            throw new FiscalRequestException("unbalanced", "The charge items and the pay items do not add up.");

        using var stream = new MemoryStream();
        // Relaxed escaping keeps "Rückgeld" readable in the stored body; the body is sent as UTF-8 JSON.
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("ftCashBoxID", CashBoxPlaceholder);
            writer.WriteString("ftQueueID", input.QueueId);
            writer.WriteString("cbTerminalID", input.RegisterId);
            writer.WriteString("cbReceiptReference", input.TransactionId);
            writer.WriteString("cbReceiptMoment", input.RecordedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture));
            writer.WriteNumber("ftReceiptCase", receiptCase);
            writer.WriteStartArray("cbChargeItems");
            foreach (var charge in charges)
            {
                writer.WriteStartObject();
                writer.WriteNumber("Quantity", charge.Quantity);
                writer.WriteString("Description", charge.Description);
                writer.WriteNumber("Amount", charge.Amount);
                writer.WriteNumber("VATRate", charge.VatRate);
                writer.WriteString("ProductNumber", charge.ProductNumber);
                writer.WriteNumber("ftChargeItemCase", charge.Case);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("cbPayItems");
            foreach (var pay in pays)
            {
                writer.WriteStartObject();
                writer.WriteString("Description", pay.Description);
                writer.WriteNumber("Amount", pay.Amount);
                writer.WriteNumber("ftPayItemCase", pay.Case);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            if (input.Kind == TransactionKind.Cancellation)
                writer.WriteString("cbPreviousReceiptReference", input.CancelsTransactionId!.Value);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void AddPayments(FiscalRequestInput input, List<Pay> pays)
    {
        // Cash part: only when the payment method has one (research R4); Given when entered, else the cash part Amount.
        if (input.PaymentMethod != PaymentMethod.Card)
        {
            var cash = input.Given ?? input.Amount;
            if (cash != 0)
                pays.Add(new Pay("Bar", cash, CashPayItem));
            if (input.Change is { } change && change != 0)
                pays.Add(new Pay("Rückgeld", -change, ChangePayItem));
        }

        // Card part (research R22): one non-cash item; a cancellation carries the negated amount already.
        if (input.CardAmount is { } card && card != 0)
            pays.Add(new Pay("Karte", card, CardPayItem));
    }

    private static long ReceiptCase(TransactionKind kind) =>
        kind switch
        {
            TransactionKind.Sale or TransactionKind.Cancellation => SaleCase,
            TransactionKind.Deposit or TransactionKind.Withdrawal => PaymentTransferCase,
            TransactionKind.Start => StartCase,
            TransactionKind.Null => NullCase,
            TransactionKind.Monthly => MonthlyCase,
            TransactionKind.Yearly => YearlyCase,
            TransactionKind.Stop => StopCase,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    private static long ModeFlag(FiscalRequestMode mode) =>
        mode switch
        {
            FiscalRequestMode.Normal => 0,
            FiscalRequestMode.Late => LateFlag,
            FiscalRequestMode.Lookup => LookupFlag,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };

    /// <summary>The V of <c>0x4154_2000_0000_001V</c> (research R4): normal 3, reduced-1 1, reduced-2 2, zero 7, special 4.</summary>
    private static long CategoryDigit(RksvCategory category) =>
        category switch
        {
            RksvCategory.Normal => 3,
            RksvCategory.Reduced1 => 1,
            RksvCategory.Reduced2 => 2,
            RksvCategory.Zero => 7,
            RksvCategory.Special => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(category), category, null),
        };
}
