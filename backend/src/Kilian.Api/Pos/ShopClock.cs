namespace Kilian.Api.Pos;

/// <summary>
/// The shop's calendar: business days are calendar dates in the shop time zone (Europe/Vienna, research R5), whatever the time zone of
/// the device or the server.
/// </summary>
public static class ShopClock
{
    private const string IanaZone = "Europe/Vienna";
    private const string WindowsZone = "W. Europe Standard Time";

    private static readonly Lazy<TimeZoneInfo> Zone = new(FindZone);

    /// <summary>The shop's local calendar date at <paramref name="instant"/>.</summary>
    public static DateOnly Today(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone.Value).DateTime);

    private static TimeZoneInfo FindZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(IanaZone);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById(WindowsZone);
        }
    }
}
