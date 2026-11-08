using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Data.SqlClient;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// Booking a closed run (User story 6, research R8 and R9, contracts/openapi.yaml <c>getInventoryBookingPreview</c> and <c>bookInventoryRun</c>):
/// the preview with the negative stock warning, the refusals of the book request, the one finalized correction with its lines, ledger rows,
/// booking lines, stamps and history, the stock at the Stichzeitpunkt, movements after the cutoff, the frozen evaluation of a booked run, the
/// movement list, the revert of a booking (all lines, 4 MB save body) and the reopen refusal. The clock stands on
/// <see cref="KilianFactory.FixedNow"/>; the run is for <see cref="InventoryApi.Yesterday"/>, so its cutoff has passed.
/// </summary>
public sealed class BookingTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly InventoryApi _api;

    public BookingTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new InventoryApi(factory);
    }

    private HttpClient Admin() => _api.Admin();

    private static readonly DateTimeOffset BeforeAnyCutoff = new(2026, 3, 10, 8, 0, 0, TimeSpan.Zero);

    /// <summary>A closed run with four articles: A (stock 5, counted 3, valuation 4.00), B (stock 0, counted 2, 1.50), C (stock 1, not counted, 2.00) and D (stock 2, counted 2, 3.00, no difference).</summary>
    private sealed record Setup(Guid Location, Guid Run, string OpenETag, string ClosedETag, ArticleApi.Seed Seed, Guid A, Guid B, Guid C, Guid D);

    private async Task<Guid> NewArticle(HttpClient admin, ArticleApi.Seed seed, decimal valuation)
    {
        var (id, _, _) = await _api.Stock.CreateArticle(admin, seed, StockApi.UniqueName("Buchung"));
        await _api.SetArticleValuation(id, valuation);
        return id;
    }

    private async Task<Setup> ClosedRunWithDifferences()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = (await _api.Stock.CreateLocation(admin)).Id;
        var a = await NewArticle(admin, seed, 4m);
        var b = await NewArticle(admin, seed, 1.5m);
        var c = await NewArticle(admin, seed, 2m);
        var d = await NewArticle(admin, seed, 3m);
        var run = await _api.CreateRun(location, InventoryApi.Yesterday);
        await _api.SeedLedger(location, a, seed.VendorId, 5m, BeforeAnyCutoff);
        await _api.SeedLedger(location, c, seed.VendorId, 1m, BeforeAnyCutoff);
        await _api.SeedLedger(location, d, seed.VendorId, 2m, BeforeAnyCutoff);
        await _api.SeedEntry(run.Id, a, 3m, 4m);
        await _api.SeedEntry(run.Id, b, 2m, 1.5m);
        await _api.SeedEntry(run.Id, d, 2m, 3m);
        var closed = await _api.Close(admin, run.Id, run.ETag);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        return new Setup(location, run.Id, run.ETag, closed.Headers.ETag!.Tag, seed, a, b, c, d);
    }

    private Task<HttpResponseMessage> Preview(HttpClient client, Guid run) => client.GetAsync($"{InventoryApi.RunsUrl}/{run}/booking-preview");

    private Task<HttpResponseMessage> Book(HttpClient client, Guid run, string? etag, JsonObject? body) =>
        client.SendAsync(StockApi.Json(HttpMethod.Post, $"{InventoryApi.RunsUrl}/{run}/book", body, etag));

    private static JsonObject Expected(int count, decimal value) => new()
    {
        ["expectedArticleCount"] = JsonValue.Create(count),
        ["expectedValueChange"] = JsonValue.Create(value),
    };

    /// <summary>Books the setup with the numbers of its preview and returns the response (asserted 200).</summary>
    private async Task<JsonElement> BookAsPreviewed(Setup setup)
    {
        var admin = Admin();
        var preview = await InventoryApi.ReadJson(await Preview(admin, setup.Run));
        var response = await Book(admin, setup.Run, setup.ClosedETag, Expected(preview.GetProperty("articleCount").GetInt32(), preview.GetProperty("valueChange").GetDecimal()));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await InventoryApi.ReadJson(response);
    }

    private static JsonElement Row(JsonElement evaluation, Guid articleId) =>
        evaluation.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("article").GetProperty("id").GetGuid() == articleId);

    private static JsonElement Change(JsonElement historyEntry, string field) =>
        historyEntry.GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("field").GetString() == field).GetProperty("new");

    /// <summary>Reads rows of a query; the mapping takes one row.</summary>
    private async Task<List<T>> Query<T>(string sql, Func<SqlDataReader, T> map, params (string Name, object Value)[] parameters)
    {
        var rows = new List<T>();
        await using var connection = new SqlConnection(_factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    /// <summary>The movement a run points to (NULL until booked).</summary>
    private async Task<Guid?> MovementOf(Guid run) => (await Query(
        "SELECT MovementId FROM InventoryRuns WHERE Id = @run",
        r => r.IsDBNull(0) ? (Guid?)null : r.GetGuid(0),
        ("@run", run))).Single();

    private static DateTimeOffset CutoffMinusTick() => InventoryApi.CutoffOf(InventoryApi.Yesterday) - TimeSpan.FromTicks(1);

    // ------------------------------------------------------------------ preview

    [Fact]
    public async Task Preview_IsAdminOnly()
    {
        var setup = await ClosedRunWithDifferences();

        Assert.Equal(HttpStatusCode.Forbidden, (await Preview(_api.As(Caller.User), setup.Run)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Preview(_api.As(Caller.Anonymous), setup.Run)).StatusCode);
    }

    [Fact]
    public async Task Preview_OfAnOpenRun_IsNotClosed()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocationId(admin), InventoryApi.Today);

        var response = await Preview(admin, run.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("notClosed", InventoryApi.Code(await InventoryApi.ReadJson(response)));
    }

    private async Task<Guid> NewLocationId(HttpClient admin) => (await _api.Stock.CreateLocation(admin)).Id;

    [Fact]
    public async Task Preview_CountsTheDifferences_AndSumsTheSignedValueChange()
    {
        var setup = await ClosedRunWithDifferences();

        var response = await Preview(Admin(), setup.Run);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        // A: -2 x 4.00 = -8.00; B: +2 x 1.50 = +3.00; C: -1 x 2.00 = -2.00; D has no difference.
        Assert.Equal(3, body.GetProperty("articleCount").GetInt32());
        Assert.Equal(-7m, body.GetProperty("valueChange").GetDecimal());
        Assert.Empty(body.GetProperty("negativeStock").EnumerateArray());
    }

    [Fact]
    public async Task Preview_ListsTheArticlesThatWouldGoBelowZero_WithTheLowestStock()
    {
        var setup = await ClosedRunWithDifferences();
        // A movement after the cutoff takes A (5, counted 3) down by 4: the lowest stock after the cutoff is 5 - 2 - 4 = -1.
        await _api.SeedLedger(setup.Location, setup.A, setup.Seed.VendorId, -4m, _factory.Time.GetUtcNow());

        var body = await InventoryApi.ReadJson(await Preview(Admin(), setup.Run));

        var negative = Assert.Single(body.GetProperty("negativeStock").EnumerateArray());
        Assert.Equal(setup.A, negative.GetProperty("article").GetProperty("id").GetGuid());
        Assert.Equal(-1m, negative.GetProperty("lowestStock").GetDecimal());
        Assert.Equal(3, body.GetProperty("articleCount").GetInt32());
    }

    // ------------------------------------------------------------------ refusals of the book request

    [Fact]
    public async Task Book_WithoutIfMatch_IsPreconditionRequired()
    {
        var setup = await ClosedRunWithDifferences();

        var response = await Book(Admin(), setup.Run, null, Expected(3, -7m));

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Null(await MovementOf(setup.Run));
    }

    [Fact]
    public async Task Book_WithAStaleIfMatch_IsPreconditionFailed_WithTheCurrentRun()
    {
        var setup = await ClosedRunWithDifferences();

        var response = await Book(Admin(), setup.Run, setup.OpenETag, Expected(3, -7m));

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(setup.Run, (await InventoryApi.ReadJson(response)).GetProperty("id").GetGuid());
        Assert.Equal((byte)2, await _api.StatusOf(setup.Run));
    }

    [Fact]
    public async Task Book_WithoutTheExpectations_IsA400WithRequiredFields()
    {
        var setup = await ClosedRunWithDifferences();

        var response = await Book(Admin(), setup.Run, setup.ClosedETag, new JsonObject());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await InventoryApi.ReadJson(response);
        Assert.Equal(["required"], InventoryApi.Errors(problem, "expectedArticleCount"));
        Assert.Equal(["required"], InventoryApi.Errors(problem, "expectedValueChange"));
        Assert.Equal((byte)2, await _api.StatusOf(setup.Run));
    }

    [Fact]
    public async Task Book_OfAnOpenRun_IsNotClosed()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocationId(admin), InventoryApi.Today);

        var response = await Book(admin, run.Id, run.ETag, Expected(0, 0m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("notClosed", InventoryApi.Code(await InventoryApi.ReadJson(response)));
        Assert.Null(await MovementOf(run.Id));
    }

    [Fact]
    public async Task Book_OfABookedRun_IsBooked()
    {
        var admin = Admin();
        var booked = await _api.SeedBookedRun(await NewLocationId(admin), new DateOnly(2026, 3, 10), (await _api.Stock.Articles.SeedMasterData(admin)).VendorId);

        var response = await Book(admin, booked, await _api.ETagOf(admin, booked), Expected(0, 0m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("booked", InventoryApi.Code(await InventoryApi.ReadJson(response)));
    }

    [Fact]
    public async Task Book_WithChangedNumbers_IsBookingChanged_WithThePreview_AndWritesNothing()
    {
        var setup = await ClosedRunWithDifferences();
        // The numbers the user saw were 3 and -7.00; a count changed since, so the expectation is stale.
        var response = await Book(Admin(), setup.Run, setup.ClosedETag, Expected(4, -7m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await InventoryApi.ReadJson(response);
        Assert.Equal("bookingChanged", InventoryApi.Code(problem));
        Assert.Equal(3, problem.GetProperty("preview").GetProperty("articleCount").GetInt32());
        Assert.Equal(-7m, problem.GetProperty("preview").GetProperty("valueChange").GetDecimal());
        Assert.Equal((byte)2, await _api.StatusOf(setup.Run));
        Assert.Null(await MovementOf(setup.Run));
        Assert.Equal(0, await _api.Stock.Scalar<int>("SELECT COUNT(*) FROM StockMovements WHERE InventoryRunId = @run", ("@run", setup.Run)));
    }

    // ------------------------------------------------------------------ the booking

    [Fact]
    public async Task Book_WritesOneFinalizedCorrection_WithTheInventurReasonAndTheCutoffEffectiveTime()
    {
        var setup = await ClosedRunWithDifferences();

        var booked = await BookAsPreviewed(setup);

        Assert.Equal("booked", booked.GetProperty("status").GetString());
        var movement = await MovementOf(setup.Run);
        Assert.NotNull(movement);
        Assert.Equal(movement, booked.GetProperty("movement").GetProperty("id").GetGuid());
        Assert.Equal(1, await _api.Stock.Scalar<int>("SELECT COUNT(*) FROM StockMovements WHERE InventoryRunId = @run", ("@run", setup.Run)));
        var row = (await Query(
            "SELECT Type, Status, EffectiveAt, FinalizedAt, (SELECT r.Name FROM MovementReasons r WHERE r.Id = m.ReasonId) AS Reason FROM StockMovements m WHERE m.Id = @id",
            r => (Type: r.GetByte(0), Status: r.GetByte(1), EffectiveAt: r.GetDateTimeOffset(2), FinalizedAt: r.GetDateTimeOffset(3), Reason: r.GetString(4)),
            ("@id", movement!.Value))).Single();
        Assert.Equal((byte)3, row.Type);
        Assert.Equal((byte)2, row.Status);
        Assert.Equal("Inventur", row.Reason);
        Assert.Equal(CutoffMinusTick(), row.EffectiveAt);
        Assert.Equal(_factory.Time.GetUtcNow(), row.FinalizedAt);
    }

    [Fact]
    public async Task Book_WritesOneLinePerDifference_WithTheNewCountAndTheStockBefore()
    {
        var setup = await ClosedRunWithDifferences();

        await BookAsPreviewed(setup);

        var movement = (await MovementOf(setup.Run))!.Value;
        var lines = await Query(
            "SELECT ArticleId, Quantity, EnteredAs, BaseStock, LocationId FROM StockMovementLines WHERE MovementId = @movement",
            r => (Article: r.GetGuid(0), Quantity: r.GetDecimal(1), EnteredAs: r.GetByte(2), BaseStock: r.GetDecimal(3), Location: r.GetGuid(4)),
            ("@movement", movement));
        Assert.Equal(3, lines.Count);
        Assert.All(lines, l => Assert.Equal((byte)2, l.EnteredAs)); // NewCount
        Assert.All(lines, l => Assert.Equal(setup.Location, l.Location));
        var byArticle = lines.ToDictionary(l => l.Article);
        Assert.Equal((-2m, 5m), (byArticle[setup.A].Quantity, byArticle[setup.A].BaseStock));
        Assert.Equal((2m, 0m), (byArticle[setup.B].Quantity, byArticle[setup.B].BaseStock));
        Assert.Equal((-1m, 1m), (byArticle[setup.C].Quantity, byArticle[setup.C].BaseStock));
    }

    [Fact]
    public async Task Book_WritesOneLedgerRowPerDifference_EffectiveAtTheCutoffMinusATick()
    {
        var setup = await ClosedRunWithDifferences();

        await BookAsPreviewed(setup);

        var movement = (await MovementOf(setup.Run))!.Value;
        var ledger = await _api.Stock.Entries(movement);
        var deltas = ledger.ToDictionary(e => e.ArticleId, e => e.Delta);
        Assert.Equal(3, ledger.Count);
        Assert.Equal(-2m, deltas[setup.A]);
        Assert.Equal(2m, deltas[setup.B]);
        Assert.Equal(-1m, deltas[setup.C]);
        var effective = await Query(
            "SELECT DISTINCT EffectiveAt FROM StockEntries WHERE MovementId = @movement",
            r => r.GetDateTimeOffset(0),
            ("@movement", movement));
        Assert.Equal([CutoffMinusTick()], effective);
    }

    [Fact]
    public async Task Book_WritesTheBookingLinesForAllRows_AndTheRunStamps()
    {
        var setup = await ClosedRunWithDifferences();

        var booked = await BookAsPreviewed(setup);

        var lines = await Query(
            "SELECT ArticleId, StockBefore, Counted, CountedValue, Change, UnitValue, ValueBasis FROM InventoryBookingLines WHERE RunId = @run",
            r => (Article: r.GetGuid(0), StockBefore: r.GetDecimal(1), Counted: r.GetDecimal(2), CountedValue: r.GetDecimal(3), Change: r.GetDecimal(4), UnitValue: r.GetDecimal(5), Basis: r.GetByte(6)),
            ("@run", setup.Run));
        Assert.Equal(4, lines.Count);
        var d = lines.Single(l => l.Article == setup.D);
        Assert.Equal(0m, d.Change);
        Assert.Equal((5m, 3m, -2m), (lines.Single(l => l.Article == setup.A).StockBefore, lines.Single(l => l.Article == setup.A).Counted, lines.Single(l => l.Article == setup.A).Change));
        Assert.Equal(12m, lines.Single(l => l.Article == setup.A).CountedValue);
        Assert.Equal((byte)1, lines.Single(l => l.Article == setup.A).Basis);

        var stamps = (await Query(
            "SELECT Status, MovementId, BookedAt, BookedByName FROM InventoryRuns WHERE Id = @run",
            r => (Status: r.GetByte(0), Movement: r.GetGuid(1), BookedAt: r.GetDateTimeOffset(2), BookedBy: r.GetString(3)),
            ("@run", setup.Run))).Single();
        Assert.Equal((byte)3, stamps.Status);
        Assert.Equal(booked.GetProperty("movement").GetProperty("id").GetGuid(), stamps.Movement);
        Assert.Equal(_factory.Time.GetUtcNow(), stamps.BookedAt);
        Assert.False(string.IsNullOrWhiteSpace(stamps.BookedBy));
    }

    [Fact]
    public async Task Book_WritesTheHistory_OfTheMovementAndOfTheRun()
    {
        var admin = Admin();
        var setup = await ClosedRunWithDifferences();
        await BookAsPreviewed(setup);
        var movement = (await MovementOf(setup.Run))!.Value;

        var movementEvents = StockApi.Events(await _api.Stock.History(admin, movement));
        Assert.Contains("Created", movementEvents);
        Assert.Contains("Finalized", movementEvents);

        var runHistory = await InventoryApi.ReadJson(await _api.History(admin, setup.Run));
        var booked = runHistory.EnumerateArray().First();
        Assert.Equal("Booked", booked.GetProperty("event").GetString());
        Assert.Equal(movement, Change(booked, "movement").GetProperty("id").GetGuid());
        Assert.Equal(3, Change(booked, "articleCount").GetInt32());
        Assert.Equal(-7m, Change(booked, "valueChange").GetDecimal());
    }

    [Fact]
    public async Task Book_TheStockAtTheCutoff_EqualsTheCounts()
    {
        var setup = await ClosedRunWithDifferences();

        await BookAsPreviewed(setup);

        var cutoff = InventoryApi.CutoffOf(InventoryApi.Yesterday);
        foreach (var (article, counted) in new[] { (setup.A, 3m), (setup.B, 2m), (setup.C, 0m), (setup.D, 2m) })
        {
            var stock = await _api.Stock.Scalar<decimal>(
                "SELECT COALESCE(SUM(Delta), 0) FROM StockEntries WHERE ArticleId = @article AND LocationId = @location AND EffectiveAt < @cutoff",
                ("@article", article),
                ("@location", setup.Location),
                ("@cutoff", cutoff));
            Assert.Equal(counted, stock);
        }
    }

    [Fact]
    public async Task Book_MovementsFinalizedAfterTheCutoff_StillApply_AndNegativeStockIsAllowed()
    {
        var admin = Admin();
        var setup = await ClosedRunWithDifferences();
        await BookAsPreviewed(setup);
        var now = _factory.Time.GetUtcNow();
        await _api.SeedLedger(setup.Location, setup.A, setup.Seed.VendorId, 4m, now);
        await _api.SeedLedger(setup.Location, setup.C, setup.Seed.VendorId, -3m, now);

        var a = await InventoryApi.ReadJson(await admin.GetAsync($"/api/articles/{setup.A}"));
        var c = await InventoryApi.ReadJson(await admin.GetAsync($"/api/articles/{setup.C}"));

        // Current stock = the counted quantity plus the later deltas: A 3 + 4, C 0 - 3 (below 0 is allowed for the booking).
        Assert.Equal(7m, a.GetProperty("stock").GetProperty("total").GetDecimal());
        Assert.Equal(-3m, c.GetProperty("stock").GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task Book_TheMovementIsListedAsFinalized_WithItsEffectiveTimeAndTheRun()
    {
        var admin = Admin();
        var setup = await ClosedRunWithDifferences();
        await BookAsPreviewed(setup);
        var movement = (await MovementOf(setup.Run))!.Value;

        var list = await InventoryApi.ReadJson(await admin.GetAsync($"{StockApi.MovementsUrl}?toLocationId={setup.Location}"));

        var item = list.GetProperty("finalized").GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == movement);
        Assert.Equal("finalized", item.GetProperty("status").GetString());
        Assert.Equal(CutoffMinusTick(), item.GetProperty("effectiveAt").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Object, item.GetProperty("inventoryRun").ValueKind);
    }

    // ------------------------------------------------------------------ the booked run

    [Fact]
    public async Task BookedRun_Evaluation_IsFrozen_AfterARenameAndAValuationChange()
    {
        var admin = Admin();
        var setup = await ClosedRunWithDifferences();
        await BookAsPreviewed(setup);
        await _api.Execute("UPDATE Articles SET Name = @name, Valuation = 9.99 WHERE Id = @id", ("@name", "Umbenannt"), ("@id", setup.A));

        var response = await admin.GetAsync($"{InventoryApi.RunsUrl}/{setup.Run}/evaluation");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.True(body.GetProperty("frozen").GetBoolean());
        Assert.Equal(4, body.GetProperty("totalCount").GetInt32());
        var a = Row(body, setup.A);
        Assert.NotEqual("Umbenannt", a.GetProperty("article").GetProperty("name").GetString());
        Assert.Equal(4m, a.GetProperty("unitValue").GetDecimal());
        Assert.Equal("valuation", a.GetProperty("valueBasis").GetString());
        Assert.Equal(5m, a.GetProperty("stock").GetDecimal());
        Assert.Equal(-2m, a.GetProperty("difference").GetDecimal());
        Assert.Equal(12m, a.GetProperty("countedValue").GetDecimal());
    }

    [Fact]
    public async Task BookedRun_ServesTheFrozenValuationGroupsAndEans_AfterTheArticleChanged()
    {
        var admin = Admin();
        var setup = await ClosedRunWithDifferences();
        var ean = StockApi.Ean13(Random.Shared.NextInt64(100_000_000_000, 999_999_999_999).ToString());
        await _api.Execute("INSERT INTO ArticleEans (Ean, ArticleId) VALUES (@ean, @id)", ("@ean", ean), ("@id", setup.A));
        await _api.SeedEntry(setup.Run, setup.A, 1m, 5m, adjusted: true);
        await BookAsPreviewed(setup);

        var lines = await Query(
            "SELECT Eans FROM InventoryBookingLines WHERE RunId = @run AND ArticleId = @article",
            r => r.GetString(0),
            ("@run", setup.Run),
            ("@article", setup.A));
        Assert.Equal([ean], lines);
        var stored = await Query(
            "SELECT IsAdjusted, UnitValue, Counted, CountedValue FROM InventoryBookingLineValuations WHERE RunId = @run AND ArticleId = @article ORDER BY Position",
            r => (r.GetBoolean(0), r.GetDecimal(1), r.GetDecimal(2), r.GetDecimal(3)),
            ("@run", setup.Run),
            ("@article", setup.A));
        Assert.Equal([(false, 4m, 3m, 12m), (true, 5m, 1m, 5m)], stored);

        await _api.Execute("UPDATE Articles SET Valuation = 9.99 WHERE Id = @id", ("@id", setup.A));
        await _api.Execute("DELETE FROM ArticleEans WHERE ArticleId = @id", ("@id", setup.A));

        var body = await InventoryApi.ReadJson(await admin.GetAsync($"{InventoryApi.RunsUrl}/{setup.Run}/evaluation"));

        var a = Row(body, setup.A);
        Assert.Equal([ean], a.GetProperty("article").GetProperty("eans").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(4m, a.GetProperty("counted").GetDecimal());
        Assert.Equal(
            [(4m, false, 3m, 12m), (5m, true, 1m, 5m)],
            a.GetProperty("valuations").EnumerateArray().Select(g => (g.GetProperty("unitValue").GetDecimal(), g.GetProperty("isAdjusted").GetBoolean(), g.GetProperty("counted").GetDecimal(), g.GetProperty("countedValue").GetDecimal())));
        Assert.Empty(Row(body, setup.C).GetProperty("valuations").EnumerateArray());
    }

    [Fact]
    public async Task BookedRun_VendorFilter_WorksOnTheFrozenVendorSnapshot()
    {
        var admin = Admin();
        var setup = await ClosedRunWithDifferences();
        await BookAsPreviewed(setup);

        var ofVendor = await InventoryApi.ReadJson(await admin.GetAsync($"{InventoryApi.RunsUrl}/{setup.Run}/evaluation?vendorId={setup.Seed.VendorId}"));
        var ofOther = await InventoryApi.ReadJson(await admin.GetAsync($"{InventoryApi.RunsUrl}/{setup.Run}/evaluation?vendorId={Guid.NewGuid()}"));

        Assert.Equal(4, ofVendor.GetProperty("matchCount").GetInt32());
        Assert.Equal(setup.Seed.VendorId, Row(ofVendor, setup.A).GetProperty("vendor").GetProperty("id").GetGuid());
        Assert.Contains(setup.Seed.VendorId, ofVendor.GetProperty("options").GetProperty("vendors").EnumerateArray().Select(v => v.GetProperty("id").GetGuid()));
        Assert.Equal(0, ofOther.GetProperty("matchCount").GetInt32());
    }

    [Fact]
    public async Task BookedRun_CannotBeReopened()
    {
        var admin = Admin();
        var setup = await ClosedRunWithDifferences();
        var booked = await BookAsPreviewed(setup);

        var response = await _api.Reopen(admin, setup.Run, await _api.ETagOf(admin, setup.Run));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("booked", InventoryApi.Code(await InventoryApi.ReadJson(response)));
        Assert.Equal((byte)3, await _api.StatusOf(setup.Run));
        Assert.Equal(booked.GetProperty("movement").GetProperty("id").GetGuid(), await MovementOf(setup.Run));
    }

    // ------------------------------------------------------------------ revert of a booking

    [Fact]
    public async Task Revert_OfABooking_CreatesADraftWithItsLines_NegatedAgainstTheBooking()
    {
        var admin = Admin();
        var setup = await ClosedRunWithDifferences();
        var booked = await BookAsPreviewed(setup);
        var movement = booked.GetProperty("movement").GetProperty("id").GetGuid();

        var response = await admin.PostAsync($"{StockApi.MovementsUrl}/{movement}/revert", null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal("correction", body.GetProperty("type").GetString());
        Assert.Equal("draft", body.GetProperty("status").GetString());
        var quantities = body.GetProperty("lines").EnumerateArray()
            .ToDictionary(l => l.GetProperty("article").GetProperty("id").GetGuid(), l => l.GetProperty("quantity").GetDecimal());
        Assert.Equal(3, quantities.Count);
        Assert.Equal(2m, quantities[setup.A]);
        Assert.Equal(-2m, quantities[setup.B]);
        Assert.Equal(1m, quantities[setup.C]);
    }

    [Fact]
    public async Task Revert_OfABookingWithMoreThan500Lines_KeepsEveryLine()
    {
        var admin = Admin();
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var location = await NewLocationId(admin);
        var prefix = "Massen " + Guid.NewGuid().ToString("N");
        await _api.Execute("""
            WITH n AS (SELECT 1 AS i UNION ALL SELECT i + 1 FROM n WHERE i < 501)
            INSERT INTO Articles (Id, Name, VendorId, CategoryId, BuyingPrice, SellingPrice, IsActive)
            SELECT NEWID(), CONCAT(@prefix, ' ', RIGHT(CONCAT('0000', i), 4)), @vendor, @category, 3.98, 4.50, 1 FROM n
            OPTION (MAXRECURSION 501)
            """,
            ("@prefix", prefix),
            ("@vendor", seed.VendorId),
            ("@category", seed.CategoryId));
        var run = await _api.CreateRun(location, InventoryApi.Yesterday);
        await _api.Execute(
            """
            INSERT INTO InventoryEntries (Id, RunId, ArticleId, Quantity, Valuation, IsValuationAdjusted,
                CreatedAt, CreatedById, CreatedByName, LastChangedAt, LastChangedById, LastChangedByName)
            SELECT NEWID(), @run, Id, 1, 3.98, 0, @now, 'seed', 'Seed', @now, 'seed', 'Seed' FROM Articles WHERE Name LIKE @pattern
            """,
            ("@run", run.Id),
            ("@now", _factory.Time.GetUtcNow()),
            ("@pattern", prefix + " %"));
        var closed = await _api.Close(admin, run.Id, run.ETag);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        var booked = await BookAsPreviewed(new Setup(location, run.Id, run.ETag, closed.Headers.ETag!.Tag, seed, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty));
        Assert.Equal(501, booked.GetProperty("articleCount").GetInt32());
        var movement = booked.GetProperty("movement").GetProperty("id").GetGuid();

        var response = await admin.PostAsync($"{StockApi.MovementsUrl}/{movement}/revert", null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(501, (await InventoryApi.ReadJson(response)).GetProperty("lines").GetArrayLength());
    }

    [Fact]
    public async Task SaveOfARevertDraft_AcceptsABodyOver512Kilobytes()
    {
        var admin = Admin();
        var setup = await ClosedRunWithDifferences();
        var booked = await BookAsPreviewed(setup);
        var revert = await InventoryApi.ReadJson(await admin.PostAsync($"{StockApi.MovementsUrl}/{booked.GetProperty("movement").GetProperty("id").GetGuid()}/revert", null));
        var revertId = revert.GetProperty("id").GetGuid();
        var lines = new JsonArray(revert.GetProperty("lines").EnumerateArray().Select(l => (JsonNode)new JsonObject
        {
            ["id"] = Guid.CreateVersion7().ToString(),
            ["articleId"] = l.GetProperty("article").GetProperty("id").GetGuid().ToString(),
            ["locationId"] = l.GetProperty("location").GetProperty("id").GetGuid().ToString(),
            ["quantity"] = JsonValue.Create(l.GetProperty("quantity").GetDecimal()),
            ["enteredAs"] = "change",
        }).ToArray());
        var document = new JsonObject
        {
            ["type"] = "correction",
            ["reasonId"] = revert.GetProperty("reason").GetProperty("id").GetGuid().ToString(),
            ["lines"] = lines,
            ["pad"] = new string('x', 1024 * 1024),
        };
        var current = await _api.Stock.Get(admin, revertId);
        var etag = current.Headers.ETag!.Tag;

        var response = await _api.Stock.Save(admin, revertId, etag, document);

        Assert.NotEqual(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
