using Kilian.Api.Pos;

namespace Kilian.Api.UnitTests.Pos;

/// <summary>
/// The day figures of the overview (FR-036, research R15a) over in-memory rows. Written before <see cref="DayFigures"/> exists (T084): the
/// hand calculation below is the one of the quickstart (sale with 20 % and 10 % lines, a return, a cancellation, a deposit, a withdrawal).
/// </summary>
public sealed class DayFiguresTests
{
    // Sale 1: two candles at 4,50 € with 1,00 € line discount (8,00 €, 20 %) and one cookbook at 10,00 € (10 %); subtotal 18,00 €, 10 %
    // transaction discount 1,80 €, total 16,20 €. Gross 6,00 € (20 %) and 10,20 € (10 %).
    // Sale 2: a return of one candle at 4,50 € (20 %), total −4,50 €.
    // Cancellation 3 of a cookbook (10 %): −5,00 € with a line discount of 0,50 € kept positive.
    // Deposit 4: +20,00 €. Withdrawal 5: −12,50 €. Opening balance 10,00 €.
    private static readonly FigureTransaction Sale1 = new(1, TransactionKind.Sale, 16.20m, 1.80m);
    private static readonly FigureTransaction Sale2 = new(2, TransactionKind.Sale, -4.50m, null);
    private static readonly FigureTransaction Cancellation3 = new(3, TransactionKind.Cancellation, -5.00m, null);
    private static readonly FigureTransaction Deposit4 = new(4, TransactionKind.Deposit, 20.00m, null);
    private static readonly FigureTransaction Withdrawal5 = new(5, TransactionKind.Withdrawal, -12.50m, null);

    private static readonly FigureLine[] Lines =
    [
        new(TransactionKind.Sale, 2m, 8.00m, 1.00m),
        new(TransactionKind.Sale, 1m, 10.00m, 0m),
        new(TransactionKind.Sale, -1m, -4.50m, 0m),
        new(TransactionKind.Cancellation, -1m, -5.00m, 0.50m),
    ];

    private static readonly FigureTaxTotal[] TaxTotals =
    [
        new(20m, 6.00m, 5.00m, 1.00m),
        new(10m, 10.20m, 9.27m, 0.93m),
        new(20m, -4.50m, -3.75m, -0.75m),
        new(10m, -5.00m, -4.55m, -0.45m),
    ];

    private static DayFiguresResponse Hand() =>
        DayFigures.Compute(10.00m, [Sale1, Sale2, Cancellation3, Deposit4, Withdrawal5], Lines, TaxTotals);

    [Fact]
    public void OpeningBalance_IsTheGivenOpeningBalance() => Assert.Equal(10.00m, Hand().OpeningBalance);

    [Fact]
    public void SalesCount_CountsSalesOnly_ReturnsIncluded() => Assert.Equal(2, Hand().SalesCount);

    [Fact]
    public void GrossTurnover_IsSalesMinusCancellations() => Assert.Equal(6.70m, Hand().GrossTurnover);

    [Fact]
    public void ReturnsTotal_IsTheLineTotalsOfNegativeSaleLines() => Assert.Equal(-4.50m, Hand().ReturnsTotal);

    [Fact]
    public void Cancellations_CountAndTotal()
    {
        var figures = Hand();

        Assert.Equal(1, figures.CancellationsCount);
        Assert.Equal(-5.00m, figures.CancellationsTotal);
    }

    [Fact]
    public void DiscountsTotal_TransactionAndLineDiscountsOfSalesMinusCancellations() =>
        Assert.Equal(2.30m, Hand().DiscountsTotal);

    [Fact]
    public void TaxTotals_PerRateGrossNetAndTax_OrderedByRate()
    {
        var taxTotals = Hand().TaxTotals;

        Assert.Equal(2, taxTotals.Count);
        Assert.Equal((10m, 5.20m, 4.72m, 0.48m), (taxTotals[0].TaxRate, taxTotals[0].Gross, taxTotals[0].Net, taxTotals[0].Tax));
        Assert.Equal((20m, 1.50m, 1.25m, 0.25m), (taxTotals[1].TaxRate, taxTotals[1].Gross, taxTotals[1].Net, taxTotals[1].Tax));
    }

    [Fact]
    public void TaxTotals_GrossSumsToGrossTurnover() =>
        Assert.Equal(Hand().GrossTurnover, Hand().TaxTotals.Sum(t => t.Gross));

    [Fact]
    public void DepositsAndWithdrawals_AreSignedEffectsOnTheBalance()
    {
        var figures = Hand();

        Assert.Equal(20.00m, figures.Deposits);
        Assert.Equal(-12.50m, figures.Withdrawals);
    }

    [Fact]
    public void ExpectedBalance_IsOpeningBalancePlusAllEffects() => Assert.Equal(24.20m, Hand().ExpectedBalance);

    [Fact]
    public void LastNumber_IsTheHighestTransactionNumberOfTheDay() => Assert.Equal(5, Hand().LastNumber);

    [Fact]
    public void EmptyDay_HasZeroFiguresAndNoLastNumber()
    {
        var figures = DayFigures.Compute(42.00m, [], [], []);

        Assert.Equal(42.00m, figures.OpeningBalance);
        Assert.Equal(42.00m, figures.ExpectedBalance);
        Assert.Equal(0, figures.SalesCount);
        Assert.Equal(0m, figures.GrossTurnover);
        Assert.Equal(0, figures.LastNumber);
        Assert.Empty(figures.TaxTotals);
    }
}
