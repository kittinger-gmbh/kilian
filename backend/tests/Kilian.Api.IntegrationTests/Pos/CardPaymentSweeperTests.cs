using System.Net;
using Kilian.Api.Hosting.TestAuth;
using Kilian.Api.IntegrationTests.Support;
using Kilian.Api.Pos;
using Kilian.Api.SumUp;

namespace Kilian.Api.IntegrationTests.Pos;

/// <summary>
/// The sweeper of the card payments (feature 013, US1, T037; research R4, R9): it settles a payment nobody polls, resolves a <c>starting</c> row
/// that lost its checkout, makes no SumUp call when nothing is active, and settling on several callers at once still records one sale. The loop
/// is off in the test host; the tests run one step with the fake clock.
/// </summary>
public sealed class CardPaymentSweeperTests : IDisposable
{
    private readonly KilianFactory _factory = CardPaymentApi.NewFactory();
    private readonly CardPaymentApi _api;

    public CardPaymentSweeperTests() => _api = new CardPaymentApi(_factory);

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task WithoutAnyPoll_TheSweeperSettlesACompletedPayment()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 47.00m);
        _api.Advance(FakeSumUpClient.SuccessDelay);

        var looked = await _api.Sweeper.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, looked);
        Assert.Equal((byte)5, await _api.StatusOf(setup.RegisterId));
        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
        Assert.Equal((0m, 1, 47.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
        // The recorded sale belongs to the person who started the payment.
        Assert.False(string.IsNullOrEmpty(await _api.Scalar<string>("SELECT RecordedByName FROM RegisterTransactions WHERE RegisterId = @r", ("@r", setup.RegisterId))));

        // The screen that comes back later sees the finished payment.
        var (json, _) = await _api.PollAsync(setup.RegisterId);
        Assert.Equal("succeeded", json.GetProperty("status").GetString());
        Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
    }

    [Fact]
    public async Task ADeclinedPayment_IsEndedBySweeper_WithoutASale()
    {
        var setup = await _api.SeedAsync();
        await _api.StartOkAsync(setup, 11.00m);

        await _api.Sweeper.RunOnceAsync(CancellationToken.None);

        Assert.Equal((byte)6, await _api.StatusOf(setup.RegisterId));
        Assert.Equal(0, await _api.TransactionRows(setup.RegisterId));
    }

    [Fact]
    public async Task AStartingRowOlderThan30Seconds_WithoutACheckout_EndsFailed_WithServiceUnavailable()
    {
        var setup = await _api.SeedAsync();
        var stale = await _api.InsertPaymentAsync(setup, CardPaymentStatus.Starting, _factory.Time.GetUtcNow() - TimeSpan.FromSeconds(31));

        await _api.Sweeper.RunOnceAsync(CancellationToken.None);

        Assert.Equal((byte)6, await _api.Scalar<byte>("SELECT [Status] FROM CardPayments WHERE Id = @id", ("@id", stale)));
        Assert.Equal("serviceUnavailable", await _api.Scalar<string>("SELECT FailureCode FROM CardPayments WHERE Id = @id", ("@id", stale)));
        Assert.NotNull(await _api.Scalar<object>("SELECT EndedAt FROM CardPayments WHERE Id = @id", ("@id", stale)));
        Assert.DoesNotContain(_api.Fake.Calls, c => c.Operation is SumUpOperation.GetCheckout or SumUpOperation.CreateCheckout);
    }

    [Fact]
    public async Task AStartingRowYoungerThan30Seconds_IsLeftAlone()
    {
        var setup = await _api.SeedAsync();
        var fresh = await _api.InsertPaymentAsync(setup, CardPaymentStatus.Starting, _factory.Time.GetUtcNow() - TimeSpan.FromSeconds(20));

        await _api.Sweeper.RunOnceAsync(CancellationToken.None);

        Assert.Equal((byte)1, await _api.Scalar<byte>("SELECT [Status] FROM CardPayments WHERE Id = @id", ("@id", fresh)));
    }

    [Fact]
    public async Task WithNoActivePayment_TheSweeperCallsNobody()
    {
        var setup = await _api.SeedAsync();

        Assert.Equal(0, await _api.Sweeper.RunOnceAsync(CancellationToken.None));
        await _api.StartOkAsync(setup, 47.00m);
        _api.Advance(FakeSumUpClient.SuccessDelay);
        await _api.Sweeper.RunOnceAsync(CancellationToken.None);
        var callsAfterSettling = _api.Fake.Calls.Count;

        _api.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(0, await _api.Sweeper.RunOnceAsync(CancellationToken.None));
        Assert.Equal(callsAfterSettling, _api.Fake.Calls.Count);
    }

    [Fact]
    public async Task TwoSweeperSteps_AndAPollRacingOnOneSuccess_RecordExactlyOneSale_TwentyTimes()
    {
        for (var run = 0; run < 20; run++)
        {
            var setup = await _api.SeedAsync();
            await _api.StartOkAsync(setup, 47.00m);
            var other = _factory.Services.GetService(typeof(CardPaymentSweeper)) as CardPaymentSweeper;
            Assert.NotNull(other);

            // Every worker moves the fake clock past the 2 s lookup interval before it asks, so several of them are allowed to look at once.
            async Task Worker(int kind)
            {
                for (var step = 0; step < 4; step++)
                {
                    _api.Advance(FakeSumUpClient.SuccessDelay);
                    if (kind == 0)
                    {
                        using var response = await _api.GetAsync(setup.RegisterId);
                        Assert.Contains(response.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NoContent });
                    }
                    else
                    {
                        await other!.RunOnceAsync(CancellationToken.None);
                    }
                }
            }

            await Task.WhenAll(Worker(0), Worker(1), Worker(2));

            Assert.Equal(1, await _api.TransactionRows(setup.RegisterId));
            Assert.Equal((byte)5, await _api.StatusOf(setup.RegisterId));
            Assert.Equal((0m, 1, 47.00m), await PosTestData.StateAsync(_factory, setup.RegisterId));
            Assert.Equal(1, await PosTestData.CountSaleMovementsAsync(_factory, setup.LocationId));
        }
    }
}
