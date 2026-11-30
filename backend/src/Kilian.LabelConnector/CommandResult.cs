using System.Text.Json.Serialization;

namespace Kilian.LabelConnector;

/// <summary>
/// The body of <c>POST /api/printer-connector/commands/{id}/result</c> (contract <c>ConnectorCommandResult</c>): <c>done</c> with the counts of
/// what was removed, or <c>failed</c> (the queue could not be opened or a job could not be deleted).
/// </summary>
public sealed record CommandResult(
    CommandOutcome Outcome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RemovedJobs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RemovedLabels)
{
    /// <summary>The command ran: <paramref name="removedJobs"/> jobs with <paramref name="removedLabels"/> labels were deleted.</summary>
    public static CommandResult Done(int removedJobs, int removedLabels) => new(CommandOutcome.Done, removedJobs, removedLabels);

    /// <summary>The command could not be carried out.</summary>
    public static CommandResult Failed { get; } = new(CommandOutcome.Failed, null, null);
}

/// <summary>The outcome of a command; serialized camel-case (<c>done</c>, <c>failed</c>).</summary>
public enum CommandOutcome
{
    Done,
    Failed,
}
