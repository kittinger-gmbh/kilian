using Kilian.Api.Categories;

namespace Kilian.Api.UnitTests.Categories;

/// <summary>
/// Feature 017, research R1 and R2: "Kommissionsware" is one built-in category with a fixed id, and what belongs to it follows from the
/// parent alone, as an entity check and as a query expression.
/// </summary>
public sealed class CommissionCategoryTests
{
    [Fact]
    public void TheIdIsFixed() =>
        Assert.Equal(Guid.Parse("00000000-0000-7000-8000-000000000101"), Category.CommissionId);

    public static TheoryData<string, Category, bool> Cases => new()
    {
        { "subcategory of Kommissionsware", new Category { ParentId = Category.CommissionId }, true },
        { "Kommissionsware itself", new Category { Id = Category.CommissionId }, false },
        { "other top-level category", new Category(), false },
        { "other subcategory", new Category { ParentId = Guid.CreateVersion7() }, false },
        { "other category with the same name", new Category { Name = "Kommissionsware" }, false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void IsCommission_FollowsFromTheParentAlone(string description, Category category, bool expected)
    {
        Assert.True(CommissionCategory.IsCommission(category) == expected, description);
        Assert.True(CommissionCategory.IsCommissionExpression.Compile()(category) == expected, description);
    }
}
