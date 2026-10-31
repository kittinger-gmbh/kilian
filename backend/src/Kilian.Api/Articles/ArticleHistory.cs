using System.Text.Json.Nodes;
using Kilian.Api.Categories;
using Kilian.Api.History;

namespace Kilian.Api.Articles;

/// <summary>
/// Builds the <see cref="HistoryEntry.Changes"/> payload per article event (research R8), from the shared <see cref="HistoryChange"/> helper.
/// The vendor and the category are snapshots (<see cref="Article.Vendor"/>, <see cref="Article.Category"/> and the category's parent must be
/// loaded), so the history stays readable after renames and deletions. Each EAN is one change with <c>old</c> or <c>new</c> set to <c>{ean, isCustom}</c> (isCustom by the rule of <see cref="Ean.IsCustom"/>, because the database computes the column only when it saves).
/// </summary>
public static class ArticleHistory
{
    /// <summary><c>name</c>, <c>vendor</c>, <c>category</c>, <c>buyingPrice</c>, <c>sellingPrice</c>, <c>isActive</c> and one <c>ean</c> per initial EAN; Old = null.</summary>
    public static IReadOnlyList<HistoryChange> Created(Article article)
    {
        var changes = HistoryChange.Created(Snapshot(article)).ToList();
        changes.AddRange(article.Eans.Select(ean => new HistoryChange("ean", null, EanValue(ean))));
        return changes;
    }

    /// <summary>Completed by US4 (name, vendor, category, prices, EAN additions and removals).</summary>
    public static IReadOnlyList<HistoryChange> Changed(Article before, Article after) =>
        throw new NotImplementedException("Article changes are recorded by US4 (T045).");

    /// <summary>Completed by US4 (all attributes and EANs as old values with New = null).</summary>
    public static IReadOnlyList<HistoryChange> Deleted(Article article) =>
        throw new NotImplementedException("Article deletion is recorded by US4 (T045).");

    /// <summary>Tracked attributes in display order, as JSON values of their natural type.</summary>
    private static (string Field, JsonNode? Value)[] Snapshot(Article article) =>
    [
        ("name", JsonValue.Create(article.Name)),
        ("vendor", new JsonObject { ["id"] = article.VendorId, ["name"] = article.Vendor!.Name }),
        ("category", new JsonObject
        {
            ["id"] = article.CategoryId,
            ["displayName"] = CategoryDisplayName.Of(article.Category!.Name, article.Category.Parent?.Name),
        }),
        ("buyingPrice", JsonValue.Create(article.BuyingPrice)),
        ("sellingPrice", JsonValue.Create(article.SellingPrice)),
        ("isActive", JsonValue.Create(article.IsActive)),
    ];

    private static JsonObject EanValue(ArticleEan ean) => new() { ["ean"] = ean.Ean, ["isCustom"] = Ean.IsCustom(ean.Ean) };
}
