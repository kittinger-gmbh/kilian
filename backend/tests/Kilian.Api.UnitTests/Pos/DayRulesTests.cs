using Kilian.Api.Hosting;
using Kilian.Api.Pos;
using Microsoft.Extensions.Options;

namespace Kilian.Api.UnitTests.Pos;

/// <summary>Research R5 and data-model "State transitions". Written before <see cref="DayRules"/> is implemented (T014).</summary>
public sealed class DayRulesTests
{
    private static readonly DateOnly Today = new(2026, 11, 13);
    private static readonly DateOnly Yesterday = new(2026, 11, 12);

    [Fact]
    public void OpenDayFromAnEarlierDate_RefusesWithDayNotClosedNamingIt()
    {
        var decision = DayRules.Decide(new DayState(Yesterday, DayStatus.Open), Today);

        Assert.Equal(DayAction.Refuse, decision.Action);
        Assert.Equal(DayRefusal.DayNotClosed, decision.Refusal);
        Assert.Equal(Yesterday, decision.Date);
    }

    [Fact]
    public void TodaysDayClosed_RefusesWithDayClosed()
    {
        var decision = DayRules.Decide(new DayState(null, DayStatus.Closed), Today);

        Assert.Equal(DayAction.Refuse, decision.Action);
        Assert.Equal(DayRefusal.DayClosed, decision.Refusal);
        Assert.Equal(Today, decision.Date);
    }

    [Fact]
    public void NoDay_CreatesTodaysDay()
    {
        var decision = DayRules.Decide(new DayState(null, null), Today);

        Assert.Equal(DayAction.CreateDay, decision.Action);
        Assert.Null(decision.Refusal);
    }

    [Fact]
    public void TodaysOpenDay_IsReused()
    {
        var decision = DayRules.Decide(new DayState(Today, DayStatus.Open), Today);

        Assert.Equal(DayAction.UseDay, decision.Action);
        Assert.Null(decision.Refusal);
    }

    [Fact]
    public void OpenEarlierDay_AllowsTheClosingOfThatDay()
    {
        Assert.Equal(Yesterday, DayRules.ClosingDay(new DayState(Yesterday, DayStatus.Open)));
    }

    [Fact]
    public void NoOpenDay_HasNothingToClose()
    {
        Assert.Null(DayRules.ClosingDay(new DayState(null, DayStatus.Closed)));
    }

    private static readonly ShopClock Clock = new(Options.Create(new ShopOptions()));

    [Fact]
    public void TheDateComesFromTheGivenInstant_NotFromTheDeviceClock()
    {
        // 23:59:58 in Vienna on 13 November (UTC+1) is still the 13th; one second later it is the 14th.
        var lateEvening = new DateTimeOffset(2026, 11, 13, 23, 59, 58, TimeSpan.FromHours(1));
        var justAfterMidnight = new DateTimeOffset(2026, 11, 14, 0, 0, 1, TimeSpan.FromHours(1));
        var yesterdayOpen = new DayState(Today, DayStatus.Open);

        Assert.Equal(DayAction.UseDay, DayRules.Decide(yesterdayOpen, lateEvening, Clock).Action);

        var decision = DayRules.Decide(yesterdayOpen, justAfterMidnight, Clock);
        Assert.Equal(DayAction.Refuse, decision.Action);
        Assert.Equal(DayRefusal.DayNotClosed, decision.Refusal);
        Assert.Equal(Today, decision.Date);
    }

    [Fact]
    public void TheShopCalendarUsesViennaTime_NotUtc()
    {
        // 23:30 UTC on 13 November is 00:30 on 14 November in Vienna.
        var instant = new DateTimeOffset(2026, 11, 13, 23, 30, 0, TimeSpan.Zero);

        Assert.Equal(new DateOnly(2026, 11, 14), Clock.Today(instant));
    }
}
