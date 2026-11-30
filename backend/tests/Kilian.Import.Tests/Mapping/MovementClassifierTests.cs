using Kilian.Import.Legacy;
using Kilian.Import.Mapping;

namespace Kilian.Import.Tests.Mapping;

/// <summary>
/// The classification of old movement rows into kilian's kinds (research R8): the table of the research document, the negative amounts
/// and the skipped rows.
/// </summary>
public sealed class MovementClassifierTests
{
    /// <summary>Two real places of the old system; 1, 2, 3 and 44 are bookkeeping places.</summary>
    private const int Shop = 4;

    private const int Warehouse = 6;

    private static readonly DateTime At = new(2021, 1, 10, 9, 0, 0);

    private static LegacyMovementRow Row(decimal? amount, int from, int to) =>
        new(1, 1, from, to, amount, At, null, null);

    [Fact]
    public void NegativeAmountSwapsSourceAndDestination()
    {
        var result = MovementClassifier.Classify(Row(-3m, Shop, Warehouse));

        Assert.Equal(MovementRowKind.Transfer, result.Kind);
        Assert.Equal(Warehouse, result.FromOldId);
        Assert.Equal(Shop, result.ToOldId);
        Assert.Equal(3m, result.Quantity);
    }

    [Fact]
    public void PurchaseFromEinkaufIsAFinalizedDeliveryToTheRealPlace()
    {
        var result = MovementClassifier.Classify(Row(5m, BookkeepingPlaces.Purchase, Shop));

        Assert.Equal(MovementRowKind.Delivery, result.Kind);
        Assert.Equal(MovementReasonKey.Purchase, result.Reason);
        Assert.Equal(Shop, result.PlaceOldId);
        Assert.Equal(5m, result.Quantity);
    }

    [Fact]
    public void MoveBetweenRealPlacesIsATransferWithoutPlace()
    {
        var result = MovementClassifier.Classify(Row(2.5m, Shop, Warehouse));

        Assert.Equal(MovementRowKind.Transfer, result.Kind);
        Assert.Equal(MovementReasonKey.Transfer, result.Reason);
        Assert.Null(result.PlaceOldId);
        Assert.Equal(Shop, result.FromOldId);
        Assert.Equal(Warehouse, result.ToOldId);
        Assert.Equal(2.5m, result.Quantity);
    }

    [Theory]
    [InlineData(BookkeepingPlaces.Sale)]
    [InlineData(BookkeepingPlaces.ShoeppingSale)]
    public void SaleFromRealPlaceIsANegativeSaleCorrection(int sale)
    {
        var result = MovementClassifier.Classify(Row(1m, Shop, sale));

        Assert.Equal(MovementRowKind.Correction, result.Kind);
        Assert.Equal(MovementReasonKey.Sale, result.Reason);
        Assert.Equal(Shop, result.PlaceOldId);
        Assert.Equal(-1m, result.Quantity);
    }

    [Theory]
    [InlineData(BookkeepingPlaces.Sale)]
    [InlineData(BookkeepingPlaces.ShoeppingSale)]
    public void SaleToRealPlaceIsAPositiveSaleCorrection(int sale)
    {
        var result = MovementClassifier.Classify(Row(1m, sale, Shop));

        Assert.Equal(MovementRowKind.Correction, result.Kind);
        Assert.Equal(MovementReasonKey.Sale, result.Reason);
        Assert.Equal(Shop, result.PlaceOldId);
        Assert.Equal(1m, result.Quantity);
    }

    [Fact]
    public void CorrectionPlaceFromRealPlaceIsALegacyCorrectionWithSignedChange()
    {
        var toCorrection = MovementClassifier.Classify(Row(2m, Shop, BookkeepingPlaces.Correction));
        var fromCorrection = MovementClassifier.Classify(Row(2m, BookkeepingPlaces.Correction, Shop));
        var toPurchase = MovementClassifier.Classify(Row(2m, Shop, BookkeepingPlaces.Purchase));

        Assert.All(new[] { toCorrection, fromCorrection, toPurchase }, result =>
        {
            Assert.Equal(MovementRowKind.Correction, result.Kind);
            Assert.Equal(MovementReasonKey.LegacyCorrection, result.Reason);
            Assert.Equal(Shop, result.PlaceOldId);
        });
        Assert.Equal(-2m, toCorrection.Quantity);
        Assert.Equal(2m, fromCorrection.Quantity);
        Assert.Equal(-2m, toPurchase.Quantity);
    }

    [Fact]
    public void NegativeDeliveryFromEinkaufIsANegativeLegacyCorrection()
    {
        var result = MovementClassifier.Classify(Row(-2m, BookkeepingPlaces.Purchase, Shop));

        Assert.Equal(MovementRowKind.Correction, result.Kind);
        Assert.Equal(MovementReasonKey.LegacyCorrection, result.Reason);
        Assert.Equal(Shop, result.PlaceOldId);
        Assert.Equal(-2m, result.Quantity);
    }

    [Fact]
    public void MovesBetweenBookkeepingPlacesAreSkipped()
    {
        var result = MovementClassifier.Classify(Row(3m, BookkeepingPlaces.Purchase, BookkeepingPlaces.Sale));

        Assert.Equal(MovementRowKind.Skipped, result.Kind);
        Assert.Equal(SkipReason.BookkeepingOnly, result.Skip);
        Assert.Null(result.Quantity);
    }

    [Fact]
    public void MoveIntoItsOwnPlaceIsSkipped()
    {
        var result = MovementClassifier.Classify(Row(3m, Shop, Shop));

        Assert.Equal(SkipReason.SamePlace, result.Skip);
    }

    [Fact]
    public void ZeroAmountIsSkipped()
    {
        var result = MovementClassifier.Classify(Row(0m, Shop, Warehouse));

        Assert.Equal(MovementRowKind.Skipped, result.Kind);
        Assert.Equal(SkipReason.ZeroAmount, result.Skip);
    }

    [Fact]
    public void NullAmountIsSkipped()
    {
        var result = MovementClassifier.Classify(Row(null, Shop, Warehouse));

        Assert.Equal(MovementRowKind.Skipped, result.Kind);
        Assert.Equal(SkipReason.NoAmount, result.Skip);
    }

    [Fact]
    public void AmountWithOneDecimalIsKeptExactly()
    {
        var transfer = MovementClassifier.Classify(Row(0.5m, Shop, Warehouse));
        var correction = MovementClassifier.Classify(Row(-12.3m, BookkeepingPlaces.Correction, Shop));

        Assert.Equal(0.5m, transfer.Quantity);
        Assert.Equal(-12.3m, correction.Quantity);
    }

    [Fact]
    public void EffectsBookTheStockChangeOfEachKind()
    {
        var delivery = MovementClassifier.Classify(Row(5m, BookkeepingPlaces.Purchase, Shop));
        var transfer = MovementClassifier.Classify(Row(2.5m, Shop, Warehouse));
        var sale = MovementClassifier.Classify(Row(1m, Shop, BookkeepingPlaces.Sale));
        var skipped = MovementClassifier.Classify(Row(0m, Shop, Warehouse));

        Assert.Equal(new[] { (Shop, 5m) }, MovementClassifier.Effects(delivery));
        Assert.Equal(new[] { (Shop, -2.5m), (Warehouse, 2.5m) }, MovementClassifier.Effects(transfer));
        Assert.Equal(new[] { (Shop, -1m) }, MovementClassifier.Effects(sale));
        Assert.Empty(MovementClassifier.Effects(skipped));
    }
}
