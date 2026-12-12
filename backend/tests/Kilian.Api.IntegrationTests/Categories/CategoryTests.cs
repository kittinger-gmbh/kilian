using System.Net;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Categories.CategoryApi;

namespace Kilian.Api.IntegrationTests.Categories;

/// <summary>Category list, create, get, update and delete (US3; data-model.md, research R4, R5, R6, R9).</summary>
public sealed class CategoryTests : IClassFixture<KilianFactory>
{
    private readonly CategoryApi _api;
    private readonly ArticleApi _articles;

    public CategoryTests(KilianFactory factory)
    {
        _api = new CategoryApi(factory);
        _articles = new ArticleApi(factory);
    }

    // ---- POST ----

    [Fact]
    public async Task Create_TopLevel_Returns201WithLocationETagAndTheView()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var name = UniqueName();

        var response = await Post(client, $"  {name}  ", account.Id);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        var id = json.GetProperty("id").GetGuid();
        Assert.Equal($"/api/categories/{id}", response.Headers.Location!.OriginalString);
        Assert.False(string.IsNullOrEmpty(response.Headers.ETag!.Tag));
        Assert.Equal(response.Headers.ETag.Tag, json.GetProperty("etag").GetString());
        Assert.Equal(name, json.GetProperty("name").GetString());
        Assert.Equal(name, json.GetProperty("displayName").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("parentId").ValueKind);
        Assert.Equal(account.Id, json.GetProperty("proceedsAccount").GetProperty("id").GetGuid());
        Assert.True(json.GetProperty("isActive").GetBoolean());
        Assert.True(json.GetProperty("isLeaf").GetBoolean());
        Assert.Equal(0, json.GetProperty("subcategoryCount").GetInt32());
        Assert.Equal(1, await _api.HistoryCount(id));
    }

    [Fact]
    public async Task Create_Subcategory_Returns201_WithDisplayNameAndParent_AndTheParentIsNoLongerALeaf()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id, name: UniqueName("Weihnachten"));

        var response = await Post(client, "Kerzen", account.Id, parent.Id);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal($"{parent.Name} | Kerzen", json.GetProperty("displayName").GetString());
        Assert.Equal(parent.Id, json.GetProperty("parentId").GetGuid());
        Assert.True(json.GetProperty("isLeaf").GetBoolean());
        var parentItem = await ListItem(client, parent.Id);
        Assert.False(parentItem.GetProperty("isLeaf").GetBoolean());
        Assert.Equal(1, parentItem.GetProperty("subcategoryCount").GetInt32());
    }

    [Fact]
    public async Task Create_WithInvalidBody_Returns400WithCodes_AndWritesNothing()
    {
        using var client = _api.Admin();

        var response = await client.PostAsync(Url, Json("{\"name\":\"\"}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal(["required"], Errors(problem, "name"));
        Assert.Equal(["required"], Errors(problem, "proceedsAccountId"));
    }

    [Fact]
    public async Task Create_WithUnknownParent_Is409ParentIdNotFound()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);

        var response = await Post(client, UniqueName(), account.Id, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["notFound"], Errors(await ReadJson(response), "parentId"));
    }

    [Fact]
    public async Task Create_WithInactiveParent_Is409ParentIdInactive()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id);
        await _api.Execute("UPDATE Categories SET IsActive = 0 WHERE Id = @id", ("@id", parent.Id));

        var response = await Post(client, UniqueName(), account.Id, parent.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], Errors(await ReadJson(response), "parentId"));
    }

    [Fact]
    public async Task Create_BeneathASubcategory_Is409ParentIdNotTopLevel()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id);
        var sub = await _api.CreateCategory(client, account.Id, parent.Id);

        var response = await Post(client, UniqueName(), account.Id, sub.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["notTopLevel"], Errors(await ReadJson(response), "parentId"));
    }

    [Fact]
    public async Task Create_WithUnknownAccount_Is409ProceedsAccountIdNotFound()
    {
        using var client = _api.Admin();

        var response = await Post(client, UniqueName(), Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["notFound"], Errors(await ReadJson(response), "proceedsAccountId"));
    }

    [Fact]
    public async Task Create_WithInactiveAccount_Is409ProceedsAccountIdInactive_AndWritesNothing()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client, active: false);
        var name = UniqueName();

        var response = await Post(client, name, account.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], Errors(await ReadJson(response), "proceedsAccountId"));
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM Categories WHERE Name = @n", ("@n", name)));
    }

    [Fact]
    public async Task Create_DuplicateTopLevelName_IgnoringCapitalisation_Is409()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var existing = await _api.CreateCategory(client, account.Id);

        var response = await Post(client, existing.Name.ToUpperInvariant(), account.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task Create_DuplicateSiblingName_Is409_ButTheSameNameUnderAnotherParentIsAllowed()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var first = await _api.CreateCategory(client, account.Id);
        var second = await _api.CreateCategory(client, account.Id);
        await _api.CreateCategory(client, account.Id, first.Id, "Kerzen");

        var duplicate = await Post(client, "KERZEN", account.Id, first.Id);
        var other = await Post(client, "Kerzen", account.Id, second.Id);

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(duplicate), "name"));
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
    }

    [Fact]
    public async Task Create_ASubcategoryNamedLikeATopLevelCategory_IsAllowed()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var top = await _api.CreateCategory(client, account.Id);
        var parent = await _api.CreateCategory(client, account.Id);

        var response = await Post(client, top.Name, account.Id, parent.Id);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithoutJsonContentType_Is415()
    {
        using var client = _api.Admin();

        var response = await client.PostAsync(Url, new StringContent("{}", System.Text.Encoding.UTF8, "text/plain"));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    // ---- GET ----

    [Fact]
    public async Task List_IsInTreeOrder_WithDisplayNameParentAccountLeafCountAndETag()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var prefix = UniqueName("Baum");
        var b = await _api.CreateCategory(client, account.Id, name: $"{prefix} B");
        var a = await _api.CreateCategory(client, account.Id, name: $"{prefix} A");
        var bZ = await _api.CreateCategory(client, account.Id, b.Id, "Zeta");
        var bA = await _api.CreateCategory(client, account.Id, b.Id, "Alpha");
        var aK = await _api.CreateCategory(client, account.Id, a.Id, "Kerzen");

        var all = (await ReadJson(await client.GetAsync(Url))).EnumerateArray().ToArray();

        var ids = new[] { a.Id, aK.Id, b.Id, bA.Id, bZ.Id };
        var ours = all.Where(e => ids.Contains(e.GetProperty("id").GetGuid())).ToArray();
        Assert.Equal(ids, ours.Select(e => e.GetProperty("id").GetGuid()).ToArray());
        var bItem = ours[2];
        Assert.Equal($"{prefix} B", bItem.GetProperty("displayName").GetString());
        Assert.Equal(2, bItem.GetProperty("subcategoryCount").GetInt32());
        Assert.False(bItem.GetProperty("isLeaf").GetBoolean());
        Assert.Equal(account.Id, bItem.GetProperty("proceedsAccount").GetProperty("id").GetGuid());
        Assert.True(bItem.GetProperty("proceedsAccount").GetProperty("isActive").GetBoolean());
        Assert.False(string.IsNullOrEmpty(bItem.GetProperty("etag").GetString()));
        var sub = ours[3];
        Assert.Equal($"{prefix} B | Alpha", sub.GetProperty("displayName").GetString());
        Assert.Equal(b.Id, sub.GetProperty("parentId").GetGuid());
        Assert.True(sub.GetProperty("isLeaf").GetBoolean());
        Assert.Equal(0, sub.GetProperty("subcategoryCount").GetInt32());
        // The whole list is in tree order: every subcategory follows its parent (or a sibling of it).
        var order = all.Select(e => e.GetProperty("id").GetGuid()).ToList();
        Assert.True(order.IndexOf(a.Id) < order.IndexOf(aK.Id) && order.IndexOf(aK.Id) < order.IndexOf(b.Id));
    }

    [Fact]
    public async Task List_IncludesDeactivatedCategories()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);
        await _api.Execute("UPDATE Categories SET IsActive = 0 WHERE Id = @id", ("@id", category.Id));

        var item = await ListItem(client, category.Id);

        Assert.False(item.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task Get_ReturnsTheCategoryWithETagHeader_AndUnknownIdIs404()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id, name: UniqueName("Weihnachten"));
        var sub = await _api.CreateCategory(client, account.Id, parent.Id, "Kerzen");

        var response = await client.GetAsync($"{Url}/{sub.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal($"{parent.Name} | Kerzen", json.GetProperty("displayName").GetString());
        Assert.Equal(await ListETag(client, sub.Id), response.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{Guid.NewGuid()}")).StatusCode);
    }

    // ---- PUT ----

    [Fact]
    public async Task Update_ChangesNameAndAccount_AndWritesOneChangedEntry()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var other = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);
        var newName = UniqueName("Neu");

        var response = await Put(client, category.Id, newName, other.Id, category.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal(newName, json.GetProperty("name").GetString());
        Assert.Equal(other.Id, json.GetProperty("proceedsAccount").GetProperty("id").GetGuid());
        Assert.NotEqual(category.ETag, response.Headers.ETag!.Tag);
        Assert.Equal(response.Headers.ETag.Tag, json.GetProperty("etag").GetString());
        var history = await _api.History(client, category.Id);
        Assert.Equal(["Changed", "Created"], Events(history));
        var changes = history.EnumerateArray().First().GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("field").GetString()!).ToArray();
        Assert.Equal(["name", "proceedsAccount"], changes);
    }

    [Fact]
    public async Task Update_KeepingAnUnchangedInactiveAccount_IsAllowed()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);
        await DeactivateAccount(client, account);
        var etag = await ListETag(client, category.Id);

        var response = await Put(client, category.Id, UniqueName("Neu"), account.Id, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Update_ChangingToAnInactiveAccount_Is409_AndWritesNothing()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var inactive = await _api.CreateAccount(client, active: false);
        var category = await _api.CreateCategory(client, account.Id);

        var response = await Put(client, category.Id, UniqueName("Neu"), inactive.Id, category.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["inactive"], Errors(await ReadJson(response), "proceedsAccountId"));
        Assert.Equal(1, await _api.HistoryCount(category.Id));
        Assert.Equal(category.ETag, await ListETag(client, category.Id));
    }

    [Fact]
    public async Task Update_ChangingToAnUnknownAccount_Is409NotFound()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);

        var response = await Put(client, category.Id, category.Name, Guid.NewGuid(), category.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["notFound"], Errors(await ReadJson(response), "proceedsAccountId"));
    }

    [Fact]
    public async Task Update_DuplicateSiblingName_Is409()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var first = await _api.CreateCategory(client, account.Id);
        var second = await _api.CreateCategory(client, account.Id);

        var response = await Put(client, second.Id, first.Name.ToUpperInvariant(), account.Id, second.ETag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
        Assert.Equal(1, await _api.HistoryCount(second.Id));
    }

    [Theory]
    [InlineData("\"parentId\":\"00000000-0000-0000-0000-000000000002\"")]
    [InlineData("\"parentId\":null")]
    public async Task Update_WithParentIdInTheBody_Is400NotChangeable(string extra)
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);

        var response = await client.SendAsync(Request(HttpMethod.Put, $"{Url}/{category.Id}", category.ETag,
            $"{{\"name\":\"X\",\"proceedsAccountId\":\"{account.Id}\",{extra}}}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notChangeable"], Errors(await ReadJson(response), "parentId"));
        Assert.Equal(1, await _api.HistoryCount(category.Id));
    }

    [Fact]
    public async Task Update_WithoutChanges_WritesNothing_AndKeepsTheETag()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);

        var response = await Put(client, category.Id, category.Name, account.Id, category.ETag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(category.ETag, response.Headers.ETag!.Tag);
        Assert.Equal(1, await _api.HistoryCount(category.Id));
    }

    [Fact]
    public async Task Update_RenamingAParent_ChangesTheSubcategoriesDisplayName_WithoutHistoryEntriesForThem()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id);
        var sub = await _api.CreateCategory(client, account.Id, parent.Id, "Kerzen");
        var newName = UniqueName("Advent");
        var etag = await ListETag(client, parent.Id);

        var response = await Put(client, parent.Id, newName, account.Id, etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal($"{newName} | Kerzen", (await ListItem(client, sub.Id)).GetProperty("displayName").GetString());
        Assert.Equal(1, await _api.HistoryCount(sub.Id));
        Assert.Equal(2, await _api.HistoryCount(parent.Id));
    }

    [Fact]
    public async Task Update_UnknownId_Is404_MissingIfMatchIs428_StaleIfMatchIs412()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await Put(client, Guid.NewGuid(), "X", account.Id, category.ETag)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Put(client, category.Id, "X", account.Id, null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(client, category.Id, "X", account.Id, "\"AAAAAAAAAAA=\"")).StatusCode);
        Assert.Equal(1, await _api.HistoryCount(category.Id));
    }

    // ---- DELETE ----

    [Fact]
    public async Task Delete_Leaf_Returns204_RemovesTheRow_AndWritesADeletedEntry()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);

        var response = await Delete(client, category.Id, category.ETag);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await _api.CategoryCount(category.Id));
        var history = await _api.History(client, category.Id);
        Assert.Equal(["Deleted", "Created"], Events(history));
        Assert.All(history.EnumerateArray().First().GetProperty("changes").EnumerateArray(), c => Assert.Equal(JsonValueKind.Null, c.GetProperty("new").ValueKind));
    }

    [Fact]
    public async Task Delete_ParentWithSubcategories_Is409InUseWithCount()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id);
        await _api.CreateCategory(client, account.Id, parent.Id);
        await _api.CreateCategory(client, account.Id, parent.Id);
        var etag = await ListETag(client, parent.Id);

        var response = await Delete(client, parent.Id, etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("inUse", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await _api.CategoryCount(parent.Id));
        Assert.Equal(1, await _api.HistoryCount(parent.Id));
    }

    [Fact]
    public async Task Delete_TheLastSubcategory_MakesTheParentALeafAgain()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id);
        var sub = await _api.CreateCategory(client, account.Id, parent.Id);

        var response = await Delete(client, sub.Id, await ListETag(client, sub.Id));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var item = await ListItem(client, parent.Id);
        Assert.True(item.GetProperty("isLeaf").GetBoolean());
        Assert.Equal(0, item.GetProperty("subcategoryCount").GetInt32());
    }

    [Fact]
    public async Task DeleteAccount_UsedByACategory_Is409InUse()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        await _api.CreateCategory(client, account.Id);
        var etag = (await client.GetAsync($"{AccountsUrl}/{account.Id}")).Headers.ETag!.Tag;

        var refusal = await client.SendAsync(Request(HttpMethod.Delete, $"{AccountsUrl}/{account.Id}", etag));

        Assert.Equal(HttpStatusCode.Conflict, refusal.StatusCode);
        var problem = await ReadJson(refusal);
        Assert.Equal("inUse", problem.GetProperty("code").GetString());
        Assert.Equal(1, problem.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Delete_UnknownId_Is404_MissingIfMatchIs428_StaleIfMatchIs412()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var category = await _api.CreateCategory(client, account.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await Delete(client, Guid.NewGuid(), category.ETag)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await Delete(client, category.Id, null)).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Delete(client, category.Id, "\"AAAAAAAAAAA=\"")).StatusCode);
        Assert.Equal(1, await _api.CategoryCount(category.Id));
    }

    // ---- History ----

    [Fact]
    public async Task History_HasOneEntryPerAction_NoneForRefusals_AndSurvivesDeletion()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var other = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id);
        var category = await _api.CreateCategory(client, account.Id, parent.Id, "Kerzen");
        var refused = await Put(client, category.Id, "X", Guid.NewGuid(), category.ETag);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var changed = await Put(client, category.Id, "Kugeln", other.Id, category.ETag);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Delete(client, category.Id, changed.Headers.ETag!.Tag)).StatusCode);

        var history = await _api.History(client, category.Id);

        Assert.Equal(["Deleted", "Changed", "Created"], Events(history));
        var created = history.EnumerateArray().Last().GetProperty("changes").EnumerateArray().ToArray();
        Assert.Equal(["name", "parent", "proceedsAccount", "noCustomerDiscount", "isActive"], created.Select(c => c.GetProperty("field").GetString()!).ToArray());
        Assert.Equal(parent.Name, created[1].GetProperty("new").GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{Guid.NewGuid()}/history")).StatusCode);
    }

    // ---- Articles (US6; research R9): a category with articles of any status is refused with hasArticles ----

    private static async Task<string> DeactivateArticle(HttpClient client, Guid id, string etag)
    {
        var response = await client.SendAsync(ArticleApi.Request(HttpMethod.Put, $"{ArticleApi.Url}/{id}/active", etag, "{\"isActive\":false}"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.Tag;
    }

    [Fact]
    public async Task Delete_LeafWithArticles_Is409HasArticlesWithTheCount_AndNothingChanges()
    {
        using var client = _api.Admin();
        var seed = await _articles.SeedMasterData(client);
        await _articles.CreateArticle(client, seed);
        var inactive = await _articles.CreateArticle(client, seed);
        await DeactivateArticle(client, inactive.Id, inactive.ETag);
        var history = await _api.HistoryCount(seed.CategoryId);

        var response = await Delete(client, seed.CategoryId, await ListETag(client, seed.CategoryId));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("hasArticles", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("count").GetInt32());
        Assert.Equal(1, await _api.CategoryCount(seed.CategoryId));
        Assert.Equal(history, await _api.HistoryCount(seed.CategoryId));
    }

    [Fact]
    public async Task Delete_LeafWhoseArticlesAreAllDeleted_Succeeds()
    {
        using var client = _api.Admin();
        var seed = await _articles.SeedMasterData(client);
        var article = await _articles.CreateArticle(client, seed);
        Assert.Equal(HttpStatusCode.Conflict, (await Delete(client, seed.CategoryId, await ListETag(client, seed.CategoryId))).StatusCode);

        var removed = await client.SendAsync(ArticleApi.Request(HttpMethod.Delete, $"{ArticleApi.Url}/{article.Id}", article.ETag));
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        var response = await Delete(client, seed.CategoryId, await ListETag(client, seed.CategoryId));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await _api.CategoryCount(seed.CategoryId));
    }

    [Fact]
    public async Task Create_SubcategoryBeneathATopLevelLeafWithArticles_Is409HasArticlesWithTheCount_AndWritesNothing()
    {
        using var client = _api.Admin();
        var seed = await _articles.SeedMasterData(client);
        var leaf = await _api.CreateCategory(client, seed.AccountId);
        var leafSeed = seed with { CategoryId = leaf.Id };
        await _articles.CreateArticle(client, leafSeed);
        await _articles.CreateArticle(client, leafSeed);
        var history = await _api.HistoryCount(leaf.Id);

        var response = await Post(client, UniqueName(), seed.AccountId, leaf.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("hasArticles", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("count").GetInt32());
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM Categories WHERE ParentId = @id", ("@id", leaf.Id)));
        Assert.Equal(history, await _api.HistoryCount(leaf.Id));
    }

    [Fact]
    public async Task Create_SubcategoryBeneathALeafWhoseArticlesAreAllDeleted_Succeeds()
    {
        using var client = _api.Admin();
        var seed = await _articles.SeedMasterData(client);
        var leaf = await _api.CreateCategory(client, seed.AccountId);
        var article = await _articles.CreateArticle(client, seed with { CategoryId = leaf.Id });
        Assert.Equal(HttpStatusCode.Conflict, (await Post(client, UniqueName(), seed.AccountId, leaf.Id)).StatusCode);

        var removed = await client.SendAsync(ArticleApi.Request(HttpMethod.Delete, $"{ArticleApi.Url}/{article.Id}", article.ETag));
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        var response = await Post(client, UniqueName(), seed.AccountId, leaf.Id);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
