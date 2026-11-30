using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// The evaluation of a run (US5, contracts/openapi.yaml <c>getInventoryEvaluation</c>, research R7, data-model "Derived values"): the stock at
/// the Stichzeitpunkt leaves out movements finalized after the cutoff, negative stock rows, the query refusals, the permission matrix, the
/// frozen rows of a booked run, the response shape, and the time on 2.000 articles. The clock stands on <see cref="KilianFactory.FixedNow"/>
/// (2026-03-14 in Vienna): a run of <see cref="InventoryApi.Yesterday"/> has its cutoff behind the clock, one of <see cref="InventoryApi.Today"/>
/// has not. Ledger rows that must be back-dated are seeded with an explicit <c>EffectiveAt</c>, because the API finalizes at the clock's moment.
/// </summary>
public sealed class EvaluationTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly InventoryApi _api;

    public EvaluationTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new InventoryApi(factory);
    }

    private HttpClient Admin() => _api.Admin();

    private static readonly DateTimeOffset BeforeAnyCutoff = new(2026, 3, 10, 8, 0, 0, TimeSpan.Zero);

    private static string EvaluationUrl(Guid runId, string query = "") => $"{InventoryApi.RunsUrl}/{runId}/evaluation{query}";

    private Task<HttpResponseMessage> Evaluate(HttpClient client, Guid runId, string query = "") => client.GetAsync(EvaluationUrl(runId, query));

    private static JsonElement RowOf(JsonElement body, Guid articleId) =>
        body.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("article").GetProperty("id").GetGuid() == articleId);

    private async Task<Guid> NewLocation(HttpClient admin) => (await _api.Stock.CreateLocation(admin)).Id;

    // ------------------------------------------------------------------ seeding

    /// <summary>Runs one statement with named parameters; the seeds write what no API can back-date.</summary>
    private async Task Execute(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>A finalized movement with the given effective time; its ledger rows are added by the caller.</summary>
    private async Task<Guid> SeedMovement(Guid vendorId, DateTimeOffset effectiveAt)
    {
        var movementId = Guid.CreateVersion7();
        var now = _factory.Time.GetUtcNow();
        await Execute("""
            INSERT INTO StockMovements (Id, Type, Status, ReasonId, VendorId, CreatedAt, CreatedById, CreatedByName,
                LastChangedAt, LastChangedById, LastChangedByName, FinalizedAt, FinalizedByName, EffectiveAt)
            VALUES (@id, 1, 2, @reason, @vendor, @now, 'seed', 'Seed', @now, 'seed', 'Seed', @now, 'Seed', @effective)
            """,
            ("@id", movementId),
            ("@reason", Kilian.Api.MovementReasons.MovementReason.PurchaseId),
            ("@vendor", vendorId),
            ("@now", now),
            ("@effective", effectiveAt));
        return movementId;
    }

    /// <summary>A ledger row of <paramref name="delta"/> at the location, effective at the given moment (negative for a stock that went below 0).</summary>
    private async Task SeedLedger(Guid locationId, Guid articleId, Guid vendorId, decimal delta, DateTimeOffset effectiveAt)
    {
        var movementId = await SeedMovement(vendorId, effectiveAt);
        await Execute(
            "INSERT INTO StockEntries (MovementId, ArticleId, LocationId, Delta, EffectiveAt) VALUES (@movement, @article, @location, @delta, @effective)",
            ("@movement", movementId),
            ("@article", articleId),
            ("@location", locationId),
            ("@delta", delta),
            ("@effective", effectiveAt));
    }

    /// <summary>
    /// A delivery finalized through the API now, so its ledger rows are effective at the clock's moment (after the cutoff of a run of
    /// <see cref="InventoryApi.Yesterday"/>).
    /// </summary>
    private async Task FinalizeDelivery(HttpClient admin, Guid vendorId, Guid locationId, Guid articleId, string quantity)
    {
        var draft = await _api.Stock.CreateDraft(admin, StockApi.Delivery(vendorId, [locationId], StockApi.Line(Guid.NewGuid(), articleId, (locationId, quantity))));
        var response = await _api.Stock.Finalize(admin, draft.Id, draft.ETag);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ------------------------------------------------------------------ stock at the Stichzeitpunkt

    [Fact]
    public async Task Stock_AtTheStichzeitpunkt_IncludesMovementsBeforeTheCutoff_AndExcludesThoseFinalizedAfter()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = await NewLocation(admin);
        var (article, _, _) = await _api.Stock.CreateArticle(admin, seed);
        var run = await _api.CreateRun(location, InventoryApi.Yesterday);
        await SeedLedger(location, article, seed.VendorId, 5m, BeforeAnyCutoff);
        await FinalizeDelivery(admin, seed.VendorId, location, article, "3");

        var response = await Evaluate(admin, run.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(5m, RowOf(body, article).GetProperty("stock").GetDecimal());
        Assert.False(body.GetProperty("stockIsCurrent").GetBoolean());
        Assert.Equal(InventoryApi.CutoffOf(InventoryApi.Yesterday) - TimeSpan.FromTicks(1), body.GetProperty("stockAt").GetDateTimeOffset());
        Assert.True(body.GetProperty("summary").GetProperty("all").GetProperty("articleCount").GetInt32() >= 1);
    }

    [Fact]
    public async Task BeforeTheCutoff_StockIsCurrent_AndIncludesMovementsFinalizedMeanwhile()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = await NewLocation(admin);
        var (article, _, _) = await _api.Stock.CreateArticle(admin, seed);
        var run = await _api.CreateRun(location, InventoryApi.Today);
        await SeedLedger(location, article, seed.VendorId, 2m, BeforeAnyCutoff);
        await FinalizeDelivery(admin, seed.VendorId, location, article, "4");
        // The read comes a moment after the finalization, so the movement is before "now".
        _factory.Time.Advance(TimeSpan.FromSeconds(1));

        var response = await Evaluate(admin, run.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(6m, RowOf(body, article).GetProperty("stock").GetDecimal());
        Assert.True(body.GetProperty("stockIsCurrent").GetBoolean());
        Assert.Equal(_factory.Time.GetUtcNow(), body.GetProperty("stockAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task NegativeStock_IsAnEvaluatedRow_WithTheDifferenceAgainstIt()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = await NewLocation(admin);
        var (article, _, _) = await _api.Stock.CreateArticle(admin, seed);
        var run = await _api.CreateRun(location, InventoryApi.Today);
        await SeedLedger(location, article, seed.VendorId, -2m, BeforeAnyCutoff);
        await _api.SeedEntry(run.Id, article, 1m, 3.98m);

        var body = await InventoryApi.ReadJson(await Evaluate(admin, run.Id));

        var row = RowOf(body, article);
        Assert.Equal(-2m, row.GetProperty("stock").GetDecimal());
        Assert.Equal(1m, row.GetProperty("counted").GetDecimal());
        Assert.Equal(3m, row.GetProperty("difference").GetDecimal());
        Assert.Equal(3.98m, row.GetProperty("countedValue").GetDecimal());
    }

    // ------------------------------------------------------------------ shape

    [Fact]
    public async Task Response_HasTheContractShape()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = await NewLocation(admin);
        var (article, _, name) = await _api.Stock.CreateArticle(admin, seed);
        await _api.SetArticleValuation(article, 2.5m);
        var run = await _api.CreateRun(location, InventoryApi.Today);
        await SeedLedger(location, article, seed.VendorId, 2m, BeforeAnyCutoff);
        await _api.SeedEntry(run.Id, article, 1m, 2.5m);

        var response = await Evaluate(admin, run.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(1, body.GetProperty("page").GetInt32());
        Assert.Equal(50, body.GetProperty("pageSize").GetInt32());
        Assert.Equal(1, body.GetProperty("pageCount").GetInt32());
        Assert.Equal(1, body.GetProperty("matchCount").GetInt32());
        Assert.Equal(1, body.GetProperty("totalCount").GetInt32());
        Assert.False(body.GetProperty("frozen").GetBoolean());
        Assert.Contains(seed.VendorId, body.GetProperty("options").GetProperty("vendors").EnumerateArray().Select(v => v.GetProperty("id").GetGuid()));
        Assert.Contains(2.5m, body.GetProperty("options").GetProperty("calculationFactors").EnumerateArray().Select(f => f.GetDecimal()));

        foreach (var scope in new[] { "shown", "all" })
        {
            var summary = body.GetProperty("summary").GetProperty(scope);
            Assert.Equal(1, summary.GetProperty("articleCount").GetInt32());
            Assert.Equal(2.5m, summary.GetProperty("countedValue").GetDecimal());
            Assert.Equal(5m, summary.GetProperty("stockValue").GetDecimal());
            Assert.Equal(-2.5m, summary.GetProperty("differenceValue").GetDecimal());
        }

        var row = RowOf(body, article);
        Assert.Equal(name, row.GetProperty("article").GetProperty("name").GetString());
        Assert.True(row.GetProperty("article").GetProperty("isActive").GetBoolean());
        _ = row.GetProperty("article").GetProperty("manufacturerNumber");
        Assert.Equal(seed.VendorId, row.GetProperty("vendor").GetProperty("id").GetGuid());
        Assert.Equal(2.5m, row.GetProperty("calculationFactor").GetDecimal());
        Assert.Equal(2.5m, row.GetProperty("unitValue").GetDecimal());
        Assert.Equal("valuation", row.GetProperty("valueBasis").GetString());
        Assert.Equal(2m, row.GetProperty("stock").GetDecimal());
        Assert.Equal(1m, row.GetProperty("counted").GetDecimal());
        Assert.Equal(-1m, row.GetProperty("difference").GetDecimal());
        Assert.Equal(2.5m, row.GetProperty("countedValue").GetDecimal());
    }

    [Fact]
    public async Task ArticleWithDefaultAndAdjustedEntries_ReturnsTwoValuationGroups_SummingToCounted_AndTheEans()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = await NewLocation(admin);
        var eanB = StockApi.Ean13(Random.Shared.NextInt64(100_000_000_000, 999_999_999_999).ToString());
        var eanA = StockApi.Ean13(Random.Shared.NextInt64(100_000_000_000, 999_999_999_999).ToString());
        var (article, _, _) = await _api.Stock.CreateArticle(admin, seed, null, eanB, eanA);
        var (other, _, _) = await _api.Stock.CreateArticle(admin, seed);
        await _api.SetArticleValuation(article, 4m);
        var run = await _api.CreateRun(location, InventoryApi.Today);
        await _api.SeedLedger(location, article, seed.VendorId, 10m, BeforeAnyCutoff);
        await _api.SeedLedger(location, other, seed.VendorId, 2m, BeforeAnyCutoff);
        await _api.SeedEntry(run.Id, article, 2m, 4m);
        await _api.SeedEntry(run.Id, article, 1m, 4m);
        await _api.SeedEntry(run.Id, article, 3m, 2.5m, adjusted: true);
        await _api.SeedEntry(run.Id, article, 1m, 6m, adjusted: true);

        var body = await InventoryApi.ReadJson(await Evaluate(admin, run.Id));

        var row = RowOf(body, article);
        Assert.Equal(7m, row.GetProperty("counted").GetDecimal());
        Assert.Equal(-3m, row.GetProperty("difference").GetDecimal());
        Assert.Equal(25.5m, row.GetProperty("countedValue").GetDecimal());
        Assert.Equal(4m, row.GetProperty("unitValue").GetDecimal());
        var groups = row.GetProperty("valuations").EnumerateArray()
            .Select(g => (g.GetProperty("unitValue").GetDecimal(), g.GetProperty("isAdjusted").GetBoolean(), g.GetProperty("counted").GetDecimal(), g.GetProperty("countedValue").GetDecimal()))
            .ToArray();
        Assert.Equal([(4m, false, 3m, 12m), (6m, true, 1m, 6m), (2.5m, true, 3m, 7.5m)], groups);
        Assert.Equal(row.GetProperty("counted").GetDecimal(), groups.Sum(g => g.Item3));
        // Main EAN first (the first one added), then in the order added.
        Assert.Equal(new[] { eanB, eanA }, row.GetProperty("article").GetProperty("eans").EnumerateArray().Select(e => e.GetString()));

        var withoutEntries = RowOf(body, other);
        Assert.Empty(withoutEntries.GetProperty("valuations").EnumerateArray());
        Assert.Empty(withoutEntries.GetProperty("article").GetProperty("eans").EnumerateArray());
    }

    [Fact]
    public async Task EntryList_CarriesTheArticlesEans()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = await NewLocation(admin);
        var ean = StockApi.Ean13(Random.Shared.NextInt64(100_000_000_000, 999_999_999_999).ToString());
        var (article, _, _) = await _api.Stock.CreateArticle(admin, seed, null, ean);
        var run = await _api.CreateRun(location, InventoryApi.Today);
        await _api.SeedEntry(run.Id, article, 1m, 2m);

        var page = await InventoryApi.ReadJson(await _api.ListEntries(admin, run.Id));

        var item = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal([ean], item.GetProperty("article").GetProperty("eans").EnumerateArray().Select(e => e.GetString()));
    }

    // ------------------------------------------------------------------ booked runs

    [Fact]
    public async Task BookedRun_ReturnsTheFrozenLines_WithTheSnapshotNames()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = await NewLocation(admin);
        var (article, _, name) = await _api.Stock.CreateArticle(admin, seed);
        var run = await _api.SeedBookedRun(location, new DateOnly(2026, 3, 10), seed.VendorId);
        await Execute("""
            INSERT INTO InventoryBookingLines (RunId, ArticleId, ArticleName, ManufacturerNumber, VendorName, CalculationFactor, UnitValue,
                ValueBasis, StockBefore, Counted, CountedValue, Change)
            VALUES (@run, @article, @name, NULL, 'Gebucht GmbH', 2.50, 3.98, 2, 5, 3, 11.94, -2)
            """,
            ("@run", run),
            ("@article", article),
            ("@name", name));
        await Execute(
            "INSERT INTO InventoryBookingLineValuations (RunId, ArticleId, Position, IsAdjusted, UnitValue, Counted, CountedValue) VALUES (@run, @article, 0, 0, 3.98, 3, 11.94)",
            ("@run", run),
            ("@article", article));

        var response = await Evaluate(admin, run);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.True(body.GetProperty("frozen").GetBoolean());
        var row = RowOf(body, article);
        Assert.Equal(name, row.GetProperty("article").GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("vendor").GetProperty("id").ValueKind);
        Assert.Equal("Gebucht GmbH", row.GetProperty("vendor").GetProperty("name").GetString());
        Assert.Equal(2.5m, row.GetProperty("calculationFactor").GetDecimal());
        Assert.Equal(3.98m, row.GetProperty("unitValue").GetDecimal());
        Assert.Equal("buyingPrice", row.GetProperty("valueBasis").GetString());
        Assert.Equal(5m, row.GetProperty("stock").GetDecimal());
        Assert.Equal(3m, row.GetProperty("counted").GetDecimal());
        Assert.Equal(-2m, row.GetProperty("difference").GetDecimal());
        Assert.Equal(11.94m, row.GetProperty("countedValue").GetDecimal());
        Assert.Empty(row.GetProperty("article").GetProperty("eans").EnumerateArray());
        var group = Assert.Single(row.GetProperty("valuations").EnumerateArray());
        Assert.Equal((3.98m, false, 3m, 11.94m), (group.GetProperty("unitValue").GetDecimal(), group.GetProperty("isAdjusted").GetBoolean(), group.GetProperty("counted").GetDecimal(), group.GetProperty("countedValue").GetDecimal()));
    }

    // ------------------------------------------------------------------ permissions

    [Fact]
    public async Task User_SeesOpenRuns_GetsNotFoundForClosedAndBookedOnes_AdminSeesClosed()
    {
        var admin = Admin();
        using var user = _api.As(Caller.User);
        var open = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var closed = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, closed.Id, closed.ETag)).StatusCode);
        var booked = await _api.SeedBookedRun(await NewLocation(admin), new DateOnly(2026, 3, 10), (await _api.Stock.Articles.SeedMasterData(admin)).VendorId);

        Assert.Equal(HttpStatusCode.OK, (await Evaluate(user, open.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Evaluate(user, closed.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Evaluate(user, booked)).StatusCode);

        var adminView = await Evaluate(admin, closed.Id);
        Assert.Equal(HttpStatusCode.OK, adminView.StatusCode);
        Assert.False((await InventoryApi.ReadJson(adminView)).GetProperty("frozen").GetBoolean());
    }

    // ------------------------------------------------------------------ sort (feature 008)

    [Fact]
    public async Task Sort_OrdersTheRows_BothWays_AndTheUserMaySortAnOpenRun()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = await NewLocation(admin);
        var run = await _api.CreateRun(location, InventoryApi.Yesterday);
        var five = (await _api.Stock.CreateArticle(admin, seed)).Id;
        var minus = (await _api.Stock.CreateArticle(admin, seed)).Id;
        var twelve = (await _api.Stock.CreateArticle(admin, seed)).Id;
        await SeedLedger(location, five, seed.VendorId, 5m, BeforeAnyCutoff);
        await SeedLedger(location, minus, seed.VendorId, -2m, BeforeAnyCutoff);
        await SeedLedger(location, twelve, seed.VendorId, 12m, BeforeAnyCutoff);

        Guid[] Order(JsonElement body) => body.GetProperty("rows").EnumerateArray()
            .Select(r => r.GetProperty("article").GetProperty("id").GetGuid()).ToArray();

        var ascending = await InventoryApi.ReadJson(await Evaluate(admin, run.Id, "?sort=stock&dir=asc"));
        var descending = await InventoryApi.ReadJson(await Evaluate(admin, run.Id, "?sort=stock&dir=desc"));
        var byDifference = await InventoryApi.ReadJson(await Evaluate(admin, run.Id, "?sort=difference"));

        Assert.Equal([minus, five, twelve], Order(ascending).Where(id => id == minus || id == five || id == twelve));
        Assert.Equal([twelve, five, minus], Order(descending).Where(id => id == minus || id == five || id == twelve));
        // Difference = counted (0) - stock: the biggest stock has the most negative difference.
        Assert.Equal([twelve, five, minus], Order(byDifference).Where(id => id == minus || id == five || id == twelve));
    }

    [Fact]
    public async Task Anonymous_IsUnauthorized()
    {
        using var anonymous = _api.As(Caller.Anonymous);

        var response = await Evaluate(anonymous, Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task NoRole_IsForbidden()
    {
        var run = await _api.CreateRun(await NewLocation(Admin()), InventoryApi.Today);
        using var noRole = _api.As(Caller.NoRole);

        var response = await Evaluate(noRole, run.Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task UnknownRun_IsNotFound()
    {
        var response = await Evaluate(Admin(), Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ------------------------------------------------------------------ query refusals

    [Theory]
    [InlineData("?view=sometimes", "view", "invalidValue")]
    [InlineData("?sort=nope", "sort", "invalidValue")]
    [InlineData("?sort=difference&dir=up", "dir", "invalidValue")]
    [InlineData("?vendorId=not-a-guid", "vendorId", "invalidValue")]
    [InlineData("?valueBasis=cost", "valueBasis", "invalidValue")]
    [InlineData("?calculationFactor=abc", "calculationFactor", "invalidValue")]
    [InlineData("?stockFrom=abc", "stockFrom", "invalidNumber")]
    [InlineData("?countedTo=x", "countedTo", "invalidNumber")]
    [InlineData("?stockFrom=5&stockTo=3", "stockFrom", "invalidRange")]
    [InlineData("?countedFrom=5&countedTo=3", "countedFrom", "invalidRange")]
    [InlineData("?differenceFrom=5&differenceTo=3", "differenceFrom", "invalidRange")]
    [InlineData("?page=0", "page", "outOfRange")]
    public async Task InvalidQuery_Returns400WithTheFieldCode(string query, string field, string code)
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await Evaluate(admin, run.Id, query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([code], InventoryApi.Errors(await InventoryApi.ReadJson(response), field));
    }

    [Fact]
    public async Task ArticleFilter_LongerThan200Characters_IsTooLong()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await Evaluate(admin, run.Id, "?article=" + new string('x', 201));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooLong"], InventoryApi.Errors(await InventoryApi.ReadJson(response), "article"));
    }

    // ------------------------------------------------------------------ size

    [Fact]
    public async Task TwoThousandArticles_AnswerQuickly_AndPageTheRows()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = await NewLocation(admin);
        var run = await _api.CreateRun(location, InventoryApi.Today);
        var prefix = "Perf " + Guid.NewGuid().ToString("N");
        var now = _factory.Time.GetUtcNow();

        await Execute("""
            WITH n AS (SELECT 1 AS i UNION ALL SELECT i + 1 FROM n WHERE i < 2000)
            INSERT INTO Articles (Id, Name, VendorId, CategoryId, BuyingPrice, SellingPrice, IsActive)
            SELECT NEWID(), CONCAT(@prefix, ' ', RIGHT(CONCAT('0000', i), 4)), @vendor, @category, 3.98, 4.50, 1 FROM n
            OPTION (MAXRECURSION 2000)
            """,
            ("@prefix", prefix),
            ("@vendor", seed.VendorId),
            ("@category", seed.CategoryId));
        var movement = await SeedMovement(seed.VendorId, BeforeAnyCutoff);
        await Execute(
            "INSERT INTO StockEntries (MovementId, ArticleId, LocationId, Delta, EffectiveAt) SELECT @movement, Id, @location, 2, @effective FROM Articles WHERE Name LIKE @pattern",
            ("@movement", movement),
            ("@location", location),
            ("@effective", BeforeAnyCutoff),
            ("@pattern", prefix + " %"));
        await Execute(
            """
            INSERT INTO InventoryEntries (Id, RunId, ArticleId, Quantity, Valuation, IsValuationAdjusted,
                CreatedAt, CreatedById, CreatedByName, LastChangedAt, LastChangedById, LastChangedByName)
            SELECT NEWID(), @run, Id, 1, 3.98, 0, @now, 'seed', 'Seed', @now, 'seed', 'Seed' FROM Articles WHERE Name LIKE @pattern
            """,
            ("@run", run.Id),
            ("@now", now),
            ("@pattern", prefix + " %"));

        // The first request pays for the warm-up of the application; the timed one is the second.
        Assert.Equal(HttpStatusCode.OK, (await Evaluate(admin, run.Id)).StatusCode);
        var stopwatch = Stopwatch.StartNew();
        var response = await Evaluate(admin, run.Id);
        stopwatch.Stop();

        // Target (SC-007): under 2 s on the test database. Logged; asserted generously so that slow CI runners do not flake.
        Console.WriteLine($"Evaluation of 2.000 articles: {stopwatch.ElapsedMilliseconds} ms");
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Evaluation took {stopwatch.ElapsedMilliseconds} ms");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal(2000, body.GetProperty("totalCount").GetInt32());
        Assert.Equal(2000, body.GetProperty("matchCount").GetInt32());
        Assert.Equal(40, body.GetProperty("pageCount").GetInt32());
        var rows = body.GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal(50, rows.Count);
        Assert.Equal(prefix + " 0001", rows[0].GetProperty("article").GetProperty("name").GetString());
    }
}
