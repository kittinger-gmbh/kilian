using System.Globalization;
using Kilian.Api.Articles;
using Kilian.Api.Categories;
using Kilian.Api.Vendors;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;
using Kilian.Import.Report;

namespace Kilian.Import.Checks;

/// <summary>
/// The blocking checks on the old data that run before any merge (data-model "Checks", research R7 "Order"): vendor factors, article and
/// category rules and value ranges. Nothing is changed; the findings go to the collector.
/// </summary>
public static class Checks
{
    /// <summary>The smallest calculation factor kilian accepts.</summary>
    public const decimal FactorMinimum = 1.00m;

    /// <summary>The largest calculation factor kilian accepts.</summary>
    public const decimal FactorMaximum = 9.99m;

    /// <summary>The largest price kilian accepts.</summary>
    public const decimal PriceMaximum = 99999.99m;

    /// <summary>
    /// Runs the article, category and value checks on every old article and on the vendors and categories they use.
    /// Blocking findings are added for: unknown or missing vendor, category, name or selling price, articles in a category with
    /// sub-categories, categories with articles (or a sub-category with articles) whose account is unknown or has no known tax rate
    /// or whose name is empty, vendor factors (missing or outside 1.00–9.99), prices above 99,999.99, and names or manufacturer
    /// numbers longer than kilian allows.
    /// </summary>
    /// <param name="data">The old data.</param>
    /// <param name="findings">Receives the findings in the order they are found.</param>
    public static void RunArticleChecks(LegacyData data, Findings findings)
    {
        var vendors = data.Vendors.ToDictionary(vendor => vendor.OldId);
        var categories = data.Categories.ToDictionary(category => category.OldId);
        var parentIds = data.Categories.Where(category => category.ParentOldId is not null)
            .Select(category => category.ParentOldId!.Value)
            .ToHashSet();
        var usedVendorIds = data.Articles.Where(article => article.VendorOldId is { } id && vendors.ContainsKey(id))
            .Select(article => article.VendorOldId!.Value)
            .ToHashSet();
        var usedCategoryIds = data.Articles.Where(article => article.CategoryOldId is { } id && categories.ContainsKey(id))
            .Select(article => article.CategoryOldId!.Value)
            .ToHashSet();

        // A parent of a used category is imported with it, so its account is checked as well.
        foreach (var parent in data.Categories
            .Where(category => usedCategoryIds.Contains(category.OldId) && category.ParentOldId is not null)
            .Select(category => category.ParentOldId!.Value)
            .ToList())
        {
            usedCategoryIds.Add(parent);
        }

        CheckVendors(data.Vendors, usedVendorIds, findings);
        CheckCategories(data, usedCategoryIds, findings);

        foreach (var article in data.Articles)
        {
            CheckArticle(article, vendors, categories, parentIds, findings);
        }
    }

    /// <summary>
    /// Warns for every vendor, category and article name from which control characters were removed (check <c>textCleaned</c>).
    /// </summary>
    /// <param name="data">The old data.</param>
    /// <param name="findings">Receives the warnings.</param>
    public static void RunTextChecks(LegacyData data, Findings findings)
    {
        foreach (var vendor in data.Vendors)
        {
            AddTextCleaned(vendor.OldId, vendor.Name, "Lieferant", findings);
        }

        foreach (var category in data.Categories)
        {
            AddTextCleaned(category.OldId, category.Name, "Kategorie", findings);
        }

        foreach (var article in data.Articles)
        {
            AddTextCleaned(article.OldId, article.Name, "Artikel", findings);
        }
    }

    private static void AddTextCleaned(int oldId, string? raw, string kind, Findings findings)
    {
        var cleaned = TextCleaner.Clean(raw);
        if (cleaned.ControlCharactersRemoved)
        {
            findings.Add(new Finding(
                FindingSeverity.Warning,
                "textCleaned",
                [oldId],
                cleaned.Text,
                kind,
                "Steuerzeichen wurden aus der Bezeichnung entfernt."));
        }
    }

    private static void CheckVendors(IReadOnlyList<LegacyVendor> vendors, HashSet<int> usedVendorIds, Findings findings)
    {
        foreach (var vendor in vendors.Where(vendor => usedVendorIds.Contains(vendor.OldId)))
        {
            var name = TextCleaner.Clean(vendor.Name).Text;
            if (vendor.Factor is null)
            {
                findings.Add(OutOfRange(vendor.OldId, name, "Kalkulationsfaktor", null, "fehlt; der Lieferant braucht einen Faktor."));
            }
            else if (vendor.Factor < FactorMinimum || vendor.Factor > FactorMaximum)
            {
                findings.Add(OutOfRange(
                    vendor.OldId,
                    name,
                    "Kalkulationsfaktor",
                    Factor(vendor.Factor.Value),
                    $"liegt außerhalb von {Money(FactorMinimum)} bis {Money(FactorMaximum)}."));
            }

            if (name is { Length: > Vendor.NameMaxLength })
            {
                findings.Add(OutOfRange(vendor.OldId, name, "Lieferantenname", null, $"hat mehr als {Vendor.NameMaxLength} Zeichen."));
            }
        }
    }

    /// <summary>
    /// Checks the categories that are used by an article or are the parent of one: the account must exist with a known tax rate
    /// (<c>categoryUnknownAccount</c>) and the name must not be empty after cleaning (<c>categoryNoName</c>).
    /// </summary>
    private static void CheckCategories(LegacyData data, HashSet<int> usedCategoryIds, Findings findings)
    {
        var accounts = data.Accounts.Where(account => account.AccountNumber is not null)
            .GroupBy(account => account.AccountNumber!.Value)
            .ToDictionary(group => group.Key, group => group.First());
        var taxRateIds = data.TaxRates.Select(rate => rate.OldId).ToHashSet();

        foreach (var category in data.Categories.Where(category => usedCategoryIds.Contains(category.OldId)))
        {
            var name = TextCleaner.Clean(category.Name).Text;
            var account = category.AccountNumber?.ToString(CultureInfo.InvariantCulture);
            if (category.AccountNumber is not { } number || !accounts.TryGetValue(number, out var proceeds))
            {
                findings.Add(new Finding(
                    FindingSeverity.Blocking,
                    "categoryUnknownAccount",
                    [category.OldId],
                    name,
                    account,
                    "Die Kategorie hat Artikel, aber ihr Konto ist nicht in den Konten übernommen."));
            }
            else if (proceeds.TaxRateOldId is not { } rate || !taxRateIds.Contains(rate))
            {
                findings.Add(new Finding(
                    FindingSeverity.Blocking,
                    "categoryUnknownAccount",
                    [category.OldId],
                    name,
                    account,
                    "Die Kategorie hat Artikel, aber der Steuersatz ihres Kontos fehlt oder ist unbekannt."));
            }

            if (name is null)
            {
                findings.Add(new Finding(
                    FindingSeverity.Blocking,
                    "categoryNoName",
                    [category.OldId],
                    null,
                    account,
                    "Die Kategorie hat Artikel (oder eine Unterkategorie mit Artikeln), aber keine Bezeichnung."));
            }

            if (name is { Length: > Category.NameMaxLength })
            {
                findings.Add(OutOfRange(category.OldId, name, "Kategoriename", null, $"hat mehr als {Category.NameMaxLength} Zeichen."));
            }
        }
    }

    private static void CheckArticle(
        LegacyArticle article,
        IReadOnlyDictionary<int, LegacyVendor> vendors,
        IReadOnlyDictionary<int, LegacyCategory> categories,
        HashSet<int> parentIds,
        Findings findings)
    {
        var name = TextCleaner.Clean(article.Name).Text;
        var ean = string.IsNullOrWhiteSpace(article.Ean) ? null : article.Ean.Trim();

        if (article.VendorOldId is not { } vendorId || !vendors.ContainsKey(vendorId))
        {
            Add(findings, "articleNoVendor", article, name, ean, "Der Artikel hat keinen Lieferanten oder der Lieferant existiert nicht.");
        }

        if (article.CategoryOldId is not { } categoryId || !categories.ContainsKey(categoryId))
        {
            Add(findings, "articleNoCategory", article, name, ean, "Der Artikel hat keine Kategorie oder die Kategorie existiert nicht.");
        }

        if (name is null)
        {
            Add(findings, "articleNoName", article, null, ean, "Der Artikel hat keine Bezeichnung.");
        }

        if (article.SellingPrice is not > 0m)
        {
            Add(findings, "articleNoSellingPrice", article, name, ean, "Der Verkaufspreis fehlt oder ist nicht größer als 0.");
        }

        if (article.CategoryOldId is { } existingCategory && parentIds.Contains(existingCategory))
        {
            Add(
                findings,
                "articleInParentCategory",
                article,
                name,
                ean,
                "Die Kategorie hat Unterkategorien; der Artikel muss einer Unterkategorie zugeordnet werden.");
        }

        if (article.BuyingPrice is > PriceMaximum)
        {
            findings.Add(ArticleOutOfRange(article.OldId, name, "Einkaufspreis", Money(article.BuyingPrice.Value), $"liegt über {Money(PriceMaximum)}."));
        }

        if (article.SellingPrice is > PriceMaximum)
        {
            findings.Add(ArticleOutOfRange(article.OldId, name, "Verkaufspreis", Money(article.SellingPrice.Value), $"liegt über {Money(PriceMaximum)}."));
        }

        if (name is { Length: > Article.NameMaxLength })
        {
            findings.Add(ArticleOutOfRange(article.OldId, name, "Bezeichnung", null, $"hat mehr als {Article.NameMaxLength} Zeichen."));
        }

        var manufacturerNumber = article.ManufacturerNumber?.Trim();
        if (manufacturerNumber is { Length: > Article.ManufacturerNumberMaxLength })
        {
            findings.Add(ArticleOutOfRange(
                article.OldId,
                name,
                "Herstellernummer",
                manufacturerNumber,
                $"hat mehr als {Article.ManufacturerNumberMaxLength} Zeichen."));
        }
    }

    private static void Add(Findings findings, string code, LegacyArticle article, string? name, string? ean, string message) =>
        findings.Add(new Finding(FindingSeverity.Blocking, code, [article.OldId], name, ean, message, ArticleLevel: true));

    private static Finding ArticleOutOfRange(int oldId, string? name, string field, string? value, string reason) =>
        OutOfRange(oldId, name, field, value, reason) with { ArticleLevel = true };

    private static Finding OutOfRange(int oldId, string? name, string field, string? value, string reason) =>
        new(FindingSeverity.Blocking, "valueOutOfRange", [oldId], name, value, $"Feld \"{field}\" {reason}");

    private static string Money(decimal value) => value.ToString("#,##0.00", ReportFormat.Culture);

    private static string Factor(decimal value) => value.ToString("0.0#", ReportFormat.Culture);
}
