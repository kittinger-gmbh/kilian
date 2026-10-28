using System.Net;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Categories.CategoryApi;

namespace Kilian.Api.IntegrationTests.Categories;

/// <summary>
/// Every category's ETag changes whenever anything in its family (top-level category and its subcategories) changes,
/// and only then (research R6).
/// </summary>
public sealed class CategoryFamilyETagTests : IClassFixture<KilianFactory>
{
    private readonly CategoryApi _api;

    public CategoryFamilyETagTests(KilianFactory factory) => _api = new CategoryApi(factory);

    private sealed record Family(Guid AccountId, Cat Parent, Cat First, Cat Second, Cat Outsider);

    private async Task<Family> SeedFamily(HttpClient client)
    {
        var account = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id);
        var first = await _api.CreateCategory(client, account.Id, parent.Id);
        var second = await _api.CreateCategory(client, account.Id, parent.Id);
        var outsider = await _api.CreateCategory(client, account.Id);
        await _api.CreateCategory(client, account.Id, outsider.Id);
        return new Family(account.Id, parent, first, second, outsider);
    }

    private static async Task<Dictionary<Guid, string>> ETags(HttpClient client, params Guid[] ids)
    {
        var list = await ReadJson(await client.GetAsync(Url));
        return list.EnumerateArray()
            .Where(e => ids.Contains(e.GetProperty("id").GetGuid()))
            .ToDictionary(e => e.GetProperty("id").GetGuid(), e => e.GetProperty("etag").GetString()!);
    }

    [Fact]
    public async Task AddingASubcategory_ChangesTheETagOfTheParentAndEverySibling_ButNotOfAnotherFamily()
    {
        using var client = _api.Admin();
        var f = await SeedFamily(client);
        var ids = new[] { f.Parent.Id, f.First.Id, f.Second.Id, f.Outsider.Id };
        var before = await ETags(client, ids);

        await _api.CreateCategory(client, f.AccountId, f.Parent.Id);

        var after = await ETags(client, ids);
        Assert.NotEqual(before[f.Parent.Id], after[f.Parent.Id]);
        Assert.NotEqual(before[f.First.Id], after[f.First.Id]);
        Assert.NotEqual(before[f.Second.Id], after[f.Second.Id]);
        Assert.Equal(before[f.Outsider.Id], after[f.Outsider.Id]);
    }

    [Fact]
    public async Task RenamingASubcategory_ChangesTheETagOfTheParentAndEverySibling_ButNotOfAnotherFamily()
    {
        using var client = _api.Admin();
        var f = await SeedFamily(client);
        var ids = new[] { f.Parent.Id, f.First.Id, f.Second.Id, f.Outsider.Id };
        var before = await ETags(client, ids);

        var response = await Put(client, f.First.Id, UniqueName("Neu"), f.AccountId, before[f.First.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = await ETags(client, ids);
        Assert.Equal(after[f.First.Id], response.Headers.ETag!.Tag);
        Assert.NotEqual(before[f.First.Id], after[f.First.Id]);
        Assert.NotEqual(before[f.Parent.Id], after[f.Parent.Id]);
        Assert.NotEqual(before[f.Second.Id], after[f.Second.Id]);
        Assert.Equal(before[f.Outsider.Id], after[f.Outsider.Id]);
    }

    [Fact]
    public async Task RenamingAParent_ChangesTheETagOfEverySubcategory()
    {
        using var client = _api.Admin();
        var f = await SeedFamily(client);
        var ids = new[] { f.Parent.Id, f.First.Id, f.Second.Id, f.Outsider.Id };
        var before = await ETags(client, ids);

        var response = await Put(client, f.Parent.Id, UniqueName("Neu"), f.AccountId, before[f.Parent.Id]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = await ETags(client, ids);
        Assert.NotEqual(before[f.Parent.Id], after[f.Parent.Id]);
        Assert.NotEqual(before[f.First.Id], after[f.First.Id]);
        Assert.NotEqual(before[f.Second.Id], after[f.Second.Id]);
        Assert.Equal(before[f.Outsider.Id], after[f.Outsider.Id]);
    }

    [Fact]
    public async Task DeletingASubcategory_ChangesTheETagOfTheParentAndEverySibling_ButNotOfAnotherFamily()
    {
        using var client = _api.Admin();
        var f = await SeedFamily(client);
        var ids = new[] { f.Parent.Id, f.First.Id, f.Second.Id, f.Outsider.Id };
        var before = await ETags(client, ids);

        var response = await Delete(client, f.First.Id, before[f.First.Id]);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var after = await ETags(client, ids);
        Assert.NotEqual(before[f.Parent.Id], after[f.Parent.Id]);
        Assert.NotEqual(before[f.Second.Id], after[f.Second.Id]);
        Assert.Equal(before[f.Outsider.Id], after[f.Outsider.Id]);
    }

    [Fact]
    public async Task ARefusedOrUnchangedWrite_LeavesEveryETagInTheFamilyUnchanged()
    {
        using var client = _api.Admin();
        var f = await SeedFamily(client);
        var ids = new[] { f.Parent.Id, f.First.Id, f.Second.Id };
        var before = await ETags(client, ids);

        var unchanged = await Put(client, f.First.Id, f.First.Name, f.AccountId, before[f.First.Id]);
        var refused = await Delete(client, f.Parent.Id, before[f.Parent.Id]);

        Assert.Equal(HttpStatusCode.OK, unchanged.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(before, await ETags(client, ids));
    }

    [Fact]
    public async Task AStaleFamilyETag_Is412_AndNothingChanges()
    {
        using var client = _api.Admin();
        var f = await SeedFamily(client);
        var staleFirst = (await ETags(client, f.First.Id))[f.First.Id];
        // A write to a sibling makes the ETag of "first" stale.
        var secondTag = (await ETags(client, f.Second.Id))[f.Second.Id];
        Assert.Equal(HttpStatusCode.OK, (await Put(client, f.Second.Id, UniqueName("Neu"), f.AccountId, secondTag)).StatusCode);
        var name = UniqueName("Neu");

        var update = await Put(client, f.First.Id, name, f.AccountId, staleFirst);
        var delete = await Delete(client, f.First.Id, staleFirst);

        Assert.Equal(HttpStatusCode.PreconditionFailed, update.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, delete.StatusCode);
        Assert.Equal(1, await _api.CategoryCount(f.First.Id));
        Assert.Equal(f.First.Name, await _api.Scalar<string>("SELECT Name FROM Categories WHERE Id = @id", ("@id", f.First.Id)));
        Assert.Equal(1, await _api.HistoryCount(f.First.Id));
    }
}
