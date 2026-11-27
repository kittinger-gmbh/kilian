using System.Collections.Concurrent;
using System.Net;
using Kilian.LabelConnector.Tests;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kilian.LabelConnector;

public sealed class JobWorkerTests : IDisposable
{
    private readonly ConcurrentQueue<string> _log = new();
    private readonly ObservableTimeProvider _time = new();
    private readonly FakeKilianJobClient _client;
    private readonly FakeRawPrinter _printer;
    private readonly JobWorker _worker;
    private readonly CapturingLogger<JobWorker> _logger = new();
    private readonly CancellationTokenSource _cts = new();

    public JobWorkerTests()
    {
        _client = new FakeKilianJobClient(_log, _time);
        _printer = new FakeRawPrinter(_log);
        _worker = new JobWorker(_client, _printer, new PrinterProfile(), _time, _logger);
    }

    public void Dispose() => _cts.Cancel();

    private void Start() => _ = _worker.RunAsync(_cts.Token);

    /// <summary>Rings a job that is expected to be posted, and waits until it is.</summary>
    private async Task RunJobAsync(Guid jobId)
    {
        var before = _client.Posted.Count;
        _worker.Ring(jobId);
        await Eventually.TrueAsync(() => _client.Posted.Count > before, $"job {jobId} to be reported");
    }

    [Fact]
    public async Task A_sent_job_is_fetched_printed_and_reported()
    {
        var jobId = Guid.NewGuid();
        Start();

        await RunJobAsync(jobId);

        Assert.Equal(new PostedResult(jobId, JobOutcome.Sent, null), Assert.Single(_client.Posted));
        Assert.Equal($"KILIAN {jobId} 1", Assert.Single(_printer.DocumentNames));
        Assert.Equal(1, _printer.Ends);
    }

    [Fact]
    public async Task The_spooler_document_name_carries_the_job_id_and_the_sum_of_the_copies()
    {
        var jobId = Guid.NewGuid();
        _client.Fetch = _ => Task.FromResult<LabelJobDocument?>(TestDocuments.Of(
            new LabelJobEntry { Copies = 3, Image = Golden.Read(Golden.Ean13) },
            new LabelJobEntry { Copies = 4, Image = Golden.Read(Golden.Ean13) }));
        Start();

        await RunJobAsync(jobId);

        Assert.Equal($"KILIAN {jobId} 7", Assert.Single(_printer.DocumentNames));
    }

    [Fact]
    public async Task A_refused_assertion_on_the_fetch_logs_the_german_error_and_pauses_for_five_minutes()
    {
        var refused = Guid.NewGuid();
        var during = Guid.NewGuid();
        var after = Guid.NewGuid();
        _client.Fetch = id => id == refused
            ? Task.FromException<LabelJobDocument?>(new HttpRequestException("refused", null, HttpStatusCode.Forbidden))
            : Task.FromResult<LabelJobDocument?>(TestDocuments.Single());
        Start();

        _worker.Ring(refused);
        await Eventually.TrueAsync(() => _client.Fetches.Count == 1, "the refused fetch");
        await Eventually.TrueAsync(() => _logger.Entries.Any(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Error), "the error log");

        Assert.Contains(_logger.Entries, e => e.Level == Microsoft.Extensions.Logging.LogLevel.Error
            && e.Message.Contains("Zertifikat ist in KILIAN nicht für diesen Drucker hinterlegt", StringComparison.Ordinal));
        Assert.Empty(_client.Posted);

        // Four minutes later the calls are still paused: the job is skipped without a fetch.
        _time.Advance(TimeSpan.FromMinutes(4));
        _worker.Ring(during);
        await Task.Delay(200);
        Assert.Single(_client.Fetches);

        // After five minutes the worker calls KILIAN again.
        _time.Advance(TimeSpan.FromMinutes(1));
        await RunJobAsync(after);
        Assert.Equal(new PostedResult(after, JobOutcome.Sent, null), Assert.Single(_client.Posted));
        Assert.DoesNotContain(_client.Fetches, id => id == during);
    }

    [Fact]
    public async Task A_refused_assertion_on_the_result_logs_the_german_error_and_is_not_retried()
    {
        var jobId = Guid.NewGuid();
        _client.PostFailure = _ => new HttpRequestException("refused", null, HttpStatusCode.Forbidden);
        Start();

        _worker.Ring(jobId);
        await Eventually.TrueAsync(() => _client.Attempts == 1, "the result attempt");
        await Eventually.TrueAsync(() => _logger.Entries.Any(e => e.Message.Contains("Zertifikat ist in KILIAN nicht für diesen Drucker hinterlegt", StringComparison.Ordinal)), "the error log");
        await Task.Delay(200);

        Assert.Equal(1, _client.Attempts);
        Assert.Equal(0, _time.TimersCreated);
    }

    [Fact]
    public async Task Two_workers_for_two_printers_in_one_process_never_cross_jobs()
    {
        var otherLog = new ConcurrentQueue<string>();
        var otherClient = new FakeKilianJobClient(otherLog, _time);
        var otherPrinter = new FakeRawPrinter(otherLog);
        var other = new JobWorker(otherClient, otherPrinter, new PrinterProfile(), _time, NullLogger<JobWorker>.Instance);
        _ = other.RunAsync(_cts.Token);
        var forFirst = Guid.NewGuid();
        var forSecond = Guid.NewGuid();
        Start();

        _worker.Ring(forFirst);
        other.Ring(forSecond);
        await Eventually.TrueAsync(() => _client.Posted.Count == 1 && otherClient.Posted.Count == 1, "both workers to report");

        Assert.Equal(forFirst, Assert.Single(_client.Fetches));
        Assert.Equal(forSecond, Assert.Single(otherClient.Fetches));
        Assert.Equal($"KILIAN {forFirst} 1", Assert.Single(_printer.DocumentNames));
        Assert.Equal($"KILIAN {forSecond} 1", Assert.Single(otherPrinter.DocumentNames));
    }

    [Fact]
    public async Task A_doorbell_for_the_same_job_is_processed_once()
    {
        var jobId = Guid.NewGuid();
        var sentinel = Guid.NewGuid();
        Start();

        _worker.Ring(jobId);
        _worker.Ring(jobId);
        await RunJobAsync(sentinel);

        Assert.Single(_client.Fetches, id => id == jobId);
        Assert.Single(_client.Posted, r => r.JobId == jobId);
    }

    [Fact]
    public async Task Only_the_last_100_job_ids_are_remembered()
    {
        var ids = Enumerable.Range(0, JobWorker.DeduplicationWindow + 1).Select(_ => Guid.NewGuid()).ToArray();
        Start();

        foreach (var id in ids[..JobWorker.DeduplicationWindow])
        {
            await RunJobAsync(id);
        }

        // Still among the last 100: skipped without a fetch.
        _worker.Ring(ids[0]);
        // A 101st id pushes the first one out of the window.
        await RunJobAsync(ids[^1]);
        // Forgotten now, so it is fetched again.
        await RunJobAsync(ids[0]);

        Assert.Equal(2, _client.Fetches.Count(id => id == ids[0]));
    }

    [Fact]
    public async Task Jobs_run_one_at_a_time_in_arrival_order()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        Start();

        _worker.Ring(a);
        _worker.Ring(b);
        _worker.Ring(c);
        await Eventually.TrueAsync(() => _client.Posted.Count == 3, "all three jobs to be reported");

        // Writes and status checks are left out: their number depends on the encoder's output.
        var steps = _log.Where(e => !e.StartsWith("write", StringComparison.Ordinal) && !e.StartsWith("status", StringComparison.Ordinal)).ToArray();
        string[] expected =
        [
            $"fetch:{a}", "start", "end", $"post:{a}",
            $"fetch:{b}", "start", "end", $"post:{b}",
            $"fetch:{c}", "start", "end", $"post:{c}",
        ];
        Assert.Equal(expected, steps);
    }

    [Theory]
    [InlineData(PrinterStatusFlags.Offline, JobFailureReason.PrinterOffline)]
    [InlineData(PrinterStatusFlags.Paused, JobFailureReason.PrinterPaused)]
    [InlineData(PrinterStatusFlags.PaperOut, JobFailureReason.PaperOut)]
    [InlineData(PrinterStatusFlags.PaperProblem, JobFailureReason.PaperOut)]
    [InlineData(PrinterStatusFlags.Error, JobFailureReason.PrinterError)]
    [InlineData(PrinterStatusFlags.PaperJam, JobFailureReason.PrinterError)]
    [InlineData(PrinterStatusFlags.DoorOpen, JobFailureReason.PrinterError)]
    [InlineData(PrinterStatusFlags.NotAvailable, JobFailureReason.PrinterError)]
    public async Task A_bad_printer_status_fails_the_job_without_fetching_it(PrinterStatusFlags status, JobFailureReason reason)
    {
        var jobId = Guid.NewGuid();
        _printer.Status = status;
        Start();

        await RunJobAsync(jobId);

        Assert.Empty(_client.Fetches);
        Assert.Equal(new PostedResult(jobId, JobOutcome.Failed, reason), Assert.Single(_client.Posted));
        Assert.Empty(_printer.DocumentNames);
    }

    [Fact]
    public async Task Offline_takes_precedence_over_paused()
    {
        var jobId = Guid.NewGuid();
        _printer.Status = PrinterStatusFlags.Offline | PrinterStatusFlags.Paused;
        Start();

        await RunJobAsync(jobId);

        Assert.Equal(new PostedResult(jobId, JobOutcome.Failed, JobFailureReason.PrinterOffline), Assert.Single(_client.Posted));
    }

    [Fact]
    public async Task A_410_on_fetch_is_logged_and_nothing_is_reported()
    {
        var gone = Guid.NewGuid();
        var sentinel = Guid.NewGuid();
        _client.Fetch = id => Task.FromResult<LabelJobDocument?>(id == gone ? null : TestDocuments.Single());
        Start();

        _worker.Ring(gone);
        await RunJobAsync(sentinel);

        Assert.Equal(new PostedResult(sentinel, JobOutcome.Sent, null), Assert.Single(_client.Posted));
        Assert.Single(_printer.DocumentNames);
    }

    [Fact]
    public async Task A_fetch_error_reports_nothing()
    {
        var failing = Guid.NewGuid();
        var sentinel = Guid.NewGuid();
        _client.Fetch = id => id == failing
            ? Task.FromException<LabelJobDocument?>(new HttpRequestException("connection reset"))
            : Task.FromResult<LabelJobDocument?>(TestDocuments.Single());
        Start();

        _worker.Ring(failing);
        await RunJobAsync(sentinel);

        Assert.Equal(new PostedResult(sentinel, JobOutcome.Sent, null), Assert.Single(_client.Posted));
        Assert.Single(_printer.DocumentNames);
    }

    [Fact]
    public async Task A_format_mismatch_fails_with_printer_error_and_writes_nothing()
    {
        var jobId = Guid.NewGuid();
        _client.Fetch = _ => Task.FromResult<LabelJobDocument?>(TestDocuments.Single(dpi: 600));
        Start();

        await RunJobAsync(jobId);

        Assert.Equal(new PostedResult(jobId, JobOutcome.Failed, JobFailureReason.PrinterError), Assert.Single(_client.Posted));
        Assert.Equal(0, _printer.WriteCalls);
    }

    [Fact]
    public async Task An_error_before_the_first_byte_fails_with_printer_error()
    {
        var jobId = Guid.NewGuid();
        _printer.FailWriteOnCall = 1;
        Start();

        await RunJobAsync(jobId);

        Assert.Equal(new PostedResult(jobId, JobOutcome.Failed, JobFailureReason.PrinterError), Assert.Single(_client.Posted));
    }

    [Fact]
    public async Task An_error_after_the_first_byte_reports_nothing()
    {
        // Five copies make several 16 KB chunks, so the second write fails after the first one reached the spooler.
        var failing = Guid.NewGuid();
        var sentinel = Guid.NewGuid();
        _client.Fetch = id => Task.FromResult<LabelJobDocument?>(TestDocuments.Single(copies: id == failing ? 5 : 1));
        _printer.FailWriteOnCall = 2;
        Start();

        _worker.Ring(failing);
        await RunJobAsync(sentinel);

        Assert.Equal(new PostedResult(sentinel, JobOutcome.Sent, null), Assert.Single(_client.Posted));
        Assert.Equal(2, _printer.DocumentNames.Count);
    }

    [Fact]
    public async Task A_network_error_on_the_result_is_retried_once_after_2_seconds()
    {
        var jobId = Guid.NewGuid();
        _client.PostFailure = attempt => attempt == 1 ? new HttpRequestException("connection reset") : null;
        Start();

        _worker.Ring(jobId);
        await Eventually.TrueAsync(() => _client.Attempts == 1, "the first result attempt");
        await _time.WaitForTimerAsync();
        _time.Advance(JobWorker.ResultRetryDelay);

        await Eventually.TrueAsync(() => _client.Posted.Count == 1, "the retried result");
        Assert.Equal(2, _client.Attempts);
        var times = _client.AttemptTimes.ToArray();
        Assert.Equal(JobWorker.ResultRetryDelay, times[1] - times[0]);
    }

    [Fact]
    public async Task A_409_on_the_result_is_logged_and_not_retried()
    {
        var jobId = Guid.NewGuid();
        _client.PostFailure = _ => new HttpRequestException("conflict", null, HttpStatusCode.Conflict);
        Start();

        _worker.Ring(jobId);
        await Eventually.TrueAsync(() => _client.Attempts == 1, "the result attempt");
        await Task.Delay(200);

        Assert.Equal(1, _client.Attempts);
        Assert.Equal(0, _time.TimersCreated);
    }
}
