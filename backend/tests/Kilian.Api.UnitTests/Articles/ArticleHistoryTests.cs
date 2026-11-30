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
    public void Created_WithManufacturerNumber_ListsItAfterTheName()
    {
        var article = Create();
        article.ManufacturerNumber = "HX-100";

        var changes = Wire(ArticleHistory.Created(article));

        Assert.Equal(["name", "manufacturerNumber", "vendor", "category", "buyingPrice", "sellingPrice", "isActive"], changes.Select(c => c.GetProperty("field").GetString()));
        Assert.Equal("HX-100", changes[1].GetProperty("new").GetString());
    }

    [Fact]
    public void Changed_ManufacturerNumber_IsListedWithOldAndNew_AndNullStandsForNone()
    {
        var before = Create();
        var after = Create();
        after.Id = before.Id;
        after.ManufacturerNumber = "HX-100";

        var set = Wire(ArticleHistory.Changed(before, after)).Single();
        Assert.Equal("manufacturerNumber", set.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.Null, set.GetProperty("old").ValueKind);
        Assert.Equal("HX-100", set.GetProperty("new").GetString());

        var cleared = Wire(ArticleHistory.Changed(after, before)).Single();
        Assert.Equal("HX-100", cleared.GetProperty("old").GetString());
        Assert.Equal(JsonValueKind.Null, cleared.GetProperty("new").ValueKind);
    }

    [Fact]
    public void Deleted_WithManufacturerNumber_ListsItAsOldValue()
    {
        var article = Create();
        article.ManufacturerNumber = "HX-100";

        var changes = Wire(ArticleHistory.Deleted(article));

        Assert.Equal("HX-100", changes.Single(c => c.GetProperty("field").GetString() == "manufacturerNumber").GetProperty("old").GetString());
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

    /// <summary>A copy with the same id, vendor, category, prices, status and EANs, so that a test changes one attribute at a time.</summary>
    private static Article Copy(Article article)
    {
        var copy = new Article
        {
            Id = article.Id,
            Name = article.Name,
            VendorId = article.VendorId,
            Vendor = article.Vendor,
            CategoryId = article.CategoryId,
            Category = article.Category,
            BuyingPrice = article.BuyingPrice,
            SellingPrice = article.SellingPrice,
            IsActive = article.IsActive,
        };
        copy.Eans = article.Eans.Select(ean => new ArticleEan { Ean = ean.Ean, ArticleId = copy.Id }).ToList();
        return copy;
    }

    [Fact]
    public void Changed_ListsOnlyTheChangedFields_WithOldAndNewValues()
    {
        var before = Create("4006381333931");
        var after = Copy(before);
        after.Name = "Stumpenkerze blau";
        after.SellingPrice = 12m;

        var changes = Wire(ArticleHistory.Changed(before, after));

        Assert.Equal(["name", "sellingPrice"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.Equal("Stumpenkerze rot", changes[0].GetProperty("old").GetString());
        Assert.Equal("Stumpenkerze blau", changes[0].GetProperty("new").GetString());
        Assert.Equal(10m, changes[1].GetProperty("old").GetDecimal());
        Assert.Equal(12m, changes[1].GetProperty("new").GetDecimal());
    }

    [Fact]
    public void Changed_BuyingPrice_IsListed()
    {
        var before = Create();
        var after = Copy(before);
        after.BuyingPrice = 4.10m;

        var change = Assert.Single(Wire(ArticleHistory.Changed(before, after)));

        Assert.Equal("buyingPrice", change.GetProperty("field").GetString());
        Assert.Equal(3.98m, change.GetProperty("old").GetDecimal());
        Assert.Equal(4.10m, change.GetProperty("new").GetDecimal());
    }

    [Fact]
    public void Changed_VendorAndCategory_ListTheSnapshotsOldAndNew()
    {
        var before = Create();
        var after = Copy(before);
        var vendor = new Vendor { Name = "Lichterwelt", CalculationFactor = 2m };
        var category = new Category { Name = "Teelichter" };
        after.Vendor = vendor;
        after.VendorId = vendor.Id;
        after.Category = category;
        after.CategoryId = category.Id;

        var changes = Wire(ArticleHistory.Changed(before, after));

        Assert.Equal(["vendor", "category"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.Equal(Dekowelt.Id, changes[0].GetProperty("old").GetProperty("id").GetGuid());
        Assert.Equal("Dekowelt", changes[0].GetProperty("old").GetProperty("name").GetString());
        Assert.Equal(vendor.Id, changes[0].GetProperty("new").GetProperty("id").GetGuid());
        Assert.Equal("Lichterwelt", changes[0].GetProperty("new").GetProperty("name").GetString());
        Assert.Equal("Weihnachten | Kerzen", changes[1].GetProperty("old").GetProperty("displayName").GetString());
        Assert.Equal("Teelichter", changes[1].GetProperty("new").GetProperty("displayName").GetString());
    }

    [Fact]
    public void Changed_NoChange_IsEmpty()
    {
        var before = Create("4006381333931");

        Assert.Empty(ArticleHistory.Changed(before, Copy(before)));
    }

    [Fact]
    public void Changed_DoesNotListIsActive_ThatIsDeactivatedOrReactivated()
    {
        var before = Create();
        var after = Copy(before);
        after.Name = "Neu";
        after.IsActive = false;

        var changes = Wire(ArticleHistory.Changed(before, after));

        Assert.Equal(["name"], changes.Select(c => c.GetProperty("field").GetString()!));
    }

    [Fact]
    public void Changed_EanRemovedAndAdded_OneChangePerEan_RemovedFirst()
    {
        var before = Create("4006381333931", "96385074");
        var after = Copy(before);
        after.Eans.RemoveAll(ean => ean.Ean == "96385074");
        after.Eans.Add(new ArticleEan { Ean = "5012345678900", ArticleId = after.Id });

        var eans = Wire(ArticleHistory.Changed(before, after)).Where(c => c.GetProperty("field").GetString() == "ean").ToArray();

        Assert.Equal(2, eans.Length);
        Assert.Equal("96385074", eans[0].GetProperty("old").GetProperty("ean").GetString());
        Assert.Equal(JsonValueKind.Null, eans[0].GetProperty("new").ValueKind);
        Assert.Equal(JsonValueKind.Null, eans[1].GetProperty("old").ValueKind);
        Assert.Equal("5012345678900", eans[1].GetProperty("new").GetProperty("ean").GetString());
        Assert.False(eans[1].GetProperty("new").GetProperty("isCustom").GetBoolean());
    }

    [Fact]
    public void Changed_CustomEanAdded_IsMarkedAsCustom()
    {
        var before = Create();
        var after = Copy(before);
        after.Eans.Add(CustomEan("2100000000017", after));

        var ean = Assert.Single(Wire(ArticleHistory.Changed(before, after)));

        Assert.Equal("ean", ean.GetProperty("field").GetString());
        Assert.Equal("2100000000017", ean.GetProperty("new").GetProperty("ean").GetString());
        Assert.True(ean.GetProperty("new").GetProperty("isCustom").GetBoolean());
    }

    [Fact]
    public void Deactivated_ListsOnlyTheStatusChange_TrueToFalse()
    {
        var before = Create();
        var after = Copy(before);
        after.Name = "Neu";
        after.IsActive = false;

        var change = Assert.Single(Wire(ArticleHistory.Deactivated(before, after)));

        Assert.Equal("isActive", change.GetProperty("field").GetString());
        Assert.True(change.GetProperty("old").GetBoolean());
        Assert.False(change.GetProperty("new").GetBoolean());
    }

    [Fact]
    public void Reactivated_ListsOnlyTheStatusChange_FalseToTrue()
    {
        var before = Create();
        before.IsActive = false;
        var after = Copy(before);
        after.IsActive = true;

        var change = Assert.Single(Wire(ArticleHistory.Reactivated(before, after)));

        Assert.Equal("isActive", change.GetProperty("field").GetString());
        Assert.False(change.GetProperty("old").GetBoolean());
        Assert.True(change.GetProperty("new").GetBoolean());
    }

    [Fact]
    public void Deactivated_AndReactivated_AreEmptyWithoutAStatusChange()
    {
        var before = Create();
        var after = Copy(before);
        after.Name = "Neu";

        Assert.Empty(ArticleHistory.Deactivated(before, after));
        Assert.Empty(ArticleHistory.Reactivated(before, after));
    }

    [Fact]
    public void Deleted_ListsEveryAttribute_WithNewNull_AndEveryEan()
    {
        var article = Create("4006381333931", "96385074");

        var changes = Wire(ArticleHistory.Deleted(article));

        Assert.Equal(
            ["name", "vendor", "category", "buyingPrice", "sellingPrice", "isActive", "ean", "ean"],
            changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.All(changes, c => Assert.Equal(JsonValueKind.Null, c.GetProperty("new").ValueKind));
        Assert.Equal("Stumpenkerze rot", changes[0].GetProperty("old").GetString());
        Assert.Equal(Dekowelt.Id, changes[1].GetProperty("old").GetProperty("id").GetGuid());
        Assert.True(changes[5].GetProperty("old").GetBoolean());
        Assert.Equal("4006381333931", changes[6].GetProperty("old").GetProperty("ean").GetString());
        Assert.False(changes[6].GetProperty("old").GetProperty("isCustom").GetBoolean());
        Assert.Equal("96385074", changes[7].GetProperty("old").GetProperty("ean").GetString());
    }

    /// <summary>Marks the EAN as the main one, or none when null; the database sets the flag, so the test sets it directly.</summary>
    private static Article WithMain(Article article, string? ean)
    {
        foreach (var entry in article.Eans)
        {
            entry.IsMain = entry.Ean == ean;
        }

        return article;
    }

    [Fact]
    public void Changed_MainEanUnchanged_HasNoMainEanLine()
    {
        var before = WithMain(Create("4006381333931", "96385074"), "4006381333931");
        var after = Copy(before);
        after.Eans.Add(new ArticleEan { Ean = "5012345678900", ArticleId = after.Id });
        WithMain(after, "4006381333931");

        var changes = Wire(ArticleHistory.Changed(before, after));

        Assert.DoesNotContain("mainEan", changes.Select(c => c.GetProperty("field").GetString()!));
    }

    [Fact]
    public void Changed_SwitchOfTheMainEan_WritesOneMainEanLine_WithTheEanStrings()
    {
        var before = WithMain(Create("4006381333931", "96385074"), "4006381333931");
        var after = WithMain(Copy(before), "96385074");

        var change = Assert.Single(Wire(ArticleHistory.Changed(before, after)));

        Assert.Equal("mainEan", change.GetProperty("field").GetString());
        Assert.Equal("4006381333931", change.GetProperty("old").GetString());
        Assert.Equal("96385074", change.GetProperty("new").GetString());
    }

    [Fact]
    public void Changed_FirstEanOnAnArticleWithoutEans_WritesTheEanLineThenOneMainEanLineWithOldNull()
    {
        var before = Create();
        var after = Copy(before);
        after.Eans.Add(new ArticleEan { Ean = "4006381333931", ArticleId = after.Id });
        WithMain(after, "4006381333931");

        var changes = Wire(ArticleHistory.Changed(before, after));

        Assert.Equal(["ean", "mainEan"], changes.Select(c => c.GetProperty("field").GetString()!));
        var line = changes[1];
        Assert.Equal(JsonValueKind.Null, line.GetProperty("old").ValueKind);
        Assert.Equal("4006381333931", line.GetProperty("new").GetString());
    }

    [Fact]
    public void Changed_RemovalOfTheMainEan_WritesOneMainEanLine_ToTheNewMain_AfterTheEanLine()
    {
        var before = WithMain(Create("4006381333931", "96385074"), "4006381333931");
        var after = Copy(before);
        after.Eans.RemoveAll(ean => ean.Ean == "4006381333931");
        WithMain(after, "96385074");

        var changes = Wire(ArticleHistory.Changed(before, after));

        Assert.Equal(["ean", "mainEan"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.Equal("4006381333931", changes[1].GetProperty("old").GetString());
        Assert.Equal("96385074", changes[1].GetProperty("new").GetString());
    }

    [Fact]
    public void Changed_MainEanSetToNull_WritesOneMainEanLine_WithNewNull()
    {
        var before = WithMain(Create("4006381333931"), "4006381333931");
        var after = Copy(before);
        after.Eans.Clear();
        WithMain(after, null);

        var changes = Wire(ArticleHistory.Changed(before, after));

        Assert.Equal(["ean", "mainEan"], changes.Select(c => c.GetProperty("field").GetString()!));
        Assert.Equal("4006381333931", changes[1].GetProperty("old").GetString());
        Assert.Equal(JsonValueKind.Null, changes[1].GetProperty("new").ValueKind);
    }
}
