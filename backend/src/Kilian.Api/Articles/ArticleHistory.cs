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
    /// <summary><c>name</c>, <c>manufacturerNumber</c>, <c>vendor</c>, <c>category</c>, <c>buyingPrice</c>, <c>sellingPrice</c>, <c>isActive</c> and one <c>ean</c> per initial EAN; Old = null.</summary>
    public static IReadOnlyList<HistoryChange> Created(Article article)
    {
        // An absent manufacturer number, price (commission article, feature 017) or valuation is not listed (nothing was entered).
        var changes = HistoryChange.Created(Snapshot(article)).Where(change => !IsOptional(change.Field) || change.New is not null).ToList();
        changes.AddRange(article.Eans.Select(ean => new HistoryChange("ean", null, EanValue(ean))));
        if (MainEanOf(article) is { } main)
        {
            changes.Add(new HistoryChange("mainEan", null, JsonValue.Create(main)));
        }

        return changes;
    }

    /// <summary>
    /// Name, vendor, category, prices and EAN additions and removals in one list; <c>isActive</c> is never listed (see <see cref="Deactivated"/>).
    /// EANs follow the attributes: each removed EAN (old value, new null) first, then each added one (old null, new value). Empty when nothing changed.
    /// </summary>
    public static IReadOnlyList<HistoryChange> Changed(Article before, Article after)
    {
        var changes = HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field != "isActive").ToList();

        var keptEans = after.Eans.Select(ean => ean.Ean).ToHashSet(StringComparer.Ordinal);
        var previousEans = before.Eans.Select(ean => ean.Ean).ToHashSet(StringComparer.Ordinal);
        changes.AddRange(before.Eans
            .Where(ean => !keptEans.Contains(ean.Ean))
            .Select(ean => new HistoryChange("ean", EanValue(ean), null)));
        changes.AddRange(after.Eans
            .Where(ean => !previousEans.Contains(ean.Ean))
            .Select(ean => new HistoryChange("ean", null, EanValue(ean))));

        // After the ean changes: the main EAN as a plain string, null when the article had or has no EAN.
        var mainBefore = MainEanOf(before);
        var mainAfter = MainEanOf(after);
        if (mainBefore != mainAfter)
        {
            changes.Add(new HistoryChange("mainEan", mainBefore is null ? null : JsonValue.Create(mainBefore), mainAfter is null ? null : JsonValue.Create(mainAfter)));
        }

        return changes;
    }

    private static string? MainEanOf(Article article) => article.Eans.FirstOrDefault(ean => ean.IsMain)?.Ean;

    /// <summary>The single <c>isActive</c> change true to false; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Deactivated(Article before, Article after) => IsActiveChange(before, after);

    /// <summary>The single <c>isActive</c> change false to true; empty when the flag did not change.</summary>
    public static IReadOnlyList<HistoryChange> Reactivated(Article before, Article after) => IsActiveChange(before, after);

    /// <summary>Every tracked attribute of the deleted article as old value with New = null, its EANs included.</summary>
    public static IReadOnlyList<HistoryChange> Deleted(Article article)
    {
        var changes = HistoryChange.Deleted(Snapshot(article)).Where(change => !IsOptional(change.Field) || change.Old is not null).ToList();
        changes.AddRange(article.Eans.Select(ean => new HistoryChange("ean", EanValue(ean), null)));
        return changes;
    }

    private static bool IsOptional(string field) => field is "manufacturerNumber" or "buyingPrice" or "sellingPrice" or "valuation";

    private static IReadOnlyList<HistoryChange> IsActiveChange(Article before, Article after) =>
        HistoryChange.Changed(Snapshot(before), Snapshot(after)).Where(change => change.Field == "isActive").ToList();

    /// <summary>Tracked attributes in display order, as JSON values of their natural type.</summary>
    private static (string Field, JsonNode? Value)[] Snapshot(Article article) =>
    [
        ("name", JsonValue.Create(article.Name)),
        ("manufacturerNumber", article.ManufacturerNumber is null ? null : JsonValue.Create(article.ManufacturerNumber)),
        ("vendor", new JsonObject { ["id"] = article.VendorId, ["name"] = article.Vendor!.Name }),
        ("category", new JsonObject
        {
            ["id"] = article.CategoryId,
            ["displayName"] = CategoryDisplayName.Of(article.Category!.Name, article.Category.Parent?.Name),
        }),
        ("buyingPrice", JsonValue.Create(article.BuyingPrice)),
        ("sellingPrice", JsonValue.Create(article.SellingPrice)),
        ("valuation", article.Valuation is { } valuation ? JsonValue.Create(valuation) : null),
        ("isActive", JsonValue.Create(article.IsActive)),
    ];

    private static JsonObject EanValue(ArticleEan ean) => new() { ["ean"] = ean.Ean, ["isCustom"] = Ean.IsCustom(ean.Ean) };
}
