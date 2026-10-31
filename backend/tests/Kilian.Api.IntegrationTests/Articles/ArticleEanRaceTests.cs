using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Categories;
using Kilian.Api.IntegrationTests.Support;
using static Kilian.Api.IntegrationTests.Articles.ArticleApi;

namespace Kilian.Api.IntegrationTests.Articles;

/// <summary>
/// Parallel creates that compete for the same EAN or draw from the custom EAN sequence (research R3, R5). The two requests use vendors and
/// categories of their own, so the update locks on those rows do not serialise them: the primary key of <c>ArticleEans</c> and the sequence decide.
/// Each scenario runs 20 times.
/// </summary>
public sealed class ArticleEanRaceTests : IClassFixture<KilianFactory>
{
    private const int Repetitions = 20;

    private static int _ean;

    private readonly ArticleApi _api;

    public ArticleEanRaceTests(KilianFactory factory)
    {
        _api = new ArticleApi(factory);
        // The factory creates the database; starting the host applies the migrations.
        _ = factory.CreateClient();
    }

    /// <summary>A valid EAN-13 of the prefix 8, unique per test run; never custom.</summary>
    private static string NewEan()
    {
        var body = "8" + Interlocked.Increment(ref _ean).ToString("D11");
        var sum = 0;
        for (var i = 0; i < body.Length; i++)
        {
            sum += (body[^(i + 1)] - '0') * (i % 2 == 0 ? 3 : 1);
        }

        return body + (10 - sum % 10) % 10;
    }

    private static JsonObject Create(Seed seed, string? ean, bool generate)
    {
        var body = Body(seed);
        body["eans"] = new JsonArray(ean is null ? [] : [(JsonNode?)JsonValue.Create(ean)]);
        if (generate)
        {
            body["generateCustomEan"] = true;
        }

        return body;
    }

    [Fact]
    public async Task CreateArticle_TwoParallelCreatesWithTheSameNewEan_ExactlyOneWins_20Times()
    {
        using var client = _api.Admin();

        for (var i = 0; i < Repetitions; i++)
        {
            var first = await _api.SeedMasterData(client);
            var second = await _api.SeedMasterData(client);
            var ean = NewEan();

            var responses = await CategoryApi.Parallel(
                () => client.PostAsJsonAsync(Url, Create(first, ean, false)),
                () => client.PostAsJsonAsync(Url, Create(second, ean, false)));

            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            var loser = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            var problem = await ReadJson(loser);
            Assert.Equal("eanAssigned", problem.GetProperty("code").GetString());
            Assert.Equal(ean, problem.GetProperty("ean").GetString());
            var winner = await ReadJson(responses.Single(r => r.StatusCode == HttpStatusCode.Created));
            Assert.Equal(winner.GetProperty("id").GetGuid(), problem.GetProperty("article").GetProperty("id").GetGuid());
            Assert.Equal(1, await _api.ArticleCount(first.VendorId) + await _api.ArticleCount(second.VendorId));
            Assert.Equal(1, await _api.Scalar<int>("SELECT COUNT(*) FROM ArticleEans WHERE Ean = @ean", ("@ean", ean)));
        }
    }

    [Fact]
    public async Task CreateArticle_TwoParallelGenerateCustomEan_GetDifferentEans_20Times()
    {
        using var client = _api.Admin();

        for (var i = 0; i < Repetitions; i++)
        {
            var first = await _api.SeedMasterData(client);
            var second = await _api.SeedMasterData(client);

            var responses = await CategoryApi.Parallel(
                () => client.PostAsJsonAsync(Url, Create(first, null, true)),
                () => client.PostAsJsonAsync(Url, Create(second, null, true)));

            Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
            var eans = new List<string>();
            foreach (var response in responses)
            {
                var article = await ReadJson(response);
                eans.Add(Assert.Single(article.GetProperty("eans").EnumerateArray()).GetProperty("ean").GetString()!);
            }

            Assert.NotEqual(eans[0], eans[1]);
        }
    }
}
