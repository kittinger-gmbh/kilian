using System.Text.Json;
using Kilian.Api.Auth;
using Kilian.Api.History;

namespace Kilian.Api.Data;

/// <summary>Builds history entries and adds them to the context; the one place that fills a <see cref="HistoryEntry"/>.</summary>
public static class HistoryWriter
{
    /// <summary>Creates the entry for the signed-in user and adds it to the context. A <c>null</c> <paramref name="changes"/> is stored as <c>[]</c>.</summary>
    public static HistoryEntry Add(
        KilianDbContext db,
        HistoryEntityType entityType,
        Guid entityId,
        HistoryEvent historyEvent,
        CurrentUser actor,
        DateTimeOffset occurredAt,
        IReadOnlyList<HistoryChange>? changes,
        Guid? causedById = null,
        string? causedByName = null) =>
        Add(db, entityType, entityId, historyEvent, actor.Id, actor.DisplayName, occurredAt, changes, causedById, causedByName);

    /// <summary>Creates the entry for an explicit actor (for example a system actor) and adds it to the context.</summary>
    public static HistoryEntry Add(
        KilianDbContext db,
        HistoryEntityType entityType,
        Guid entityId,
        HistoryEvent historyEvent,
        string actorId,
        string actorName,
        DateTimeOffset occurredAt,
        IReadOnlyList<HistoryChange>? changes,
        Guid? causedById = null,
        string? causedByName = null)
    {
        var entry = Create(entityType, entityId, historyEvent, actorId, actorName, occurredAt, changes, causedById, causedByName);
        db.HistoryEntries.Add(entry);
        return entry;
    }

    /// <summary>Creates the entry for the signed-in user without adding it to a context.</summary>
    public static HistoryEntry Create(
        HistoryEntityType entityType,
        Guid entityId,
        HistoryEvent historyEvent,
        CurrentUser actor,
        DateTimeOffset occurredAt,
        IReadOnlyList<HistoryChange>? changes,
        Guid? causedById = null,
        string? causedByName = null) =>
        Create(entityType, entityId, historyEvent, actor.Id, actor.DisplayName, occurredAt, changes, causedById, causedByName);

    /// <summary>Creates the entry for an explicit actor without adding it to a context.</summary>
    public static HistoryEntry Create(
        HistoryEntityType entityType,
        Guid entityId,
        HistoryEvent historyEvent,
        string actorId,
        string actorName,
        DateTimeOffset occurredAt,
        IReadOnlyList<HistoryChange>? changes,
        Guid? causedById = null,
        string? causedByName = null) => new()
        {
            EntityType = entityType,
            EntityId = entityId,
            Event = historyEvent,
            OccurredAt = occurredAt,
            ActorId = actorId,
            ActorName = actorName,
            CausedById = causedById,
            CausedByName = causedByName,
            Changes = JsonSerializer.Serialize(changes ?? [], HistoryEndpoints.Json),
        };
}
