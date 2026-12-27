using System.Net;
using Kilian.Api.Categories;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Categories.CategoryApi;

namespace Kilian.Api.IntegrationTests.Categories;

/// <summary>
/// Two parallel requests that must not break a rule between rows (research R5): the update locks (account, then parent)
/// and the unique index decide, the loser gets 409, never 500. Each scenario runs 20 times.
/// </summary>
public sealed class CategoryRaceTests : IClassFixture<KilianFactory>
{
    private const int Repetitions = 20;

    private readonly CategoryApi _api;

    public CategoryRaceTests(KilianFactory factory) => _api = new CategoryApi(factory);

    [Fact]
    public async Task CreateSubcategory_ParallelWithDeletingItsParent_NeverLeavesASubcategoryWithoutAParent_20Times()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);

        for (var i = 0; i < Repetitions; i++)
        {
            var parent = await _api.CreateCategory(client, account.Id);
            var name = UniqueName();

            var responses = await Parallel(
                () => Post(client, name, account.Id, parent.Id),
                () => Delete(client, parent.Id, parent.ETag));

            var (create, delete) = (responses[0], responses[1]);
            if (create.StatusCode == HttpStatusCode.Created)
            {
                // The delete either lost on the subcategory count (409 inUse) or on the ETag the create bumped (412).
                Assert.Contains(delete.StatusCode, new[] { HttpStatusCode.Conflict, HttpStatusCode.PreconditionFailed });
                Assert.Equal(1, await _api.CategoryCount(parent.Id));
            }
            else
            {
                Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
                Assert.Equal(["notFound"], Errors(await ReadJson(create), "parentId"));
                Assert.Equal(0, await _api.CategoryCount(parent.Id));
            }

            Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM Categories c WHERE c.ParentId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM Categories p WHERE p.Id = c.ParentId)"));
        }
    }

    [Fact]
    public async Task CreateCategory_ParallelWithDeletingItsAccount_Yields201Then409InUse_Or204Then409NotFound_20Times()
    {
        using var client = _api.Admin();

        for (var i = 0; i < Repetitions; i++)
        {
            var account = await _api.CreateAccount(client);
            var name = UniqueName();

            var responses = await Parallel(
                () => Post(client, name, account.Id),
                () => client.SendAsync(Request(HttpMethod.Delete, $"{AccountsUrl}/{account.Id}", account.ETag)));

            var (create, delete) = (responses[0], responses[1]);
            if (create.StatusCode == HttpStatusCode.Created)
            {
                Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
                Assert.Equal("inUse", (await ReadJson(delete)).GetProperty("code").GetString());
                Assert.Equal(1, await _api.Scalar<int>("SELECT COUNT(*) FROM ProceedsAccounts WHERE Id = @id", ("@id", account.Id)));
            }
            else
            {
                Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
                Assert.Equal(["notFound"], Errors(await ReadJson(create), "proceedsAccountId"));
            }

            Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM Categories c WHERE c.Id <> @builtIn AND NOT EXISTS (SELECT 1 FROM ProceedsAccounts a WHERE a.Id = c.ProceedsAccountId)", ("@builtIn", Category.CommissionId)));
        }
    }

    [Fact]
    public async Task CreateCategory_ParallelWithDeactivatingItsAccount_NeverCreatesACategoryWithAnAccountThatWasInactive_20Times()
    {
        using var client = _api.Admin();

        for (var i = 0; i < Repetitions; i++)
        {
            var account = await _api.CreateAccount(client);
            var name = UniqueName();

            var responses = await Parallel(
                () => Post(client, name, account.Id),
                () => client.SendAsync(Request(HttpMethod.Put, $"{AccountsUrl}/{account.Id}/active", account.ETag, "{\"isActive\":false}")));

            var (create, deactivate) = (responses[0], responses[1]);
            Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
            var stored = await _api.Scalar<int>("SELECT COUNT(*) FROM Categories WHERE Name = @n", ("@n", name));
            if (create.StatusCode == HttpStatusCode.Created)
            {
                // Committed while the account was still active; the deactivation followed and leaves the category alone.
                Assert.Equal(1, stored);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
                Assert.Equal(["inactive"], Errors(await ReadJson(create), "proceedsAccountId"));
                Assert.Equal(0, stored);
            }
        }
    }

    [Fact]
    public async Task ParallelCreatesWithTheSameSiblingName_YieldOne201AndOne409_20Times()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var otherAccount = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id);

        for (var i = 0; i < Repetitions; i++)
        {
            var name = UniqueName();
            // Alternate between top-level and subcategories, and use two accounts so the account lock does not serialise them.
            Guid? parentId = i % 2 == 0 ? null : parent.Id;

            var responses = await Parallel(
                () => Post(client, name, account.Id, parentId),
                () => Post(client, name.ToUpperInvariant(), otherAccount.Id, parentId));

            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order().ToArray());
            var loser = await ReadJson(responses.Single(r => r.StatusCode == HttpStatusCode.Conflict));
            Assert.Equal(["duplicate"], Errors(loser, "name"));
        }
    }

    // ---- US4: status cascades (research R6) ----

    private static Task<HttpResponseMessage> SetActive(HttpClient client, Guid id, bool isActive, string ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}/active", ifMatch, $"{{\"isActive\":{(isActive ? "true" : "false")}}}"));

    private const string NoActiveSubcategoryWithInactiveParent =
        "SELECT COUNT(*) FROM Categories c JOIN Categories p ON p.Id = c.ParentId WHERE c.IsActive = 1 AND p.IsActive = 0";

    [Fact]
    public async Task ReactivateSubcategory_ParallelWithDeactivatingItsParent_KeepsTheInvariant_20Times()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);

        for (var i = 0; i < Repetitions; i++)
        {
            var parent = await _api.CreateCategory(client, account.Id);
            var sub = await _api.CreateCategory(client, account.Id, parent.Id);
            var off = await SetActive(client, sub.Id, false, await ListETag(client, sub.Id));
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
            var (parentEtag, subEtag) = (await ListETag(client, parent.Id), await ListETag(client, sub.Id));

            var responses = await Parallel(
                () => SetActive(client, sub.Id, true, subEtag),
                () => SetActive(client, parent.Id, false, parentEtag));

            // Both read the family's ETag before; whichever commits second sees a stale ETag.
            Assert.Contains(HttpStatusCode.OK, responses.Select(r => r.StatusCode));
            Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.PreconditionFailed }));
            Assert.Equal(0, await _api.Scalar<int>(NoActiveSubcategoryWithInactiveParent));
        }
    }

    [Fact]
    public async Task CreateSubcategory_ParallelWithDeactivatingItsParent_KeepsTheInvariant_20Times()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);

        for (var i = 0; i < Repetitions; i++)
        {
            var parent = await _api.CreateCategory(client, account.Id);
            var name = UniqueName();

            var responses = await Parallel(
                () => Post(client, name, account.Id, parent.Id),
                () => SetActive(client, parent.Id, false, parent.ETag));

            var (create, deactivate) = (responses[0], responses[1]);
            if (create.StatusCode == HttpStatusCode.Created)
            {
                // The create bumped the family's ETag first, so the deactivation (whose confirmation did not name the new subcategory) is refused.
                Assert.Equal(HttpStatusCode.PreconditionFailed, deactivate.StatusCode);
                Assert.Equal(1, await _api.Scalar<int>("SELECT COUNT(*) FROM Categories WHERE Id = @id AND IsActive = 1", ("@id", parent.Id)));
            }
            else
            {
                Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
                Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
                Assert.Equal(["inactive"], Errors(await ReadJson(create), "parentId"));
            }

            Assert.Equal(0, await _api.Scalar<int>(NoActiveSubcategoryWithInactiveParent));
        }
    }

    [Fact]
    public async Task DeactivateParent_WithTheETagReadBeforeASubcategoryWasAdded_Returns412_AndChangesNothing()
    {
        using var client = _api.Admin();
        var account = await _api.CreateAccount(client);
        var parent = await _api.CreateCategory(client, account.Id);
        var existing = await _api.CreateCategory(client, account.Id, parent.Id);
        var confirmed = await ListETag(client, parent.Id);
        var added = await _api.CreateCategory(client, account.Id, parent.Id);

        var response = await SetActive(client, parent.Id, false, confirmed);

        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(1, await _api.Scalar<int>("SELECT COUNT(*) FROM Categories WHERE Id = @id AND IsActive = 1", ("@id", parent.Id)));
        Assert.Equal(2, await _api.Scalar<int>("SELECT COUNT(*) FROM Categories WHERE Id IN (@a, @b) AND IsActive = 1", ("@a", existing.Id), ("@b", added.Id)));
        Assert.Equal(1, await _api.HistoryCount(parent.Id));
        Assert.Equal(1, await _api.HistoryCount(added.Id));
    }
}
