using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The business day around midnight (FR-038, FR-043, research R5, R2): the day of a sale is the calendar date in the shop's time zone
/// (Europe/Vienna), not UTC; an unclosed earlier day refuses every sale with <c>dayNotClosed {date}</c> and the overview shows
/// <c>closingMissing</c>; the closing of that day is recorded for the earlier date with the time it was actually made; the next day opens
/// with the balance as its opening balance; and a closing of an earlier day cannot be reopened. The clock is the factory's
/// <see cref="Microsoft.Extensions.Time.Testing.FakeTimeProvider"/> (<see cref="KilianFactory.Time"/>), set to Vienna-local instants.
/// Written before <c>DayRules</c> is wired into the sale and closing endpoints (T065, T096): the cases that reach them are red.
/// </summary>
public sealed class MidnightTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 3, 14);
    private static readonly DateOnly NextDay = Day.AddDays(1);
    private static readonly TimeZoneInfo Vienna = TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna");

    /// <summary>
    /// One host (and database) per case: the fake clock only moves forward, and every case moves it to its own instants around midnight.
    /// </summary>
    private readonly KilianFactory _factory = new();
    private readonly SaleApi _api;

    public MidnightTests()
    {
        _api = new SaleApi(_factory);
    }

    public void Dispose() => _factory.Dispose();

    /// <summary>The instant of a local time of the shop (Europe/Vienna) as UTC.</summary>
    private static DateTimeOffset Local(DateOnly date, TimeOnly time) =>
        new(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(time), Vienna), TimeSpan.Zero);

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string ClosingsUrl(Guid registerId) => $"/api/pos/registers/{registerId}/closings";

    private static string OverviewUrl(Guid registerId) => $"/api/pos/registers/{registerId}/overview";

    /// <summary>Records a cash sale of one unit at <paramref name="price"/> at the clock's instant; returns its id; asserts 201.</summary>
    private async Task<Guid> SellAsync(HttpClient client, SaleApi.PosSetup setup, Guid article, decimal price)
    {
        var id = Guid.CreateVersion7();
        var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(article, 1m, price)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    /// <summary>The id of the business day of the register for the calendar date (SQL).</summary>
    private static Task<Guid> DayIdAsync(KilianFactory factory, Guid registerId, DateOnly date) =>
        PosTestData.ScalarAsync<Guid>(
            factory, "SELECT Id FROM RegisterDays WHERE RegisterId = @r AND Date = @d", ("@r", registerId), ("@d", date.ToDateTime(TimeOnly.MinValue)));

    /// <summary>The number of business days of the register for the calendar date (SQL).</summary>
    private static Task<int> DayCountAsync(KilianFactory factory, Guid registerId, DateOnly date) =>
        PosTestData.ScalarAsync<int>(
            factory, "SELECT COUNT(*) FROM RegisterDays WHERE RegisterId = @r AND Date = @d", ("@r", registerId), ("@d", date.ToDateTime(TimeOnly.MinValue)));

    [Fact]
    public async Task SaleAt2359_58_BelongsToThatDay_AndSaleAt0000_01_BelongsToTheNextDay()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);

        _factory.Time.SetUtcNow(Local(Day, new TimeOnly(23, 59, 58)));
        var beforeMidnight = await SellAsync(client, setup, candle, 4.50m);
        Assert.Equal(await DayIdAsync(_factory, setup.RegisterId, Day), (await PosTestData.TransactionAsync(_factory, beforeMidnight)).DayId);

        _factory.Time.SetUtcNow(Local(Day, new TimeOnly(23, 59, 59)));
        var closing = await client.PostAsync(
            ClosingsUrl(setup.RegisterId),
            SaleApi.Content(new JsonObject { ["counted"] = 4.50m, ["expectedLastNumber"] = 1 }));
        Assert.Equal(HttpStatusCode.Created, closing.StatusCode);

        _factory.Time.SetUtcNow(Local(NextDay, new TimeOnly(0, 0, 1)));
        var afterMidnight = await SellAsync(client, setup, candle, 4.50m);

        var nextDayId = await DayIdAsync(_factory, setup.RegisterId, NextDay);
        Assert.Equal(nextDayId, (await PosTestData.TransactionAsync(_factory, afterMidnight)).DayId);
        Assert.NotEqual(await DayIdAsync(_factory, setup.RegisterId, Day), nextDayId);
        Assert.Equal(4.50m, await PosTestData.ScalarAsync<decimal>(
            _factory, "SELECT OpeningBalance FROM RegisterDays WHERE Id = @d", ("@d", nextDayId)));
    }

    [Fact]
    public async Task SaleAtHalfPastElevenUtc_IsAlreadyTheNextShopDay()
    {
        // 23:30 UTC on 14 March is 00:30 on 15 March in Vienna: the sale belongs to the 15th, not the 14th.
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);
        _factory.Time.SetUtcNow(new DateTimeOffset(2026, 3, 14, 23, 30, 0, TimeSpan.Zero));

        var sale = await SellAsync(client, setup, candle, 4.50m);

        Assert.Equal(0, await DayCountAsync(_factory, setup.RegisterId, Day));
        Assert.Equal(
            await DayIdAsync(_factory, setup.RegisterId, NextDay),
            (await PosTestData.TransactionAsync(_factory, sale)).DayId);
    }

    [Fact]
    public async Task UnclosedEarlierDay_BlocksEverySale_UntilClosed_AndTheOverviewShowsClosingMissing()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);

        _factory.Time.SetUtcNow(Local(Day, new TimeOnly(23, 59, 58)));
        await SellAsync(client, setup, candle, 4.50m);

        _factory.Time.SetUtcNow(Local(NextDay, new TimeOnly(0, 0, 1)));
        var refused = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, 4.50m)));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var problem = await ArticleApi.ReadJson(refused);
        Assert.Equal("dayNotClosed", problem.GetProperty("code").GetString());
        Assert.Equal(Iso(Day), problem.GetProperty("date").GetString());
        Assert.Equal(0, await DayCountAsync(_factory, setup.RegisterId, NextDay));

        var overview = await ArticleApi.ReadJson(await client.GetAsync(OverviewUrl(setup.RegisterId)));
        Assert.Equal("closingMissing", overview.GetProperty("dayStatus").GetString());
    }

    [Fact]
    public async Task ClosingTheEarlierDay_RecordsItForThatDate_WithTheActualTime_AndTheNextDayOpensWithTheBalance()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);

        _factory.Time.SetUtcNow(Local(Day, new TimeOnly(23, 59, 58)));
        await SellAsync(client, setup, candle, 4.50m);

        _factory.Time.SetUtcNow(Local(NextDay, new TimeOnly(0, 10, 0)));
        var closingResponse = await client.PostAsync(
            ClosingsUrl(setup.RegisterId),
            SaleApi.Content(new JsonObject { ["counted"] = 4.50m, ["expectedLastNumber"] = 1 }));

        Assert.Equal(HttpStatusCode.Created, closingResponse.StatusCode);
        var closing = await ArticleApi.ReadJson(closingResponse);
        Assert.Equal(Iso(Day), closing.GetProperty("date").GetString());
        Assert.Equal(Local(NextDay, new TimeOnly(0, 10, 0)), closing.GetProperty("closedAt").GetDateTimeOffset());
        Assert.Equal(await DayIdAsync(_factory, setup.RegisterId, Day), await PosTestData.ScalarAsync<Guid>(
            _factory, "SELECT DayId FROM RegisterDayClosings WHERE Id = @c", ("@c", closing.GetProperty("id").GetGuid())));
        Assert.Equal(
            (byte)2,
            await PosTestData.ScalarAsync<byte>(_factory, "SELECT Status FROM RegisterDays WHERE Id = @d", ("@d", await DayIdAsync(_factory, setup.RegisterId, Day))));

        var overview = await ArticleApi.ReadJson(await client.GetAsync(OverviewUrl(setup.RegisterId)));
        Assert.Equal("none", overview.GetProperty("dayStatus").GetString());

        // The next sale of the new day: its opening balance is the balance the closing counted.
        await SellAsync(client, setup, candle, 4.50m);
        var nextDayId = await DayIdAsync(_factory, setup.RegisterId, NextDay);
        Assert.Equal(4.50m, await PosTestData.ScalarAsync<decimal>(
            _factory, "SELECT OpeningBalance FROM RegisterDays WHERE Id = @d", ("@d", nextDayId)));
        Assert.Equal(9.00m, (await PosTestData.StateAsync(_factory, setup.RegisterId)).Balance);
    }

    [Fact]
    public async Task ReopeningAClosingOfAnEarlierDay_IsRefused_WithNotReopenable()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        var candle = await SaleApi.SeedArticleAsync(_factory, 20m);
        using var client = _api.As(Caller.User);

        _factory.Time.SetUtcNow(Local(Day, new TimeOnly(23, 59, 58)));
        await SellAsync(client, setup, candle, 4.50m);

        _factory.Time.SetUtcNow(Local(NextDay, new TimeOnly(0, 5, 0)));
        var closing = await ArticleApi.ReadJson(await client.PostAsync(
            ClosingsUrl(setup.RegisterId),
            SaleApi.Content(new JsonObject { ["counted"] = 4.50m, ["expectedLastNumber"] = 1 })));
        var closingId = closing.GetProperty("id").GetGuid();

        var response = await client.PostAsync($"{ClosingsUrl(setup.RegisterId)}/{closingId}/reopen", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ArticleApi.ReadJson(response);
        Assert.Equal("notReopenable", problem.GetProperty("code").GetString());
        Assert.Equal(DBNull.Value, await PosTestData.ScalarAsync<object?>(
            _factory, "SELECT ReopenedAt FROM RegisterDayClosings WHERE Id = @c", ("@c", closingId)));
        Assert.Equal(
            (byte)2,
            await PosTestData.ScalarAsync<byte>(_factory, "SELECT Status FROM RegisterDays WHERE Id = @d", ("@d", await DayIdAsync(_factory, setup.RegisterId, Day))));
    }
}
