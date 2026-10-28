using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Categories.CategoryApi;

namespace Kilian.Api.IntegrationTests.Categories;

/// <summary>PUT /api/categories/{id}/active: status with the parent/subcategory cascade (US4; data-model.md state transitions, research R5 and R6).</summary>
public sealed class CategoryActiveTests : IClassFixture<KilianFactory>
{
    private readonly CategoryApi _api;

    public CategoryActiveTests(KilianFactory factory) => _api = new CategoryApi(factory);

    private static Task<HttpResponseMessage> SetActive(HttpClient client, Guid id, bool isActive, string? ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", ifMatch, $"{{\"isActive\":{(isActive ? "true" : "false")}}}"));

    private static async Task<JsonElement> Ok(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    private static Guid[] ChangedIds(JsonElement body) => body.GetProperty("changed").EnumerateArray().Select(e => e.GetProperty("id").GetGuid()).ToArray();

    private async Task<bool> IsActive(HttpClient client, Guid id) => (await ListItem(client, id)).GetProperty("isActive").GetBoolean();

    private async Task<string[]> EventsOf(HttpClient client, Guid id) => Events(await _api.History(client, id)).Reverse().ToArray();

    private static JsonElement NewestEntry(JsonElement history) => history.EnumerateArray().First();

    private async Task<(Cat Parent, Cat Candles, Cat Balls, Account Account)> Family(HttpClient client)
    {
        var account = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id, name: UniqueName("Weihnachten"));
        var candles = await _api.CreateCategory(client, account.Id, parent.Id, "Kerzen");
        var balls = await _api.CreateCategory(client, account.Id, parent.Id, "Kugeln");
        return (parent, candles, balls, account);
    }

    // ---- deactivate ----

    [Fact]
    public async Task DeactivateParent_DeactivatesActiveSubcategoriesToo_ReportsThemInChanged_AndWritesOneEntryEach()
    {
        using var client = _api.Admin();
        var (parent, candles, balls, account) = await Family(client);
        var old = await _api.CreateCategory(client, account.Id, parent.Id, "Alt");
        var oldEtag = await ListETag(client, old.Id);
        Assert.Equal(HttpStatusCode.OK, (await SetActive(client, old.Id, false, oldEtag)).StatusCode);
        var oldEntries = await _api.HistoryCount(old.Id);

        var response = await SetActive(client, parent.Id, false, await ListETag(client, parent.Id));

        var body = await Ok(response);
        Assert.False(body.GetProperty("category").GetProperty("isActive").GetBoolean());
        Assert.Equal(parent.Id, body.GetProperty("category").GetProperty("id").GetGuid());
        Assert.Equal(response.Headers.ETag!.Tag, body.GetProperty("category").GetProperty("etag").GetString());
        var changed = ChangedIds(body);
        Assert.Equal(parent.Id, changed[0]);
        Assert.Equal(new[] { parent.Id, candles.Id, balls.Id }.Order(), changed.Order());
        Assert.All(body.GetProperty("changed").EnumerateArray(), e =>
        {
            Assert.False(e.GetProperty("isActive").GetBoolean());
            Assert.False(string.IsNullOrEmpty(e.GetProperty("displayName").GetString()));
        });
        Assert.Contains($"{parent.Name} | Kerzen", body.GetProperty("changed").EnumerateArray().Select(e => e.GetProperty("displayName").GetString()));

        foreach (var id in changed)
        {
            Assert.False(await IsActive(client, id));
        }

        Assert.Equal(["Created", "Deactivated"], await EventsOf(client, parent.Id));
        Assert.Equal(["Created", "Deactivated"], await EventsOf(client, candles.Id));
        Assert.Equal(["Created", "Deactivated"], await EventsOf(client, balls.Id));
        Assert.Equal(oldEntries, await _api.HistoryCount(old.Id));

        var parentEntry = NewestEntry(await _api.History(client, parent.Id));
        Assert.False(parentEntry.TryGetProperty("causedBy", out _));
        var change = Assert.Single(parentEntry.GetProperty("changes").EnumerateArray());
        Assert.Equal("isActive", change.GetProperty("field").GetString());
        var childEntry = NewestEntry(await _api.History(client, candles.Id));
        Assert.Equal(parent.Id, childEntry.GetProperty("causedBy").GetProperty("id").GetGuid());
        Assert.Equal(parent.Name, childEntry.GetProperty("causedBy").GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task DeactivateSubcategory_ChangesOnlyItself_AndTheParentStaysActive()
    {
        using var client = _api.Admin();
        var (parent, candles, balls, _) = await Family(client);

        var body = await Ok(await SetActive(client, candles.Id, false, await ListETag(client, candles.Id)));

        Assert.Equal([candles.Id], ChangedIds(body));
        Assert.False(await IsActive(client, candles.Id));
        Assert.True(await IsActive(client, parent.Id));
        Assert.True(await IsActive(client, balls.Id));
        Assert.False(NewestEntry(await _api.History(client, candles.Id)).TryGetProperty("causedBy", out _));
        Assert.Equal(1, await _api.HistoryCount(parent.Id));
    }

    [Fact]
    public async Task Deactivate_BumpsTheETagOfTheWholeFamily()
    {
        using var client = _api.Admin();
        var (parent, candles, balls, _) = await Family(client);
        var before = (Parent: await ListETag(client, parent.Id), Balls: await ListETag(client, balls.Id));

        await Ok(await SetActive(client, candles.Id, false, await ListETag(client, candles.Id)));

        Assert.NotEqual(before.Parent, await ListETag(client, parent.Id));
        Assert.NotEqual(before.Balls, await ListETag(client, balls.Id));
    }

    // ---- reactivate ----

    [Fact]
    public async Task ReactivateParent_ChangesOnlyTheParent_SubcategoriesStayDeactivated()
    {
        using var client = _api.Admin();
        var (parent, candles, _, _) = await Family(client);
        await Ok(await SetActive(client, parent.Id, false, await ListETag(client, parent.Id)));

        var body = await Ok(await SetActive(client, parent.Id, true, await ListETag(client, parent.Id)));

        Assert.Equal([parent.Id], ChangedIds(body));
        Assert.True(body.GetProperty("category").GetProperty("isActive").GetBoolean());
        Assert.True(await IsActive(client, parent.Id));
        Assert.False(await IsActive(client, candles.Id));
        Assert.Equal(["Created", "Deactivated", "Reactivated"], await EventsOf(client, parent.Id));
        Assert.Equal(["Created", "Deactivated"], await EventsOf(client, candles.Id));
    }

    [Fact]
    public async Task ReactivateSubcategory_WithActiveParent_ChangesOnlyItself()
    {
        using var client = _api.Admin();
        var (parent, candles, _, _) = await Family(client);
        await Ok(await SetActive(client, candles.Id, false, await ListETag(client, candles.Id)));

        var body = await Ok(await SetActive(client, candles.Id, true, await ListETag(client, candles.Id)));

        Assert.Equal([candles.Id], ChangedIds(body));
        Assert.True(await IsActive(client, candles.Id));
        Assert.Equal(1, await _api.HistoryCount(parent.Id));
    }

    [Fact]
    public async Task ReactivateSubcategory_WithInactiveParent_ReactivatesTheParentToo_SiblingsStayDeactivated()
    {
        using var client = _api.Admin();
        var (parent, candles, balls, _) = await Family(client);
        await Ok(await SetActive(client, parent.Id, false, await ListETag(client, parent.Id)));

        var body = await Ok(await SetActive(client, candles.Id, true, await ListETag(client, candles.Id)));

        Assert.Equal([candles.Id, parent.Id], ChangedIds(body));
        Assert.True(await IsActive(client, candles.Id));
        Assert.True(await IsActive(client, parent.Id));
        Assert.False(await IsActive(client, balls.Id));

        var parentEntry = NewestEntry(await _api.History(client, parent.Id));
        Assert.Equal("Reactivated", parentEntry.GetProperty("event").GetString());
        Assert.Equal(candles.Id, parentEntry.GetProperty("causedBy").GetProperty("id").GetGuid());
        Assert.Equal($"{parent.Name} | Kerzen", parentEntry.GetProperty("causedBy").GetProperty("displayName").GetString());
        var ownEntry = NewestEntry(await _api.History(client, candles.Id));
        Assert.Equal("Reactivated", ownEntry.GetProperty("event").GetString());
        Assert.False(ownEntry.TryGetProperty("causedBy", out _));
    }

    [Fact]
    public async Task Reactivate_WithAnInactiveOwnAccount_Returns409ReactivationBlocked_AndChangesNothing()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);
        await Ok(await SetActive(client, category.Id, false, await ListETag(client, category.Id)));
        await CategoryApi.DeactivateAccount(client, account);
        var etag = await ListETag(client, category.Id);
        var entries = await _api.HistoryCount(category.Id);

        var response = await SetActive(client, category.Id, true, etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("reactivationBlocked", problem.GetProperty("code").GetString());
        var blockedBy = problem.GetProperty("blockedBy");
        Assert.Equal("proceedsAccount", blockedBy.GetProperty("type").GetString());
        Assert.Equal(account.Id, blockedBy.GetProperty("id").GetGuid());
        Assert.True(blockedBy.TryGetProperty("accountNumber", out _));
        Assert.True(blockedBy.TryGetProperty("name", out _));
        Assert.False(await IsActive(client, category.Id));
        Assert.Equal(entries, await _api.HistoryCount(category.Id));
        Assert.Equal(etag, await ListETag(client, category.Id));
    }

    [Fact]
    public async Task ReactivateSubcategory_WithInactiveParentWhoseAccountIsInactive_IsBlockedByTheParentsAccount()
    {
        using var client = _api.Admin();
        var parentAccount = await _api.CreateAccount(client);
        var ownAccount = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, parentAccount.Id);
        var sub = await _api.CreateCategory(client, ownAccount.Id, parent.Id);
        await Ok(await SetActive(client, parent.Id, false, await ListETag(client, parent.Id)));
        await CategoryApi.DeactivateAccount(client, parentAccount);

        var response = await SetActive(client, sub.Id, true, await ListETag(client, sub.Id));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("reactivationBlocked", problem.GetProperty("code").GetString());
        Assert.Equal("proceedsAccount", problem.GetProperty("blockedBy").GetProperty("type").GetString());
        Assert.Equal(parentAccount.Id, problem.GetProperty("blockedBy").GetProperty("id").GetGuid());
        Assert.False(await IsActive(client, sub.Id));
        Assert.False(await IsActive(client, parent.Id));
    }

    [Fact]
    public async Task Reactivate_WhenBothAccountsAreInactive_NamesTheOwnAccount()
    {
        using var client = _api.Admin();
        var parentAccount = await _api.CreateAccount(client);
        var ownAccount = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, parentAccount.Id);
        var sub = await _api.CreateCategory(client, ownAccount.Id, parent.Id);
        await Ok(await SetActive(client, parent.Id, false, await ListETag(client, parent.Id)));
        await CategoryApi.DeactivateAccount(client, parentAccount);
        await CategoryApi.DeactivateAccount(client, ownAccount);

        var response = await SetActive(client, sub.Id, true, await ListETag(client, sub.Id));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(ownAccount.Id, (await ReadJson(response)).GetProperty("blockedBy").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Deactivate_IsAllowedWhileTheAccountIsInactive()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);
        await CategoryApi.DeactivateAccount(client, account);

        var body = await Ok(await SetActive(client, category.Id, false, await ListETag(client, category.Id)));

        Assert.Equal([category.Id], ChangedIds(body));
    }

    // ---- no-op and refusals ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingTheCurrentValue_Returns200WithAnEmptyChangedList_NoEntry_SameETag(bool current)
    {
        using var client = _api.Admin();
        var (parent, candles, _, _) = await Family(client);
        if (!current)
        {
            await Ok(await SetActive(client, parent.Id, false, await ListETag(client, parent.Id)));
        }

        var etag = await ListETag(client, parent.Id);
        var entries = (await _api.HistoryCount(parent.Id), await _api.HistoryCount(candles.Id));

        var response = await SetActive(client, parent.Id, current, etag);

        var body = await Ok(response);
        Assert.Empty(body.GetProperty("changed").EnumerateArray());
        Assert.Equal(current, body.GetProperty("category").GetProperty("isActive").GetBoolean());
        Assert.Equal(etag, response.Headers.ETag!.Tag);
        Assert.Equal(etag, body.GetProperty("category").GetProperty("etag").GetString());
        Assert.Equal(etag, await ListETag(client, parent.Id));
        Assert.Equal(entries, (await _api.HistoryCount(parent.Id), await _api.HistoryCount(candles.Id)));
    }

    [Fact]
    public async Task SettingTheCurrentValue_DoesNotReportABlock_EvenWithAnInactiveAccount()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);
        await CategoryApi.DeactivateAccount(client, account);

        var body = await Ok(await SetActive(client, category.Id, true, await ListETag(client, category.Id)));

        Assert.Empty(body.GetProperty("changed").EnumerateArray());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"isActive\":\"yes\"}")]
    [InlineData("{\"isActive\":null}")]
    [InlineData("[]")]
    public async Task BodyWithoutABooleanIsActive_Returns400Required_AndChangesNothing(string json)
    {
        using var client = _api.Admin();
        var (parent, _, _, _) = await Family(client);
        var etag = await ListETag(client, parent.Id);

        var response = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{parent.Id}/active", etag, json));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "isActive"));
        Assert.True(await IsActive(client, parent.Id));
        Assert.Equal(etag, await ListETag(client, parent.Id));
    }

    [Fact]
    public async Task UnknownId_Returns404()
    {
        using var client = _api.Admin();

        var response = await SetActive(client, Guid.NewGuid(), false, "\"AAAAAAAAAAA=\"");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*")]
    public async Task MissingOrWildcardIfMatch_Returns428(string? ifMatch)
    {
        using var client = _api.Admin();
        var (parent, _, _, _) = await Family(client);

        var response = await SetActive(client, parent.Id, false, ifMatch);

        Assert.Equal((HttpStatusCode)428, response.StatusCode);
        Assert.True(await IsActive(client, parent.Id));
    }

    [Fact]
    public async Task StaleIfMatch_Returns412_AndChangesNothing()
    {
        using var client = _api.Admin();
        var (parent, candles, _, _) = await Family(client);
        var stale = await ListETag(client, parent.Id);
        // Renaming a subcategory changes the ETag of every category of the family (research R6).
        await Put(client, candles.Id, UniqueName("Neu"), (await ListItem(client, candles.Id)).GetProperty("proceedsAccount").GetProperty("id").GetGuid(), await ListETag(client, candles.Id));

        var response = await SetActive(client, parent.Id, false, stale);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.True(await IsActive(client, parent.Id));
        Assert.True(await IsActive(client, candles.Id));
    }

    [Fact]
    public async Task CreateSubcategory_BeneathADeactivatedParent_Returns409ParentIdInactive()
    {
        using var client = _api.Admin();
        var (parent, _, _, account) = await Family(client);
        await Ok(await SetActive(client, parent.Id, false, await ListETag(client, parent.Id)));

        var response = await Post(client, UniqueName(), account.Id, parent.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], Errors(await ReadJson(response), "parentId"));
    }

    // ---- SC-003 ----

    [Fact]
    public async Task After50RandomDeactivationsAndReactivations_NoActiveSubcategoryHasAnInactiveParent()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var parents = new List<Cat>();
        var all = new List<Guid>();
        for (var p = 0; p < 3; p++)
        {
            var parent = await _api.CreateCategory(client, account.Id);
            parents.Add(parent);
            all.Add(parent.Id);
            for (var s = 0; s < 3; s++)
            {
                all.Add((await _api.CreateCategory(client, account.Id, parent.Id)).Id);
            }
        }

        var random = new Random(20260101);
        for (var step = 0; step < 50; step++)
        {
            var id = all[random.Next(all.Count)];
            var response = await SetActive(client, id, random.Next(2) == 0, await ListETag(client, id));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(0, await _api.Scalar<int>(
                "SELECT COUNT(*) FROM Categories c JOIN Categories p ON p.Id = c.ParentId WHERE c.IsActive = 1 AND p.IsActive = 0 AND c.Id IN (SELECT Id FROM Categories WHERE ProceedsAccountId = @a)",
                ("@a", account.Id)));
        }
    }
}
