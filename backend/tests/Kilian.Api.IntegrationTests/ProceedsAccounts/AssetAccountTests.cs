using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.ProceedsAccounts;

/// <summary>
/// Asset accounts (2000 to 2999) next to proceeds accounts in <c>/api/proceeds-accounts</c> (research R2, data-model "Changed:
/// ProceedsAccounts"). Written before T034 and T035: every test that depends on the asset rules or on <c>kind</c> is red now.
/// </summary>
public sealed class AssetAccountTests : IClassFixture<KilianFactory>
{
    private const string Url = "/api/proceeds-accounts";
    private const string Categories = "/api/categories";

    private static int _nextNumber = 2700;
    private static int _nextRate = 300;

    private readonly KilianFactory _factory;

    public AssetAccountTests(KilianFactory factory) => _factory = factory;

    private static short NextAssetNumber() => (short)Interlocked.Increment(ref _nextNumber);

    private static short NextProceedsNumber() => (short)(4000 + Interlocked.Increment(ref _nextNumber) % 900);

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}";

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private static string[] Errors(JsonElement problem, string field) =>
        problem.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private async Task<Guid> SeedRate()
    {
        var percentage = 1m + Interlocked.Increment(ref _nextRate) % 90 / 10m;
        return await PosTestData.SeedTaxRateAsync(_factory, percentage);
    }

    private async Task<(Guid Id, string ETag)> CreateAccount(HttpClient client, object body)
    {
        var response = await client.PostAsync(Url, Json(body));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        return (json.GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    [Fact]
    public async Task CreateAsset_WithoutTaxRate_Returns201WithKindAsset()
    {
        using var client = Admin();
        var number = NextAssetNumber();

        var response = await client.PostAsync(Url, Json(new { accountNumber = number, name = Unique("Kasse") }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadJson(response);
        Assert.Equal("asset", json.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("taxRate").ValueKind);
    }

    [Fact]
    public async Task CreateAsset_WithTaxRate_RefusesTaxRateNotAllowed()
    {
        using var client = Admin();
        var rate = await SeedRate();

        var response = await client.PostAsync(Url, Json(new { accountNumber = NextAssetNumber(), name = Unique("Kasse"), taxRateId = rate }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notAllowed"], Errors(await ReadJson(response), "taxRateId"));
    }

    [Fact]
    public async Task CreateProceeds_WithoutTaxRate_RefusesRequired()
    {
        using var client = Admin();

        var response = await client.PostAsync(Url, Json(new { accountNumber = NextProceedsNumber(), name = Unique("Erloese") }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["required"], Errors(await ReadJson(response), "taxRateId"));
    }

    [Fact]
    public async Task CreateNumberOutsideBothRanges_RefusesOutOfRange()
    {
        using var client = Admin();
        var rate = await SeedRate();

        var response = await client.PostAsync(Url, Json(new { accountNumber = 3000, name = Unique("Konto"), taxRateId = rate }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["outOfRange"], Errors(await ReadJson(response), "accountNumber"));
    }

    [Fact]
    public async Task NumberIsUniqueAcrossKinds()
    {
        using var client = Admin();
        var number = NextAssetNumber();
        await CreateAccount(client, new { accountNumber = number, name = Unique("Kasse") });

        var response = await client.PostAsync(Url, Json(new { accountNumber = number, name = Unique("Kasse 2") }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "accountNumber"));
    }

    [Fact]
    public async Task NameIsUniqueAcrossKinds()
    {
        using var client = Admin();
        var name = Unique("Gemeinsam");
        var rate = await SeedRate();
        await CreateAccount(client, new { accountNumber = NextAssetNumber(), name });

        var response = await client.PostAsync(Url, Json(new { accountNumber = NextProceedsNumber(), name, taxRateId = rate }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["duplicate"], Errors(await ReadJson(response), "name"));
    }

    [Fact]
    public async Task List_FilteredByKind_ReturnsOnlyThatKind()
    {
        using var client = Admin();
        var rate = await SeedRate();
        var assetName = Unique("Filter Kasse");
        var proceedsName = Unique("Filter Erloes");
        await CreateAccount(client, new { accountNumber = NextAssetNumber(), name = assetName });
        await CreateAccount(client, new { accountNumber = NextProceedsNumber(), name = proceedsName, taxRateId = rate });

        var assets = await ReadJson(await client.GetAsync($"{Url}?kind=asset"));
        var proceeds = await ReadJson(await client.GetAsync($"{Url}?kind=proceeds"));

        Assert.All(assets.EnumerateArray(), item => Assert.Equal("asset", item.GetProperty("kind").GetString()));
        Assert.Contains(assets.EnumerateArray(), item => item.GetProperty("name").GetString() == assetName);
        Assert.All(proceeds.EnumerateArray(), item => Assert.Equal("proceeds", item.GetProperty("kind").GetString()));
        Assert.Contains(proceeds.EnumerateArray(), item => item.GetProperty("name").GetString() == proceedsName);
    }

    [Fact]
    public async Task CreateCategory_WithAssetAccount_RefusesAccountKind()
    {
        // The asset account is seeded with SQL, so this case only depends on the category rule (T035).
        using var client = Admin();
        var assetId = await PosTestData.SeedAssetAccountAsync(_factory, NextAssetNumber());

        var response = await client.PostAsync(Categories, Json(new { name = Unique("Kategorie"), proceedsAccountId = assetId }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["accountKind"], Errors(await ReadJson(response), "proceedsAccountId"));
    }

    [Fact]
    public async Task UpdateCategory_ToAssetAccount_RefusesAccountKind()
    {
        using var client = Admin();
        var rate = await SeedRate();
        var (proceedsId, _) = await CreateAccount(client, new { accountNumber = NextProceedsNumber(), name = Unique("Erloes Kategorie"), taxRateId = rate });
        var assetId = await PosTestData.SeedAssetAccountAsync(_factory, NextAssetNumber());
        var created = await client.PostAsync(Categories, Json(new { name = Unique("Kategorie"), proceedsAccountId = proceedsId }));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var category = await ReadJson(created);
        var categoryId = category.GetProperty("id").GetGuid();
        var etag = created.Headers.ETag!.Tag;

        var request = new HttpRequestMessage(HttpMethod.Put, $"{Categories}/{categoryId}")
        {
            Content = Json(new { name = category.GetProperty("name").GetString(), proceedsAccountId = assetId }),
        };
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["accountKind"], Errors(await ReadJson(response), "proceedsAccountId"));
    }

    [Fact]
    public async Task DeleteProceedsAccount_UsedByCategories_RefusesInUseCountingThem()
    {
        using var client = Admin();
        var rate = await SeedRate();
        var (accountId, etag) = await CreateAccount(client, new { accountNumber = NextProceedsNumber(), name = Unique("In Use Erloes"), taxRateId = rate });
        for (var i = 0; i < 2; i++)
        {
            var created = await client.PostAsync(Categories, Json(new { name = Unique("Nutzung"), proceedsAccountId = accountId }));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        var request = new HttpRequestMessage(HttpMethod.Delete, $"{Url}/{accountId}");
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("inUse", problem.GetProperty("code").GetString());
        Assert.Equal(2, problem.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task DeleteAssetAccount_UsedByRegister_RefusesInUseCountingIt()
    {
        using var client = Admin();
        var (accountId, etag) = await CreateAccount(client, new { accountNumber = NextAssetNumber(), name = Unique("In Use Kasse") });
        var location = await PosTestData.SeedLocationAsync(_factory, Unique("Lager fuer Konto"));
        await PosTestData.SeedRegisterAsync(_factory, location, accountId, Unique("Kasse mit Konto"));

        var request = new HttpRequestMessage(HttpMethod.Delete, $"{Url}/{accountId}");
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("inUse", problem.GetProperty("code").GetString());
        Assert.Equal(1, problem.GetProperty("count").GetInt32());
    }
}
