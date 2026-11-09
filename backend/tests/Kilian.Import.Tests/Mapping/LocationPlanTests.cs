using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;
using Kilian.Import.Tests.Support;

namespace Kilian.Import.Tests.Mapping;

/// <summary>
/// The stock locations (research R10, FR-012, FR-013): bookkeeping labels are checked, only places with imported use become locations,
/// boxes are named by their barcode, empty places are deactivated, names are unique and negative stock is reported.
/// </summary>
public sealed class LocationPlanTests
{
    private static readonly DateTime At = new(2021, 1, 10, 9, 0, 0);

    /// <summary>The four bookkeeping places with their expected labels.</summary>
    private static LegacyLocation[] Bookkeeping() =>
    [
        new(1, "Einkauf", null, true),
        new(2, "Verkauf", null, true),
        new(3, "Korrektur", null, true),
        new(44, "Shöpping Verkauf", null, true),
    ];

    private static LegacyData Data(IReadOnlyList<LegacyLocation> places, IReadOnlyList<LegacyArticle>? articles = null) => new(
        [new LegacyTaxRate(1, 20)],
        [new LegacyAccount(4000, 1)],
        [Fixtures.Vendor(1)],
        [Fixtures.Category(10)],
        articles ?? [Fixtures.Article(1), Fixtures.Article(2)],
        [.. Bookkeeping(), .. places],
        [],
        []);

    private static LegacyMovementRow Move(int id, int article, int from, int to, decimal amount) =>
        new(id, article, from, to, amount, At, null, null);

    private static (LocationPlanResult Plan, Findings Findings) Build(
        LegacyData data,
        IReadOnlyList<LegacyMovementRow> movements,
        IReadOnlyDictionary<int, int>? survivors = null)
    {
        var findings = new Findings();
        var rows = MovementClassifier.ClassifyAll(movements);
        var plan = LocationPlan.Build(data, rows, survivors ?? new Dictionary<int, int>(), findings);
        return (plan, findings);
    }

    [Fact]
    public void BookkeepingLabelsAsExpectedAreAccepted()
    {
        var data = Data([]);

        var exception = Record.Exception(() => BookkeepingPlaces.VerifyLabels(data.Locations));

        Assert.Null(exception);
    }

    [Fact]
    public void BookkeepingPlaceWithAnotherLabelIsAPreconditionError()
    {
        var places = Bookkeeping().Select(place => place.OldId == 44 ? new LegacyLocation(44, "Shop", null, true) : place).ToList();
        var data = Data([]) with { Locations = places };

        var exception = Assert.Throws<LegacyPreconditionException>(() => Build(data, []));

        Assert.Contains("44", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BookkeepingLabelsCompareTrimmedAndIgnoringCase()
    {
        var places = Bookkeeping().Select(place => place.OldId == 2 ? new LegacyLocation(2, "  verkauf ", null, true) : place).ToList();

        var exception = Record.Exception(() => BookkeepingPlaces.VerifyLabels(places));

        Assert.Null(exception);
    }

    [Fact]
    public void OnlyPlacesWithImportedUseBecomeLocations()
    {
        var data = Data([
            new LegacyLocation(4, "Geschäft STAW", null, false),
            new LegacyLocation(6, "Lager STAW", null, false),
            new LegacyLocation(8, "Lager Grafenegg", null, false),
            new LegacyLocation(9, "Nur Leerlauf", null, false),
        ]);
        var movements = new[]
        {
            Move(1, 1, BookkeepingPlaces.Purchase, 4, 5m),
            Move(2, 1, 4, 6, 1m),
            Move(3, 1, 9, 9, 2m),
        };

        var (plan, findings) = Build(data, movements);

        Assert.Equal(new[] { 4, 6 }, plan.Locations.Select(location => location.OldId));
        Assert.Equal(new[] { "Geschäft STAW", "Lager STAW" }, plan.Locations.Select(location => location.Name));
        Assert.Equal(new[] { 4, 6 }, plan.IdByOldId.Keys.Order());
        var notImported = findings.All.Where(finding => finding.Code == "notImportedEmpty").ToList();
        Assert.Equal(new[] { 8, 9 }, notImported.SelectMany(finding => finding.OldIds).Order());
        Assert.All(notImported, finding => Assert.Equal(FindingSeverity.Warning, finding.Severity));
    }

    [Fact]
    public void EmptyLabelBecomesKisteWithBarcode()
    {
        var data = Data([
            new LegacyLocation(13, "   ", "KIST-13", false),
            new LegacyLocation(14, null, "KIST-14", false),
        ]);

        var (plan, _) = Build(data, [Move(1, 1, BookkeepingPlaces.Purchase, 13, 2m), Move(2, 1, BookkeepingPlaces.Purchase, 14, 2m)]);

        Assert.Equal(["Kiste KIST-13", "Kiste KIST-14"], plan.Locations.Select(location => location.Name));
    }

    [Fact]
    public void PlaceWithZeroStockForEveryArticleIsDeactivated()
    {
        var data = Data([
            new LegacyLocation(4, "Geschäft STAW", null, false),
            new LegacyLocation(13, "Weihnachten 2", "KIST-13", false),
        ]);
        var movements = new[]
        {
            Move(1, 1, BookkeepingPlaces.Purchase, 13, 2m),
            Move(2, 1, 13, 4, 2m),
            Move(3, 2, BookkeepingPlaces.Purchase, 4, 1m),
        };

        var (plan, _) = Build(data, movements);

        Assert.False(plan.Locations.Single(location => location.OldId == 13).IsActive);
        Assert.True(plan.Locations.Single(location => location.OldId == 4).IsActive);
    }

    [Fact]
    public void PlaceWithStockOfOneArticleStaysActive()
    {
        var data = Data([new LegacyLocation(13, "Weihnachten 2", "KIST-13", false)]);
        var movements = new[]
        {
            Move(1, 1, BookkeepingPlaces.Purchase, 13, 2m),
            Move(2, 1, 13, BookkeepingPlaces.Correction, 1m),
        };

        var (plan, _) = Build(data, movements);

        Assert.True(plan.Locations.Single().IsActive);
    }

    [Fact]
    public void NamesEqualIgnoringCaseAreBlocking()
    {
        var data = Data([
            new LegacyLocation(4, "Lager", null, false),
            new LegacyLocation(6, "lager ", null, false),
        ]);
        var movements = new[]
        {
            Move(1, 1, BookkeepingPlaces.Purchase, 4, 1m),
            Move(2, 1, BookkeepingPlaces.Purchase, 6, 1m),
        };

        var (_, findings) = Build(data, movements);

        var duplicate = Assert.Single(findings.All, finding => finding.Code == "locationNameDuplicate");
        Assert.Equal(FindingSeverity.Blocking, duplicate.Severity);
        Assert.Equal(new[] { 4, 6 }, duplicate.OldIds.Order());
        Assert.True(findings.HasBlocking);
    }

    [Fact]
    public void NegativeFinalStockIsReportedAsWarning()
    {
        var data = Data([new LegacyLocation(4, "Geschäft STAW", null, false)]);
        var movements = new[]
        {
            Move(1, 1, 4, BookkeepingPlaces.Sale, 3m),
            Move(2, 2, BookkeepingPlaces.Purchase, 4, 1m),
        };

        var (plan, findings) = Build(data, movements);

        var negative = Assert.Single(findings.All, finding => finding.Code == "negativeStock");
        Assert.Equal(FindingSeverity.Warning, negative.Severity);
        Assert.Equal([1], negative.OldIds);
        Assert.True(plan.Locations.Single().IsActive);
    }

    [Fact]
    public void StockIsSummedPerSurvivingArticle()
    {
        // Article 2 merged into article 1: its stock at the place counts for article 1, so the sum is not negative.
        var data = Data([new LegacyLocation(4, "Geschäft STAW", null, false)]);
        var movements = new[]
        {
            Move(1, 2, BookkeepingPlaces.Purchase, 4, 2m),
            Move(2, 1, 4, BookkeepingPlaces.Sale, 1m),
        };
        var survivors = new Dictionary<int, int> { [1] = 1, [2] = 1 };

        var (_, findings) = Build(data, movements, survivors);

        Assert.DoesNotContain(findings.All, finding => finding.Code == "negativeStock");
    }

    [Fact]
    public void SkippedRowsDoNotMakeAPlaceUsed()
    {
        var data = Data([new LegacyLocation(4, "Geschäft STAW", null, false)]);
        var movements = new[] { Move(1, 1, 4, 4, 2m), Move(2, 1, 4, 4, 0m) };

        var (plan, findings) = Build(data, movements);

        Assert.Empty(plan.Locations);
        Assert.Single(findings.All, finding => finding.Code == "notImportedEmpty");
    }
}
