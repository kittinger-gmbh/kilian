using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Fiscal;

/// <summary>
/// Configuration <c>Fiscal:Worker</c> of <see cref="FiscalSigningWorker"/> (feature 012, research R26). The defaults are the production values; the E2E host switches the pacing off.
/// </summary>
public sealed class FiscalSigningOptions
{
    public const string SectionName = "Fiscal:Worker";

    /// <summary>Whether this host runs the background loop. Default <c>true</c>. Tests that step the worker by hand (<see cref="FiscalSigningWorker.RunPassAsync"/>) switch it off.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The pause between two looks for pending receipts while some are pending (a lost signal, a lease held by another replica, a refused request). Default 15 s.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>The minimum pause between two sign calls while more receipts are waiting behind the one just sent (the cloud's burst limit is about 30 a minute). Default 2,2 s.</summary>
    public TimeSpan Pacing { get; set; } = TimeSpan.FromSeconds(2.2);
}

/// <summary>
/// Signs the pending receipts through the fiskaltrust cloud cashbox (feature 012, T123; research R26, R5, R6; spec FR-012 to FR-021). It replaces the connector's pull loop: the same
/// <see cref="FiscalRequestService.NextAsync"/> and <see cref="FiscalRequestService.ResultAsync"/> logic, called in process, with <see cref="FiscalCloudClient"/> in between.
/// <list type="bullet">
/// <item><b>One queue strictly one request at a time, oldest first.</b> Per queue one task claims the head request, sends it, stores the answer and only then claims the next. Different queues run in
/// parallel. Across replicas the claim is the lease of <see cref="FiscalRequestService.NextAsync"/> (<c>HandedOutAt</c>, 30 s): the replica that loses it skips the queue.</item>
/// <item><b>Signalled, not polled.</b> <see cref="Signal"/> is called after every recording commit (<see cref="FiscalNotifier"/>). While this host knows of pending receipts it also looks every
/// <see cref="FiscalSigningOptions.PollInterval"/> (a lost signal, a lease held elsewhere, a refused request). With nothing pending there is no timer and no query, so an idle database can pause.
/// One look at the start finds what a restart left behind.</item>
/// <item><b>Back-off.</b> No answer (network, TLS, timeout, 5xx), rejected credentials and the burst limit (429) leave the row pending and pause every call of this host: 30 s, 1, 2, then 5 minutes,
/// reset by the first answer; a longer <c>Retry-After</c> wins. <see cref="RetryNow"/> clears it (the E2E switch, an Admin's refresh).</item>
/// <item><b>Pacing.</b> While more receipts wait behind the one just sent, the next sign call follows at least <see cref="FiscalSigningOptions.Pacing"/> later, whichever queue it is for.</item>
/// <item><b>No lock during a call.</b> The call to the cloud runs between two short database operations; no transaction is open. A request that was sent twice (a lease that ran out, a crash before
/// the result) is answered by the cloud with the stored result, and <see cref="FiscalRequestService.ResultAsync"/> stores it once.</item>
/// </list>
/// A value that is missing (<see cref="FiscalCloudOptions.IsConfigured"/> is false) keeps every receipt pending; nothing is sent (FR-008). Logs carry ids and statuses, never a body or a secret.
/// </summary>
public sealed class FiscalSigningWorker(
    IServiceScopeFactory scopes,
    IOptions<FiscalCloudOptions> cloud,
    IOptions<FiscalSigningOptions> options,
    FiscalConnectionRecorder connection,
    TimeProvider time,
    ILogger<FiscalSigningWorker> logger) : BackgroundService
{
    private const int MaxRequestsPerRun = 1000;
    private static readonly TimeSpan[] BackoffSteps = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5)];
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromMinutes(15);

    private readonly object _lock = new();
    private readonly Dictionary<Guid, Task<bool>> _running = [];
    private TaskCompletionSource _wake = NewWake();
    private bool _pendingHint = true;
    private long _signalVersion;
    private long _retryEpoch;
    private int _backoffStep;
    private DateTimeOffset? _notBefore;
    private DateTimeOffset _nextSlot = DateTimeOffset.MinValue;
    private bool _notConfiguredLogged;

    /// <summary>The queue has a new pending receipt (called after the recording committed). A lost signal costs nothing while the recovery look runs, and a restart looks once.</summary>
    public void Signal(Guid queueId)
    {
        _ = queueId;
        lock (_lock)
        {
            _pendingHint = true;
            _signalVersion++;
        }

        _wake.TrySetResult();
    }

    /// <summary>Drops the back-off and looks now (the E2E switch, an Admin's refresh).</summary>
    public void RetryNow()
    {
        lock (_lock)
        {
            _backoffStep = 0;
            _notBefore = null;
            _pendingHint = true;
            _signalVersion++;
            _retryEpoch++;
        }

        _wake.TrySetResult();
    }

    /// <summary>The time before which this host sends nothing because of an earlier failure; <c>null</c> when none is active.</summary>
    public DateTimeOffset? NotBefore
    {
        get
        {
            lock (_lock)
            {
                return _notBefore is { } at && time.GetUtcNow() < at ? at : null;
            }
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                lock (_lock)
                {
                    if (_wake.Task.IsCompleted)
                    {
                        _wake = NewWake();
                    }
                }

                // The loop does not wait for the queue tasks: a long catch-up of one queue must not hold back the receipts of another. While tasks run, the look repeats on the poll.
                var pass = await StartPassAsync(stoppingToken);
                lock (_lock)
                {
                    _pendingHint = pass.Blocked || pass.Tasks.Count > 0;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // A database that is not there yet or a hiccup: look again on the poll.
                logger.LogWarning(exception, "FiscalSigningWorker pass failed");
                lock (_lock)
                {
                    _pendingHint = true;
                }
            }

            try
            {
                await WaitAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <inheritdoc />
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        Task[] running;
        lock (_lock)
        {
            running = _running.Values.ToArray();
        }

        try
        {
            await Task.WhenAll(running).WaitAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is OperationCanceledException or TimeoutException)
        {
            // The host is going down; a claim that was not finished runs out by itself (or was released by the cancelled call).
        }
    }

    private async Task WaitAsync(CancellationToken stoppingToken)
    {
        Task wake;
        bool poll;
        lock (_lock)
        {
            wake = _wake.Task;
            poll = _pendingHint && cloud.Value.IsConfigured;
        }

        if (!poll)
        {
            await wake.WaitAsync(stoppingToken);
            return;
        }

        var pause = options.Value.PollInterval;
        if (NotBefore is { } until)
        {
            var left = until - time.GetUtcNow();
            if (left < pause)
            {
                pause = left > TimeSpan.Zero ? left : TimeSpan.FromMilliseconds(1);
            }
        }

        using var delayCancel = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var delay = Task.Delay(pause, time, delayCancel.Token);
        await Task.WhenAny(wake, delay);
        await delayCancel.CancelAsync();
        stoppingToken.ThrowIfCancellationRequested();
    }

    /// <summary>What <see cref="StartPassAsync"/> found: the tasks of the queues that have pending receipts (started now or earlier), and whether this host holds back (back-off).</summary>
    private sealed record Pass(IReadOnlyList<Task<bool>> Tasks, bool Blocked);

    /// <summary>
    /// One look for tests and the E2E switch: starts a task for every queue that has pending receipts and has none running yet, waits for all of them and tells whether receipts are still waiting
    /// (blocked by a failure, a lease held elsewhere, a refused request). Public so that tests drive the worker without timing.
    /// </summary>
    public async Task<bool> RunPassAsync(CancellationToken cancellationToken)
    {
        var pass = await StartPassAsync(cancellationToken);
        var drained = await Task.WhenAll(pass.Tasks);
        return pass.Blocked || drained.Any(done => !done);
    }

    private async Task<Pass> StartPassAsync(CancellationToken cancellationToken)
    {
        if (!cloud.Value.IsConfigured)
        {
            if (!_notConfiguredLogged)
            {
                _notConfiguredLogged = true;
                logger.LogWarning("FiscalNotConfigured: receipts stay pending, nothing is sent");
            }

            return new Pass([], false);
        }

        if (NotBefore is not null)
        {
            // Backing off: nothing is sent before the time, so there is no point in looking; the receipts that made us back off are still pending.
            return new Pass([], true);
        }

        List<Guid> queues;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
            queues = await db.FiscalReceipts.AsNoTracking()
                .Where(r => r.Status == FiscalReceiptStatus.Pending)
                .Select(r => r.QueueId)
                .Distinct()
                .ToListAsync(cancellationToken);
        }

        var tasks = new List<Task<bool>>();
        lock (_lock)
        {
            foreach (var queueId in queues)
            {
                if (!_running.TryGetValue(queueId, out var task))
                {
                    task = StartQueue(queueId, cancellationToken);
                }

                tasks.Add(task);
            }
        }

        return new Pass(tasks, false);
    }

    /// <summary>Starts the task of a queue. Called with the lock held: a task that is registered is the only one of its queue in this process.</summary>
    private Task<bool> StartQueue(Guid queueId, CancellationToken cancellationToken)
    {
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _running[queueId] = started.Task;
        _ = Task.Run(
            async () =>
            {
                var drained = false;
                var removed = false;
                try
                {
                    while (true)
                    {
                        long version;
                        lock (_lock)
                        {
                            version = _signalVersion;
                        }

                        drained = await RunQueueAsync(queueId, cancellationToken);
                        lock (_lock)
                        {
                            if (_signalVersion == version)
                            {
                                // Nothing was signalled while the loop ran: leave. Deregistering happens under the same lock as this check, so a signal cannot fall into the gap
                                // between "the queue looked empty" and "the task is gone" (the pass would find the task still registered and rely on the 15 s poll).
                                _running.Remove(queueId);
                                removed = true;
                                break;
                            }
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "FiscalSigningWorker queue {QueueId} failed", queueId);
                }
                finally
                {
                    if (!removed)
                    {
                        lock (_lock)
                        {
                            _running.Remove(queueId);
                        }
                    }

                    started.SetResult(drained);
                }
            },
            CancellationToken.None);
        return started.Task;
    }

    /// <summary>The loop of one queue: one request after the other, oldest first. Returns <c>true</c> when nothing is pending in the queue any more.</summary>
    private async Task<bool> RunQueueAsync(Guid queueId, CancellationToken cancellationToken)
    {
        for (var sent = 0; sent < MaxRequestsPerRun; sent++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (NotBefore is not null || !cloud.Value.IsConfigured)
            {
                return false;
            }

            await PaceAsync(cancellationToken);

            await using var scope = scopes.CreateAsyncScope();
            var requests = scope.ServiceProvider.GetRequiredService<FiscalRequestService>();
            var next = await requests.NextAsync(queueId, cancellationToken);
            if (!next.QueueKnown)
            {
                return true;
            }

            if (next.Document is not { } document || next.ClaimedAt is not { } claimedAt)
            {
                // Empty: done. Held (another replica signs), paused (a refused request) or stuck: pending rows remain.
                return next.Wait == FiscalNextWait.Empty;
            }

            var client = scope.ServiceProvider.GetRequiredService<FiscalCloudClient>();
            long epoch;
            lock (_lock)
            {
                epoch = _retryEpoch;
            }

            FiscalResultInput answer;
            try
            {
                var response = await client.SignAsync(document.Body, document.OperationId, cancellationToken);
                answer = FiscalResultInput.Answered(response.StatusCode, response.Body);
                await AnsweredAsync(response.StatusCode);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Shutting down: give the claim back so the next host does not wait for the lease.
                await requests.ReleaseAsync(document.OperationId, claimedAt, CancellationToken.None);
                throw;
            }
            catch (FiscalCloudException exception)
            {
                if (exception.Kind == FiscalCloudErrorKind.BadRequest)
                {
                    // The cloud refused the request itself: stored like any refused answer (the request pauses for 5 minutes, nothing behind it is sent).
                    answer = FiscalResultInput.Answered(exception.StatusCode ?? 400, exception.ResponseBody ?? string.Empty);
                    await AnsweredAsync(exception.StatusCode ?? 400);
                }
                else
                {
                    await HandleNoAnswerAsync(requests, document, claimedAt, exception, epoch, cancellationToken);
                    return false;
                }
            }

            await requests.ResultAsync(document.OperationId, answer, cancellationToken);
            if (document.PendingAfter > 0 && options.Value.Pacing > TimeSpan.Zero)
            {
                lock (_lock)
                {
                    _nextSlot = time.GetUtcNow() + options.Value.Pacing;
                }
            }
        }

        return false;
    }

    /// <summary>No answer: network, TLS, timeout or 5xx (unreachable), 401 or 403 (credentials), 429 (burst limit). The row stays pending; the claim is given back; this host backs off.</summary>
    private async Task HandleNoAnswerAsync(
        FiscalRequestService requests,
        FiscalRequestDocument document,
        DateTimeOffset claimedAt,
        FiscalCloudException exception,
        long epoch,
        CancellationToken cancellationToken)
    {
        // The back-off first: whatever the database does next, this host stops calling.
        StartBackoff(exception.RetryAfter, epoch);
        try
        {
            switch (exception.Kind)
            {
                case FiscalCloudErrorKind.Unreachable:
                    await connection.RecordAsync(FiscalConnectionOutcome.Unreachable, exception.StatusCode, null, CancellationToken.None);
                    // For a receipt that was printed as outage receipt this joins the register's outage with the reason; for the others it only notes the attempt.
                    await requests.ResultAsync(document.OperationId, FiscalResultInput.Unreachable(FiscalSigningHealth.CauseUnreachable), cancellationToken);
                    break;
                case FiscalCloudErrorKind.CredentialsRejected:
                    await connection.RecordAsync(FiscalConnectionOutcome.CredentialsRejected, exception.StatusCode, null, CancellationToken.None);
                    await requests.ResultAsync(document.OperationId, FiscalResultInput.Unreachable(FiscalSigningHealth.CauseCredentialsRejected), cancellationToken);
                    break;
                case FiscalCloudErrorKind.RateLimited:
                    // Not an outage by itself (R6): the cloud answered, so the status is connected; the 3 s mark still applies to the waiting receipt.
                    await connection.RecordAsync(FiscalConnectionOutcome.Ok, exception.StatusCode, null, CancellationToken.None);
                    break;
            }
        }
        finally
        {
            await requests.ReleaseAsync(document.OperationId, claimedAt, CancellationToken.None);
        }

        logger.LogWarning("FiscalSigningWorker {QueueId} {OperationId} {Kind} {StatusCode}", document.QueueId, document.OperationId, exception.Kind, exception.StatusCode);
    }

    private async Task AnsweredAsync(int httpStatus)
    {
        await connection.RecordAsync(FiscalConnectionOutcome.Ok, httpStatus, null, CancellationToken.None);
        lock (_lock)
        {
            _backoffStep = 0;
            _notBefore = null;
        }
    }

    private void StartBackoff(TimeSpan? retryAfter, long epoch)
    {
        lock (_lock)
        {
            if (epoch != _retryEpoch)
            {
                // <see cref="RetryNow"/> came while this call was in flight: the failure is older than the retry and must not undo it. The queue task looks again (the signal version moved).
                return;
            }

            var now = time.GetUtcNow();
            if (_notBefore is { } active && now < active)
            {
                // Another queue of this host failed at the same moment: one step for both.
                return;
            }

            var delay = BackoffSteps[Math.Min(_backoffStep, BackoffSteps.Length - 1)];
            _backoffStep++;
            if (retryAfter is { } wait && wait > delay)
            {
                delay = wait > MaxRetryAfter ? MaxRetryAfter : wait;
            }

            _notBefore = now + delay;
        }
    }

    /// <summary>Waits until the pacing slot after the last sign call, while more receipts waited behind it. No claim is held while waiting.</summary>
    private async Task PaceAsync(CancellationToken cancellationToken)
    {
        TimeSpan wait;
        lock (_lock)
        {
            wait = _nextSlot - time.GetUtcNow();
        }

        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, time, cancellationToken);
        }
    }

    private static TaskCompletionSource NewWake() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
