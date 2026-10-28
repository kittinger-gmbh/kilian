using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.TaxRates;

/// <summary>Concurrent creates of the same percentage: the unique index decides, the loser gets 409, never 500 (research R5).</summary>
public sealed class TaxRateRaceTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;

    public TaxRateRaceTests(KilianFactory factory) => _factory = factory;

    [Fact]
    public async Task TwoParallelCreatesOfTheSamePercentage_YieldOne201AndOne409_20Times()
    {
        using var client = _factory.CreateClientAs(Caller.Admin);

        for (var i = 0; i < 20; i++)
        {
            // The value is unique per database, so each repetition uses a fresh percentage (20, 21, ...).
            var percentage = 20m + i;
            var gate = new TaskCompletionSource();
            async Task<HttpResponseMessage> Post()
            {
                await gate.Task;
                return await client.PostAsJsonAsync("/api/tax-rates", new { percentage });
            }

            var first = Post();
            var second = Post();
            gate.SetResult();
            var responses = await Task.WhenAll(first, second);

            var statuses = responses.Select(r => r.StatusCode).OrderBy(s => s).ToArray();
            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], statuses);
            var loser = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
            using var problem = JsonDocument.Parse(await loser.Content.ReadAsStringAsync());
            Assert.Equal("duplicate", problem.RootElement.GetProperty("errors").GetProperty("percentage")[0].GetString());
        }
    }
}
