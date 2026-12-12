using System.Text.Json.Nodes;
using Kilian.Api.DiscountLevels;
using Kilian.Api.History;

namespace Kilian.Api.Customers;

/// <summary>
/// Builds the <see cref="HistoryEntry.Changes"/> payload per customer event (data-model.md "HistoryEntries"). Personal fields:
/// <c>firstName</c>, <c>lastName</c>, <c>street</c>, <c>houseNumber</c>, <c>plz</c>, <c>place</c>, <c>email</c>, <c>phone</c>,
/// <c>cardNumber</c> (removed on anonymisation, FR-045); non-personal: <c>discountLevel</c> (a <c>{id, name, percent}</c> snapshot) and
/// <c>status</c> (kept).
/// </summary>
public static class CustomerHistory
{
    /// <summary>The fields that hold personal data and are wiped from the history on anonymisation.</summary>
    public static readonly IReadOnlySet<string> PersonalFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "firstName", "lastName", "street", "houseNumber", "plz", "place", "email", "phone", "cardNumber",
    };

    public static IReadOnlyList<HistoryChange> Created(Customer customer, DiscountLevel? level) => HistoryChange.Created(Snapshot(customer, level));

    /// <summary>The fields an update may change; the card number and the status never differ here, so they are never listed.</summary>
    public static IReadOnlyList<HistoryChange> Changed(Customer before, DiscountLevel? levelBefore, Customer after, DiscountLevel? levelAfter) =>
        HistoryChange.Changed(Snapshot(before, levelBefore), Snapshot(after, levelAfter));

    /// <summary>Tracked attributes in display order, as JSON values of their natural type.</summary>
    private static (string Field, JsonNode? Value)[] Snapshot(Customer customer, DiscountLevel? level) =>
    [
        ("firstName", JsonValue.Create(customer.FirstName)),
        ("lastName", JsonValue.Create(customer.LastName)),
        ("street", JsonValue.Create(customer.Street)),
        ("houseNumber", JsonValue.Create(customer.HouseNumber)),
        ("plz", JsonValue.Create(customer.Plz)),
        ("place", JsonValue.Create(customer.Place)),
        ("email", JsonValue.Create(customer.Email)),
        ("phone", JsonValue.Create(customer.Phone)),
        ("cardNumber", JsonValue.Create(customer.CardEan)),
        ("discountLevel", level is null ? null : new JsonObject { ["id"] = level.Id, ["name"] = level.Name, ["percent"] = level.Percent }),
        ("status", JsonValue.Create(StatusName(customer.Status))),
    ];

    /// <summary>
    /// Feature 015 US5 (T099, R7): a copy of the entry without the personal changes; the event, time, actor and the other changes are kept.
    /// An entry whose changes are all personal stays, with an empty change list. The original entry is not modified.
    /// </summary>
    public static HistoryEntry Scrub(HistoryEntry entry)
    {
        var kept = new JsonArray();
        if (JsonNode.Parse(entry.Changes) is JsonArray changes)
        {
            foreach (var change in changes)
            {
                var field = change?["field"]?.GetValue<string>();
                if (field is null || !PersonalFields.Contains(field))
                {
                    kept.Add(change?.DeepClone());
                }
            }
        }

        return new HistoryEntry
        {
            Id = entry.Id,
            EntityType = entry.EntityType,
            EntityId = entry.EntityId,
            Event = entry.Event,
            OccurredAt = entry.OccurredAt,
            ActorId = entry.ActorId,
            ActorName = entry.ActorName,
            CausedById = entry.CausedById,
            CausedByName = entry.CausedByName,
            Changes = kept.ToJsonString(),
        };
    }

    public static string StatusName(CustomerStatus status) => status switch
    {
        CustomerStatus.Active => "active",
        CustomerStatus.Deactivated => "deactivated",
        _ => "anonymised",
    };
}
