using System.Collections.Concurrent;
using System.Net;
using Kilian.LabelConnector.Tests;
using Microsoft.Extensions.Logging;

namespace Kilian.LabelConnector;

/// <summary>
/// The <c>clearQueue</c> command in the worker (T074; contracts/connector.md, "Worker"): processed in the job loop after a running job,
/// deletes only KILIAN's jobs of the service account, reports done with counts and then asks for a state report.
/// </summary>
public sealed class ClearQueueTests : IDisposable
{
    private const string Account = "KilianPrinter_0193";
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);

    private readonly ConcurrentQueue<string> _log = new();
    private readonly ObservableTimeProvider _time = new();
    private readonly FakeKilianJobClient _client;
    private readonly FakeSpooler _spooler;
    private readonly RecordingStateReporter _state = new();
    private readonly CapturingLogger<JobWorker> _logger = new();
    private readonly JobWorker _worker;
    private readonly CancellationTokenSource _cts = new();

    public ClearQueueTests()
    {
        _client = new FakeKilianJobClient(_log, _time);
        _spooler = new FakeSpooler(_log);
        _worker = new JobWorker(_client, _spooler, new PrinterProfile(), _time, _logger, _state, Account);
    }

    public void Dispose() => _cts.Cancel();

    private void Start() => _ = _worker.RunAsync(_cts.Token);

    private static SpoolerJob Job(int id, string document, string user = Account, int minute = 0) => new(id, document, user, T0.AddMinutes(minute), 0);

    private async Task<PostedCommand> RunCommandAsync(Guid commandId)
    {
        var before = _client.PostedCommands.Count;
        _worker.RingCommand(commandId);
        await Eventually.TrueAsync(() => _client.PostedCommands.Count > before, $"command {commandId} to be reported");
        return _client.PostedCommands.Last();
    }

    [Fact]
    public async Task Only_KILIAN_jobs_of_the_service_account_are_deleted_and_counted()
    {
        _spooler.Jobs.Add(Job(1, $"KILIAN {Guid.NewGuid()} 24"));
        _spooler.Jobs.Add(Job(2, "Rechnung.pdf"));
        _spooler.Jobs.Add(Job(3, $"KILIAN {Guid.NewGuid()} 3", minute: 1));
        _spooler.Jobs.Add(Job(4, $"KILIAN {Guid.NewGuid()} 8", user: "someone"));
        _spooler.Jobs.Add(Job(5, "KILIAN broken", minute: 2));
        var commandId = Guid.NewGuid();
        Start();

        var posted = await RunCommandAsync(commandId);

        Assert.Equal(new PostedCommand(commandId, CommandResult.Done(3, 27)), posted);
        Assert.Equal([1, 3, 5], _spooler.DeletedJobIds.OrderBy(id => id));
        Assert.Equal([2, 4], _spooler.Jobs.Select(job => job.Id).OrderBy(id => id));
    }

    [Fact]
    public async Task Receipt_documents_are_deleted_and_counted_as_jobs_but_not_as_labels()
    {
        _spooler.Jobs.Add(Job(1, $"KILIAN {Guid.NewGuid()} B 2026-0000042 Kassa 1"));
        _spooler.Jobs.Add(Job(2, $"KILIAN {Guid.NewGuid()} B 2026-0000043 Kassa 1", minute: 1));
        _spooler.Jobs.Add(Job(3, $"KILIAN {Guid.NewGuid()} B 2026-0000044 Kassa 1", user: "someone", minute: 2));
        var commandId = Guid.NewGuid();
        Start();

        var posted = await RunCommandAsync(commandId);

        Assert.Equal(new PostedCommand(commandId, CommandResult.Done(2, 0)), posted);
        Assert.Equal([1, 2], _spooler.DeletedJobIds.OrderBy(id => id));
        Assert.Equal([3], _spooler.Jobs.Select(job => job.Id));
    }

    [Fact]
    public async Task An_empty_queue_reports_done_with_zero()
    {
        Start();

        var posted = await RunCommandAsync(Guid.NewGuid());

        Assert.Equal(CommandResult.Done(0, 0), posted.Result);
        Assert.Empty(_spooler.DeletedJobIds);
    }

    [Fact]
    public async Task After_the_result_a_state_report_is_requested()
    {
        _spooler.Jobs.Add(Job(1, $"KILIAN {Guid.NewGuid()} 2"));
        Start();

        await RunCommandAsync(Guid.NewGuid());

        await Eventually.TrueAsync(() => _state.Requests == 1, "the forced state report");
        var lines = _log.ToArray();
        Assert.True(Array.FindIndex(lines, l => l.StartsWith("command:", StringComparison.Ordinal)) > Array.FindIndex(lines, l => l.StartsWith("delete:", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_queue_that_cannot_be_opened_reports_failed_and_still_requests_a_state_report()
    {
        _spooler.EnumFailure = new InvalidOperationException("queue not found");
        Start();

        var posted = await RunCommandAsync(Guid.NewGuid());

        Assert.Equal(CommandResult.Failed, posted.Result);
        await Eventually.TrueAsync(() => _state.Requests == 1, "the forced state report");
    }

    [Fact]
    public async Task Jobs_that_vanish_meanwhile_are_not_errors_and_are_not_counted()
    {
        _spooler.Jobs.Add(Job(1, $"KILIAN {Guid.NewGuid()} 5"));
        _spooler.Jobs.Add(Job(2, $"KILIAN {Guid.NewGuid()} 7", minute: 1));
        _spooler.AfterEnumJobs = () => _spooler.Jobs.RemoveAll(job => job.Id == 1);
        Start();

        var posted = await RunCommandAsync(Guid.NewGuid());

        Assert.Equal(CommandResult.Done(1, 7), posted.Result);
        Assert.Equal([1, 2], _spooler.DeletedJobIds.OrderBy(id => id));
    }

    [Fact]
    public async Task A_duplicate_command_id_is_skipped()
    {
        _spooler.Jobs.Add(Job(1, $"KILIAN {Guid.NewGuid()} 2"));
        var commandId = Guid.NewGuid();
        Start();
        await RunCommandAsync(commandId);

        _spooler.Jobs.Add(Job(2, $"KILIAN {Guid.NewGuid()} 2"));
        _worker.RingCommand(commandId);
        await RunCommandAsync(Guid.NewGuid());

        Assert.Equal(2, _client.PostedCommands.Count);
        Assert.Equal([1, 2], _spooler.DeletedJobIds.OrderBy(id => id));
        Assert.DoesNotContain(_client.PostedCommands, c => c.CommandId == commandId && c.Result.RemovedJobs == 1 && _client.PostedCommands.Count(x => x.CommandId == commandId) > 1);
    }

    [Fact]
    public async Task The_deduplication_is_shared_between_jobs_and_commands()
    {
        var id = Guid.NewGuid();
        Start();
        _worker.Ring(id);
        await Eventually.TrueAsync(() => _client.Posted.Count == 1, "the job to be reported");

        _worker.RingCommand(id);
        await Task.Delay(200);

        Assert.Empty(_client.PostedCommands);
    }

    [Fact]
    public async Task A_command_waits_for_the_running_job_and_runs_after_it()
    {
        var jobId = Guid.NewGuid();
        var commandId = Guid.NewGuid();
        var release = new TaskCompletionSource<LabelJobDocument?>();
        _client.Fetch = _ => release.Task;
        _spooler.Jobs.Add(Job(1, $"KILIAN {Guid.NewGuid()} 2"));
        Start();

        _worker.Ring(jobId);
        await Eventually.TrueAsync(() => _client.Fetches.Count == 1, "the job to be fetched");
        _worker.RingCommand(commandId);
        await Task.Delay(200);
        Assert.Empty(_spooler.DeletedJobIds);
        Assert.Empty(_client.PostedCommands);

        release.SetResult(TestDocuments.Single());
        await Eventually.TrueAsync(() => _client.PostedCommands.Count == 1, "the command to be reported");

        var lines = _log.ToArray();
        Assert.True(Array.IndexOf(lines, $"post:{jobId}") < Array.IndexOf(lines, $"command:{commandId}"));
        Assert.Equal([1], _spooler.DeletedJobIds);
    }

    [Fact]
    public async Task A_network_error_on_the_result_is_retried_once_after_two_seconds()
    {
        _client.CommandPostFailure = attempt => attempt == 1 ? new HttpRequestException("network down") : null;
        Start();
        var commandId = Guid.NewGuid();
        _worker.RingCommand(commandId);
        await Eventually.TrueAsync(() => _client.CommandAttempts == 1, "the first attempt");
        await _time.WaitForTimerAsync();

        _time.Advance(JobWorker.ResultRetryDelay);

        await Eventually.TrueAsync(() => _client.PostedCommands.Count == 1, "the retry");
        Assert.Equal(2, _client.CommandAttempts);
    }

    [Fact]
    public async Task A_409_on_the_result_is_not_retried_and_the_loop_goes_on()
    {
        _client.CommandPostFailure = _ => new HttpRequestException("expired", null, HttpStatusCode.Conflict);
        Start();
        _worker.RingCommand(Guid.NewGuid());
        await Eventually.TrueAsync(() => _client.CommandAttempts == 1, "the post");

        await Task.Delay(100);
        Assert.Equal(1, _client.CommandAttempts);
        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Error);
        await Eventually.TrueAsync(() => _state.Requests == 1, "the forced state report");

        _client.CommandPostFailure = _ => null;
        await RunCommandAsync(Guid.NewGuid());
    }

    [Fact]
    public async Task A_refused_assertion_on_the_result_pauses_the_calls()
    {
        _client.CommandPostFailure = _ => new HttpRequestException("refused", null, HttpStatusCode.Forbidden);
        Start();
        _worker.RingCommand(Guid.NewGuid());
        await Eventually.TrueAsync(() => _client.CommandAttempts == 1, "the post");
        await Eventually.TrueAsync(() => _logger.Entries.Any(e => e.Message.Contains(JobWorker.AssertionRefusedMessage, StringComparison.Ordinal)), "the error log");

        _worker.RingCommand(Guid.NewGuid());
        await Task.Delay(200);

        Assert.Equal(1, _client.CommandAttempts);
    }

    [Fact]
    public async Task The_handled_command_is_logged_with_id_outcome_and_counts()
    {
        _spooler.Jobs.Add(Job(1, $"KILIAN {Guid.NewGuid()} 6"));
        var commandId = Guid.NewGuid();
        Start();

        await RunCommandAsync(commandId);

        Assert.Contains(_logger.Entries, e => e.Level == LogLevel.Information
            && e.Message.Contains(commandId.ToString(), StringComparison.Ordinal)
            && e.Message.Contains("done", StringComparison.OrdinalIgnoreCase)
            && e.Message.Contains('6'));
    }
}
