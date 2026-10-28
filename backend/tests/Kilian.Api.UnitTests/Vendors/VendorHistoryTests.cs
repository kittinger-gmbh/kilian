using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.Vendors;

namespace Kilian.Api.UnitTests.Vendors;

// Assumed API (implemented by T031):
//   public sealed record VendorChange(string Field, JsonNode? Old, JsonNode? New)
//   public static class VendorHistory
//   {
//       public static IReadOnlyList<VendorChange> Created(Vendor vendor)
//       public static IReadOnlyList<VendorChange> Changed(Vendor before, Vendor after)   // T044
//       public static IReadOnlyList<VendorChange> Deactivated(Vendor before, Vendor after)  // T054
//       public static IReadOnlyList<VendorChange> Reactivated(Vendor before, Vendor after)  // T054
//   }
// Created lists "name", "calculationFactor", "isActive" in that order, each with Old = null and New = the
// vendor's value as a JSON node of its natural type (string, number, boolean). The list is stored as the JSON array
// in VendorHistoryEntry.Changes, serialized with JsonSerializerDefaults.Web, i.e. [{"field":..,"old":..,"new":..}].
// Changed lists only "name" and "calculationFactor" (never "isActive") whose values differ, in that order, with
// Old = the before value and New = the after value. A capitalisation-only rename counts as a change. No changes
// yields an empty list (no-op, no history entry).
public sealed class VendorHistoryTests
{
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web);

    private static JsonElement CreatedChanges()
    {
        var vendor = new Vendor
        {
            Name = "Dekowelt GmbH",
            CalculationFactor = 2.5m,
            IsActive = true,
        };

        var json = JsonSerializer.Serialize(VendorHistory.Created(vendor), WireOptions);
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    [Fact]
    public void Created_ListsEveryAttributeInOrder()
    {
        var changes = CreatedChanges();

        Assert.Equal(JsonValueKind.Array, changes.ValueKind);
        var fields = changes.EnumerateArray().Select(change => change.GetProperty("field").GetString()!).ToArray();
        Assert.Equal(["name", "calculationFactor", "isActive"], fields);
    }

    [Fact]
    public void Created_HasNoOldValues()
    {
        var changes = CreatedChanges();

        foreach (var change in changes.EnumerateArray())
        {
            Assert.Equal(JsonValueKind.Null, change.GetProperty("old").ValueKind);
        }
    }

    [Fact]
    public void Created_KeepsValuesInTheirJsonTypes()
    {
        var changes = CreatedChanges().EnumerateArray().ToDictionary(
            change => change.GetProperty("field").GetString()!,
            change => change.GetProperty("new"));

        Assert.Equal(JsonValueKind.String, changes["name"].ValueKind);
        Assert.Equal("Dekowelt GmbH", changes["name"].GetString());

        Assert.Equal(JsonValueKind.Number, changes["calculationFactor"].ValueKind);
        Assert.Equal(2.5m, changes["calculationFactor"].GetDecimal());

        Assert.Equal(JsonValueKind.True, changes["isActive"].ValueKind);
    }

    [Fact]
    public void Created_ForADeactivatedVendor_RecordsIsActiveFalse()
    {
        var vendor = new Vendor { Name = "Altlieferant", CalculationFactor = 1.0m, IsActive = false };

        var json = JsonSerializer.Serialize(VendorHistory.Created(vendor), WireOptions);
        var isActive = JsonDocument.Parse(json).RootElement.EnumerateArray().Last();

        Assert.Equal("isActive", isActive.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.False, isActive.GetProperty("new").ValueKind);
    }

    private static JsonElement ChangedChanges(Vendor before, Vendor after)
    {
        var json = JsonSerializer.Serialize(VendorHistory.Changed(before, after), WireOptions);
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    [Fact]
    public void Changed_NameOnly_ListsOnlyTheName()
    {
        var before = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = true };
        var after = new Vendor { Name = "Dekowelt GmbH", CalculationFactor = 2.5m, IsActive = true };

        var changes = ChangedChanges(before, after);

        Assert.Equal(JsonValueKind.Array, changes.ValueKind);
        var change = Assert.Single(changes.EnumerateArray());
        Assert.Equal("name", change.GetProperty("field").GetString());
        Assert.Equal("Dekowelt", change.GetProperty("old").GetString());
        Assert.Equal("Dekowelt GmbH", change.GetProperty("new").GetString());
    }

    [Fact]
    public void Changed_FactorOnly_ListsOnlyTheFactorAsANumber()
    {
        var before = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = true };
        var after = new Vendor { Name = "Dekowelt", CalculationFactor = 3.0m, IsActive = true };

        var changes = ChangedChanges(before, after);

        var change = Assert.Single(changes.EnumerateArray());
        Assert.Equal("calculationFactor", change.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.Number, change.GetProperty("old").ValueKind);
        Assert.Equal(2.5m, change.GetProperty("old").GetDecimal());
        Assert.Equal(JsonValueKind.Number, change.GetProperty("new").ValueKind);
        Assert.Equal(3.0m, change.GetProperty("new").GetDecimal());
    }

    [Fact]
    public void Changed_NameAndFactorTogether_ListsBothInOneList()
    {
        var before = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = true };
        var after = new Vendor { Name = "Dekowelt GmbH", CalculationFactor = 3.0m, IsActive = true };

        var changes = ChangedChanges(before, after);

        var fields = changes.EnumerateArray().Select(change => change.GetProperty("field").GetString()!).ToArray();
        Assert.Equal(["name", "calculationFactor"], fields);
    }

    [Fact]
    public void Changed_IsActiveOnly_ReturnsNoEntries()
    {
        var before = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = true };
        var after = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = false };

        var changes = ChangedChanges(before, after);

        Assert.Equal(JsonValueKind.Array, changes.ValueKind);
        Assert.Empty(changes.EnumerateArray());
    }

    [Fact]
    public void Changed_IsActiveAlongsideName_ListsOnlyTheName()
    {
        var before = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = true };
        var after = new Vendor { Name = "Dekowelt GmbH", CalculationFactor = 2.5m, IsActive = false };

        var changes = ChangedChanges(before, after);

        var fields = changes.EnumerateArray().Select(change => change.GetProperty("field").GetString()!).ToArray();
        Assert.Equal(["name"], fields);
    }

    [Fact]
    public void Changed_NothingChanged_ReturnsEmptyList()
    {
        var before = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = true };
        var after = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = true };

        var changes = ChangedChanges(before, after);

        Assert.Equal(JsonValueKind.Array, changes.ValueKind);
        Assert.Empty(changes.EnumerateArray());
    }

    [Fact]
    public void Changed_CapitalisationOnlyRename_CountsAsAChange()
    {
        var before = new Vendor { Name = "dekowelt gmbh", CalculationFactor = 2.5m, IsActive = true };
        var after = new Vendor { Name = "Dekowelt GmbH", CalculationFactor = 2.5m, IsActive = true };

        var changes = ChangedChanges(before, after);

        var change = Assert.Single(changes.EnumerateArray());
        Assert.Equal("name", change.GetProperty("field").GetString());
        Assert.Equal("dekowelt gmbh", change.GetProperty("old").GetString());
        Assert.Equal("Dekowelt GmbH", change.GetProperty("new").GetString());
    }

    private static JsonElement DeactivatedChanges(Vendor before, Vendor after)
    {
        var json = JsonSerializer.Serialize(VendorHistory.Deactivated(before, after), WireOptions);
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    private static JsonElement ReactivatedChanges(Vendor before, Vendor after)
    {
        var json = JsonSerializer.Serialize(VendorHistory.Reactivated(before, after), WireOptions);
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    [Fact]
    public void Deactivated_ActiveToInactive_ListsOnlyIsActiveTrueToFalse()
    {
        var before = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = true };
        var after = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = false };

        var changes = DeactivatedChanges(before, after);

        Assert.Equal(JsonValueKind.Array, changes.ValueKind);
        var change = Assert.Single(changes.EnumerateArray());
        Assert.Equal("isActive", change.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.True, change.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.False, change.GetProperty("new").ValueKind);
    }

    [Fact]
    public void Reactivated_InactiveToActive_ListsOnlyIsActiveFalseToTrue()
    {
        var before = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = false };
        var after = new Vendor { Name = "Dekowelt", CalculationFactor = 2.5m, IsActive = true };

        var changes = ReactivatedChanges(before, after);

        Assert.Equal(JsonValueKind.Array, changes.ValueKind);
        var change = Assert.Single(changes.EnumerateArray());
        Assert.Equal("isActive", change.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.False, change.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.True, change.GetProperty("new").ValueKind);
    }

    private static JsonElement DeletedChanges(Vendor vendor)
    {
        var json = JsonSerializer.Serialize(VendorHistory.Deleted(vendor), WireOptions);
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    [Fact]
    public void Deleted_ListsEveryAttributeInOrder()
    {
        var vendor = new Vendor { Name = "Dekowelt GmbH", CalculationFactor = 2.5m, IsActive = true };

        var changes = DeletedChanges(vendor);

        Assert.Equal(JsonValueKind.Array, changes.ValueKind);
        var fields = changes.EnumerateArray().Select(change => change.GetProperty("field").GetString()!).ToArray();
        Assert.Equal(["name", "calculationFactor", "isActive"], fields);
    }

    [Fact]
    public void Deleted_HasTheVendorsValuesAsOldAndNoNew()
    {
        var vendor = new Vendor { Name = "Dekowelt GmbH", CalculationFactor = 2.5m, IsActive = true };

        var changes = DeletedChanges(vendor).EnumerateArray().ToDictionary(
            change => change.GetProperty("field").GetString()!,
            change => change);

        Assert.Equal(JsonValueKind.String, changes["name"].GetProperty("old").ValueKind);
        Assert.Equal("Dekowelt GmbH", changes["name"].GetProperty("old").GetString());

        Assert.Equal(JsonValueKind.Number, changes["calculationFactor"].GetProperty("old").ValueKind);
        Assert.Equal(2.5m, changes["calculationFactor"].GetProperty("old").GetDecimal());

        Assert.Equal(JsonValueKind.True, changes["isActive"].GetProperty("old").ValueKind);

        foreach (var change in changes.Values)
        {
            Assert.Equal(JsonValueKind.Null, change.GetProperty("new").ValueKind);
        }
    }

    [Fact]
    public void Deleted_ForADeactivatedVendor_RecordsIsActiveFalseAsOld()
    {
        var vendor = new Vendor { Name = "Altlieferant", CalculationFactor = 1.0m, IsActive = false };

        var isActive = DeletedChanges(vendor).EnumerateArray().Last();

        Assert.Equal("isActive", isActive.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.False, isActive.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.Null, isActive.GetProperty("new").ValueKind);
    }
}
