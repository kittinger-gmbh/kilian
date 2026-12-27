using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kilian.Api.Receipts;
using ZXing;
using ZXing.Common;

namespace Kilian.Api.UnitTests.Receipts;

/// <summary>
/// The receipt layout (research R10, T008). Inputs are the JSON fixtures in <c>Inputs/</c> (synthetic data, see its README); the golden
/// PBM files in <c>Golden/</c> do not exist yet. A missing golden fails with instructions; running the tests once with
/// <c>KILIAN_UPDATE_GOLDEN=1</c> writes the current render of every fixture into <c>Golden/</c> (the maintainer reviews them as PNG and
/// commits them). With the variable set the golden comparison passes after writing and does not compare.
/// These tests do not compile until the renderer exists.
///
/// API the implementer follows (folder <c>backend/src/Kilian.Api/Receipts/</c>, namespace <c>Kilian.Api.Receipts</c>). The fixture JSON
/// (camelCase, enums as strings, amounts as JSON numbers in euro) deserializes straight into <c>ReceiptModel</c>:
/// <code>
/// public enum ReceiptKind { Sale, Cancellation, Deposit, Withdrawal, Start, Null, Monthly, Yearly, Stop }
/// public enum ReceiptCopyKind { None, Copy, Zweitschrift }
/// public enum ReceiptRowStyle { Regular, Bold, DoubleHeight, Band, Logo, Qr }
///
/// public sealed record ReceiptCompany      // all init-only
/// {
///     string Name; IReadOnlyList&lt;string&gt; AddressLines; string? Uid; string? Phone; string? Email; string? Website;
///     string? HeaderText; string? FooterText;
///     byte[]? LogoPbm;                      // binary PBM (P4), at most 576 x 200, drawn 1:1 at x = 0
/// }
///
/// public sealed record ReceiptLine
/// {
///     string Name; decimal Quantity;        // negative for a return line
///     decimal UnitPrice;                    // gross
///     decimal Discount;                     // line discount in euro with the sign of the line (0 = none)
///     decimal TaxRate;                      // percent, 20 or 10 or 13 or 0
///     string TaxMarker;                     // "A".."E" (research R16)
///     decimal Total =&gt; Quantity * UnitPrice - Discount;
///     decimal DiscountedTotal;               // the stored line total, after the share of the transaction discount too
/// }
///
/// public sealed record ReceiptSignature     // what the middleware returned
/// {
///     string? QrData;                       // the RKSV string, printed as QR code unchanged; null = no QR code
///     string? Caption;                      // e.g. "Sicherheitseinrichtung ausgefallen", printed under the QR code or alone
///     IReadOnlyList&lt;string&gt; TextLines;       // text signatures (Startbeleg, Monatsbeleg ...), printed after the QR code
/// }
///
/// public sealed record ReceiptModel
/// {
///     ReceiptKind Kind; ReceiptCopyKind Copy; ReceiptCompany Company; string RegisterName; string KassenId;
///     string? ReceiptNumber;                // Belegnummer; null while the receipt is unsigned (outage receipt)
///     DateTimeOffset Moment;                // printed as dd.MM.yyyy and HH:mm:ss of its own offset
///     string? CancelsReceiptNumber;         // title "Storno zu Beleg {Nummer}"
///     string? Reason;                       // deposit and withdrawal
///     IReadOnlyList&lt;ReceiptLine&gt; Lines; decimal TransactionDiscount; // positive = discount
///     decimal Total;                        // sum of the line totals minus the transaction discount; negative = paid out
///     decimal? Given;                       // cash handed over; the change is Given - Total
///     ReceiptSignature? Signature;
/// }
///
/// public sealed record ReceiptTaxRow(string Marker, decimal Rate, decimal Net, decimal Tax, decimal Gross);
/// public sealed record ReceiptRow(string Text, ReceiptRowStyle Style, int Top, int Height); // Top/Height in pixels of the image
/// public sealed record ReceiptDocument(IReadOnlyList&lt;ReceiptRow&gt; Rows, IReadOnlyList&lt;ReceiptTaxRow&gt; TaxTable);
///
/// public sealed class ReceiptImage          // 1-bit, like LabelImage
/// {
///     int Width; int Height; bool Get(int x, int y);   // true = black, outside = false
///     byte[] ToPbm();                                  // binary P4: "P4\n{Width} {Height}\n" + rows padded to whole bytes
/// }
///
/// public static class ReceiptRenderer       // pure, deterministic, no I/O
/// {
///     public const int WidthPx = 576;
///     public const int Columns = 48;                   // Spleen 12 x 24
///     public static ReceiptDocument Describe(ReceiptModel model);  // what Render draws: the rows in order, and the tax table
///     public static ReceiptImage Render(ReceiptModel model);       // Width == 576
/// }
/// </code>
/// Rules of <c>Describe</c> and <c>Render</c> that the tests rely on:
/// <list type="bullet">
/// <item>Rows run top to bottom without overlap. <c>Text</c> is exactly what is printed: at most 48 characters, characters outside the
/// font (Latin-1, euro sign, en dash) replaced by one <c>?</c> per code point. <c>Logo</c> and <c>Qr</c> rows have empty text.</item>
/// <item>Amounts use the German format: comma and two decimals, a dot as thousands separator (<c>1.234,50</c>), <c>-</c> for negative. A line prints its name (wrapped at 48
/// columns on word boundaries), then one row 48 characters wide: count, unit price, and right-aligned <c>amount marker</c>, e.g.
/// <c>12,00 A</c> (the amount is the line total after the line discount; the discount follows as its own row).</item>
/// <item>The company name is a <c>Bold</c> row; the total of sales and cancellations is a <c>DoubleHeight</c> row; bold means
/// double-struck (every glyph drawn twice, one pixel apart). The "BELEGKOPIE" band is two <c>Band</c> rows, first and last.</item>
/// <item>The QR code uses module size 4 dots, is centred, and lies in a <c>Qr</c> row that includes its quiet zone.</item>
/// <item>The tax table is built from the lines (gross per marker is the sum of the stored line totals); only sales and
/// cancellations have one. Net plus tax equals gross in every row, and the gross amounts add up to <c>Total</c>.</item>
/// <item>A copy is the original with a band row above and below and nothing else changed.</item>
/// </list>
/// </summary>
public sealed class ReceiptRendererTests
{
    private const string UpdateGoldenVariable = "KILIAN_UPDATE_GOLDEN";

    /// <summary>The receipt types of T008: one fixture each.</summary>
    private static readonly string[] RequiredFixtures =
    [
        "sale-mixed-rates", "sale-return-payout", "cancellation", "deposit", "withdrawal",
        "start", "null", "monthly", "yearly", "stop",
        "device-failed", "outage-original", "outage-zweitschrift", "copy",
        "long-article-name", "hundred-lines", "emoji-name", "no-logo", "logo-576x200", "bold-text",
        "card-sale", "split-sale", "card-cancellation", "split-cancellation", "card-sale-no-card-data",
    ];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static TheoryData<string> FixtureNames
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var file in Directory.GetFiles(InputsDirectory, "*.json").Order(StringComparer.Ordinal))
            {
                // The day reports are no receipts (no number, signature or QR code): they have their own tests below.
                if (!Path.GetFileNameWithoutExtension(file).StartsWith(DayReportPrefix, StringComparison.Ordinal))
                {
                    data.Add(Path.GetFileNameWithoutExtension(file));
                }
            }

            return data;
        }
    }

    private const string DayReportPrefix = "day-report-";

    public static TheoryData<string> DayReportNames => ["day-report-denominations", "day-report-total"];

    // ----- fixtures -----

    [Fact]
    public void Every_receipt_type_of_the_task_has_a_fixture()
    {
        var present = Directory.GetFiles(InputsDirectory, "*.json").Select(Path.GetFileNameWithoutExtension).ToHashSet();

        Assert.All(RequiredFixtures, name => Assert.Contains(name, present));
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void The_fixture_is_consistent(string name)
    {
        var fixture = Load(name);
        var model = fixture.Model;

        Assert.True(fixture.Synthetic, "Fixtures are synthetic until real fiskaltrust S1 responses replace them.");
        var expected = model.Lines.Sum(l => l.Total) - model.TransactionDiscount;
        if (model.Kind is ReceiptKind.Sale or ReceiptKind.Cancellation)
        {
            Assert.Equal(expected, model.Total);
            Assert.Equal(model.Total, model.Lines.Sum(l => l.DiscountedTotal));
        }

        if (model.Given is { } given && model.Total > 0)
        {
            Assert.True(given >= model.Total);
        }
    }

    // ----- golden -----

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void Render_matches_the_golden_image(string name)
    {
        var actual = ReceiptRenderer.Render(Load(name).Model).ToPbm();

        AssertGolden(name, actual);
    }

    // ----- day report (feature 012, T107; spec FR-029, research R25) -----

    [Theory]
    [MemberData(nameof(DayReportNames))]
    public void The_day_report_matches_the_golden_image(string name) =>
        AssertGolden(name, ReceiptRenderer.Render(Load(name).Model).ToPbm());

    [Theory]
    [MemberData(nameof(DayReportNames))]
    public void The_day_report_is_576_pixels_wide_has_no_qr_code_and_shows_its_texts(string name)
    {
        var fixture = Load(name);
        var image = ReceiptRenderer.Render(fixture.Model);
        var rows = ReceiptRenderer.Describe(fixture.Model);
        var text = rows.Rows.Select(r => r.Text).ToArray();

        Assert.Equal(576, image.Width);
        Assert.DoesNotContain(rows.Rows, r => r.Style is ReceiptRowStyle.Qr or ReceiptRowStyle.Band or ReceiptRowStyle.Logo);
        Assert.Empty(rows.TaxTable);
        Assert.All(text, row => Assert.True(row.Length <= ReceiptRenderer.Columns, $"Row longer than 48 columns: '{row}'"));
        foreach (var expected in fixture.ExpectText)
        {
            Assert.Contains(text, t => t.Contains(expected, StringComparison.Ordinal));
        }

        foreach (var unexpected in fixture.ExpectNoText)
        {
            Assert.DoesNotContain(text, t => t.Contains(unexpected, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_day_report_denomination_table_lists_value_count_and_subtotal_and_sums_to_the_counted_total()
    {
        var text = Text(Load("day-report-denominations").Model);

        Assert.Contains(text, t => t.StartsWith("200,00", StringComparison.Ordinal) && t.Contains('2') && t.EndsWith("400,00", StringComparison.Ordinal));
        Assert.Contains(text, t => t.StartsWith("0,50", StringComparison.Ordinal) && t.EndsWith("1,50", StringComparison.Ordinal));
        Assert.Contains(text, t => t.StartsWith("Summe gezählt", StringComparison.Ordinal) && t.EndsWith("1.083,70", StringComparison.Ordinal));
        Assert.Contains(text, t => t.StartsWith("Gezählt", StringComparison.Ordinal) && t.EndsWith("1.083,70", StringComparison.Ordinal));
    }

    [Fact]
    public void Render_is_deterministic()
    {
        var model = Load("sale-mixed-rates").Model;

        Assert.Equal(ReceiptRenderer.Render(model).ToPbm(), ReceiptRenderer.Render(model).ToPbm());
    }

    // ----- size and format -----

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void The_image_is_exactly_576_pixels_wide_and_a_binary_pbm(string name)
    {
        var image = ReceiptRenderer.Render(Load(name).Model);
        var pbm = image.ToPbm();

        Assert.Equal(576, ReceiptRenderer.WidthPx);
        Assert.Equal(576, image.Width);
        Assert.True(image.Height > 0);
        var header = $"P4\n576 {image.Height}\n";
        Assert.Equal(header, Encoding.ASCII.GetString(pbm, 0, header.Length));
        Assert.Equal(header.Length + 72 * image.Height, pbm.Length);
    }

    [Fact]
    public void The_pbm_bits_are_the_pixels_of_the_image()
    {
        var image = ReceiptRenderer.Render(Load("sale-mixed-rates").Model);
        var pbm = image.ToPbm();
        var offset = $"P4\n576 {image.Height}\n".Length;

        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                var bit = (pbm[offset + y * 72 + x / 8] & (0x80 >> (x % 8))) != 0;
                Assert.True(bit == image.Get(x, y), $"Pixel ({x},{y}) differs between the image and its PBM.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void The_rows_lie_inside_the_image_without_overlapping(string name)
    {
        var model = Load(name).Model;
        var rows = ReceiptRenderer.Describe(model).Rows;
        var image = ReceiptRenderer.Render(model);

        Assert.NotEmpty(rows);
        var bottom = 0;
        foreach (var row in rows)
        {
            Assert.True(row.Top >= bottom, $"Row '{row.Text}' starts at {row.Top}, above the end of the previous row at {bottom}.");
            Assert.True(row.Height > 0);
            bottom = row.Top + row.Height;
        }

        Assert.True(bottom <= image.Height, $"The rows end at {bottom} but the image is {image.Height} px high.");
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void Every_text_row_fits_48_columns_and_uses_only_font_characters(string name)
    {
        var rows = ReceiptRenderer.Describe(Load(name).Model).Rows;

        foreach (var row in rows)
        {
            Assert.True(row.Text.Length <= ReceiptRenderer.Columns, $"Row longer than 48 columns: '{row.Text}'");
            Assert.True(
                row.Text.All(c => c < 0x100 || c == '€' || c == '–' || c == '•'),
                $"Row with a character the font does not have: '{row.Text}'");
            if (row.Style is ReceiptRowStyle.Logo or ReceiptRowStyle.Qr)
            {
                Assert.Equal(string.Empty, row.Text);
            }
        }
    }

    // ----- content -----

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void The_receipt_shows_the_texts_of_its_type(string name)
    {
        var fixture = Load(name);
        var text = Text(fixture.Model);

        foreach (var expected in fixture.ExpectText)
        {
            Assert.True(text.Any(t => t.Contains(expected, StringComparison.Ordinal)), $"No row contains '{expected}'.");
        }

        foreach (var unexpected in fixture.ExpectNoText)
        {
            Assert.False(text.Any(t => t.Contains(unexpected, StringComparison.Ordinal)), $"A row contains '{unexpected}'.");
        }
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void Every_receipt_shows_the_company_register_and_moment(string name)
    {
        var model = Load(name).Model;
        var text = Text(model);

        Assert.Contains(text, t => t.Contains(model.Company.Name, StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(model.Company.Uid!, StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(model.Company.Phone!, StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(model.Company.Email!, StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(model.Company.Website!, StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(model.Company.HeaderText!, StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(model.Company.FooterText!, StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(model.RegisterName, StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(model.KassenId, StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(model.Moment.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture), StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(model.Moment.ToString("HH:mm:ss", CultureInfo.InvariantCulture), StringComparison.Ordinal));
        foreach (var address in model.Company.AddressLines)
        {
            Assert.Contains(text, t => t.Contains(address, StringComparison.Ordinal));
        }

        if (model.ReceiptNumber is not null)
        {
            Assert.Contains(text, t => t.Contains(model.ReceiptNumber, StringComparison.Ordinal));
        }
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void Every_line_is_printed_with_its_amount_right_aligned_and_its_tax_marker(string name)
    {
        var model = Load(name).Model;
        var rows = ReceiptRenderer.Describe(model).Rows;

        foreach (var line in model.Lines)
        {
            Assert.Contains(rows, r => r.Text.Contains(PrintedName(line.Name), StringComparison.Ordinal) || line.Name.Length > ReceiptRenderer.Columns);

            // The amount before the tax marker is the line total after the line discount (spec FR-032); the discount is its own row.
            var expected = $"{Money(line.Total)} {line.TaxMarker}";
            Assert.True(
                rows.Any(r => r.Text.Length == ReceiptRenderer.Columns && r.Text.EndsWith(expected, StringComparison.Ordinal)),
                $"No 48-character row ends with {expected} for '{line.Name}'.");

            if (line.Discount != 0)
            {
                Assert.Contains(rows, r => r.Text.Contains(Money(Math.Abs(line.Discount)), StringComparison.Ordinal));
            }
        }
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void Sales_and_cancellations_show_the_total_in_double_height(string name)
    {
        var model = Load(name).Model;
        if (model.Kind is not (ReceiptKind.Sale or ReceiptKind.Cancellation))
        {
            return;
        }

        var rows = ReceiptRenderer.Describe(model).Rows;
        var total = Assert.Single(rows, r => r.Style == ReceiptRowStyle.DoubleHeight);
        Assert.Contains(Money(model.Total), total.Text, StringComparison.Ordinal);
        Assert.True(total.Height >= 48, "A double-height row is at least two Spleen rows (48 px) high.");
    }

    [Fact]
    public void Amounts_of_a_thousand_and_more_use_the_german_thousands_dot()
    {
        var model = Load("large-amount").Model;
        var rows = ReceiptRenderer.Describe(model).Rows;

        Assert.Equal("1.234,50", Money(1234.5m));
        Assert.Contains(rows, r => r.Text.Length == ReceiptRenderer.Columns && r.Text.EndsWith("1.234,50 A", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Style == ReceiptRowStyle.DoubleHeight && r.Text.EndsWith("1.234,50", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Text.Contains("1.300,00", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void The_signature_caption_is_centred_directly_below_the_qr_code(string name)
    {
        var model = Load(name).Model;
        if (model.Signature?.QrData is null)
        {
            return;
        }

        Assert.False(string.IsNullOrEmpty(model.Signature.Caption), "Fixtures with a QR code carry a caption.");
        var rows = ReceiptRenderer.Describe(model).Rows.ToList();
        var qr = rows.FindIndex(r => r.Style == ReceiptRowStyle.Qr);
        var caption = rows[qr + 1].Text;
        Assert.Equal(model.Signature.Caption, caption.Trim());
        Assert.InRange(caption.Length - caption.TrimStart().Length - (ReceiptRenderer.Columns - caption.Trim().Length) / 2, 0, 0);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Line_breaks_in_the_company_texts_start_a_new_row(string lineBreak)
    {
        var model = Load("sale-mixed-rates").Model;
        var company = model.Company with
        {
            Name = $"Muster GmbH{lineBreak}Inh. Erika Muster",
            HeaderText = $"Kopf eins{lineBreak}Kopf zwei",
            FooterText = $"Fuß eins{lineBreak}Fuß zwei",
        };

        var rows = ReceiptRenderer.Describe(model with { Company = company }).Rows;

        Assert.Equal(["Muster GmbH", "Inh. Erika Muster"], rows.Where(r => r.Style == ReceiptRowStyle.Bold).Take(2).Select(r => r.Text.Trim()));
        var texts = rows.Select(r => r.Text.Trim()).ToArray();
        Assert.Contains("Kopf eins", texts);
        Assert.Contains("Kopf zwei", texts);
        Assert.Contains("Fuß eins", texts);
        Assert.Contains("Fuß zwei", texts);
    }

    [Fact]
    public void The_total_is_drawn_at_double_width_and_height()
    {
        var model = Load("sale-mixed-rates").Model;
        var image = ReceiptRenderer.Render(model);
        var total = Assert.Single(ReceiptRenderer.Describe(model).Rows, r => r.Style == ReceiptRowStyle.DoubleHeight);

        Assert.Equal(ReceiptRenderer.Columns / 2, total.Text.Length);
        Assert.StartsWith("SUMME EUR", total.Text, StringComparison.Ordinal);
        Assert.EndsWith("98,30", total.Text, StringComparison.Ordinal);
        Assert.Equal(48, total.Height);

        // Every glyph pixel is a 2 x 2 block: the pixel rows come in equal pairs and the columns in equal pairs.
        for (var y = total.Top; y < total.Top + total.Height; y += 2)
        {
            for (var x = 0; x < image.Width; x += 2)
            {
                Assert.True(image.Get(x, y) == image.Get(x + 1, y) && image.Get(x, y) == image.Get(x, y + 1) && image.Get(x, y) == image.Get(x + 1, y + 1));
            }
        }
    }

    [Fact]
    public void A_sale_shows_cash_given_and_change()
    {
        var text = Text(Load("sale-mixed-rates").Model);

        Assert.Contains(text, t => t.Contains("Bar", StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains("100,00", StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains("1,70", StringComparison.Ordinal));
    }

    [Fact]
    public void A_negative_total_is_paid_out_and_shows_no_cash_given()
    {
        var model = Load("sale-return-payout").Model;
        var text = Text(model);

        Assert.True(model.Total < 0);
        Assert.Contains(text, t => t.Contains("Auszahlung", StringComparison.Ordinal));
        Assert.DoesNotContain(text, t => t.Contains("Gegeben", StringComparison.Ordinal));
        Assert.Contains(model.Lines, l => l.Quantity < 0);
        Assert.Contains(text, t => t.Contains("-79,80", StringComparison.Ordinal));
    }

    // ----- payment parts (feature 012, T072, spec FR-032, research R10 item 9) -----

    /// <summary>The index of the first row that contains <paramref name="text"/>; fails when there is none.</summary>
    private static int RowOf(IReadOnlyList<ReceiptRow> rows, string text)
    {
        var index = rows.ToList().FindIndex(r => r.Text.Contains(text, StringComparison.Ordinal));
        Assert.True(index >= 0, $"No row contains '{text}'.");
        return index;
    }

    /// <summary>The row whose text starts with <paramref name="label"/>, 48 characters wide with <paramref name="amount"/> right-aligned.</summary>
    private static ReceiptRow PairRow(IReadOnlyList<ReceiptRow> rows, string label, string amount)
    {
        var row = rows.FirstOrDefault(r => r.Text.StartsWith(label, StringComparison.Ordinal) && r.Text.EndsWith(amount, StringComparison.Ordinal));
        Assert.True(row is not null, $"No row '{label} … {amount}'.");
        Assert.Equal(ReceiptRenderer.Columns, row.Text.Length);
        return row;
    }

    [Fact]
    public void A_card_sale_shows_the_card_part_with_the_sumup_code_and_the_card()
    {
        var model = Load("card-sale").Model;
        var rows = ReceiptRenderer.Describe(model).Rows;

        var card = RowOf(rows, "Karte");
        PairRow(rows, "Karte", "27,30");
        Assert.Equal("SumUp TEAENC3J", rows[card + 1].Text);
        Assert.Equal("Visa •••• 4242", rows[card + 2].Text);
        Assert.DoesNotContain(rows, r => r.Text.StartsWith("Bar", StringComparison.Ordinal) || r.Text.Contains("Gegeben", StringComparison.Ordinal));
        Assert.True(card > rows.ToList().FindIndex(r => r.Style == ReceiptRowStyle.DoubleHeight), "The payment follows the total.");
    }

    [Fact]
    public void A_split_sale_shows_cash_given_change_and_then_the_card_part()
    {
        var model = Load("split-sale").Model;
        var rows = ReceiptRenderer.Describe(model).Rows;

        var cash = rows.ToList().IndexOf(PairRow(rows, "Bar", "20,00"));
        Assert.Equal(cash + 1, rows.ToList().IndexOf(PairRow(rows, "Gegeben", "50,00")));
        Assert.Equal(cash + 2, rows.ToList().IndexOf(PairRow(rows, "Rückgeld", "30,00")));
        Assert.Equal(cash + 3, rows.ToList().IndexOf(PairRow(rows, "Karte", "27,30")));
        Assert.Equal("SumUp TEAENC3J", rows[cash + 4].Text);
        Assert.Equal("Mastercard •••• 0004", rows[cash + 5].Text);
    }

    [Fact]
    public void A_card_cancellation_shows_the_refund_with_the_original_code_and_card()
    {
        var model = Load("card-cancellation").Model;
        var rows = ReceiptRenderer.Describe(model).Rows;

        var card = rows.ToList().IndexOf(PairRow(rows, "Karte (Erstattung)", "-27,30"));
        Assert.Equal("SumUp TEAENC3J", rows[card + 1].Text);
        Assert.Equal("Visa •••• 4242", rows[card + 2].Text);
        Assert.DoesNotContain(rows, r => r.Text.Contains("Auszahlung", StringComparison.Ordinal) || r.Text.StartsWith("Bar", StringComparison.Ordinal));
    }

    [Fact]
    public void A_split_cancellation_pays_the_cash_part_out_before_the_refund()
    {
        var model = Load("split-cancellation").Model;
        var rows = ReceiptRenderer.Describe(model).Rows;

        var payout = rows.ToList().IndexOf(PairRow(rows, "Auszahlung", "20,00"));
        Assert.Equal(payout + 1, rows.ToList().IndexOf(PairRow(rows, "Karte (Erstattung)", "-27,30")));
        Assert.DoesNotContain(rows, r => r.Text.Contains("Gegeben", StringComparison.Ordinal));
    }

    [Fact]
    public void A_card_part_without_brand_and_last_four_leaves_the_card_line_out()
    {
        var model = Load("card-sale-no-card-data").Model;
        var rows = ReceiptRenderer.Describe(model).Rows;

        var card = RowOf(rows, "Karte");
        Assert.Equal("SumUp TEAENC3J", rows[card + 1].Text);
        Assert.DoesNotContain(rows, r => r.Text.Contains('•'));
        Assert.DoesNotContain(rows, r => r.Text.Contains("Visa", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("VISA", "4242", "Visa •••• 4242")]
    [InlineData("MASTERCARD", "0004", "Mastercard •••• 0004")]
    [InlineData("MAESTRO", "1111", "Maestro •••• 1111")]
    [InlineData("AMEX", "0005", "Amex •••• 0005")]
    [InlineData("SOME_NEW_BRAND", "1234", "Some New Brand •••• 1234")]
    [InlineData("VISA", null, "Visa")]
    [InlineData(null, "4242", "•••• 4242")]
    public void The_card_line_names_the_brand_and_the_last_four_digits_as_far_as_known(string? brand, string? last4, string expected)
    {
        var model = Load("card-sale").Model with { CardBrand = brand, CardLast4 = last4 };
        var rows = ReceiptRenderer.Describe(model).Rows;

        var card = RowOf(rows, "Karte");
        Assert.Equal(expected, rows[card + 2].Text);
    }

    [Fact]
    public void A_card_receipt_never_shows_more_than_the_last_four_digits()
    {
        var model = Load("card-sale").Model with { CardLast4 = "42424242" };
        var rows = ReceiptRenderer.Describe(model).Rows;

        Assert.DoesNotContain(rows, r => r.Text.Contains("42424242", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, r => r.Text.Contains("••••", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("card-sale")]
    [InlineData("split-sale")]
    [InlineData("card-cancellation")]
    [InlineData("split-cancellation")]
    [InlineData("card-sale-no-card-data")]
    public void The_payment_parts_add_up_to_the_total(string name)
    {
        var model = Load(name).Model;

        Assert.Equal(model.Total, (model.CashPart ?? 0m) + model.CardAmount);
        Assert.Equal(model.Kind == ReceiptKind.Cancellation, model.IsRefund);
        if (model.Given is { } given)
        {
            Assert.Equal(given - model.CashPart, model.Change);
        }
    }

    [Fact]
    public void A_cash_sale_without_payment_parts_prints_as_before()
    {
        var rows = ReceiptRenderer.Describe(Load("sale-mixed-rates").Model).Rows;

        PairRow(rows, "Bar gegeben", "100,00");
        PairRow(rows, "Rückgeld", "1,70");
        Assert.DoesNotContain(rows, r => r.Text.StartsWith("Karte", StringComparison.Ordinal));
    }

    [Fact]
    public void A_cancellation_names_the_cancelled_receipt()
    {
        var model = Load("cancellation").Model;

        Assert.Equal("1042", model.CancelsReceiptNumber);
        Assert.Contains(Text(model), t => t.Contains("Storno zu Beleg 1042", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("deposit", "Einlage")]
    [InlineData("withdrawal", "Entnahme")]
    public void A_cash_movement_shows_its_title_amount_and_reason(string name, string title)
    {
        var model = Load(name).Model;
        var text = Text(model);

        Assert.Contains(text, t => t.Contains(title, StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(Money(model.Total), StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains(model.Reason!, StringComparison.Ordinal));
        Assert.Empty(ReceiptRenderer.Describe(model).TaxTable);
    }

    [Theory]
    [InlineData("start", "Startbeleg")]
    [InlineData("monthly", "Monatsbeleg")]
    [InlineData("yearly", "Jahresbeleg")]
    [InlineData("stop", "Schlussbeleg")]
    public void A_special_receipt_prints_its_title_and_the_text_signatures_after_the_qr_code(string name, string title)
    {
        var model = Load(name).Model;
        var rows = ReceiptRenderer.Describe(model).Rows;

        Assert.Contains(rows, r => r.Text.Contains(title, StringComparison.Ordinal) && r.Style != ReceiptRowStyle.Qr);
        var qr = rows.ToList().FindIndex(r => r.Style == ReceiptRowStyle.Qr);
        Assert.True(qr >= 0);
        foreach (var textLine in model.Signature!.TextLines)
        {
            var index = rows.ToList().FindLastIndex(r => r.Text.Contains(textLine, StringComparison.Ordinal));
            Assert.True(index > qr, $"The text signature '{textLine}' is not printed after the QR code.");
        }
    }

    [Fact]
    public void A_null_receipt_shows_the_title_and_zero()
    {
        var model = Load("null").Model;
        var text = Text(model);

        Assert.Contains(text, t => t.Contains("Nullbeleg", StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains("0,00", StringComparison.Ordinal));
        Assert.Empty(ReceiptRenderer.Describe(model).TaxTable);
    }

    [Fact]
    public void The_signature_block_sits_after_the_total_and_before_the_footer()
    {
        var model = Load("sale-mixed-rates").Model;
        var rows = ReceiptRenderer.Describe(model).Rows.ToList();

        var company = rows.FindIndex(r => r.Text.Contains(model.Company.Name, StringComparison.Ordinal));
        var title = rows.FindIndex(r => r.Text.Contains("Rechnung", StringComparison.Ordinal));
        var total = rows.FindIndex(r => r.Style == ReceiptRowStyle.DoubleHeight);
        var qr = rows.FindIndex(r => r.Style == ReceiptRowStyle.Qr);
        var footer = rows.FindIndex(r => r.Text.Contains(model.Company.FooterText!, StringComparison.Ordinal));

        Assert.True(company >= 0 && title > company, "The company name comes before the title.");
        Assert.True(total > title);
        Assert.True(qr > total, "The QR code comes after the total and the payment.");
        Assert.True(footer > qr, "The footer text comes after the signature block.");
        Assert.Equal(footer, rows.Count - 1);
    }

    // ----- tax table -----

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void The_gross_amounts_of_the_tax_table_add_up_to_the_total(string name)
    {
        var model = Load(name).Model;
        var table = ReceiptRenderer.Describe(model).TaxTable;

        if (model.Kind is not (ReceiptKind.Sale or ReceiptKind.Cancellation))
        {
            Assert.Empty(table);
            return;
        }

        Assert.Equal(model.Total, table.Sum(r => r.Gross));
        Assert.All(table, r => Assert.Equal(r.Gross, r.Net + r.Tax));
        Assert.Equal(table.Select(r => r.Marker).Distinct().Count(), table.Count);
        Assert.Equal(model.Lines.Select(l => l.TaxMarker).Distinct().Order().ToArray(), table.Select(r => r.Marker).Order().ToArray());
        foreach (var row in table)
        {
            Assert.Equal(model.Lines.First(l => l.TaxMarker == row.Marker).TaxRate, row.Rate);
        }
    }

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void The_tax_table_is_printed(string name)
    {
        var model = Load(name).Model;
        var document = ReceiptRenderer.Describe(model);

        foreach (var row in document.TaxTable)
        {
            Assert.Contains(
                document.Rows,
                r => r.Text.Contains(row.Marker, StringComparison.Ordinal)
                    && r.Text.Contains(Money(row.Net!.Value), StringComparison.Ordinal)
                    && r.Text.Contains(Money(row.Tax!.Value), StringComparison.Ordinal)
                    && r.Text.Contains(Money(row.Gross), StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_mixed_sale_has_a_row_for_each_rate()
    {
        var table = ReceiptRenderer.Describe(Load("sale-mixed-rates").Model).TaxTable;

        Assert.Equal(["A", "B"], table.Select(r => r.Marker).Order().ToArray());
        Assert.Equal([20m, 10m], table.OrderBy(r => r.Marker).Select(r => r.Rate).ToArray());
        Assert.Equal(98.30m, table.Sum(r => r.Gross));
    }

    /// <summary>
    /// The stored line totals of 2,99 and 4,99 at 20 % and 5,90 at 10 % with 1,00 discount. Spreading the 1,00 over the two
    /// rates once more would give 7,41 and 5,47 instead of the stored 7,40 and 5,48.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void The_tax_table_sums_the_stored_line_totals_per_marker(int sign)
    {
        ReceiptLine Line(decimal price, decimal stored, decimal rate, string marker) => new()
        {
            Name = "Artikel",
            Quantity = sign,
            UnitPrice = price,
            DiscountedTotal = sign * stored,
            TaxRate = rate,
            TaxMarker = marker,
        };
        var model = new ReceiptModel
        {
            Kind = sign > 0 ? ReceiptKind.Sale : ReceiptKind.Cancellation,
            Lines = [Line(2.99m, 2.77m, 20m, "A"), Line(4.99m, 4.63m, 20m, "A"), Line(5.90m, 5.48m, 10m, "B")],
            TransactionDiscount = sign * 1.00m,
            Total = sign * 12.88m,
        };

        var table = ReceiptRenderer.Describe(model).TaxTable;

        Assert.Equal(
            [
                new ReceiptTaxRow("A", 20m, sign * 6.17m, sign * 1.23m, sign * 7.40m),
                new ReceiptTaxRow("B", 10m, sign * 4.98m, sign * 0.50m, sign * 5.48m),
            ],
            table);
    }

    // ----- QR code -----

    [Theory]
    [MemberData(nameof(FixtureNames))]
    public void The_qr_code_decodes_to_the_signature_data_unchanged(string name)
    {
        var model = Load(name).Model;
        var image = ReceiptRenderer.Render(model);
        var rows = ReceiptRenderer.Describe(model).Rows;
        var qrRows = rows.Where(r => r.Style == ReceiptRowStyle.Qr).ToList();

        if (model.Signature?.QrData is not { } data)
        {
            Assert.Empty(qrRows);
            return;
        }

        var qr = Assert.Single(qrRows);
        Assert.Equal(data, DecodeQr(image, qr));
    }

    [Fact]
    public void The_whole_receipt_decodes_the_qr_code_like_a_phone_would()
    {
        var model = Load("sale-mixed-rates").Model;
        var image = ReceiptRenderer.Render(model);

        Assert.Equal(model.Signature!.QrData, DecodeQr(image, new ReceiptRow(string.Empty, ReceiptRowStyle.Qr, 0, image.Height)));
    }

    [Theory]
    [InlineData("sale-mixed-rates")]
    [InlineData("start")]
    [InlineData("device-failed")]
    public void The_qr_code_has_modules_of_4_dots_and_is_centred(string name)
    {
        var model = Load(name).Model;
        var image = ReceiptRenderer.Render(model);
        var qr = Assert.Single(ReceiptRenderer.Describe(model).Rows, r => r.Style == ReceiptRowStyle.Qr);

        int left = int.MaxValue, right = -1, top = int.MaxValue, bottom = -1;
        for (var y = qr.Top; y < qr.Top + qr.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                if (image.Get(x, y))
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
        }

        var width = right - left + 1;
        var height = bottom - top + 1;
        Assert.Equal(width, height);
        Assert.Equal(0, width % 4);
        var modules = width / 4;
        Assert.Equal(1, modules % 4); // QR sizes are 4 * version + 17
        Assert.InRange(modules, 41, 85);
        Assert.InRange(left - (image.Width - 1 - right), -4, 4);
        Assert.True(qr.Height >= height, "The Qr row holds the whole code.");
    }

    // ----- the three failure and outage cases -----

    [Fact]
    public void A_failed_signature_device_prints_its_caption_under_the_returned_qr_code()
    {
        var model = Load("device-failed").Model;
        var rows = ReceiptRenderer.Describe(model).Rows.ToList();

        var qr = rows.FindIndex(r => r.Style == ReceiptRowStyle.Qr);
        var caption = rows.FindIndex(r => r.Text.Contains("Sicherheitseinrichtung ausgefallen", StringComparison.Ordinal));
        Assert.True(qr >= 0);
        Assert.True(caption > qr, "The caption belongs under the QR code.");
    }

    [Theory]
    [InlineData("outage-original")]
    [InlineData("outage-zweitschrift")]
    public void An_outage_receipt_has_the_caption_instead_of_a_qr_code_and_all_other_content(string name)
    {
        var model = Load(name).Model;
        var rows = ReceiptRenderer.Describe(model).Rows;

        Assert.DoesNotContain(rows, r => r.Style == ReceiptRowStyle.Qr);
        Assert.Contains(rows, r => r.Text.Contains("Sicherheitseinrichtung ausgefallen", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Text.Contains(Money(model.Total), StringComparison.Ordinal));
        Assert.Equal(2, ReceiptRenderer.Describe(model).TaxTable.Count);
    }

    [Fact]
    public void The_zweitschrift_is_marked_and_the_original_is_not()
    {
        var original = Text(Load("outage-original").Model);
        var second = Text(Load("outage-zweitschrift").Model);

        Assert.DoesNotContain(original, t => t.Contains("ZWEITSCHRIFT", StringComparison.Ordinal));
        Assert.Contains(second, t => t.Contains("ZWEITSCHRIFT – aufbewahren", StringComparison.Ordinal));
    }

    // ----- copies -----

    [Fact]
    public void A_copy_has_the_belegkopie_band_at_the_top_and_at_the_bottom()
    {
        var rows = ReceiptRenderer.Describe(Load("copy").Model).Rows;

        var bands = rows.Where(r => r.Style == ReceiptRowStyle.Band).ToList();
        Assert.Equal(2, bands.Count);
        Assert.All(bands, b => Assert.Contains("BELEGKOPIE", b.Text, StringComparison.Ordinal));
        Assert.Same(rows[0], bands[0]);
        Assert.Same(rows[^1], bands[1]);
    }

    [Fact]
    public void An_original_has_no_band()
    {
        var rows = ReceiptRenderer.Describe(Load("sale-mixed-rates").Model).Rows;

        Assert.DoesNotContain(rows, r => r.Style == ReceiptRowStyle.Band);
        Assert.DoesNotContain(rows, r => r.Text.Contains("BELEGKOPIE", StringComparison.Ordinal));
    }

    [Fact]
    public void A_copy_reproduces_the_original_apart_from_the_band()
    {
        var original = Load("sale-mixed-rates").Model;
        var copy = original with { Copy = ReceiptCopyKind.Copy };

        var originalDocument = ReceiptRenderer.Describe(original);
        var copyDocument = ReceiptRenderer.Describe(copy);
        var originalImage = ReceiptRenderer.Render(original);
        var copyImage = ReceiptRenderer.Render(copy);

        var body = copyDocument.Rows.Where(r => r.Style != ReceiptRowStyle.Band).ToList();
        Assert.Equal(originalDocument.Rows.Select(r => (r.Text, r.Style, r.Height)), body.Select(r => (r.Text, r.Style, r.Height)));
        Assert.Equal(originalDocument.TaxTable, copyDocument.TaxTable);

        var shift = body[0].Top - originalDocument.Rows[0].Top;
        Assert.True(shift > 0);
        Assert.Equal(originalDocument.Rows.Select(r => r.Top + shift), body.Select(r => r.Top));
        Assert.True(copyImage.Height > originalImage.Height + shift, "The bottom band adds height below the original content.");

        for (var y = 0; y < originalImage.Height; y++)
        {
            for (var x = 0; x < originalImage.Width; x++)
            {
                Assert.True(originalImage.Get(x, y) == copyImage.Get(x, y + shift), $"Pixel ({x},{y}) of the original differs in the copy.");
            }
        }
    }

    // ----- layout cases -----

    [Fact]
    public void A_60_character_name_wraps_and_the_amount_stays_right_aligned()
    {
        var model = Load("long-article-name").Model;
        var name = model.Lines.Single().Name;
        var rows = ReceiptRenderer.Describe(model).Rows.ToList();

        Assert.Equal(60, name.Length);
        var amount = rows.FindIndex(r => r.Text.EndsWith("12,00 A", StringComparison.Ordinal));
        Assert.True(amount > 0);
        Assert.Equal(ReceiptRenderer.Columns, rows[amount].Text.Length);
        Assert.StartsWith("2", rows[amount].Text.TrimStart(), StringComparison.Ordinal);
        Assert.Contains("6,00", rows[amount].Text, StringComparison.Ordinal);

        var wanted = name.Replace(" ", string.Empty, StringComparison.Ordinal);
        var parts = new List<string>();
        for (var i = amount - 1; i >= 0 && rows[i].Text.Trim().Length > 0 && wanted.Contains(rows[i].Text.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal); i--)
        {
            parts.Insert(0, rows[i].Text.Trim());
        }

        Assert.True(parts.Count >= 2, "A 60-character name needs at least two rows at 48 columns.");
        Assert.All(parts, p => Assert.True(p.Length <= ReceiptRenderer.Columns));
        Assert.Equal(wanted, string.Concat(parts).Replace(" ", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void Hundred_lines_are_all_printed()
    {
        var model = Load("hundred-lines").Model;
        var document = ReceiptRenderer.Describe(model);
        var image = ReceiptRenderer.Render(model);

        Assert.Equal(100, model.Lines.Count);
        for (var i = 1; i <= 100; i++)
        {
            Assert.Contains(document.Rows, r => r.Text.Contains($"Artikel {i:000}", StringComparison.Ordinal));
        }

        Assert.True(image.Height > 100 * 24 * 2, "Every line takes at least a name row and an amount row of 24 px.");
        Assert.Equal(model.Total, document.TaxTable.Sum(r => r.Gross));
        Assert.Equal(model.Signature!.QrData, DecodeQr(image, Assert.Single(document.Rows, r => r.Style == ReceiptRowStyle.Qr)));
    }

    [Fact]
    public void Characters_outside_the_font_print_as_a_question_mark_one_per_code_point()
    {
        var model = Load("emoji-name").Model;
        var text = Text(model);

        Assert.Contains(text, t => t.Contains("Torte ? Schoko", StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains("Kaffee ?", StringComparison.Ordinal));
        Assert.DoesNotContain(text, t => t.Any(char.IsSurrogate));
    }

    [Fact]
    public void Umlauts_the_euro_sign_and_the_en_dash_are_printed_not_replaced()
    {
        var model = Load("outage-zweitschrift").Model;
        var withEuro = model with { Company = model.Company with { HeaderText = "Öffnungszeiten ab 9 € für Größe 38 – danke" } };

        var text = Text(withEuro);

        Assert.Contains(text, t => t.Contains("Öffnungszeiten ab 9 € für Größe 38 – danke", StringComparison.Ordinal));
        Assert.Contains(text, t => t.Contains("Musterstraße 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_logo_the_receipt_starts_with_the_company_name()
    {
        var model = Load("no-logo").Model;
        var rows = ReceiptRenderer.Describe(model).Rows;

        Assert.Null(model.Company.LogoPbm);
        Assert.DoesNotContain(rows, r => r.Style == ReceiptRowStyle.Logo);
        Assert.Contains(model.Company.Name, rows[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_logo_of_576_by_200_is_drawn_one_to_one_at_the_top()
    {
        var model = Load("logo-576x200").Model;
        var image = ReceiptRenderer.Render(model);
        var rows = ReceiptRenderer.Describe(model).Rows;

        var logo = Assert.Single(rows, r => r.Style == ReceiptRowStyle.Logo);
        Assert.Same(rows[0], logo);
        Assert.True(logo.Height >= 200);
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 576; x++)
            {
                Assert.True(image.Get(x, logo.Top + y) == LogoBlack(x, y), $"Logo pixel ({x},{y}) differs.");
            }
        }
    }

    [Fact]
    public void Bold_text_is_drawn_double_struck()
    {
        var model = Load("bold-text").Model;
        var image = ReceiptRenderer.Render(model);
        var rows = ReceiptRenderer.Describe(model).Rows;

        var bold = rows.Where(r => r.Style == ReceiptRowStyle.Bold).ToList();
        Assert.Contains(bold, r => r.Text.Contains(model.Company.Name, StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Style == ReceiptRowStyle.Regular);

        // Spleen's stems are 2 px wide; drawing every glyph again one pixel to the right makes them 3 px wide.
        var company = bold.First(r => r.Text.Contains(model.Company.Name, StringComparison.Ordinal));
        var runs = new HashSet<int>();
        for (var y = company.Top; y < company.Top + company.Height; y++)
        {
            var run = 0;
            for (var x = 0; x <= image.Width; x++)
            {
                if (image.Get(x, y))
                {
                    run++;
                }
                else
                {
                    if (run > 0)
                    {
                        runs.Add(run);
                    }

                    run = 0;
                }
            }
        }

        Assert.Contains(3, runs);
    }

    // ----- amounts on a Verrechnungskonto (feature 017, T065, FR-043, research R12) -----

    /// <summary>A line with the count 1; without a rate it is on a Verrechnungskonto.</summary>
    private static ReceiptLine Item(string name, decimal amount, decimal? rate, string marker, decimal? discounted = null) => new()
    {
        Name = name,
        Quantity = Math.Sign(amount),
        UnitPrice = Math.Abs(amount),
        TaxRate = rate,
        TaxMarker = marker,
        DiscountedTotal = discounted ?? amount,
    };

    private static ReceiptModel SaleOf(params ReceiptLine[] lines) =>
        Load("no-logo").Model with { Lines = lines, TransactionDiscount = 0m, Given = null, Total = lines.Sum(l => l.DiscountedTotal) };

    [Fact]
    public void A_Verrechnung_line_has_the_marker_V_and_its_own_row_with_the_gross_amount_only()
    {
        var model = SaleOf(Item("Karte", 5m, null, "V"), Item("Kerze", 12m, 20m, "A"), Item("Spende", 3m, 0m, "D"));

        var document = ReceiptRenderer.Describe(model);

        Assert.Equal(
            [
                new ReceiptTaxRow("A", 20m, 10m, 2m, 12m),
                new ReceiptTaxRow("D", 0m, 3m, 0m, 3m),
                new ReceiptTaxRow("V", null, null, null, 5m),
            ],
            document.TaxTable);
        Assert.Equal(model.Total, document.TaxTable.Sum(r => r.Gross));
        var row = PairRow(document.Rows, "V Verrechnung (ohne USt)", "5,00");
        Assert.Equal("V Verrechnung (ohne USt)" + new string(' ', 20) + "5,00", row.Text);
        Assert.True(RowOf(document.Rows, "D 0%") < RowOf(document.Rows, "V Verrechnung"));
        PairRow(document.Rows, "1 x 5,00", "5,00 V");
    }

    [Fact]
    public void A_receipt_with_only_Verrechnung_lines_has_only_that_row_and_no_rate()
    {
        var document = ReceiptRenderer.Describe(SaleOf(Item("Karte", 5m, null, "V")));

        Assert.Equal([new ReceiptTaxRow("V", null, null, null, 5m)], document.TaxTable);
        Assert.DoesNotContain(document.Rows, r => r.Text.Contains('%'));
    }

    [Fact]
    public void A_returned_or_discounted_Verrechnung_line_is_summed_from_the_stored_totals()
    {
        var model = SaleOf(Item("Karte", 5m, null, "V", discounted: 4.50m), Item("Karte zurück", -8m, null, "V", discounted: -7.20m))
        with
        { TransactionDiscount = -0.30m };

        var row = Assert.Single(ReceiptRenderer.Describe(model).TaxTable);

        Assert.Equal(-2.70m, row.Gross);
        PairRow(ReceiptRenderer.Describe(model).Rows, "V Verrechnung (ohne USt)", "-2,70");
    }

    [Fact]
    public void The_day_report_shows_Verrechnung_and_the_total_taken_between_turnover_and_payments()
    {
        var model = Load("day-report-total").Model;

        var rows = ReceiptRenderer.Describe(model with { DayReport = model.DayReport! with { ClearingTotal = 5m, CashTurnover = 64.6m } }).Rows;

        var turnover = RowOf(rows, "Umsatz brutto");
        PairRow(rows, "Umsatz brutto", "59,60");
        Assert.Equal(turnover + 1, RowOf(rows, "Verrechnung (ohne USt)"));
        PairRow(rows, "Verrechnung (ohne USt)", "5,00");
        Assert.Equal(turnover + 2, RowOf(rows, "Eingenommen gesamt"));
        PairRow(rows, "Eingenommen gesamt", "64,60");
        Assert.Equal(turnover + 3, RowOf(rows, "davon Bar"));
        Assert.Equal(turnover + 4, RowOf(rows, "davon Karte"));
    }

    [Theory]
    [InlineData("0", "0,00", "59,60")]
    [InlineData("-9.60", "-9,60", "50,00")]
    public void The_day_report_shows_a_Verrechnung_amount_of_zero_or_below(string clearing, string shown, string total)
    {
        var model = Load("day-report-total").Model;

        var rows = ReceiptRenderer.Describe(
            model with { DayReport = model.DayReport! with { ClearingTotal = decimal.Parse(clearing, CultureInfo.InvariantCulture) } }).Rows;

        PairRow(rows, "Verrechnung (ohne USt)", shown);
        PairRow(rows, "Eingenommen gesamt", total);
    }

    [Fact]
    public void The_day_report_without_Verrechnung_amounts_is_as_before()
    {
        var text = Text(Load("day-report-total").Model);

        Assert.DoesNotContain(text, t => t.Contains("Verrechnung", StringComparison.Ordinal) || t.Contains("Eingenommen", StringComparison.Ordinal));
    }

    // ----- helpers -----

    private static string InputsDirectory => Path.Combine(AppContext.BaseDirectory, "Receipts", "Inputs");

    private static string[] Text(ReceiptModel model) => ReceiptRenderer.Describe(model).Rows.Select(r => r.Text).ToArray();

    private static string Money(decimal value) =>
        value.ToString("#,##0.00", CultureInfo.GetCultureInfo("de-DE"));

    /// <summary>What a name looks like in the rows when it fits one row; long names wrap and are checked separately.</summary>
    private static string PrintedName(string name)
    {
        var printed = new StringBuilder();
        foreach (var rune in name.EnumerateRunes())
        {
            printed.Append(rune.Value < 0x100 || rune.Value == 0x20AC || rune.Value == 0x2013 ? rune.ToString() : "?");
        }

        return printed.Length <= ReceiptRenderer.Columns ? printed.ToString() : printed.ToString(0, 20);
    }

    private static bool LogoBlack(int x, int y) => ((x / 8) + (y / 8)) % 2 == 0;

    private static byte[] LogoPbm(int width, int height)
    {
        var stride = (width + 7) / 8;
        var header = Encoding.ASCII.GetBytes($"P4\n{width} {height}\n");
        var pbm = new byte[header.Length + stride * height];
        header.CopyTo(pbm, 0);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (LogoBlack(x, y))
                {
                    pbm[header.Length + y * stride + x / 8] |= (byte)(0x80 >> (x % 8));
                }
            }
        }

        return pbm;
    }

    private static Fixture Load(string name)
    {
        var path = Path.Combine(InputsDirectory, name + ".json");
        var fixture = JsonSerializer.Deserialize<Fixture>(File.ReadAllText(path, Encoding.UTF8), Json)
            ?? throw new InvalidOperationException($"Fixture {name} is empty.");

        return fixture.Logo is { } logo
            ? fixture with { Model = fixture.Model with { Company = fixture.Model.Company with { LogoPbm = LogoPbm(logo.Width, logo.Height) } } }
            : fixture;
    }

    private static string? DecodeQr(ReceiptImage image, ReceiptRow region)
    {
        const int pad = 16; // white margin so the decoder sees a quiet zone even when the crop is tight
        var width = image.Width;
        var height = region.Height + 2 * pad;
        var gray = new byte[width * height];
        Array.Fill(gray, (byte)255);
        for (var y = 0; y < region.Height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (image.Get(x, region.Top + y))
                {
                    gray[(y + pad) * width + x] = 0;
                }
            }
        }

        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = false,
            Options = new DecodingOptions { TryHarder = true, PossibleFormats = [BarcodeFormat.QR_CODE] },
        };
        return reader.Decode(new RGBLuminanceSource(gray, width, height, RGBLuminanceSource.BitmapFormat.Gray8))?.Text;
    }

    private static void AssertGolden(string name, byte[] actual)
    {
        var file = name + ".pbm";
        if (Environment.GetEnvironmentVariable(UpdateGoldenVariable) == "1")
        {
            var directory = SourceGoldenDirectory();
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, file), actual);
            return;
        }

        var path = Path.Combine(AppContext.BaseDirectory, "Receipts", "Golden", file);
        Assert.True(
            File.Exists(path),
            $"Golden image missing: Receipts/Golden/{file}. Create it with {UpdateGoldenVariable}=1 (run these tests once with that environment "
            + "variable set; the current render of every fixture is written to backend/tests/Kilian.Api.UnitTests/Receipts/Golden/), "
            + "convert the PBMs to PNG and review them, then commit them.");

        var expected = File.ReadAllBytes(path);
        var firstDifference = FirstDifference(expected, actual);
        Assert.True(
            firstDifference < 0,
            $"The render of '{name}' differs from Receipts/Golden/{file} (expected {expected.Length} bytes, got {actual.Length}; "
            + $"first difference at byte {firstDifference}). If the change is intended, re-create the golden with {UpdateGoldenVariable}=1 and review it as PNG.");
    }

    private static int FirstDifference(byte[] expected, byte[] actual)
    {
        var common = Math.Min(expected.Length, actual.Length);
        for (var i = 0; i < common; i++)
        {
            if (expected[i] != actual[i])
            {
                return i;
            }
        }

        return expected.Length == actual.Length ? -1 : common;
    }

    private static string SourceGoldenDirectory([CallerFilePath] string? thisFile = null) =>
        Path.Combine(Path.GetDirectoryName(thisFile)!, "Golden");

    private sealed record LogoSpec(int Width, int Height);

    private sealed record Fixture
    {
        public bool Synthetic { get; init; }

        public string Description { get; init; } = string.Empty;

        public LogoSpec? Logo { get; init; }

        public ReceiptModel Model { get; init; } = new();

        public string[] ExpectText { get; init; } = [];

        public string[] ExpectNoText { get; init; } = [];
    }
}
