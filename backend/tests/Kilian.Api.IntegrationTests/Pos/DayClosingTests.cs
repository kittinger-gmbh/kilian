using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The day closing of a register (FR-037, FR-040 to FR-044, research R5, contract <c>closeDay</c>, <c>reopenDay</c>, <c>listDayClosings</c>):
/// the refusals <c>countMismatch</c> (both directions, with the difference), <c>lastNumberChanged</c> (with the current overview),
/// <c>noOpenDay</c>, the validation of <c>counted</c>, what a closing records, the refusal of sales after it, reopening of today's
/// closing only, the closings list (newest first, 50 per page) and the permissions. Written before <c>DayClosingEndpoints</c> exists
/// (T096): every case that reaches the closings endpoints is red.
/// </summary>
public sealed class DayClosingTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public DayClosingTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private static string ClosingsUrl(Guid registerId) => $"/api/pos/registers/{registerId}/closings";

    private static string ReopenUrl(Guid registerId, Guid closingId) => $"{ClosingsUrl(registerId)}/{closingId}/reopen";

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static JsonObject ClosingBody(decimal counted, int expectedLastNumber) => new()
    {
        ["counted"] = JsonValue.Create(counted),
        ["expectedLastNumber"] = JsonValue.Create(expectedLastNumber),
    };

    private static Task<HttpResponseMessage> CloseAsync(HttpClient client, Guid registerId, decimal counted, int expectedLastNumber) =>
        client.PostAsync(ClosingsUrl(registerId), SaleApi.Content(ClosingBody(counted, expectedLastNumber)));

    private static Task<HttpResponseMessage> ReopenAsync(HttpClient client, Guid registerId, Guid closingId) =>
        client.PostAsync(ReopenUrl(registerId, closingId), null);

    /// <summary>Records a cash sale of one unit at <paramref name="price"/> and returns its id; asserts 201.</summary>
    private async Task<Guid> SellAsync(HttpClient client, SaleApi.PosSetup setup, Guid article, decimal price)
    {
        var id = Guid.CreateVersion7();
        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(article, 1m, price)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    /// <summary>Inserts a closed day with one closing (SQL), optionally already reopened.</summary>
    private static async Task<Guid> SeedClosedDayAsync(
        KilianFactory factory,
        Guid registerId,
        DateOnly date,
        DateTimeOffset closedAt,
        DateTimeOffset? reopenedAt = null)
    {
        var dayId = await PosTestData.SeedDayAsync(factory, registerId, date, status: 2);
        return await PosTestData.ExecuteInsertAsync(
            factory,
            "INSERT INTO RegisterDayClosings (Id, DayId, RegisterId, Counted, Expected, LastNumber, Figures, ClosedAt, ClosedById, ClosedByName, " +
            "ReopenedAt, ReopenedById, ReopenedByName) " +
            "VALUES (@id, @d, @r, 0.00, 0.00, 0, '{}', @c, @by, 'Test', @ra, @rb, @rn)",
            ("@id", Guid.NewGuid()), ("@d", dayId), ("@r", registerId), ("@c", closedAt), ("@by", Guid.NewGuid()),
            ("@ra", (object?)reopenedAt ?? DBNull.Value),
            ("@rb", reopenedAt is null ? DBNull.Value : Guid.NewGuid()),
            ("@rn", reopenedAt is null ? DBNull.Value : "Test"));
    }

    /// <summary>The number of closings of the register (SQL).</summary>
    private static Task<int> CountClosingsAsync(KilianFactory factory, Guid registerId) =>
        PosTestData.ScalarAsync<int>(factory, "SELECT COUNT(*) FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", registerId));

    /// <summary>Whether the register has an open day (SQL, <c>RegisterStates.OpenDayId</c>).</summary>
    private static Task<int> OpenDayCountAsync(KilianFactory factory, Guid registerId) =>
        PosTestData.ScalarAsync<int>(factory, "SELECT COUNT(*) FROM RegisterStates WHERE RegisterId = @r AND OpenDayId IS NOT NULL", ("@r", registerId));

    /// <summary>Nothing was closed: no closing row, the day still open, the balance as before.</summary>
    private async Task AssertNotClosedAsync(SaleApi.PosSetup setup, decimal balance)
    {
        Assert.Equal(0, await CountClosingsAsync(_factory, setup.RegisterId));
        Assert.Equal(1, await OpenDayCountAsync(_factory, setup.RegisterId));
        Assert.Equal(balance, (await PosTestData.StateAsync(_factory, setup.RegisterId)).Balance);
    }

    /// <summary>A 409 with the expected <c>code</c>; returns the problem body.</summary>
    private static async Task<JsonElement> AssertRefusedAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(code, json.GetProperty("code").GetString());
        return json;
    }

    [Fact]
    public async Task CountBelowTheBalance_IsRefused_WithCountMismatchAndNegativeDifference()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        await SellAsync(client, setup, candle, 9.90m);

        var response = await CloseAsync(client, setup.RegisterId, counted: 9.80m, expectedLastNumber: 1);

        var json = await AssertRefusedAsync(response, "countMismatch");
        Assert.Equal(9.90m, json.GetProperty("expected").GetDecimal());
        Assert.Equal(9.80m, json.GetProperty("counted").GetDecimal());
        Assert.Equal(-0.10m, json.GetProperty("difference").GetDecimal());
        await AssertNotClosedAsync(setup, 9.90m);
    }

    [Fact]
    public async Task CountAboveTheBalance_IsRefused_WithCountMismatchAndPositiveDifference()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        await SellAsync(client, setup, candle, 9.90m);

        var response = await CloseAsync(client, setup.RegisterId, counted: 10.00m, expectedLastNumber: 1);

        var json = await AssertRefusedAsync(response, "countMismatch");
        Assert.Equal(9.90m, json.GetProperty("expected").GetDecimal());
        Assert.Equal(10.00m, json.GetProperty("counted").GetDecimal());
        Assert.Equal(0.10m, json.GetProperty("difference").GetDecimal());
        await AssertNotClosedAsync(setup, 9.90m);
    }

    [Fact]
    public async Task TransactionRecordedSinceTheScreenWasOpened_IsRefused_WithLastNumberChangedAndTheCurrentOverview()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        await SellAsync(client, setup, candle, 9.90m);

        // The screen saw no transaction yet (expectedLastNumber 0) and counted the current balance.
        var response = await CloseAsync(client, setup.RegisterId, counted: 9.90m, expectedLastNumber: 0);

        var json = await AssertRefusedAsync(response, "lastNumberChanged");
        var overview = json.GetProperty("overview");
        Assert.Equal(9.90m, overview.GetProperty("balance").GetDecimal());
        Assert.Equal("open", overview.GetProperty("day").GetProperty("status").GetString());
        Assert.Equal(1, overview.GetProperty("day").GetProperty("figures").GetProperty("lastNumber").GetInt32());
        await AssertNotClosedAsync(setup, 9.90m);
    }

    [Fact]
    public async Task StaleLastNumber_IsCheckedBeforeTheCount()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        await SellAsync(client, setup, candle, 9.90m);

        var response = await CloseAsync(client, setup.RegisterId, counted: 1.00m, expectedLastNumber: 0);

        await AssertRefusedAsync(response, "lastNumberChanged");
        await AssertNotClosedAsync(setup, 9.90m);
    }

    [Fact]
    public async Task ClosingWithoutAnOpenDay_IsRefused_WithNoOpenDay()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(Caller.User);

        var response = await CloseAsync(client, setup.RegisterId, counted: 0m, expectedLastNumber: 0);

        await AssertRefusedAsync(response, "noOpenDay");
        Assert.Equal(0, await CountClosingsAsync(_factory, setup.RegisterId));
    }

    [Theory]
    [InlineData("{\"expectedLastNumber\":1}", "required")]
    [InlineData("{\"counted\":-0.01,\"expectedLastNumber\":1}", "negative")]
    [InlineData("{\"counted\":1.005,\"expectedLastNumber\":1}", "tooManyDecimals")]
    public async Task InvalidCounted_IsAValidationError(string body, string error)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        await SellAsync(client, setup, candle, 9.90m);

        var response = await client.PostAsync(ClosingsUrl(setup.RegisterId), new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ArticleApi.ReadJson(response);
        Assert.Contains(error, ArticleApi.Errors(problem, "counted"));
        await AssertNotClosedAsync(setup, 9.90m);
    }

    [Fact]
    public async Task Closing_RecordsCountedExpectedLastNumberFiguresTimeAndPerson()
    {
        var now = _factory.Time.GetUtcNow();
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        await SellAsync(client, setup, candle, 9.90m);
        await SellAsync(client, setup, candle, 4.50m);

        var response = await CloseAsync(client, setup.RegisterId, counted: 14.40m, expectedLastNumber: 2);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(Iso(PosTestData.Today(_factory)), json.GetProperty("date").GetString());
        Assert.Equal(14.40m, json.GetProperty("counted").GetDecimal());
        Assert.Equal(14.40m, json.GetProperty("expected").GetDecimal());
        Assert.Equal(2, json.GetProperty("lastNumber").GetInt32());
        Assert.Equal(now, json.GetProperty("closedAt").GetDateTimeOffset());
        Assert.False(string.IsNullOrWhiteSpace(json.GetProperty("closedBy").GetString()));
        Assert.Equal(JsonValueKind.Null, json.GetProperty("reopenedAt").ValueKind);

        var figures = json.GetProperty("figures");
        Assert.Equal(0m, figures.GetProperty("openingBalance").GetDecimal());
        Assert.Equal(2, figures.GetProperty("salesCount").GetInt32());
        Assert.Equal(14.40m, figures.GetProperty("grossTurnover").GetDecimal());
        Assert.Equal(14.40m, figures.GetProperty("expectedBalance").GetDecimal());
        Assert.Equal(2, figures.GetProperty("lastNumber").GetInt32());

        var row = await PosTestData.ScalarAsync<decimal>(
            _factory, "SELECT Counted FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", setup.RegisterId));
        Assert.Equal(14.40m, row);
        Assert.Equal(
            now,
            await PosTestData.ScalarAsync<DateTimeOffset>(_factory, "SELECT ClosedAt FROM RegisterDayClosings WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(
            (byte)2,
            await PosTestData.ScalarAsync<byte>(_factory, "SELECT Status FROM RegisterDays WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(0, await OpenDayCountAsync(_factory, setup.RegisterId));
    }

    [Fact]
    public async Task ClosedDay_RefusesTheNextSale_WithDayClosed()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        await SellAsync(client, setup, candle, 9.90m);
        Assert.Equal(HttpStatusCode.Created, (await CloseAsync(client, setup.RegisterId, 9.90m, 1)).StatusCode);

        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, 4.50m)));

        await AssertRefusedAsync(response, "dayClosed");
        Assert.Equal(9.90m, (await PosTestData.StateAsync(_factory, setup.RegisterId)).Balance);
    }

    [Fact]
    public async Task ReopenToday_ReturnsTheDayOpen_AndKeepsTheClosingMarked()
    {
        var now = _factory.Time.GetUtcNow();
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        await SellAsync(client, setup, candle, 9.90m);
        var closed = await ArticleApi.ReadJson(await CloseAsync(client, setup.RegisterId, 9.90m, 1));
        var closingId = closed.GetProperty("id").GetGuid();

        var response = await ReopenAsync(client, setup.RegisterId, closingId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ArticleApi.ReadJson(response);
        Assert.Equal(closingId, json.GetProperty("id").GetGuid());
        Assert.Equal(now, json.GetProperty("reopenedAt").GetDateTimeOffset());
        Assert.False(string.IsNullOrWhiteSpace(json.GetProperty("reopenedBy").GetString()));

        Assert.Equal(1, await CountClosingsAsync(_factory, setup.RegisterId));
        Assert.Equal(
            (byte)1,
            await PosTestData.ScalarAsync<byte>(_factory, "SELECT Status FROM RegisterDays WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(1, await OpenDayCountAsync(_factory, setup.RegisterId));
        Assert.Equal(now, await PosTestData.ScalarAsync<DateTimeOffset>(
            _factory, "SELECT ReopenedAt FROM RegisterDayClosings WHERE Id = @c", ("@c", closingId)));
    }

    [Fact]
    public async Task SaleAfterReopen_UsesTheSameDay_AndTheNextClosingNeedsANewCount()
    {
        var now = _factory.Time.GetUtcNow();
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        await SellAsync(client, setup, candle, 9.90m);
        var first = await ArticleApi.ReadJson(await CloseAsync(client, setup.RegisterId, 9.90m, 1));
        await ReopenAsync(client, setup.RegisterId, first.GetProperty("id").GetGuid());

        var sale = Guid.CreateVersion7();
        var saleResponse = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(sale, SaleApi.Line(candle, 1m, 4.50m)));
        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
        var firstDayId = await PosTestData.ScalarAsync<Guid>(
            _factory, "SELECT DayId FROM RegisterDayClosings WHERE Id = @c", ("@c", first.GetProperty("id").GetGuid()));
        Assert.Equal(firstDayId, (await PosTestData.TransactionAsync(_factory, sale)).DayId);

        // Five minutes later, so the second closing is newer than the first.
        _factory.Time.Advance(TimeSpan.FromMinutes(5));
        var second = await CloseAsync(client, setup.RegisterId, 14.40m, 2);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        Assert.Equal(2, await CountClosingsAsync(_factory, setup.RegisterId));
        var list = await ArticleApi.ReadJson(await client.GetAsync(ClosingsUrl(setup.RegisterId)));
        var items = list.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("reopenedAt").ValueKind);
        Assert.Equal(now.AddMinutes(5), items[0].GetProperty("closedAt").GetDateTimeOffset());
        Assert.Equal(now, items[1].GetProperty("reopenedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Reopen_IsRefused_WhenAlreadyReopened_WithNotReopenable()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        await SellAsync(client, setup, candle, 9.90m);
        var closingId = (await ArticleApi.ReadJson(await CloseAsync(client, setup.RegisterId, 9.90m, 1))).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await ReopenAsync(client, setup.RegisterId, closingId)).StatusCode);

        var response = await ReopenAsync(client, setup.RegisterId, closingId);

        await AssertRefusedAsync(response, "notReopenable");
    }

    [Fact]
    public async Task Reopen_IsRefused_ForAClosingOfAnEarlierDay_WithNotReopenable()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var yesterday = PosTestData.Today(_factory).AddDays(-1);
        var closingId = await SeedClosedDayAsync(
            _factory, setup.RegisterId, yesterday, closedAt: _factory.Time.GetUtcNow().AddDays(-1));
        using var client = _api.As(Caller.User);

        var response = await ReopenAsync(client, setup.RegisterId, closingId);

        await AssertRefusedAsync(response, "notReopenable");
        Assert.Equal(
            (byte)2,
            await PosTestData.ScalarAsync<byte>(_factory, "SELECT Status FROM RegisterDays WHERE RegisterId = @r", ("@r", setup.RegisterId)));
        Assert.Equal(DBNull.Value, await PosTestData.ScalarAsync<object?>(_factory, "SELECT ReopenedAt FROM RegisterDayClosings WHERE Id = @c", ("@c", closingId)));
    }

    [Fact]
    public async Task CanReopen_IsTrue_ForTodaysClosing_AndFalseAfterReopening()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        await SellAsync(client, setup, candle, 9.90m);

        var closed = await ArticleApi.ReadJson(await CloseAsync(client, setup.RegisterId, 9.90m, 1));
        Assert.True(closed.GetProperty("canReopen").GetBoolean());

        var reopened = await ArticleApi.ReadJson(await ReopenAsync(client, setup.RegisterId, closed.GetProperty("id").GetGuid()));
        Assert.False(reopened.GetProperty("canReopen").GetBoolean());
    }

    [Fact]
    public async Task CanReopen_IsFalse_ForAClosingOfAnEarlierDay()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var yesterday = PosTestData.Today(_factory).AddDays(-1);
        await SeedClosedDayAsync(_factory, setup.RegisterId, yesterday, closedAt: _factory.Time.GetUtcNow().AddDays(-1));
        using var client = _api.As(Caller.User);

        var list = await ArticleApi.ReadJson(await client.GetAsync(ClosingsUrl(setup.RegisterId)));

        var item = list.GetProperty("items").EnumerateArray().Single();
        Assert.False(item.GetProperty("canReopen").GetBoolean());
    }

    [Fact]
    public async Task CanReopen_IsFalse_ForTodaysClosing_WhenAnotherClosingIsNewer()
    {
        var now = _factory.Time.GetUtcNow();
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var today = PosTestData.Today(_factory);
        await SeedClosedDayAsync(_factory, setup.RegisterId, today, closedAt: now);
        await SeedClosedDayAsync(_factory, setup.RegisterId, today.AddDays(-1), closedAt: now.AddMinutes(1));
        using var client = _api.As(Caller.User);

        var list = await ArticleApi.ReadJson(await client.GetAsync(ClosingsUrl(setup.RegisterId)));

        var items = list.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(Iso(today.AddDays(-1)), items[0].GetProperty("date").GetString());
        Assert.False(items[0].GetProperty("canReopen").GetBoolean());
        Assert.Equal(Iso(today), items[1].GetProperty("date").GetString());
        Assert.False(items[1].GetProperty("canReopen").GetBoolean());
    }

    [Fact]
    public async Task CanReopen_IsFalse_ForTodaysLatestClosing_WhenTheRegisterHasAnOpenDay()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var today = PosTestData.Today(_factory);
        await SeedClosedDayAsync(_factory, setup.RegisterId, today, closedAt: _factory.Time.GetUtcNow());
        var openDay = await PosTestData.SeedDayAsync(_factory, setup.RegisterId, today.AddDays(1));
        await PosTestData.SetOpenDayAsync(_factory, setup.RegisterId, openDay);
        using var client = _api.As(Caller.User);

        var list = await ArticleApi.ReadJson(await client.GetAsync(ClosingsUrl(setup.RegisterId)));

        var item = list.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(Iso(today), item.GetProperty("date").GetString());
        Assert.False(item.GetProperty("canReopen").GetBoolean());
    }

    [Fact]
    public async Task ListDayClosings_NewestFirst_FiftyPerPage_ReopenedClosingsMarked()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var firstDay = new DateOnly(2025, 1, 1);
        var firstClosedAt = new DateTimeOffset(2025, 1, 2, 10, 0, 0, TimeSpan.Zero);
        const int reopenedIndex = 20;
        for (var index = 0; index <= 50; index++)
        {
            var closedAt = firstClosedAt.AddDays(index);
            await SeedClosedDayAsync(
                _factory,
                setup.RegisterId,
                firstDay.AddDays(index),
                closedAt,
                reopenedAt: index == reopenedIndex ? closedAt.AddHours(1) : null);
        }

        using var client = _api.As(Caller.User);
        var firstPage = await ArticleApi.ReadJson(await client.GetAsync($"{ClosingsUrl(setup.RegisterId)}?page=1"));

        Assert.Equal(51, firstPage.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, firstPage.GetProperty("page").GetInt32());
        var items = firstPage.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(50, items.Count);
        Assert.Equal(Iso(firstDay.AddDays(50)), items[0].GetProperty("date").GetString());
        Assert.Equal(Iso(firstDay.AddDays(1)), items[49].GetProperty("date").GetString());
        var reopened = items.Single(item => item.GetProperty("date").GetString() == Iso(firstDay.AddDays(reopenedIndex)));
        Assert.NotEqual(JsonValueKind.Null, reopened.GetProperty("reopenedAt").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(reopened.GetProperty("reopenedBy").GetString()));

        var secondPage = await ArticleApi.ReadJson(await client.GetAsync($"{ClosingsUrl(setup.RegisterId)}?page=2"));
        var rest = secondPage.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(51, secondPage.GetProperty("totalCount").GetInt32());
        Assert.Single(rest);
        Assert.Equal(Iso(firstDay), rest[0].GetProperty("date").GetString());
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.Created)]
    [InlineData(Caller.Admin, HttpStatusCode.Created)]
    public async Task CloseDay_ByCaller_NeedsPosSell(Caller caller, HttpStatusCode expected)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var seller = _api.As(Caller.User);
        await SellAsync(seller, setup, candle, 9.90m);
        using var client = _api.As(caller);

        var response = await CloseAsync(client, setup.RegisterId, 9.90m, 1);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task ReopenDay_ByCaller_NeedsPosSell(Caller caller, HttpStatusCode expected)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var seller = _api.As(Caller.User);
        await SellAsync(seller, setup, candle, 9.90m);
        var closingId = (await ArticleApi.ReadJson(await CloseAsync(seller, setup.RegisterId, 9.90m, 1))).GetProperty("id").GetGuid();
        using var client = _api.As(caller);

        var response = await ReopenAsync(client, setup.RegisterId, closingId);

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(Caller.Anonymous, HttpStatusCode.Unauthorized)]
    [InlineData(Caller.NoRole, HttpStatusCode.Forbidden)]
    [InlineData(Caller.User, HttpStatusCode.OK)]
    [InlineData(Caller.Admin, HttpStatusCode.OK)]
    public async Task ListDayClosings_ByCaller_NeedsPosSell(Caller caller, HttpStatusCode expected)
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        using var client = _api.As(caller);

        var response = await client.GetAsync(ClosingsUrl(setup.RegisterId));

        Assert.Equal(expected, response.StatusCode);
    }
}
