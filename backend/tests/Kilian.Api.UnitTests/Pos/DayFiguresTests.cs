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
    public void ReturnsTotal_IsNetOfACancelledReturn()
    {
        // Cancellation 6 reverts sale 2: its line has the count +1 and the line total +4,50 €.
        var cancellation = new FigureTransaction(6, TransactionKind.Cancellation, 4.50m, null);
        FigureLine[] lines = [.. Lines, new(TransactionKind.Cancellation, 1m, 4.50m, 0m)];

        var figures = DayFigures.Compute(10.00m, [Sale1, Sale2, Cancellation3, Deposit4, Withdrawal5, cancellation], lines, TaxTotals);

        Assert.Equal(0.00m, figures.ReturnsTotal);
    }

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

    // Card day (feature 013): a card-only sale of 10,00 € (cash part 0), a split sale of 12,00 € (5,00 € cash, 7,00 € card), the card-only
    // cancellation of the first sale, and a deposit of 20,00 €. Opening balance 10,00 €. Card parts never move the cash balance.
    private static readonly FigureTransaction CardSale6 = new(6, TransactionKind.Sale, 0m, null, Total: 10.00m, CardAmount: 10.00m);
    private static readonly FigureTransaction SplitSale7 = new(7, TransactionKind.Sale, 5.00m, null, Total: 12.00m, CardAmount: 7.00m);
    private static readonly FigureTransaction CardCancellation8 = new(8, TransactionKind.Cancellation, 0m, null, Total: -10.00m, CardAmount: -10.00m);

    private static DayFiguresResponse CardDay() =>
        DayFigures.Compute(10.00m, [CardSale6, SplitSale7, CardCancellation8, Deposit4], [], []);

    [Fact]
    public void CardDay_GrossTurnoverIsTheSumOfTheTotals() => Assert.Equal(12.00m, CardDay().GrossTurnover);

    [Fact]
    public void CardDay_CashTurnoverIsTheSumOfTheCashParts() => Assert.Equal(5.00m, CardDay().CashTurnover);

    [Fact]
    public void CardDay_CardTurnoverIsTheSumOfTheCardPartsWithRefundsNegative() => Assert.Equal(7.00m, CardDay().CardTurnover);

    [Fact]
    public void CardDay_CardCountCountsSalesWithACardPartAndNotRefunds() => Assert.Equal(2, CardDay().CardCount);

    [Fact]
    public void CardDay_ExpectedBalanceNeverCountsCardParts() => Assert.Equal(35.00m, CardDay().ExpectedBalance);

    [Fact]
    public void CardDay_PaymentMethodsCountASplitSaleUnderBothMethods()
    {
        var methods = CardDay().PaymentMethods.Select(m => (m.Method, m.Count, m.Total)).ToArray();

        Assert.Equal(new (string, int, decimal)[] { ("cash", 1, 5.00m), ("card", 2, 7.00m) }, methods);
    }

    // Sales and cancellations gross (feature 014, issue #120): a cash sale of 4,00 €, a split sale of 12,00 € (5,00 € cash, 7,00 € card), the
    // card cancellation of 10,00 € (card part negative), a deposit of 20,00 € and a withdrawal of 12,50 €. Opening balance 10,00 €.
    private static DayFiguresResponse GrossDay() =>
        DayFigures.Compute(
            10.00m,
            [
                new FigureTransaction(9, TransactionKind.Sale, 4.00m, null),
                new FigureTransaction(10, TransactionKind.Sale, 5.00m, null, Total: 12.00m, CardAmount: 7.00m),
                new FigureTransaction(11, TransactionKind.Cancellation, 0m, null, Total: -10.00m, CardAmount: -10.00m),
                new FigureTransaction(12, TransactionKind.Deposit, 20.00m, null),
                new FigureTransaction(13, TransactionKind.Withdrawal, -12.50m, null),
            ],
            [],
            []);

    [Fact]
    public void GrossDay_SalesGrossIsTheSumOfTheSaleTotalsOfAllPaymentMethods() => Assert.Equal(16.00m, GrossDay().SalesGross);

    [Fact]
    public void GrossDay_CancellationsGrossIsTheNegativeCardCancellationTotal() => Assert.Equal(-10.00m, GrossDay().CancellationsGross);

    [Fact]
    public void GrossDay_SalesGrossPlusCancellationsGrossEqualsGrossTurnover()
    {
        var figures = GrossDay();

        Assert.Equal(figures.GrossTurnover, figures.SalesGross + figures.CancellationsGross);
    }

    [Fact]
    public void GrossDay_ExpectedBalanceIsTheOpeningBalancePlusTheGrossFiguresMinusTheCardTurnoverPlusDepositsAndWithdrawals()
    {
        var figures = GrossDay();

        Assert.Equal(
            figures.ExpectedBalance,
            figures.OpeningBalance + figures.SalesGross + figures.CancellationsGross - figures.CardTurnover + figures.Deposits + figures.Withdrawals);
        Assert.Equal(26.50m, figures.ExpectedBalance);
    }

    [Fact]
    public void CashOnlyDay_CashTurnoverEqualsTheGrossTurnoverAndCardFiguresAreZero()
    {
        var figures = Hand();

        Assert.Equal(6.70m, figures.CashTurnover);
        Assert.Equal(figures.GrossTurnover, figures.CashTurnover);
        Assert.Equal(0m, figures.CardTurnover);
        Assert.Equal(0, figures.CardCount);
    }

    [Fact]
    public void CashOnlyDay_PaymentMethodsAreCashOnly()
    {
        var methods = Hand().PaymentMethods.Select(m => (m.Method, m.Count, m.Total)).ToArray();

        Assert.Equal(new (string, int, decimal)[] { ("cash", 2, 6.70m), ("card", 0, 0m) }, methods);
    }

    // ---- amounts on a Verrechnungskonto (feature 017, T064, research R6)

    // Sale 14: 12,00 € at 20 % and 5,00 € on a Verrechnungskonto, cash. Sale 15: 10,00 € at 20 % and 8,00 € on a Verrechnungskonto, split
    // into 6,00 € cash and 12,00 € card. Cancellation 16 of sale 14. Opening balance 10,00 €.
    private static readonly FigureTransaction ClearingSale14 = new(14, TransactionKind.Sale, 17.00m, null, Total: 17.00m);
    private static readonly FigureTransaction ClearingSplit15 = new(15, TransactionKind.Sale, 6.00m, null, Total: 18.00m, CardAmount: 12.00m);
    private static readonly FigureTransaction ClearingCancellation16 = new(16, TransactionKind.Cancellation, -17.00m, null, Total: -17.00m);

    private static FigureLine Taxed(TransactionKind kind, decimal count, decimal total) => new(kind, count, total, 0m);

    private static FigureLine Verrechnung(TransactionKind kind, decimal count, decimal total) => new(kind, count, total, 0m, IsClearing: true);

    private static readonly FigureLine[] Sale14Lines = [Taxed(TransactionKind.Sale, 1m, 12.00m), Verrechnung(TransactionKind.Sale, 1m, 5.00m)];
    private static readonly FigureLine[] Sale15Lines = [Taxed(TransactionKind.Sale, 1m, 10.00m), Verrechnung(TransactionKind.Sale, 1m, 8.00m)];
    private static readonly FigureLine[] Cancellation16Lines =
        [Taxed(TransactionKind.Cancellation, -1m, -12.00m), Verrechnung(TransactionKind.Cancellation, -1m, -5.00m)];

    private static DayFiguresResponse ClearingDay() =>
        DayFigures.Compute(
            10.00m,
            [ClearingSale14, ClearingSplit15, ClearingCancellation16],
            [.. Sale14Lines, .. Sale15Lines, .. Cancellation16Lines],
            [new(20m, 12.00m, 10.00m, 2.00m), new(20m, 10.00m, 8.33m, 1.67m), new(20m, -12.00m, -10.00m, -2.00m)]);

    [Fact]
    public void Clearing_IsNullOnADayWithoutSuchLines() => Assert.Null(Hand().ClearingTotal);

    [Fact]
    public void Clearing_IsNoTurnover_InTotalOrPerTaxRate()
    {
        var figures = DayFigures.Compute(10.00m, [ClearingSale14], Sale14Lines, [new(20m, 12.00m, 10.00m, 2.00m)]);

        Assert.Equal(5.00m, figures.ClearingTotal);
        Assert.Equal(12.00m, figures.GrossTurnover);
        Assert.Equal(12.00m, figures.SalesGross);
        Assert.Equal(12.00m, Assert.Single(figures.TaxTotals).Gross);
        Assert.Equal(17.00m, figures.CashTurnover);
        Assert.Equal(27.00m, figures.ExpectedBalance);
    }

    [Fact]
    public void Clearing_WithSplitPaymentAndCancellation_TurnoverPlusClearingIsThePayments()
    {
        var figures = ClearingDay();

        Assert.Equal(8.00m, figures.ClearingTotal);
        Assert.Equal(10.00m, figures.GrossTurnover);
        Assert.Equal(22.00m, figures.SalesGross);
        Assert.Equal(-12.00m, figures.CancellationsGross);
        Assert.Equal(figures.GrossTurnover, figures.SalesGross + figures.CancellationsGross);
        Assert.Equal(figures.CashTurnover + figures.CardTurnover, figures.GrossTurnover + figures.ClearingTotal);
        Assert.Equal((6.00m, 12.00m), (figures.CashTurnover, figures.CardTurnover));
    }

    [Fact]
    public void Clearing_LeavesTheCashBalanceAndTheCancellationFiguresAsTheyWere()
    {
        var figures = ClearingDay();

        Assert.Equal(16.00m, figures.ExpectedBalance);
        Assert.Equal(-17.00m, figures.CancellationsTotal);
    }

    [Fact]
    public void Clearing_IsZeroWhenASaleIsCancelled_NotNull()
    {
        var figures = DayFigures.Compute(0m, [ClearingSale14, ClearingCancellation16], [.. Sale14Lines, .. Cancellation16Lines], []);

        Assert.Equal(0m, figures.ClearingTotal);
        Assert.NotNull(figures.ClearingTotal);
    }

    [Fact]
    public void Clearing_IsNegativeForAReturn_WhichStillCountsAsAReturn()
    {
        var figures = DayFigures.Compute(
            10.00m,
            [new FigureTransaction(17, TransactionKind.Sale, -4.00m, null, Total: -4.00m)],
            [Verrechnung(TransactionKind.Sale, -1m, -4.00m)],
            []);

        Assert.Equal(-4.00m, figures.ClearingTotal);
        Assert.Equal(0m, figures.GrossTurnover);
        Assert.Equal(-4.00m, figures.ReturnsTotal);
        Assert.Equal(6.00m, figures.ExpectedBalance);
    }
}
