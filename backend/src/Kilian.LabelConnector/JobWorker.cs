using Microsoft.Extensions.Logging;

namespace Kilian.LabelConnector;

/// <summary>Receives job ids from the doorbell. Implemented by <see cref="JobWorker"/>.</summary>
public interface IJobDoorbell
{
    /// <summary>Queues a job id. Never blocks; duplicates are skipped by the worker.</summary>
    void Ring(Guid jobId);
}

/// <summary>
/// The single consumer that processes jobs one after another, in arrival order (contracts/connector.md, "Job processing").
/// Steps: de-duplicate the last 100 ids; check the queue status; fetch; check the format; print; report, retrying a network
/// error once after 2 s. STUB: the body is T047.
/// </summary>
public sealed class JobWorker : IJobDoorbell
{
    /// <summary>Number of recent job ids that are never processed twice.</summary>
    public const int DeduplicationWindow = 100;

    /// <summary>Delay before the single retry of a result post that failed on the network.</summary>
    public static readonly TimeSpan ResultRetryDelay = TimeSpan.FromSeconds(2);

    public JobWorker(
        IKilianJobClient client,
        IRawPrinter printer,
        PrinterProfile profile,
        TimeProvider time,
        ILogger<JobWorker> logger) =>
        throw new NotImplementedException("T047: JobWorker is not implemented yet.");

    public void Ring(Guid jobId) => throw new NotImplementedException("T047: JobWorker is not implemented yet.");

    /// <summary>Consumes the queue until <paramref name="cancellationToken"/> is cancelled.</summary>
    public Task RunAsync(CancellationToken cancellationToken) =>
        throw new NotImplementedException("T047: JobWorker is not implemented yet.");
}
