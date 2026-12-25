using System.IO.Compression;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Channels;
using Kilian.Api.Data;
using Kilian.Api.Labels;
using Kilian.Api.Printers;
using Kilian.Api.UnitTests.Labels;
using Microsoft.EntityFrameworkCore;

namespace Kilian.Api.Hosting.TestAuth;

/// <summary>What the fake connector answers for the next job (<c>POST /api/test/label-printer</c>).</summary>
public enum FakePrinterState
{
    /// <summary>Fetch the job, print it and report <c>sent</c>.</summary>
    Ok,

    /// <summary>Report <c>failed</c> / <c>printerOffline</c> without fetching.</summary>
    Offline,

    /// <summary>Report <c>failed</c> / <c>printerPaused</c> without fetching.</summary>
    Paused,

    /// <summary>Fetch the job and never report a result: the print request gives <c>unknown</c> after 20 s.</summary>
    NoResult,
}

/// <summary>One label as the fake connector recorded it: the EAN decoded from the image and the price of the job snapshot (null for a card label).</summary>
public sealed record FakeRecordedLabel(string? Ean, decimal? Price);

/// <summary>The labels of one fetched job, one entry per copy, in print order.</summary>
public sealed record FakeRecordedJob(Guid JobId, IReadOnlyList<FakeRecordedLabel> Labels);

/// <summary>One receipt as the fake receipt printer recorded it: the job, its document name, the time it was printed and its PBM pages.</summary>
public sealed record FakeRecordedReceipt(Guid JobId, string DocumentName, DateTimeOffset Time, IReadOnlyList<byte[]> Pages);

/// <summary>One KILIAN job of the fake's local queue, as the state report lists it (contract <c>QueueEntry</c>).</summary>
public sealed record FakeQueueEntry(DateTimeOffset HandedOverAt, int LabelCount, string State);

/// <summary>What the fake printer reports, as a state report would carry it (contract <c>ConnectorStateReport</c>).</summary>
public sealed record FakeReport(PrinterReportedStatus Status, string? Message, IReadOnlyList<FakeQueueEntry> Queue, int ForeignJobs);

/// <summary>
/// The E2E fake label connector (research R12). It plays one installation per printer: the test relay rings it for every job of a printer;
/// it then plays the connector: fetches the job document through <see cref="LabelPrintService"/> (the same transitions as the real
/// connector), decodes every label image with <see cref="EanImageDecoder"/>, pairs each entry with its snapshot item for the price, and
/// reports the result the printer's job behaviour asks for. Jobs are served one at a time in ring order, so the recorded labels keep the
/// print order. The state (job behaviour, last report, queue, foreign jobs) and the recorded jobs are kept per printer.
/// </summary>
/// <remarks>
/// Active only with the test-auth switch and <c>LabelPrinting:Relay = Test</c>. <c>Testing:FakeLabelConnector=false</c> turns it off for
/// integration tests that play the connector themselves.
/// </remarks>
public sealed class FakeLabelConnector(
    IConfiguration configuration,
    IServiceScopeFactory scopes,
    ILogger<FakeLabelConnector> logger) : BackgroundService
{
    /// <summary>Configuration key that disables the fake while the relay is <c>Test</c>.</summary>
    public const string SwitchKey = "Testing:FakeLabelConnector";

    private const int MaxRecordedJobs = 500;

    private static readonly JsonSerializerOptions SnapshotJson = new(JsonSerializerDefaults.Web);

    // Jobs and commands share one channel and one consumer, as in the real connector (research R6): a clearing never interleaves with a job.
    private readonly Channel<(Guid PrinterId, Guid Id, bool IsCommand)> _rings =
        Channel.CreateUnbounded<(Guid PrinterId, Guid Id, bool IsCommand)>(new UnboundedChannelOptions { SingleReader = true });
    private readonly object _lock = new();
    private readonly Dictionary<Guid, PrinterFake> _printers = [];

    /// <summary>Whether the fake serves the jobs of the test relay.</summary>
    public bool Active { get; } = IsEnabled(configuration);

    /// <summary>The state of one printer as the fake keeps it.</summary>
    private sealed class PrinterFake
    {
        public FakePrinterState State = FakePrinterState.Ok;
        public FakeReport? Report;
        public X509Certificate2? Certificate;
        public readonly List<FakeRecordedJob> Jobs = [];
        public readonly List<FakeRecordedReceipt> Receipts = [];
    }

    public static bool IsEnabled(IConfiguration configuration) =>
        Enum.TryParse<LabelRelay>(configuration["LabelPrinting:Relay"], ignoreCase: true, out var relay)
        && relay == LabelRelay.Test
        && !string.Equals(configuration[SwitchKey], "false", StringComparison.OrdinalIgnoreCase);

    /// <summary>Called by the test relay: queues the job for the fake connector of the printer (no-op when inactive).</summary>
    public void Ring(Guid printerId, Guid jobId)
    {
        if (Active)
        {
            _rings.Writer.TryWrite((printerId, jobId, false));
        }
    }

    /// <summary>Called by the test relay: queues a <c>clearQueue</c> command for the fake connector of the printer (no-op when inactive).</summary>
    public void RingCommand(Guid printerId, Guid commandId)
    {
        if (Active)
        {
            _rings.Writer.TryWrite((printerId, commandId, true));
        }
    }

    /// <summary>The job behaviour of a printer.</summary>
    public FakePrinterState GetState(Guid printerId)
    {
        lock (_lock)
        {
            return FakeOf(printerId).State;
        }
    }

    /// <summary>Sets the job behaviour of a printer.</summary>
    public void SetState(Guid printerId, FakePrinterState state)
    {
        lock (_lock)
        {
            FakeOf(printerId).State = state;
        }
    }

    /// <summary>The last report the fake set for a printer; <c>null</c> until it was set.</summary>
    public FakeReport? GetReport(Guid printerId)
    {
        lock (_lock)
        {
            return FakeOf(printerId).Report;
        }
    }

    /// <summary>Sets what a printer reports (status, message, queue, foreign jobs). The caller writes <c>PrinterStates</c> from it.</summary>
    public void SetReport(Guid printerId, FakeReport report)
    {
        lock (_lock)
        {
            FakeOf(printerId).Report = report;
        }
    }

    /// <summary>
    /// Keeps the certificate with its private key that the test endpoint generated for a printer (T048), so the fake installation can sign
    /// assertions for it. The certificate it replaces is disposed.
    /// </summary>
    public void SetCertificate(Guid printerId, X509Certificate2 certificate)
    {
        lock (_lock)
        {
            var fake = FakeOf(printerId);
            fake.Certificate?.Dispose();
            fake.Certificate = certificate;
        }
    }

    /// <summary>The certificate with its private key the fake holds for a printer; <c>null</c> until the test endpoint created one.</summary>
    public X509Certificate2? CertificateOf(Guid printerId)
    {
        lock (_lock)
        {
            return FakeOf(printerId).Certificate;
        }
    }

    /// <summary>The recorded jobs of a printer in print order (at most the last 500).</summary>
    public IReadOnlyList<FakeRecordedJob> JobsOf(Guid printerId)
    {
        lock (_lock)
        {
            return FakeOf(printerId).Jobs.ToArray();
        }
    }

    /// <summary>The receipts a receipt printer recorded, newest first (at most the last 500).</summary>
    public IReadOnlyList<FakeRecordedReceipt> ReceiptsOf(Guid printerId)
    {
        lock (_lock)
        {
            var receipts = FakeOf(printerId).Receipts;
            return receipts.AsEnumerable().Reverse().ToArray();
        }
    }

    /// <summary>Must be called under <see cref="_lock"/>.</summary>
    private PrinterFake FakeOf(Guid printerId)
    {
        if (!_printers.TryGetValue(printerId, out var fake))
        {
            fake = new PrinterFake();
            _printers[printerId] = fake;
        }

        return fake;
    }

    /// <summary>Parses the state of <c>POST /api/test/label-printer</c>; <c>false</c> for an unknown value.</summary>
    public static bool TryParseState(string? value, out FakePrinterState state)
    {
        switch (value)
        {
            case "ok":
                state = FakePrinterState.Ok;
                return true;
            case "offline":
                state = FakePrinterState.Offline;
                return true;
            case "paused":
                state = FakePrinterState.Paused;
                return true;
            case "noResult":
                state = FakePrinterState.NoResult;
                return true;
            default:
                state = FakePrinterState.Ok;
                return false;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Active)
        {
            return;
        }

        await foreach (var (printerId, jobId, isCommand) in _rings.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                if (isCommand)
                {
                    await ServeCommandAsync(printerId, jobId, stoppingToken);
                }
                else
                {
                    await ServeAsync(printerId, jobId, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Fake label connector failed on {Id} of printer {PrinterId}", jobId, printerId);
            }
        }
    }

    /// <summary>
    /// <c>clearQueue</c>: removes the KILIAN entries of the fake queue (the foreign jobs stay), reports the counts like the connector, then
    /// reports the new state (an empty KILIAN queue). With the job behaviour <see cref="FakePrinterState.NoResult"/> it stays silent.
    /// </summary>
    private async Task ServeCommandAsync(Guid printerId, Guid commandId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<PrinterCommandService>();
        FakeQueueEntry[] removed;
        lock (_lock)
        {
            var fake = FakeOf(printerId);
            if (fake.State == FakePrinterState.NoResult)
            {
                logger.LogInformation("Fake label connector: command {CommandId} ignored (noResult)", commandId);
                return;
            }

            var report = fake.Report ?? new FakeReport(PrinterReportedStatus.Ready, null, [], 0);
            removed = report.Queue.ToArray();
            fake.Report = report with { Queue = [] };
        }

        if (!await commands.ReportAsync(printerId, commandId, done: true, removed.Length, removed.Sum(entry => entry.LabelCount), cancellationToken))
        {
            logger.LogInformation("Fake label connector: command {CommandId} no longer pending", commandId);
        }

        var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        var db = scope.ServiceProvider.GetRequiredService<KilianDbContext>();
        var now = time.GetUtcNow();
        await db.PrinterStates
            .Where(state => state.PrinterId == printerId && state.ReportedAt != null)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(state => state.Queue, "[]")
                    .SetProperty(state => state.QueueMore, 0)
                    .SetProperty(state => state.ReportedAt, now),
                cancellationToken);
    }

    private async Task ServeAsync(Guid printerId, Guid jobId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<LabelPrintService>();
        var state = GetState(printerId);

        // The real connector checks the printer status before it fetches: a bad status refuses the job without a fetch.
        if (state is FakePrinterState.Offline or FakePrinterState.Paused)
        {
            var reason = state == FakePrinterState.Offline ? "printerOffline" : "printerPaused";
            await service.ReportAsync(printerId, jobId, sent: false, reason, cancellationToken);
            return;
        }

        if (await service.FetchAsync(printerId, jobId, cancellationToken) is not { } gzip)
        {
            logger.LogInformation("Fake label connector: job {JobId} gone before the fetch", jobId);
            return;
        }

        using var document = JsonDocument.Parse(Gunzip(gzip));
        var isReceipt = document.RootElement.TryGetProperty("kind", out var kind) && kind.GetString() == "receipt";

        // The real connector refuses a job of the wrong kind for its printer model after the fetch (printerError).
        var model = await scope.ServiceProvider.GetRequiredService<KilianDbContext>().Printers.AsNoTracking()
            .Where(printer => printer.Id == printerId)
            .Select(printer => (PrinterModel?)printer.Model)
            .FirstOrDefaultAsync(cancellationToken);
        if (model is { } known && (PrinterModels.TypeOf(known) == PrinterType.Receipt) != isReceipt)
        {
            logger.LogInformation("Fake label connector: job {JobId} refused, wrong kind for model {Model}", jobId, known);
            await service.ReportAsync(printerId, jobId, sent: false, "printerError", cancellationToken);
            return;
        }

        if (isReceipt)
        {
            var pages = document.RootElement.GetProperty("pages").EnumerateArray().Select(page => Convert.FromBase64String(page.GetString()!)).ToList();
            var documentName = document.RootElement.TryGetProperty("documentName", out var name) ? name.GetString() ?? "" : "";
            var receipt = new FakeRecordedReceipt(jobId, documentName, scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow(), pages);
            lock (_lock)
            {
                var receipts = FakeOf(printerId).Receipts;
                receipts.Add(receipt);
                if (receipts.Count > MaxRecordedJobs)
                {
                    receipts.RemoveAt(0);
                }
            }
        }
        else
        {
            var labels = await DecodeLabelsAsync(scope.ServiceProvider, jobId, document.RootElement, cancellationToken);
            lock (_lock)
            {
                var jobs = FakeOf(printerId).Jobs;
                jobs.Add(new FakeRecordedJob(jobId, labels));
                if (jobs.Count > MaxRecordedJobs)
                {
                    jobs.RemoveAt(0);
                }
            }
        }

        if (state == FakePrinterState.NoResult)
        {
            return;
        }

        await service.ReportAsync(printerId, jobId, sent: true, reason: null, cancellationToken);
    }

    /// <summary>Reads the label job document like the connector does, decodes each image and pairs it with the snapshot item for its price.</summary>
    private static async Task<IReadOnlyList<FakeRecordedLabel>> DecodeLabelsAsync(
        IServiceProvider services,
        Guid jobId,
        JsonElement document,
        CancellationToken cancellationToken)
    {
        var entries = document.GetProperty("labels").EnumerateArray().ToList();

        var db = services.GetRequiredService<KilianDbContext>();
        var items = await db.PrintJobs.AsNoTracking()
            .Where(job => job.Id == jobId)
            .Select(job => job.Items)
            .FirstAsync(cancellationToken);
        var snapshot = JsonSerializer.Deserialize<List<LabelSnapshotItem>>(items!, SnapshotJson)
            ?? throw new InvalidOperationException($"Job {jobId} has no snapshot.");

        var labels = new List<FakeRecordedLabel>();
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var copies = entry.GetProperty("copies").GetInt32();
            var pbm = Convert.FromBase64String(entry.GetProperty("image").GetString()!);
            var ean = EanImageDecoder.Decode(pbm);
            for (var copy = 0; copy < copies; copy++)
            {
                labels.Add(new FakeRecordedLabel(ean, snapshot[index].Price));
            }
        }

        return labels;
    }

    private static byte[] Gunzip(byte[] gzip)
    {
        using var input = new GZipStream(new MemoryStream(gzip), CompressionMode.Decompress);
        using var output = new MemoryStream();
        input.CopyTo(output);
        return output.ToArray();
    }
}
