using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// Creating an article in parallel with a change of the vendor or the category it references (research R3, R5): the update locks
/// decide, the loser gets 409, never an article that references an inactive, deleted or non-leaf target created after the change.
/// Each scenario runs 20 times.
/// </summary>
public sealed class ArticleReferenceRaceTests : IClassFixture<KilianFactory>
{
    private const int Repetitions = 20;

    private readonly ArticleApi _api;
    private readonly CategoryApi _categories;

    public ArticleReferenceRaceTests(KilianFactory factory)
    {
        _api = new ArticleApi(factory);
        _categories = new CategoryApi(factory);
    }

    [Fact]
    public async Task CreateArticle_ParallelWithDeactivatingItsVendor_NeverCreatesAnArticleForAVendorThatWasInactive_20Times()
    {
        using var client = _api.Admin();

        for (var i = 0; i < Repetitions; i++)
        {
            var seed = await _api.SeedMasterData(client);

            var responses = await CategoryApi.Parallel(
                () => client.PostAsJsonAsync(Url, Body(seed)),
                () => client.SendAsync(Request(HttpMethod.Put, $"/api/vendors/{seed.VendorId}/active", seed.VendorETag, "{\"isActive\":false}")));

            var (create, deactivate) = (responses[0], responses[1]);
            Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
            var stored = await _api.ArticleCount(seed.VendorId);
            if (create.StatusCode == HttpStatusCode.Created)
            {
                // Committed while the vendor was still active; the deactivation followed and leaves the article alone.
                Assert.Equal(1, stored);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
                Assert.Equal(["inactive"], Errors(await ReadJson(create), "vendorId"));
                Assert.Equal(0, stored);
                Assert.Equal(0, await _api.HistoryCountOfVendor(seed.VendorId));
            }
        }
    }

    [Fact]
    public async Task CreateArticle_ParallelWithDeactivatingItsCategory_NeverCreatesAnArticleForACategoryThatWasInactive_20Times()
    {
        using var client = _api.Admin();

        for (var i = 0; i < Repetitions; i++)
        {
            var seed = await _api.SeedMasterData(client);

            var responses = await CategoryApi.Parallel(
                () => client.PostAsJsonAsync(Url, Body(seed)),
                () => client.SendAsync(Request(HttpMethod.Put, $"{CategoryApi.Url}/{seed.CategoryId}/active", seed.CategoryETag, "{\"isActive\":false}")));

            var (create, deactivate) = (responses[0], responses[1]);
            Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
            var stored = await _api.ArticleCount(seed.VendorId);
            if (create.StatusCode == HttpStatusCode.Created)
            {
                Assert.Equal(1, stored);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
                Assert.Equal(["inactive"], Errors(await ReadJson(create), "categoryId"));
                Assert.Equal(0, stored);
            }
        }
    }

    [Fact]
    public async Task CreateArticle_ParallelWithAddingASubcategoryBeneathItsCategory_NeverLeavesAnArticleThatWasRefusedAsNotLeaf_20Times()
    {
        using var client = _api.Admin();

        for (var i = 0; i < Repetitions; i++)
        {
            // A top-level category without subcategories is a leaf too.
            var seed = await _api.SeedMasterData(client);
            var leaf = await _categories.CreateCategory(client, seed.AccountId);
            var body = Body(seed, overrides: new JsonObject { ["categoryId"] = leaf.Id.ToString() });
            var subName = CategoryApi.UniqueName();

            var responses = await CategoryApi.Parallel(
                () => client.PostAsJsonAsync(Url, body),
                () => CategoryApi.Post(client, subName, seed.AccountId, leaf.Id));

            var (create, subcategory) = (responses[0], responses[1]);
            var stored = await _api.ArticleCount(seed.VendorId);
            if (create.StatusCode == HttpStatusCode.Created)
            {
                Assert.Equal(1, stored);
                // The article committed first: the subcategory is refused with hasArticles (US6).
                Assert.Equal(HttpStatusCode.Conflict, subcategory.StatusCode);
                var problem = await ReadJson(subcategory);
                Assert.Equal("hasArticles", problem.GetProperty("code").GetString());
                Assert.Equal(1, problem.GetProperty("count").GetInt32());
            }
            else
            {
                // The subcategory committed first.
                Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
                Assert.Equal(["notLeaf"], Errors(await ReadJson(create), "categoryId"));
                Assert.Equal(HttpStatusCode.Created, subcategory.StatusCode);
                Assert.Equal(0, stored);
            }
        }
    }

    [Fact]
    public async Task CreateArticle_ParallelWithDeletingItsVendor_NeverLeavesAnArticleWithoutAVendor_20Times()
    {
        using var client = _api.Admin();

        for (var i = 0; i < Repetitions; i++)
        {
            var seed = await _api.SeedMasterData(client);

            var responses = await CategoryApi.Parallel(
                () => client.PostAsJsonAsync(Url, Body(seed)),
                () => client.SendAsync(Request(HttpMethod.Delete, $"/api/vendors/{seed.VendorId}", seed.VendorETag)));

            var (create, delete) = (responses[0], responses[1]);
            if (create.StatusCode == HttpStatusCode.Created)
            {
                // The article committed first: the vendor is refused with hasArticles (US6) and stays.
                Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
                var problem = await ReadJson(delete);
                Assert.Equal("hasArticles", problem.GetProperty("code").GetString());
                Assert.Equal(1, problem.GetProperty("count").GetInt32());
                Assert.Equal(1, await _api.ArticleCount(seed.VendorId));
            }
            else
            {
                Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
                Assert.Equal(["notFound"], Errors(await ReadJson(create), "vendorId"));
                Assert.Equal(0, await _api.ArticleCount(seed.VendorId));
            }

            Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM Articles a WHERE NOT EXISTS (SELECT 1 FROM Vendors v WHERE v.Id = a.VendorId)"));
        }
    }
}
