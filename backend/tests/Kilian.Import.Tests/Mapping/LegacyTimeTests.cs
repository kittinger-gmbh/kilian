using Kilian.Import.Mapping;

namespace Kilian.Import.Tests.Mapping;

/// <summary>Old <c>datetime</c> values are Austrian local time (research R12).</summary>
public sealed class LegacyTimeTests
{
    [Fact]
    public void WinterTimeIsConvertedWithCetOffset()
    {
        var utc = LegacyTime.ToUtc(new DateTime(2016, 3, 2, 18, 35, 29, 307));

        Assert.Equal(new DateTimeOffset(2016, 3, 2, 17, 35, 29, 307, TimeSpan.Zero), utc);
        Assert.Equal(TimeSpan.Zero, utc.Offset);
    }

    [Fact]
    public void SummerTimeIsConvertedWithCestOffset()
    {
        var utc = LegacyTime.ToUtc(new DateTime(2020, 7, 1, 12, 0, 0));

        Assert.Equal(new DateTimeOffset(2020, 7, 1, 10, 0, 0, TimeSpan.Zero), utc);
    }

    [Fact]
    public void AmbiguousTimeTakesStandardTimeOffset()
    {
        // 02:30 happens twice on 2021-10-31 (CEST, then CET); the standard-time reading is taken.
        var utc = LegacyTime.ToUtc(new DateTime(2021, 10, 31, 2, 30, 0));

        Assert.Equal(new DateTimeOffset(2021, 10, 31, 1, 30, 0, TimeSpan.Zero), utc);
    }

    [Fact]
    public void InvalidTimeIsMovedForwardByOneHour()
    {
        // 02:30 does not exist on 2021-03-28 (the clock jumps to 03:00); it becomes 03:30 CEST.
        var utc = LegacyTime.ToUtc(new DateTime(2021, 3, 28, 2, 30, 0));

        Assert.Equal(new DateTimeOffset(2021, 3, 28, 1, 30, 0, TimeSpan.Zero), utc);
    }
}
