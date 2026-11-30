using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Inventory;

/// <summary>
/// The run endpoints of the inventory count (US1, contracts/openapi.yaml, data-model.md state transitions): the permission matrix, the
/// create and change refusals, the stored-state rules (locked, booked, not open, not closed), the Stichzeitpunkt and close date from the
/// shop clock, <c>If-Match</c>, the list aggregates and the history. The clock stands on <see cref="KilianFactory.FixedNow"/>, which is
/// the Stichtag <see cref="InventoryApi.Today"/> in the shop's time zone; closing a run of <see cref="InventoryApi.Yesterday"/> is allowed.
/// </summary>
public sealed class InventoryRunTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly InventoryApi _api;

    public InventoryRunTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new InventoryApi(factory);
    }

    private HttpClient Admin() => _api.Admin();

    private static string[] Fields(JsonElement problem) =>
        problem.GetProperty("fields").EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static string? ClosableFrom(JsonElement problem) => problem.GetProperty("closableFrom").GetString();

    private async Task<Guid> NewLocation(HttpClient admin) => (await _api.Stock.CreateLocation(admin)).Id;

    private async Task<Guid> SeedVendor(HttpClient admin) => (await _api.Stock.Articles.SeedMasterData(admin)).VendorId;

    private static HttpRequestMessage Raw(HttpMethod method, string url, string contentType, string body)
    {
        var request = new HttpRequestMessage(method, url) { Content = new StringContent(body, Encoding.UTF8, contentType) };
        return request;
    }

    // ------------------------------------------------------------------ permissions

    [Fact]
    public async Task Anonymous_IsUnauthorized_OnEveryRunOperation()
    {
        using var anonymous = _api.As(Caller.Anonymous);
        var id = Guid.CreateVersion7();
        var calls = new (HttpMethod Method, string Url)[]
        {
            (HttpMethod.Get, InventoryApi.RunsUrl),
            (HttpMethod.Post, InventoryApi.RunsUrl),
            (HttpMethod.Get, $"{InventoryApi.RunsUrl}/{id}"),
            (HttpMethod.Put, $"{InventoryApi.RunsUrl}/{id}"),
            (HttpMethod.Delete, $"{InventoryApi.RunsUrl}/{id}"),
            (HttpMethod.Post, $"{InventoryApi.RunsUrl}/{id}/close"),
            (HttpMethod.Post, $"{InventoryApi.RunsUrl}/{id}/reopen"),
            (HttpMethod.Get, $"{InventoryApi.RunsUrl}/{id}/history"),
        };

        foreach (var (method, url) in calls)
        {
            var response = await anonymous.SendAsync(new HttpRequestMessage(method, url));
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{method} {url} answered {(int)response.StatusCode}");
        }
    }

    [Fact]
    public async Task User_SeesOnlyOpenRuns_AndGetsNotFoundForClosedAndBookedOnes()
    {
        var admin = Admin();
        using var user = _api.As(Caller.User);
        var open = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var closedLocation = await NewLocation(admin);
        var closed = await _api.CreateRun(closedLocation, InventoryApi.Yesterday);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, closed.Id, closed.ETag)).StatusCode);
        var booked = await _api.SeedBookedRun(await NewLocation(admin), new DateOnly(2026, 3, 10), await SeedVendor(admin));

        var list = await _api.List(user);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var ids = (await InventoryApi.ReadJson(list)).EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(open.Id, ids);
        Assert.DoesNotContain(closed.Id, ids);
        Assert.DoesNotContain(booked, ids);
        Assert.All((await InventoryApi.ReadJson(list)).EnumerateArray(), r => Assert.Equal("open", r.GetProperty("status").GetString()));

        Assert.Equal(HttpStatusCode.OK, (await _api.Get(user, open.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Get(user, closed.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Get(user, booked)).StatusCode);
    }

    [Fact]
    public async Task User_IsForbidden_OnEveryManageOperation()
    {
        var admin = Admin();
        using var user = _api.As(Caller.User);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Create(user, InventoryApi.Input(run.Body.GetProperty("location").GetProperty("id").GetGuid(), InventoryApi.Tomorrow))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Update(user, run.Id, run.ETag, InventoryApi.Input(Guid.NewGuid(), InventoryApi.Tomorrow))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Delete(user, run.Id, run.ETag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Close(user, run.Id, run.ETag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.Reopen(user, run.Id, run.ETag)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _api.History(user, run.Id)).StatusCode);
    }

    [Fact]
    public async Task Admin_SeesClosedRuns_InTheList()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        Assert.Equal(HttpStatusCode.OK, (await _api.Close(admin, run.Id, run.ETag)).StatusCode);

        var list = await InventoryApi.ReadJson(await _api.List(admin));
        var row = list.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == run.Id);
        Assert.Equal("closed", row.GetProperty("status").GetString());
        Assert.Equal("2026-03-14", row.GetProperty("closableFrom").GetString());
    }

    // ------------------------------------------------------------------ create

    [Fact]
    public async Task Create_ReturnsTheDetails_WithStichzeitpunktAndClosableFrom()
    {
        var admin = Admin();
        var location = await _api.Stock.CreateLocation(admin, "Laden Inventur");
        var response = await _api.Create(admin, InventoryApi.Input(location.Id, InventoryApi.Today));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.EndsWith($"/api/inventory-runs/{(await InventoryApi.ReadJson(response)).GetProperty("id").GetGuid()}", response.Headers.Location!.ToString());

        var body = await InventoryApi.ReadJson(response);
        Assert.Equal("open", body.GetProperty("status").GetString());
        Assert.Equal("2026-03-14", body.GetProperty("inventoryDate").GetString());
        Assert.Equal(location.Id, body.GetProperty("location").GetProperty("id").GetGuid());
        Assert.Equal("Laden Inventur", body.GetProperty("location").GetProperty("name").GetString());
        Assert.Equal(0, body.GetProperty("articleCount").GetInt32());
        Assert.Equal(0m, body.GetProperty("inventoryValue").GetDecimal());
        Assert.Equal("2026-03-14T23:59:59.9999999+01:00", body.GetProperty("stichzeitpunkt").GetString());
        Assert.False(body.GetProperty("cutoffPassed").GetBoolean());
        Assert.Equal("2026-03-15", body.GetProperty("closableFrom").GetString());
        Assert.False(body.GetProperty("hasEntries").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("movement").ValueKind);
        Assert.Equal(KilianFactory.FixedNow, body.GetProperty("created").GetProperty("at").GetDateTimeOffset());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("created").GetProperty("by").GetString()));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("booked").ValueKind);
    }

    [Fact]
    public async Task Create_RequiresLocationAndDate_AndAValidDate()
    {
        var admin = Admin();

        var empty = await _api.Create(admin, new JsonObject());
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        var emptyProblem = await InventoryApi.ReadJson(empty);
        Assert.Equal(["required"], InventoryApi.Errors(emptyProblem, "locationId"));
        Assert.Equal(["required"], InventoryApi.Errors(emptyProblem, "inventoryDate"));

        var location = await NewLocation(admin);
        foreach (var date in new[] { "2026-02-30", "31.12.2026" })
        {
            var response = await _api.Create(admin, InventoryApi.Input(location, date));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(["invalidDate"], InventoryApi.Errors(await InventoryApi.ReadJson(response), "inventoryDate"));
        }
    }

    [Fact]
    public async Task Create_UnknownLocation_IsRefusedWithNotFound()
    {
        var response = await _api.Create(Admin(), InventoryApi.Input(Guid.CreateVersion7(), InventoryApi.Today));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["notFound"], InventoryApi.Errors(await InventoryApi.ReadJson(response), "locationId"));
    }

    [Fact]
    public async Task Create_InactiveLocation_IsRefusedWithInactive()
    {
        var admin = Admin();
        var location = await _api.Stock.CreateLocation(admin);
        Assert.Equal(HttpStatusCode.OK, (await _api.Stock.DeactivateLocation(admin, location.Id, location.ETag)).StatusCode);

        var response = await _api.Create(admin, InventoryApi.Input(location.Id, InventoryApi.Today));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], InventoryApi.Errors(await InventoryApi.ReadJson(response), "locationId"));
    }

    [Fact]
    public async Task Create_SecondUnbookedRunAtTheSameLocation_IsRunExists_WithTheRun()
    {
        var admin = Admin();
        var first = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await _api.Create(admin, InventoryApi.Input(first.Body.GetProperty("location").GetProperty("id").GetGuid(), InventoryApi.Yesterday));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await InventoryApi.ReadJson(response);
        Assert.Equal("runExists", InventoryApi.Code(problem));
        Assert.Equal(first.Id, problem.GetProperty("run").GetProperty("id").GetGuid());
        Assert.Equal("2026-03-14", problem.GetProperty("run").GetProperty("inventoryDate").GetString());
    }

    [Fact]
    public async Task Create_DateNotAfterBookedDate_IsRefusedWithTheLastBookedDate()
    {
        var admin = Admin();
        var location = await NewLocation(admin);
        await _api.SeedBookedRun(location, new DateOnly(2026, 3, 10), await SeedVendor(admin));

        foreach (var date in new[] { new DateOnly(2026, 3, 10), new DateOnly(2026, 3, 9) })
        {
            var response = await _api.Create(admin, InventoryApi.Input(location, date));
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            var problem = await InventoryApi.ReadJson(response);
            Assert.Equal("dateNotAfterBooked", InventoryApi.Code(problem));
            Assert.Equal("2026-03-10", problem.GetProperty("lastBookedDate").GetString());
        }

        Assert.Equal(HttpStatusCode.Created, (await _api.Create(admin, InventoryApi.Input(location, new DateOnly(2026, 3, 11)))).StatusCode);
    }

    [Fact]
    public async Task Create_WithoutJsonContentType_IsUnsupportedMediaType()
    {
        var response = await Admin().SendAsync(Raw(HttpMethod.Post, InventoryApi.RunsUrl, "text/plain", "{}"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    // ------------------------------------------------------------------ change

    [Fact]
    public async Task Update_WithoutIfMatch_IsPreconditionRequired()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await _api.Update(admin, run.Id, null, InventoryApi.Input(run.Body.GetProperty("location").GetProperty("id").GetGuid(), InventoryApi.Yesterday));

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
    }

    [Fact]
    public async Task Update_StaleIfMatch_IsPreconditionFailed_WithTheCurrentRun()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var locationId = run.Body.GetProperty("location").GetProperty("id").GetGuid();
        var changed = await _api.Update(admin, run.Id, run.ETag, InventoryApi.Input(locationId, InventoryApi.Yesterday));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        var stale = await _api.Update(admin, run.Id, run.ETag, InventoryApi.Input(locationId, InventoryApi.Tomorrow));

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal(changed.Headers.ETag!.Tag, stale.Headers.ETag!.Tag);
        var current = await InventoryApi.ReadJson(stale);
        Assert.Equal(run.Id, current.GetProperty("id").GetGuid());
        Assert.Equal("2026-03-13", current.GetProperty("inventoryDate").GetString());
    }

    [Fact]
    public async Task Update_ChangesTheDate_AndRecalculatesTheStichzeitpunkt()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var locationId = run.Body.GetProperty("location").GetProperty("id").GetGuid();

        var response = await _api.Update(admin, run.Id, run.ETag, InventoryApi.Input(locationId, InventoryApi.Yesterday));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(run.ETag, response.Headers.ETag!.Tag);
        var body = await InventoryApi.ReadJson(response);
        Assert.Equal("2026-03-13", body.GetProperty("inventoryDate").GetString());
        Assert.Equal("2026-03-13T23:59:59.9999999+01:00", body.GetProperty("stichzeitpunkt").GetString());
        Assert.Equal("2026-03-14", body.GetProperty("closableFrom").GetString());
        Assert.True(body.GetProperty("cutoffPassed").GetBoolean());
    }

    [Fact]
    public async Task Update_ToALocationWithAnUnbookedRun_IsRunExists()
    {
        var admin = Admin();
        var other = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        var otherLocation = other.Body.GetProperty("location").GetProperty("id").GetGuid();

        var response = await _api.Update(admin, run.Id, run.ETag, InventoryApi.Input(otherLocation, InventoryApi.Yesterday));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await InventoryApi.ReadJson(response);
        Assert.Equal("runExists", InventoryApi.Code(problem));
        Assert.Equal(other.Id, problem.GetProperty("run").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Update_IsLocked_WhileEntriesExist_AndAllowedAgainAfterDeletingThem()
    {
        var admin = Admin();
        var locationId = await NewLocation(admin);
        var run = await _api.CreateRun(locationId, InventoryApi.Today);
        var article = await _api.Stock.CreateArticle(admin, await _api.Stock.Articles.SeedMasterData(admin));
        await _api.SeedEntry(run.Id, article.Id, 2m, 1.50m);

        // The same values are no change and stay allowed.
        var same = await _api.Update(admin, run.Id, run.ETag, InventoryApi.Input(locationId, InventoryApi.Today));
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        var current = same.Headers.ETag!.Tag;

        var date = await _api.Update(admin, run.Id, current, InventoryApi.Input(locationId, InventoryApi.Yesterday));
        Assert.Equal(HttpStatusCode.Conflict, date.StatusCode);
        var dateProblem = await InventoryApi.ReadJson(date);
        Assert.Equal("locked", InventoryApi.Code(dateProblem));
        Assert.Equal(["inventoryDate"], Fields(dateProblem));

        var otherLocation = await NewLocation(admin);
        var location = await _api.Update(admin, run.Id, current, InventoryApi.Input(otherLocation, InventoryApi.Today));
        Assert.Equal(HttpStatusCode.Conflict, location.StatusCode);
        Assert.Equal(["locationId"], Fields(await InventoryApi.ReadJson(location)));

        Assert.Equal(1, await _api.DeleteEntries(run.Id));
        var unlocked = await _api.Update(admin, run.Id, current, InventoryApi.Input(locationId, InventoryApi.Yesterday));
        Assert.Equal(HttpStatusCode.OK, unlocked.StatusCode);
    }

    [Fact]
    public async Task Update_OfABookedRun_IsBooked()
    {
        var admin = Admin();
        var vendor = await SeedVendor(admin);
        var location = await NewLocation(admin);
        var booked = await _api.SeedBookedRun(location, new DateOnly(2026, 3, 10), vendor);
        var etag = await _api.ETagOf(admin, booked);

        var response = await _api.Update(admin, booked, etag, InventoryApi.Input(location, new DateOnly(2026, 3, 11)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("booked", InventoryApi.Code(await InventoryApi.ReadJson(response)));
    }

    // ------------------------------------------------------------------ delete

    [Fact]
    public async Task Delete_WithoutEntries_RemovesTheRun()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await _api.Delete(admin, run.Id, run.ETag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(await _api.Exists(run.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Get(admin, run.Id)).StatusCode);
    }

    [Fact]
    public async Task Delete_WithoutIfMatch_IsPreconditionRequired()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        Assert.Equal(HttpStatusCode.PreconditionRequired, (await _api.Delete(admin, run.Id, null)).StatusCode);
    }

    [Fact]
    public async Task Delete_WithEntries_IsHasEntries_WithTheCount()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var first = await _api.Stock.CreateArticle(admin, seed);
        var second = await _api.Stock.CreateArticle(admin, seed);
        await _api.SeedEntry(run.Id, first.Id, 1m, 2m);
        await _api.SeedEntry(run.Id, second.Id, 3m, 2m);

        var response = await _api.Delete(admin, run.Id, run.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await InventoryApi.ReadJson(response);
        Assert.Equal("hasEntries", InventoryApi.Code(problem));
        Assert.Equal(2, problem.GetProperty("count").GetInt32());
        Assert.True(await _api.Exists(run.Id));
    }

    [Fact]
    public async Task Delete_OfABookedRun_IsBooked()
    {
        var admin = Admin();
        var booked = await _api.SeedBookedRun(await NewLocation(admin), new DateOnly(2026, 3, 10), await SeedVendor(admin));

        var response = await _api.Delete(admin, booked, await _api.ETagOf(admin, booked));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("booked", InventoryApi.Code(await InventoryApi.ReadJson(response)));
    }

    // ------------------------------------------------------------------ close and reopen

    [Fact]
    public async Task Close_BeforeTheDayAfterTheStichtag_IsTooEarly_WithClosableFrom()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await _api.Close(admin, run.Id, run.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await InventoryApi.ReadJson(response);
        Assert.Equal("tooEarly", InventoryApi.Code(problem));
        Assert.Equal("2026-03-15", ClosableFrom(problem));
        Assert.Equal("open", (await InventoryApi.ReadJson(await _api.Get(admin, run.Id))).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Close_AfterTheCutoff_IsClosed_AndClosingAgainIsNotOpen()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);

        var closed = await _api.Close(admin, run.Id, run.ETag);

        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.NotEqual(run.ETag, closed.Headers.ETag!.Tag);
        var body = await InventoryApi.ReadJson(closed);
        Assert.Equal("closed", body.GetProperty("status").GetString());
        Assert.True(body.GetProperty("cutoffPassed").GetBoolean());

        var again = await _api.Close(admin, run.Id, closed.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("notOpen", InventoryApi.Code(await InventoryApi.ReadJson(again)));
    }

    [Fact]
    public async Task Close_WithAStaleIfMatch_IsPreconditionFailed()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        var locationId = run.Body.GetProperty("location").GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await _api.Update(admin, run.Id, run.ETag, InventoryApi.Input(locationId, InventoryApi.Yesterday.AddDays(-1)))).StatusCode);

        var response = await _api.Close(admin, run.Id, run.ETag);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(run.Id, (await InventoryApi.ReadJson(response)).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Close_OfABookedRun_IsNotOpen()
    {
        var admin = Admin();
        var booked = await _api.SeedBookedRun(await NewLocation(admin), new DateOnly(2026, 3, 10), await SeedVendor(admin));

        var response = await _api.Close(admin, booked, await _api.ETagOf(admin, booked));

        Assert.Equal("notOpen", InventoryApi.Code(await InventoryApi.ReadJson(response)));
    }

    [Fact]
    public async Task Reopen_OfAnOpenRun_IsNotClosed()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);

        var response = await _api.Reopen(admin, run.Id, run.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("notClosed", InventoryApi.Code(await InventoryApi.ReadJson(response)));
    }

    [Fact]
    public async Task Reopen_OfAClosedRun_IsOpenAgain()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Yesterday);
        var closed = await _api.Close(admin, run.Id, run.ETag);

        var reopened = await _api.Reopen(admin, run.Id, closed.Headers.ETag!.Tag);

        Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
        Assert.Equal("open", (await InventoryApi.ReadJson(reopened)).GetProperty("status").GetString());
        Assert.Equal((byte)1, await _api.StatusOf(run.Id));
    }

    [Fact]
    public async Task Reopen_OfABookedRun_IsBooked()
    {
        var admin = Admin();
        var booked = await _api.SeedBookedRun(await NewLocation(admin), new DateOnly(2026, 3, 10), await SeedVendor(admin));

        var response = await _api.Reopen(admin, booked, await _api.ETagOf(admin, booked));

        Assert.Equal("booked", InventoryApi.Code(await InventoryApi.ReadJson(response)));
        Assert.Equal((byte)3, await _api.StatusOf(booked));
    }

    [Fact]
    public async Task UnknownRun_IsNotFound_ForEveryOperation()
    {
        var admin = Admin();
        var id = Guid.CreateVersion7();
        var etag = "\"0000000000000001\"";

        Assert.Equal(HttpStatusCode.NotFound, (await _api.Get(admin, id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Update(admin, id, etag, InventoryApi.Input(Guid.NewGuid(), InventoryApi.Today))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Delete(admin, id, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Close(admin, id, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Reopen(admin, id, etag)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.History(admin, id)).StatusCode);
    }

    // ------------------------------------------------------------------ list and aggregates

    [Fact]
    public async Task List_OrdersByInventoryDateDescending_ThenByLocationName()
    {
        var admin = Admin();
        // Created in the opposite order, so the sort is not the insertion order.
        var secondLocation = (await _api.Stock.CreateLocation(admin, "B-Ort " + Guid.NewGuid().ToString("N"))).Id;
        var thirdLocation = (await _api.Stock.CreateLocation(admin, "A-Ort " + Guid.NewGuid().ToString("N"))).Id;
        var firstLocation = (await _api.Stock.CreateLocation(admin, "A-Ort " + Guid.NewGuid().ToString("N"))).Id;
        var second = await _api.CreateRun(secondLocation, new DateOnly(2025, 6, 2));
        var third = await _api.CreateRun(thirdLocation, new DateOnly(2025, 6, 1));
        var first = await _api.CreateRun(firstLocation, new DateOnly(2025, 6, 2));

        var list = await InventoryApi.ReadJson(await _api.List(admin));
        var ids = new HashSet<Guid> { first.Id, second.Id, third.Id };
        var order = list.EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).Where(ids.Contains).ToList();

        Assert.Equal([first.Id, second.Id, third.Id], order);
    }

    [Fact]
    public async Task List_AndDetails_CountArticlesAndTheirValue_FromTheEntries()
    {
        var admin = Admin();
        var run = await _api.CreateRun(await NewLocation(admin), InventoryApi.Today);
        var seed = await _api.Stock.Articles.SeedMasterData(admin);
        var first = await _api.Stock.CreateArticle(admin, seed);
        var second = await _api.Stock.CreateArticle(admin, seed);
        await _api.SeedEntry(run.Id, first.Id, 2m, 1.50m);
        await _api.SeedEntry(run.Id, second.Id, 1m, 4.00m);
        await _api.SeedEntry(run.Id, first.Id, 1m, 1.50m);

        var listed = (await InventoryApi.ReadJson(await _api.List(admin))).EnumerateArray()
            .Single(r => r.GetProperty("id").GetGuid() == run.Id);
        Assert.Equal(2, listed.GetProperty("articleCount").GetInt32());
        Assert.Equal(8.50m, listed.GetProperty("inventoryValue").GetDecimal());

        var details = await InventoryApi.ReadJson(await _api.Get(admin, run.Id));
        Assert.Equal(2, details.GetProperty("articleCount").GetInt32());
        Assert.Equal(8.50m, details.GetProperty("inventoryValue").GetDecimal());
        Assert.True(details.GetProperty("hasEntries").GetBoolean());
    }

    // ------------------------------------------------------------------ history

    [Fact]
    public async Task History_RecordsCreatedChangedClosedReopenedAndDeleted_NewestFirst()
    {
        var admin = Admin();
        var locationId = await NewLocation(admin);
        var run = await _api.CreateRun(locationId, InventoryApi.Today);
        var changed = await _api.Update(admin, run.Id, run.ETag, InventoryApi.Input(locationId, InventoryApi.Yesterday));
        var closed = await _api.Close(admin, run.Id, changed.Headers.ETag!.Tag);
        var reopened = await _api.Reopen(admin, run.Id, closed.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.NoContent, (await _api.Delete(admin, run.Id, reopened.Headers.ETag!.Tag)).StatusCode);

        var response = await _api.History(admin, run.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var history = await InventoryApi.ReadJson(response);
        Assert.Equal(["Deleted", "Reopened", "Closed", "Changed", "Created"], StockApi.Events(history));
        var entries = history.EnumerateArray().ToList();

        var created = StockApi.Changes(entries[4]);
        Assert.Contains(created, c => c.GetProperty("field").GetString() == "location");
        Assert.Contains(created, c => c.GetProperty("field").GetString() == "inventoryDate" && c.GetProperty("new").GetString() == "2026-03-14");

        var change = StockApi.Changes(entries[3]);
        var dateChange = Assert.Single(change);
        Assert.Equal("inventoryDate", dateChange.GetProperty("field").GetString());
        Assert.Equal("2026-03-14", dateChange.GetProperty("old").GetString());
        Assert.Equal("2026-03-13", dateChange.GetProperty("new").GetString());
    }
}
