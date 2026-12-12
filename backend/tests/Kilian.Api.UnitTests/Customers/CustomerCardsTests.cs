using Kilian.Api.Articles;
using Kilian.Api.Customers;

namespace Kilian.Api.UnitTests.Customers;

// Customer card numbers (research R4, FR-011 to FR-014, SC-004). The body is a keyed Feistel permutation of the counter.
// The ten pinned vectors below must never change: cards printed from them are in customers' hands.
public sealed class CustomerCardsTests
{
    [Fact]
    public void Scramble_IsABijectionOverZeroToNinetyNineThousandNineHundredNinetyNineNine()
    {
        var bodies = new HashSet<int>();
        for (var counter = 0; counter <= 99_999; counter++)
        {
            var body = CustomerCards.Scramble(counter);

            Assert.InRange(body, 0, 99_999);
            Assert.True(bodies.Add(body), $"Scramble({counter}) repeats {body}.");
        }

        Assert.Equal(100_000, bodies.Count);
    }

    [Fact]
    public void Scramble_ConsecutiveCounters_DoNotShareAConstantDifference()
    {
        var differences = new HashSet<int>();
        for (var counter = 0; counter < 1_000; counter++)
        {
            differences.Add(CustomerCards.Scramble(counter + 1) - CustomerCards.Scramble(counter));
        }

        Assert.True(differences.Count > 100, $"Only {differences.Count} distinct differences in 1000 steps.");
    }

    [Fact]
    public void Prefix_IsTheConfirmedCardRange() =>
        Assert.Equal("2147391", CustomerCards.Prefix);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(42)]
    [InlineData(99_999)]
    public void Format_IsPrefixBodyAndValidGs1CheckDigit(int counter)
    {
        var ean = CustomerCards.Format(counter);

        Assert.Equal(13, ean.Length);
        Assert.StartsWith(CustomerCards.Prefix, ean, StringComparison.Ordinal);
        Assert.Equal(CustomerCards.Scramble(counter).ToString("D5", System.Globalization.CultureInfo.InvariantCulture), ean.Substring(7, 5));
        Assert.Null(Ean.Normalise(ean).Error);
    }

    [Theory]
    [InlineData(0, "2147391024715")]
    [InlineData(1, "2147391222357")]
    [InlineData(2, "2147391145342")]
    [InlineData(3, "2147391529326")]
    [InlineData(42, "2147391775853")]
    [InlineData(999, "2147391289664")]
    [InlineData(12345, "2147391846058")]
    [InlineData(50000, "2147391009538")]
    [InlineData(99998, "2147391263251")]
    [InlineData(99999, "2147391451689")]
    public void Format_PinnedVectors_NeverChange(int counter, string expected) =>
        Assert.Equal(expected, CustomerCards.Format(counter));

    [Theory]
    [InlineData(-1)]
    [InlineData(100_000)]
    public void Format_OutsideTheCounterRange_Throws(int counter) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => CustomerCards.Format(counter));

    [Fact]
    public void Validate_ValidCardNumber_IsOk()
    {
        var ean = CustomerCards.Format(42);

        var result = CustomerCards.Validate(ean);

        Assert.Null(result.Error);
        Assert.Equal(ean, result.Ean);
    }

    [Fact]
    public void Validate_SpacesAndHyphensAreStripped()
    {
        var ean = CustomerCards.Format(42);
        var typed = ean[..4] + "-" + ean[4..7] + " " + ean[7..];

        var result = CustomerCards.Validate(typed);

        Assert.Null(result.Error);
        Assert.Equal(ean, result.Ean);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2147391000")]
    [InlineData("21473910000001")]
    [InlineData("2147391ABCDEF")]
    public void Validate_NotThirteenDigits_IsInvalidFormat(string input) =>
        Assert.Equal("invalidFormat", CustomerCards.Validate(input).Error);

    [Fact]
    public void Validate_WrongCheckDigit_IsInvalidCheckDigit()
    {
        var ean = CustomerCards.Format(42);
        var last = ean[12] - '0';
        var wrong = ean[..12] + ((last + 1) % 10).ToString(System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal("invalidCheckDigit", CustomerCards.Validate(wrong).Error);
    }

    [Fact]
    public void Validate_ArticleRange_IsOutsideCustomerRange() =>
        Assert.Equal("outsideCustomerRange", CustomerCards.Validate(Ean.BuildCustom(1)).Error);

    [Fact]
    public void Validate_OtherEan_IsOutsideCustomerRange() =>
        Assert.Equal("outsideCustomerRange", CustomerCards.Validate("4006381333931").Error);
}
