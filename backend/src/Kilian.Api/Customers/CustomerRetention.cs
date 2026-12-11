namespace Kilian.Api.Customers;

/// <summary>
/// The retention rule of a customer (feature 015, FR-046a; research: Vienna calendar years). A customer without a sale for three years
/// is anonymised or deleted on the day the period ends. Feature 015 US5 (the sweep, T101) extends this file.
/// </summary>
public static class CustomerRetention
{
    /// <summary>The time zone of the calendar years (Vienna, Europe/Vienna; daylight saving applies).</summary>
    public const string TimeZoneId = "Europe/Vienna";

    /// <summary>The retention period in calendar years after the last sale (or the creation without a sale).</summary>
    public const int Years = 3;

    /// <summary>
    /// The due date (<c>Aufbewahrungsfrist bis</c>): the Vienna calendar date of <c>coalesce(LastSaleAt, CreatedAt)</c> plus three
    /// calendar years.
    /// </summary>
    public static DateOnly DueOn(DateTimeOffset? lastSaleAt, DateTimeOffset createdAt)
    {
        var basis = lastSaleAt ?? createdAt;
        var local = TimeZoneInfo.ConvertTime(basis, TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId));
        return DateOnly.FromDateTime(local.DateTime).AddYears(Years);
    }
}
