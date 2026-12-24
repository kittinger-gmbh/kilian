using Kilian.Api.Receipts;

namespace Kilian.Api.Fiscal;

/// <summary>What a recorder tells <see cref="FiscalNotifier"/> after its transaction committed: the queue that has a new pending receipt and the automatic print, if any.</summary>
public sealed record FiscalNotice(Guid QueueId, Guid? PrintId, IReadOnlyList<Guid>? ExtraPrintIds = null);

/// <summary>
/// The after-commit step of every recorder (feature 012, T057, T123): signals <see cref="FiscalSigningWorker"/> that the queue has a new pending receipt and
/// <see cref="ReceiptAutoPrinter"/> about the automatic print. Both signals are in process and never fail the recording: a lost signal is made up by the worker's recovery look (while receipts
/// are pending) and by the printer's poll (research R5, R23, R26). Nothing here runs inside a database transaction.
/// </summary>
public sealed class FiscalNotifier(FiscalSigningWorker worker, ReceiptAutoPrintQueue prints)
{
    /// <summary>Signals the print and the worker. A <c>null</c> notice (nothing was recorded for signing) does nothing.</summary>
    public Task NotifyAsync(FiscalNotice? notice, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        if (notice is null)
        {
            return Task.CompletedTask;
        }

        if (notice.PrintId is { } printId)
        {
            prints.Signal(printId);
        }

        foreach (var extra in notice.ExtraPrintIds ?? [])
        {
            prints.Signal(extra);
        }

        worker.Signal(notice.QueueId);
        return Task.CompletedTask;
    }
}
