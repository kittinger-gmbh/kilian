using System.Globalization;
using System.Text;
using Kilian.Api.Company;
using Kilian.Api.Pos;

namespace Kilian.Api.Receipts;

/// <summary>
/// The layout of a receipt (research R10, items 1 to 13): which rows are printed, in what order, at which pixel position. Pure and
/// deterministic. The renderer draws what this class describes.
/// </summary>
internal static class ReceiptLayout
{
    public const int Columns = 48;

    /// <summary>The marker of the lines on a Verrechnungskonto and of their row of the tax table (feature 017, FR-043).</summary>
    public const string ClearingMarker = "V";

    /// <summary>The name of the Verrechnungskonto amounts, in the tax table and in the day report.</summary>
    private const string ClearingLabel = "Verrechnung (ohne USt)";

    private const int RowHeight = BitmapFont.CellHeight;
    private const int Gap = 12;
    private const int BandHeight = 48;
    private const int TrailingSpace = 24;
    private const string Rule = "------------------------------------------------";

    /// <summary>The rows, the tax table and the height of the image.</summary>
    internal sealed record Result(IReadOnlyList<ReceiptRow> Rows, IReadOnlyList<ReceiptTaxRow> TaxTable, int Height);

    public static Result Build(ReceiptModel model)
    {
        if (model.Kind == ReceiptKind.DayReport && model.DayReport is { } report)
        {
            return BuildDayReport(model, report);
        }

        var builder = new Builder();
        var taxTable = IsSale(model.Kind) ? TaxTable(model) : [];

        builder.Logo(model.Company.LogoPbm);
        Company(builder, model.Company);
        Title(builder, model);
        builder.Space();
        builder.Text($"Kasse: {model.RegisterName}");
        builder.Text($"Kassen-ID: {model.KassenId}");
        var moment = model.Moment.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        builder.Row(model.ReceiptNumber is null ? moment : Pair($"Beleg-Nr. {model.ReceiptNumber}", moment));
        builder.Text(Rule);

        if (IsSale(model.Kind))
        {
            Lines(builder, model);
            Totals(builder, model);
            Payment(builder, model);
            builder.Text(Rule);
            TaxTableRows(builder, taxTable);
        }
        else if (model.Kind is ReceiptKind.Deposit or ReceiptKind.Withdrawal)
        {
            builder.Row(Pair("Betrag EUR", Money(model.Total)), ReceiptRowStyle.Bold);
            if (!string.IsNullOrWhiteSpace(model.Reason))
            {
                builder.Wrapped($"Grund: {model.Reason}");
            }
        }
        else
        {
            builder.Row(Pair("Betrag EUR", Money(model.Total)));
        }

        Signature(builder, model.Signature);
        Footer(builder, model.Company);

        var height = builder.Y + TrailingSpace;
        if (model.Copy == ReceiptCopyKind.None)
        {
            return new Result(builder.Rows, taxTable, height);
        }

        var band = model.Copy == ReceiptCopyKind.Copy ? "BELEGKOPIE" : "ZWEITSCHRIFT – aufbewahren";
        var rows = new List<ReceiptRow> { new(band, ReceiptRowStyle.Band, 0, BandHeight) };
        rows.AddRange(builder.Rows.Select(r => r with { Top = r.Top + BandHeight }));
        rows.Add(new ReceiptRow(band, ReceiptRowStyle.Band, BandHeight + height, BandHeight));
        return new Result(rows, taxTable, BandHeight + height + BandHeight + TrailingSpace);
    }

    /// <summary>
    /// The day report (spec FR-029, research R25; ui-routes "Printed day report"): company name, "Tagesbericht {Datum}", the register, "Abgeschlossen {HH:mm} von {Name}" and the line
    /// "Kein Beleg – nur zur Kontrolle", then the figures of the day, the tax rates, the cash balance and, when counted by denomination, the "Stückelung" table. No logo, number, signature, QR code or tax table.
    /// </summary>
    private static Result BuildDayReport(ReceiptModel model, DayReportData report)
    {
        var builder = new Builder();
        builder.Wrapped(model.Company.Name, ReceiptRowStyle.Bold, center: true);
        builder.Space();
        builder.Wrapped($"Tagesbericht {report.Date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}", ReceiptRowStyle.Bold, center: true);
        builder.Space();
        builder.Wrapped($"Kasse: {model.RegisterName}");
        builder.Wrapped($"Abgeschlossen {report.ClosedAt.ToString("HH:mm", CultureInfo.InvariantCulture)} von {report.ClosedBy}");
        builder.Space();
        builder.Wrapped("Kein Beleg – nur zur Kontrolle", ReceiptRowStyle.Bold, center: true);
        builder.Text(Rule);

        builder.Row(Pair("Anfangsbestand", Money(report.OpeningBalance)));
        builder.Row(Pair("Verkäufe", report.SalesCount.ToString(CultureInfo.InvariantCulture)));
        builder.Row(Pair("Umsatz brutto", Money(report.GrossTurnover)), ReceiptRowStyle.Bold);
        // Only on a day with amounts on a Verrechnungskonto (feature 017, research R6): they are no turnover, but were paid.
        if (report.ClearingTotal is { } clearing)
        {
            builder.Row(Pair(ClearingLabel, Money(clearing)));
            builder.Row(Pair("Eingenommen gesamt", Money(report.GrossTurnover + clearing)), ReceiptRowStyle.Bold);
        }

        builder.Row(Pair("  davon Bar", Money(report.CashTurnover)));
        builder.Row(Pair("  davon Karte", Money(report.CardTurnover)));
        builder.Row(Pair("Retouren", Money(report.ReturnsTotal)));
        builder.Row(Pair($"Stornos ({report.CancellationsCount})", Money(report.CancellationsTotal)));
        builder.Row(Pair("Rabatte", Money(report.DiscountsTotal)));
        builder.Row(Pair($"Einlagen ({report.DepositsCount})", Money(report.Deposits)));
        builder.Row(Pair($"Entnahmen ({report.WithdrawalsCount})", Money(report.Withdrawals)));
        builder.Text(Rule);

        builder.Text("Umsatz je Steuersatz", ReceiptRowStyle.Bold);
        foreach (var tax in report.TaxTotals)
        {
            var rate = tax.Rate.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');
            builder.Row(Pair($"  {rate} %", Money(tax.Gross)));
        }

        builder.Text(Rule);
        builder.Row(Pair("Soll-Bestand", Money(report.Expected)));
        builder.Row(Pair("Gezählt", Money(report.Counted)));
        builder.Row(Pair("Differenz", Money(report.Counted - report.Expected)), ReceiptRowStyle.Bold);

        if (report.Denominations is { Count: > 0 } denominations)
        {
            builder.Text(Rule);
            builder.Text("Stückelung", ReceiptRowStyle.Bold);
            builder.Row($"{"Wert",-16}{"Anzahl",12}{"Summe",20}");
            foreach (var denomination in denominations)
            {
                builder.Row($"{Money(denomination.Value),-16}{denomination.Count.ToString(CultureInfo.InvariantCulture),12}{Money(denomination.Value * denomination.Count),20}");
            }

            builder.Row(Pair("Summe gezählt", Money(denominations.Sum(d => d.Value * d.Count))), ReceiptRowStyle.Bold);
        }

        return new Result(builder.Rows, [], builder.Y + TrailingSpace);
    }

    /// <summary>The amount as printed in German format: <c>1.234,50</c>, two decimals, <c>-</c> for negative.</summary>
    public static string Money(decimal value) =>
        value.ToString("#,##0.00", CultureInfo.InvariantCulture).Replace(',', '\u0001').Replace('.', ',').Replace('\u0001', '.');

    /// <summary>Keeps Latin-1, the euro sign, the en dash and the bullet (card digits); every other code point becomes one <c>?</c>.</summary>
    public static string Sanitize(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var value = rune.Value;
            if (value < 0x20)
            {
                result.Append(' ');
            }
            else if (value < 0x100 || value == 0x20AC || value == 0x2013 || value == 0x2022)
            {
                result.Append((char)value);
            }
            else
            {
                result.Append('?');
            }
        }

        return result.ToString();
    }

    private static bool IsSale(ReceiptKind kind) => kind is ReceiptKind.Sale or ReceiptKind.Cancellation;

    private static void Company(Builder builder, ReceiptCompany company)
    {
        builder.Wrapped(company.Name, ReceiptRowStyle.Bold, center: true);
        foreach (var line in company.AddressLines)
        {
            builder.Wrapped(line, center: true);
        }

        Optional(builder, "UID: ", company.Uid);
        Optional(builder, "Tel.: ", company.Phone);
        Optional(builder, string.Empty, company.Email);
        Optional(builder, string.Empty, company.Website);
        if (!string.IsNullOrWhiteSpace(company.HeaderText))
        {
            builder.Space();
            builder.Wrapped(company.HeaderText, center: true);
        }
    }

    private static void Optional(Builder builder, string prefix, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            builder.Wrapped(prefix + value, center: true);
        }
    }

    private static void Title(Builder builder, ReceiptModel model)
    {
        var title = model.Kind switch
        {
            ReceiptKind.Sale => "Rechnung",
            ReceiptKind.Cancellation => $"Storno zu Beleg {model.CancelsReceiptNumber}",
            ReceiptKind.Deposit => "Einlage",
            ReceiptKind.Withdrawal => "Entnahme",
            ReceiptKind.Start => "Startbeleg",
            ReceiptKind.Null => "Nullbeleg",
            ReceiptKind.Monthly => "Monatsbeleg",
            ReceiptKind.Yearly => "Jahresbeleg",
            _ => "Schlussbeleg",
        };
        builder.Space();
        builder.Wrapped(title, ReceiptRowStyle.Bold, center: true);
    }

    private static void Lines(Builder builder, ReceiptModel model)
    {
        foreach (var line in model.Lines)
        {
            builder.Wrapped(line.Name);
            var count = line.Quantity.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', ',');
            builder.Row(Pair($"{count} x {Money(line.UnitPrice)}", $"{Money(line.Total)} {line.TaxMarker}"));
            if (line.Discount != 0)
            {
                builder.Row(Pair("  Rabatt", Money(-line.Discount)));
            }
        }
    }

    private static void Totals(Builder builder, ReceiptModel model)
    {
        builder.Text(Rule);
        if (model.TransactionDiscount != 0)
        {
            builder.Row(Pair("Zwischensumme", Money(model.Lines.Sum(l => l.Total))));
            builder.Row(Pair("Rabatt", Money(-model.TransactionDiscount)));
        }

        builder.Row(Pair("SUMME EUR", Money(model.Total), Columns / 2), ReceiptRowStyle.DoubleHeight);
    }

    private static void Payment(Builder builder, ReceiptModel model)
    {
        builder.Space();
        if (model.CardAmount is { } cardAmount)
        {
            PaymentWithCard(builder, model, cardAmount);
            return;
        }

        if (model.Total < 0)
        {
            builder.Row(Pair("Auszahlung", Money(-model.Total)));
            return;
        }

        builder.Row(Pair(model.Given is null ? "Bar" : "Bar gegeben", Money(model.Given ?? model.Total)));
        if (model.Given is { } given)
        {
            builder.Row(Pair("Rückgeld", Money(given - model.Total)));
        }
    }

    /// <summary>
    /// The payment parts of a sale or cancellation with a card part (spec FR-032, research R10 item 9): the cash part ("Bar", "Gegeben",
    /// "Rückgeld", or "Auszahlung" for the cash paid out on a cancellation), then "Karte" (or "Karte (Erstattung)") with SumUp's code and the
    /// card. A line without data is left out.
    /// </summary>
    private static void PaymentWithCard(Builder builder, ReceiptModel model, decimal cardAmount)
    {
        if (model.CashPart is { } cash && cash != 0)
        {
            if (cash > 0)
            {
                builder.Row(Pair("Bar", Money(cash)));
                if (model.Given is { } given)
                {
                    builder.Row(Pair("Gegeben", Money(given)));
                    builder.Row(Pair("Rückgeld", Money(model.Change ?? given - cash)));
                }
            }
            else
            {
                builder.Row(Pair("Auszahlung", Money(-cash)));
            }
        }

        builder.Row(Pair(model.IsRefund ? "Karte (Erstattung)" : "Karte", Money(cardAmount)));
        if (!string.IsNullOrWhiteSpace(model.CardCode))
        {
            builder.Wrapped($"SumUp {model.CardCode.Trim()}");
        }

        if (CardLine(model.CardBrand, model.CardLast4) is { } card)
        {
            builder.Wrapped(card);
        }
    }

    /// <summary>"Visa •••• 4242"; brand or digits alone when only one is known; <c>null</c> when neither (the line is left out).</summary>
    private static string? CardLine(string? brand, string? last4)
    {
        var name = BrandName(brand);
        var digits = last4 is { Length: 4 } && last4.All(char.IsAsciiDigit) ? last4 : null;
        return (name, digits) switch
        {
            (null, null) => null,
            (_, null) => name,
            (null, _) => $"•••• {digits}",
            _ => $"{name} •••• {digits}",
        };
    }

    /// <summary>SumUp's upper-case brand in the usual spelling: <c>VISA</c> becomes "Visa", <c>SOME_NEW_BRAND</c> "Some New Brand".</summary>
    private static string? BrandName(string? brand)
    {
        if (string.IsNullOrWhiteSpace(brand))
        {
            return null;
        }

        var words = brand.Trim().Split(['_', ' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Select(w => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));
    }

    /// <summary>
    /// Gross per marker is the sum of the stored line totals, which already hold each line's share of the transaction discount. Net and
    /// tax come from <see cref="PosMath.TaxFromGross"/>, as for the stored tax totals of the transaction, so the receipt shows the same
    /// amounts as the sale and the day closing. The lines on a Verrechnungskonto (marker "V") have a gross amount only, so that the gross
    /// amounts still add up to the total (feature 017, FR-043).
    /// </summary>
    private static List<ReceiptTaxRow> TaxTable(ReceiptModel model) =>
        model.Lines
            .GroupBy(l => l.TaxMarker, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var gross = g.Sum(l => l.DiscountedTotal);
                if (g.First().TaxRate is not { } rate)
                {
                    return new ReceiptTaxRow(g.Key, null, null, null, gross);
                }

                var split = PosMath.TaxFromGross(gross, rate);
                return new ReceiptTaxRow(g.Key, rate, split.Net, split.Tax, gross);
            })
            .ToList();

    private static void TaxTableRows(Builder builder, List<ReceiptTaxRow> table)
    {
        if (table.Count == 0)
        {
            return;
        }

        builder.Row($"{"Satz",-10}{"Netto",12}{"MwSt",12}{"Brutto",14}");
        foreach (var row in table)
        {
            if (row.Rate is null)
            {
                builder.Row($"{row.Marker + " " + ClearingLabel,-34}{Money(row.Gross),14}");
                continue;
            }

            var rate = row.Rate.Value.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');
            builder.Row($"{row.Marker + " " + rate + "%",-10}{Money(row.Net!.Value),12}{Money(row.Tax!.Value),12}{Money(row.Gross),14}");
        }
    }

    private static void Signature(Builder builder, ReceiptSignature? signature)
    {
        if (signature is null)
        {
            return;
        }

        builder.Space();
        if (signature.QrData is not null)
        {
            builder.Qr(signature.QrData);
        }

        if (!string.IsNullOrWhiteSpace(signature.Caption))
        {
            builder.Wrapped(signature.Caption, signature.QrData is null ? ReceiptRowStyle.Bold : ReceiptRowStyle.Regular, center: true);
        }

        foreach (var text in signature.TextLines)
        {
            builder.Wrapped(text, center: true);
        }
    }

    private static void Footer(Builder builder, ReceiptCompany company)
    {
        if (string.IsNullOrWhiteSpace(company.FooterText))
        {
            return;
        }

        builder.Space();
        builder.Wrapped(company.FooterText, center: true);
    }

    /// <summary>Left text and right text in one row of exactly <paramref name="columns"/> characters (48, or 24 for double width); the left text is cut when both do not fit.</summary>
    private static string Pair(string left, string right, int columns = Columns)
    {
        left = Sanitize(left);
        right = Sanitize(right);
        var room = Math.Max(0, columns - right.Length - 1);
        if (left.Length > room)
        {
            left = left[..room];
        }

        return left + new string(' ', Math.Max(0, columns - left.Length - right.Length)) + right;
    }

    private static IEnumerable<string> Wrap(string text)
    {
        // Split first: Sanitize turns every control character, so also a line break, into a space.
        foreach (var paragraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').Select(Sanitize))
        {
            var current = new StringBuilder();
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var rest = word;
                while (rest.Length > Columns)
                {
                    if (current.Length > 0)
                    {
                        yield return current.ToString();
                        current.Clear();
                    }

                    yield return rest[..Columns];
                    rest = rest[Columns..];
                }

                if (current.Length > 0 && current.Length + 1 + rest.Length > Columns)
                {
                    yield return current.ToString();
                    current.Clear();
                }

                if (current.Length > 0)
                {
                    current.Append(' ');
                }

                current.Append(rest);
            }

            if (current.Length > 0)
            {
                yield return current.ToString();
            }
        }
    }

    private sealed class Builder
    {
        public List<ReceiptRow> Rows { get; } = [];

        public int Y { get; private set; }

        public void Space() => Y += Gap;

        public void Text(string text, ReceiptRowStyle style = ReceiptRowStyle.Regular) => Row(Sanitize(text), style);

        /// <summary>Adds a row whose text is already sanitized and at most 48 characters.</summary>
        public void Row(string text, ReceiptRowStyle style = ReceiptRowStyle.Regular)
        {
            var height = style == ReceiptRowStyle.DoubleHeight ? 2 * RowHeight : RowHeight;
            Rows.Add(new ReceiptRow(text, style, Y, height));
            Y += height;
        }

        public void Wrapped(string text, ReceiptRowStyle style = ReceiptRowStyle.Regular, bool center = false)
        {
            foreach (var line in Wrap(text))
            {
                Row(center ? new string(' ', (Columns - line.Length) / 2) + line : line, style);
            }
        }

        public void Logo(byte[]? pbm)
        {
            if (pbm is not null && Pbm.TryParse(pbm, out var image, out _) && image is not null)
            {
                Rows.Add(new ReceiptRow(string.Empty, ReceiptRowStyle.Logo, Y, image.Height));
                Y += image.Height + Gap;
            }
        }

        public void Qr(string data)
        {
            var height = QrImage.RowHeight(data);
            Rows.Add(new ReceiptRow(string.Empty, ReceiptRowStyle.Qr, Y, height));
            Y += height;
        }
    }
}
