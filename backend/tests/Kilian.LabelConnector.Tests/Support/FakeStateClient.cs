using System.Collections.Concurrent;

namespace Kilian.LabelConnector.Tests;

/// <summary>Records the state reports; <see cref="Failure"/> makes the next calls throw (a failed send).</summary>
internal sealed class FakeStateClient : IKilianStateClient
{
    public ConcurrentQueue<StateReport> Reports { get; } = new();

    public int Attempts { get; private set; }

    public Exception? Failure { get; set; }

    public Task PutStateAsync(StateReport report, CancellationToken cancellationToken)
    {
        Attempts++;
        if (Failure is { } failure)
        {
            throw failure;
        }

        Reports.Enqueue(report);
        return Task.CompletedTask;
    }
}

/// <summary>Counts the forced reports a worker asks for (<see cref="IStateReporter.RequestReport"/>).</summary>
internal sealed class RecordingStateReporter : IStateReporter
{
    private int _requests;

    public int Requests => Volatile.Read(ref _requests);

    public void OnConnected()
    {
    }

    public void RequestReport() => Interlocked.Increment(ref _requests);
}
