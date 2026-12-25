using Kilian.LabelConnector.Tests;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kilian.LabelConnector;

/// <summary>The state reporter (T035 status part, T074 queue part; contracts/connector.md, "State reporting").</summary>
public sealed class StateReporterTests : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly ObservableTimeProvider _time = new();
    private readonly FakeSpooler _spooler = new();
    private readonly FakeStateClient _client = new();

    public void Dispose() => _cts.Cancel();

    private const string Account = "KilianPrinter_0193";

    private StateReporter Reporter() => new(_spooler, _client, _time, NullLogger<StateReporter>.Instance, Account);

    public static TheoryData<PrinterStatusFlags, uint, ReportedStatus, string?> Table => new()
    {
        { PrinterStatusFlags.None, 0u, ReportedStatus.Ready, null },
        { PrinterStatusFlags.Busy | PrinterStatusFlags.Printing, 0u, ReportedStatus.Ready, null },
        { PrinterStatusFlags.Offline, 0u, ReportedStatus.SwitchedOff, null },
        { PrinterStatusFlags.NotAvailable, 0u, ReportedStatus.SwitchedOff, null },
        { PrinterStatusFlags.ServerUnknown, 0u, ReportedStatus.SwitchedOff, null },
        { PrinterStatusFlags.None, PrinterAttributes.WorkOffline, ReportedStatus.SwitchedOff, null },
        { PrinterStatusFlags.Paused, 0u, ReportedStatus.Paused, null },
        { PrinterStatusFlags.PaperOut, 0u, ReportedStatus.NoLabels, null },
        { PrinterStatusFlags.PaperProblem, 0u, ReportedStatus.NoLabels, null },
        { PrinterStatusFlags.PaperJam, 0u, ReportedStatus.Error, "Papierstau" },
        { PrinterStatusFlags.DoorOpen, 0u, ReportedStatus.Error, "Tür offen" },
        { PrinterStatusFlags.UserIntervention, 0u, ReportedStatus.Error, "Eingriff am Drucker nötig" },
        { PrinterStatusFlags.Error, 0u, ReportedStatus.Error, "Druckerfehler" },
        { PrinterStatusFlags.PaperJam | PrinterStatusFlags.DoorOpen, 0u, ReportedStatus.Error, "Papierstau, Tür offen" },

        // The first match wins: offline beats paused, paused beats paper out, paper out beats error.
        { PrinterStatusFlags.Offline | PrinterStatusFlags.Paused | PrinterStatusFlags.PaperOut | PrinterStatusFlags.Error, 0u, ReportedStatus.SwitchedOff, null },
        { PrinterStatusFlags.Paused | PrinterStatusFlags.PaperOut | PrinterStatusFlags.Error, 0u, ReportedStatus.Paused, null },
        { PrinterStatusFlags.PaperOut | PrinterStatusFlags.Error, 0u, ReportedStatus.NoLabels, null },
        { PrinterStatusFlags.Paused, PrinterAttributes.WorkOffline, ReportedStatus.SwitchedOff, null },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void The_spooler_status_maps_to_the_reported_status(PrinterStatusFlags flags, uint attributes, ReportedStatus status, string? message)
    {
        var report = PrinterStateMapper.Map(flags, attributes);

        Assert.Equal(status, report.Status);
        Assert.Equal(message, report.Message);
        Assert.Empty(report.Queue);
    }

    [Fact]
    public async Task A_queue_that_cannot_be_found_is_switched_off()
    {
        // The Windows printer reports Offline for a queue it cannot open (WinspoolRawPrinter.GetStatus).
        _spooler.Status = PrinterStatusFlags.Offline;
        var reporter = Reporter();

        await reporter.TickAsync(CancellationToken.None);

        Assert.Equal(ReportedStatus.SwitchedOff, Assert.Single(_client.Reports).Status);
    }

    [Fact]
    public async Task The_first_tick_sends_the_report()
    {
        var reporter = Reporter();

        await reporter.TickAsync(CancellationToken.None);

        Assert.Equal(StateReport.Of(ReportedStatus.Ready), Assert.Single(_client.Reports));
    }

    [Fact]
    public async Task An_unchanged_status_is_not_sent_again()
    {
        var reporter = Reporter();

        await reporter.TickAsync(CancellationToken.None);
        await reporter.TickAsync(CancellationToken.None);
        await reporter.TickAsync(CancellationToken.None);

        Assert.Single(_client.Reports);
    }

    [Fact]
    public async Task A_changed_status_is_sent()
    {
        var reporter = Reporter();
        await reporter.TickAsync(CancellationToken.None);

        _spooler.Status = PrinterStatusFlags.PaperOut;
        await reporter.TickAsync(CancellationToken.None);

        Assert.Equal([ReportedStatus.Ready, ReportedStatus.NoLabels], _client.Reports.Select(r => r.Status));
    }

    [Fact]
    public async Task A_changed_error_message_is_sent()
    {
        var reporter = Reporter();
        _spooler.Status = PrinterStatusFlags.PaperJam;
        await reporter.TickAsync(CancellationToken.None);

        _spooler.Status = PrinterStatusFlags.DoorOpen;
        await reporter.TickAsync(CancellationToken.None);

        Assert.Equal(["Papierstau", "Tür offen"], _client.Reports.Select(r => r.Message));
    }

    [Fact]
    public async Task After_a_connect_the_next_tick_sends_even_when_nothing_changed()
    {
        var reporter = Reporter();
        await reporter.TickAsync(CancellationToken.None);

        reporter.OnConnected();
        await reporter.TickAsync(CancellationToken.None);
        await reporter.TickAsync(CancellationToken.None);

        Assert.Equal(2, _client.Reports.Count);
    }

    [Fact]
    public async Task A_failed_send_is_retried_on_the_next_tick_and_then_not_repeated()
    {
        var reporter = Reporter();
        _client.Failure = new HttpRequestException("network down");

        await reporter.TickAsync(CancellationToken.None);
        await reporter.TickAsync(CancellationToken.None);
        Assert.Equal(2, _client.Attempts);
        Assert.Empty(_client.Reports);

        _client.Failure = null;
        await reporter.TickAsync(CancellationToken.None);
        await reporter.TickAsync(CancellationToken.None);

        Assert.Equal(3, _client.Attempts);
        Assert.Single(_client.Reports);
    }

    [Fact]
    public async Task A_failed_forced_send_stays_forced()
    {
        var reporter = Reporter();
        await reporter.TickAsync(CancellationToken.None);
        reporter.OnConnected();
        _client.Failure = new HttpRequestException("network down");
        await reporter.TickAsync(CancellationToken.None);

        _client.Failure = null;
        await reporter.TickAsync(CancellationToken.None);

        Assert.Equal(2, _client.Reports.Count);
    }

    [Fact]
    public async Task A_refused_assertion_pauses_reporting_for_five_minutes()
    {
        var reporter = Reporter();
        _client.Failure = new HttpRequestException("refused", null, System.Net.HttpStatusCode.Forbidden);
        await reporter.TickAsync(CancellationToken.None);
        Assert.Equal(1, _client.Attempts);

        _client.Failure = null;
        _time.Advance(TimeSpan.FromMinutes(4));
        await reporter.TickAsync(CancellationToken.None);
        Assert.Equal(1, _client.Attempts);

        _time.Advance(TimeSpan.FromMinutes(1));
        await reporter.TickAsync(CancellationToken.None);
        Assert.Single(_client.Reports);
    }

    [Fact]
    public async Task A_spooler_that_throws_skips_the_tick()
    {
        var reporter = new StateReporter(new ThrowingPrinter(), _client, _time, NullLogger<StateReporter>.Instance);

        await reporter.TickAsync(CancellationToken.None);

        Assert.Equal(0, _client.Attempts);
    }

    [Fact]
    public async Task Run_ticks_every_two_seconds()
    {
        var reporter = Reporter();
        _ = reporter.RunAsync(_cts.Token);
        await Eventually.TrueAsync(() => _client.Reports.Count == 1, "the first report at once");
        await _time.WaitForTimerAsync();

        _spooler.Status = PrinterStatusFlags.Paused;
        _time.Advance(TimeSpan.FromMilliseconds(1999));
        await Task.Delay(50);
        Assert.Single(_client.Reports);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        await Eventually.TrueAsync(() => _client.Reports.Count == 2, "the report 2 s after the first");
        Assert.Equal(ReportedStatus.Paused, _client.Reports.Last().Status);
    }

    // ------------------------------------------------------------------ the queue (T074)

    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);

    private static SpoolerJob Job(int id, string document, string user = Account, int minute = 0, uint status = 0) =>
        new(id, document, user, T0.AddMinutes(minute), status);

    [Fact]
    public async Task The_queue_lists_only_KILIAN_documents_of_the_service_account_oldest_first()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        _spooler.Jobs.Add(Job(3, $"KILIAN {b} 5", minute: 9));
        _spooler.Jobs.Add(Job(4, "Rechnung.pdf", minute: 1));
        _spooler.Jobs.Add(Job(5, $"KILIAN {Guid.NewGuid()} 9", user: "someone", minute: 2));
        _spooler.Jobs.Add(Job(6, $"kilian {Guid.NewGuid()} 9", minute: 3));
        _spooler.Jobs.Add(Job(7, $"KILIAN {a} 24", minute: 4));
        var reporter = Reporter();

        await reporter.TickAsync(CancellationToken.None);

        var report = Assert.Single(_client.Reports);
        Assert.Equal([new QueueEntry(T0.AddMinutes(4), 24, "waiting"), new QueueEntry(T0.AddMinutes(9), 5, "waiting")], report.Queue);
        Assert.Equal(0, report.QueueMore);
    }

    [Theory]
    [InlineData("KILIANPC\\KilianPrinter_0193")]
    [InlineData("kilianprinter_0193")]
    public async Task The_service_account_matches_without_domain_and_ignoring_case(string user)
    {
        _spooler.Jobs.Add(Job(1, $"KILIAN {Guid.NewGuid()} 2", user: user));
        var reporter = Reporter();

        await reporter.TickAsync(CancellationToken.None);

        Assert.Single(Assert.Single(_client.Reports).Queue);
    }

    [Theory]
    [InlineData(0u, "waiting")]
    [InlineData(SpoolerJobStatus.Spooling, "waiting")]
    [InlineData(SpoolerJobStatus.Paused, "waiting")]
    [InlineData(SpoolerJobStatus.Printing, "printing")]
    [InlineData(SpoolerJobStatus.Error, "error")]
    [InlineData(SpoolerJobStatus.Offline, "error")]
    [InlineData(SpoolerJobStatus.PaperOut, "error")]
    [InlineData(SpoolerJobStatus.BlockedDevQ, "error")]
    [InlineData(SpoolerJobStatus.UserIntervention, "error")]
    [InlineData(SpoolerJobStatus.Printing | SpoolerJobStatus.Error, "error")]
    public async Task The_job_status_maps_to_the_queue_state(uint status, string state)
    {
        _spooler.Jobs.Add(Job(1, $"KILIAN {Guid.NewGuid()} 2", status: status));
        var reporter = Reporter();

        await reporter.TickAsync(CancellationToken.None);

        Assert.Equal(state, Assert.Single(Assert.Single(_client.Reports).Queue).State);
    }

    [Theory]
    [InlineData("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 24", 24)]
    [InlineData("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01", 0)]
    [InlineData("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 viele", 0)]
    [InlineData("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 -3", 0)]
    [InlineData("KILIAN ", 0)]
    public void The_label_count_comes_from_the_document_name_and_is_0_when_unparsable(string document, int count)
    {
        Assert.Equal(count, KilianJobs.LabelCount(document));
    }

    [Fact]
    public async Task An_unparsable_label_count_is_reported_as_1_because_the_contract_minimum_is_1()
    {
        _spooler.Jobs.Add(Job(1, "KILIAN broken"));
        var reporter = Reporter();

        await reporter.TickAsync(CancellationToken.None);

        Assert.Equal(1, Assert.Single(Assert.Single(_client.Reports).Queue).LabelCount);
    }

    [Fact]
    public async Task A_receipt_document_is_reported_as_a_receipt_entry_without_label_count()
    {
        _spooler.Jobs.Add(Job(1, $"KILIAN {Guid.NewGuid()} B 2026-0000042 Kassa 1", minute: 1));
        _spooler.Jobs.Add(Job(2, $"KILIAN {Guid.NewGuid()} 4", minute: 2));
        var reporter = Reporter();

        await reporter.TickAsync(CancellationToken.None);

        var queue = Assert.Single(_client.Reports).Queue;
        Assert.Equal(new QueueEntry(T0.AddMinutes(1), null, "waiting", "Beleg 2026-0000042 \u2013 Kassa 1"), queue[0]);
        Assert.Equal(new QueueEntry(T0.AddMinutes(2), 4, "waiting"), queue[1]);
    }

    [Theory]
    [InlineData("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 B 2026-0000042 Kassa 1", "Beleg 2026-0000042 \u2013 Kassa 1")]
    [InlineData("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 B 2026-0000042 Kassa Theke  links", "Beleg 2026-0000042 \u2013 Kassa Theke links")]
    [InlineData("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 B 2026-0000042", "Beleg 2026-0000042")]
    [InlineData("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 T 2026-12-04 Kassa 1", "Tagesbericht 04.12.2026 – Kassa 1")]
    [InlineData("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 T 2026-12-04", "Tagesbericht 04.12.2026")]
    [InlineData("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 B", null)]
    [InlineData("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 5", null)]
    [InlineData("KILIAN broken", null)]
    public void The_receipt_text_comes_from_the_document_name_and_is_null_for_other_names(string document, string? receipt)
    {
        Assert.Equal(receipt, KilianJobs.Receipt(document));
    }

    [Fact]
    public void A_receipt_document_has_no_label_count()
    {
        Assert.Equal(0, KilianJobs.LabelCount("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 B 2026-0000042 Kassa 1"));
    }

    [Fact]
    public async Task At_most_50_entries_are_sent_and_the_rest_is_counted()
    {
        for (var i = 0; i < 53; i++)
        {
            _spooler.Jobs.Add(Job(i + 1, $"KILIAN {Guid.NewGuid()} 1", minute: 52 - i));
        }

        var reporter = Reporter();

        await reporter.TickAsync(CancellationToken.None);

        var report = Assert.Single(_client.Reports);
        Assert.Equal(50, report.Queue.Count);
        Assert.Equal(3, report.QueueMore);
        Assert.Equal(T0, report.Queue[0].HandedOverAt);
        Assert.Equal(T0.AddMinutes(49), report.Queue[49].HandedOverAt);
    }

    [Fact]
    public async Task A_queue_change_triggers_a_report_and_an_unchanged_queue_does_not()
    {
        var reporter = Reporter();
        await reporter.TickAsync(CancellationToken.None);
        await reporter.TickAsync(CancellationToken.None);
        Assert.Single(_client.Reports);

        _spooler.Jobs.Add(Job(1, $"KILIAN {Guid.NewGuid()} 4"));
        await reporter.TickAsync(CancellationToken.None);
        await reporter.TickAsync(CancellationToken.None);
        Assert.Equal(2, _client.Reports.Count);

        _spooler.Jobs[0] = _spooler.Jobs[0] with { Status = SpoolerJobStatus.Printing };
        await reporter.TickAsync(CancellationToken.None);
        Assert.Equal(3, _client.Reports.Count);

        _spooler.Jobs.Clear();
        await reporter.TickAsync(CancellationToken.None);
        Assert.Empty(_client.Reports.Last().Queue);
        Assert.Equal(4, _client.Reports.Count);
    }

    [Fact]
    public async Task A_job_of_another_program_does_not_change_the_report()
    {
        var reporter = Reporter();
        await reporter.TickAsync(CancellationToken.None);

        _spooler.Jobs.Add(Job(1, "Brief.docx"));
        await reporter.TickAsync(CancellationToken.None);

        Assert.Single(_client.Reports);
    }

    [Fact]
    public async Task A_queue_that_cannot_be_enumerated_reports_the_status_with_an_empty_queue()
    {
        _spooler.Status = PrinterStatusFlags.Offline;
        _spooler.EnumFailure = new InvalidOperationException("queue not found");
        var reporter = Reporter();

        await reporter.TickAsync(CancellationToken.None);

        var report = Assert.Single(_client.Reports);
        Assert.Equal(ReportedStatus.SwitchedOff, report.Status);
        Assert.Empty(report.Queue);
    }

    private sealed class ThrowingPrinter : IRawPrinter
    {
        public PrinterStatusFlags GetStatus() => throw new InvalidOperationException("spooler gone");

        public uint GetAttributes() => 0;

        public void StartDocument(string documentName) => throw new NotSupportedException();

        public void Write(ReadOnlySpan<byte> data) => throw new NotSupportedException();

        public void EndDocument() => throw new NotSupportedException();

        public void AbortDocument() => throw new NotSupportedException();

        public IReadOnlyList<SpoolerJob> EnumJobs() => throw new NotSupportedException();

        public bool DeleteJob(int jobId) => throw new NotSupportedException();
    }
}
