using Microsoft.Extensions.Options;

namespace Kilian.Api.Receipts;

/// <summary>
/// Prints the receipts that the recorders queued (feature 012, T059; research R23). A recorder inserts one <c>ReceiptPrints</c> row (<c>Automatic</c>, <c>Original</c>,
/// <c>Queued</c>) in its transaction and signals <see cref="ReceiptAutoPrintQueue"/> after the commit. The printer claims the row (<c>UPDATE … WHERE Outcome = Queued</c>,
/// first host wins), prints it with <see cref="ReceiptPrintService.RunAutomaticAsync"/> and goes on without waiting for the printer: every claimed row is printed by its own task,
/// so one dead printer holds up no other register.
/// <para>
/// A lost signal (restart, crash between commit and signal, another replica) costs nothing: every <see cref="ReceiptAutoPrintOptions.PollInterval"/> the printer looks for queued
/// rows (one indexed query, like 013's sweeper). A queued row older than <see cref="ReceiptAutoPrintOptions.Expiry"/> is not printed any more but marked <c>Failed</c>/<c>expired</c>.
/// </para>
/// </summary>
public sealed class ReceiptAutoPrinter(
    IServiceScopeFactory scopes,
    ReceiptAutoPrintQueue queue,
    IOptions<ReceiptAutoPrintOptions> options,
    ILogger<ReceiptAutoPrinter> logger) : BackgroundService
{
    private const int RecoveryBatch = 50;

    private readonly object _lock = new();
    private readonly HashSet<Task> _running = [];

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
                if (await queue.WaitAsync(options.Value.PollInterval, stoppingToken) is { } printId)
                {
                    Start(printId, stoppingToken);
                }
                else
                {
                    await RecoverAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "ReceiptAutoPrinter step failed");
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
            running = _running.ToArray();
        }

        try
        {
            await Task.WhenAll(running).WaitAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is OperationCanceledException or TimeoutException)
        {
            // The host is going down; a row that was claimed but not finished stays Pending (and is shown as not printed).
        }
    }

    /// <summary>Looks for queued rows whose signal was lost, expires the old ones and starts the rest. Returns the number started (for tests that drive the loop).</summary>
    public async Task<int> RecoverAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ReceiptPrintService>();
        var started = 0;
        foreach (var id in await service.QueuedAsync(RecoveryBatch, cancellationToken))
        {
            Start(id, cancellationToken);
            started++;
        }

        return started;
    }

    private void Start(Guid printId, CancellationToken stoppingToken)
    {
        Task task = null!;
        task = Task.Run(
            async () =>
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var service = scope.ServiceProvider.GetRequiredService<ReceiptPrintService>();
                    if (await service.ExpireAsync(printId, stoppingToken) || !await service.ClaimAsync(printId, stoppingToken))
                    {
                        return;
                    }

                    await service.RunAutomaticAsync(printId, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "ReceiptPrint {PrintId} failed", printId);
                }
                finally
                {
                    lock (_lock)
                    {
                        _running.Remove(task);
                    }
                }
            },
            CancellationToken.None);
        lock (_lock)
        {
            // A task that finished before it was registered must not stay in the set.
            if (!task.IsCompleted)
            {
                _running.Add(task);
            }
        }
    }
}
