using Kilian.Api.Stock;

namespace Kilian.Api.UnitTests.Stock;

/// <summary>
/// The lines of a revert ("Storno", User story 7, research R7): one line per ledger row of the original, with the opposite change and the
/// current stock as the base stock.
/// </summary>
public sealed class RevertTests
{
    private static readonly Guid Original = Guid.Parse("0195f6a0-0000-7000-8000-00000000d001");
    private static readonly Guid Shelf = Guid.Parse("0195f6a0-0000-7000-8000-00000000e001");
    private static readonly Guid Cellar = Guid.Parse("0195f6a0-0000-7000-8000-00000000e002");
    private static readonly Guid Candle = Guid.Parse("0195f6a0-0000-7000-8000-00000000a001");
    private static readonly Guid Paper = Guid.Parse("0195f6a0-0000-7000-8000-00000000a002");

    private static StockEntry Entry(Guid article, Guid location, decimal delta) => new()
    {
        MovementId = Original,
        ArticleId = article,
        LocationId = location,
        Delta = delta,
    };

    /// <summary>The current stock per (article, location) as a lookup; a pair without rows has 0.</summary>
    private static Func<Guid, Guid, decimal> Stock(params (Guid Article, Guid Location, decimal Quantity)[] rows) =>
        (article, location) => rows.Where(r => r.Article == article && r.Location == location).Sum(r => r.Quantity);

    [Fact]
    public void Delivery_RevertsOneLinePerLedgerRow()
    {
        var entries = new[] { Entry(Candle, Shelf, 10m), Entry(Paper, Cellar, 4m) };

        var lines = MovementLedger.RevertLines(entries, Stock((Candle, Shelf, 10m), (Paper, Cellar, 4m)));

        Assert.Equal(2, lines.Count);
        var candles = lines.Single(l => l.ArticleId == Candle);
        Assert.Equal(Shelf, candles.LocationId);
        Assert.Equal(-10m, candles.Quantity);
        Assert.Equal(EnteredAs.Change, candles.EnteredAs);
        Assert.Equal(10m, candles.BaseStock);
        var paper = lines.Single(l => l.ArticleId == Paper);
        Assert.Equal(Cellar, paper.LocationId);
        Assert.Equal(-4m, paper.Quantity);
        Assert.Equal(4m, paper.BaseStock);
    }

    [Fact]
    public void BaseStock_IsTheCurrentStockNotTheStockOfTheOriginal()
    {
        var entries = new[] { Entry(Candle, Shelf, 10m) };

        var lines = MovementLedger.RevertLines(entries, Stock((Candle, Shelf, 7m)));

        var line = Assert.Single(lines);
        Assert.Equal(-10m, line.Quantity);
        Assert.Equal(7m, line.BaseStock);
    }

    [Fact]
    public void Transfer_RevertAddsBackAtTheSourceAndTakesFromTheDestination()
    {
        // The transfer moved 3 candles from the shelf to the cellar: the ledger holds -3 at the source and +3 at the destination.
        var entries = new[] { Entry(Candle, Shelf, -3m), Entry(Candle, Cellar, 3m) };

        var lines = MovementLedger.RevertLines(entries, Stock((Candle, Shelf, 2m), (Candle, Cellar, 3m)));

        Assert.Equal(2, lines.Count);
        var source = lines.Single(l => l.LocationId == Shelf);
        Assert.Equal(3m, source.Quantity);
        Assert.Equal(2m, source.BaseStock);
        var destination = lines.Single(l => l.LocationId == Cellar);
        Assert.Equal(-3m, destination.Quantity);
        Assert.Equal(3m, destination.BaseStock);
        Assert.All(lines, l => Assert.Equal(EnteredAs.Change, l.EnteredAs));
    }

    [Fact]
    public void NoLedgerRows_NoLines() =>
        Assert.Empty(MovementLedger.RevertLines([], Stock()));
}
