using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Kilian.Api.Hosting;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Fiscal;

/// <summary>The outcome of <see cref="FiscalExportService.MarkDoneAsync"/>: a refusal, or the new record.</summary>
internal sealed record FiscalExportRequest(IResult? Refusal, FiscalExportResponse? Export);

/// <summary>
/// The DEP export, variant B (feature 012, T125; research R9, R26, spec FR-052/FR-053): the fiskaltrust cloud API cannot serve the DEP-7 journal (spike S1), so the Admin makes the export in the
/// fiskaltrust portal and KILIAN only records it (<see cref="FiscalExportStatus.ExternalPortal"/>: period, person, time, no content). The record resets the quarterly reminder.
/// </summary>
public sealed class FiscalExportService(KilianDbContext db, TimeProvider time, ILogger<FiscalExportService> logger)
{
    /// <summary>The longest period of one export, inclusive of both days (data-model <c>FiscalExports</c>).</summary>
    public const int MaxDays = 400;

    /// <summary>Records that the Admin exported the DEP of the register for <paramref name="from"/> to <paramref name="to"/> from the fiskaltrust portal.</summary>
    internal async Task<FiscalExportRequest> MarkDoneAsync(Guid registerId, DateOnly from, DateOnly to, CurrentUser actor, CancellationToken cancellationToken)
    {
        var register = await db.Registers.AsNoTracking().Where(r => r.Id == registerId).Select(r => new { r.FiscalQueueId }).FirstOrDefaultAsync(cancellationToken);
        if (register is null)
        {
            return new FiscalExportRequest(Preconditions.NotFound(), null);
        }

        if (register.FiscalQueueId is null)
        {
            return new FiscalExportRequest(FiscalRefusal.Of(Pos.PosRefusal.NotFiscalized), null);
        }

        if (to.DayNumber - from.DayNumber + 1 > MaxDays)
        {
            return new FiscalExportRequest(FiscalRefusal.Of(FiscalRefusal.ExportRange, new Dictionary<string, object?> { ["maxDays"] = MaxDays }), null);
        }

        var now = time.GetUtcNow();
        var name = actor.DisplayName.Length > 200 ? actor.DisplayName[..200] : actor.DisplayName;
        var export = new FiscalExport
        {
            RegisterId = registerId,
            From = from,
            To = to,
            Status = FiscalExportStatus.ExternalPortal,
            RequestedAt = now,
            RequestedById = Guid.TryParse(actor.Id, out var actorId) ? actorId : Guid.Empty,
            RequestedByName = name,
            CompletedAt = now,
        };
        db.FiscalExports.Add(export);
        db.HistoryEntries.Add(new HistoryEntry
        {
            EntityType = HistoryEntityType.Register,
            EntityId = registerId,
            Event = HistoryEvent.Changed,
            OccurredAt = now,
            ActorId = actor.Id,
            ActorName = actor.DisplayName,
            Changes = JsonSerializer.Serialize(
                HistoryChange.Changed(
                    new (string, JsonNode?)[] { ("depExport", null) },
                    new (string, JsonNode?)[] { ("depExport", JsonValue.Create(string.Create(CultureInfo.InvariantCulture, $"{from:yyyy-MM-dd} – {to:yyyy-MM-dd}"))) }),
                HistoryEndpoints.Json),
        });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();

        logger.LogInformation("FiscalExport {ExportId} {Register} marked done", export.Id, registerId);
        return new FiscalExportRequest(null, ToResponse(export));
    }

    /// <summary>The wire value of a status.</summary>
    internal static string StatusName(FiscalExportStatus status) => status switch
    {
        FiscalExportStatus.Ready => "ready",
        FiscalExportStatus.Failed => "failed",
        FiscalExportStatus.ExternalPortal => "externalPortal",
        _ => "requested",
    };

    private static FiscalExportResponse ToResponse(FiscalExport e) => new(
        e.Id,
        e.From,
        e.To,
        StatusName(e.Status),
        e.RequestedAt is { } at ? new FiscalStampResponse(at, e.RequestedByName ?? string.Empty) : null,
        e.CompletedAt,
        false,
        e.FailureReason);
}
