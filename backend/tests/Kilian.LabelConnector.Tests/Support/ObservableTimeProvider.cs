using Microsoft.Extensions.Time.Testing;

namespace Kilian.LabelConnector.Tests;

/// <summary>
/// A fake clock that counts the timers created. A test waits for a timer before it advances time, so the advance is never
/// applied before the code under test is waiting.
/// </summary>
internal sealed class ObservableTimeProvider : TimeProvider
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.Zero));
    private readonly SemaphoreSlim _timerCreated = new(0);
    private int _timersCreated;

    public int TimersCreated => Volatile.Read(ref _timersCreated);

    public override DateTimeOffset GetUtcNow() => _clock.GetUtcNow();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Interlocked.Increment(ref _timersCreated);
        var timer = _clock.CreateTimer(callback, state, dueTime, period);
        _timerCreated.Release();
        return timer;
    }

    public void Advance(TimeSpan amount) => _clock.Advance(amount);

    /// <summary>Completes when the next timer is created; fails after five seconds.</summary>
    public async Task WaitForTimerAsync()
    {
        if (!await _timerCreated.WaitAsync(TimeSpan.FromSeconds(5)))
        {
            throw new TimeoutException("No timer was created.");
        }
    }
}
