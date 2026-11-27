using System.Net;
using Microsoft.Extensions.Logging;

namespace Kilian.LabelConnector;

/// <summary>
/// Reads the local queue's status every 2 s and sends <c>PUT /api/printer-connector/state</c> only when it differs from the last report
/// KILIAN accepted, and always after a (re)connect (research R4; contracts/connector.md, "State reporting"). A failed send is retried on
/// the next tick. The report carries KILIAN's jobs of the queue (<c>EnumJobs</c>, at most 50, oldest first); a queue that cannot be listed is
/// reported as empty (its status already says <c>switchedOff</c> when the queue is gone).
/// </summary>
public sealed class StateReporter : IStateReporter
{
    /// <summary>The interval of the status check.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    /// <summary>After a refused printer assertion (403) the reporter stays quiet for this long (contracts/connector.md).</summary>
    public static readonly TimeSpan AssertionBackoff = TimeSpan.FromMinutes(5);

    private readonly IRawPrinter _printer;
    private readonly IKilianStateClient _client;
    private readonly TimeProvider _time;
    private readonly ILogger<StateReporter> _logger;
    private readonly string _serviceAccount;
    private StateReport? _accepted;
    private int _forceSend;
    private bool _failing;
    private DateTimeOffset _quietUntil;

    public StateReporter(IRawPrinter printer, IKilianStateClient client, TimeProvider time, ILogger<StateReporter> logger, string? serviceAccount = null)
    {
        _serviceAccount = serviceAccount ?? KilianJobs.ServiceAccount();
        _printer = printer;
        _client = client;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public void OnConnected() => RequestReport();

    /// <inheritdoc />
    public void RequestReport() => Interlocked.Exchange(ref _forceSend, 1);

    /// <summary>Ticks every <see cref="Interval"/> until <paramref name="cancellationToken"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(Interval, _time);
            do
            {
                await TickAsync(cancellationToken);
            }
            while (await timer.WaitForNextTickAsync(cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopping.
        }
    }

    /// <summary>One check: reads the queue and sends when needed. Never throws except on cancellation.</summary>
    public async Task TickAsync(CancellationToken cancellationToken)
    {
        if (_time.GetUtcNow() < _quietUntil)
        {
            return;
        }

        StateReport report;
        try
        {
            report = PrinterStateMapper.Map(_printer.GetStatus(), _printer.GetAttributes());
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "The print queue could not be read.");
            return;
        }

        report = WithQueue(report);

        // Take the request before sending: a connect during the send asks for the next report.
        var forced = Interlocked.Exchange(ref _forceSend, 0) == 1;
        if (!forced && report.Equals(_accepted))
        {
            return;
        }

        try
        {
            await _client.PutStateAsync(report, cancellationToken);
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.Forbidden)
        {
            Retain(forced);
            _quietUntil = _time.GetUtcNow() + AssertionBackoff;
            _logger.LogError("Zertifikat ist in KILIAN nicht für diesen Drucker hinterlegt. The state is not reported for {Minutes} minutes.", AssertionBackoff.TotalMinutes);
            return;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Retain(forced);

            // One warning per outage, not one per tick.
            if (!_failing)
            {
                _logger.LogWarning(exception, "The state report {Status} could not be sent; it is retried every {Seconds} s.", report.Status, Interval.TotalSeconds);
                _failing = true;
            }

            return;
        }

        _failing = false;
        _accepted = report;
        _logger.LogInformation("State report sent: {Status}{Message}.", report.Status, report.Message is null ? string.Empty : $" ({report.Message})");
    }

    /// <summary>Adds KILIAN's jobs of the queue; an unreadable queue stays empty.</summary>
    private StateReport WithQueue(StateReport report)
    {
        try
        {
            var (queue, more) = KilianJobs.Report(_printer.EnumJobs(), _serviceAccount);
            return report with { Queue = queue, QueueMore = more };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogDebug(exception, "The jobs of the print queue could not be listed; the queue is reported as empty.");
            return report;
        }
    }

    /// <summary>A forced report that was not accepted stays forced for the next tick.</summary>
    private void Retain(bool forced)
    {
        if (forced)
        {
            Interlocked.Exchange(ref _forceSend, 1);
        }
    }
}
