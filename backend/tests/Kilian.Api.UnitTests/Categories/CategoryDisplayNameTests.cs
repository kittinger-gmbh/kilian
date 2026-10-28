using Kilian.Api.Categories;

namespace Kilian.Api.UnitTests.Categories;

// Assumed API (implemented by T074): public static string CategoryDisplayName.Of(string name, string? parentName)
public sealed class CategoryDisplayNameTests
{
    [Fact]
    public void TopLevel_IsItsOwnName()
    {
        Assert.Equal("Weihnachten", CategoryDisplayName.Of("Weihnachten", null));
    }

    [Fact]
    public void Subcategory_IsParentPipeName()
    {
        Assert.Equal("Weihnachten | Kerzen", CategoryDisplayName.Of("Kerzen", "Weihnachten"));
    }

    [Fact]
    public void NameContainingThePipe_IsKeptVerbatim()
    {
        Assert.Equal("A | B", CategoryDisplayName.Of("A | B", null));
        Assert.Equal("Eltern | A | B", CategoryDisplayName.Of("A | B", "Eltern"));
    }
}
