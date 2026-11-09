using System.Text.Json;
using Kilian.Api.History;

namespace Kilian.Import;

/// <summary>
/// The actor of every record and movement the import writes (FR-014). The constants live here and nowhere else.
/// </summary>
public static class ImportActor
{
    /// <summary>The history actor id; stored in <see cref="HistoryEntry.ActorId"/>.</summary>
    public const string Id = "legacy-import";

    /// <summary>The history actor display name; stored in <see cref="HistoryEntry.ActorName"/>.</summary>
    public const string Name = "Datenübernahme";

    /// <summary>
    /// Creates one history entry of the import, with the changes serialised like the API does.
    /// </summary>
    /// <param name="entityType">The kind of item the entry is about.</param>
    /// <param name="entityId">The id of the item.</param>
    /// <param name="historyEvent">The event, for example <see cref="HistoryEvent.Created"/>.</param>
    /// <param name="changes">The attribute changes.</param>
    /// <param name="occurredAt">The time of the import action.</param>
    /// <returns>The entry, not yet added to a context.</returns>
    public static HistoryEntry NewEntry(
        HistoryEntityType entityType,
        Guid entityId,
        HistoryEvent historyEvent,
        IReadOnlyList<HistoryChange> changes,
        DateTimeOffset occurredAt) => new()
        {
            EntityType = entityType,
            EntityId = entityId,
            Event = historyEvent,
            OccurredAt = occurredAt,
            ActorId = Id,
            ActorName = Name,
            Changes = JsonSerializer.Serialize(changes, HistoryEndpoints.Json),
        };
}
