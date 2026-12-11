using System.Text.Json.Nodes;
using Kilian.Api.Customers;
using Kilian.Api.History;

namespace Kilian.Api.UnitTests.Customers;

// Feature 015, US5 (T090, R7, FR-044, FR-045): the history scrubber removes the personal changes of an entry on anonymisation and keeps
// everything else. Written before the scrubber (T099): these tests fail with NotImplementedException until then.
public sealed class CustomerHistoryScrubberTests
{
    private static readonly Guid CustomerId = Guid.Parse("0196f2a4-1111-7000-8000-000000000001");
    private static readonly DateTimeOffset OccurredAt = new(2026, 5, 4, 10, 30, 0, TimeSpan.Zero);

    private static HistoryEntry Entry(HistoryEvent historyEvent, string changes) => new()
    {
        EntityType = HistoryEntityType.Customer,
        EntityId = CustomerId,
        Event = historyEvent,
        OccurredAt = OccurredAt,
        ActorId = "oid-admin",
        ActorName = "Berta Admin",
        Changes = changes,
    };

    private static JsonArray FieldsOf(HistoryEntry entry) => JsonNode.Parse(entry.Changes)!.AsArray();

    private static IEnumerable<string> FieldNames(HistoryEntry entry) =>
        FieldsOf(entry).Select(change => change!["field"]!.GetValue<string>());

    [Theory]
    [InlineData("firstName")]
    [InlineData("lastName")]
    [InlineData("street")]
    [InlineData("houseNumber")]
    [InlineData("plz")]
    [InlineData("place")]
    [InlineData("email")]
    [InlineData("phone")]
    [InlineData("cardNumber")]
    public void Scrub_RemovesEveryPersonalField(string field)
    {
        var entry = Entry(HistoryEvent.Changed, $"[{{\"field\":\"{field}\",\"old\":\"alt\",\"new\":\"neu\"}}]");

        var scrubbed = CustomerHistory.Scrub(entry);

        Assert.Empty(FieldNames(scrubbed));
    }

    [Fact]
    public void Scrub_KeepsDiscountLevelAndStatus_WithTheirJsonValues()
    {
        var entry = Entry(
            HistoryEvent.Changed,
            "[{\"field\":\"firstName\",\"old\":\"Anna\",\"new\":\"Berta\"}," +
            "{\"field\":\"discountLevel\",\"old\":null,\"new\":{\"id\":\"0196f2a4-2222-7000-8000-000000000002\",\"name\":\"Stammkunde\",\"percent\":5.0}}," +
            "{\"field\":\"status\",\"old\":\"active\",\"new\":\"deactivated\"}]");

        var scrubbed = CustomerHistory.Scrub(entry);

        Assert.Equal(["discountLevel", "status"], FieldNames(scrubbed));
        var level = FieldsOf(scrubbed)[0]!["new"]!.AsObject();
        Assert.Equal("Stammkunde", level["name"]!.GetValue<string>());
        Assert.Equal(5m, level["percent"]!.GetValue<decimal>());
        Assert.Equal("deactivated", FieldsOf(scrubbed)[1]!["new"]!.GetValue<string>());
    }

    [Fact]
    public void Scrub_RemovesOnlyThePersonalChanges_OfAMixedEntry()
    {
        var entry = Entry(
            HistoryEvent.Changed,
            "[{\"field\":\"lastName\",\"old\":\"Muster\",\"new\":\"Neu\"}," +
            "{\"field\":\"status\",\"old\":\"active\",\"new\":\"active\"}," +
            "{\"field\":\"email\",\"old\":\"a@example.test\",\"new\":null}]");

        var scrubbed = CustomerHistory.Scrub(entry);

        Assert.Equal(["status"], FieldNames(scrubbed));
    }

    [Fact]
    public void Scrub_KeepsEventTimeAndActor()
    {
        var entry = Entry(HistoryEvent.Created, "[{\"field\":\"firstName\",\"old\":null,\"new\":\"Anna\"}]");

        var scrubbed = CustomerHistory.Scrub(entry);

        Assert.Equal(HistoryEvent.Created, scrubbed.Event);
        Assert.Equal(OccurredAt, scrubbed.OccurredAt);
        Assert.Equal("oid-admin", scrubbed.ActorId);
        Assert.Equal("Berta Admin", scrubbed.ActorName);
        Assert.Equal(HistoryEntityType.Customer, scrubbed.EntityType);
        Assert.Equal(CustomerId, scrubbed.EntityId);
    }

    [Fact]
    public void Scrub_KeepsAnEntryWithoutChanges_AsAnEntryWithAnEmptyList()
    {
        var entry = Entry(HistoryEvent.Deactivated, "[]");

        var scrubbed = CustomerHistory.Scrub(entry);

        Assert.Equal(HistoryEvent.Deactivated, scrubbed.Event);
        Assert.Empty(FieldsOf(scrubbed));
    }

    [Fact]
    public void Scrub_LeavesTheOriginalEntryUnchanged()
    {
        const string changes = "[{\"field\":\"plz\",\"old\":\"6020\",\"new\":\"6021\"}]";
        var entry = Entry(HistoryEvent.Changed, changes);

        _ = CustomerHistory.Scrub(entry);

        Assert.Equal(changes, entry.Changes);
    }
}
