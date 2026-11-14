using System.Net;
using System.Text.Json.Nodes;
using Kilian.Api.IntegrationTests.Articles;
using Kilian.Api.IntegrationTests.Support;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// Races of the cash movements (FR-035, research R3): parallel withdrawals totalling more than the balance never take the balance below
/// 0,00 and leave the numbers gap-free; a withdrawal racing a sale that adds the cash is either refused or booked after the sale, never
/// inconsistent. Written before <c>CashMovementEndpoints</c> exists (T107): the endpoint answers 404 now, so every case is red.
/// </summary>
public sealed class CashMovementRaceTests : IClassFixture<KilianFactory>
{
    private readonly KilianFactory _factory;
    private readonly SaleApi _api;

    public CashMovementRaceTests(KilianFactory factory)
    {
        _factory = factory;
        _api = new SaleApi(factory);
    }

    private async Task<HttpResponseMessage> MoveAsync(Guid registerId, string kind, decimal amount)
    {
        using var client = _api.As(Caller.User);
        var body = new JsonObject
        {
            ["id"] = Guid.CreateVersion7().ToString(),
            ["kind"] = kind,
            ["amount"] = JsonValue.Create(amount),
            ["reason"] = "Rennen",
        };
        return await client.PostAsync($"/api/pos/registers/{registerId}/cash-movements", SaleApi.Content(body));
    }

    [Fact]
    public async Task ParallelWithdrawals_AboveTheBalance_NeverTakeItBelowZero_AndNumbersStayGapFree()
    {
        var setup = await SaleApi.SeedRegisterAsync(_factory);
        await PosTestData.SetBalanceAsync(_factory, setup.RegisterId, 50.00m);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => MoveAsync(setup.RegisterId, "withdrawal", 10.00m)));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        foreach (var refused in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("insufficientCash", (await ArticleApi.ReadJson(refused)).GetProperty("code").GetString());
        }

        Assert.Equal((0m, 5, 0m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        Assert.Equal(5, await PosTestData.CountTransactionsAsync(_factory, setup.RegisterId));
        Assert.Equal(5, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(DISTINCT Number) FROM RegisterTransactions WHERE RegisterId = @r AND Number BETWEEN 1 AND 5", ("@r", setup.RegisterId)));
        Assert.Equal(0, await PosTestData.ScalarAsync<int>(_factory, "SELECT COUNT(*) FROM RegisterTransactions WHERE RegisterId = @r AND BalanceAfter < 0", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task WithdrawalRacingASale_IsBookedAfterIt_OrRefused_NeverInconsistent()
    {
        for (var round = 0; round < 4; round++)
        {
            var setup = await SaleApi.SeedRegisterAsync(_factory);
            var candle = await SaleApi.SeedArticleAsync(_factory, 20m);

            using var client = _api.As(Caller.User);
            var sale = SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(Guid.CreateVersion7(), SaleApi.Line(candle, 1m, 20.00m)));
            var withdrawal = MoveAsync(setup.RegisterId, "withdrawal", 20.00m);
            var saleResponse = await sale;
            var withdrawalResponse = await withdrawal;

            Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
            var state = await PosTestData.StateAsync(_factory, setup.RegisterId);
            if (withdrawalResponse.StatusCode == HttpStatusCode.Created)
            {
                Assert.Equal((0m, 2, 20.00m), state);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, withdrawalResponse.StatusCode);
                Assert.Equal("insufficientCash", (await ArticleApi.ReadJson(withdrawalResponse)).GetProperty("code").GetString());
                Assert.Equal((20.00m, 1, 20.00m), state);
            }
        }
    }
}
