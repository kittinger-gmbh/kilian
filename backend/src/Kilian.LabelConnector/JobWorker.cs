using System.Net;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Kilian.LabelConnector;

/// <summary>Receives job ids and commands from the doorbell. Implemented by <see cref="JobWorker"/>.</summary>
public interface IJobDoorbell
{
    /// <summary>Queues a job id. Never blocks; duplicates are skipped by the worker.</summary>
    void Ring(Guid jobId);

    /// <summary>Queues a <c>clearQueue</c> command id in the same queue as the jobs. Never blocks; duplicates are skipped by the worker.</summary>
    void RingCommand(Guid commandId);
}

/// <summary>
/// The single consumer that processes jobs and commands one after another, in arrival order (contracts/connector.md, "Worker"): a
/// <c>clearQueue</c> never interleaves with a job being handed to the spooler, and one window of the last 100 ids de-duplicates both.
/// Steps: de-duplicate the last 100 ids; check the queue status; fetch; check the format; print; report, retrying a network
/// error once after 2 s. A <c>clearQueue</c> deletes KILIAN's spooler jobs of the service account, posts the counts and asks for a state
/// report. Nothing in a step may stop the loop: every failure is logged and the next item is taken.
/// </summary>
public sealed class JobWorker : IJobDoorbell
{
    /// <summary>Number of recent job ids that are never processed twice.</summary>
    public const int DeduplicationWindow = 100;

    /// <summary>Delay before the single retry of a result post that failed on the network.</summary>
    public static readonly TimeSpan ResultRetryDelay = TimeSpan.FromSeconds(2);

    /// <summary>The Event Log text when KILIAN does not accept the certificate for this printer (contracts/connector.md).</summary>
    public const string AssertionRefusedMessage = "Zertifikat ist in KILIAN nicht für diesen Drucker hinterlegt";

    /// <summary>After a refused printer assertion (403) the worker makes no calls for this long (contracts/connector.md).</summary>
    public static readonly TimeSpan AssertionBackoff = TimeSpan.FromMinutes(5);

    private readonly IKilianJobClient _client;
    private readonly IRawPrinter _printer;
    private readonly Lw450Encoder _encoder;
    private readonly IReceiptEncoder _receiptEncoder;
    private readonly string _model;
    private readonly TimeProvider _time;
    private readonly ILogger<JobWorker> _logger;
    private readonly IStateReporter? _state;
    private readonly string _serviceAccount;
    private readonly Channel<(Guid Id, bool IsCommand)> _queue =
        Channel.CreateUnbounded<(Guid Id, bool IsCommand)>(new UnboundedChannelOptions { SingleReader = true });
    private readonly HashSet<Guid> _seen = [];
    private readonly Queue<Guid> _seenOrder = new();
    private DateTimeOffset _quietUntil;

    public JobWorker(
        IKilianJobClient client,
        IRawPrinter printer,
        PrinterProfile profile,
        TimeProvider time,
        ILogger<JobWorker> logger,
        IStateReporter? state = null,
        string? serviceAccount = null,
        IReceiptEncoder? receiptEncoder = null)
    {
        _state = state;
        _serviceAccount = serviceAccount ?? KilianJobs.ServiceAccount();
        _client = client;
        _printer = printer;
        _encoder = new Lw450Encoder(profile);
        _receiptEncoder = receiptEncoder ?? new UnimplementedReceiptEncoder();
        _model = profile.Model;
        _time = time;
        _logger = logger;
    }

    public void Ring(Guid jobId) => _queue.Writer.TryWrite((jobId, false));

    /// <inheritdoc />
    public void RingCommand(Guid commandId) => _queue.Writer.TryWrite((commandId, true));

    /// <summary>Consumes the queue until <paramref name="cancellationToken"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var (id, isCommand) in _queue.Reader.ReadAllAsync(cancellationToken))
            {
                var what = isCommand ? "Command" : "Job";
                if (!Remember(id))
                {
                    _logger.LogInformation("{What} {Id} skipped: already handled.", what, id);
                    continue;
                }

                if (_time.GetUtcNow() < _quietUntil)
                {
                    _logger.LogWarning("{What} {Id} skipped: KILIAN refused the printer assertion, calls are paused until {Until:O}.", what, id, _quietUntil);
                    continue;
                }

                try
                {
                    if (isCommand)
                    {
                        await HandleCommandAsync(id, cancellationToken);
                    }
                    else
                    {
                        await HandleAsync(id, cancellationToken);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    _logger.LogError(exception, "{What} {Id} failed unexpectedly; nothing is reported.", what, id);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopping.
        }
    }

    /// <summary>
    /// <c>clearQueue</c>: deletes every job whose document starts with <c>KILIAN </c> and whose user is the service account, sums the label
    /// counts of the document names, posts <c>done</c> (or <c>failed</c> when the queue cannot be listed or a job cannot be deleted) and
    /// asks for a state report. A job that vanished meanwhile is not an error and not counted.
    /// </summary>
    private async Task HandleCommandAsync(Guid commandId, CancellationToken cancellationToken)
    {
        var result = ClearQueue(commandId);
        _logger.LogInformation(
            "Command {CommandId} handled: outcome {Outcome}, {RemovedJobs} jobs, {RemovedLabels} labels.",
            commandId,
            result.Outcome == CommandOutcome.Done ? "done" : "failed",
            result.RemovedJobs ?? 0,
            result.RemovedLabels ?? 0);
        await ReportCommandAsync(commandId, result, cancellationToken);

        // The queue changed, whether or not KILIAN accepted the result.
        _state?.RequestReport();
    }

    private CommandResult ClearQueue(Guid commandId)
    {
        IReadOnlyList<SpoolerJob> mine;
        try
        {
            mine = KilianJobs.Select(_printer.EnumJobs(), _serviceAccount);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Command {CommandId} failed: the print queue could not be opened.", commandId);
            return CommandResult.Failed;
        }

        int removedJobs = 0, removedLabels = 0;
        var failed = false;
        foreach (var job in mine)
        {
            try
            {
                if (_printer.DeleteJob(job.Id))
                {
                    removedJobs++;
                    removedLabels += KilianJobs.LabelCount(job.Document);
                }
            }
            catch (Exception exception)
            {
                failed = true;
                _logger.LogError(exception, "Command {CommandId}: spooler job {SpoolerJobId} could not be deleted.", commandId, job.Id);
            }
        }

        return failed ? CommandResult.Failed : CommandResult.Done(removedJobs, removedLabels);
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
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.Forbidden)
        {
            PauseAfterRefusal(jobId);
            return;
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

        // The model check: labels need the LW450, receipts the TSP143. A mismatch writes nothing.
        var expectedModel = document.Kind == JobKind.Receipt ? PrinterProfile.Tsp143 : PrinterProfile.Lw450;
        if (_model != expectedModel)
        {
            _logger.LogError("Job {JobId} refused: a {Kind} job needs a {Expected} printer, this installation serves a {Model}.", jobId, document.Kind, expectedModel, _model);
            await ReportAsync(jobId, JobOutcome.Failed, JobFailureReason.PrinterError, cancellationToken);
            return;
        }

        string documentName;
        try
        {
            documentName = document.Kind == JobKind.Receipt ? ValidateReceipt(document) : ValidateLabels(document, jobId);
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
            _printer.StartDocument(documentName);
            documentStarted = true;
            if (document.Kind == JobKind.Receipt)
            {
                _receiptEncoder.Encode(document.Pages!, stream);
            }
            else
            {
                _encoder.Encode(document, stream);
            }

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

    /// <summary>Checks a labels document against the printer profile and returns its spooler document name, <c>KILIAN &lt;jobId&gt; &lt;labelCount&gt;</c>.</summary>
    private string ValidateLabels(LabelJobDocument document, Guid jobId)
    {
        _encoder.Validate(document);
        return $"KILIAN {jobId} {document.Labels.Sum(label => label.Copies)}";
    }

    /// <summary>Checks a receipt document and returns its spooler document name, the job's <c>documentName</c>.</summary>
    private static string ValidateReceipt(LabelJobDocument document)
    {
        if (document.Pages is not { Count: > 0 })
        {
            throw new InvalidDataException("The receipt has no pages.");
        }

        if (string.IsNullOrWhiteSpace(document.DocumentName) || !document.DocumentName.StartsWith(KilianJobs.DocumentPrefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException("The receipt has no document name that starts with 'KILIAN '.");
        }

        return document.DocumentName;
    }

    /// <summary>The certificate is not (or no longer) the printer's: log the Event Log error and make no calls for five minutes.</summary>
    private void PauseAfterRefusal(Guid id)
    {
        _quietUntil = _time.GetUtcNow() + AssertionBackoff;
        _logger.LogError(
            "{Message}. {Id} is not handled; KILIAN is not called for {Minutes} minutes.",
            AssertionRefusedMessage,
            id,
            AssertionBackoff.TotalMinutes);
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

    /// <summary>Posts the result of a job. One retry after 2 s on a network error; a 409 or any other status is logged, not retried.</summary>
    private Task ReportAsync(Guid jobId, JobOutcome outcome, JobFailureReason? reason, CancellationToken cancellationToken) =>
        PostWithRetryAsync("Job", jobId, token => _client.PostResultAsync(jobId, outcome, reason, token), cancellationToken);

    /// <summary>Posts the result of a command with the same retry rules.</summary>
    private Task ReportCommandAsync(Guid commandId, CommandResult result, CancellationToken cancellationToken) =>
        PostWithRetryAsync("Command", commandId, token => _client.PostCommandResultAsync(commandId, result, token), cancellationToken);

    private async Task PostWithRetryAsync(string what, Guid id, Func<CancellationToken, Task> post, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await post(cancellationToken);
                return;
            }
            catch (HttpRequestException exception) when (exception.StatusCode is null && attempt == 1)
            {
                _logger.LogWarning(exception, "{What} {Id}: the result could not be posted; retrying in {Delay} s.", what, id, ResultRetryDelay.TotalSeconds);
                await Task.Delay(ResultRetryDelay, _time, cancellationToken);
            }
            catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.Forbidden)
            {
                PauseAfterRefusal(id);
                return;
            }
            catch (HttpRequestException exception)
            {
                _logger.LogError(
                    exception,
                    "{What} {Id}: the result was not accepted (status {Status}); it is not retried.",
                    what,
                    id,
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
