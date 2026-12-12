using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.Data;
using Kilian.Api.History;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Stock;

/// <summary>
/// Writes a saved draft document to the tracked movement and its history entry (research R8): the diff is applied removals first,
/// and the change is added to the history or merged into the caller's open entry.
/// </summary>
internal static class MovementWriter
{
    /// <summary>
    /// Adds the changes as a new <c>Changed</c> entry, or merges them into the person's open one (research R8). An entry that the merge
    /// leaves empty (everything is back at its old value) is removed.
    /// </summary>
    internal static async Task RecordChange(
        KilianDbContext db,
        Guid id,
        CurrentUser actor,
        DateTimeOffset now,
        IReadOnlyList<HistoryChange> changes,
        CancellationToken cancellationToken)
    {
        var newest = await db.HistoryEntries
            .Where(e => e.EntityType == HistoryEntityType.StockMovement && e.EntityId == id)
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (!MovementHistory.CanMerge(newest, actor.Id, now))
        {
            HistoryWriter.Add(db, HistoryEntityType.StockMovement, id, HistoryEvent.Changed, actor, now, changes);
            return;
        }

        var existing = JsonSerializer.Deserialize<List<HistoryChange>>(newest!.Changes, HistoryEndpoints.Json) ?? [];
        var merged = MovementHistory.Merge(existing, changes);
        if (merged.Count == 0)
        {
            db.HistoryEntries.Remove(newest);
            return;
        }

        newest.Changes = JsonSerializer.Serialize(merged, HistoryEndpoints.Json);
        newest.OccurredAt = now;
    }

    /// <summary>
    /// Writes the diff to the tracked movement (whose lines, counts and locations are loaded; a new movement is empty). Removals are
    /// saved first, so a line that is removed and added again with another id never meets the unique index on article and location.
    /// The rest is saved by the caller together with the movement row and the history.
    /// </summary>
    internal static async Task Apply(
        KilianDbContext db,
        StockMovement movement,
        MovementDocument document,
        MovementDiff diff,
        MovementNames names,
        CancellationToken cancellationToken)
    {
        // Phase 1: everything that frees a unique key.
        var removedAnything = false;
        foreach (var line in diff.Removed)
        {
            movement.Lines.Remove(line);
            db.StockMovementLines.Remove(line);
            removedAnything = true;
        }

        foreach (var change in diff.Changed)
        {
            var wanted = change.Updated.Counts.Select(c => c.LocationId).ToHashSet();
            foreach (var count in change.Stored.Counts.Where(c => !wanted.Contains(c.LocationId)).ToList())
            {
                change.Stored.Counts.Remove(count);
                db.StockMovementLineCounts.Remove(count);
                removedAnything = true;
            }
        }

        var wantedLocations = document.LocationIds.ToHashSet();
        foreach (var location in movement.Locations.Where(l => !wantedLocations.Contains(l.LocationId)).ToList())
        {
            movement.Locations.Remove(location);
            db.StockMovementLocations.Remove(location);
            removedAnything = true;
        }

        if (removedAnything && db.Entry(movement).State != EntityState.Added)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        // Phase 2: header, locations, then lines.
        if (diff.Header.Vendor)
        {
            movement.VendorId = document.VendorId;
        }

        if (diff.Header.Reason)
        {
            movement.ReasonId = document.ReasonId;
        }

        if (diff.Header.Source)
        {
            movement.SourceLocationId = document.SourceLocationId;
        }

        if (diff.Header.Destination)
        {
            movement.DestinationLocationId = document.DestinationLocationId;
        }

        for (var i = 0; i < document.LocationIds.Count; i++)
        {
            var locationId = document.LocationIds[i];
            if (movement.Locations.FirstOrDefault(l => l.LocationId == locationId) is { } existing)
            {
                existing.Position = (byte)i;
            }
            else
            {
                movement.Locations.Add(new StockMovementLocation { MovementId = movement.Id, LocationId = locationId, Position = (byte)i });
            }
        }

        foreach (var line in movement.Lines)
        {
            if (diff.Positions.TryGetValue(line.Id, out var position))
            {
                line.Position = position;
            }
        }

        foreach (var change in diff.Changed)
        {
            var stored = change.Stored;
            var updated = change.Updated;
            stored.ArticleName = names.Articles.GetValueOrDefault(updated.ArticleId, stored.ArticleName);
            stored.Quantity = updated.Quantity;
            stored.EnteredAs = updated.EnteredAs;
            stored.BaseStock = updated.BaseStock;
            foreach (var count in updated.Counts)
            {
                if (stored.Counts.FirstOrDefault(c => c.LocationId == count.LocationId) is { } existing)
                {
                    existing.Quantity = count.Quantity;
                }
                else
                {
                    stored.Counts.Add(new StockMovementLineCount { LineId = stored.Id, LocationId = count.LocationId, Quantity = count.Quantity });
                }
            }
        }

        foreach (var line in diff.Added)
        {
            movement.Lines.Add(new StockMovementLine
            {
                Id = line.Id,
                MovementId = movement.Id,
                Position = diff.Positions[line.Id],
                ArticleId = line.ArticleId,
                ArticleName = names.Articles.GetValueOrDefault(line.ArticleId, string.Empty),
                LocationId = line.LocationId,
                Quantity = line.Quantity,
                EnteredAs = line.EnteredAs,
                BaseStock = line.BaseStock,
                Counts = line.Counts.Select(c => new StockMovementLineCount { LineId = line.Id, LocationId = c.LocationId, Quantity = c.Quantity }).ToList(),
            });
        }
    }
}
