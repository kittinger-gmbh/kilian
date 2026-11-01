using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// The manufacturer article number (Herstellerartikelnummer, change plan C2): optional, trimmed, at most 50 characters, unique per vendor
/// ignoring capitalisation; refused with 409 <c>manufacturerNumberAssigned</c>; part of responses, history and the list filter. The article
/// number (C3) is gone from every response.
/// </summary>
public sealed class ManufacturerNumberTests : IClassFixture<KilianFactory>
{
    private readonly ArticleApi _api;

    public ManufacturerNumberTests(KilianFactory factory) => _api = new ArticleApi(factory);

    private static string Code() => "H" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    private static JsonObject WithNumber(ArticleApi.Seed seed, string name, string? number) =>
        Body(seed, name, new JsonObject { ["manufacturerNumber"] = number });

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, JsonObject body, string ifMatch) =>
        client.SendAsync(Request(HttpMethod.Put, $"{Url}/{id}", ifMatch, body.ToJsonString()));

    private static async Task<(JsonElement Json, string ETag)> Created(HttpClient admin, JsonObject body)
    {
        var response = await admin.PostAsJsonAsync(Url, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJson(response), response.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task Create_StoresTheTrimmedNumber_AndReturnsItInDetailsAndGet()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var code = Code();

        var (article, _) = await Created(admin, WithNumber(seed, UniqueName(), $"  {code}  "));

        Assert.Equal(code, article.GetProperty("manufacturerNumber").GetString());
        Assert.False(article.TryGetProperty("articleNumber", out _));
        var read = await ReadJson(await admin.GetAsync($"{Url}/{article.GetProperty("id").GetGuid()}"));
        Assert.Equal(code, read.GetProperty("manufacturerNumber").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_EmptyNumber_MeansNone(string number)
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);

        var (article, _) = await Created(admin, WithNumber(seed, UniqueName(), number));

        Assert.Equal(JsonValueKind.Null, article.GetProperty("manufacturerNumber").ValueKind);
    }

    [Fact]
    public async Task Create_ManyArticlesWithoutNumber_AreAllowed()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);

        await Created(admin, WithNumber(seed, UniqueName(), null));
        await Created(admin, WithNumber(seed, UniqueName(), ""));
    }

    [Fact]
    public async Task Create_FiftyCharactersAreAccepted_FiftyOneAreTooLong()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);

        await Created(admin, WithNumber(seed, UniqueName(), new string('x', 50)));
        var response = await admin.PostAsJsonAsync(Url, WithNumber(seed, UniqueName(), new string('y', 51)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(response), "manufacturerNumber"));
    }

    [Fact]
    public async Task Create_AnyCharactersAreAccepted()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var code = $"ä/{Code()} #1 (rot)";

        var (article, _) = await Created(admin, WithNumber(seed, UniqueName(), code));

        Assert.Equal(code, article.GetProperty("manufacturerNumber").GetString());
    }

    [Fact]
    public async Task Create_NumberOfTheSameVendor_IgnoringCapitalisation_Returns409WithTheOwner_AndSavesNothing()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var code = Code();
        var (owner, _) = await Created(admin, WithNumber(seed, UniqueName("Besitzer"), code));

        var response = await admin.PostAsJsonAsync(Url, WithNumber(seed, UniqueName(), $" {code.ToLowerInvariant()} "));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("manufacturerNumberAssigned", problem.GetProperty("code").GetString());
        Assert.Equal(code.ToLowerInvariant(), problem.GetProperty("manufacturerNumber").GetString());
        var article = problem.GetProperty("article");
        Assert.Equal(owner.GetProperty("id").GetGuid(), article.GetProperty("id").GetGuid());
        Assert.Equal(owner.GetProperty("name").GetString(), article.GetProperty("name").GetString());
        Assert.False(article.TryGetProperty("articleNumber", out _));
        Assert.Equal(1, await _api.ArticleCount(seed.VendorId));
    }

    [Fact]
    public async Task Create_NumberOfAnotherVendor_IsAllowed()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var other = await _api.SeedMasterData(admin);
        var code = Code();
        await Created(admin, WithNumber(seed, UniqueName(), code));

        await Created(admin, WithNumber(other, UniqueName(), code));
    }

    [Fact]
    public async Task Update_SetsChangesAndClearsTheNumber_AndTheHistoryRecordsIt()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName();
        var (created, etag) = await Created(admin, WithNumber(seed, name, null));
        var id = created.GetProperty("id").GetGuid();
        var first = Code();
        var second = Code();

        var set = await Put(admin, id, WithNumber(seed, name, first), etag);
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal(first, (await ReadJson(set)).GetProperty("manufacturerNumber").GetString());
        var change = await Put(admin, id, WithNumber(seed, name, second), set.Headers.ETag!.Tag);
        var cleared = await Put(admin, id, WithNumber(seed, name, null), change.Headers.ETag!.Tag);
        Assert.Equal(JsonValueKind.Null, (await ReadJson(cleared)).GetProperty("manufacturerNumber").ValueKind);

        var history = await _api.History(admin, id);
        var changes = history.EnumerateArray()
            .Where(entry => entry.GetProperty("event").GetString() == "Changed")
            .SelectMany(entry => entry.GetProperty("changes").EnumerateArray())
            .Where(c => c.GetProperty("field").GetString() == "manufacturerNumber")
            .ToArray();
        Assert.Equal(3, changes.Length);
        Assert.Contains(changes, c => c.GetProperty("old").ValueKind == JsonValueKind.Null && c.GetProperty("new").GetString() == first);
        Assert.Contains(changes, c => c.GetProperty("old").GetString() == first && c.GetProperty("new").GetString() == second);
        Assert.Contains(changes, c => c.GetProperty("old").GetString() == second && c.GetProperty("new").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task Update_KeepingItsOwnNumber_IsNotAConflict()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var code = Code();
        var (created, etag) = await Created(admin, WithNumber(seed, UniqueName(), code));

        var response = await Put(admin, created.GetProperty("id").GetGuid(), WithNumber(seed, UniqueName(), code.ToLowerInvariant()), etag);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Update_NumberOfAnotherArticleOfTheVendor_Returns409WithTheOwner_AndChangesNothing()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var code = Code();
        var (owner, _) = await Created(admin, WithNumber(seed, UniqueName("Besitzer"), code));
        var name = UniqueName();
        var (created, etag) = await Created(admin, WithNumber(seed, name, null));
        var id = created.GetProperty("id").GetGuid();

        var response = await Put(admin, id, WithNumber(seed, name, code), etag);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("manufacturerNumberAssigned", problem.GetProperty("code").GetString());
        Assert.Equal(owner.GetProperty("id").GetGuid(), problem.GetProperty("article").GetProperty("id").GetGuid());
        var read = await ReadJson(await admin.GetAsync($"{Url}/{id}"));
        Assert.Equal(JsonValueKind.Null, read.GetProperty("manufacturerNumber").ValueKind);
    }

    [Fact]
    public async Task Update_ChangingTheVendor_ChecksTheNumberAtTheNewVendor()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var other = await _api.SeedMasterData(admin);
        var code = Code();
        await Created(admin, WithNumber(other, UniqueName("Besitzer"), code));
        var name = UniqueName();
        var (created, etag) = await Created(admin, WithNumber(seed, name, code));
        var id = created.GetProperty("id").GetGuid();
        var toOther = WithNumber(seed, name, code);
        toOther["vendorId"] = other.VendorId.ToString();

        var refused = await Put(admin, id, toOther, etag);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("manufacturerNumberAssigned", (await ReadJson(refused)).GetProperty("code").GetString());

        var free = WithNumber(seed, name, Code());
        free["vendorId"] = other.VendorId.ToString();
        Assert.Equal(HttpStatusCode.OK, (await Put(admin, id, free, etag)).StatusCode);
    }

    [Fact]
    public async Task Update_NumberTooLong_Returns400()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var name = UniqueName();
        var (created, etag) = await Created(admin, WithNumber(seed, name, null));

        var response = await Put(admin, created.GetProperty("id").GetGuid(), WithNumber(seed, name, new string('z', 51)), etag);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(response), "manufacturerNumber"));
    }

    [Fact]
    public async Task List_ShowsTheNumber_AndFiltersByItContainingIgnoringCapitalisation()
    {
        using var admin = _api.Admin();
        var seed = await _api.SeedMasterData(admin);
        var code = Code();
        var (hit, _) = await Created(admin, WithNumber(seed, UniqueName("Treffer"), $"AB-{code}-Z"));
        await Created(admin, WithNumber(seed, UniqueName("Anderer"), Code()));
        await Created(admin, WithNumber(seed, UniqueName("Ohne"), null));

        var page = await ReadJson(await admin.GetAsync($"{Url}?vendorId={seed.VendorId}&manufacturerNumber={code.ToLowerInvariant()}"));

        var item = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(hit.GetProperty("id").GetGuid(), item.GetProperty("id").GetGuid());
        Assert.Equal($"AB-{code}-Z", item.GetProperty("manufacturerNumber").GetString());
        Assert.False(item.TryGetProperty("articleNumber", out _));
    }

    [Fact]
    public async Task List_FilterTooLong_Returns400()
    {
        using var admin = _api.Admin();

        var response = await admin.GetAsync($"{Url}?manufacturerNumber={new string('a', 51)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["tooLong"], Errors(await ReadJson(response), "manufacturerNumber"));
    }

    [Fact]
    public async Task Database_KeepsTheArticleNumberColumn_AndHasAFilteredUniqueIndexOnTheManufacturerNumber()
    {
        var hasColumn = await _api.Scalar<int>("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('Articles') AND name = 'ArticleNumber' AND is_identity = 1");
        var index = await _api.Scalar<int>(
            "SELECT COUNT(*) FROM sys.indexes i WHERE i.object_id = OBJECT_ID('Articles') AND i.is_unique = 1 AND i.filter_definition IS NOT NULL " +
            "AND EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id " +
            "WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND c.name = 'ManufacturerNumber')");

        Assert.Equal(1, hasColumn);
        Assert.Equal(1, index);
    }
}
