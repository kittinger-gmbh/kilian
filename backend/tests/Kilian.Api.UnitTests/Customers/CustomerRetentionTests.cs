using Kilian.Api.Customers;

namespace Kilian.Api.UnitTests.Customers;

// Feature 015, US5 (T090, FR-046a, FR-046b, SC-008): the Aufbewahrungsfrist is three Vienna calendar years after the last linked sale, or
// after creation without a sale. The due-date tests pin the existing rule (CustomerRetention.DueOn, US4); the window tests need the
// Admin list window (CustomerRetention.IsInWindow, a stub until T101).
public sealed class CustomerRetentionTests
{
    private static DateTimeOffset Utc(int year, int month, int day, int hour = 12, int minute = 0) =>
        new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public void DueOn_WithoutSales_IsThreeYearsAfterCreation()
    {
        Assert.Equal(new DateOnly(2029, 5, 10), CustomerRetention.DueOn(null, Utc(2026, 5, 10)));
    }

    [Fact]
    public void DueOn_WithASale_IsThreeYearsAfterTheLastSale_NotTheCreation()
    {
        Assert.Equal(new DateOnly(2029, 6, 15), CustomerRetention.DueOn(Utc(2026, 6, 15), Utc(2020, 1, 1)));
    }

    [Fact]
    public void DueOn_UsesTheViennaCalendarDate_NotTheUtcDate()
    {
        // 2021-10-31 23:30 UTC is 2021-11-01 00:30 in Vienna (CET after the DST change): the period starts on 1 November.
        Assert.Equal(new DateOnly(2024, 11, 1), CustomerRetention.DueOn(null, Utc(2021, 10, 31, 23, 30)));
    }

    [Fact]
    public void DueOn_AcrossTheSpringDstChange_UsesTheViennaDate()
    {
        // 2024-03-30 23:30 UTC is 2024-03-31 00:30 in Vienna (CET; CEST starts at 01:00 UTC on 31 March): the period starts on 31 March.
        Assert.Equal(new DateOnly(2027, 3, 31), CustomerRetention.DueOn(Utc(2024, 3, 30, 23, 30), Utc(2020, 1, 1)));
    }

    [Fact]
    public void DueOn_OnTwentyNinthOfFebruary_FallsOnTheTwentyEighthOfFebruaryInANonLeapYear()
    {
        Assert.Equal(new DateOnly(2027, 2, 28), CustomerRetention.DueOn(null, Utc(2024, 2, 29)));
    }

    [Fact]
    public void IsInWindow_IncludesTheDueDateAndTheThirtiethDayAhead()
    {
        var today = new DateOnly(2026, 12, 11);

        Assert.True(CustomerRetention.IsInWindow(today, today));
        Assert.True(CustomerRetention.IsInWindow(today.AddDays(30), today));
    }

    [Fact]
    public void IsInWindow_ExcludesTheThirtyFirstDayAhead()
    {
        var today = new DateOnly(2026, 12, 11);

        Assert.False(CustomerRetention.IsInWindow(today.AddDays(31), today));
    }
}
