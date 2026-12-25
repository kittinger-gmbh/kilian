using System.Globalization;

namespace Kilian.LabelConnector;

/// <summary>A job in the print queue as <c>EnumJobs</c> level 1 lists it (winspool.h <c>JOB_INFO_1</c>).</summary>
/// <param name="Id">Spooler job id (<c>JobId</c>).</param>
/// <param name="Document">Document name (<c>pDocument</c>), for KILIAN's jobs <c>KILIAN &lt;jobId&gt; &lt;labelCount&gt;</c> or, for receipts, <c>KILIAN &lt;jobId&gt; B &lt;Belegnummer&gt; &lt;Kassa&gt;</c>.</param>
/// <param name="User">Submitting user (<c>pUserName</c>).</param>
/// <param name="Submitted">Submission time (<c>Submitted</c>, UTC).</param>
/// <param name="Status">Job status flags (<c>Status</c>, <see cref="SpoolerJobStatus"/>).</param>
public sealed record SpoolerJob(int Id, string Document, string User, DateTimeOffset Submitted, uint Status);

/// <summary>The <c>JOB_STATUS_*</c> bits of <c>JOB_INFO_1.Status</c> that the connector reads (winspool.h).</summary>
public static class SpoolerJobStatus
{
    public const uint Paused = 0x00000001;
    public const uint Error = 0x00000002;
    public const uint Spooling = 0x00000008;
    public const uint Printing = 0x00000010;
    public const uint Offline = 0x00000020;
    public const uint PaperOut = 0x00000040;
    public const uint BlockedDevQ = 0x00000200;
    public const uint UserIntervention = 0x00000400;

    private const uint ErrorBits = Error | Offline | PaperOut | BlockedDevQ | UserIntervention;

    /// <summary>The queue state of KILIAN's contract: <c>error</c> beats <c>printing</c>, everything else is <c>waiting</c>.</summary>
    public static string QueueState(uint status) =>
        (status & ErrorBits) != 0 ? "error" : (status & Printing) != 0 ? "printing" : "waiting";
}

/// <summary>Which spooler jobs are KILIAN's, and what the queue part of a state report and a <c>clearQueue</c> make of them (contracts/connector.md).</summary>
public static class KilianJobs
{
    /// <summary>Every document the connector hands to the spooler starts with this.</summary>
    public const string DocumentPrefix = "KILIAN ";

    /// <summary>The most queue entries a report carries (contract <c>ConnectorStateReport.queue</c>); the rest is counted.</summary>
    public const int MaxReported = 50;

    /// <summary>The account the connector runs as, which owns its spooler documents.</summary>
    public static string ServiceAccount() => Environment.UserName;

    /// <summary>A job of this connector: the document starts with <c>KILIAN </c> and the spooler user is the service account (domain ignored, case ignored).</summary>
    public static bool IsKilianJob(SpoolerJob job, string serviceAccount) =>
        job.Document.StartsWith(DocumentPrefix, StringComparison.Ordinal)
        && string.Equals(WithoutDomain(job.User), WithoutDomain(serviceAccount), StringComparison.OrdinalIgnoreCase);

    /// <summary>The label count of <c>KILIAN &lt;jobId&gt; &lt;labelCount&gt;</c>; <c>0</c> when the name has no parsable positive count.</summary>
    public static int LabelCount(string document)
    {
        var parts = document.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            && count > 0
                ? count
                : 0;
    }

    /// <summary>
    /// The queue text of a receipt document <c>KILIAN &lt;jobId&gt; B &lt;Belegnummer&gt; &lt;Kassa&gt;</c>: <c>Beleg &lt;Belegnummer&gt; – &lt;Kassa&gt;</c>
    /// (the Kassa name may contain spaces). <c>null</c> when the name is not a receipt document.
    /// </summary>
    public static string? Receipt(string document)
    {
        var parts = document.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 4 && parts[0] == "KILIAN" && parts[2] == "T")
        {
            // The day report <c>KILIAN &lt;jobId&gt; T &lt;yyyy-MM-dd&gt; &lt;Kassa&gt;</c>: "Tagesbericht dd.MM.yyyy – Kassa".
            var day = DateOnly.TryParseExact(parts[3], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                : parts[3];
            return parts.Length == 4 ? $"Tagesbericht {day}" : $"Tagesbericht {day} – {string.Join(' ', parts[4..])}";
        }

        if (parts.Length < 4 || parts[0] != "KILIAN" || parts[2] != "B")
        {
            return null;
        }

        return parts.Length == 4 ? $"Beleg {parts[3]}" : $"Beleg {parts[3]} – {string.Join(' ', parts[4..])}";
    }

    /// <summary>KILIAN's jobs of the queue, oldest first (then by spooler id).</summary>
    public static IReadOnlyList<SpoolerJob> Select(IEnumerable<SpoolerJob> jobs, string serviceAccount) =>
        jobs.Where(job => IsKilianJob(job, serviceAccount)).OrderBy(job => job.Submitted).ThenBy(job => job.Id).ToList();

    /// <summary>
    /// The queue part of a report: at most <see cref="MaxReported"/> entries, oldest first, and the number of the others. A label entry's
    /// count is at least 1 (the contract's minimum) even when the document name has none; a receipt entry has <c>receipt</c> and no count.
    /// </summary>
    public static (IReadOnlyList<QueueEntry> Queue, int More) Report(IEnumerable<SpoolerJob> jobs, string serviceAccount)
    {
        var mine = Select(jobs, serviceAccount);
        var entries = mine
            .Take(MaxReported)
            .Select(job => Receipt(job.Document) is { } receipt
                ? new QueueEntry(job.Submitted.ToUniversalTime(), null, SpoolerJobStatus.QueueState(job.Status), receipt)
                : new QueueEntry(job.Submitted.ToUniversalTime(), Math.Max(1, LabelCount(job.Document)), SpoolerJobStatus.QueueState(job.Status)))
            .ToList();
        return (entries, mine.Count - entries.Count);
    }

    private static string WithoutDomain(string user)
    {
        var slash = user.LastIndexOf('\\');
        return (slash >= 0 ? user[(slash + 1)..] : user).Trim();
    }
}
