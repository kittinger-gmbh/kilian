using System.Collections.Concurrent;
using Kilian.LabelConnector.Tests;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kilian.LabelConnector;

public sealed class DoorbellListenerTests : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly ObservableTimeProvider _time = new();
    private readonly RecordingDoorbell _doorbell = new();

    public void Dispose() => _cts.Cancel();

    private static DoorbellFrame Text(string text) => new(true, text);

    private static DoorbellFrame Doorbell(Guid jobId) => Text($"{{\"jobId\":\"{jobId}\"}}");

    [Fact]
    public async Task A_valid_doorbell_frame_rings_the_worker()
    {
        var jobId = Guid.NewGuid();
        var transport = new FakeDoorbellTransport(_ => new ScriptedConnection([Doorbell(jobId)]));
        var listener = new DoorbellListener(transport, _doorbell, _time, NullLogger<DoorbellListener>.Instance);

        _ = listener.RunAsync(_cts.Token);

        await Eventually.TrueAsync(() => _doorbell.Rings.Count == 1, "the doorbell to ring");
        Assert.Equal(jobId, Assert.Single(_doorbell.Rings));
    }

    [Fact]
    public async Task Other_frames_are_ignored()
    {
        var jobId = Guid.NewGuid();
        var frames = new[]
        {
            new DoorbellFrame(false, null),
            Text("hello"),
            Text("{\"other\":true}"),
            Text("{\"jobId\":\"not-a-guid\"}"),
            Doorbell(jobId),
        };
        var transport = new FakeDoorbellTransport(_ => new ScriptedConnection(frames));
        var listener = new DoorbellListener(transport, _doorbell, _time, NullLogger<DoorbellListener>.Instance);

        _ = listener.RunAsync(_cts.Token);

        await Eventually.TrueAsync(() => _doorbell.Rings.Count >= 1, "the valid doorbell to ring");
        Assert.Equal(jobId, Assert.Single(_doorbell.Rings));
    }

    [Fact]
    public async Task A_clearQueue_frame_rings_the_worker_with_the_command_id()
    {
        var commandId = Guid.NewGuid();
        var jobId = Guid.NewGuid();
        var frames = new[]
        {
            Text($"{{\"commandId\":\"{commandId}\",\"command\":\"clearQueue\"}}"),
            Text($"{{\"commandId\":\"{Guid.NewGuid()}\",\"command\":\"reboot\"}}"),
            Text("{\"commandId\":\"not-a-guid\",\"command\":\"clearQueue\"}"),
            Text($"{{\"commandId\":\"{Guid.NewGuid()}\"}}"),
            Doorbell(jobId),
        };
        var transport = new FakeDoorbellTransport(_ => new ScriptedConnection(frames));
        var listener = new DoorbellListener(transport, _doorbell, _time, NullLogger<DoorbellListener>.Instance);

        _ = listener.RunAsync(_cts.Token);

        await Eventually.TrueAsync(() => _doorbell.Rings.Count == 1, "the job doorbell to ring");
        Assert.Equal(commandId, Assert.Single(_doorbell.Commands));
        Assert.Equal(jobId, Assert.Single(_doorbell.Rings));
    }

    [Fact]
    public void Back_off_is_1_2_4_and_so_on_up_to_60_seconds()
    {
        var delays = Enumerable.Range(0, 9).Select(i => (int)DoorbellListener.BackoffFor(i).TotalSeconds).ToArray();

        Assert.Equal(new[] { 1, 2, 4, 8, 16, 32, 60, 60, 60 }, delays);
    }

    [Fact]
    public async Task A_closed_connection_reconnects_after_back_off_and_negotiates_again()
    {
        // Every connection closes at once, so the listener waits 1, 2, 4 … 60 s between negotiations.
        var transport = new FakeDoorbellTransport(_ => new ScriptedConnection([]));
        var listener = new DoorbellListener(transport, _doorbell, _time, NullLogger<DoorbellListener>.Instance);
        int[] expectedSeconds = [1, 2, 4, 8, 16, 32, 60, 60];

        _ = listener.RunAsync(_cts.Token);
        await Eventually.TrueAsync(() => transport.Negotiations == 1, "the first negotiation");

        for (var i = 0; i < expectedSeconds.Length; i++)
        {
            await _time.WaitForTimerAsync();
            _time.Advance(TimeSpan.FromSeconds(expectedSeconds[i]) - TimeSpan.FromMilliseconds(1));
            Assert.Equal(i + 1, transport.Negotiations);

            _time.Advance(TimeSpan.FromMilliseconds(1));
            await Eventually.TrueAsync(() => transport.Negotiations == i + 2, $"negotiation {i + 2} after {expectedSeconds[i]} s");
        }
    }

    [Fact]
    public async Task A_socket_error_is_handled_like_a_close()
    {
        var transport = new FakeDoorbellTransport(attempt => attempt == 1
            ? new ScriptedConnection([], new IOException("connection reset"))
            : new ScriptedConnection([]));
        var listener = new DoorbellListener(transport, _doorbell, _time, NullLogger<DoorbellListener>.Instance);

        _ = listener.RunAsync(_cts.Token);
        await _time.WaitForTimerAsync();
        _time.Advance(TimeSpan.FromSeconds(1));

        await Eventually.TrueAsync(() => transport.Negotiations == 2, "a new negotiation after the error and 1 s");
    }

    [Fact]
    public async Task Every_connect_tells_the_state_reporter()
    {
        var reporter = new CountingReporter();
        var transport = new FakeDoorbellTransport(_ => new ScriptedConnection([]));
        var listener = new DoorbellListener(transport, _doorbell, _time, NullLogger<DoorbellListener>.Instance, reporter);

        _ = listener.RunAsync(_cts.Token);
        await Eventually.TrueAsync(() => reporter.Connects == 1, "the first connect to be reported");
        await _time.WaitForTimerAsync();
        _time.Advance(TimeSpan.FromSeconds(1));

        await Eventually.TrueAsync(() => reporter.Connects == 2, "the reconnect to be reported");
    }

    [Fact]
    public async Task A_failed_negotiation_does_not_tell_the_state_reporter()
    {
        var reporter = new CountingReporter();
        var transport = new FakeDoorbellTransport(_ => throw new HttpRequestException("refused"));
        var listener = new DoorbellListener(transport, _doorbell, _time, NullLogger<DoorbellListener>.Instance, reporter);

        _ = listener.RunAsync(_cts.Token);
        await Eventually.TrueAsync(() => transport.Negotiations == 1, "the negotiation");

        Assert.Equal(0, reporter.Connects);
    }

    private sealed class CountingReporter : IStateReporter
    {
        private int _connects;

        public int Connects => Volatile.Read(ref _connects);

        public void OnConnected() => Interlocked.Increment(ref _connects);

        public void RequestReport()
        {
        }
    }
}
