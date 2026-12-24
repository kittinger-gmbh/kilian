using System.Net;
using Kilian.Api.Fiscal;
using Kilian.Api.IntegrationTests.Pos;
using Kilian.Api.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kilian.Api.IntegrationTests.Fiscal;

/// <summary>
/// The signing worker (feature 012, T122, T123; research R26; spec FR-008, FR-012 to FR-017): one queue strictly one request at a time and in number order, queues in parallel, the lease of the
/// claim across hosts, the back-off (30 s, 1, 2, 5 minutes, <c>Retry-After</c>), the pacing, the recovery poll and the not-configured case. The worker is stepped by hand
/// (<see cref="FiscalSigningWorker.RunPassAsync"/>) against <see cref="FakeFiscalCloud"/>; the clock stands still and is advanced by the test.
/// </summary>
public sealed class FiscalSigningWorkerTests
{
    private sealed record Setup(Guid RegisterId, Guid QueueId, Guid ArticleId);

    private static KilianFactory NewFactory(params (string Key, string Value)[] extra)
    {
        var settings = new Dictionary<string, string?>(FiscalApi.ManualWorker);
        foreach (var (key, value) in extra)
        {
            settings[key] = value;
        }

        return FiscalApi.NewE2EFactory(autoPrint: false, extra: settings);
    }

    private static async Task<Setup> SeedAsync(KilianFactory factory)
    {
        var register = await SaleApi.SeedRegisterAsync(factory);
        var queue = await PosTestData.ScalarAsync<Guid>(factory, "SELECT FiscalQueueId FROM Registers WHERE Id = @r", ("@r", register.RegisterId));
        return new Setup(register.RegisterId, queue, await SaleApi.SeedArticleAsync(factory, 20m));
    }

    private static async Task<Guid> SellAsync(KilianFactory factory, Setup setup)
    {
        var id = Guid.CreateVersion7();
        using var client = factory.CreateClientAs(Caller.User);
        using var response = await SaleApi.RecordAsync(client, setup.RegisterId, SaleApi.Sale(id, SaleApi.Line(setup.ArticleId, 1, 9.90m)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return id;
    }

    private static Task<int> PendingAsync(KilianFactory factory, Guid registerId) =>
        PosTestData.ScalarAsync<int>(factory, "SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r AND Status = 0", ("@r", registerId));

    private static Task<int> SignedAsync(KilianFactory factory, Guid registerId) =>
        PosTestData.ScalarAsync<int>(factory, "SELECT COUNT(*) FROM FiscalReceipts WHERE RegisterId = @r AND Status = 1", ("@r", registerId));

    private static async Task WaitForAsync(Func<Task<bool>> condition, Action? between = null, int seconds = 30)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition did not come true in time.");
            between?.Invoke();
            await Task.Delay(25);
        }
    }

    // ------------------------------------------------------------------ order and parallelism

    [Fact]
    public async Task OneQueue_IsSignedOneRequestAtATime_InNumberOrder()
    {
        using var factory = NewFactory();
        var api = new FiscalApi(factory);
        var setup = await SeedAsync(factory);
        var sales = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            sales.Add(await SellAsync(factory, setup));
        }

        api.Cloud.BeforeAnswer = (_, ct) => Task.Delay(40, ct);

        var blocked = await api.Worker.RunPassAsync(CancellationToken.None);

        Assert.False(blocked);
        Assert.Equal(sales, api.Cloud.SignOperations);
        Assert.Equal(1, api.Cloud.MaxInFlight(setup.QueueId));
        Assert.Equal(0, await PendingAsync(factory, setup.RegisterId));
        Assert.Equal(4, await SignedAsync(factory, setup.RegisterId));
    }

    [Fact]
    public async Task TwoQueues_AreSignedInParallel_ButEachOneRequestAtATime()
    {
        using var factory = NewFactory();
        var api = new FiscalApi(factory);
        var first = await SeedAsync(factory);
        var second = await SeedAsync(factory);
        for (var i = 0; i < 2; i++)
        {
            await SellAsync(factory, first);
            await SellAsync(factory, second);
        }

        // The first call of each queue waits until both queues have a call in flight: they can only both be released when they run side by side.
        var bothInFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inFlight = 0;
        api.Cloud.BeforeAnswer = async (_, ct) =>
        {
            if (Interlocked.Increment(ref inFlight) == 2)
            {
                bothInFlight.TrySetResult();
            }

            await bothInFlight.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
        };

        await api.Worker.RunPassAsync(CancellationToken.None);

        Assert.True(bothInFlight.Task.IsCompletedSuccessfully);
        Assert.Equal(1, api.Cloud.MaxInFlight(first.QueueId));
        Assert.Equal(1, api.Cloud.MaxInFlight(second.QueueId));
        Assert.Equal(0, await PendingAsync(factory, first.RegisterId) + await PendingAsync(factory, second.RegisterId));
    }

    // ------------------------------------------------------------------ the lease

    [Fact]
    public async Task ARequestClaimedByAnotherHost_IsNotSent_UntilItsLeaseRanOut_AndIsStoredOnce()
    {
        using var factory = NewFactory();
        var api = new FiscalApi(factory);
        var setup = await SeedAsync(factory);
        var sale = await SellAsync(factory, setup);

        // Another replica claimed the head request and is sending it.
        using (var scope = factory.Services.CreateScope())
        {
            var claimed = await scope.ServiceProvider.GetRequiredService<FiscalRequestService>().NextAsync(setup.QueueId, CancellationToken.None);
            Assert.NotNull(claimed.Document);
        }

        Assert.True(await api.Worker.RunPassAsync(CancellationToken.None));
        Assert.Empty(api.Cloud.SignOperations);
        Assert.Equal(1, await PendingAsync(factory, setup.RegisterId));

        factory.Time.Advance(FiscalRequestService.Lease + TimeSpan.FromSeconds(1));
        Assert.False(await api.Worker.RunPassAsync(CancellationToken.None));

        Assert.Equal([sale], api.Cloud.SignOperations);
        Assert.Equal(1, await SignedAsync(factory, setup.RegisterId));
        Assert.Equal(1, await PosTestData.ScalarAsync<int>(factory, "SELECT COUNT(*) FROM FiscalRequests WHERE OperationId = @o AND CompletedAt IS NOT NULL", ("@o", sale)));
    }

    // ------------------------------------------------------------------ back-off and rate limit

    [Fact]
    public async Task WhileTheCloudIsUnreachable_TheWorkerBacksOff_30s_1_2_5Minutes_AndResetsOnTheFirstAnswer()
    {
        using var factory = NewFactory();
        var api = new FiscalApi(factory);
        var setup = await SeedAsync(factory);
        await SellAsync(factory, setup);
        api.Cloud.Mode = FakeFiscalCloudMode.Unreachable;

        foreach (var expected in new[] { 30, 60, 120, 300, 300 })
        {
            var before = api.Cloud.SignOperations.Count;
            var started = factory.Time.GetUtcNow();
            Assert.True(await api.Worker.RunPassAsync(CancellationToken.None));
            Assert.Equal(before + 1, api.Cloud.SignOperations.Count);
            Assert.Equal(started + TimeSpan.FromSeconds(expected), api.Worker.NotBefore);

            // Inside the back-off nothing is sent.
            factory.Time.Advance(TimeSpan.FromSeconds(expected - 1));
            Assert.True(await api.Worker.RunPassAsync(CancellationToken.None));
            Assert.Equal(before + 1, api.Cloud.SignOperations.Count);
            factory.Time.Advance(TimeSpan.FromSeconds(1));
            Assert.Null(api.Worker.NotBefore);
        }

        api.Cloud.Mode = FakeFiscalCloudMode.Ok;
        Assert.False(await api.Worker.RunPassAsync(CancellationToken.None));
        Assert.Equal(1, await SignedAsync(factory, setup.RegisterId));
        Assert.Null(api.Worker.NotBefore);

        // The first answer reset the steps: the next failure waits 30 s again.
        await SellAsync(factory, setup);
        api.Cloud.Mode = FakeFiscalCloudMode.Unreachable;
        var failedAt = factory.Time.GetUtcNow();
        await api.Worker.RunPassAsync(CancellationToken.None);
        Assert.Equal(failedAt + TimeSpan.FromSeconds(30), api.Worker.NotBefore);
    }

    [Fact]
    public async Task ARetryNow_WhileAFailingCallIsInFlight_IsNotUndoneByThatFailure()
    {
        // Root cause of a flaky TransactionSigningTests: the cloud's mode is read when the call starts, the failure reaches the worker later. A retry (the E2E switch, an Admin's refresh) in between
        // used to be overwritten by the back-off of the older failure, and nothing woke the queue again.
        using var factory = NewFactory();
        var api = new FiscalApi(factory);
        var setup = await SeedAsync(factory);
        await SellAsync(factory, setup);
        api.Cloud.Mode = FakeFiscalCloudMode.Unreachable;
        var inFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Cloud.BeforeAnswer = async (_, ct) =>
        {
            inFlight.TrySetResult();
            await release.Task.WaitAsync(ct);
        };

        var pass = api.Worker.RunPassAsync(CancellationToken.None);
        await inFlight.Task.WaitAsync(TimeSpan.FromSeconds(20));
        api.Cloud.Mode = FakeFiscalCloudMode.Ok;
        api.Worker.RetryNow();
        api.Cloud.BeforeAnswer = null;
        release.SetResult();
        await pass.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Null(api.Worker.NotBefore);
        Assert.False(await api.Worker.RunPassAsync(CancellationToken.None));
        Assert.Equal(0, await PendingAsync(factory, setup.RegisterId));
    }

    [Fact]
    public async Task ARateLimitAnswer_HonoursRetryAfter_WhenLongerThanTheBackoff()
    {
        using var factory = NewFactory();
        var api = new FiscalApi(factory);
        var setup = await SeedAsync(factory);
        await SellAsync(factory, setup);
        api.Cloud.Mode = FakeFiscalCloudMode.RateLimited;
        api.Cloud.RetryAfter = TimeSpan.FromMinutes(10);
        var started = factory.Time.GetUtcNow();

        Assert.True(await api.Worker.RunPassAsync(CancellationToken.None));

        Assert.Equal(started + TimeSpan.FromMinutes(10), api.Worker.NotBefore);
        Assert.Equal(1, await PendingAsync(factory, setup.RegisterId));
        // The burst limit is not an outage by itself.
        Assert.Equal(0, await PosTestData.ScalarAsync<int>(factory, "SELECT COUNT(*) FROM FiscalOutages WHERE RegisterId = @r", ("@r", setup.RegisterId)));
    }

    [Fact]
    public async Task RejectedCredentials_LeaveTheReceiptPending_AndBackOff()
    {
        using var factory = NewFactory();
        var api = new FiscalApi(factory);
        var setup = await SeedAsync(factory);
        await SellAsync(factory, setup);
        api.Cloud.Mode = FakeFiscalCloudMode.CredentialsRejected;

        Assert.True(await api.Worker.RunPassAsync(CancellationToken.None));

        Assert.Equal(1, await PendingAsync(factory, setup.RegisterId));
        Assert.NotNull(api.Worker.NotBefore);
        Assert.Equal("credentialsRejected", factory.Services.GetRequiredService<FiscalSigningHealth>().Cause(configured: true));

        // RetryNow (the E2E switch, an Admin's refresh) drops the back-off.
        api.Cloud.Mode = FakeFiscalCloudMode.Ok;
        api.Worker.RetryNow();
        Assert.Null(api.Worker.NotBefore);
        Assert.False(await api.Worker.RunPassAsync(CancellationToken.None));
        Assert.Equal(1, await SignedAsync(factory, setup.RegisterId));
    }

    // ------------------------------------------------------------------ pacing

    [Fact]
    public async Task WhileMoreReceiptsWait_TheSignCallsAreSpacedByThePacing()
    {
        using var factory = NewFactory();
        var api = new FiscalApi(factory);
        var setup = await SeedAsync(factory);
        for (var i = 0; i < 3; i++)
        {
            await SellAsync(factory, setup);
        }

        var pacing = TimeSpan.FromSeconds(2.2);
        factory.Services.GetRequiredService<IOptions<FiscalSigningOptions>>().Value.Pacing = pacing;

        var pass = api.Worker.RunPassAsync(CancellationToken.None);
        while (!pass.IsCompleted)
        {
            factory.Time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(20);
        }

        await pass;
        var calls = api.Cloud.Calls.Where(call => call.Path == "sign").ToList();
        Assert.Equal(3, calls.Count);
        Assert.True(calls[1].At - calls[0].At >= pacing);
        Assert.True(calls[2].At - calls[1].At >= pacing);
        Assert.Equal(0, await PendingAsync(factory, setup.RegisterId));
    }

    // ------------------------------------------------------------------ not configured

    [Fact]
    public async Task WhenSigningIsNotConfigured_NothingIsSent_AndTheReceiptsStayPending()
    {
        using var factory = NewFactory(("Fiscal:Enabled", "false"));
        var api = new FiscalApi(factory);
        var setup = await SeedAsync(factory);
        await SellAsync(factory, setup);

        var blocked = await api.Worker.RunPassAsync(CancellationToken.None);

        Assert.False(blocked);
        Assert.Empty(api.Cloud.Calls);
        Assert.Equal(1, await PendingAsync(factory, setup.RegisterId));
        Assert.Equal("fiscalNotConfigured", factory.Services.GetRequiredService<FiscalSigningHealth>().Cause(configured: false));
    }

    // ------------------------------------------------------------------ recovery poll

    [Fact]
    public async Task TheBackgroundLoop_SignsOnTheSignal_AndRecoversOnThePollAfterTheBackoff()
    {
        using var factory = FiscalApi.NewE2EFactory(autoPrint: false);
        var api = new FiscalApi(factory);
        var setup = await SeedAsync(factory);
        api.Cloud.Mode = FakeFiscalCloudMode.Unreachable;

        // The recording commit signals the worker: it tries at once and backs off.
        await SellAsync(factory, setup);
        await WaitForAsync(() => Task.FromResult(api.Cloud.SignOperations.Count >= 1));
        await WaitForAsync(() => Task.FromResult(api.Worker.NotBefore is not null));
        Assert.Equal(1, await PendingAsync(factory, setup.RegisterId));

        // The cloud is back; nobody signals. The poll finds the pending receipt once the back-off is over.
        api.Cloud.Mode = FakeFiscalCloudMode.Ok;
        await WaitForAsync(async () => await SignedAsync(factory, setup.RegisterId) == 1, between: () => factory.Time.Advance(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, await PendingAsync(factory, setup.RegisterId));
    }

    [Fact]
    public async Task WithNothingPending_TheBackgroundLoopSendsNothing()
    {
        using var factory = FiscalApi.NewE2EFactory(autoPrint: false);
        var api = new FiscalApi(factory);
        _ = await SeedAsync(factory);

        for (var i = 0; i < 10; i++)
        {
            factory.Time.Advance(TimeSpan.FromSeconds(20));
            await Task.Delay(20);
        }

        Assert.Empty(api.Cloud.Calls);
    }
}
