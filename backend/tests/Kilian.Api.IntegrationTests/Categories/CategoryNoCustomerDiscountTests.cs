using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Categories;

/// <summary>
/// The category flag "Kein Kundenrabatt" (feature 015, FR-027a, FR-049, research R11): default <c>false</c>, create, update, read and the
/// history field <c>noCustomerDiscount</c>; Admins only.
/// </summary>
public sealed class CategoryNoCustomerDiscountTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly CategoryApi _api;

    public CategoryNoCustomerDiscountTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new CategoryApi(factory);
    }

    private static JsonElement FlagChange(JsonElement history, string field = "noCustomerDiscount")
    {
        var change = history.EnumerateArray()
            .SelectMany(entry => entry.GetProperty("changes").EnumerateArray())
            .FirstOrDefault(c => c.GetProperty("field").GetString() == field);
        Assert.True(change.ValueKind != JsonValueKind.Undefined, $"no history change for {field}");
        return change;
    }

    [Fact]
    public async Task Create_WithoutFlag_IsFalse()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);

        var response = await admin.PostAsJsonAsync(CategoryApi.Url, new { name = CategoryApi.UniqueName(), proceedsAccountId = account.Id });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await CategoryApi.ReadJson(response);
        Assert.False(json.GetProperty("noCustomerDiscount").GetBoolean());
    }

    [Fact]
    public async Task Create_WithFlag_IsReturned_ReadBack_AndRecordedInHistory()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        var name = CategoryApi.UniqueName();

        var response = await admin.PostAsJsonAsync(CategoryApi.Url, new { name, proceedsAccountId = account.Id, noCustomerDiscount = true });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await CategoryApi.ReadJson(response);
        var id = created.GetProperty("id").GetGuid();
        Assert.True(created.GetProperty("noCustomerDiscount").GetBoolean());

        var details = await CategoryApi.ReadJson(await admin.GetAsync($"{CategoryApi.Url}/{id}"));
        Assert.True(details.GetProperty("noCustomerDiscount").GetBoolean());
        var listed = await CategoryApi.ListItem(admin, id);
        Assert.True(listed.GetProperty("noCustomerDiscount").GetBoolean());

        var history = await _api.History(admin, id);
        var change = FlagChange(history);
        Assert.Equal(JsonValueKind.Null, change.GetProperty("old").ValueKind);
        Assert.True(change.GetProperty("new").GetBoolean());
    }

    [Fact]
    public async Task Update_ChangesFlag_AndRecordsOldAndNewValue()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        var category = await _api.CreateCategory(admin, account.Id);
        var name = category.Name;

        var on = await admin.SendAsync(CategoryApi.Request(
            HttpMethod.Put,
            $"{CategoryApi.Url}/{category.Id}",
            category.ETag,
            JsonSerializer.Serialize(new { name, proceedsAccountId = account.Id, noCustomerDiscount = true })));

        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.True((await CategoryApi.ReadJson(on)).GetProperty("noCustomerDiscount").GetBoolean());
        var history = await _api.History(admin, category.Id);
        var change = FlagChange(history);
        Assert.False(change.GetProperty("old").GetBoolean());
        Assert.True(change.GetProperty("new").GetBoolean());
    }

    [Fact]
    public async Task Update_WithSameFlagAndValues_WritesNoHistory()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        var category = await _api.CreateCategory(admin, account.Id);
        var set = await admin.SendAsync(CategoryApi.Request(
            HttpMethod.Put,
            $"{CategoryApi.Url}/{category.Id}",
            category.ETag,
            JsonSerializer.Serialize(new { name = category.Name, proceedsAccountId = account.Id, noCustomerDiscount = true })));
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        var historyBefore = await _api.HistoryCount(category.Id);

        var again = await admin.SendAsync(CategoryApi.Request(
            HttpMethod.Put,
            $"{CategoryApi.Url}/{category.Id}",
            set.Headers.ETag!.Tag,
            JsonSerializer.Serialize(new { name = category.Name, proceedsAccountId = account.Id, noCustomerDiscount = true })));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(historyBefore, await _api.HistoryCount(category.Id));
    }

    [Fact]
    public async Task Create_ByUser_Returns403_AndSavesNothing()
    {
        using var user = _factory.CreateClientAs(Caller.User);
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        var name = CategoryApi.UniqueName();

        var response = await user.PostAsJsonAsync(CategoryApi.Url, new { name, proceedsAccountId = account.Id, noCustomerDiscount = true });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(name, await (await admin.GetAsync(CategoryApi.Url)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Update_ByUser_Returns403_AndTheFlagStaysUnchanged()
    {
        using var admin = _api.Admin();
        var account = await _api.CreateAccount(admin);
        var category = await _api.CreateCategory(admin, account.Id);
        using var user = _factory.CreateClientAs(Caller.User);

        var response = await user.SendAsync(CategoryApi.Request(
            HttpMethod.Put,
            $"{CategoryApi.Url}/{category.Id}",
            category.ETag,
            JsonSerializer.Serialize(new { name = category.Name, proceedsAccountId = account.Id, noCustomerDiscount = true })));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var json = await CategoryApi.ListItem(admin, category.Id);
        Assert.False(json.GetProperty("noCustomerDiscount").GetBoolean());
    }
}
