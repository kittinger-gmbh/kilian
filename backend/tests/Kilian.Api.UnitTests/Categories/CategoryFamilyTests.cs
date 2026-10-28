using Kilian.Api.Categories;
using Kilian.Api.ProceedsAccounts;

namespace Kilian.Api.UnitTests.Categories;

// Assumed API (implemented by T090), one test per row of the state-transition table in data-model.md.
//   public sealed record CategoryStatusPlan(IReadOnlyList<Category> Changed, ProceedsAccount? BlockedBy)   // target first
//   public static CategoryStatusPlan CategoryFamily.PlanStatus(Category target, IReadOnlyCollection<Category> family, bool isActive)
// The family holds the top-level category and all its subcategories, including the target; each category has its
// ProceedsAccount set. A plan with BlockedBy set changes nothing.
public sealed class CategoryFamilyTests
{
    private static readonly ProceedsAccount ActiveAccount = new() { AccountNumber = 4020, Name = "Erlöse 20 %" };
    private static readonly ProceedsAccount InactiveAccount = new() { AccountNumber = 4030, Name = "Erlöse 10 %", IsActive = false };

    private static Category Parent(bool isActive = true, ProceedsAccount? account = null) => Make("Weihnachten", null, isActive, account);

    private static Category Sub(Category parent, string name, bool isActive = true, ProceedsAccount? account = null) => Make(name, parent, isActive, account);

    private static Category Make(string name, Category? parent, bool isActive, ProceedsAccount? account)
    {
        account ??= ActiveAccount;
        return new Category { Name = name, Parent = parent, ParentId = parent?.Id, IsActive = isActive, ProceedsAccount = account, ProceedsAccountId = account.Id };
    }

    private static Category[] Family(Category parent, params Category[] subs) => [parent, .. subs];

    private static Guid[] Ids(CategoryStatusPlan plan) => plan.Changed.Select(c => c.Id).ToArray();

    [Fact]
    public void DeactivateParent_ChangesTheParentAndItsActiveSubcategoriesOnly()
    {
        var parent = Parent();
        var candles = Sub(parent, "Kerzen");
        var balls = Sub(parent, "Kugeln");
        var old = Sub(parent, "Alt", isActive: false);

        var plan = CategoryFamily.PlanStatus(parent, Family(parent, candles, balls, old), false);

        Assert.Null(plan.BlockedBy);
        Assert.Equal(parent.Id, plan.Changed[0].Id);
        Assert.Equal(new[] { parent.Id, candles.Id, balls.Id }.Order(), Ids(plan).Order());
        Assert.DoesNotContain(old.Id, Ids(plan));
    }

    [Fact]
    public void DeactivateParent_WithoutSubcategories_ChangesOnlyTheParent()
    {
        var parent = Parent();

        var plan = CategoryFamily.PlanStatus(parent, Family(parent), false);

        Assert.Equal([parent.Id], Ids(plan));
    }

    [Fact]
    public void DeactivateSubcategory_ChangesOnlyItself()
    {
        var parent = Parent();
        var candles = Sub(parent, "Kerzen");
        var balls = Sub(parent, "Kugeln");

        var plan = CategoryFamily.PlanStatus(candles, Family(parent, candles, balls), false);

        Assert.Equal([candles.Id], Ids(plan));
        Assert.Null(plan.BlockedBy);
    }

    [Fact]
    public void ReactivateParent_ChangesOnlyTheParent_SubcategoriesStayDeactivated()
    {
        var parent = Parent(isActive: false);
        var candles = Sub(parent, "Kerzen", isActive: false);

        var plan = CategoryFamily.PlanStatus(parent, Family(parent, candles), true);

        Assert.Equal([parent.Id], Ids(plan));
        Assert.Null(plan.BlockedBy);
    }

    [Fact]
    public void ReactivateSubcategory_WithActiveParent_ChangesOnlyItself()
    {
        var parent = Parent();
        var candles = Sub(parent, "Kerzen", isActive: false);

        var plan = CategoryFamily.PlanStatus(candles, Family(parent, candles), true);

        Assert.Equal([candles.Id], Ids(plan));
    }

    [Fact]
    public void ReactivateSubcategory_WithInactiveParent_ChangesItselfAndTheParent_SiblingsStayUnchanged()
    {
        var parent = Parent(isActive: false);
        var candles = Sub(parent, "Kerzen", isActive: false);
        var balls = Sub(parent, "Kugeln", isActive: false);

        var plan = CategoryFamily.PlanStatus(candles, Family(parent, candles, balls), true);

        Assert.Null(plan.BlockedBy);
        Assert.Equal([candles.Id, parent.Id], Ids(plan));
        Assert.DoesNotContain(balls.Id, Ids(plan));
    }

    [Fact]
    public void Reactivate_WithAnInactiveOwnAccount_IsBlockedByThatAccount_AndChangesNothing()
    {
        var parent = Parent();
        var candles = Sub(parent, "Kerzen", isActive: false, account: InactiveAccount);

        var plan = CategoryFamily.PlanStatus(candles, Family(parent, candles), true);

        Assert.Same(InactiveAccount, plan.BlockedBy);
        Assert.Empty(plan.Changed);
    }

    [Fact]
    public void ReactivateParent_WithAnInactiveOwnAccount_IsBlocked()
    {
        var parent = Parent(isActive: false, account: InactiveAccount);

        var plan = CategoryFamily.PlanStatus(parent, Family(parent), true);

        Assert.Same(InactiveAccount, plan.BlockedBy);
        Assert.Empty(plan.Changed);
    }

    [Fact]
    public void ReactivateSubcategory_WithInactiveParentWhoseAccountIsInactive_IsBlockedByTheParentsAccount()
    {
        var parent = Parent(isActive: false, account: InactiveAccount);
        var candles = Sub(parent, "Kerzen", isActive: false);

        var plan = CategoryFamily.PlanStatus(candles, Family(parent, candles), true);

        Assert.Same(InactiveAccount, plan.BlockedBy);
        Assert.Empty(plan.Changed);
    }

    [Fact]
    public void Reactivate_WhenBothAccountsAreInactive_NamesTheOwnAccountFirst()
    {
        var otherInactive = new ProceedsAccount { AccountNumber = 4040, Name = "Erlöse 0 %", IsActive = false };
        var parent = Parent(isActive: false, account: otherInactive);
        var candles = Sub(parent, "Kerzen", isActive: false, account: InactiveAccount);

        var plan = CategoryFamily.PlanStatus(candles, Family(parent, candles), true);

        Assert.Same(InactiveAccount, plan.BlockedBy);
    }

    [Fact]
    public void ReactivateSubcategory_WithActiveParent_IgnoresTheParentsAccount()
    {
        var parent = Parent(isActive: true, account: InactiveAccount);
        var candles = Sub(parent, "Kerzen", isActive: false);

        var plan = CategoryFamily.PlanStatus(candles, Family(parent, candles), true);

        Assert.Null(plan.BlockedBy);
        Assert.Equal([candles.Id], Ids(plan));
    }

    [Fact]
    public void Deactivate_IsNeverBlockedByInactiveAccounts()
    {
        var parent = Parent(account: InactiveAccount);
        var candles = Sub(parent, "Kerzen", account: InactiveAccount);

        var plan = CategoryFamily.PlanStatus(parent, Family(parent, candles), false);

        Assert.Null(plan.BlockedBy);
        Assert.Equal(2, plan.Changed.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SettingTheCurrentValue_IsAnEmptyPlan_EvenWithAnInactiveAccount(bool current)
    {
        var parent = Parent(isActive: current, account: InactiveAccount);
        var candles = Sub(parent, "Kerzen", isActive: current);

        var plan = CategoryFamily.PlanStatus(parent, Family(parent, candles), current);

        Assert.Empty(plan.Changed);
        Assert.Null(plan.BlockedBy);
    }
}
