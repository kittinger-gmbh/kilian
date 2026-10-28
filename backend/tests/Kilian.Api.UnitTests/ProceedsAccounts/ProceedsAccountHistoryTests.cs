using System.Text.Json;
using Kilian.Api.History;
using Kilian.Api.ProceedsAccounts;
using Kilian.Api.TaxRates;

namespace Kilian.Api.UnitTests.ProceedsAccounts;

// Assumed API (implemented by T054), all on HistoryChange from Kilian.Api.History. The accounts passed in have TaxRate set.
//   public static class ProceedsAccountHistory
//   {
//       IReadOnlyList<HistoryChange> Created(ProceedsAccount account)                              // accountNumber, name, taxRate {id, percentage}, isActive; old = null
//       IReadOnlyList<HistoryChange> Changed(ProceedsAccount before, ProceedsAccount after)        // only name
//       IReadOnlyList<HistoryChange> Deactivated(ProceedsAccount before, ProceedsAccount after)    // isActive only
//       IReadOnlyList<HistoryChange> Reactivated(ProceedsAccount before, ProceedsAccount after)    // isActive only
//       IReadOnlyList<HistoryChange> Deleted(ProceedsAccount account)                              // all four; new = null
//   }
public sealed class ProceedsAccountHistoryTests
{
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web);
    private static readonly TaxRate Rate = new() { Percentage = 20m, IsActive = true };

    private static JsonElement[] Wire(IEnumerable<HistoryChange> changes) =>
        JsonDocument.Parse(JsonSerializer.Serialize(changes, WireOptions)).RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();

    private static ProceedsAccount Account(string name = "Erlöse 20 %", bool isActive = true) =>
        new() { AccountNumber = 4020, Name = name, TaxRateId = Rate.Id, TaxRate = Rate, IsActive = isActive };

    [Fact]
    public void Created_ListsNumberNameTaxRateAndIsActive_WithoutOldValues()
    {
        var changes = Wire(ProceedsAccountHistory.Created(Account()));

        Assert.Equal(["accountNumber", "name", "taxRate", "isActive"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("old").ValueKind));
        Assert.Equal(JsonValueKind.Number, changes[0].GetProperty("new").ValueKind);
        Assert.Equal(4020, changes[0].GetProperty("new").GetInt32());
        Assert.Equal("Erlöse 20 %", changes[1].GetProperty("new").GetString());
        var taxRate = changes[2].GetProperty("new");
        Assert.Equal(Rate.Id, taxRate.GetProperty("id").GetGuid());
        Assert.Equal(20m, taxRate.GetProperty("percentage").GetDecimal());
        Assert.Equal(JsonValueKind.True, changes[3].GetProperty("new").ValueKind);
    }

    [Fact]
    public void Changed_ListsOnlyTheName()
    {
        var changes = Wire(ProceedsAccountHistory.Changed(Account("Alt"), Account("Neu")));

        var change = Assert.Single(changes);
        Assert.Equal("name", change.GetProperty("field").GetString());
        Assert.Equal("Alt", change.GetProperty("old").GetString());
        Assert.Equal("Neu", change.GetProperty("new").GetString());
    }

    [Fact]
    public void Changed_WithTheSameName_IsEmpty()
    {
        Assert.Empty(ProceedsAccountHistory.Changed(Account("Gleich"), Account("Gleich")));
    }

    [Fact]
    public void Deactivated_ListsOnlyIsActive_TrueToFalse()
    {
        var change = Assert.Single(Wire(ProceedsAccountHistory.Deactivated(Account(isActive: true), Account(isActive: false))));

        Assert.Equal("isActive", change.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.True, change.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.False, change.GetProperty("new").ValueKind);
    }

    [Fact]
    public void Reactivated_ListsOnlyIsActive_FalseToTrue()
    {
        var change = Assert.Single(Wire(ProceedsAccountHistory.Reactivated(Account(isActive: false), Account(isActive: true))));

        Assert.Equal("isActive", change.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.False, change.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.True, change.GetProperty("new").ValueKind);
    }

    [Fact]
    public void Deleted_ListsAllAttributesAsOldValues_WithoutNewValues()
    {
        var changes = Wire(ProceedsAccountHistory.Deleted(Account()));

        Assert.Equal(["accountNumber", "name", "taxRate", "isActive"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("new").ValueKind));
        Assert.Equal(4020, changes[0].GetProperty("old").GetInt32());
        Assert.Equal(20m, changes[2].GetProperty("old").GetProperty("percentage").GetDecimal());
    }
}
