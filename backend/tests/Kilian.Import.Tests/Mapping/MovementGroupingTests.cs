using Kilian.Api.Stock;
using Kilian.Import.Checks;
using Kilian.Import.Legacy;
using Kilian.Import.Mapping;

namespace Kilian.Import.Tests.Mapping;

/// <summary>
/// Grouping of the carried-over old rows into kilian movements (research R8, FR-017, FR-017a). Task T044 implements it; these tests are the
/// contract, so they stay red until then.
/// </summary>
public sealed class MovementGroupingTests
{
    private static readonly Guid Shop = Guid.CreateVersion7();

    private static readonly Guid Warehouse = Guid.CreateVersion7();

    private static readonly Guid Schaut = Guid.CreateVersion7();

    private static readonly Guid Mayer = Guid.CreateVersion7();

    private static readonly DateTime At = new(2021, 1, 10, 9, 0, 0);

    private static PlannedArticle Article(int oldId, string name, Guid vendor) => new(
        Guid.CreateVersion7(),
        oldId,
        name,
        null,
        vendor,
        vendor == Schaut ? "Schaut" : "Mayer",
        Guid.CreateVersion7(),
        "Herren",
        null,
        10m,
        20m,
        []);

    /// <summary>A master data plan holding the articles and the two places 4 (Shop) and 6 (Warehouse).</summary>
    private static MasterDataPlan Plan(IReadOnlyList<PlannedArticle> articles) => new(
        [],
        [],
        [],
        [],
        articles,
        new Dictionary<int, Guid>(),
        new Dictionary<int, Guid>(),
        articles.ToDictionary(article => article.SurvivorOldId, article => article.Id),
        [new PlannedLocation(Shop, 4, "Geschäft STAW", true), new PlannedLocation(Warehouse, 6, "Lager STAW", true)],
        new Dictionary<int, Guid> { [4] = Shop, [6] = Warehouse },
        []);

    private static MasterDataPlan Plan(params PlannedArticle[] articles) => Plan((IReadOnlyList<PlannedArticle>)articles);

    private static LegacyMovementRow Row(int id, int article, int from, int to, decimal amount, string? comment = null, DateTime? at = null) =>
        new(id, article, from, to, amount, at ?? At, comment, "DOMAIN\\olduser");

    private static List<MovementRowClass> Classified(params LegacyMovementRow[] rows) => rows.Select(MovementClassifier.Classify).ToList();

    private static MovementGroupingResult Group(IReadOnlyList<MovementRowClass> rows, MasterDataPlan plan, Findings? findings = null) =>
        MovementGrouping.Group(rows, plan, findings ?? new Findings());

    [Fact]
    public void RowsWithTheSameKeyFormOneDelivery()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut), Article(2, "Socke", Schaut));
        var result = Group(Classified(Row(1, 1, 1, 4, 5m, "Wareneingang"), Row(2, 2, 1, 4, 3m, "Wareneingang")), plan);

        var movement = Assert.Single(result.Movements);
        Assert.Equal(MovementType.Delivery, movement.Type);
        Assert.Equal(MovementReasonKey.Purchase, movement.Reason);
        Assert.Equal(Schaut, movement.VendorId);
        Assert.Equal(new[] { Shop }, movement.Locations);
        Assert.Equal(new[] { 1, 2 }, movement.RowIds);
        Assert.Equal(2, movement.Lines.Count);
        Assert.Equal(5m, movement.Lines.Single(line => line.ArticleOldId == 1).Counts.Single().Quantity);
        Assert.Equal(0, result.EmptyGroups);
    }

    [Fact]
    public void CommentSplitsMovements()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut));
        var rows = Classified(
            Row(1, 1, 1, 4, 5m, "Wareneingang"),
            Row(2, 1, 1, 4, 5m, "Retoure"));

        var result = Group(rows, plan);

        Assert.Equal(2, result.Movements.Count);
    }

    [Fact]
    public void TimestampIsTruncatedToTheSecond()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut), Article(2, "Socke", Schaut));
        var rows = Classified(
            Row(1, 1, 1, 4, 5m, at: new DateTime(2021, 1, 10, 9, 0, 0, 100)),
            Row(2, 2, 1, 4, 5m, at: new DateTime(2021, 1, 10, 9, 0, 0, 900)),
            Row(3, 2, 1, 4, 5m, at: new DateTime(2021, 1, 10, 9, 0, 1)));

        var result = Group(rows, plan);

        Assert.Equal(2, result.Movements.Count);
        Assert.Equal(new[] { 1, 2 }, result.Movements.First().RowIds);
    }

    [Fact]
    public void SourceAndDestinationArePartOfTheKey()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut));
        var result = Group(Classified(Row(1, 1, 4, 6, 2m), Row(2, 1, 6, 4, 2m)), plan);

        Assert.Equal(2, result.Movements.Count);
        Assert.All(result.Movements, movement => Assert.Equal(MovementType.Transfer, movement.Type));
    }

    [Fact]
    public void DeliveriesAreSplitPerVendor()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut), Article(2, "Mantel", Mayer));
        var result = Group(Classified(Row(1, 1, 1, 4, 5m, "Wareneingang"), Row(2, 2, 1, 4, 3m, "Wareneingang")), plan);

        Assert.Equal(2, result.Movements.Count);
        Assert.Equal(new[] { Mayer, Schaut }.Order(), result.Movements.Select(movement => movement.VendorId!.Value).Order());
        Assert.All(result.Movements, movement => Assert.Single(movement.Lines));
    }

    [Fact]
    public void SameArticleAndLocationInOneGroupAreSummed()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut));
        var result = Group(Classified(Row(1, 1, 1, 4, 2m, "Wareneingang"), Row(2, 1, 1, 4, 3m, "Wareneingang")), plan);

        var line = Assert.Single(Assert.Single(result.Movements).Lines);
        Assert.Equal(5m, Assert.Single(line.Counts).Quantity);
    }

    [Fact]
    public void CorrectionLineSummingToZeroIsDropped()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut), Article(2, "Socke", Schaut));
        var rows = new List<MovementRowClass>
        {
            Correction(Row(1, 1, 3, 4, 2m, "Inventur"), 3, 4, 4, 2m),
            Correction(Row(2, 1, 3, 4, 2m, "Inventur"), 3, 4, 4, -2m),
            Correction(Row(3, 2, 3, 4, 2m, "Inventur"), 3, 4, 4, 1m),
        };

        var result = Group(rows, plan);

        var movement = Assert.Single(result.Movements);
        Assert.Equal(new[] { 2 }, movement.Lines.Select(line => line.ArticleOldId));
        Assert.Equal(0, result.EmptyGroups);
    }

    [Fact]
    public void EmptyGroupIsSkippedAndCounted()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut));
        var rows = new List<MovementRowClass>
        {
            Correction(Row(1, 1, 3, 4, 2m, "Inventur"), 3, 4, 4, 2m),
            Correction(Row(2, 1, 3, 4, 2m, "Inventur"), 3, 4, 4, -2m),
        };
        var findings = new Findings();

        var result = Group(rows, plan, findings);

        Assert.Empty(result.Movements);
        Assert.Equal(1, result.EmptyGroups);
        Assert.Contains(findings.All, finding => finding.Code == "movementRowsSkipped");
    }

    [Fact]
    public void MoreThan500LinesAreSplitIntoOrderedChunks()
    {
        var articles = Enumerable.Range(1, 501).Select(i => Article(i, $"Artikel {i:000}", Schaut)).ToArray();
        var rows = Enumerable.Range(1, 501).Select(i => Row(i, i, 1, 4, 1m, "Wareneingang")).ToList();

        var result = Group(Classified(rows.ToArray()), Plan(articles));

        Assert.Equal(2, result.Movements.Count);
        Assert.Equal(500, result.Movements[0].Lines.Count);
        Assert.Single(result.Movements[1].Lines);
        Assert.Equal("Artikel 001", result.Movements[0].Lines[0].ArticleName);
        Assert.Equal("Artikel 500", result.Movements[0].Lines[499].ArticleName);
        Assert.Equal("Artikel 501", result.Movements[1].Lines[0].ArticleName);
    }

    [Fact]
    public void BaseStockIsTheRunningStockOfThePairBeforeTheMovement()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut));
        var rows = Classified(
            Row(3, 1, 4, 2, 2m, "Verkauf", new DateTime(2021, 1, 3, 9, 0, 0)),
            Row(2, 1, BookkeepingPlaces.Correction, 4, 5m, "Inventur", new DateTime(2021, 1, 2, 9, 0, 0)),
            Row(1, 1, BookkeepingPlaces.Purchase, 4, 10m, "Wareneingang", new DateTime(2021, 1, 1, 9, 0, 0)));

        var result = Group(rows, plan);

        Assert.Equal(10m, result.Movements.Single(movement => movement.RowIds.Contains(2)).Lines.Single().BaseStock);
        Assert.Equal(15m, result.Movements.Single(movement => movement.RowIds.Contains(3)).Lines.Single().BaseStock);
    }

    [Fact]
    public void MovementsAtTheSameTimeAreReplayedByOldId()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut));
        var at = new DateTime(2021, 1, 2, 9, 0, 0);
        var rows = Classified(
            Row(7, 1, BookkeepingPlaces.Correction, 4, 3m, "X", at),
            Row(2, 1, BookkeepingPlaces.Correction, 4, 1m, "Y", at));

        var result = Group(rows, plan);

        Assert.Equal(new[] { 2, 7 }, result.Movements.Select(movement => movement.RowIds.Single()));
        Assert.Equal(0m, result.Movements[0].Lines.Single().BaseStock);
        Assert.Equal(1m, result.Movements[1].Lines.Single().BaseStock);
    }

    [Fact]
    public void OccurredAtIsTheLegacyTimeInUtc()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut));

        var result = Group(Classified(Row(1, 1, 1, 4, 5m)), plan);

        Assert.Equal(new DateTimeOffset(2021, 1, 10, 8, 0, 0, TimeSpan.Zero), Assert.Single(result.Movements).OccurredAt);
    }

    [Fact]
    public void MovementIdsFollowTheOccurredAtTime()
    {
        var plan = Plan(Article(1, "Sneaker", Schaut));

        var movement = Assert.Single(Group(Classified(Row(1, 1, 1, 4, 5m)), plan).Movements);

        var milliseconds = Convert.ToInt64(movement.Id.ToString("N")[..12], 16);
        Assert.Equal(movement.OccurredAt.ToUnixTimeMilliseconds(), milliseconds);
    }

    /// <summary>A correction as the classifier would book it, for rows that cannot arise from one pair with opposite signs.</summary>
    private static MovementRowClass Correction(LegacyMovementRow row, int from, int to, int place, decimal change) =>
        new(row, MovementRowKind.Correction, MovementReasonKey.LegacyCorrection, null, from, to, place, change);
}
