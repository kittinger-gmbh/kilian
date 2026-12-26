using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.Articles;
using Kilian.Api.Data;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Stock;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// <c>GET /api/articles?sort=…&amp;dir=…</c> (specs/008-list-sorting, contracts/openapi.yaml): the whole result is ordered before paging, ties fall back to
/// name and id, and invalid values are refused. Every test names its articles with its own token and filters on it, because the database is shared.
/// </summary>
public sealed class ListArticlesSortTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly StockApi _stock;
    private readonly CategoryApi _categories;

    public ListArticlesSortTests(KilianFactory factory)
    {
        _factory = factory;
        _stock = new StockApi(factory);
        _categories = new CategoryApi(factory);
        _ = factory.CreateClient();
    }

    private sealed record Row(string Name, Guid VendorId, Guid CategoryId, decimal SellingPrice = 10m);

    private static string Token() => Guid.NewGuid().ToString("N");

    private async Task<Guid> Vendor(HttpClient admin, string name)
    {
        var response = await admin.PostAsJsonAsync("/api/vendors", new { name, calculationFactor = 2.5 });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJson(response)).GetProperty("id").GetGuid();
    }

    private async Task<Guid[]> Insert(IEnumerable<Row> rows)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var articles = rows.Select(row => new Article
        {
            Name = row.Name,
            VendorId = row.VendorId,
            CategoryId = row.CategoryId,
            BuyingPrice = 1.50m,
            SellingPrice = row.SellingPrice,
            IsActive = true,
        }).ToList();
        db.Articles.AddRange(articles);
        await db.SaveChangesAsync();
        return articles.Select(a => a.Id).ToArray();
    }

    private static async Task<JsonElement> List(HttpClient client, string token, params (string Key, string Value)[] parameters)
    {
        var query = string.Join("&", new[] { $"name={token}" }.Concat(parameters.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}")));
        var response = await client.GetAsync($"{Url}?{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    private static JsonElement[] Items(JsonElement page) => page.GetProperty("items").EnumerateArray().ToArray();

    private static string[] Names(JsonElement page) => Items(page).Select(i => i.GetProperty("name").GetString()!).ToArray();

    private static decimal[] Prices(JsonElement page) => Items(page).Select(i => i.GetProperty("sellingPrice").GetDecimal()).ToArray();

    private async Task<(ArticleApi.Seed Seed, HttpClient Admin)> Master()
    {
        var admin = _stock.Admin();
        return (await _stock.Articles.SeedMasterData(admin), admin);
    }

    [Fact]
    public async Task SellingPrice_OrdersTheWholeResult_AcrossPages_BothWays()
    {
        var (seed, admin) = await Master();
        using var _ = admin;
        var token = Token();
        // Inserted in a scrambled order so that the id order does not accidentally equal the price order.
        var prices = Enumerable.Range(1, 120).OrderBy(i => (i * 37) % 120).ToArray();
        await Insert(prices.Select(i => new Row($"Kerze {token} {i:D3}", seed.VendorId, seed.CategoryId, i)));

        var ascFirst = await List(admin, token, ("sort", "sellingPrice"), ("dir", "asc"), ("page", "1"));
        var ascLast = await List(admin, token, ("sort", "sellingPrice"), ("dir", "asc"), ("page", "3"));
        var descFirst = await List(admin, token, ("sort", "sellingPrice"), ("dir", "desc"));

        Assert.Equal(Enumerable.Range(1, 50).Select(i => (decimal)i), Prices(ascFirst));
        Assert.Equal(Enumerable.Range(101, 20).Select(i => (decimal)i), Prices(ascLast));
        Assert.Equal(Enumerable.Range(0, 50).Select(i => (decimal)(120 - i)), Prices(descFirst));
        Assert.Equal(120, ascFirst.GetProperty("matchCount").GetInt32());
    }

    [Fact]
    public async Task EqualValues_FallBackToNameThenId_SoPagingIsStable()
    {
        var (seed, admin) = await Master();
        using var _ = admin;
        var token = Token();
        await Insert(Enumerable.Range(1, 60).OrderByDescending(i => i).Select(i => new Row($"Kerze {token} {i:D3}", seed.VendorId, seed.CategoryId, 5m)));

        var first = await List(admin, token, ("sort", "sellingPrice"), ("dir", "desc"), ("page", "1"));
        var second = await List(admin, token, ("sort", "sellingPrice"), ("dir", "desc"), ("page", "2"));

        var names = Names(first).Concat(Names(second)).ToArray();
        Assert.Equal(60, names.Distinct().Count());
        Assert.Equal(names.Order(StringComparer.OrdinalIgnoreCase), names);
    }

    [Fact]
    public async Task Name_OrdersByNameIgnoringCapitalisation_BothWays()
    {
        var (seed, admin) = await Master();
        using var _ = admin;
        var token = Token();
        await Insert(
        [
            new Row($"{token} banane", seed.VendorId, seed.CategoryId),
            new Row($"{token} Apfel", seed.VendorId, seed.CategoryId),
            new Row($"{token} CHILI", seed.VendorId, seed.CategoryId),
        ]);

        Assert.Equal([$"{token} Apfel", $"{token} banane", $"{token} CHILI"], Names(await List(admin, token, ("sort", "name"))));
        Assert.Equal([$"{token} CHILI", $"{token} banane", $"{token} Apfel"], Names(await List(admin, token, ("sort", "name"), ("dir", "desc"))));
    }

    [Fact]
    public async Task Vendor_OrdersByVendorName_ThenName()
    {
        var (seed, admin) = await Master();
        using var _ = admin;
        var token = Token();
        var zeta = await Vendor(admin, $"Zeta {token}");
        var alpha = await Vendor(admin, $"Alpha {token}");
        await Insert(
        [
            new Row($"{token} b", zeta, seed.CategoryId),
            new Row($"{token} d", alpha, seed.CategoryId),
            new Row($"{token} a", zeta, seed.CategoryId),
            new Row($"{token} c", alpha, seed.CategoryId),
        ]);

        Assert.Equal([$"{token} c", $"{token} d", $"{token} a", $"{token} b"], Names(await List(admin, token, ("sort", "vendor"))));
        // Ties keep the default order (name ascending) in both directions.
        Assert.Equal([$"{token} a", $"{token} b", $"{token} c", $"{token} d"], Names(await List(admin, token, ("sort", "vendor"), ("dir", "desc"))));
    }

    [Fact]
    public async Task Category_FollowsTheDisplayName_ParentThenChild()
    {
        var (seed, admin) = await Master();
        using var _ = admin;
        var token = Token();
        var accountId = seed.AccountId;
        var alpha = await _categories.CreateCategory(admin, accountId, name: $"Alpha {token}");
        var mike = await _categories.CreateCategory(admin, accountId, name: $"Mike {token}");
        var mikeAlpha = await _categories.CreateCategory(admin, accountId, mike.Id, $"Alpha {token}");
        var mikeZulu = await _categories.CreateCategory(admin, accountId, mike.Id, $"Zulu {token}");
        await Insert(
        [
            new Row($"{token} 4 mike-zulu", seed.VendorId, mikeZulu.Id),
            new Row($"{token} 1 alpha", seed.VendorId, alpha.Id),
            new Row($"{token} 3 mike-alpha", seed.VendorId, mikeAlpha.Id),
            new Row($"{token} 2 mike", seed.VendorId, mike.Id),
        ]);

        var asc = Names(await List(admin, token, ("sort", "category")));
        var desc = Names(await List(admin, token, ("sort", "category"), ("dir", "desc")));

        Assert.Equal([$"{token} 1 alpha", $"{token} 2 mike", $"{token} 3 mike-alpha", $"{token} 4 mike-zulu"], asc);
        Assert.Equal(asc.Reverse(), desc);
    }

    [Fact]
    public async Task SellingPrice_PutsArticlesWithoutOneLast_InBothDirections()
    {
        var (seed, admin) = await Master();
        using var _ = admin;
        var token = Token();
        var category = await PosTestData.SeedCommissionCategoryAsync(_factory, seed.AccountId);
        await Insert([new Row($"{token} cheap", seed.VendorId, seed.CategoryId, 1m), new Row($"{token} dear", seed.VendorId, seed.CategoryId, 9m)]);
        foreach (var (name, price) in new (string, decimal?)[] { ("free b", null), ("free a", null), ("mid", 5m) })
        {
            await PosTestData.SeedCommissionArticleAsync(_factory, category, $"{token} {name}", sellingPrice: price);
        }

        var asc = Names(await List(admin, token, ("sort", "sellingPrice")));
        var desc = Names(await List(admin, token, ("sort", "sellingPrice"), ("dir", "desc")));

        Assert.Equal([$"{token} cheap", $"{token} mid", $"{token} dear", $"{token} free a", $"{token} free b"], asc);
        Assert.Equal([$"{token} dear", $"{token} mid", $"{token} cheap", $"{token} free a", $"{token} free b"], desc);
    }

    [Fact]
    public async Task Stock_OrdersByTheLedgerTotal_ArticlesWithoutEntriesCountAsZero()
    {
        var (seed, admin) = await Master();
        using var _ = admin;
        var token = Token();
        var ids = await Insert(
        [
            new Row($"{token} five", seed.VendorId, seed.CategoryId),
            new Row($"{token} none", seed.VendorId, seed.CategoryId),
            new Row($"{token} minus", seed.VendorId, seed.CategoryId),
        ]);
        var (location, _) = await _stock.CreateLocation(admin, $"Laden {token}");
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[0], location, 5m);
        await _stock.InsertFinalizedDelivery(seed.VendorId, ids[2], location, -2m);

        Assert.Equal([$"{token} minus", $"{token} none", $"{token} five"], Names(await List(admin, token, ("sort", "stock"))));
        Assert.Equal([$"{token} five", $"{token} none", $"{token} minus"], Names(await List(admin, token, ("sort", "stock"), ("dir", "desc"))));
    }

    [Fact]
    public async Task WithoutSort_TheOrderIsTheDefault_AndDirAloneChangesNothing()
    {
        var (seed, admin) = await Master();
        using var _ = admin;
        var token = Token();
        await Insert(
        [
            new Row($"{token} c", seed.VendorId, seed.CategoryId, 1m),
            new Row($"{token} a", seed.VendorId, seed.CategoryId, 3m),
            new Row($"{token} b", seed.VendorId, seed.CategoryId, 2m),
        ]);

        var expected = new[] { $"{token} a", $"{token} b", $"{token} c" };
        Assert.Equal(expected, Names(await List(admin, token)));
        Assert.Equal(expected, Names(await List(admin, token, ("dir", "desc"))));
        // `sort` without `dir` is ascending.
        Assert.Equal([1m, 2m, 3m], Prices(await List(admin, token, ("sort", "sellingPrice"))));
    }

    [Fact]
    public async Task Sort_CombinesWithFilters_AndKeepsTheCounts()
    {
        var (seed, admin) = await Master();
        using var _ = admin;
        var token = Token();
        var other = await Vendor(admin, $"Other {token}");
        await Insert(
        [
            new Row($"{token} a", seed.VendorId, seed.CategoryId, 3m),
            new Row($"{token} b", seed.VendorId, seed.CategoryId, 1m),
            new Row($"{token} c", other, seed.CategoryId, 2m),
        ]);

        var page = await List(admin, token, ("vendorId", seed.VendorId.ToString()), ("sort", "sellingPrice"), ("dir", "desc"));

        Assert.Equal([3m, 1m], Prices(page));
        Assert.Equal(2, page.GetProperty("matchCount").GetInt32());
    }

    [Theory]
    [InlineData("sort", "nope")]
    [InlineData("sort", "buyingPrice")]
    [InlineData("dir", "up")]
    public async Task InvalidSortOrDirection_IsRefused_WithTheFieldError(string field, string value)
    {
        using var admin = _stock.Admin();

        var response = await admin.GetAsync($"{Url}?{field}={value}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["invalidValue"], Errors(await ReadJson(response), field));
    }
}
