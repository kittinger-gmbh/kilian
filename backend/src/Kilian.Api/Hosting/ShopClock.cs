using Microsoft.Extensions.Options;

namespace Kilian.Api.Hosting;

/// <summary>Configuration <c>Shop:TimeZone</c>: the time zone of the shop, which defines the Stichtag cutoffs (research R2).</summary>
public sealed class ShopOptions
{
    public const string SectionName = "Shop";

    /// <summary>An IANA or Windows time zone id; resolved once at start.</summary>
    public string TimeZone { get; set; } = "Europe/Vienna";
}

/// <summary>
/// The shop's clock (research R2). The cutoff of a Stichtag is the first instant of the following day in the shop's time zone, as UTC;
/// the Stichzeitpunkt is one tick before it. Stored instants are UTC; only the cutoffs depend on the zone.
/// </summary>
public sealed class ShopClock
{
    private readonly TimeZoneInfo _timeZone;

    /// <exception cref="InvalidOperationException">The configured time zone is unknown; the application does not start.</exception>
    public ShopClock(IOptions<ShopOptions> options)
    {
        var id = options.Value.TimeZone;
        try
        {
            _timeZone = TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new InvalidOperationException(
                $"Configuration Shop:TimeZone '{id}' is not a time zone known to this system (for example Europe/Vienna).", exception);
        }
    }

    /// <summary>The cutoff of a Stichtag: midnight after <paramref name="date"/> in the shop's time zone, as UTC.</summary>
    public DateTimeOffset CutoffFor(DateOnly date)
    {
        var nextDay = date.AddDays(1);
        var local = new DateTime(nextDay.Year, nextDay.Month, nextDay.Day, 0, 0, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, _timeZone), TimeSpan.Zero);
    }

    /// <summary>The Stichzeitpunkt of a Stichtag: the last instant of the Stichtag, <see cref="CutoffFor"/> minus one tick.</summary>
    public DateTimeOffset StichzeitpunktFor(DateOnly date) => CutoffFor(date) - TimeSpan.FromTicks(1);

    /// <summary>Whether the Stichzeitpunkt of <paramref name="date"/> has passed at <paramref name="now"/> (<c>now ≥ cutoff</c>).</summary>
    public bool HasPassed(DateOnly date, DateTimeOffset now) => now >= CutoffFor(date);

    /// <summary>The instant in the shop's time zone, with that zone's offset (the API shows date-times of runs this way).</summary>
    public DateTimeOffset ToShopTime(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, _timeZone);

    /// <summary>The shop's local calendar date at <paramref name="instant"/> (the business day of the register, research R5 of 010).</summary>
    public DateOnly Today(DateTimeOffset instant) => DateOnly.FromDateTime(ToShopTime(instant).DateTime);

    /// <summary>The first day on which a run of <paramref name="date"/> may be closed: the day after the Stichtag.</summary>
    public DateOnly ClosableFrom(DateOnly date) => date.AddDays(1);
}
