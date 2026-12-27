using System.Text.Json;
using Kilian.Api.Pos;

namespace Kilian.Api.UnitTests.Pos;

/// <summary>
/// Validation of a sale request without transaction discount (data-model "Validation codes", FR-017, FR-019, FR-025). Written before
/// <see cref="SaleDocument.Validate"/> works (T062): the validation answers "not implemented" now, so every case below is red.
/// </summary>
public sealed class SaleDocumentTests
{
    private static SaleLineInput Line(decimal? count = 1m, decimal? unitPrice = 9.90m, decimal? lineDiscount = null, Guid? article = null) =>
        new(article ?? Guid.NewGuid(), count, unitPrice, lineDiscount, null);

    private static SaleInput Sale(decimal? given = null, params SaleLineInput[] lines) =>
        new(Guid.NewGuid(), lines, null, "cash", given);

    private static string[] Codes(IReadOnlyDictionary<string, string[]> errors, string field) =>
        errors.TryGetValue(field, out var codes) ? codes : [];

    [Fact]
    public void Lines_MissingOrEmpty_AreRequired()
    {
        var missing = SaleDocument.Validate(new SaleInput(Guid.NewGuid(), null, null, "cash", null));
        var empty = SaleDocument.Validate(Sale(null));

        Assert.Contains("required", Codes(missing, "lines"));
        Assert.Contains("required", Codes(empty, "lines"));
    }

    [Fact]
    public void Lines_MoreThan200_AreTooMany()
    {
        var lines = Enumerable.Range(0, 201).Select(_ => Line()).ToArray();

        Assert.Contains("tooMany", Codes(SaleDocument.Validate(Sale(null, lines)), "lines"));
    }

    [Fact]
    public void Lines_TheSameArticleTwice_AreLeftToTheCheckThatKnowsTheCategory()
    {
        // Feature 017: a commission article may repeat; SaleRecorder refuses a repeated normal article (CommissionSaleTests).
        var article = Guid.NewGuid();

        Assert.Empty(SaleDocument.Validate(Sale(null, Line(article: article), Line(article: article))));
    }

    [Theory]
    [InlineData(100, "999.9", false)]
    [InlineData(101, "999.9", true)]
    [InlineData(101, "-999.9", true)]
    public void Lines_TheSummedCountOfAnArticle_MustFitItsMovementLine(int repeats, string count, bool refused)
    {
        var article = Guid.NewGuid();
        var each = decimal.Parse(count, System.Globalization.CultureInfo.InvariantCulture);
        var lines = Enumerable.Range(0, repeats).Select(_ => Line(count: each, unitPrice: 0.01m, article: article)).ToArray();

        Assert.Equal(refused, Codes(SaleDocument.Validate(Sale(null, lines)), "lines").Contains("outOfRange"));
    }

    [Fact]
    public void Count_ZeroOrMissing_IsRejected()
    {
        Assert.Contains("zero", Codes(SaleDocument.Validate(Sale(null, Line(count: 0m))), "lines[0].count"));
        Assert.Contains("required", Codes(SaleDocument.Validate(Sale(null, Line(count: null))), "lines[0].count"));
    }

    [Theory]
    [InlineData("1000")]
    [InlineData("-1000")]
    public void Count_OutsideMinus999point9To999point9_IsOutOfRange(string count)
    {
        var errors = SaleDocument.Validate(Sale(null, Line(count: decimal.Parse(count, System.Globalization.CultureInfo.InvariantCulture))));

        Assert.Contains("outOfRange", Codes(errors, "lines[0].count"));
    }

    [Fact]
    public void Count_WithTwoDecimals_IsTooManyDecimals()
    {
        Assert.Contains("tooManyDecimals", Codes(SaleDocument.Validate(Sale(null, Line(count: 0.25m))), "lines[0].count"));
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("-0.5")]
    public void Count_WithOneDecimalOrNegative_IsAllowed(string count)
    {
        var errors = SaleDocument.Validate(Sale(null, Line(count: decimal.Parse(count, System.Globalization.CultureInfo.InvariantCulture))));

        Assert.Empty(Codes(errors, "lines[0].count"));
    }

    [Fact]
    public void UnitPrice_Missing_IsRequired() =>
        Assert.Contains("required", Codes(SaleDocument.Validate(Sale(null, Line(unitPrice: null))), "lines[0].unitPrice"));

    [Theory]
    [InlineData("0")]
    [InlineData("100000")]
    public void UnitPrice_OutsideZeroExclusiveToMax_IsOutOfRange(string price)
    {
        var errors = SaleDocument.Validate(Sale(null, Line(unitPrice: decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture))));

        Assert.Contains("outOfRange", Codes(errors, "lines[0].unitPrice"));
    }

    [Theory]
    [InlineData("0.01")]
    [InlineData("99999.99")]
    public void UnitPrice_AtTheEdgesOfTheRange_IsAllowed(string price)
    {
        var errors = SaleDocument.Validate(Sale(null, Line(unitPrice: decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture))));

        Assert.Empty(Codes(errors, "lines[0].unitPrice"));
    }

    [Fact]
    public void LineDiscount_Negative_IsRejected()
    {
        Assert.Contains("negative", Codes(SaleDocument.Validate(Sale(null, Line(lineDiscount: -1m))), "lines[0].lineDiscount"));
    }

    [Fact]
    public void LineDiscount_WithThreeDecimals_IsTooManyDecimals()
    {
        Assert.Contains("tooManyDecimals", Codes(SaleDocument.Validate(Sale(null, Line(lineDiscount: 1.001m))), "lines[0].lineDiscount"));
    }

    [Fact]
    public void LineDiscount_AboveTheAbsoluteLineAmount_Exceeds()
    {
        Assert.Contains("exceedsLine", Codes(SaleDocument.Validate(Sale(null, Line(count: 1m, unitPrice: 9.90m, lineDiscount: 9.91m))), "lines[0].lineDiscount"));
    }

    [Fact]
    public void LineDiscount_EqualToTheAbsoluteAmountOfAReturn_IsAllowed()
    {
        var errors = SaleDocument.Validate(Sale(null, Line(count: -1m, unitPrice: 9.90m, lineDiscount: 9.90m)));

        Assert.Empty(Codes(errors, "lines[0].lineDiscount"));
    }

    [Fact]
    public void Given_BelowTheTotal_IsBelowTotal_AndTheTotalItselfIsAllowed()
    {
        Assert.Contains("belowTotal", Codes(SaleDocument.Validate(Sale(9.89m, Line(count: 1m, unitPrice: 9.90m))), "given"));
        Assert.Empty(Codes(SaleDocument.Validate(Sale(9.90m, Line(count: 1m, unitPrice: 9.90m))), "given"));
    }

    [Fact]
    public void Given_WhenTheTotalIsZeroOrNegative_IsNotAllowed()
    {
        var zero = SaleDocument.Validate(Sale(1m, Line(count: 1m, unitPrice: 9.90m, lineDiscount: 9.90m)));
        var negative = SaleDocument.Validate(Sale(50m, Line(count: -1m, unitPrice: 9.90m)));

        Assert.Contains("notAllowed", Codes(zero, "given"));
        Assert.Contains("notAllowed", Codes(negative, "given"));
    }

    [Fact]
    public void NegativeTotalWithoutGiven_IsAllowed()
    {
        Assert.Empty(SaleDocument.Validate(Sale(null, Line(count: -1m, unitPrice: 9.90m))));
    }

    [Fact]
    public void ValidBasket_HasNoErrors()
    {
        var errors = SaleDocument.Validate(Sale(50m, Line(count: 2m, unitPrice: 4.50m, lineDiscount: 1m), Line(count: 1.5m, unitPrice: 10m)));

        Assert.Empty(errors);
    }

    // Transaction discount (FR-020, data-model "Validation codes"): validated by SaleDocument.Validate (T119).

    /// <summary>A sale request with a transaction discount; the subtotal of the lines below is 23,00 euros.</summary>
    private static SaleInput Discounted(DiscountInput? discount, params SaleLineInput[] lines) =>
        new(Guid.NewGuid(), lines, discount, "cash", null);

    private static SaleLineInput[] BasketWithSubtotal23() =>
        [Line(count: 2m, unitPrice: 4.50m, lineDiscount: 1m), Line(count: 1.5m, unitPrice: 10m)];

    [Theory]
    [InlineData("percent", "0")]
    [InlineData("percent", "-5")]
    [InlineData("percent", "100.01")]
    [InlineData("amount", "0")]
    [InlineData("amount", "-1")]
    [InlineData("bogus", "10")]
    public void Discount_OutOfRange_IsOutOfRange(string kind, string value)
    {
        var errors = SaleDocument.Validate(Discounted(new DiscountInput(kind, decimal.Parse(value)), BasketWithSubtotal23()));

        Assert.Contains("outOfRange", Codes(errors, "discount"));
    }

    [Fact]
    public void Discount_OfOneHundredPercent_IsAllowed()
    {
        var errors = SaleDocument.Validate(Discounted(new DiscountInput("percent", 100m), BasketWithSubtotal23()));

        Assert.Empty(Codes(errors, "discount"));
    }

    [Theory]
    [InlineData("percent", "10.001")]
    [InlineData("amount", "1.005")]
    public void Discount_WithMoreThanTwoDecimals_IsTooManyDecimals(string kind, string value)
    {
        var errors = SaleDocument.Validate(Discounted(new DiscountInput(kind, decimal.Parse(value)), BasketWithSubtotal23()));

        Assert.Contains("tooManyDecimals", Codes(errors, "discount"));
    }

    [Fact]
    public void AmountDiscount_AboveTheSubtotalAfterLineDiscounts_ExceedsSubtotal()
    {
        // Subtotal after the line discount: 2 × 4,50 − 1,00 + 1,5 × 10,00 = 23,00 euros.
        var errors = SaleDocument.Validate(Discounted(new DiscountInput("amount", 23.01m), BasketWithSubtotal23()));

        Assert.Contains("exceedsSubtotal", Codes(errors, "discount"));
    }

    [Fact]
    public void AmountDiscount_EqualToTheSubtotal_IsAllowed()
    {
        var errors = SaleDocument.Validate(Discounted(new DiscountInput("amount", 23m), BasketWithSubtotal23()));

        Assert.Empty(Codes(errors, "discount"));
    }

    [Fact]
    public void Discount_WithAReturnLine_IsWithReturns()
    {
        var basket = new[] { Line(count: 2m, unitPrice: 4.50m), Line(count: -1m, unitPrice: 4.50m) };

        var percent = SaleDocument.Validate(Discounted(new DiscountInput("percent", 10m), basket));
        var amount = SaleDocument.Validate(Discounted(new DiscountInput("amount", 1m), basket));

        Assert.Contains("withReturns", Codes(percent, "discount"));
        Assert.Contains("withReturns", Codes(amount, "discount"));
    }

    [Fact]
    public void NoDiscount_HasNoDiscountErrors()
    {
        Assert.Empty(Codes(SaleDocument.Validate(Discounted(null, BasketWithSubtotal23())), "discount"));
    }

    // Feature 017, research R9: "priceEntered" is not recorded; it only has to survive in the stored request of a card payment.

    [Theory]
    [InlineData(""", "priceEntered": true""", true)]
    [InlineData(""", "priceEntered": false""", false)]
    [InlineData("", false)]
    public void Read_PriceEntered_IsOptionalAndFalseWhenLeftOut(string member, bool expected)
    {
        using var document = JsonDocument.Parse(
            $$"""{ "id": "{{Guid.NewGuid()}}", "paymentMethod": "cash", "lines": [{ "articleId": "{{Guid.NewGuid()}}", "count": 1, "unitPrice": 4.2{{member}} }] }""");

        var (input, errors) = SaleEndpoints.Read(document.RootElement);

        Assert.Empty(errors);
        Assert.Equal(expected, Assert.Single(input.Lines!).PriceEntered);
    }

    [Fact]
    public void PriceEntered_SurvivesTheStoredRequestOfACardPayment()
    {
        var line = Line(unitPrice: 4.20m) with { PriceEntered = true };

        var stored = new CardPaymentRequest(Sale(null, line), 0m, null).ToJson();

        Assert.True(Assert.Single(CardPaymentRequest.Read(stored).Sale.Lines!).PriceEntered);
    }
}
