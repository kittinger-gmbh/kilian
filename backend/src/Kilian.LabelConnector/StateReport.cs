using System.Text.Json.Serialization;

namespace Kilian.LabelConnector;

/// <summary>The status a connector reports (contract <c>ConnectorStateReport.status</c>); serialized camel-case.</summary>
public enum ReportedStatus
{
    Ready,
    Paused,
    NoLabels,
    Error,
    SwitchedOff,
}

/// <summary>
/// One KILIAN job in the local queue (contract <c>ConnectorQueueEntry</c>). Filled by the queue part of the reporter. Exactly one of
/// <paramref name="LabelCount"/> (labels) and <paramref name="Receipt"/> (<c>Beleg &lt;Belegnummer&gt; – &lt;Kassa&gt;</c>) is set.
/// </summary>
public sealed record QueueEntry(DateTimeOffset HandedOverAt, int? LabelCount, string State, string? Receipt = null);

/// <summary>
/// The body of <c>PUT /api/printer-connector/state</c>. Equality compares the queue entry by entry, so the reporter sends only on change.
/// </summary>
public sealed record StateReport(ReportedStatus Status, string? Message, IReadOnlyList<QueueEntry> Queue, int QueueMore)
{
    /// <summary>A report without queue.</summary>
    public static StateReport Of(ReportedStatus status, string? message = null) => new(status, message, [], 0);

    public bool Equals(StateReport? other) =>
        other is not null
        && Status == other.Status
        && Message == other.Message
        && QueueMore == other.QueueMore
        && Queue.SequenceEqual(other.Queue);

    public override int GetHashCode() => HashCode.Combine(Status, Message, QueueMore, Queue.Count);
}

/// <summary>KILIAN's state endpoint as the reporter uses it. <see cref="KilianClient"/> implements it.</summary>
public interface IKilianStateClient
{
    /// <summary>Sends the report. Throws <see cref="HttpRequestException"/> on any failure; <c>StatusCode</c> is null on a network error.</summary>
    Task PutStateAsync(StateReport report, CancellationToken cancellationToken);
}

/// <summary>What the doorbell listener and the worker tell the reporter.</summary>
public interface IStateReporter
{
    /// <summary>After every (re)connect: the next tick sends the report even when it equals the last accepted one.</summary>
    void OnConnected();

    /// <summary>After a command (clear queue): the next tick sends the report even when it equals the last accepted one.</summary>
    void RequestReport();
}

/// <summary>The spooler status mapping of contracts/connector.md, "State reporting"; the first match wins.</summary>
public static class PrinterStateMapper
{
    private const PrinterStatusFlags SwitchedOffFlags = PrinterStatusFlags.Offline | PrinterStatusFlags.NotAvailable | PrinterStatusFlags.ServerUnknown;
    private const PrinterStatusFlags NoLabelsFlags = PrinterStatusFlags.PaperOut | PrinterStatusFlags.PaperProblem;
    private const PrinterStatusFlags ErrorFlags = PrinterStatusFlags.Error | PrinterStatusFlags.PaperJam | PrinterStatusFlags.DoorOpen | PrinterStatusFlags.UserIntervention;

    /// <summary>The report for the spooler's status flags and attributes (<see cref="PrinterAttributes.WorkOffline"/> counts as switched off).</summary>
    public static StateReport Map(PrinterStatusFlags status, uint attributes)
    {
        if ((status & SwitchedOffFlags) != 0 || (attributes & PrinterAttributes.WorkOffline) != 0)
        {
            return StateReport.Of(ReportedStatus.SwitchedOff);
        }

        if ((status & PrinterStatusFlags.Paused) != 0)
        {
            return StateReport.Of(ReportedStatus.Paused);
        }

        if ((status & NoLabelsFlags) != 0)
        {
            return StateReport.Of(ReportedStatus.NoLabels);
        }

        if ((status & ErrorFlags) != 0)
        {
            return StateReport.Of(ReportedStatus.Error, ErrorMessage(status));
        }

        return StateReport.Of(ReportedStatus.Ready);
    }

    /// <summary>The flag names in German, joined with a comma (at most 200 characters, KILIAN's limit).</summary>
    private static string ErrorMessage(PrinterStatusFlags status)
    {
        var names = new List<string>();
        if ((status & PrinterStatusFlags.PaperJam) != 0)
        {
            names.Add("Papierstau");
        }

        if ((status & PrinterStatusFlags.DoorOpen) != 0)
        {
            names.Add("Tür offen");
        }

        if ((status & PrinterStatusFlags.UserIntervention) != 0)
        {
            names.Add("Eingriff am Drucker nötig");
        }

        if ((status & PrinterStatusFlags.Error) != 0 || names.Count == 0)
        {
            names.Add("Druckerfehler");
        }

        return string.Join(", ", names);
    }
}
