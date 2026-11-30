using System.Globalization;
using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Report;

namespace Kilian.Import.Mapping;

/// <summary>A stock location to create.</summary>
/// <param name="Id">The new id.</param>
/// <param name="OldId">The old place id.</param>
/// <param name="Name">The label, or "Kiste &lt;barcode&gt;" for an unnamed box.</param>
/// <param name="IsActive">False when the place's final stock is 0 for every article (FR-013).</param>
public sealed record PlannedLocation(Guid Id, int OldId, string Name, bool IsActive);

/// <summary>The stock locations to create and the old-to-new map of the places.</summary>
/// <param name="Locations">The locations, ascending by old id.</param>
/// <param name="IdByOldId">Every imported old place id to its new id.</param>
public sealed record LocationPlanResult(IReadOnlyList<PlannedLocation> Locations, IReadOnlyDictionary<int, Guid> IdByOldId);

/// <summary>
/// Plans the stock locations (research R10, FR-012, FR-013). The bookkeeping labels are checked first. Every other place with imported use
/// becomes a location, named by its label or by its barcode when unnamed. A place whose final stock is 0 for every article is created
/// deactivated. Final stock is computed from the rows that are carried over, per surviving article (FR-015), so the report can name
/// negative stock and duplicate names are blocking.
/// </summary>
public static class LocationPlan
{
    /// <summary>Plans the locations.</summary>
    /// <param name="data">The old data (places and articles).</param>
    /// <param name="rows">All classified movement rows.</param>
    /// <param name="survivorOfArticle">Old article id to the old id of its surviving article (<see cref="ArticleMerge.GroupOfArticle"/>).</param>
    /// <param name="findings">Receives <c>notImportedEmpty</c>, <c>locationNameDuplicate</c> (blocking) and <c>negativeStock</c>.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="LegacyPreconditionException">A bookkeeping place is missing or has another label.</exception>
    public static LocationPlanResult Build(
        LegacyData data,
        IReadOnlyList<MovementRowClass> rows,
        IReadOnlyDictionary<int, int> survivorOfArticle,
        Findings findings)
    {
        BookkeepingPlaces.VerifyLabels(data.Locations);
        var used = EmptyRecords.FindLocations(data, rows, findings);
        var locationByOld = data.Locations.ToDictionary(location => location.OldId);
        var articleNameByOld = data.Articles.ToDictionary(article => article.OldId, article => TextCleaner.Clean(article.Name).Text ?? string.Empty);

        // Final stock per (surviving article, place) from the carried-over rows (FR-015).
        var stock = new Dictionary<(int Article, int Place), decimal>();
        foreach (var row in rows.Where(row => row.Kind != MovementRowKind.Skipped))
        {
            var article = survivorOfArticle.GetValueOrDefault(row.Row.ArticleOldId, row.Row.ArticleOldId);
            foreach (var (place, delta) in MovementClassifier.Effects(row))
            {
                stock[(article, place)] = stock.GetValueOrDefault((article, place)) + delta;
            }
        }

        var placesWithStock = stock.Where(pair => pair.Value != 0m).Select(pair => pair.Key.Place).ToHashSet();
        var planned = used.Order().Select(place => new PlannedLocation(
            Guid.CreateVersion7(),
            place,
            NameOf(place, locationByOld),
            placesWithStock.Contains(place))).ToList();

        var nameByOld = planned.ToDictionary(location => location.OldId, location => location.Name);
        foreach (var group in planned.GroupBy(location => location.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            var ids = group.Select(location => location.OldId).ToList();
            findings.Add(new Finding(
                FindingSeverity.Blocking,
                "locationNameDuplicate",
                ids,
                group.Key,
                null,
                $"Der Lagerort-Name \"{group.Key}\" ist mehrfach vergeben (Lagerorte {string.Join(", ", ids)})."));
        }

        foreach (var ((article, place), value) in stock.Where(pair => pair.Value < 0m).OrderBy(pair => pair.Key.Place).ThenBy(pair => pair.Key.Article))
        {
            findings.Add(new Finding(
                FindingSeverity.Warning,
                "negativeStock",
                [article],
                articleNameByOld.GetValueOrDefault(article),
                value.ToString("0.###", ReportFormat.Culture),
                $"Der Bestand von Artikel {article} am Lagerort \"{nameByOld.GetValueOrDefault(place, place.ToString(CultureInfo.InvariantCulture))}\" "
                + $"ist negativ ({value.ToString("0.###", ReportFormat.Culture)})."));
        }

        return new LocationPlanResult(planned, planned.ToDictionary(location => location.OldId, location => location.Id));
    }

    /// <summary>The label, or "Kiste &lt;barcode&gt;" for an unnamed box (the old id when there is no barcode either).</summary>
    private static string NameOf(int place, IReadOnlyDictionary<int, LegacyLocation> locationByOld)
    {
        if (!locationByOld.TryGetValue(place, out var location))
        {
            return "Ort " + place.ToString(CultureInfo.InvariantCulture);
        }

        if (TextCleaner.Clean(location.Label).Text is { } label)
        {
            return label;
        }

        var barcode = TextCleaner.Clean(location.Barcode).Text;
        return "Kiste " + (barcode ?? place.ToString(CultureInfo.InvariantCulture));
    }
}
