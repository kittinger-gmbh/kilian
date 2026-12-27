using System.Globalization;
using System.Text.Json;
using Kilian.Api.Fiscal;
using Kilian.Api.Pos;
using Kilian.Api.TaxRates;

namespace Kilian.Api.UnitTests.Fiscal;

/// <summary>
/// <see cref="FiscalRequestBuilder"/> against the fiskaltrust request fixtures (feature 012, T046, research R4 and R22), recorded by spike S1 except stop (provisional). Receipt references
/// and moments are random in the recorded requests and compared by presence only.
/// </summary>
public sealed class FiscalRequestBuilderTests
{
    private static readonly Guid Queue = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Register = Guid.Parse("00000000-0000-0000-0000-00000000e001");

    private static Guid Reference(int n) => Guid.Parse($"00000000-0000-0000-0000-{0x7000 + n:x12}");

    private static DateTimeOffset At(string utc) => DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture);

    private static FiscalRequestLine Pen(decimal count = 2, decimal total = 7.0m) =>
        new("Kugelschreiber blau", "4711", count, total, 20, RksvCategory.Normal);

    private static FiscalRequestLine Juice(decimal count = 3, decimal total = 5.4m) =>
        new("Apfelsaft 1 l", "4712", count, total, 10, RksvCategory.Reduced1);

    private static FiscalRequestInput Input(
        int reference,
        string moment,
        TransactionKind kind,
        IReadOnlyList<FiscalRequestLine>? lines = null,
        PaymentMethod? method = null,
        decimal amount = 0,
        decimal? given = null,
        decimal? change = null,
        decimal? card = null,
        int? cancels = null,
        FiscalRequestMode mode = FiscalRequestMode.Normal) =>
        new(Queue, Register, Reference(reference), At(moment), kind, method, amount, given, change, card, lines ?? [],
            cancels is { } c ? Reference(c) : null, mode);

    private static FiscalRequestInput CashSale(FiscalRequestMode mode = FiscalRequestMode.Normal, int reference = 2, string moment = "2026-12-01T09:15:30Z") =>
        Input(reference, moment, TransactionKind.Sale, [Pen(), Juice()], PaymentMethod.Cash, 12.4m, 20m, 7.6m, mode: mode);

    /// <summary>The cases of research R4: fixture name and the KILIAN model it is built from.</summary>
    public static IEnumerable<object[]> Cases() =>
    [
        ["start", Input(1, "2026-11-30T14:00:00Z", TransactionKind.Start)],
        ["sale", CashSale()],
        [
            "sale-return",
            Input(3, "2026-12-01T09:20:00Z", TransactionKind.Sale,
                [new("Heft A5", "4720", 1, 3.6m, 20, RksvCategory.Normal), new("Notizblock", "4721", -1, -2.4m, 20, RksvCategory.Normal)],
                PaymentMethod.Cash, 1.2m, 5m, 3.8m)
        ],
        [
            "cancellation",
            Input(4, "2026-12-01T09:30:00Z", TransactionKind.Cancellation, [Pen(-2, -7.0m), Juice(-3, -5.4m)], PaymentMethod.Cash, -12.4m, cancels: 2)
        ],
        ["deposit", Input(5, "2026-12-01T09:35:00Z", TransactionKind.Deposit, amount: 100m)],
        ["withdrawal", Input(6, "2026-12-01T09:40:00Z", TransactionKind.Withdrawal, amount: -50m)],
        ["sale-card", Input(7, "2026-12-01T09:45:00Z", TransactionKind.Sale, [Pen(), Juice()], PaymentMethod.Card, 0m, card: 12.4m)],
        [
            "sale-split",
            Input(8, "2026-12-01T09:50:00Z", TransactionKind.Sale,
                [new("Wasserkocher", "4730", 1, 15.8m, 20, RksvCategory.Normal), new("Kaffeebohnen 500 g", "4731", 1, 10m, 10, RksvCategory.Reduced1)],
                PaymentMethod.CashAndCard, 10m, card: 15.8m)
        ],
        [
            "cancellation-card",
            Input(9, "2026-12-01T10:00:00Z", TransactionKind.Cancellation, [Pen(-2, -7.0m), Juice(-3, -5.4m)], PaymentMethod.Card, 0m, card: -12.4m, cancels: 7)
        ],
        ["null", Input(10, "2026-12-01T17:00:00Z", TransactionKind.Null)],
        ["monthly", Input(11, "2026-11-30T22:59:00Z", TransactionKind.Monthly)],
        ["yearly", Input(12, "2026-12-31T22:59:00Z", TransactionKind.Yearly) with { QueueId = Guid.Parse("00000000-0000-0000-0000-0000000000a2") }],
        ["stop", Input(13, "2026-12-31T23:00:00Z", TransactionKind.Stop)],
        ["late-sale", CashSale(FiscalRequestMode.Late, 0x13, "2026-12-01T11:05:00Z")],
        ["lookup-found", CashSale(FiscalRequestMode.Lookup, 0x11, "2026-12-01T12:10:00Z")],
    ];

    [Theory]
    [MemberData(nameof(Cases))]
    public void Build_MatchesTheFixture(string fiscalCase, FiscalRequestInput input) =>
        FiscalFixtures.AssertJsonEqual(FiscalFixtures.Request(fiscalCase), FiscalRequestBuilder.Build(input));

    private static JsonElement Build(FiscalRequestInput input)
    {
        using var json = JsonDocument.Parse(FiscalRequestBuilder.Build(input));
        return json.RootElement.Clone();
    }

    private static FiscalRequestInput Sale(params FiscalRequestLine[] lines) =>
        Input(2, "2026-12-01T09:15:30Z", TransactionKind.Sale, lines, PaymentMethod.Cash, lines.Sum(l => l.LineTotal));

    [Fact]
    public void Build_UsesTheCashBoxPlaceholder() =>
        Assert.Equal(FiscalFixtures.CashBoxPlaceholder, Build(Input(1, "2026-11-30T14:00:00Z", TransactionKind.Start)).GetProperty("ftCashBoxID").GetString());

    [Theory]
    [InlineData(RksvCategory.Normal, 0x13L)]
    [InlineData(RksvCategory.Reduced1, 0x11L)]
    [InlineData(RksvCategory.Reduced2, 0x12L)]
    [InlineData(RksvCategory.Zero, 0x17L)]
    [InlineData(RksvCategory.Special, 0x14L)]
    public void Build_ChargeItemCaseFollowsTheRksvCategory(RksvCategory category, long low)
    {
        var request = Build(Sale(new FiscalRequestLine("Ding", "1", 1, 5m, 20, category)));

        Assert.Equal(0x4154_2000_0000_0000L + low, request.GetProperty("cbChargeItems")[0].GetProperty("ftChargeItemCase").GetInt64());
    }

    // Feature 017 (research R13): a line on a Verrechnungskonto has no tax rate. It is sent with VATRate 0 as "not own sales" with zero VAT.
    private const long ClearingChargeItem = 0x4154_2000_0000_0067;

    private static FiscalRequestLine Clearing(decimal count = 1, decimal total = 5m) => new("Karte", "0815", count, total, null, null);

    [Theory]
    [InlineData(1, 5, ClearingChargeItem)]
    [InlineData(-1, -5, ClearingChargeItem | (0x0002L << 16))]
    public void Build_VerrechnungLine_HasVatRateZeroAndItsOwnCase_AlsoAsAReturn(int count, int total, long expected)
    {
        var item = Build(Sale(Clearing(count, total))).GetProperty("cbChargeItems")[0];

        Assert.Equal(expected, item.GetProperty("ftChargeItemCase").GetInt64());
        Assert.Equal(0m, item.GetProperty("VATRate").GetDecimal());
        Assert.Equal(total, item.GetProperty("Amount").GetDecimal());
    }

    /// <summary>The sandbox run of T014: the recorded sale carries the case that the builder sends, and its RKSV code has the amount in the 0 % group.</summary>
    [Fact]
    public void Build_VerrechnungLine_UsesTheCaseThatTheSandboxCountedInTheZeroGroup()
    {
        using var sent = JsonDocument.Parse(FiscalFixtures.Request("clearing-0067"));
        var recorded = sent.RootElement.GetProperty("cbChargeItems")[1];
        var built = Build(Sale(Clearing(1, 7m))).GetProperty("cbChargeItems")[0];

        Assert.Equal(recorded.GetProperty("ftChargeItemCase").GetInt64(), built.GetProperty("ftChargeItemCase").GetInt64());
        Assert.Equal(recorded.GetProperty("VATRate").GetDecimal(), built.GetProperty("VATRate").GetDecimal());
        Assert.Contains("_12,00_0,00_0,00_7,00_0,00_", FiscalFixtures.Response("clearing-0067"), StringComparison.Ordinal);
    }

    [Fact]
    public void Build_CancelledVerrechnungLine_IsVoided()
    {
        var request = Build(Input(4, "2026-12-01T09:30:00Z", TransactionKind.Cancellation, [Clearing(-1, -5m)], PaymentMethod.Cash, -5m, cancels: 2));

        var item = request.GetProperty("cbChargeItems")[0];
        Assert.Equal(ClearingChargeItem | (0x0001L << 16), item.GetProperty("ftChargeItemCase").GetInt64());
        Assert.Equal(0m, item.GetProperty("VATRate").GetDecimal());
    }

    [Fact]
    public void Build_VerrechnungLineNextToAZeroRatedLine_KeepsBothApart_AndAddsUp()
    {
        var request = Build(Sale(new FiscalRequestLine("Steuerfrei", "1", 1, 2m, 0, RksvCategory.Zero), Clearing()));

        var items = request.GetProperty("cbChargeItems");
        Assert.Equal(0x4154_2000_0000_0017L, items[0].GetProperty("ftChargeItemCase").GetInt64());
        Assert.Equal(ClearingChargeItem, items[1].GetProperty("ftChargeItemCase").GetInt64());
        Assert.Equal(7m, request.GetProperty("cbPayItems")[0].GetProperty("Amount").GetDecimal());
    }

    [Fact]
    public void Build_VerrechnungLineIsNeverAMissingCategory_AlsoNextToOne()
    {
        var input = Sale(Clearing(), new FiscalRequestLine("Ohne Kategorie", "9", 1, 1m, 20, null));

        var error = Assert.Throws<FiscalRequestException>(() => FiscalRequestBuilder.Build(input));

        Assert.Equal(["Ohne Kategorie"], error.Details);
    }

    [Fact]
    public void Build_LineWithoutCategory_IsRefusedWithTheArticleNames()
    {
        var input = Sale(Pen(), new FiscalRequestLine("Ohne Kategorie", "9", 1, 1m, 20, null), new FiscalRequestLine("Auch ohne", "8", 1, 1m, 20, null));

        var error = Assert.Throws<FiscalRequestException>(() => FiscalRequestBuilder.Build(input));

        Assert.Equal("missingRksvCategory", error.Code);
        Assert.Equal(["Ohne Kategorie", "Auch ohne"], error.Details);
    }

    [Fact]
    public void Build_CashPayItem_IsGivenAndTheChangeIsNegative()
    {
        var pay = Build(CashSale()).GetProperty("cbPayItems");

        Assert.Equal(2, pay.GetArrayLength());
        Assert.Equal(0x4154_2000_0000_0001L, pay[0].GetProperty("ftPayItemCase").GetInt64());
        Assert.Equal(20m, pay[0].GetProperty("Amount").GetDecimal());
        Assert.Equal(0x4154_2000_0020_0001L, pay[1].GetProperty("ftPayItemCase").GetInt64());
        Assert.Equal(-7.6m, pay[1].GetProperty("Amount").GetDecimal());
    }

    [Fact]
    public void Build_CashWithoutGiven_UsesTheCashPartAndNoChange()
    {
        var pay = Build(Sale(Pen(), Juice())).GetProperty("cbPayItems");

        Assert.Equal(1, pay.GetArrayLength());
        Assert.Equal(12.4m, pay[0].GetProperty("Amount").GetDecimal());
    }

    [Fact]
    public void Build_CardOnly_HasNoCashItemAndTheCardItemIsNamedKarte()
    {
        var pay = Build(Input(7, "2026-12-01T09:45:00Z", TransactionKind.Sale, [Pen(), Juice()], PaymentMethod.Card, 0m, card: 12.4m)).GetProperty("cbPayItems");

        Assert.Equal(1, pay.GetArrayLength());
        Assert.Equal(0x4154_2000_0000_0002L, pay[0].GetProperty("ftPayItemCase").GetInt64());
        Assert.Equal("Karte", pay[0].GetProperty("Description").GetString());
    }

    [Fact]
    public void Build_NegativeCashSale_IsOneNegativeCashItem()
    {
        var pay = Build(Input(2, "2026-12-01T09:15:30Z", TransactionKind.Sale, [Pen(-1, -3m)], PaymentMethod.Cash, -3m)).GetProperty("cbPayItems");

        Assert.Equal(1, pay.GetArrayLength());
        Assert.Equal(-3m, pay[0].GetProperty("Amount").GetDecimal());
    }

    [Fact]
    public void Build_VoidFlagAndPreviousReference_OnCancellationOnly()
    {
        var cancellation = Build(Input(4, "2026-12-01T09:30:00Z", TransactionKind.Cancellation, [Pen(-2, -7m)], PaymentMethod.Cash, -7m, cancels: 2));
        var sale = Build(Sale(Pen()));

        Assert.Equal(0x4154_2000_0004_0001L, cancellation.GetProperty("ftReceiptCase").GetInt64());
        Assert.Equal(Reference(2).ToString(), cancellation.GetProperty("cbPreviousReceiptReference").GetString());
        Assert.Equal(0x4154_2000_0001_0013L, cancellation.GetProperty("cbChargeItems")[0].GetProperty("ftChargeItemCase").GetInt64());
        Assert.False(sale.TryGetProperty("cbPreviousReceiptReference", out _));
    }

    [Fact]
    public void Build_ReturnLine_CarriesTheReturnFlagAndTheSaleLineDoesNot()
    {
        var items = Build(Input(3, "2026-12-01T09:20:00Z", TransactionKind.Sale, [Pen(), Pen(-1, -3.5m)], PaymentMethod.Cash, 3.5m)).GetProperty("cbChargeItems");

        Assert.Equal(0x4154_2000_0000_0013L, items[0].GetProperty("ftChargeItemCase").GetInt64());
        Assert.Equal(0x4154_2000_0002_0013L, items[1].GetProperty("ftChargeItemCase").GetInt64());
    }

    [Theory]
    [InlineData(TransactionKind.Deposit, 25.5, "Einlage")]
    [InlineData(TransactionKind.Withdrawal, -25.5, "Entnahme")]
    public void Build_CashMovement_IsAPaymentTransferWithTheNonTaxableChargeItem(TransactionKind kind, double amount, string text)
    {
        var request = Build(Input(5, "2026-12-01T09:35:00Z", kind, amount: (decimal)amount));

        Assert.Equal(0x4154_2000_0000_0002L, request.GetProperty("ftReceiptCase").GetInt64());
        var item = request.GetProperty("cbChargeItems")[0];
        Assert.Equal(0x4154_2000_0000_00A8L, item.GetProperty("ftChargeItemCase").GetInt64());
        Assert.Equal((decimal)amount, item.GetProperty("Amount").GetDecimal());
        Assert.Equal(text, item.GetProperty("Description").GetString());
        Assert.Equal((decimal)amount, request.GetProperty("cbPayItems")[0].GetProperty("Amount").GetDecimal());
    }

    [Fact]
    public void Build_SumOfChargeItemsEqualsSumOfPayItems()
    {
        foreach (var data in Cases())
        {
            var request = Build((FiscalRequestInput)data[1]);
            var charge = request.GetProperty("cbChargeItems").EnumerateArray().Sum(i => i.GetProperty("Amount").GetDecimal());
            var pay = request.GetProperty("cbPayItems").EnumerateArray().Sum(i => i.GetProperty("Amount").GetDecimal());

            Assert.Equal(charge, pay);
        }
    }

    [Fact]
    public void Build_PayItemsThatDoNotAddUp_AreRefused()
    {
        var input = Input(2, "2026-12-01T09:15:30Z", TransactionKind.Sale, [Pen(), Juice()], PaymentMethod.Cash, 12.4m, 20m, 7m);

        Assert.Equal("unbalanced", Assert.Throws<FiscalRequestException>(() => FiscalRequestBuilder.Build(input)).Code);
    }

    [Fact]
    public void Build_SendsNoUserAndNoCardData()
    {
        var names = new HashSet<string>();
        foreach (var data in Cases())
        {
            var request = Build((FiscalRequestInput)data[1]);
            foreach (var property in request.EnumerateObject())
                names.Add(property.Name);
            foreach (var pay in request.GetProperty("cbPayItems").EnumerateArray())
                foreach (var property in pay.EnumerateObject())
                    names.Add(property.Name);
        }

        Assert.DoesNotContain("cbUser", names);
        Assert.DoesNotContain(names, name => name.Contains("card", StringComparison.OrdinalIgnoreCase) && name != "ftCashBoxID");
        Assert.DoesNotContain(names, name => name.Contains("last", StringComparison.OrdinalIgnoreCase) || name.Contains("brand", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Build_LateAndLookup_OnlyChangeTheReceiptCase()
    {
        var late = Build(CashSale(FiscalRequestMode.Late));
        var lookup = Build(CashSale(FiscalRequestMode.Lookup));

        Assert.Equal(0x4154_2000_0001_0001L, late.GetProperty("ftReceiptCase").GetInt64());
        Assert.Equal(0x4154_2000_8000_0001L, lookup.GetProperty("ftReceiptCase").GetInt64());
        Assert.Equal(late.GetProperty("cbReceiptMoment").GetString(), lookup.GetProperty("cbReceiptMoment").GetString());
    }
}
