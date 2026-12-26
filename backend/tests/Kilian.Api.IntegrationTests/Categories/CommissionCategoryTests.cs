using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.Categories;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Categories.CategoryApi;

namespace Kilian.Api.IntegrationTests.Categories;

/// <summary>The built-in category "Kommissionsware" and its subcategories (feature 017, FR-001 to FR-006).</summary>
public sealed class CommissionCategoryTests : IClassFixture<KilianFactory>
{
    private static readonly Guid BuiltIn = Category.CommissionId;

    private static int _number = 3200;

    private readonly KilianFactory _factory;
    private readonly CategoryApi _api;

    public CommissionCategoryTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new CategoryApi(factory);
        _ = factory.CreateClient();
    }

    private Task<Guid> Clearing() => PosTestData.SeedClearingAccountAsync(_factory, (short)Interlocked.Increment(ref _number));

    private static Task<HttpResponseMessage> PutBuiltIn(HttpClient admin, string etag, string name = "Kommissionsware", Guid? accountId = null, bool noCustomerDiscount = false) =>
        admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{BuiltIn}", etag, JsonSerializer.Serialize(new { name, proceedsAccountId = accountId, noCustomerDiscount })));

    private static async Task AssertBuiltInRefusal(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("builtInCategory", (await ReadJson(response)).GetProperty("code").GetString());
    }

    private async Task AssertBuiltInUnchanged()
    {
        Assert.Equal(1, await _api.Scalar<int>(
            "SELECT COUNT(*) FROM Categories WHERE Id = @id AND Name = N'Kommissionsware' COLLATE Latin1_General_BIN2 AND IsActive = 1 AND ProceedsAccountId IS NULL",
            ("@id", BuiltIn)));
    }

    [Fact]
    public async Task List_AndDetails_MarkTheBuiltInCategoryAndItsSubcategories()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        var sub = await _api.CreateCategory(admin, account.Id, BuiltIn);
        var normal = await _api.CreateCategory(admin, account.Id);
        var normalSub = await _api.CreateCategory(admin, account.Id, normal.Id);

        foreach (var (id, isBuiltIn, isCommission) in new[] { (BuiltIn, true, true), (sub.Id, false, true), (normal.Id, false, false), (normalSub.Id, false, false) })
        {
            var item = await ListItem(admin, id);
            var details = await ReadJson(await admin.GetAsync($"{Url}/{id}"));
            foreach (var body in new[] { item, details })
            {
                Assert.Equal(isBuiltIn, body.GetProperty("isBuiltIn").GetBoolean());
                Assert.Equal(isCommission, body.GetProperty("isCommission").GetBoolean());
            }
        }

        Assert.Equal(JsonValueKind.Null, (await ListItem(admin, BuiltIn)).GetProperty("proceedsAccount").ValueKind);
    }

    [Theory]
    [InlineData("Kommissionswaren")]
    [InlineData("kommissionsware")]
    public async Task Rename_IsRefused(string name)
    {
        using var admin = _api.Admin();
        var etag = await ListETag(admin, BuiltIn);

        await AssertBuiltInRefusal(await PutBuiltIn(admin, etag, name));

        await AssertBuiltInUnchanged();
    }

    [Fact]
    public async Task AnAccount_IsRefused()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);

        await AssertBuiltInRefusal(await PutBuiltIn(admin, await ListETag(admin, BuiltIn), accountId: account.Id));
        await AssertBuiltInRefusal(await PutBuiltIn(admin, await ListETag(admin, BuiltIn), accountId: await Clearing()));

        await AssertBuiltInUnchanged();
    }

    [Fact]
    public async Task Deactivate_IsRefused_AndTheSubcategoriesStayActive()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        var sub = await _api.CreateCategory(admin, account.Id, BuiltIn);

        var response = await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{BuiltIn}/active", await ListETag(admin, BuiltIn), "{\"isActive\":false}"));

        await AssertBuiltInRefusal(response);
        await AssertBuiltInUnchanged();
        Assert.True((await ListItem(admin, sub.Id)).GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task Delete_IsRefused_AlsoWithoutSubcategories()
    {
        // An own database: the tests of this class add subcategories to the shared one.
        using var factory = new KilianFactory();
        using var admin = factory.CreateClientAs(Caller.Admin);

        var response = await Delete(admin, BuiltIn, await ListETag(admin, BuiltIn));

        await AssertBuiltInRefusal(response);
        Assert.Equal(1, await new CategoryApi(factory).CategoryCount(BuiltIn));
    }

    [Fact]
    public async Task Delete_IsRefused_AsBuiltIn_AlsoWithSubcategories()
    {
        using var admin = _api.Admin();
        await _api.CreateCategory(admin, (await _api.CreateAccount(admin)).Id, BuiltIn);

        await AssertBuiltInRefusal(await Delete(admin, BuiltIn, await ListETag(admin, BuiltIn)));
    }

    [Fact]
    public async Task NoCustomerDiscount_CanBeChanged_AndIsTheOnlyChangeInTheHistory()
    {
        using var admin = _api.Admin();

        var on = await PutBuiltIn(admin, await ListETag(admin, BuiltIn), noCustomerDiscount: true);
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.True((await ReadJson(on)).GetProperty("noCustomerDiscount").GetBoolean());
        // The seeded "Created" entry carries the date of the migration, so the entry is found by its event.
        var changed = (await _api.History(admin, BuiltIn)).EnumerateArray().Single(e => e.GetProperty("event").GetString() == "Changed");
        var changes = changed.GetProperty("changes").EnumerateArray().ToList();
        Assert.Equal("noCustomerDiscount", Assert.Single(changes).GetProperty("field").GetString());

        var off = await PutBuiltIn(admin, on.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        await AssertBuiltInUnchanged();
    }

    [Fact]
    public async Task Subcategory_TakesAProceedsOrAClearingAccount_AndCanSwitchBetweenThem()
    {
        using var admin = _api.Admin();
        var proceeds = await _api.CreateAccount(admin);
        var clearing = await Clearing();

        var onClearing = await _api.CreateCategory(admin, clearing, BuiltIn);
        var onProceeds = await _api.CreateCategory(admin, proceeds.Id, BuiltIn);

        var toProceeds = await Put(admin, onClearing.Id, onClearing.Name, proceeds.Id, await ListETag(admin, onClearing.Id));
        var toClearing = await Put(admin, onProceeds.Id, onProceeds.Name, clearing, await ListETag(admin, onProceeds.Id));

        Assert.Equal(HttpStatusCode.OK, toProceeds.StatusCode);
        Assert.Equal(HttpStatusCode.OK, toClearing.StatusCode);
        Assert.Equal("clearing", (await ReadJson(toClearing)).GetProperty("proceedsAccount").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Subcategory_WithAnAssetAccount_IsRefused()
    {
        using var admin = _api.Admin();
        var asset = await PosTestData.SeedAssetAccountAsync(_factory, 2200);

        var response = await Post(admin, UniqueName(), asset, BuiltIn);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["accountKind"], Errors(await ReadJson(response), "proceedsAccountId"));
    }

    [Fact]
    public async Task Subcategory_NeedsAnAccount_OnCreateAndChange()
    {
        using var admin = _api.Admin();
        var sub = await _api.CreateCategory(admin, await Clearing(), BuiltIn);

        var created = await admin.PostAsJsonAsync(Url, new { name = UniqueName(), parentId = BuiltIn });
        var changed = await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{sub.Id}", await ListETag(admin, sub.Id), JsonSerializer.Serialize(new { name = sub.Name })));

        foreach (var response in new[] { created, changed })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(["required"], Errors(await ReadJson(response), "proceedsAccountId"));
        }
    }

    [Fact]
    public async Task Subcategory_FollowsTheNormalRules_DeactivateReactivateAndDelete()
    {
        using var admin = _api.Admin();
        var sub = await _api.CreateCategory(admin, await Clearing(), BuiltIn);

        var off = await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{sub.Id}/active", sub.ETag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var on = await admin.SendAsync(Request(HttpMethod.Put, $"{Url}/{sub.Id}/active", off.Headers.ETag!.Tag, "{\"isActive\":true}"));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        var deleted = await Delete(admin, sub.Id, on.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task ATopLevelCategoryNamedKommissionsware_IsADuplicate()
    {
        using var admin = _api.Admin();

        var response = await Post(admin, "Kommissionsware", (await _api.CreateAccount(admin)).Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
    }
}
