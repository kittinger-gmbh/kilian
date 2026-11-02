using System.Threading.Channels;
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
/// error once after 2 s. Nothing in a step may stop the loop: every failure is logged and the next job is taken.
/// </summary>
public sealed class JobWorker : IJobDoorbell
{
    /// <summary>Number of recent job ids that are never processed twice.</summary>
    public const int DeduplicationWindow = 100;

    /// <summary>Delay before the single retry of a result post that failed on the network.</summary>
    public static readonly TimeSpan ResultRetryDelay = TimeSpan.FromSeconds(2);

    private readonly IKilianJobClient _client;
    private readonly IRawPrinter _printer;
    private readonly Lw450Encoder _encoder;
    private readonly TimeProvider _time;
    private readonly ILogger<JobWorker> _logger;
    private readonly Channel<Guid> _queue = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });
    private readonly HashSet<Guid> _seen = [];
    private readonly Queue<Guid> _seenOrder = new();

    public JobWorker(
        IKilianJobClient client,
        IRawPrinter printer,
        PrinterProfile profile,
        TimeProvider time,
        ILogger<JobWorker> logger)
    {
        _client = client;
        _printer = printer;
        _encoder = new Lw450Encoder(profile);
        _time = time;
        _logger = logger;
    }

    public void Ring(Guid jobId) => _queue.Writer.TryWrite(jobId);

    /// <summary>Consumes the queue until <paramref name="cancellationToken"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var jobId in _queue.Reader.ReadAllAsync(cancellationToken))
            {
                if (!Remember(jobId))
                {
                    _logger.LogInformation("Job {JobId} skipped: already handled.", jobId);
                    continue;
                }

                try
                {
                    await HandleAsync(jobId, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogError(exception, "Job {JobId} failed unexpectedly; nothing is reported.", jobId);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopping.
        }
    }

    /// <summary>Adds the id to the window of the last 100. Returns false when it was already in it (the window is not refreshed).</summary>
    private bool Remember(Guid jobId)
    {
        if (!_seen.Add(jobId))
        {
            return false;
        }

        _seenOrder.Enqueue(jobId);
        if (_seenOrder.Count > DeduplicationWindow)
        {
            _seen.Remove(_seenOrder.Dequeue());
        }

        return true;
    }

    private async Task HandleAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var started = _time.GetTimestamp();

        JobFailureReason? statusReason;
        try
        {
            statusReason = ReasonFor(_printer.GetStatus());
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Job {JobId} not handled: the queue status could not be read.", jobId);
            return;
        }

        if (statusReason is { } reason)
        {
            _logger.LogWarning("Job {JobId} not fetched: the printer status maps to {Reason}.", jobId, reason);
            await ReportAsync(jobId, JobOutcome.Failed, reason, cancellationToken);
            return;
        }

        LabelJobDocument? document;
        try
        {
            document = await _client.FetchJobAsync(jobId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Job {JobId} not handled: the fetch failed; nothing is reported.", jobId);
            return;
        }

        if (document is null)
        {
            _logger.LogWarning("Job {JobId} not handled: KILIAN answered 410 (already handled, expired or unknown).", jobId);
            return;
        }

        try
        {
            _encoder.Validate(document);
        }
        catch (Exception exception) when (exception is LabelFormatMismatchException or InvalidDataException)
        {
            _logger.LogError(exception, "Job {JobId} refused: the document does not match the printer profile.", jobId);
            await ReportAsync(jobId, JobOutcome.Failed, JobFailureReason.PrinterError, cancellationToken);
            return;
        }

        var stream = new RawPrinterStream(_printer);
        var documentStarted = false;
        try
        {
            _printer.StartDocument($"KILIAN Etiketten {jobId}");
            documentStarted = true;
            _encoder.Encode(document, stream);
            _printer.EndDocument();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            TryAbort(jobId, documentStarted);
            if (stream.BytesWritten)
            {
                _logger.LogError(exception, "Job {JobId} failed after the first byte was written; nothing is reported.", jobId);
                return;
            }

            _logger.LogError(exception, "Job {JobId} failed before the first byte was written.", jobId);
            await ReportAsync(jobId, JobOutcome.Failed, JobFailureReason.PrinterError, cancellationToken);
            return;
        }

        _logger.LogInformation(
            "Job {JobId} handled: outcome {Outcome}, {Duration} ms.",
            jobId,
            JobOutcome.Sent,
            _time.GetElapsedTime(started).TotalMilliseconds);
        await ReportAsync(jobId, JobOutcome.Sent, null, cancellationToken);
    }

    private void TryAbort(Guid jobId, bool documentStarted)
    {
        if (!documentStarted)
        {
            return;
        }

        try
        {
            _printer.AbortDocument();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Job {JobId}: the spooler document could not be aborted.", jobId);
        }
    }

    /// <summary>Posts the result. One retry after 2 s on a network error; a 409 or any other status is logged, not retried.</summary>
    private async Task ReportAsync(Guid jobId, JobOutcome outcome, JobFailureReason? reason, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await _client.PostResultAsync(jobId, outcome, reason, cancellationToken);
                return;
            }
            catch (HttpRequestException exception) when (exception.StatusCode is null && attempt == 1)
            {
                _logger.LogWarning(exception, "Job {JobId}: the result could not be posted; retrying in {Delay} s.", jobId, ResultRetryDelay.TotalSeconds);
                await Task.Delay(ResultRetryDelay, _time, cancellationToken);
            }
            catch (HttpRequestException exception)
            {
                _logger.LogError(
                    exception,
                    "Job {JobId}: the result was not accepted (status {Status}); it is not retried.",
                    jobId,
                    exception.StatusCode);
                return;
            }
        }
    }

    /// <summary>The contract's status table. The first matching row wins: offline, paused, paper, other errors.</summary>
    private static JobFailureReason? ReasonFor(PrinterStatusFlags status)
    {
        if (status.HasFlag(PrinterStatusFlags.Offline))
        {
            return JobFailureReason.PrinterOffline;
        }

        if (status.HasFlag(PrinterStatusFlags.Paused))
        {
            return JobFailureReason.PrinterPaused;
        }

        if ((status & (PrinterStatusFlags.PaperOut | PrinterStatusFlags.PaperProblem)) != 0)
        {
            return JobFailureReason.PaperOut;
        }

        const PrinterStatusFlags errors = PrinterStatusFlags.Error | PrinterStatusFlags.PaperJam | PrinterStatusFlags.DoorOpen | PrinterStatusFlags.NotAvailable;
        return (status & errors) != 0 ? JobFailureReason.PrinterError : null;
    }
}
