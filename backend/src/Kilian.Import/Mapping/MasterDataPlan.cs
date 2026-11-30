using System.Globalization;
using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Report;

namespace Kilian.Import.Mapping;

/// <summary>A tax rate to create. Tax rates with the same percentage become one, because kilian keeps percentages unique.</summary>
/// <param name="Id">The new id.</param>
/// <param name="Percentage">The rate in percent.</param>
public sealed record PlannedTaxRate(Guid Id, int Percentage);

/// <summary>A proceeds account to create.</summary>
/// <param name="Id">The new id.</param>
/// <param name="AccountNumber">The four-digit account number.</param>
/// <param name="Name">"Erlöskonto &lt;number&gt;".</param>
/// <param name="TaxRateId">The id of the planned tax rate.</param>
/// <param name="TaxRatePercentage">The percentage of that tax rate.</param>
public sealed record PlannedAccount(Guid Id, int AccountNumber, string Name, Guid TaxRateId, int TaxRatePercentage);

/// <summary>A vendor to create: the survivor of a vendor merge.</summary>
/// <param name="Id">The new id.</param>
/// <param name="SurvivorOldId">The old id of the survivor.</param>
/// <param name="Name">The name of the survivor.</param>
/// <param name="Factor">The factor of the merged vendor; null only in the preview of a blocked run, while its question is open.</param>
public sealed record PlannedVendor(Guid Id, int SurvivorOldId, string Name, decimal? Factor);

/// <summary>A category to create. Parents come before their sub-categories in the plan.</summary>
/// <param name="Id">The new id.</param>
/// <param name="OldId">The old category id.</param>
/// <param name="Name">The cleaned name.</param>
/// <param name="ParentId">The new id of the parent, null for a top-level category.</param>
/// <param name="ParentName">The name of the parent, null for a top-level category.</param>
/// <param name="ProceedsAccountId">The new id of the proceeds account.</param>
public sealed record PlannedCategory(Guid Id, int OldId, string Name, Guid? ParentId, string? ParentName, Guid ProceedsAccountId);

/// <summary>An article to create: the survivor of an article group, with the EANs of all its members.</summary>
/// <param name="Id">The new id.</param>
/// <param name="SurvivorOldId">The old id of the survivor.</param>
/// <param name="Name">The cleaned name of the survivor.</param>
/// <param name="ManufacturerNumber">The trimmed manufacturer number, null when empty.</param>
/// <param name="VendorId">The new id of the merged vendor.</param>
/// <param name="VendorName">The name of the merged vendor.</param>
/// <param name="CategoryId">The new id of the category.</param>
/// <param name="CategoryName">The name of the category.</param>
/// <param name="CategoryParentName">The name of the parent of the category, null for a top-level category.</param>
/// <param name="BuyingPrice">The buying price, kept or derived (research R13); 0 only in the preview of a blocked run while the factor is open.</param>
/// <param name="SellingPrice">The selling price.</param>
/// <param name="Eans">The normalised EANs.</param>
public sealed record PlannedArticle(
    Guid Id,
    int SurvivorOldId,
    string Name,
    string? ManufacturerNumber,
    Guid VendorId,
    string VendorName,
    Guid CategoryId,
    string CategoryName,
    string? CategoryParentName,
    decimal BuyingPrice,
    decimal SellingPrice,
    IReadOnlyList<string> Eans);

/// <summary>
/// The master data of one run: the records to create with new ids, the old-to-new maps (in memory only, research R6) and the counts per
/// kind for the report. Built from the old data and the merges; nothing is written here (data-model "Mapping to kilian").
/// </summary>
/// <param name="TaxRates">The tax rates to create.</param>
/// <param name="Accounts">The proceeds accounts to create.</param>
/// <param name="Vendors">The vendors to create.</param>
/// <param name="Categories">The categories to create, parents first.</param>
/// <param name="Articles">The articles to create.</param>
/// <param name="VendorIdByOldId">Every old vendor id (merged members included) to the new id of its merged vendor.</param>
/// <param name="CategoryIdByOldId">Every imported old category id to its new id.</param>
/// <param name="ArticleIdByOldId">Every old article id (merged members included) to the new id of its article.</param>
/// <param name="Locations">The stock locations to create (research R10).</param>
/// <param name="LocationIdByOldId">Every imported old place id to the new id of its location.</param>
/// <param name="Counts">Read, imported, merged and not imported per kind.</param>
public sealed record MasterDataPlan(
    IReadOnlyList<PlannedTaxRate> TaxRates,
    IReadOnlyList<PlannedAccount> Accounts,
    IReadOnlyList<PlannedVendor> Vendors,
    IReadOnlyList<PlannedCategory> Categories,
    IReadOnlyList<PlannedArticle> Articles,
    IReadOnlyDictionary<int, Guid> VendorIdByOldId,
    IReadOnlyDictionary<int, Guid> CategoryIdByOldId,
    IReadOnlyDictionary<int, Guid> ArticleIdByOldId,
    IReadOnlyList<PlannedLocation> Locations,
    IReadOnlyDictionary<int, Guid> LocationIdByOldId,
    IReadOnlyList<KindCount> Counts)
{
    /// <summary>
    /// Plans the master data. Runs <see cref="EmptyRecords.Find"/> (which adds the <c>notImportedEmpty</c> warnings) and
    /// <see cref="BuyingPrice.Derive"/> (<c>buyingPriceDerived</c>) for the imported articles.
    /// </summary>
    /// <param name="data">The old data.</param>
    /// <param name="vendors">The vendor merge.</param>
    /// <param name="groups">The article groups.</param>
    /// <param name="rows">All classified movement rows; they decide which places are imported (<see cref="LocationPlan"/>).</param>
    /// <param name="findings">Receives the warnings.</param>
    /// <returns>The plan.</returns>
    public static MasterDataPlan Build(
        LegacyData data,
        VendorMergeResult vendors,
        IReadOnlyList<ArticleGroup> groups,
        IReadOnlyList<MovementRowClass> rows,
        Findings findings)
    {
        var empty = EmptyRecords.Find(data, vendors, groups, findings);
        var rateByOld = data.TaxRates.ToDictionary(rate => rate.OldId);
        var accountByNumber = data.Accounts.Where(account => account.AccountNumber is not null)
            .GroupBy(account => account.AccountNumber!.Value)
            .ToDictionary(group => group.Key, group => group.First());
        var categoryByOld = data.Categories.ToDictionary(category => category.OldId);

        // Tax rates: one kilian rate per percentage.
        var rateIdByPercentage = new Dictionary<int, Guid>();
        var taxRates = new List<PlannedTaxRate>();
        foreach (var oldId in empty.TaxRateOldIds.OrderBy(id => id))
        {
            var percentage = rateByOld[oldId].Percentage;
            if (!rateIdByPercentage.ContainsKey(percentage))
            {
                var id = Guid.CreateVersion7();
                rateIdByPercentage[percentage] = id;
                taxRates.Add(new PlannedTaxRate(id, percentage));
            }
        }

        var accountIdByNumber = new Dictionary<int, Guid>();
        var accounts = new List<PlannedAccount>();
        foreach (var number in empty.AccountNumbers.OrderBy(key => key))
        {
            var percentage = rateByOld[accountByNumber[number].TaxRateOldId!.Value].Percentage;
            var id = Guid.CreateVersion7();
            accountIdByNumber[number] = id;
            accounts.Add(new PlannedAccount(id, number, $"Erlöskonto {number}", rateIdByPercentage[percentage], percentage));
        }

        var vendorIdByOld = new Dictionary<int, Guid>();
        var vendorBySurvivor = new Dictionary<int, PlannedVendor>();
        var plannedVendors = new List<PlannedVendor>();
        foreach (var group in vendors.Groups.Where(group => empty.VendorOldIds.Contains(group.SurvivorOldId)))
        {
            var planned = new PlannedVendor(Guid.CreateVersion7(), group.SurvivorOldId, group.Name, group.Factor);
            plannedVendors.Add(planned);
            vendorBySurvivor[group.SurvivorOldId] = planned;
            foreach (var oldId in group.OldIds)
            {
                vendorIdByOld[oldId] = planned.Id;
            }
        }

        // Categories: a parent is planned before its sub-categories.
        var categoryByPlannedOld = new Dictionary<int, PlannedCategory>();
        var plannedCategories = new List<PlannedCategory>();
        void PlanCategory(int oldId)
        {
            if (categoryByPlannedOld.ContainsKey(oldId))
            {
                return;
            }

            var category = categoryByOld[oldId];
            Guid? parentId = null;
            string? parentName = null;
            if (category.ParentOldId is { } parentOld)
            {
                PlanCategory(parentOld);
                parentId = categoryByPlannedOld[parentOld].Id;
                parentName = categoryByPlannedOld[parentOld].Name;
            }

            var planned = new PlannedCategory(
                Guid.CreateVersion7(),
                oldId,
                TextCleaner.Clean(category.Name).Text ?? string.Empty,
                parentId,
                parentName,
                accountIdByNumber[category.AccountNumber!.Value]);
            categoryByPlannedOld[oldId] = planned;
            plannedCategories.Add(planned);
        }

        foreach (var oldId in empty.CategoryOldIds.OrderBy(id => id))
        {
            PlanCategory(oldId);
        }

        var articleIdByOld = new Dictionary<int, Guid>();
        var plannedArticles = new List<PlannedArticle>();
        var waiting = new Dictionary<Guid, (string Vendor, List<int> Articles)>();
        foreach (var group in empty.ArticleGroups)
        {
            var survivor = group.Survivor;
            var vendor = vendorBySurvivor[group.VendorSurvivorOldId!.Value];
            var category = categoryByPlannedOld[survivor.CategoryOldId!.Value];
            decimal buying;
            if (BuyingPrice.Derive(group, data.StocktakePrices, vendor.Factor, findings).Price is { } price)
            {
                buying = price;
            }
            else if (vendor.Factor is null)
            {
                // The preview of a blocked run: the factor is still open, so the price is not derived. Never written.
                buying = 0m;
                if (!waiting.TryGetValue(vendor.Id, out var entry))
                {
                    entry = (vendor.Name, new List<int>());
                    waiting[vendor.Id] = entry;
                }

                entry.Articles.Add(survivor.OldId);
            }
            else
            {
                throw new InvalidOperationException($"Der Artikel {survivor.OldId} hat keinen Einkaufspreis.");
            }

            var id = Guid.CreateVersion7();
            foreach (var member in group.Members)
            {
                articleIdByOld[member.OldId] = id;
            }

            var number = survivor.ManufacturerNumber?.Trim();
            plannedArticles.Add(new PlannedArticle(
                id,
                survivor.OldId,
                TextCleaner.Clean(survivor.Name).Text ?? string.Empty,
                string.IsNullOrEmpty(number) ? null : number,
                vendor.Id,
                vendor.Name,
                category.Id,
                category.Name,
                category.ParentName,
                buying,
                survivor.SellingPrice!.Value,
                group.Eans));
        }

        foreach (var (_, (vendorName, articles)) in waiting)
        {
            findings.Add(new Finding(
                FindingSeverity.Warning,
                "buyingPriceDerived",
                articles,
                vendorName,
                articles.Count.ToString(CultureInfo.InvariantCulture),
                $"Der Einkaufspreis von {articles.Count} Artikeln wird nicht aus dem Verkaufspreis abgeleitet, solange der Faktor von "
                + $"\"{vendorName}\" offen ist."));
        }

        // Stock locations follow the same rule as the other records: imported when a carried-over movement uses them (FR-012, FR-007a).
        var locations = LocationPlan.Build(data, rows, ArticleMerge.GroupOfArticle(groups), findings);

        var importedVendorGroups = vendors.Groups.Where(group => empty.VendorOldIds.Contains(group.SurvivorOldId)).ToList();
        var counts = new List<KindCount>
        {
            Kind("Steuersätze", data.TaxRates.Count, taxRates.Count, empty.TaxRateOldIds.Count - taxRates.Count),
            Kind("Erlöskonten", data.Accounts.Count, accounts.Count, 0),
            Kind("Lieferanten", data.Vendors.Count, plannedVendors.Count, importedVendorGroups.Sum(group => group.OldIds.Count - 1)),
            Kind("Kategorien", data.Categories.Count, plannedCategories.Count, 0),
            Kind("Artikel", data.Articles.Count, plannedArticles.Count, empty.ArticleGroups.Sum(group => group.Members.Count - 1)),
            Kind("Lagerorte", data.Locations.Count(location => !location.IsBookkeeping), locations.Locations.Count, 0),
        };

        return new MasterDataPlan(
            taxRates,
            accounts,
            plannedVendors,
            plannedCategories,
            plannedArticles,
            vendorIdByOld,
            categoryByPlannedOld.ToDictionary(pair => pair.Key, pair => pair.Value.Id),
            articleIdByOld,
            locations.Locations,
            locations.IdByOldId,
            counts);
    }

    private static KindCount Kind(string kind, int read, int imported, int merged) =>
        new(kind, read, imported, merged, read - imported - merged);
}
