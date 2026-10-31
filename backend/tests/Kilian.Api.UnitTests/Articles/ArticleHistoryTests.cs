using System.Reflection;
using System.Text.Json;
using Kilian.Api.Articles;
using Kilian.Api.Categories;
using Kilian.Api.History;
using Kilian.Api.Vendors;

namespace Kilian.Api.UnitTests.Articles;

// Assumed API (implemented by T025), on HistoryChange from Kilian.Api.History. The article passed in has Vendor and Category
// set (Category.Parent set for subcategories) and its Eans loaded.
//   public static class ArticleHistory
//   {
//       IReadOnlyList<HistoryChange> Created(Article article)                 // name, vendor {id, name}, category {id, displayName},
//                                                                             // buyingPrice, sellingPrice, isActive, then one ean per initial EAN; old = null
//       IReadOnlyList<HistoryChange> Changed(Article before, Article after)   // completed by US4
//       IReadOnlyList<HistoryChange> Deleted(Article article)                 // completed by US4
//   }
public sealed class ArticleHistoryTests
{
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web);
    private static readonly Vendor Dekowelt = new() { Name = "Dekowelt", CalculationFactor = 2.5m };
    private static readonly Category Weihnachten = new() { Name = "Weihnachten" };
    private static readonly Category Kerzen = new() { Name = "Kerzen", Parent = Weihnachten, ParentId = Weihnachten.Id };

    private static JsonElement[] Wire(IEnumerable<HistoryChange> changes) =>
        JsonDocument.Parse(JsonSerializer.Serialize(changes, WireOptions)).RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();

    private static Article Create(params string[] eans)
    {
        var article = new Article
        {
            Name = "Stumpenkerze rot",
            Vendor = Dekowelt,
            VendorId = Dekowelt.Id,
            Category = Kerzen,
            CategoryId = Kerzen.Id,
            BuyingPrice = 3.98m,
            SellingPrice = 10m,
        };
        article.Eans = eans.Select(ean => new ArticleEan { Ean = ean, ArticleId = article.Id }).ToList();
        return article;
    }

    /// <summary>The database computes <see cref="ArticleEan.IsCustom"/>; the test sets the computed value directly.</summary>
    private static ArticleEan CustomEan(string ean, Article article)
    {
        var entry = new ArticleEan { Ean = ean, ArticleId = article.Id };
        typeof(ArticleEan).GetProperty(nameof(ArticleEan.IsCustom), BindingFlags.Instance | BindingFlags.Public)!
            .SetValue(entry, true);
        return entry;
    }

    [Fact]
    public void Created_ListsTheTrackedFields_WithOldNull()
    {
        var changes = Wire(ArticleHistory.Created(Create("4006381333931")));

        Assert.Equal(
            ["name", "vendor", "category", "buyingPrice", "sellingPrice", "isActive", "ean"],
            changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("old").ValueKind));
    }

    [Fact]
    public void Created_UsesJsonTypesForEveryValue()
    {
        var changes = Wire(ArticleHistory.Created(Create()));

        Assert.Equal("Stumpenkerze rot", changes[0].GetProperty("new").GetString());

        var vendor = changes[1].GetProperty("new");
        Assert.Equal(Dekowelt.Id, vendor.GetProperty("id").GetGuid());
        Assert.Equal("Dekowelt", vendor.GetProperty("name").GetString());

        var category = changes[2].GetProperty("new");
        Assert.Equal(Kerzen.Id, category.GetProperty("id").GetGuid());
        Assert.Equal("Weihnachten | Kerzen", category.GetProperty("displayName").GetString());

        Assert.Equal(JsonValueKind.Number, changes[3].GetProperty("new").ValueKind);
        Assert.Equal(3.98m, changes[3].GetProperty("new").GetDecimal());
        Assert.Equal(JsonValueKind.Number, changes[4].GetProperty("new").ValueKind);
        Assert.Equal(10m, changes[4].GetProperty("new").GetDecimal());
        Assert.Equal(JsonValueKind.True, changes[5].GetProperty("new").ValueKind);
    }

    [Fact]
    public void Created_TopLevelCategory_DisplayNameIsTheName()
    {
        var article = Create();
        article.Category = Weihnachten;
        article.CategoryId = Weihnachten.Id;

        var category = Wire(ArticleHistory.Created(article))[2].GetProperty("new");

        Assert.Equal("Weihnachten", category.GetProperty("displayName").GetString());
    }

    [Fact]
    public void Created_ListsOneEanChangePerInitialEan()
    {
        var changes = Wire(ArticleHistory.Created(Create("4006381333931", "40063813339")));

        var eans = changes.Where(c => c.GetProperty("field").GetString() == "ean").ToArray();
        Assert.Equal(2, eans.Length);
        Assert.All(eans, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("old").ValueKind));
        Assert.Equal("4006381333931", eans[0].GetProperty("new").GetProperty("ean").GetString());
        Assert.False(eans[0].GetProperty("new").GetProperty("isCustom").GetBoolean());
        Assert.Equal("40063813339", eans[1].GetProperty("new").GetProperty("ean").GetString());
    }

    [Fact]
    public void Created_CustomEan_IsMarkedAsCustom()
    {
        var article = Create();
        article.Eans.Add(CustomEan("2100000000017", article));

        var ean = Wire(ArticleHistory.Created(article)).Single(c => c.GetProperty("field").GetString() == "ean");

        Assert.Equal("2100000000017", ean.GetProperty("new").GetProperty("ean").GetString());
        Assert.True(ean.GetProperty("new").GetProperty("isCustom").GetBoolean());
    }

    [Fact]
    public void Created_WithoutEans_HasNoEanChange()
    {
        var changes = Wire(ArticleHistory.Created(Create()));

        Assert.DoesNotContain("ean", changes.Select(c => c.GetProperty("field").GetString()!));
    }
}
