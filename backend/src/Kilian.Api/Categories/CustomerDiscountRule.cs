namespace Kilian.Api.Categories;

/// <summary>
/// The rule of "kein Kundenrabatt" (feature 015, FR-027a, research R11): an article gets no customer discount when its category or
/// the parent of its category is marked. Every answer about an article's eligibility uses this one rule. The category needs its
/// <see cref="Category.Parent"/> loaded.
/// </summary>
public static class CustomerDiscountRule
{
    public static bool IsEligible(Category category) =>
        !(category.NoCustomerDiscount || category.Parent?.NoCustomerDiscount == true);
}
