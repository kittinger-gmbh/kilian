namespace Kilian.Api.Fiscal;

/// <summary>
/// Which monthly and yearly receipts are due (feature 012, research R7; the pure rule, tested without a database). A month is identified by its first day. The receipts are
/// created in calendar order; the receipt of a December is the yearly receipt.
/// </summary>
internal static class PeriodReceiptRule
{
    /// <summary>
    /// The months for which a receipt is due, oldest first.
    /// </summary>
    /// <param name="lastRecorded">First day of the month of the last monthly or yearly receipt (<c>LastPeriodReceiptMonth</c>), or <c>null</c> when there is none yet.</param>
    /// <param name="startMonth">First day of the month of the start receipt (Vienna), or <c>null</c> when the register has none. Without a last receipt the start month is the first month due.</param>
    /// <param name="today">The shop's calendar date now.</param>
    /// <param name="closingDay">Whether the day is being closed: on the last calendar day of a month the closing also covers the current month.</param>
    public static IReadOnlyList<DateOnly> Due(DateOnly? lastRecorded, DateOnly? startMonth, DateOnly today, bool closingDay)
    {
        DateOnly covered;
        if (lastRecorded is { } last)
        {
            covered = FirstOfMonth(last);
        }
        else if (startMonth is { } start)
        {
            covered = FirstOfMonth(start).AddMonths(-1);
        }
        else
        {
            return [];
        }

        var thisMonth = FirstOfMonth(today);
        var through = closingDay && IsLastDayOfMonth(today) ? thisMonth : thisMonth.AddMonths(-1);
        var due = new List<DateOnly>();
        for (var month = covered.AddMonths(1); month <= through; month = month.AddMonths(1))
        {
            due.Add(month);
        }

        return due;
    }

    /// <summary>December's receipt is the yearly receipt.</summary>
    public static bool IsYearly(DateOnly month) => month.Month == 12;

    public static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);

    public static bool IsLastDayOfMonth(DateOnly date) => date.Day == DateTime.DaysInMonth(date.Year, date.Month);
}
