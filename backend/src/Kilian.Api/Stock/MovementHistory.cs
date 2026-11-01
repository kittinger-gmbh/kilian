using System.Text.Json.Nodes;
using Kilian.Api.History;

namespace Kilian.Api.Stock;

/// <summary>An item as the history shows it: id and the name at that time.</summary>
public sealed record NamedRef(Guid Id, string Name)
{
    public JsonNode ToJson() => new JsonObject { ["id"] = Id.ToString(), ["name"] = Name };
}

/// <summary>
/// The names of the vendors, locations, reasons and articles a history entry refers to. A missing id yields an empty name; the
/// endpoints load every id they pass in.
/// </summary>
public sealed class MovementNames
{
    public Dictionary<Guid, string> Vendors { get; } = [];

    public Dictionary<Guid, string> Locations { get; } = [];

    public Dictionary<Guid, string> Reasons { get; } = [];

    public Dictionary<Guid, string> Articles { get; } = [];

    public NamedRef? Vendor(Guid? id) => Ref(Vendors, id);

    public NamedRef? Location(Guid? id) => Ref(Locations, id);

    public NamedRef? Reason(Guid? id) => Ref(Reasons, id);

    public NamedRef? Article(Guid? id) => Ref(Articles, id);

    private static NamedRef? Ref(Dictionary<Guid, string> names, Guid? id) =>
        id is { } value ? new NamedRef(value, names.GetValueOrDefault(value, string.Empty)) : null;
}

/// <summary>The header fields that the history tracks (data-model "History"); the fields a type does not use stay empty.</summary>
public sealed record MovementHeader(
    NamedRef? Reason,
    NamedRef? Vendor,
    IReadOnlyList<NamedRef> Locations,
    NamedRef? Source,
    NamedRef? Destination,
    MovementRef? Reverts);

/// <summary>
/// The history changes of a movement (data-model "History", research R8): <c>Created</c> with the header, <c>Changed</c> with the header
/// fields that differ and one <c>line</c> change per line added, removed or changed (old and new as snapshots), <c>Deleted</c> with the
/// draft's lines as old values, and the coalescing of saves within 60 seconds.
/// </summary>
public static class MovementHistory
{
    /// <summary>A save merges into the person's newest <c>Changed</c> entry when it is younger than this.</summary>
    public static readonly TimeSpan CoalesceWindow = TimeSpan.FromSeconds(60);

    public static MovementHeader HeaderOf(StockMovement movement, MovementNames names) =>
        new(
            names.Reason(movement.ReasonId),
            names.Vendor(movement.VendorId),
            movement.Locations.OrderBy(l => l.Position).Select(l => names.Location(l.LocationId)!).ToList(),
            names.Location(movement.SourceLocationId),
            names.Location(movement.DestinationLocationId),
            null);

    /// <summary>The header after a save: what the document sets; the reason of a delivery or transfer is set by the server and stays.</summary>
    public static MovementHeader HeaderAfter(StockMovement movement, MovementDocument document, MovementNames names) =>
        new(
            names.Reason(document.Type == MovementType.Correction && movement.RevertsMovementId is null ? document.ReasonId : movement.ReasonId),
            names.Vendor(document.VendorId),
            document.LocationIds.Select(id => names.Location(id)!).ToList(),
            names.Location(document.SourceLocationId),
            names.Location(document.DestinationLocationId),
            null);

    /// <summary><c>Created</c>: every header field that has a value, with Old = null, then the lines the first save already carries.</summary>
    public static IReadOnlyList<HistoryChange> Created(MovementType type, MovementHeader header, IEnumerable<DocumentLine> lines, MovementNames names)
    {
        var changes = new List<HistoryChange>();
        AddIfSet(changes, "vendor", header.Vendor?.ToJson());
        AddIfSet(changes, "locations", header.Locations.Count > 0 ? ToArray(header.Locations) : null);
        AddIfSet(changes, "sourceLocation", header.Source?.ToJson());
        AddIfSet(changes, "destinationLocation", header.Destination?.ToJson());
        AddIfSet(changes, "reason", header.Reason?.ToJson());
        AddIfSet(
            changes,
            "reverts",
            header.Reverts is { } reverts
                ? new JsonObject { ["id"] = reverts.Id.ToString(), ["type"] = reverts.Type, ["createdAt"] = JsonValue.Create(reverts.CreatedAt) }
                : null);
        var order = header.Locations.Select(l => l.Id).ToList();
        changes.AddRange(lines.Select(line => new HistoryChange("line", null, Snapshot(type, line, names, order))));
        return changes;
    }

    /// <summary>
    /// <c>Changed</c>: the header fields that differ in the order vendor, locations, source, destination, reason, then the removed,
    /// changed and added lines. Empty when nothing the history records changed.
    /// </summary>
    public static IReadOnlyList<HistoryChange> Changed(
        MovementType type,
        MovementHeader before,
        MovementHeader after,
        MovementDiff diff,
        MovementNames names)
    {
        var changes = new List<HistoryChange>();
        if (diff.Header.Vendor)
        {
            changes.Add(new HistoryChange("vendor", before.Vendor?.ToJson(), after.Vendor?.ToJson()));
        }

        if (diff.Header.Locations)
        {
            changes.Add(new HistoryChange("locations", ToArray(before.Locations), ToArray(after.Locations)));
        }

        if (diff.Header.Source)
        {
            changes.Add(new HistoryChange("sourceLocation", before.Source?.ToJson(), after.Source?.ToJson()));
        }

        if (diff.Header.Destination)
        {
            changes.Add(new HistoryChange("destinationLocation", before.Destination?.ToJson(), after.Destination?.ToJson()));
        }

        if (diff.Header.Reason)
        {
            changes.Add(new HistoryChange("reason", before.Reason?.ToJson(), after.Reason?.ToJson()));
        }

        var oldOrder = before.Locations.Select(l => l.Id).ToList();
        var newOrder = after.Locations.Select(l => l.Id).ToList();
        changes.AddRange(diff.Removed.Select(line => new HistoryChange("line", Snapshot(type, line, names, oldOrder), null)));
        changes.AddRange(diff.Changed.Select(change => new HistoryChange(
            "line",
            Snapshot(type, change.Stored, names, oldOrder),
            Snapshot(type, change.Updated, names, newOrder))));
        changes.AddRange(diff.Added.Select(line => new HistoryChange("line", null, Snapshot(type, line, names, newOrder))));
        return changes;
    }

    /// <summary><c>Deleted</c> (shown as "Verworfen"): the draft's lines as old values.</summary>
    public static IReadOnlyList<HistoryChange> Deleted(StockMovement movement, MovementNames names)
    {
        var order = movement.Locations.OrderBy(l => l.Position).Select(l => l.LocationId).ToList();
        return movement.Lines.OrderBy(l => l.Position)
            .Select(line => new HistoryChange("line", Snapshot(movement.Type, line, names, order), null))
            .ToList();
    }

    /// <summary>
    /// Whether a save by <paramref name="actorId"/> at <paramref name="now"/> merges into <paramref name="newest"/>, the newest history
    /// entry of the movement: only the person's own <c>Changed</c> entry, younger than <see cref="CoalesceWindow"/>.
    /// </summary>
    public static bool CanMerge(HistoryEntry? newest, string actorId, DateTimeOffset now) =>
        newest is { Event: HistoryEvent.Changed } entry
        && entry.ActorId == actorId
        && now - entry.OccurredAt < CoalesceWindow;

    /// <summary>
    /// Merges the changes of a save into the changes of the open entry: the old value is the entry's, the new value the save's, and a
    /// field or line that is back at its old value disappears. Lines are matched by article and location (unique in a movement), so a
    /// line added and removed again leaves no trace.
    /// </summary>
    public static IReadOnlyList<HistoryChange> Merge(IReadOnlyList<HistoryChange> existing, IReadOnlyList<HistoryChange> incoming)
    {
        var result = existing.ToList();
        foreach (var change in incoming)
        {
            if (change.Field != "line")
            {
                var index = result.FindIndex(r => r.Field == change.Field);
                if (index < 0)
                {
                    result.Add(change);
                }
                else
                {
                    result[index] = result[index] with { New = change.New?.DeepClone() };
                }

                continue;
            }

            var chained = change.Old is { } old
                ? result.FindIndex(r => r.Field == "line" && r.New is { } current && SameLine(current, old))
                : result.FindIndex(r => r.Field == "line" && r.New is null && r.Old is { } removed && SameLine(removed, change.New!));
            if (chained < 0)
            {
                result.Add(change);
            }
            else
            {
                result[chained] = result[chained] with { New = change.New?.DeepClone() };
            }
        }

        return result.Where(r => !JsonNode.DeepEquals(r.Old, r.New)).ToList();
    }

    private static bool SameLine(JsonNode a, JsonNode b) => LineKey(a) == LineKey(b);

    private static string LineKey(JsonNode snapshot) =>
        (snapshot["article"]?["id"]?.ToString() ?? "") + "/" + (snapshot["location"]?["id"]?.ToString() ?? "");

    private static void AddIfSet(List<HistoryChange> changes, string field, JsonNode? value)
    {
        if (value is not null)
        {
            changes.Add(new HistoryChange(field, null, value));
        }
    }

    private static JsonArray ToArray(IEnumerable<NamedRef> refs) => new(refs.Select(r => r.ToJson()).ToArray());

    private static JsonNode Snapshot(MovementType type, StockMovementLine line, MovementNames names, IReadOnlyList<Guid> locationOrder) =>
        Snapshot(
            type,
            line.ArticleId is { } articleId ? new NamedRef(articleId, line.ArticleName) : null,
            names.Location(line.LocationId),
            line.Quantity,
            line.EnteredAs,
            line.Counts.Select(c => (c.LocationId, c.Quantity)),
            names,
            locationOrder);

    private static JsonNode Snapshot(MovementType type, DocumentLine line, MovementNames names, IReadOnlyList<Guid> locationOrder) =>
        Snapshot(
            type,
            names.Article(line.ArticleId),
            names.Location(line.LocationId),
            line.Quantity,
            line.EnteredAs,
            line.Counts.Select(c => (c.LocationId, c.Quantity)),
            names,
            locationOrder);

    /// <summary>
    /// <c>{article, location?, quantity?, counts?, enteredAs?}</c>. Deliveries always carry <c>counts</c> (in the order of the
    /// delivery's locations, possibly empty); the other keys appear when the line has a value for them.
    /// </summary>
    private static JsonNode Snapshot(
        MovementType type,
        NamedRef? article,
        NamedRef? location,
        decimal? quantity,
        EnteredAs? enteredAs,
        IEnumerable<(Guid Location, decimal Quantity)> counts,
        MovementNames names,
        IReadOnlyList<Guid> locationOrder)
    {
        var snapshot = new JsonObject { ["article"] = article?.ToJson() };
        if (location is not null)
        {
            snapshot["location"] = location.ToJson();
        }

        if (quantity is { } value)
        {
            snapshot["quantity"] = Number(value);
        }

        if (type == MovementType.Delivery)
        {
            snapshot["counts"] = new JsonArray(counts
                .OrderBy(c => OrderOf(locationOrder, c.Location))
                .Select(c => (JsonNode)new JsonObject { ["location"] = names.Location(c.Location)!.ToJson(), ["quantity"] = Number(c.Quantity) })
                .ToArray());
        }

        if (enteredAs is { } entered)
        {
            snapshot["enteredAs"] = entered == EnteredAs.Change ? "change" : "newCount";
        }

        return snapshot;
    }

    private static int OrderOf(IReadOnlyList<Guid> order, Guid location)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i] == location)
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    /// <summary>The number without trailing zeros, so 2.500 and 2.5 are the same value in the history.</summary>
    private static JsonNode Number(decimal value) => JsonValue.Create(value / 1.0000000000000000000000000000m)!;
}
