using System.Threading.Channels;

namespace Kilian.Api.Receipts;

/// <summary>
/// Configuration <c>Receipts:AutoPrint</c> of <see cref="ReceiptAutoPrinter"/> (feature 012, research R23). The defaults are the production values; the
/// integration tests shorten them or switch the printer off.
/// </summary>
public sealed class ReceiptAutoPrintOptions
{
    public const string SectionName = "Receipts:AutoPrint";

    /// <summary>Whether this host prints queued receipts. Default <c>true</c>.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The pause between two looks for queued rows whose signal was lost (a restart, a crash between commit and signal). Default 5 s.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a print waits for the signature before the receipt counts as an outage receipt (FR-021). Default 3 s.</summary>
    public TimeSpan SignatureWait { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>A queued row older than this is not printed any more but marked <c>Failed</c>/<c>expired</c>, so no stale receipt comes out at the counter. Default 2 minutes.</summary>
    public TimeSpan Expiry { get; set; } = TimeSpan.FromMinutes(2);
}

/// <summary>
/// The in-process signal from the recorders to <see cref="ReceiptAutoPrinter"/> (research R23): the id of a <c>ReceiptPrints</c> row that was just committed
/// as <c>Queued</c>. A lost signal is no harm: the printer also looks for queued rows on its poll.
/// </summary>
public sealed class ReceiptAutoPrintQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });

    /// <summary>Signals a committed, queued print.</summary>
    public void Signal(Guid printId) => _channel.Writer.TryWrite(printId);

    /// <summary>The next signalled id, or <c>null</c> when none came within <paramref name="timeout"/>.</summary>
    public async Task<Guid?> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timer.CancelAfter(timeout);
        try
        {
            return await _channel.Reader.ReadAsync(timer.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}
