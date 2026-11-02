using System.Collections.Concurrent;

namespace Kilian.LabelConnector.Tests;

internal sealed record PostedResult(Guid JobId, JobOutcome Outcome, JobFailureReason? Reason);

/// <summary>A scripted KILIAN. <see cref="Log"/> is shared with the other fakes to check the order of events.</summary>
internal sealed class FakeKilianJobClient(ConcurrentQueue<string> log, TimeProvider time) : IKilianJobClient
{
    private int _attempts;

    /// <summary>What a fetch returns. Null means 410.</summary>
    public Func<Guid, Task<LabelJobDocument?>> Fetch { get; set; } = _ => Task.FromResult<LabelJobDocument?>(TestDocuments.Single());

    /// <summary>The exception a post throws, by 1-based attempt number. Null means success.</summary>
    public Func<int, Exception?> PostFailure { get; set; } = _ => null;

    public ConcurrentQueue<Guid> Fetches { get; } = new();

    /// <summary>Successful posts only.</summary>
    public ConcurrentQueue<PostedResult> Posted { get; } = new();

    public ConcurrentQueue<DateTimeOffset> AttemptTimes { get; } = new();

    public int Attempts => Volatile.Read(ref _attempts);

    public async Task<LabelJobDocument?> FetchJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        Fetches.Enqueue(jobId);
        log.Enqueue($"fetch:{jobId}");
        return await Fetch(jobId);
    }

    public Task PostResultAsync(Guid jobId, JobOutcome outcome, JobFailureReason? reason, CancellationToken cancellationToken)
    {
        var attempt = Interlocked.Increment(ref _attempts);
        AttemptTimes.Enqueue(time.GetUtcNow());
        var failure = PostFailure(attempt);
        if (failure is not null)
        {
            return Task.FromException(failure);
        }

        Posted.Enqueue(new PostedResult(jobId, outcome, reason));
        log.Enqueue($"post:{jobId}");
        return Task.CompletedTask;
    }
}
