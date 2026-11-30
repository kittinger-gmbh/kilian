using System.Globalization;
using System.Text.Json;
using Kilian.Api.Pos;

namespace Kilian.Api.UnitTests.Pos;

/// <summary>
/// The money vectors of research R7, shared with the frontend (<c>backend/tests/Fixtures/pos-math.json</c>, copied to the output directory).
/// Written before <see cref="PosMath"/> is implemented: they fail until T012. Vector values are passed as strings (euros with two decimals),
/// lists as "|"-separated strings, so the theory data is serialisable.
/// </summary>
public sealed class PosMathTests
{
    private static decimal Euro(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    private static decimal[] Euros(string list) => list.Split('|').Select(Euro).ToArray();

    private static JsonDocument LoadFixture()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "pos-math.json");
        return JsonDocument.Parse(File.ReadAllText(path));
    }

    private static IEnumerable<object[]> Group(string name, Func<JsonElement, object[]> row)
    {
        using var document = LoadFixture();
        return document.RootElement.GetProperty(name).EnumerateArray().Select(row).ToArray();
    }

    private static string Text(JsonElement vector, string property) => vector.GetProperty(property).GetString()!;

    private static string Joined(JsonElement vector, string property) =>
        string.Join('|', vector.GetProperty(property).EnumerateArray().Select(v => v.GetString()!));

    public static IEnumerable<object[]> LineAmountVectors() =>
        Group("lineAmount", v => [Text(v, "count"), Text(v, "unitPrice"), Text(v, "expected")]);

    public static IEnumerable<object[]> LineTotalVectors() =>
        Group("lineTotal", v => [Text(v, "count"), Text(v, "unitPrice"), Text(v, "lineDiscount"), Text(v, "expected")]);

    public static IEnumerable<object[]> PercentDiscountVectors() =>
        Group("percentDiscount", v => [Text(v, "subtotal"), Text(v, "percent"), Text(v, "expected")]);

    public static IEnumerable<object[]> DistributionVectors() =>
        Group("distribution", v => [Joined(v, "lineTotals"), Text(v, "discount"), Joined(v, "expected")]);

    public static IEnumerable<object[]> TaxFromGrossVectors() =>
        Group("taxFromGross", v => [Text(v, "gross"), Text(v, "rate"), Text(v, "tax"), Text(v, "net")]);

    public static IEnumerable<object[]> QuickSelectVectors() =>
        Group("quickSelects", v => [Text(v, "total"), Joined(v, "expected")]);

    [Theory]
    [MemberData(nameof(LineAmountVectors))]
    public void LineAmount_MatchesTheFixture(string count, string unitPrice, string expected) =>
        Assert.Equal(Euro(expected), PosMath.LineAmount(Euro(count), Euro(unitPrice)));

    [Theory]
    [MemberData(nameof(LineTotalVectors))]
    public void LineTotal_MatchesTheFixture(string count, string unitPrice, string lineDiscount, string expected) =>
        Assert.Equal(Euro(expected), PosMath.LineTotal(Euro(count), Euro(unitPrice), Euro(lineDiscount)));

    [Theory]
    [MemberData(nameof(PercentDiscountVectors))]
    public void PercentDiscount_MatchesTheFixture(string subtotal, string percent, string expected) =>
        Assert.Equal(Euro(expected), PosMath.PercentDiscount(Euro(subtotal), Euro(percent)));

    [Theory]
    [MemberData(nameof(DistributionVectors))]
    public void Distribute_MatchesTheFixture(string lineTotals, string discount, string expected) =>
        Assert.Equal(Euros(expected), PosMath.Distribute(Euros(lineTotals), Euro(discount)));

    [Fact]
    public void Distribute_EqualFractions_GoToTheFirstLinesInBasketOrder() =>
        Assert.Equal(new[] { 0.34m, 0.33m, 0.33m }, PosMath.Distribute(new[] { 10.00m, 10.00m, 10.00m }, 1.00m));

    [Fact]
    public void Distribute_SharesSumExactlyToTheDiscount_NeverNegative_AndNeverMoreThanACentOffTheExactShare()
    {
        var random = new Random(42);
        for (var caseNumber = 0; caseNumber < 300; caseNumber++)
        {
            var lineCount = random.Next(1, 12);
            var lineTotals = Enumerable.Range(0, lineCount).Select(_ => random.Next(0, 20_000) / 100m).ToArray();
            var subtotal = lineTotals.Sum();
            if (subtotal <= 0)
            {
                continue;
            }

            var discount = Math.Round(subtotal * random.Next(0, 101) / 100m, 2, MidpointRounding.AwayFromZero);
            var shares = PosMath.Distribute(lineTotals, discount);

            Assert.Equal(lineCount, shares.Count);
            Assert.Equal(discount, shares.Sum());
            for (var i = 0; i < lineCount; i++)
            {
                Assert.True(shares[i] >= 0, $"case {caseNumber}: share {i} is negative");
                var exact = discount * lineTotals[i] / subtotal;
                Assert.True(Math.Abs(shares[i] - exact) <= 0.01m, $"case {caseNumber}: share {i} is more than a cent off {exact}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(TaxFromGrossVectors))]
    public void TaxFromGross_MatchesTheFixture(string gross, string rate, string tax, string net)
    {
        var split = PosMath.TaxFromGross(Euro(gross), Euro(rate));

        Assert.Equal(Euro(tax), split.Tax);
        Assert.Equal(Euro(net), split.Net);
    }

    [Theory]
    [MemberData(nameof(QuickSelectVectors))]
    public void QuickSelects_MatchTheFixture(string total, string expected) =>
        Assert.Equal(Euros(expected), PosMath.QuickSelects(Euro(total)));
}
