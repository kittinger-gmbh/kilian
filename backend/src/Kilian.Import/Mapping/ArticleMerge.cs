using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Report;

namespace Kilian.Import.Mapping;

/// <summary>One article of kilian: the survivor of a merge group and the members it replaces (research R7).</summary>
/// <param name="Survivor">The newest member (old <c>timestamp</c>, then higher old id). Its name, category, prices and manufacturer number are used.</param>
/// <param name="Members">All members of the group, ascending by old id; a singleton is its own only member.</param>
/// <param name="Eans">The distinct normalised EANs of all members (valid ones only), in member order.</param>
/// <param name="VendorSurvivorOldId">The old id of the surviving vendor of the merged vendor; null when the article has no known vendor.</param>
public sealed record ArticleGroup(
    LegacyArticle Survivor,
    IReadOnlyList<LegacyArticle> Members,
    IReadOnlyList<string> Eans,
    int? VendorSurvivorOldId);

/// <summary>
/// Merges articles with the same merged vendor and the same manufacturer number (trimmed, ignoring case). Articles without a
/// manufacturer number, or without a known vendor, never group.
/// </summary>
public static class ArticleMerge
{
    /// <summary>
    /// Groups the articles and reports <c>articlesMerged</c> and <c>manufacturerNumberShared</c> warnings for every group of more than one.
    /// </summary>
    /// <param name="articles">All old articles.</param>
    /// <param name="vendors">The vendor merge, which decides the merged vendor of each article.</param>
    /// <param name="findings">Receives the warnings.</param>
    /// <returns>One group per surviving article, in order of the lowest old id of the group.</returns>
    public static IReadOnlyList<ArticleGroup> Merge(
        IReadOnlyList<LegacyArticle> articles,
        VendorMergeResult vendors,
        Findings findings)
    {
        var vendorNames = vendors.Groups.ToDictionary(group => group.SurvivorOldId, group => group.Name);
        var order = new List<List<LegacyArticle>>();
        var byKey = new Dictionary<(int VendorSurvivor, string Number), List<LegacyArticle>>();

        foreach (var article in articles.OrderBy(candidate => candidate.OldId))
        {
            var number = article.ManufacturerNumber?.Trim();
            var vendorSurvivor = VendorSurvivor(article, vendors);
            if (string.IsNullOrEmpty(number) || vendorSurvivor is null)
            {
                order.Add([article]);
                continue;
            }

            var key = (vendorSurvivor.Value, number.ToUpperInvariant());
            if (!byKey.TryGetValue(key, out var group))
            {
                group = [];
                byKey[key] = group;
                order.Add(group);
            }

            group.Add(article);
        }

        var result = new List<ArticleGroup>();
        foreach (var members in order)
        {
            var survivor = members.OrderByDescending(article => article.CreatedAt).ThenByDescending(article => article.OldId).First();
            var eans = members.Select(article => EanChecks.Normalise(article.Ean)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            var vendorSurvivor = VendorSurvivor(survivor, vendors);

            if (members.Count > 1)
            {
                Warn(findings, members, survivor, vendorSurvivor is { } id ? vendorNames.GetValueOrDefault(id) : null);
            }

            result.Add(new ArticleGroup(survivor, members, eans, vendorSurvivor));
        }

        return result;
    }

    /// <summary>The map from every old article id to the old id of its surviving article.</summary>
    /// <param name="groups">The groups from <see cref="Merge"/>.</param>
    /// <returns>Old article id to surviving old article id.</returns>
    public static IReadOnlyDictionary<int, int> GroupOfArticle(IReadOnlyList<ArticleGroup> groups)
    {
        var map = new Dictionary<int, int>();
        foreach (var group in groups)
        {
            foreach (var member in group.Members)
            {
                map[member.OldId] = group.Survivor.OldId;
            }
        }

        return map;
    }

    private static int? VendorSurvivor(LegacyArticle article, VendorMergeResult vendors) =>
        article.VendorOldId is { } id && vendors.SurvivorByVendorOldId.TryGetValue(id, out var survivor) ? survivor : null;

    private static void Warn(Findings findings, List<LegacyArticle> members, LegacyArticle survivor, string? vendorName)
    {
        var ids = members.Select(member => member.OldId).ToList();
        var number = survivor.ManufacturerNumber?.Trim() ?? string.Empty;
        var name = TextCleaner.Clean(survivor.Name).Text ?? string.Empty;

        findings.Add(new Finding(
            FindingSeverity.Warning,
            "articlesMerged",
            ids,
            name,
            null,
            $"Artikel {string.Join(", ", ids)} zusammengeführt → {survivor.OldId}."));

        var listed = string.Join("; ", members.Select(member =>
            $"Nr. {member.OldId} \"{TextCleaner.Clean(member.Name).Text}\", EAN {EanChecks.Normalise(member.Ean) ?? "keine"}, "
            + $"angelegt {member.CreatedAt.ToString("dd.MM.yyyy HH:mm", ReportFormat.Culture)}"));
        findings.Add(new Finding(
            FindingSeverity.Warning,
            "manufacturerNumberShared",
            ids,
            null,
            number,
            $"Lieferant \"{vendorName}\", Herstellernummer \"{number}\" auf {members.Count} Artikeln: {listed}."));
    }
}
