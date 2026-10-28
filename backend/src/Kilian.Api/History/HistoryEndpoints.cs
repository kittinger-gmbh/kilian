using System.Text.Json;
using Kilian.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.History;

/// <summary>The handlers every kind shares: <c>GET …/{id}/history</c> and the created / last-changed stamps.</summary>
public static class HistoryEndpoints
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>All entries of one item, newest first. 404 only when the id has no entries; works for deleted items too.</summary>
    public static async Task<IResult> GetHistory(
        HistoryEntityType type,
        Guid id,
        KilianDbContext db,
        CancellationToken cancellationToken)
    {
        var rows = await db.HistoryEntries.AsNoTracking()
            .Where(e => e.EntityType == type && e.EntityId == id)
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return Hosting.Preconditions.NotFound();
        }

        return Results.Ok(rows.Select(e => new HistoryEntryResponse(
            e.Id,
            e.Event,
            e.OccurredAt,
            e.ActorName,
            e.CausedById is { } causedBy ? new CausedBy(causedBy, e.CausedByName ?? string.Empty) : null,
            JsonSerializer.Deserialize<List<HistoryChange>>(e.Changes, Json) ?? [])));
    }

    /// <summary>
    /// The oldest and the newest entry of one item as stamps (uses the <c>(EntityType, EntityId, OccurredAt, Id)</c> index).
    /// <paramref name="showActor"/> is true for callers holding the kind's <c>manage</c> permission; others get no <c>by</c>.
    /// </summary>
    public static async Task<(ChangeStamp Created, ChangeStamp LastChanged)> ReadStamps(
        KilianDbContext db,
        HistoryEntityType type,
        Guid id,
        bool showActor,
        CancellationToken cancellationToken)
    {
        var entries = db.HistoryEntries.AsNoTracking().Where(e => e.EntityType == type && e.EntityId == id);
        var oldest = await entries.OrderBy(e => e.OccurredAt).ThenBy(e => e.Id)
            .Select(e => new { e.OccurredAt, e.ActorName }).FirstOrDefaultAsync(cancellationToken);
        var newest = await entries.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .Select(e => new { e.OccurredAt, e.ActorName }).FirstOrDefaultAsync(cancellationToken);

        // Every item has a Created entry; the fallback only guards against rows inserted behind the API's back.
        ChangeStamp Stamp(DateTimeOffset? at, string? by) => new(at ?? DateTimeOffset.UnixEpoch, showActor ? by : null);

        return (Stamp(oldest?.OccurredAt, oldest?.ActorName), Stamp(newest?.OccurredAt, newest?.ActorName));
    }
}
