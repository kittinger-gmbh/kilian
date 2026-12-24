using System.Text.Json;
using Kilian.Api.TaxRates;

namespace Kilian.Api.UnitTests.TaxRates;

// Assumed API (implemented by T037), all on HistoryChange from Kilian.Api.History:
//   public static class TaxRateHistory
//   {
//       IReadOnlyList<HistoryChange> Created(TaxRate rate)                          // percentage, isActive, rksvCategory (feature 012); old = null
//       IReadOnlyList<HistoryChange> Deactivated(TaxRate before, TaxRate after)     // isActive only
//       IReadOnlyList<HistoryChange> Reactivated(TaxRate before, TaxRate after)     // isActive only
//       IReadOnlyList<HistoryChange> Deleted(TaxRate rate)                          // percentage, isActive; new = null
//   }
public sealed class TaxRateHistoryTests
{
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web);

    private static JsonElement Wire(IEnumerable<Kilian.Api.History.HistoryChange> changes) =>
        JsonDocument.Parse(JsonSerializer.Serialize(changes, WireOptions)).RootElement.Clone();

    private static TaxRate Rate(decimal percentage, bool isActive) => new() { Percentage = percentage, IsActive = isActive };

    [Fact]
    public void Created_ListsPercentageAndIsActive_WithoutOldValues()
    {
        var changes = Wire(TaxRateHistory.Created(Rate(7.5m, true))).EnumerateArray().ToArray();

        Assert.Equal(["percentage", "isActive", "rksvCategory"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("old").ValueKind));
        Assert.Equal(JsonValueKind.Number, changes[0].GetProperty("new").ValueKind);
        Assert.Equal(7.5m, changes[0].GetProperty("new").GetDecimal());
        Assert.Equal(JsonValueKind.True, changes[1].GetProperty("new").ValueKind);
    }

    [Fact]
    public void Deactivated_ListsOnlyIsActive_TrueToFalse()
    {
        var changes = Wire(TaxRateHistory.Deactivated(Rate(20m, true), Rate(20m, false))).EnumerateArray().ToArray();

        var change = Assert.Single(changes);
        Assert.Equal("isActive", change.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.True, change.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.False, change.GetProperty("new").ValueKind);
    }

    [Fact]
    public void Reactivated_ListsOnlyIsActive_FalseToTrue()
    {
        var changes = Wire(TaxRateHistory.Reactivated(Rate(20m, false), Rate(20m, true))).EnumerateArray().ToArray();

        var change = Assert.Single(changes);
        Assert.Equal("isActive", change.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.False, change.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.True, change.GetProperty("new").ValueKind);
    }

    [Fact]
    public void Deleted_ListsBothFields_WithoutNewValues()
    {
        var changes = Wire(TaxRateHistory.Deleted(Rate(13m, false))).EnumerateArray().ToArray();

        Assert.Equal(["percentage", "isActive", "rksvCategory"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("new").ValueKind));
        Assert.Equal(13m, changes[0].GetProperty("old").GetDecimal());
        Assert.Equal(JsonValueKind.False, changes[1].GetProperty("old").ValueKind);
    }
}
