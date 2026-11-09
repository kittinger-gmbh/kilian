namespace Kilian.Import.Mapping;

/// <summary>
/// Converts the old <c>datetime</c> values, which are Austrian local time, to UTC (research R12).
/// </summary>
public static class LegacyTime
{
    private const string ZoneId = "Europe/Vienna";

    private static readonly TimeZoneInfo Vienna = TimeZoneInfo.FindSystemTimeZoneById(ZoneId);

    /// <summary>
    /// Converts a local time of the old system to UTC. An ambiguous time (repeated when summer time ends) takes the standard-time offset;
    /// an invalid time (skipped when summer time begins) is moved forward by one hour.
    /// </summary>
    /// <param name="legacyLocal">The value as read from the old database; its kind is ignored.</param>
    /// <returns>The instant in UTC.</returns>
    public static DateTimeOffset ToUtc(DateTime legacyLocal)
    {
        var local = DateTime.SpecifyKind(legacyLocal, DateTimeKind.Unspecified);
        if (Vienna.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        var offset = Vienna.IsAmbiguousTime(local)
            ? Vienna.GetAmbiguousTimeOffsets(local).Min()
            : Vienna.GetUtcOffset(local);

        return new DateTimeOffset(DateTime.SpecifyKind(local - offset, DateTimeKind.Utc));
    }
}
