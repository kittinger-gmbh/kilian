using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// Article EANs never fall into the customer range <c>2147391</c> (feature 015, FR-016, SC-004): create and update refuse such an EAN with
/// <c>customerRange</c>, generated custom EANs (prefix <c>2100000</c>) are never in the range, and other prefixes are unaffected. Written
/// before the change in <c>ArticleInput</c> (T047): the customer-range refusals fail until then.
/// </summary>
public sealed class ArticleEanCustomerRangeTests : IClassFixture<KilianFactory>
{
    private static int _customer;
    private static int _custom;

    private readonly ArticleApi _api;

    public ArticleEanCustomerRangeTests(KilianFactory factory)
    {
        _api = new ArticleApi(factory);
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    private HttpClient Admin() => _api.Admin();

    /// <summary>A valid EAN-13 in the customer range (prefix 2147391), unique per test run.</summary>
    private static string CustomerRangeEan() => WithCheckDigit("2147391" + Interlocked.Increment(ref _customer).ToString("D5"));

    /// <summary>A valid EAN-13 with the custom prefix 2100000 typed by a user, from a number range the sequence does not reach.</summary>
    private static string TypedCustomEan() => WithCheckDigit("2100000" + (80_000 + Interlocked.Increment(ref _custom)).ToString("D5"));

    /// <summary>The GS1 check digit appended to twelve digits, computed here and not with the production code.</summary>
    private static string WithCheckDigit(string twelveDigits)
    {
        var sum = 0;
        for (var i = 0; i < twelveDigits.Length; i++)
        {
            sum += (twelveDigits[^(i + 1)] - '0') * (i % 2 == 0 ? 3 : 1);
        }

        return twelveDigits + ((10 - sum % 10) % 10);
    }

    private static JsonObject WithEans(Seed seed, IEnumerable<string> eans, string? mainEan = null, bool generate = false)
    {
        var body = Body(seed, null, new JsonObject { ["eans"] = JsonSerializer.SerializeToNode(eans.ToArray()) });
        if (mainEan is not null)
        {
            body["mainEan"] = mainEan;
        }

        if (generate)
        {
            body["generateCustomEan"] = true;
        }

        return body;
    }

    [Fact]
    public async Task Create_WithAnEanInTheCustomerRange_IsRefused_CustomerRange()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var ean = CustomerRangeEan();

        var response = await admin.SendAsync(Request(HttpMethod.Post, Url, null, WithEans(seed, [ean]).ToJsonString()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal(["customerRange"], Errors(problem, "eans[0]"));
        Assert.Equal(0, await _api.Scalar<int>("SELECT COUNT(*) FROM ArticleEans WHERE Ean = @ean", ("@ean", ean)));
    }

    [Fact]
    public async Task Create_WithAMainEanInTheCustomerRange_IsRefused_CustomerRange()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var ean = CustomerRangeEan();

        var response = await admin.SendAsync(Request(HttpMethod.Post, Url, null, WithEans(seed, [ean], mainEan: ean).ToJsonString()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadJson(response);
        Assert.Equal(["customerRange"], Errors(problem, "eans[0]"));
        Assert.Equal(["customerRange"], Errors(problem, "mainEan"));
    }

    [Fact]
    public async Task Update_WithAnEanInTheCustomerRange_IsRefused_CustomerRange_AndTheArticleKeepsItsEans()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var keep = NewEan();
        var create = await admin.SendAsync(Request(HttpMethod.Post, Url, null, WithEans(seed, [keep]).ToJsonString()));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await ReadJson(create)).GetProperty("id").GetGuid();

        var response = await admin.SendAsync(Request(
            HttpMethod.Put,
            $"{Url}/{id}",
            create.Headers.ETag!.Tag,
            WithEans(seed, [keep, CustomerRangeEan()]).ToJsonString()));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["customerRange"], Errors(await ReadJson(response), "eans[1]"));
        Assert.Equal(1, await _api.Scalar<int>("SELECT COUNT(*) FROM ArticleEans WHERE ArticleId = @id", ("@id", id)));
    }

    [Fact]
    public async Task GeneratedCustomEan_IsNeverInTheCustomerRange()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);

        var response = await admin.SendAsync(Request(HttpMethod.Post, Url, null, WithEans(seed, [], generate: true).ToJsonString()));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var custom = (await ReadJson(response)).GetProperty("eans").EnumerateArray()
            .Where(e => e.GetProperty("isCustom").GetBoolean())
            .Select(e => e.GetProperty("ean").GetString()!)
            .ToList();
        Assert.Single(custom);
        Assert.StartsWith("2100000", custom[0]);
        Assert.False(custom[0].StartsWith("2147391", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EansWithOtherPrefixes_AreUnaffected()
    {
        using var admin = Admin();
        var seed = await _api.SeedMasterData(admin);
        var typed = TypedCustomEan();
        var article = NewEan();

        var response = await admin.SendAsync(Request(HttpMethod.Post, Url, null, WithEans(seed, [typed, article]).ToJsonString()));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var eans = (await ReadJson(response)).GetProperty("eans").EnumerateArray().Select(e => e.GetProperty("ean").GetString()).ToList();
        Assert.Contains(typed, eans);
        Assert.Contains(article, eans);
    }
}
