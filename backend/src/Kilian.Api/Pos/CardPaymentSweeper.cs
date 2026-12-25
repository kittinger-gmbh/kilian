using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Pos;

/// <summary>
/// Settles card payments whose screen is gone (research R4): every <see cref="CardPaymentsOptions.SweepIntervalSeconds"/> seconds it
/// refreshes the active payments (<c>unclear</c> ones every 30 s, the others every 2 s; this also moves them through the timeout) and resolves
/// stale <c>starting</c> rows. With no active payment it calls nobody, SumUp
/// included. A second replica doing the same is safe: lookups are claimed and every transition is a status-guarded update.
/// </summary>
public sealed class CardPaymentSweeper(
    IServiceScopeFactory scopes,
    IOptions<CardPaymentsOptions> options,
    CardPaymentTiming timing,
    TimeProvider time,
    ILogger<CardPaymentSweeper> logger) : BackgroundService
{
    /// <summary>Runs one step of the loop now (the test host drives it with the fake clock). Returns the number of payments looked at.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Data.KilianDbContext>();
        var active = CardPaymentStateMachine.ActiveStatuses;
        var payments = await db.CardPayments.AsNoTracking().Where(p => active.Contains(p.Status)).OrderBy(p => p.StartedAt).ToListAsync(cancellationToken);
        var resumed = await ResumeRefundsAsync(scope.ServiceProvider, db, cancellationToken);
        if (payments.Count == 0)
        {
            return resumed;
        }

        var service = scope.ServiceProvider.GetRequiredService<CardPaymentService>();
        foreach (var payment in payments)
        {
            try
            {
                if (payment.Status == CardPaymentStatus.Starting)
                {
                    await service.ResolveStaleStartAsync(payment, cancellationToken);
                }
                else
                {
                    await service.RefreshAsync(payment, cancellationToken);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                CardPaymentLog.SweepFailed(logger, exception, payment.Id);
            }
        }

        return payments.Count + resumed;
    }

    /// <summary>
    /// Resumes the card refunds that stayed <c>pending</c> for more than 30 s (a request that died between SumUp and the record): the stored
    /// cancellation id and person are used, so the cancellation is recorded once, whoever gets there first (research R7).
    /// </summary>
    private async Task<int> ResumeRefundsAsync(IServiceProvider services, Data.KilianDbContext db, CancellationToken cancellationToken)
    {
        var cutoff = time.GetUtcNow() - CardPaymentService.StartingGrace;
        var stale = await db.CardRefunds.AsNoTracking()
            .Where(r => r.Status == CardRefundStatus.Pending && r.RequestedAt < cutoff)
            .OrderBy(r => r.RequestedAt)
            .Join(db.RegisterTransactions.AsNoTracking(), r => r.OriginalTransactionId, t => t.Id, (r, t) => new { Refund = r, t.RegisterId })
            .ToListAsync(cancellationToken);
        foreach (var item in stale)
        {
            try
            {
                var actor = new Auth.CurrentUser(item.Refund.RequestedById.ToString(), item.Refund.RequestedByName, null, []);
                await SaleRecorder.CancelAsync(
                    item.RegisterId,
                    item.Refund.OriginalTransactionId,
                    item.Refund.CancellationId,
                    actor,
                    db,
                    services.GetRequiredService<Hosting.ShopClock>(),
                    time,
                    logger,
                    services.GetRequiredService<Fiscal.FiscalNotifier>(),
                    cancellationToken,
                    services.GetRequiredService<SumUp.ISumUpClient>());
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                CardPaymentLog.SweepFailed(logger, exception, item.Refund.Id);
            }
        }

        return stale.Count;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (timing.ConfiguredValueIgnored)
        {
            CardPaymentLog.TimeoutIgnored(logger, options.Value.TimeoutSeconds);
        }

        var seconds = options.Value.SweepIntervalSeconds;
        if (seconds <= 0)
        {
            return;
        }

        var interval = TimeSpan.FromSeconds(seconds);
        using var timer = new PeriodicTimer(interval, time);
        while (await WaitAsync(timer, stoppingToken))
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "CardPaymentSweepFailed");
            }
        }
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken cancellationToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
