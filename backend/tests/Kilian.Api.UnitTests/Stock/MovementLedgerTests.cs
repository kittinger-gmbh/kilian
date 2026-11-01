using Kilian.Api.History;
using Kilian.Api.Stock;

namespace Kilian.Api.UnitTests.Stock;

/// <summary>The ledger rows a finalized delivery books (research R5, data-model "StockEntry") and its <c>Finalized</c> history changes.</summary>
public sealed class MovementLedgerTests
{
    private static readonly Guid Movement = Guid.Parse("0195f6a0-0000-7000-8000-00000000d001");
    private static readonly Guid Shelf = Guid.Parse("0195f6a0-0000-7000-8000-00000000e001");
    private static readonly Guid Cellar = Guid.Parse("0195f6a0-0000-7000-8000-00000000e002");
    private static readonly Guid Candle = Guid.Parse("0195f6a0-0000-7000-8000-00000000a001");
    private static readonly Guid Paper = Guid.Parse("0195f6a0-0000-7000-8000-00000000a002");
    private static readonly Guid Ribbon = Guid.Parse("0195f6a0-0000-7000-8000-00000000a003");

    /// <summary>A delivery to two locations: candles counted 2.5 on the shelf and nothing in the cellar, paper 3 in the cellar, ribbon empty.</summary>
    private static StockMovement Delivery()
    {
        var candles = Line(1, Candle, "Stumpenkerze rot");
        candles.Counts.Add(new StockMovementLineCount { LineId = candles.Id, LocationId = Shelf, Quantity = 2.5m });
        candles.Counts.Add(new StockMovementLineCount { LineId = candles.Id, LocationId = Cellar, Quantity = 0m });

        var paper = Line(2, Paper, "Geschenkpapier");
        paper.Counts.Add(new StockMovementLineCount { LineId = paper.Id, LocationId = Cellar, Quantity = 3m });

        var ribbon = Line(3, Ribbon, "Schleifenband");

        return new StockMovement
        {
            Id = Movement,
            Number = 1042,
            Type = MovementType.Delivery,
            Status = MovementStatus.Draft,
            Lines = [candles, paper, ribbon],
        };
    }

    private static StockMovementLine Line(short position, Guid articleId, string name) => new()
    {
        Id = Guid.CreateVersion7(),
        MovementId = Movement,
        Position = position,
        ArticleId = articleId,
        ArticleName = name,
    };

    [Fact]
    public void Delivery_BooksOnePositiveEntryPerLineAndLocation()
    {
        var movement = Delivery();

        var entries = MovementLedger.ForDelivery(movement);

        var candles = entries.Single(e => e.ArticleId == Candle);
        Assert.Equal(Movement, candles.MovementId);
        Assert.Equal(Shelf, candles.LocationId);
        Assert.Equal(2.5m, candles.Delta);
        var paper = entries.Single(e => e.ArticleId == Paper);
        Assert.Equal(Cellar, paper.LocationId);
        Assert.Equal(3m, paper.Delta);
        Assert.Equal(2, entries.Count);
    }

    [Fact]
    public void Delivery_ZeroAndEmptyCountsBookNothing()
    {
        var movement = Delivery();

        var entries = MovementLedger.ForDelivery(movement);

        Assert.DoesNotContain(entries, e => e.ArticleId == Ribbon);
        Assert.DoesNotContain(entries, e => e.LocationId == Cellar && e.ArticleId == Candle);
        Assert.All(entries, e => Assert.NotEqual(0m, e.Delta));
    }

    [Fact]
    public void Finalized_ChangesHoldLineCountAndTotalQuantity()
    {
        var movement = Delivery();

        var changes = MovementLedger.FinalizedChanges(movement);

        Assert.Equal(["lineCount", "totalQuantity"], changes.Select(c => c.Field));
        Assert.All(changes, c => Assert.Null(c.Old));
        Assert.Equal(3, changes[0].New!.GetValue<int>());
        Assert.Equal(5.5m, changes[1].New!.GetValue<decimal>());
    }

    // ---- transfer (User story 5)

    /// <summary>A transfer of candles (5) and paper (2) from the cellar to the shop, one line each.</summary>
    private static StockMovement Transfer()
    {
        var candles = Line(0, Candle, "Stumpenkerze rot");
        candles.Quantity = 5m;
        var paper = Line(1, Paper, "Geschenkpapier");
        paper.Quantity = 2m;
        return new StockMovement
        {
            Id = Movement,
            Number = 1043,
            Type = MovementType.Transfer,
            Status = MovementStatus.Draft,
            SourceLocationId = Cellar,
            DestinationLocationId = Shelf,
            Lines = [candles, paper],
        };
    }

    [Fact]
    public void Transfer_BooksMinusAtTheSourceAndPlusAtTheDestinationPerLine()
    {
        var entries = MovementLedger.ForTransfer(Transfer());

        Assert.Equal(4, entries.Count);
        Assert.Contains(entries, e => e.ArticleId == Candle && e.LocationId == Cellar && e.Delta == -5m);
        Assert.Contains(entries, e => e.ArticleId == Candle && e.LocationId == Shelf && e.Delta == 5m);
        Assert.Contains(entries, e => e.ArticleId == Paper && e.LocationId == Cellar && e.Delta == -2m);
        Assert.Contains(entries, e => e.ArticleId == Paper && e.LocationId == Shelf && e.Delta == 2m);
        Assert.All(entries, e => Assert.Equal(Movement, e.MovementId));
    }

    [Fact]
    public void Transfer_FinalizedChangesHoldLineCountAndTheMovedQuantity()
    {
        var changes = MovementLedger.FinalizedChanges(Transfer());

        Assert.Equal(2, changes[0].New!.GetValue<int>());
        Assert.Equal(7m, changes[1].New!.GetValue<decimal>());
    }

    // ---- correction (User story 6)

    /// <summary>A correction: candles decreased by 2 in the shop, paper increased by 3 in the cellar.</summary>
    private static StockMovement Correction()
    {
        var candles = Line(0, Candle, "Stumpenkerze rot");
        candles.LocationId = Shelf;
        candles.Quantity = -2m;
        candles.EnteredAs = EnteredAs.Change;
        var paper = Line(1, Paper, "Geschenkpapier");
        paper.LocationId = Cellar;
        paper.Quantity = 3m;
        paper.EnteredAs = EnteredAs.NewCount;
        paper.BaseStock = 7m;
        return new StockMovement
        {
            Id = Movement,
            Number = 1044,
            Type = MovementType.Correction,
            Status = MovementStatus.Draft,
            Lines = [candles, paper],
        };
    }

    [Fact]
    public void Correction_BooksTheSignedChangeAtTheLinesLocation()
    {
        var entries = MovementLedger.ForCorrection(Correction());

        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.ArticleId == Candle && e.LocationId == Shelf && e.Delta == -2m);
        Assert.Contains(entries, e => e.ArticleId == Paper && e.LocationId == Cellar && e.Delta == 3m);
    }

    [Fact]
    public void Correction_FinalizedChangesSumTheAbsoluteChanges()
    {
        var changes = MovementLedger.FinalizedChanges(Correction());

        Assert.Equal(2, changes[0].New!.GetValue<int>());
        Assert.Equal(5m, changes[1].New!.GetValue<decimal>());
    }
}
