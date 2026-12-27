using Kilian.Api.Pos;

namespace Kilian.Api.UnitTests.Pos;

/// <summary>
/// What the recorders derive from the lines of a sale with commission goods (feature 017, research R5, R8): one movement line per article,
/// no tax total for a line on a Verrechnungskonto, and a cancellation that keeps such a line without a tax rate.
/// </summary>
public sealed class CommissionSaleLinesTests
{
    private static readonly Guid Card = Guid.Parse("0195f6a0-0000-7000-8000-00000000a001");
    private static readonly Guid Candle = Guid.Parse("0195f6a0-0000-7000-8000-00000000a002");
    private static readonly Guid Rate = Guid.Parse("0195f6a0-0000-7000-8000-00000000b001");
    private static readonly Guid Proceeds = Guid.Parse("0195f6a0-0000-7000-8000-00000000c001");
    private static readonly Guid Clearing = Guid.Parse("0195f6a0-0000-7000-8000-00000000c002");

    private static RegisterSaleLine Line(short position, Guid article, decimal count, decimal total, bool clearing = false) => new()
    {
        Position = position,
        ArticleId = article,
        ArticleName = "Artikel",
        Count = count,
        UnitPrice = Math.Abs(total / count),
        LineTotal = total,
        DistributedDiscount = 0.10m,
        TaxRate = clearing ? null : 20m,
        TaxRateId = clearing ? null : Rate,
        AccountId = clearing ? Clearing : Proceeds,
    };

    [Fact]
    public void Movement_HasOneLinePerArticle_WithTheSummedCount_AlsoZero()
    {
        var lines = SaleRecorder.MovementLinesOf([Line(0, Card, 1m, 5m), Line(1, Candle, 2m, 12m), Line(2, Card, -1m, -3m)]);

        Assert.Equal([(Card, (short)0, 0m), (Candle, (short)1, 2m)], lines.Select(l => (l.ArticleId!.Value, l.Position, l.Quantity!.Value)));
    }

    [Fact]
    public void TaxTotals_LeaveOutTheLinesWithoutATaxRate()
    {
        var totals = SaleRecorder.TaxTotalsOf(Guid.NewGuid(), [Line(0, Card, 1m, 5m, clearing: true), Line(1, Candle, 1m, 12m)]);

        var total = Assert.Single(totals);
        Assert.Equal((Rate, 20m, 12m, 10m, 2m), (total.TaxRateId, total.TaxRate, total.Gross, total.Net, total.Tax));
    }

    [Fact]
    public void TaxTotals_OfClearingLinesOnly_AreNone() =>
        Assert.Empty(SaleRecorder.TaxTotalsOf(Guid.NewGuid(), [Line(0, Card, 1m, 5m, clearing: true)]));

    [Fact]
    public void Cancellation_NegatesTheLines_AndKeepsALineWithoutATaxRate()
    {
        var cancellation = Guid.NewGuid();

        var lines = SaleRecorder.CancellationLines(cancellation, [Line(0, Card, 2m, 10m, clearing: true), Line(1, Candle, 1m, 12m)]);

        var card = lines[0];
        Assert.Equal((cancellation, -2m, -10m, -0.10m, 5m), (card.TransactionId, card.Count, card.LineTotal, card.DistributedDiscount, card.UnitPrice));
        Assert.Equal((null, null, Clearing), (card.TaxRate, card.TaxRateId, card.AccountId));
        Assert.Equal((-1m, 20m, Rate, Proceeds), (lines[1].Count, lines[1].TaxRate, lines[1].TaxRateId, lines[1].AccountId));
    }
}
