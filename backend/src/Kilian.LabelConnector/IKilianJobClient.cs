namespace Kilian.LabelConnector;

/// <summary>KILIAN's connector API as the job worker uses it. <see cref="KilianClient"/> implements it.</summary>
public interface IKilianJobClient
{
    /// <summary>
    /// Takes the job (Pending to Fetched) and returns its document. Returns null on 410: already handled, expired or unknown,
    /// so nothing is printed. Throws <see cref="HttpRequestException"/> for any other failure; <c>StatusCode</c> is null on a
    /// network error.
    /// </summary>
    Task<LabelJobDocument?> FetchJobAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>Reports the outcome. Throws <see cref="HttpRequestException"/>; a 409 has status <c>Conflict</c>.</summary>
    Task PostResultAsync(Guid jobId, JobOutcome outcome, JobFailureReason? reason, CancellationToken cancellationToken);

    /// <summary>
    /// Reports the outcome of a command (<c>POST /api/printer-connector/commands/{id}/result</c>). Throws <see cref="HttpRequestException"/>;
    /// a 409 (the command is no longer pending: expired or already reported) has status <c>Conflict</c>.
    /// </summary>
    Task PostCommandResultAsync(Guid commandId, CommandResult result, CancellationToken cancellationToken);
}
