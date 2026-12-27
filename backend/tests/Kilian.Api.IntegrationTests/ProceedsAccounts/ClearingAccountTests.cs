using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.Categories;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Categories.CategoryApi;

namespace Kilian.Api.IntegrationTests.ProceedsAccounts;

/// <summary>Verrechnungskonten (3000 to 3999, feature 017, FR-037 to FR-040) in <c>/api/proceeds-accounts</c> and where they are accepted.</summary>
public sealed class ClearingAccountTests : IClassFixture<KilianFactory>
{
    private static int _number = 3100;

    private readonly KilianFactory _factory;

    public ClearingAccountTests(KilianFactory factory)
    {
        _factory = factory;
        _ = factory.CreateClient();
    }

    private static int NextNumber() => Interlocked.Increment(ref _number);

    private HttpClient Admin() => _factory.CreateClientAs(Caller.Admin);

    private static async Task<(Guid Id, string ETag)> Create(HttpClient admin, int? number = null)
    {
        var response = await admin.PostAsJsonAsync(AccountsUrl, new { accountNumber = number ?? NextNumber(), name = UniqueName("Verrechnung") });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return ((await ReadJson(response)).GetProperty("id").GetGuid(), response.Headers.ETag!.Tag);
    }

    [Theory]
    [InlineData(3000)]
    [InlineData(3999)]
    public async Task Create_WithoutTaxRate_IsAClearingAccount(int number)
    {
        using var admin = Admin();

        var response = await admin.PostAsJsonAsync(AccountsUrl, new { accountNumber = number, name = UniqueName("Verrechnung") });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadJson(response);
        Assert.Equal("clearing", created.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("taxRate").ValueKind);
        var details = await ReadJson(await admin.GetAsync($"{AccountsUrl}/{created.GetProperty("id").GetGuid()}"));
        Assert.Equal("clearing", details.GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Create_WithATaxRate_RefusesTaxRateNotAllowed()
    {
        using var admin = Admin();
        var rate = await PosTestData.SeedTaxRateAsync(_factory, 7.7m);

        var response = await admin.PostAsJsonAsync(AccountsUrl, new { accountNumber = NextNumber(), name = UniqueName("Verrechnung"), taxRateId = rate });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["notAllowed"], Errors(await ReadJson(response), "taxRateId"));
    }

    [Fact]
    public async Task List_FiltersByKindClearing()
    {
        using var admin = Admin();
        var clearing = await Create(admin);
        var asset = await PosTestData.SeedAssetAccountAsync(_factory, 2100);
        var proceeds = await new CategoryApi(_factory).CreateAccount(admin);

        var ids = (await ReadJson(await admin.GetAsync($"{AccountsUrl}?kind=clearing"))).EnumerateArray().ToList();
        var others = (await ReadJson(await admin.GetAsync($"{AccountsUrl}?kind=proceeds"))).EnumerateArray().Select(a => a.GetProperty("id").GetGuid()).ToList();

        Assert.All(ids, a => Assert.Equal("clearing", a.GetProperty("kind").GetString()));
        var listed = ids.Select(a => a.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(clearing.Id, listed);
        Assert.DoesNotContain(asset, listed);
        Assert.DoesNotContain(proceeds.Id, listed);
        Assert.DoesNotContain(clearing.Id, others);
    }

    [Fact]
    public async Task ANormalCategory_RefusesAClearingAccount_OnCreateAndChange()
    {
        using var admin = Admin();
        var categories = new CategoryApi(_factory);
        var clearing = await Create(admin);
        var proceeds = await categories.CreateAccount(admin);
        var top = await categories.CreateCategory(admin, proceeds.Id);

        var topLevel = await Post(admin, UniqueName(), clearing.Id);
        var sub = await Post(admin, UniqueName(), clearing.Id, top.Id);
        var changed = await Put(admin, top.Id, top.Name, clearing.Id, await ListETag(admin, top.Id));

        foreach (var response in new[] { topLevel, sub, changed })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(["accountKind"], Errors(await ReadJson(response), "proceedsAccountId"));
        }
    }

    [Fact]
    public async Task ARegister_RefusesAClearingAccount()
    {
        using var admin = Admin();
        var clearing = await Create(admin);
        var location = await PosTestData.SeedLocationAsync(_factory, UniqueName("Laden"));

        var response = await admin.PostAsJsonAsync("/api/registers", new { name = UniqueName("Kasse"), locationId = location, accountId = clearing.Id });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(["accountKind"], Errors(await ReadJson(response), "accountId"));
    }

    [Fact]
    public async Task Delete_IsRefused_WhileACommissionSubcategoryUsesIt()
    {
        using var admin = Admin();
        var clearing = await Create(admin);
        await new CategoryApi(_factory).CreateCategory(admin, clearing.Id, Category.CommissionId);

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{AccountsUrl}/{clearing.Id}", clearing.ETag));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("inUse", problem.GetProperty("code").GetString());
        Assert.Equal(1, problem.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Delete_IsRefused_WhileARecordedSaleLineRefersToIt()
    {
        using var admin = Admin();
        var clearing = await Create(admin);
        var categoryId = await PosTestData.SeedCommissionCategoryAsync(_factory, clearing.Id);
        var articleId = await PosTestData.SeedCommissionArticleAsync(_factory, categoryId, sellingPrice: 5m);
        var location = await PosTestData.SeedLocationAsync(_factory, UniqueName("Laden"));
        var register = await PosTestData.SeedRegisterAsync(_factory, location, await PosTestData.SeedAssetAccountAsync(_factory, 2101), UniqueName("Kasse"));
        var day = await PosTestData.SeedDayAsync(_factory, register, PosTestData.Today(_factory));
        var transaction = await PosTestData.SeedTransactionAsync(_factory, register, day, 1, 5m);
        await PosTestData.ExecuteAsync(
            _factory,
            "INSERT INTO RegisterSaleLines (TransactionId, Position, ArticleId, ArticleName, [Count], UnitPrice, LineDiscount, DistributedDiscount, LineTotal, AccountId) " +
            "VALUES (@t, 0, @a, N'Karte', 1, 5, 0, 0, 5, @account)",
            ("@t", transaction), ("@a", articleId), ("@account", clearing.Id));
        // The category moves to another account, so only the recorded line refers to the first one.
        var other = await Create(admin);
        await PosTestData.ExecuteAsync(_factory, "UPDATE Categories SET ProceedsAccountId = @a WHERE Id = @id", ("@a", other.Id), ("@id", categoryId));

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{AccountsUrl}/{clearing.Id}", clearing.ETag));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal("inUse", problem.GetProperty("code").GetString());
        Assert.Equal(1, problem.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Delete_Succeeds_WhileNothingRefersToIt()
    {
        using var admin = Admin();
        var clearing = await Create(admin);

        var response = await admin.SendAsync(Request(HttpMethod.Delete, $"{AccountsUrl}/{clearing.Id}", clearing.ETag));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }
}
