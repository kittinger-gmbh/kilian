using Kilian.Api.CardTerminals;
using Kilian.Api.SumUp;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;

namespace Kilian.Api.UnitTests.CardTerminals;

/// <summary>The reader status of a terminal: SumUp's answer is cached, and a SumUp outage keeps the last good answer for 30 s (013 FR-011 / SC-006).</summary>
public sealed class CardTerminalStatusServiceTests
{
    private static readonly ReaderStatus Online = new("ONLINE", "IDLE", null, null, null, null);

    private static readonly CardTerminal Terminal = new() { Name = "Laden", ReaderId = "rdr_1", IsActive = true, MenuLockActive = true };

    [Fact]
    public async Task A_failed_call_keeps_the_last_good_status_for_30_seconds()
    {
        var (service, sumUp, clock) = Create();
        sumUp.Next = SumUpResult<ReaderStatus>.Ok(Online);
        Assert.Equal("ONLINE", (await service.ReaderAsync(Terminal, default)).Reader?.Status);

        sumUp.Next = Unreachable();
        clock.Advance(CardTerminalStatusService.CacheDuration);
        Assert.Equal("ONLINE", (await service.ReaderAsync(Terminal, default)).Reader?.Status);

        clock.Advance(CardTerminalStatusService.CacheDuration);
        Assert.Equal("ONLINE", (await service.ReaderAsync(Terminal, default)).Reader?.Status);
    }

    [Fact]
    public async Task The_last_good_status_is_dropped_after_30_seconds_of_failures()
    {
        var (service, sumUp, clock) = Create();
        sumUp.Next = SumUpResult<ReaderStatus>.Ok(Online);
        await service.ReaderAsync(Terminal, default);

        sumUp.Next = Unreachable();
        for (var i = 0; i < 3; i++)
        {
            clock.Advance(CardTerminalStatusService.CacheDuration);
            await service.ReaderAsync(Terminal, default);
        }

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Null((await service.ReaderAsync(Terminal, default)).Reader);
    }

    [Fact]
    public async Task A_failure_without_an_earlier_answer_is_unknown()
    {
        var (service, sumUp, _) = Create();
        sumUp.Next = Unreachable();
        Assert.Null((await service.ReaderAsync(Terminal, default)).Reader);
    }

    [Fact]
    public async Task An_answer_of_SumUp_is_not_softened()
    {
        var (service, sumUp, clock) = Create();
        sumUp.Next = SumUpResult<ReaderStatus>.Ok(Online);
        await service.ReaderAsync(Terminal, default);

        sumUp.Next = SumUpResult<ReaderStatus>.Fail(new SumUpFailure("terminalOffline", Unpaired: true));
        clock.Advance(CardTerminalStatusService.CacheDuration);
        var answer = await service.ReaderAsync(Terminal, default);
        Assert.Null(answer.Reader);
        Assert.True(answer.Unpaired);
    }

    [Fact]
    public async Task Forget_drops_the_last_good_status()
    {
        var (service, sumUp, clock) = Create();
        sumUp.Next = SumUpResult<ReaderStatus>.Ok(Online);
        await service.ReaderAsync(Terminal, default);

        service.Forget(Terminal.Id);
        sumUp.Next = Unreachable();
        Assert.Null((await service.ReaderAsync(Terminal, default)).Reader);
        _ = clock;
    }

    private static SumUpResult<ReaderStatus> Unreachable() => SumUpResult<ReaderStatus>.Fail(new SumUpFailure("serviceUnavailable"));

    private static (CardTerminalStatusService Service, StatusSumUp SumUp, ManualClock Clock) Create()
    {
        var clock = new ManualClock();
        var cache = new ClockedCache(clock);
        var sumUp = new StatusSumUp();
        // The reader status never reads the database.
        return (new CardTerminalStatusService(null!, sumUp, cache, clock), sumUp, clock);
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    /// <summary>Answers <see cref="ISumUpClient.GetStatusAsync"/> with <see cref="Next"/>; the other calls are not used here.</summary>
    private sealed class StatusSumUp : ISumUpClient
    {
        public SumUpResult<ReaderStatus> Next { get; set; } = SumUpResult<ReaderStatus>.Ok(Online);

        public Task<SumUpResult<ReaderStatus>> GetStatusAsync(string readerId, CancellationToken cancellationToken) => Task.FromResult(Next);

        public Task<SumUpResult<SumUpReader>> PairReaderAsync(string pairingCode, string name, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SumUpResult<bool>> RenameReaderAsync(string readerId, string name, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SumUpResult<bool>> DeleteReaderAsync(string readerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SumUpResult<bool>> SetMenuLockAsync(string readerId, string passcode, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SumUpResult<SumUpCheckout>> CreateCheckoutAsync(string readerId, CheckoutRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SumUpResult<SumUpCheckoutState>> GetCheckoutAsync(string readerId, string checkoutId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SumUpResult<bool>> TerminateAsync(string readerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SumUpResult<SumUpTransaction?>> FindTransactionAsync(string clientTransactionId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SumUpResult<bool>> RefundAsync(string transactionId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>A memory cache whose entries expire by the manual clock (relative expirations only, as the service uses them).</summary>
    private sealed class ClockedCache(TimeProvider time) : IMemoryCache
    {
        private readonly Dictionary<object, (object? Value, DateTimeOffset Expires)> _entries = [];

        public bool TryGetValue(object key, out object? value)
        {
            if (_entries.TryGetValue(key, out var entry) && entry.Expires > time.GetUtcNow())
            {
                value = entry.Value;
                return true;
            }

            value = null;
            return false;
        }

        public ICacheEntry CreateEntry(object key) => new Entry(key, (value, expires) => _entries[key] = (value, expires), time);

        public void Remove(object key) => _entries.Remove(key);

        public void Dispose()
        {
        }

        private sealed class Entry(object key, Action<object?, DateTimeOffset> commit, TimeProvider time) : ICacheEntry
        {
            public object Key { get; } = key;

            public object? Value { get; set; }

            public DateTimeOffset? AbsoluteExpiration { get; set; }

            public TimeSpan? AbsoluteExpirationRelativeToNow { get; set; }

            public TimeSpan? SlidingExpiration { get; set; }

            public IList<IChangeToken> ExpirationTokens { get; } = [];

            public IList<PostEvictionCallbackRegistration> PostEvictionCallbacks { get; } = [];

            public CacheItemPriority Priority { get; set; }

            public long? Size { get; set; }

            public void Dispose() => commit(Value, time.GetUtcNow() + (AbsoluteExpirationRelativeToNow ?? TimeSpan.MaxValue.Subtract(TimeSpan.FromDays(365 * 100))));
        }
    }
}
