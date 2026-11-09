using System.Globalization;
using Kilian.Import.Checks;
using Kilian.Import.Legacy;

namespace Kilian.Import.Mapping;

/// <summary>
/// The records that are imported after merging: which vendors, categories, accounts and tax rates have imported use (FR-007a).
/// Accounts are keyed by account number, tax rates by old id. <see cref="ArticleGroups"/> are the article groups that are imported;
/// the others have a missing vendor, category, name or selling price or an unusable category and are blocked by the checks.
/// </summary>
/// <param name="VendorOldIds">Old ids of the surviving vendors that are imported.</param>
/// <param name="CategoryOldIds">Old ids of the categories that are imported.</param>
/// <param name="AccountNumbers">Account numbers of the proceeds accounts that are imported.</param>
/// <param name="TaxRateOldIds">Old ids of the tax rates that are imported.</param>
/// <param name="ArticleGroups">The article groups that are imported, in the order of the input.</param>
public sealed record EmptyRecordsResult(
    IReadOnlySet<int> VendorOldIds,
    IReadOnlySet<int> CategoryOldIds,
    IReadOnlySet<int> AccountNumbers,
    IReadOnlySet<int> TaxRateOldIds,
    IReadOnlyList<ArticleGroup> ArticleGroups);

/// <summary>
/// Decides which records are not imported because nothing imported uses them, and reports each with <c>notImportedEmpty</c>.
/// Emptiness is decided after merging (FR-007a): a vendor whose articles all merged into another vendor is imported through that one.
/// </summary>
public static class EmptyRecords
{
    private const int MaxCategoryDepth = 2;

    /// <summary>Finds the records without imported use.</summary>
    /// <param name="data">The old data.</param>
    /// <param name="vendors">The vendor merge.</param>
    /// <param name="groups">The article groups after merging.</param>
    /// <param name="findings">Receives one <c>notImportedEmpty</c> warning per record that is not imported.</param>
    /// <returns>The imported records.</returns>
    public static EmptyRecordsResult Find(
        LegacyData data,
        VendorMergeResult vendors,
        IReadOnlyList<ArticleGroup> groups,
        Findings findings)
    {
        // A vendor whose question is still open (only in the preview of a blocked run) counts as imported without a factor.
        var open = vendors.Questions.Select(question => question.SurvivorOldId).ToHashSet();
        var lookups = new Lookups(
            vendors.Groups.ToDictionary(group => group.SurvivorOldId, group => group.Factor),
            vendors.Groups.Where(group => group.Factor is null && open.Contains(group.SurvivorOldId))
                .Select(group => group.SurvivorOldId)
                .ToHashSet(),
            data.Categories.ToDictionary(category => category.OldId),
            data.Accounts.Where(account => account.AccountNumber is not null)
                .GroupBy(account => account.AccountNumber!.Value)
                .ToDictionary(group => group.Key, group => group.First()),
            data.TaxRates.ToDictionary(rate => rate.OldId));

        var usable = groups.Where(group => IsUsable(group, lookups)).ToList();

        var vendorIds = usable.Select(group => group.VendorSurvivorOldId!.Value).ToHashSet();
        var categoryIds = new HashSet<int>();
        foreach (var group in usable)
        {
            AddCategory(group.Survivor.CategoryOldId!.Value, lookups, categoryIds);
        }

        var accountNumbers = categoryIds.Select(id => lookups.Categories[id].AccountNumber!.Value).ToHashSet();
        var taxRateIds = accountNumbers.Select(number => lookups.Accounts[number].TaxRateOldId!.Value).ToHashSet();

        foreach (var group in vendors.Groups.Where(group => !vendorIds.Contains(group.SurvivorOldId)))
        {
            Note(findings, [group.SurvivorOldId], group.Name, null, "Lieferant ohne übernommene Artikel; er wird nicht übernommen.");
        }

        foreach (var category in data.Categories.Where(category => !categoryIds.Contains(category.OldId)))
        {
            Note(
                findings,
                [category.OldId],
                TextCleaner.Clean(category.Name).Text,
                null,
                "Kategorie ohne übernommene Artikel; sie wird nicht übernommen.");
        }

        foreach (var account in data.Accounts.Where(account => account.AccountNumber is not { } number || !accountNumbers.Contains(number)))
        {
            Note(
                findings,
                [],
                null,
                account.AccountNumber?.ToString(CultureInfo.InvariantCulture) ?? "keine Nummer",
                "Erlöskonto ohne übernommene Kategorie; es wird nicht übernommen.");
        }

        foreach (var rate in data.TaxRates.Where(rate => !taxRateIds.Contains(rate.OldId)))
        {
            Note(
                findings,
                [rate.OldId],
                null,
                rate.Percentage.ToString(CultureInfo.InvariantCulture),
                "Steuersatz ohne übernommenes Erlöskonto; er wird nicht übernommen.");
        }

        return new EmptyRecordsResult(vendorIds, categoryIds, accountNumbers, taxRateIds, usable);
    }

    /// <summary>
    /// An article group is imported when its merged vendor has a factor (or a question about it is still open), its name and selling price
    /// are present and its category is valid (see <see cref="IsValidCategory"/>).
    /// </summary>
    private static bool IsUsable(ArticleGroup group, Lookups lookups)
    {
        var survivor = group.Survivor;
        if (group.VendorSurvivorOldId is not { } vendor
            || (lookups.Factors.GetValueOrDefault(vendor) is not > 0m && !lookups.OpenVendors.Contains(vendor)))
        {
            return false;
        }

        return TextCleaner.Clean(survivor.Name).Text is not null
            && survivor.SellingPrice is > 0m
            && survivor.CategoryOldId is { } category
            && IsValidCategory(category, lookups, depth: 0);
    }

    /// <summary>A category can be imported when its account is known and has a known tax rate, and so does its parent.</summary>
    private static bool IsValidCategory(int oldId, Lookups lookups, int depth)
    {
        if (depth > MaxCategoryDepth
            || !lookups.Categories.TryGetValue(oldId, out var category)
            || category.AccountNumber is not { } number
            || !lookups.Accounts.TryGetValue(number, out var account)
            || account.TaxRateOldId is not { } rate
            || !lookups.TaxRates.ContainsKey(rate))
        {
            return false;
        }

        return category.ParentOldId is not { } parent || IsValidCategory(parent, lookups, depth + 1);
    }

    /// <summary>Adds a category and its parent, which is imported with it.</summary>
    private static void AddCategory(int oldId, Lookups lookups, HashSet<int> categoryIds)
    {
        categoryIds.Add(oldId);
        if (lookups.Categories[oldId].ParentOldId is { } parent)
        {
            categoryIds.Add(parent);
        }
    }

    /// <summary>
    /// The storage places with imported use (FR-012, FR-007a): every non-bookkeeping place that is the source, destination or place of a
    /// row that is carried over. A place without such a row is not imported and gets a <c>notImportedEmpty</c> warning. Bookkeeping
    /// places never appear here.
    /// </summary>
    /// <param name="data">The old data (the places).</param>
    /// <param name="rows">All classified movement rows; skipped rows do not make a place used.</param>
    /// <param name="findings">Receives one <c>notImportedEmpty</c> warning per place that is not imported.</param>
    /// <returns>The old ids of the imported places.</returns>
    public static IReadOnlySet<int> FindLocations(LegacyData data, IReadOnlyList<MovementRowClass> rows, Findings findings)
    {
        var used = rows
            .Where(row => row.Kind != MovementRowKind.Skipped)
            .SelectMany(row => MovementClassifier.Effects(row).Select(effect => effect.Place))
            .ToHashSet();

        foreach (var location in data.Locations.Where(location => !location.IsBookkeeping && !used.Contains(location.OldId)))
        {
            Note(
                findings,
                [location.OldId],
                TextCleaner.Clean(location.Label).Text,
                null,
                "Lagerort ohne übernommene Bewegung; er wird nicht übernommen.");
        }

        return used;
    }

    private static void Note(Findings findings, IReadOnlyList<int> oldIds, string? name, string? value, string message) =>
        findings.Add(new Finding(FindingSeverity.Warning, "notImportedEmpty", oldIds, name, value, message));

    private sealed record Lookups(
        IReadOnlyDictionary<int, decimal?> Factors,
        IReadOnlySet<int> OpenVendors,
        IReadOnlyDictionary<int, LegacyCategory> Categories,
        IReadOnlyDictionary<int, LegacyAccount> Accounts,
        IReadOnlyDictionary<int, LegacyTaxRate> TaxRates);
}
