using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Customers;

/// <summary>
/// The retention rule of a customer (feature 015, FR-046a; research: Vienna calendar years). A customer without a sale for three years
/// is anonymised or deleted on the day the period ends. The due-date rule lives here once: the daily sweep (<see cref="SweepAsync"/>) and
/// the Admin list (<c>GET /api/customers/retention-due</c>) both select with <see cref="DueOnOrBefore"/>.
/// </summary>
public static class CustomerRetention
{
    /// <summary>The time zone of the calendar years (Vienna, Europe/Vienna; daylight saving applies).</summary>
    public const string TimeZoneId = "Europe/Vienna";

    /// <summary>The retention period in calendar years after the last sale (or the creation without a sale).</summary>
    public const int Years = 3;

    /// <summary>The days ahead within which a due customer is listed for Admins (FR-046b).</summary>
    public const int WindowDays = 30;

    private static TimeZoneInfo Zone => TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);

    /// <summary>True when the due date falls on or before <paramref name="today"/> plus <see cref="WindowDays"/>; overdue customers are included.</summary>
    public static bool IsInWindow(DateOnly dueOn, DateOnly today) => dueOn <= today.AddDays(WindowDays);

    /// <summary>
    /// The due date (<c>Aufbewahrungsfrist bis</c>): the Vienna calendar date of <c>coalesce(LastSaleAt, CreatedAt)</c> plus three
    /// calendar years.
    /// </summary>
    public static DateOnly DueOn(DateTimeOffset? lastSaleAt, DateTimeOffset createdAt)
    {
        var basis = lastSaleAt ?? createdAt;
        var local = TimeZoneInfo.ConvertTime(basis, Zone);
        return DateOnly.FromDateTime(local.DateTime).AddYears(Years);
    }

    /// <summary>The Vienna calendar date of an instant.</summary>
    public static DateOnly ViennaDate(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone).DateTime);

    /// <summary>
    /// Customers that are not anonymised and whose due date (<see cref="DueOn"/>) is on or before <paramref name="date"/>. Expressed as an
    /// instant comparison so SQL can filter: the basis must lie before the Vienna midnight that ends the last basis date still due.
    /// </summary>
    public static IQueryable<Customer> DueOnOrBefore(IQueryable<Customer> customers, DateOnly date)
    {
        // The latest basis date whose due date is <= date (AddYears(3) maps 29 February to 28 February, so check the next day too).
        var lastBasisDate = date.AddYears(-Years);
        if (lastBasisDate.AddDays(1).AddYears(Years) <= date)
        {
            lastBasisDate = lastBasisDate.AddDays(1);
        }

        var nextMidnight = lastBasisDate.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var cutoff = new DateTimeOffset(nextMidnight, Zone.GetUtcOffset(nextMidnight));
        return customers.Where(c => c.Status != CustomerStatus.Anonymised && (c.LastSaleAt ?? c.CreatedAt) < cutoff);
    }

    /// <summary>
    /// The daily sweep (FR-046a): every customer whose due date is today or earlier is anonymised (with sales) or deleted (without), as
    /// <see cref="CustomerEraser.SystemActor"/>. One customer failing does not stop the others; it is counted in
    /// <see cref="RetentionSweepResult.Failed"/>. A customer that a concurrent sale or erase made ineligible is skipped. Idempotent: an
    /// anonymised customer is never selected again. Logs ids and counts only (FR-046).
    /// </summary>
    public static async Task<RetentionSweepResult> SweepAsync(KilianDbContext db, TimeProvider time, ILogger logger, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var due = await DueOnOrBefore(db.Customers.AsNoTracking(), ViennaDate(now))
            .OrderBy(c => c.Number)
            .Select(c => new { c.Id, HasSales = db.RegisterTransactions.Any(t => t.CustomerId == c.Id) })
            .ToListAsync(cancellationToken);

        int anonymised = 0, deleted = 0, failed = 0;
        foreach (var customer in due)
        {
            try
            {
                var result = customer.HasSales
                    ? await CustomerEraser.AnonymiseAsync(db, time, customer.Id, CustomerEraser.SystemActor, null, cancellationToken)
                    : await CustomerEraser.DeleteAsync(db, customer.Id, null, cancellationToken);
                if (result.Status == EraseStatus.Done)
                {
                    if (customer.HasSales)
                    {
                        anonymised++;
                    }
                    else
                    {
                        deleted++;
                    }
                }
                else
                {
                    logger.LogWarning("RetentionSkipped {CustomerId} {Status} {Code}", customer.Id, result.Status, result.Code);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failed++;
                db.ChangeTracker.Clear();
                logger.LogError("RetentionFailed {CustomerId} {ErrorType}", customer.Id, exception.GetType().Name);
            }
        }

        logger.LogInformation("Retention {Anonymised} {Deleted}", anonymised, deleted);
        return new RetentionSweepResult(anonymised, deleted, failed);
    }
}

/// <summary>The outcome of one <see cref="CustomerRetention.SweepAsync"/> run.</summary>
public sealed record RetentionSweepResult(int Anonymised, int Deleted, int Failed)
{
    /// <summary>True when at least one customer could not be processed; the job then exits with 1.</summary>
    public bool HasFailures => Failed > 0;
}
