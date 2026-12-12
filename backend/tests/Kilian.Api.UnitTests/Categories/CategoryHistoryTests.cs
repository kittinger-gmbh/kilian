using System.Text.Json;
using Kilian.Api.Categories;
using Kilian.Api.History;
using Kilian.Api.ProceedsAccounts;

namespace Kilian.Api.UnitTests.Categories;

// Assumed API (implemented by T073), on HistoryChange from Kilian.Api.History. Categories passed in have ProceedsAccount set,
// and Parent set when ParentId is set.
//   public static class CategoryHistory
//   {
//       IReadOnlyList<HistoryChange> Created(Category category)                      // name, parent {id, name} (omitted for top-level), proceedsAccount {id, accountNumber, name}, isActive; old = null
//       IReadOnlyList<HistoryChange> Changed(Category before, Category after)        // only name and/or proceedsAccount
//       IReadOnlyList<HistoryChange> Deleted(Category category)                      // all, new = null
//   }
public sealed class CategoryHistoryTests
{
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web);
    private static readonly ProceedsAccount Account = new() { AccountNumber = 4020, Name = "Erlöse 20 %" };
    private static readonly ProceedsAccount OtherAccount = new() { AccountNumber = 4030, Name = "Erlöse 10 %" };
    private static readonly Category Parent = new() { Name = "Weihnachten", ProceedsAccount = Account, ProceedsAccountId = Account.Id };

    private static JsonElement[] Wire(IEnumerable<HistoryChange> changes) =>
        JsonDocument.Parse(JsonSerializer.Serialize(changes, WireOptions)).RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();

    private static Category TopLevel(string name = "Weihnachten", ProceedsAccount? account = null, bool isActive = true)
    {
        account ??= Account;
        return new Category { Name = name, ProceedsAccount = account, ProceedsAccountId = account.Id, IsActive = isActive };
    }

    private static Category Sub(string name = "Kerzen", ProceedsAccount? account = null)
    {
        account ??= Account;
        return new Category { Name = name, Parent = Parent, ParentId = Parent.Id, ProceedsAccount = account, ProceedsAccountId = account.Id };
    }

    [Fact]
    public void Created_Subcategory_ListsNameParentAccountAndIsActive_WithoutOldValues()
    {
        var changes = Wire(CategoryHistory.Created(Sub()));

        Assert.Equal(["name", "parent", "proceedsAccount", "noCustomerDiscount", "isActive"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("old").ValueKind));
        Assert.Equal("Kerzen", changes[0].GetProperty("new").GetString());
        var parent = changes[1].GetProperty("new");
        Assert.Equal(Parent.Id, parent.GetProperty("id").GetGuid());
        Assert.Equal("Weihnachten", parent.GetProperty("name").GetString());
        var account = changes[2].GetProperty("new");
        Assert.Equal(Account.Id, account.GetProperty("id").GetGuid());
        Assert.Equal(4020, account.GetProperty("accountNumber").GetInt32());
        Assert.Equal("Erlöse 20 %", account.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.False, changes[3].GetProperty("new").ValueKind);
        Assert.Equal(JsonValueKind.True, changes[4].GetProperty("new").ValueKind);
    }

    [Fact]
    public void Created_TopLevel_OmitsTheParent()
    {
        var changes = Wire(CategoryHistory.Created(TopLevel()));

        Assert.Equal(["name", "proceedsAccount", "noCustomerDiscount", "isActive"], changes.Select(c => c.GetProperty("field").GetString()!));
    }

    [Fact]
    public void Changed_NameOnly_ListsOnlyTheName()
    {
        var before = TopLevel("Alt");
        var after = TopLevel("Neu");

        var change = Assert.Single(Wire(CategoryHistory.Changed(before, after)));

        Assert.Equal("name", change.GetProperty("field").GetString());
        Assert.Equal("Alt", change.GetProperty("old").GetString());
        Assert.Equal("Neu", change.GetProperty("new").GetString());
    }

    [Fact]
    public void Changed_AccountOnly_ListsOnlyTheAccountSnapshots()
    {
        var change = Assert.Single(Wire(CategoryHistory.Changed(TopLevel(account: Account), TopLevel(account: OtherAccount))));

        Assert.Equal("proceedsAccount", change.GetProperty("field").GetString());
        Assert.Equal(4020, change.GetProperty("old").GetProperty("accountNumber").GetInt32());
        Assert.Equal(4030, change.GetProperty("new").GetProperty("accountNumber").GetInt32());
    }

    [Fact]
    public void Changed_NameAndAccount_ListsBothInOneResult()
    {
        var changes = Wire(CategoryHistory.Changed(TopLevel("Alt", Account), TopLevel("Neu", OtherAccount)));

        Assert.Equal(["name", "proceedsAccount"], changes.Select(c => c.GetProperty("field").GetString()!));
    }

    [Fact]
    public void Changed_NothingChanged_IsEmpty()
    {
        Assert.Empty(CategoryHistory.Changed(Sub(), Sub()));
    }

    [Fact]
    public void Changed_NeverListsTheParentOrIsActive()
    {
        var before = Sub("Alt");
        var after = Sub("Neu");
        after.IsActive = false;

        var changes = Wire(CategoryHistory.Changed(before, after));

        Assert.Equal(["name"], changes.Select(c => c.GetProperty("field").GetString()!));
    }

    [Fact]
    public void Deleted_Subcategory_ListsAllFields_WithoutNewValues()
    {
        var changes = Wire(CategoryHistory.Deleted(Sub()));

        Assert.Equal(["name", "parent", "proceedsAccount", "noCustomerDiscount", "isActive"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("new").ValueKind));
        Assert.Equal("Kerzen", changes[0].GetProperty("old").GetString());
        Assert.Equal("Weihnachten", changes[1].GetProperty("old").GetProperty("name").GetString());
    }

    [Fact]
    public void Deleted_TopLevel_OmitsTheParent()
    {
        var changes = Wire(CategoryHistory.Deleted(TopLevel()));

        Assert.Equal(["name", "proceedsAccount", "noCustomerDiscount", "isActive"], changes.Select(c => c.GetProperty("field").GetString()!));
    }

    // ---- US4: status entries (T091) ----
    // Assumed API:
    //   CategoryHistory.Deactivated(Category before, Category after) / Reactivated(Category before, Category after): only isActive
    //   HistoryEntry CategoryHistory.StatusEntry(Category before, Category after, Category target, DateTimeOffset at, string actorId, string actorName)
    //     Event is Deactivated or Reactivated from the isActive change; CausedById / CausedByName name the target (display name)
    //     only when the entry is about another category than the target.

    private static Category Copy(Category category, bool isActive) => new()
    {
        Id = category.Id,
        Name = category.Name,
        Parent = category.Parent,
        ParentId = category.ParentId,
        ProceedsAccount = category.ProceedsAccount,
        ProceedsAccountId = category.ProceedsAccountId,
        IsActive = isActive,
    };

    [Fact]
    public void Deactivated_ListsOnlyIsActive_TrueToFalse()
    {
        var sub = Sub();

        var change = Assert.Single(Wire(CategoryHistory.Deactivated(Copy(sub, true), Copy(sub, false))));

        Assert.Equal("isActive", change.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.True, change.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.False, change.GetProperty("new").ValueKind);
    }

    [Fact]
    public void Reactivated_ListsOnlyIsActive_FalseToTrue()
    {
        var top = TopLevel();

        var change = Assert.Single(Wire(CategoryHistory.Reactivated(Copy(top, false), Copy(top, true))));

        Assert.Equal("isActive", change.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.False, change.GetProperty("old").ValueKind);
        Assert.Equal(JsonValueKind.True, change.GetProperty("new").ValueKind);
    }

    [Fact]
    public void StatusEntry_OfTheTarget_HasNoCausedBy()
    {
        var at = DateTimeOffset.UtcNow;
        var parent = TopLevel();

        var entry = CategoryHistory.StatusEntry(Copy(parent, true), Copy(parent, false), parent, at, "oid-1", "Test Person");

        Assert.Equal(HistoryEvent.Deactivated, entry.Event);
        Assert.Equal(HistoryEntityType.Category, entry.EntityType);
        Assert.Equal(parent.Id, entry.EntityId);
        Assert.Equal(at, entry.OccurredAt);
        Assert.Equal("oid-1", entry.ActorId);
        Assert.Equal("Test Person", entry.ActorName);
        Assert.Null(entry.CausedById);
        Assert.Null(entry.CausedByName);
        Assert.Contains("isActive", entry.Changes);
    }

    [Fact]
    public void StatusEntry_OfACascadedSubcategory_NamesTheParentTheAdminActedOn()
    {
        var parent = TopLevel();
        var sub = new Category { Name = "Kerzen", Parent = parent, ParentId = parent.Id, ProceedsAccount = Account, ProceedsAccountId = Account.Id };

        var entry = CategoryHistory.StatusEntry(Copy(sub, true), Copy(sub, false), parent, DateTimeOffset.UtcNow, "oid-1", "Test Person");

        Assert.Equal(HistoryEvent.Deactivated, entry.Event);
        Assert.Equal(parent.Id, entry.CausedById);
        Assert.Equal("Weihnachten", entry.CausedByName);
    }

    [Fact]
    public void StatusEntry_OfAReactivatedParent_NamesTheSubcategoryByItsDisplayName()
    {
        var parent = TopLevel();
        var sub = new Category { Name = "Kerzen", Parent = parent, ParentId = parent.Id, ProceedsAccount = Account, ProceedsAccountId = Account.Id };

        var entry = CategoryHistory.StatusEntry(Copy(parent, false), Copy(parent, true), sub, DateTimeOffset.UtcNow, "oid-1", "Test Person");

        Assert.Equal(HistoryEvent.Reactivated, entry.Event);
        Assert.Equal(sub.Id, entry.CausedById);
        Assert.Equal("Weihnachten | Kerzen", entry.CausedByName);
    }
}
