// The pure parts of the booking (US6, research R8 and R9): booking lines from the evaluation rows, the preview numbers, and the lowest
// stock after the Stichzeitpunkt. The API is described in the header of backend/src/Kilian.Api/Inventory/InventoryBooking.cs (T067).

namespace Kilian.Api.UnitTests.Inventory;

using Kilian.Api.Inventory;

/// <summary>Booking of a closed run as pure functions over the evaluation rows and the later ledger deltas.</summary>
public sealed class InventoryBookingTests
{
    private static readonly Guid RunId = new("00000000-0000-0000-0000-000000000777");
    private static readonly Guid VendorId = new("00000000-0000-0000-0000-000000000900");

    private static Guid Id(int number) => new($"00000000-0000-0000-0000-{number:D12}");

    /// <summary>One evaluated row: the stock at the Stichzeitpunkt and what was counted; the difference is counted minus stock.</summary>
    private static EvaluationRow Row(
        int number,
        decimal stock,
        decimal counted = 0m,
        decimal unitValue = 1m,
        string name = "Artikel",
        string vendorName = "Alpha") => new(
            Id(number),
            name,
            ManufacturerNumber: null,
            IsActive: true,
            VendorId,
            vendorName,
            CalculationFactor: 2.5m,
            unitValue,
            ValueBasis.Valuation,
            stock,
            counted,
            counted - stock,
            CountedValue: counted * unitValue,
            Eans: [],
            Valuations: counted == 0m ? [] : [new ValuationGroup(unitValue, false, counted, counted * unitValue)]);

    // ------------------------------------------------------------------ booking lines

    [Fact]
    public void BookingLines_HaveOneLinePerRow_IncludingTheRowsWithoutDifference()
    {
        var rows = new[]
        {
            Row(1, stock: 5, counted: 3),
            Row(2, stock: 2, counted: 2),
            Row(3, stock: 0, counted: 4),
        };

        var lines = InventoryBooking.BookingLines(RunId, rows);

        Assert.Equal(3, lines.Count);
        Assert.Equal([Id(1), Id(2), Id(3)], lines.Select(l => l.ArticleId));
        Assert.All(lines, l => Assert.Equal(RunId, l.RunId));
        Assert.Equal(0m, lines[1].Change);
    }

    [Fact]
    public void BookingLines_CopyTheRowAndItsSnapshots_AndTakeTheChangeFromTheDifference()
    {
        var row = new EvaluationRow(
            Id(1),
            "Kerze rot",
            "KR-9",
            IsActive: false,
            VendorId,
            "Alpha GmbH",
            CalculationFactor: 2.5m,
            UnitValue: 3.98m,
            ValueBasis.BuyingPrice,
            Stock: 5m,
            Counted: 3m,
            Difference: -2m,
            CountedValue: 11.94m,
            Eans: ["4006381333931", "40170725"],
            Valuations: [new ValuationGroup(3.98m, false, 2m, 7.96m), new ValuationGroup(3.99m, true, 1m, 3.99m)]);

        var line = Assert.Single(InventoryBooking.BookingLines(RunId, [row]));

        Assert.Equal("4006381333931,40170725", line.Eans);
        Assert.Equal(
            [(3.98m, false, 2m, 7.96m), (3.99m, true, 1m, 3.99m)],
            line.Valuations.Select(v => (v.UnitValue, v.IsAdjusted, v.Counted, v.CountedValue)).ToArray());
        Assert.All(line.Valuations, v => Assert.Equal((RunId, Id(1)), (v.RunId, v.ArticleId)));
        Assert.Equal([0, 1], line.Valuations.Select(v => v.Position).ToArray());

        Assert.Equal("Kerze rot", line.ArticleName);
        Assert.Equal("KR-9", line.ManufacturerNumber);
        Assert.Equal("Alpha GmbH", line.VendorName);
        Assert.Equal(2.5m, line.CalculationFactor);
        Assert.Equal(3.98m, line.UnitValue);
        Assert.Equal(ValueBasis.BuyingPrice, line.ValueBasis);
        Assert.Equal(5m, line.StockBefore);
        Assert.Equal(3m, line.Counted);
        Assert.Equal(11.94m, line.CountedValue);
        Assert.Equal(-2m, line.Change);
    }

    [Fact]
    public void BookingLines_OfNoRows_AreEmpty()
    {
        Assert.Empty(InventoryBooking.BookingLines(RunId, []));
    }

    // ------------------------------------------------------------------ preview numbers

    [Fact]
    public void Preview_CountsOnlyTheRowsWithADifference_AndSumsTheSignedValueChange()
    {
        var rows = new[]
        {
            Row(1, stock: 5, counted: 3, unitValue: 4m),   // -2 x 4.00 = -8.00
            Row(2, stock: 0, counted: 2, unitValue: 1.5m), // +2 x 1.50 = +3.00
            Row(3, stock: 2, counted: 2, unitValue: 9m),   // no difference, not counted
            Row(4, stock: 1, counted: 0, unitValue: 2m),   // -1 x 2.00 = -2.00
        };

        var (articleCount, valueChange) = InventoryBooking.Preview(rows);

        Assert.Equal(3, articleCount);
        Assert.Equal(-7m, valueChange);
    }

    [Fact]
    public void Preview_RoundsTheSumOnce_AwayFromZero()
    {
        // Each row is 0.004 (rounds to 0.00 alone); the sum 0.008 rounds to 0.01.
        var rows = new[]
        {
            Row(1, stock: 0, counted: 1, unitValue: 0.004m),
            Row(2, stock: 0, counted: 1, unitValue: 0.004m),
        };

        var (_, valueChange) = InventoryBooking.Preview(rows);

        Assert.Equal(0.01m, valueChange);
    }

    [Fact]
    public void Preview_OfNoRowsOrOnlyEqualRows_IsZeroAndNoArticles()
    {
        var (articleCount, valueChange) = InventoryBooking.Preview([Row(1, stock: 2, counted: 2, unitValue: 5m)]);

        Assert.Equal(0, articleCount);
        Assert.Equal(0m, valueChange);
        Assert.Equal((0, 0m), InventoryBooking.Preview([]));
    }

    // ------------------------------------------------------------------ lowest stock after the cutoff

    [Fact]
    public void LowestStockAfter_WithoutLaterMovements_IsTheStockPlusTheChange()
    {
        Assert.Equal(3m, InventoryBooking.LowestStockAfter(stockAtCutoff: 5m, change: -2m, laterDeltas: []));
    }

    [Fact]
    public void LowestStockAfter_WithALaterDecreaseBelowZero_IsNegative()
    {
        // 5 counted down to 3 at the cutoff; a later sale of 4 takes it to -1.
        Assert.Equal(-1m, InventoryBooking.LowestStockAfter(stockAtCutoff: 5m, change: -2m, laterDeltas: [-4m]));
    }

    [Fact]
    public void LowestStockAfter_WithALaterIncreaseThenDecrease_UsesTheLowestPrefixSum()
    {
        // Prefix sums of +1, -4, +5 are 1, -3, 2: the lowest is -3 at the second movement, although the final stock is 5.
        // 5 - 2 - 3 = 0: not below 0.
        Assert.Equal(0m, InventoryBooking.LowestStockAfter(stockAtCutoff: 5m, change: -2m, laterDeltas: [1m, -4m, 5m]));
    }

    [Fact]
    public void LowestStockAfter_WithALaterIncreaseOnly_IsTheStockAfterTheBooking()
    {
        Assert.Equal(3m, InventoryBooking.LowestStockAfter(stockAtCutoff: 5m, change: -2m, laterDeltas: [10m]));
    }

    // ------------------------------------------------------------------ negative stock list

    [Fact]
    public void NegativeStock_ListsOnlyDecreasesThatGoBelowZero_AndNeverPositiveDifferences()
    {
        var rows = new[]
        {
            Row(1, stock: 5, counted: 3, name: "Bis minus", vendorName: "Alpha"),   // lowest -1 with the later sale
            Row(2, stock: 5, counted: 3, name: "Bleibt positiv", vendorName: "Alpha"), // lowest 3
            Row(3, stock: 0, counted: 3, name: "Zugang", vendorName: "Beta"),         // +3, never listed
            Row(4, stock: 1, counted: 0, name: "Leer", vendorName: "Beta"),           // lowest -5 with the later sale
        };
        var later = new Dictionary<Guid, IReadOnlyList<decimal>>
        {
            [Id(1)] = [-4m],
            [Id(3)] = [-9m],
            [Id(4)] = [-5m],
        };

        var negative = InventoryBooking.NegativeStock(rows, later);

        Assert.Equal([Id(1), Id(4)], negative.Select(n => n.ArticleId));
        Assert.Equal([-1m, -5m], negative.Select(n => n.LowestStock));
        Assert.Equal(["Bis minus", "Leer"], negative.Select(n => n.ArticleName));
    }

    [Fact]
    public void NegativeStock_OfNoRows_IsEmpty()
    {
        Assert.Empty(InventoryBooking.NegativeStock([], new Dictionary<Guid, IReadOnlyList<decimal>>()));
    }
}
