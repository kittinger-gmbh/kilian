using System.Globalization;
using Kilian.Api.Labels;

namespace Kilian.Api.UnitTests.Labels;

public sealed class LabelPriceTests
{
    [Theory]
    [InlineData("9.90", "€ 9,90")]
    [InlineData("1234.50", "€ 1.234,50")]
    [InlineData("99999.99", "€ 99.999,99")]
    [InlineData("0.50", "€ 0,50")]
    public void Format_UsesGermanNumbersWithTwoDecimals(string price, string expected)
    {
        Assert.Equal(expected, LabelPrice.Format(decimal.Parse(price, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Format_DoesNotDependOnTheCurrentCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");

            Assert.Equal("€ 1.234,50", LabelPrice.Format(1234.50m));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
