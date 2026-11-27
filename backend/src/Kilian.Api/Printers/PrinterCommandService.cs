using System.Text.Json.Serialization;
using Kilian.Api.Data;
using Kilian.Api.Hosting;
using Kilian.Api.Labels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Kilian.Api.Printers;

/// <summary>The response of <c>POST /api/printers/{id}/queue/clear</c> (contract <c>QueueClearResult</c>); the counts only with <c>done</c>.</summary>
public sealed record QueueClearResult(
    string Outcome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RemovedJobs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RemovedLabels);

/// <summary>
/// The lifecycle of a printer command (data-model.md "PrinterCommands", research R6): <c>Pending → Done | Failed | Expired</c>. Every
/// transition is one conditional update (<c>UPDATE … WHERE Status = Pending</c>), so the first of two racing transitions wins: the
/// connector's result against KILIAN's 10 s limit. KILIAN polls the row by primary key every 250 ms, as <see cref="LabelPrintService"/> does.
/// A command is not a change of the printer: no <c>printers</c> lock, no history entry.
/// </summary>
public sealed class PrinterCommandService(
    KilianDbContext db,
    ILabelRelay relay,
    PrinterPresence presence,
    TimeProvider time,
    IOptions<PrintersOptions> options,
    ILoggerFactory loggers)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    private readonly ILogger _logger = loggers.CreateLogger("Kilian.Api.Printers");

    /// <summary>
    /// Checks that the printer exists (404) and is available (409 <c>printerUnavailable</c> with its status), stores a <c>Pending</c>
    /// command, rings the printer's installation and waits for the outcome: <c>done</c> with counts, <c>failed</c>, or <c>unknown</c> after the limit.
    /// </summary>
    public async Task<IResult> ClearQueueAsync(Guid printerId, string actorId, CancellationToken cancellationToken)
    {
        var printer = await db.Printers.AsNoTracking()
            .Where(p => p.Id == printerId)
            .Select(p => new { HasCertificate = p.CertificateDer != null })
            .FirstOrDefaultAsync(cancellationToken);
        if (printer is null)
        {
            return Preconditions.NotFound();
        }

        var reportedState = await db.PrinterStates.AsNoTracking()
            .Where(state => state.PrinterId == printerId)
            .Select(state => new { state.Status, state.ReportedAt })
            .FirstOrDefaultAsync(cancellationToken);
        var reported = reportedState?.ReportedAt is null ? null : reportedState.Status;
        var connected = printer.HasCertificate && await presence.IsConnectedAsync(printerId, cancellationToken);
        var effective = PrinterStatus.Effective(printer.HasCertificate, connected, reported);
        if (!PrinterStatus.IsAvailable(effective))
        {
            _logger.LogInformation("PrinterQueueClearRefused {PrinterId} printerUnavailable", printerId);
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "printerUnavailable",
                    ["printerStatus"] = PrinterResponseValues.StatusName(effective),
                });
        }

        var now = time.GetUtcNow();

        // Operational data only: rows older than 24 h are removed before each insert (no background job).
        await db.PrinterCommands.Where(command => command.CreatedAt < now - Retention).ExecuteDeleteAsync(cancellationToken);

        var command = new PrinterCommand
        {
            PrinterId = printerId,
            Command = PrinterCommandKind.ClearQueue,
            CreatedAt = now,
            ActorId = actorId,
            Status = PrinterCommandStatus.Pending,
        };
        db.PrinterCommands.Add(command);
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();

        await RingAsync(printerId, command.Id, cancellationToken);
        var result = await AwaitOutcomeAsync(command.Id, cancellationToken);

        _logger.LogInformation(
            "PrinterQueueCleared {PrinterId} {Outcome} {RemovedJobs} {RemovedLabels} UserOid={UserOid}",
            printerId,
            result.Outcome,
            result.RemovedJobs?.ToString() ?? "-",
            result.RemovedLabels?.ToString() ?? "-",
            actorId);
        return Results.Ok(result);
    }

    /// <summary>
    /// <c>Pending → Done | Failed</c> for the command of the asserted printer. <c>false</c> (409) when the command is unknown, belongs to
    /// another printer, or is no longer pending (done, failed or expired: a late result after the limit is refused).
    /// </summary>
    public async Task<bool> ReportAsync(Guid printerId, Guid commandId, bool done, int removedJobs, int removedLabels, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var query = db.PrinterCommands.Where(c => c.Id == commandId && c.PrinterId == printerId && c.Status == PrinterCommandStatus.Pending);
        var recorded = done
            ? await query.ExecuteUpdateAsync(
                set => set
                    .SetProperty(c => c.Status, PrinterCommandStatus.Done)
                    .SetProperty(c => c.RemovedJobs, removedJobs)
                    .SetProperty(c => c.RemovedLabels, removedLabels)
                    .SetProperty(c => c.CompletedAt, now),
                cancellationToken) == 1
            : await query.ExecuteUpdateAsync(
                set => set
                    .SetProperty(c => c.Status, PrinterCommandStatus.Failed)
                    .SetProperty(c => c.CompletedAt, now),
                cancellationToken) == 1;

        _logger.LogInformation(
            "PrinterCommandResult {CommandId} PrinterId={PrinterId} {Outcome} {Recorded}",
            commandId,
            printerId,
            done ? "done" : "failed",
            recorded);
        return recorded;
    }

    private async Task RingAsync(Guid printerId, Guid commandId, CancellationToken cancellationToken)
    {
        try
        {
            await relay.RingCommandAsync(printerId, commandId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "PrinterCommand {CommandId} relay failed", commandId);
            await db.PrinterCommands
                .Where(c => c.Id == commandId && c.Status == PrinterCommandStatus.Pending)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(c => c.Status, PrinterCommandStatus.Failed)
                        .SetProperty(c => c.CompletedAt, time.GetUtcNow()),
                    cancellationToken);
        }
    }

    private async Task<QueueClearResult> AwaitOutcomeAsync(Guid commandId, CancellationToken cancellationToken)
    {
        var timeout = options.Value.QueueClearTimeout;
        while (true)
        {
            var row = await db.PrinterCommands.AsNoTracking()
                .Where(c => c.Id == commandId)
                .Select(c => new { c.Status, c.CreatedAt, c.RemovedJobs, c.RemovedLabels })
                .FirstOrDefaultAsync(cancellationToken);
            if (row is null)
            {
                // Purged while waiting: nothing is known about it any more.
                return new QueueClearResult("unknown", null, null);
            }

            switch (row.Status)
            {
                case PrinterCommandStatus.Done:
                    return new QueueClearResult("done", row.RemovedJobs ?? 0, row.RemovedLabels ?? 0);
                case PrinterCommandStatus.Failed:
                    return new QueueClearResult("failed", null, null);
                case PrinterCommandStatus.Expired:
                    return new QueueClearResult("unknown", null, null);
                case PrinterCommandStatus.Pending when time.GetUtcNow() >= row.CreatedAt + timeout:
                    var now = time.GetUtcNow();
                    var expired = await db.PrinterCommands
                        .Where(c => c.Id == commandId && c.Status == PrinterCommandStatus.Pending)
                        .ExecuteUpdateAsync(
                            set => set
                                .SetProperty(c => c.Status, PrinterCommandStatus.Expired)
                                .SetProperty(c => c.CompletedAt, now),
                            cancellationToken);
                    if (expired == 1)
                    {
                        return new QueueClearResult("unknown", null, null);
                    }

                    // The connector's result won the race: read the row again.
                    continue;
            }

            await Task.Delay(PollInterval, cancellationToken);
        }
    }
}
