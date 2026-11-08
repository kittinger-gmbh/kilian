using Kilian.Api.Hosting;
using Microsoft.Extensions.Options;

namespace Kilian.Api.UnitTests.Inventory;

/// <summary>The shop clock (research R2): the Stichtag cutoff in <c>Shop:TimeZone</c>, as UTC, across the DST switches.</summary>
public sealed class ShopClockTests
{
    private static ShopClock Vienna() => new(Options.Create(new ShopOptions { TimeZone = "Europe/Vienna" }));

    private static DateTimeOffset Utc(int year, int month, int day, int hour, int minute, int second = 0) =>
        new(year, month, day, hour, minute, second, TimeSpan.Zero);

    [Fact]
    public void DefaultTimeZone_IsEuropeVienna()
    {
        Assert.Equal("Europe/Vienna", new ShopOptions().TimeZone);
        Assert.Equal("Shop", ShopOptions.SectionName);
    }

    [Fact]
    public void CutoffOfTheYearEnd_IsMidnightOfTheNewYearInViennaWinterTime()
    {
        var clock = Vienna();

        Assert.Equal(Utc(2026, 12, 31, 23, 0), clock.CutoffFor(new DateOnly(2026, 12, 31)));
    }

    [Fact]
    public void CutoffInSummer_UsesCentralEuropeanSummerTime()
    {
        var clock = Vienna();

        Assert.Equal(Utc(2026, 6, 30, 22, 0), clock.CutoffFor(new DateOnly(2026, 6, 30)));
    }

    [Fact]
    public void CutoffOnTheLastSundayOfMarch_TheSwitchDay_IsCorrectOnBothSides()
    {
        // 2026-03-29 is the last Sunday of March: 02:00 CET becomes 03:00 CEST.
        var clock = Vienna();

        Assert.Equal(Utc(2026, 3, 28, 23, 0), clock.CutoffFor(new DateOnly(2026, 3, 28)));
        Assert.Equal(Utc(2026, 3, 29, 22, 0), clock.CutoffFor(new DateOnly(2026, 3, 29)));
    }

    [Fact]
    public void CutoffOnTheLastSundayOfOctober_TheSwitchDay_IsCorrectOnBothSides()
    {
        // 2026-10-25 is the last Sunday of October: 03:00 CEST becomes 02:00 CET.
        var clock = Vienna();

        Assert.Equal(Utc(2026, 10, 24, 22, 0), clock.CutoffFor(new DateOnly(2026, 10, 24)));
        Assert.Equal(Utc(2026, 10, 25, 23, 0), clock.CutoffFor(new DateOnly(2026, 10, 25)));
    }

    [Fact]
    public void Stichzeitpunkt_IsOneTickBeforeTheCutoff()
    {
        var clock = Vienna();
        var date = new DateOnly(2026, 12, 31);

        Assert.Equal(clock.CutoffFor(date) - TimeSpan.FromTicks(1), clock.StichzeitpunktFor(date));
        Assert.Equal(Utc(2026, 12, 31, 22, 59, 59).AddTicks(9_999_999), clock.StichzeitpunktFor(date));
    }

    [Fact]
    public void HasPassed_IsTrueFromTheCutoffOnly()
    {
        var clock = Vienna();
        var date = new DateOnly(2026, 12, 31);
        var cutoff = clock.CutoffFor(date);

        Assert.False(clock.HasPassed(date, cutoff - TimeSpan.FromTicks(1)));
        Assert.True(clock.HasPassed(date, cutoff));
        Assert.True(clock.HasPassed(date, cutoff.AddHours(1)));
    }

    [Fact]
    public void HasPassed_ComparesInstantsAcrossOffsets()
    {
        var clock = Vienna();
        var date = new DateOnly(2026, 12, 31);

        // 2027-01-01 00:30 in Vienna is 2026-12-31 23:30 UTC: passed. 2026-12-31 22:30 UTC is 23:30 in Vienna: still open.
        Assert.True(clock.HasPassed(date, new DateTimeOffset(2027, 1, 1, 0, 30, 0, TimeSpan.FromHours(1))));
        Assert.False(clock.HasPassed(date, Utc(2026, 12, 31, 22, 30)));
    }

    [Fact]
    public void ClosableFrom_IsTheDayAfterTheStichtag()
    {
        var clock = Vienna();

        Assert.Equal(new DateOnly(2027, 1, 1), clock.ClosableFrom(new DateOnly(2026, 12, 31)));
        Assert.Equal(new DateOnly(2026, 7, 1), clock.ClosableFrom(new DateOnly(2026, 6, 30)));
    }

    [Fact]
    public void UnknownTimeZone_FailsAtStartWithAClearMessage()
    {
        var exception = Assert.ThrowsAny<Exception>(() => new ShopClock(Options.Create(new ShopOptions { TimeZone = "Mars/Olympus" })));

        Assert.IsType<InvalidOperationException>(exception);
        Assert.Contains("Shop:TimeZone", exception.Message);
        Assert.Contains("Mars/Olympus", exception.Message);
    }
}
