using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.History;
using Kilian.Api.Vendors;

namespace Kilian.Api.UnitTests.History;

// Assumed API (implemented by T013):
//   public sealed record HistoryChange(string Field, JsonNode? Old, JsonNode? New)
//   {
//       public static IReadOnlyList<HistoryChange> Created(IReadOnlyList<(string Field, JsonNode? Value)> after)
//       public static IReadOnlyList<HistoryChange> Deleted(IReadOnlyList<(string Field, JsonNode? Value)> before)
//       public static IReadOnlyList<HistoryChange> Changed(
//           IReadOnlyList<(string Field, JsonNode? Value)> before, IReadOnlyList<(string Field, JsonNode? Value)> after)
//   }
// Snapshots are lists of (field, value) in display order. Created lists every field with Old = null, Deleted
// every field with New = null, Changed only the fields whose value differs (matched by field name); no
// difference yields an empty list. Values keep their JSON type. Vendor entries keep their 002 shape
// (VendorHistoryTests stays green; the vendor cases are repeated below against the shared helper).
public sealed class HistoryChangeTests
{
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web);

    private static (string Field, JsonNode? Value)[] Snapshot(string name, decimal percentage, bool active, JsonNode? extra = null) =>
    [
        ("name", JsonValue.Create(name)),
        ("percentage", JsonValue.Create(percentage)),
        ("isActive", JsonValue.Create(active)),
        ("taxRate", extra),
    ];

    private static JsonElement Wire(IReadOnlyList<HistoryChange> changes) =>
        JsonDocument.Parse(JsonSerializer.Serialize(changes, WireOptions)).RootElement.Clone();

    private static string[] Fields(JsonElement changes) =>
        changes.EnumerateArray().Select(c => c.GetProperty("field").GetString()!).ToArray();

    [Fact]
    public void Created_ListsEveryFieldWithoutOldValue()
    {
        var changes = Wire(HistoryChange.Created(Snapshot("Erlöse", 20.5m, true)));

        Assert.Equal(["name", "percentage", "isActive", "taxRate"], Fields(changes));
        foreach (var change in changes.EnumerateArray())
        {
            Assert.Equal(JsonValueKind.Null, change.GetProperty("old").ValueKind);
        }
    }

    [Fact]
    public void Deleted_ListsEveryFieldWithoutNewValue()
    {
        var changes = Wire(HistoryChange.Deleted(Snapshot("Erlöse", 20.5m, false)));

        Assert.Equal(["name", "percentage", "isActive", "taxRate"], Fields(changes));
        foreach (var change in changes.EnumerateArray())
        {
            Assert.Equal(JsonValueKind.Null, change.GetProperty("new").ValueKind);
        }
        Assert.Equal(JsonValueKind.False, changes[2].GetProperty("old").ValueKind);
    }

    [Fact]
    public void Changed_ListsOnlyDifferingFields()
    {
        var before = Snapshot("Erlöse", 20m, true);
        var after = Snapshot("Erlöse neu", 20m, true);

        var changes = Wire(HistoryChange.Changed(before, after));

        var change = Assert.Single(changes.EnumerateArray());
        Assert.Equal("name", change.GetProperty("field").GetString());
        Assert.Equal("Erlöse", change.GetProperty("old").GetString());
        Assert.Equal("Erlöse neu", change.GetProperty("new").GetString());
    }

    [Fact]
    public void Changed_IdenticalValues_ReturnsEmptyList()
    {
        var snapshot = Snapshot("Erlöse", 20m, true, new JsonObject { ["id"] = "a", ["percentage"] = 20m });
        var same = Snapshot("Erlöse", 20m, true, new JsonObject { ["id"] = "a", ["percentage"] = 20m });

        Assert.Empty(HistoryChange.Changed(snapshot, same));
    }

    [Fact]
    public void Changed_KeepsJsonValueTypes()
    {
        var before = Snapshot("A", 10m, true, null);
        var after = Snapshot("A", 12.5m, false, new JsonObject { ["id"] = "x", ["percentage"] = 20m });

        var changes = Wire(HistoryChange.Changed(before, after)).EnumerateArray().ToDictionary(c => c.GetProperty("field").GetString()!);

        Assert.Equal(JsonValueKind.Number, changes["percentage"].GetProperty("old").ValueKind);
        Assert.Equal(12.5m, changes["percentage"].GetProperty("new").GetDecimal());
        Assert.Equal(JsonValueKind.True, changes["isActive"].GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.False, changes["isActive"].GetProperty("new").ValueKind);
        Assert.Equal(JsonValueKind.Null, changes["taxRate"].GetProperty("old").ValueKind);
        var snapshot = changes["taxRate"].GetProperty("new");
        Assert.Equal(JsonValueKind.Object, snapshot.ValueKind);
        Assert.Equal("x", snapshot.GetProperty("id").GetString());
        Assert.Equal(20m, snapshot.GetProperty("percentage").GetDecimal());
    }

    [Fact]
    public void Changed_NullToValueAndValueToNull_AreChanges()
    {
        var withObject = Snapshot("A", 1m, true, new JsonObject { ["id"] = "x" });
        var withoutObject = Snapshot("A", 1m, true, null);

        Assert.Equal(["taxRate"], Fields(Wire(HistoryChange.Changed(withoutObject, withObject))));
        Assert.Equal(["taxRate"], Fields(Wire(HistoryChange.Changed(withObject, withoutObject))));
    }

    [Fact]
    public void Vendor_Created_KeepsThe002Shape()
    {
        var vendor = new Vendor { Name = "Dekowelt GmbH", CalculationFactor = 2.5m, IsActive = true };

        var changes = Wire(VendorHistory.Created(vendor));

        Assert.Equal(["name", "calculationFactor", "isActive"], Fields(changes));
        Assert.All(changes.EnumerateArray(), c => Assert.Equal(JsonValueKind.Null, c.GetProperty("old").ValueKind));
        Assert.Equal("Dekowelt GmbH", changes[0].GetProperty("new").GetString());
        Assert.Equal(2.5m, changes[1].GetProperty("new").GetDecimal());
        Assert.Equal(JsonValueKind.True, changes[2].GetProperty("new").ValueKind);
    }

    [Fact]
    public void Vendor_Changed_ListsNameAndFactorButNeverIsActive()
    {
        var before = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = true };
        var after = new Vendor { Name = "Dekowelt GmbH", CalculationFactor = 3.0m, IsActive = false };

        Assert.Equal(["name", "calculationFactor"], Fields(Wire(VendorHistory.Changed(before, after))));
        Assert.Empty(VendorHistory.Changed(before, new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = false }));
    }

    [Fact]
    public void Vendor_DeactivatedReactivatedDeleted_KeepThe002Shape()
    {
        var active = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = true };
        var inactive = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = false };

        var off = Wire(VendorHistory.Deactivated(active, inactive)).EnumerateArray().Single();
        Assert.Equal("isActive", off.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.True, off.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.False, off.GetProperty("new").ValueKind);

        var on = Wire(VendorHistory.Reactivated(inactive, active)).EnumerateArray().Single();
        Assert.Equal(JsonValueKind.False, on.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.True, on.GetProperty("new").ValueKind);

        var deleted = Wire(VendorHistory.Deleted(active));
        Assert.Equal(["name", "calculationFactor", "isActive"], Fields(deleted));
        Assert.All(deleted.EnumerateArray(), c => Assert.Equal(JsonValueKind.Null, c.GetProperty("new").ValueKind));
    }
}
