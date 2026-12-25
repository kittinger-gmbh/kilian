using Kilian.Api.Fiscal;

namespace Kilian.Api.UnitTests.Fiscal;

/// <summary>The rule of the monthly and yearly receipts (feature 012, T096; research R7): which months are due, in order, from the last receipt, the start month and today (Vienna).</summary>
public sealed class PeriodReceiptRuleTests
{
    private static DateOnly D(int y, int m, int d = 1) => new(y, m, d);

    [Fact]
    public void NothingIsDue_WhenThePreviousMonthIsCovered()
    {
        Assert.Empty(PeriodReceiptRule.Due(D(2026, 10), D(2026, 3), D(2026, 11, 15), closingDay: false));
    }

    [Fact]
    public void TheFirstDayOfTheNextMonth_MakesTheMonthJustEndedDue()
    {
        Assert.Equal([D(2026, 11)], PeriodReceiptRule.Due(D(2026, 10), D(2026, 3), D(2026, 12, 1), closingDay: false));
    }

    [Fact]
    public void SeveralMissingMonths_AreListedOldestFirst()
    {
        Assert.Equal([D(2026, 8), D(2026, 9), D(2026, 10)], PeriodReceiptRule.Due(D(2026, 7), D(2026, 1), D(2026, 11, 3), closingDay: false));
    }

    [Fact]
    public void DecemberIsTheYearlyReceipt_AndTheListCrossesTheNewYear()
    {
        var due = PeriodReceiptRule.Due(D(2026, 10), D(2026, 1), D(2027, 2, 2), closingDay: false);

        Assert.Equal([D(2026, 11), D(2026, 12), D(2027, 1)], due);
        Assert.Equal([false, true, false], due.Select(PeriodReceiptRule.IsYearly).ToArray());
    }

    [Fact]
    public void AClosingOnTheLastCalendarDay_AddsTheCurrentMonth()
    {
        Assert.Equal([D(2026, 11)], PeriodReceiptRule.Due(D(2026, 10), D(2026, 3), D(2026, 11, 30), closingDay: true));
        Assert.Equal([D(2026, 12)], PeriodReceiptRule.Due(D(2026, 11), D(2026, 3), D(2026, 12, 31), closingDay: true));
    }

    [Fact]
    public void AClosingOnAnOrdinaryDay_AddsNothing()
    {
        Assert.Empty(PeriodReceiptRule.Due(D(2026, 10), D(2026, 3), D(2026, 11, 29), closingDay: true));
    }

    [Fact]
    public void ALastDayOfMonthThatIsNotAClosing_AddsNothingForTheCurrentMonth()
    {
        Assert.Empty(PeriodReceiptRule.Due(D(2026, 10), D(2026, 3), D(2026, 11, 30), closingDay: false));
    }

    [Fact]
    public void ACurrentMonthAlreadyRecorded_IsNotDueAgain_AfterAReopenedClosing()
    {
        Assert.Empty(PeriodReceiptRule.Due(D(2026, 11), D(2026, 3), D(2026, 11, 30), closingDay: true));
    }

    [Fact]
    public void LeapDayIsTheLastDayOfFebruary()
    {
        Assert.Equal([D(2028, 2)], PeriodReceiptRule.Due(D(2028, 1), D(2027, 5), D(2028, 2, 29), closingDay: true));
        Assert.Empty(PeriodReceiptRule.Due(D(2028, 1), D(2027, 5), D(2028, 2, 28), closingDay: true));
    }

    [Fact]
    public void WithoutALastReceipt_TheStartMonthIsTheFirstMonthDue()
    {
        Assert.Equal([D(2026, 11)], PeriodReceiptRule.Due(null, D(2026, 11, 17), D(2026, 12, 2), closingDay: false));
        Assert.Empty(PeriodReceiptRule.Due(null, D(2026, 11, 17), D(2026, 11, 20), closingDay: false));
        Assert.Equal([D(2026, 11)], PeriodReceiptRule.Due(null, D(2026, 11, 17), D(2026, 11, 30), closingDay: true));
    }

    [Fact]
    public void WithoutALastReceiptAndWithoutAStartReceipt_NothingIsDue()
    {
        Assert.Empty(PeriodReceiptRule.Due(null, null, D(2027, 6, 1), closingDay: true));
    }

    [Fact]
    public void ALastReceiptInTheFuture_IsNotDue()
    {
        Assert.Empty(PeriodReceiptRule.Due(D(2027, 1), D(2026, 3), D(2026, 12, 2), closingDay: false));
    }

    [Fact]
    public void APaymentStartedOn30NovemberAndSettledOn1December_DuesTheNovemberReceipt()
    {
        // The check at the settle runs with the date of the settle (Vienna).
        Assert.Empty(PeriodReceiptRule.Due(D(2026, 10), D(2026, 3), D(2026, 11, 30), closingDay: false));
        Assert.Equal([D(2026, 11)], PeriodReceiptRule.Due(D(2026, 10), D(2026, 3), D(2026, 12, 1), closingDay: false));
    }
}
