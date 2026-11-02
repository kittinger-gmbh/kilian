using System.IO.Compression;
using System.Text.Json;
using System.Threading.Channels;
using Kilian.Api.Data;
using Kilian.Api.Labels;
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

/// <summary>One label as the fake connector recorded it: the EAN decoded from the image and the price of the job snapshot.</summary>
public sealed record FakeRecordedLabel(string? Ean, decimal Price);

/// <summary>The labels of one fetched job, one entry per copy, in print order.</summary>
public sealed record FakeRecordedJob(Guid JobId, IReadOnlyList<FakeRecordedLabel> Labels);

/// <summary>
/// The E2E fake label connector (research R12). The test relay rings it for every job; it then plays the connector: fetches the job
/// document through <see cref="LabelPrintService"/> (the same transitions as the real connector), decodes every label image with
/// <see cref="EanImageDecoder"/>, pairs each entry with its snapshot item for the price, and reports the result the printer state asks for.
/// Jobs are served one at a time in ring order, so the recorded labels keep the print order.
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

    private readonly Channel<Guid> _rings = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });
    private readonly object _lock = new();
    private readonly List<FakeRecordedJob> _jobs = [];
    private volatile FakePrinterState _printerState = FakePrinterState.Ok;

    /// <summary>Whether the fake serves the jobs of the test relay.</summary>
    public bool Active { get; } = IsEnabled(configuration);

    public FakePrinterState PrinterState
    {
        get => _printerState;
        set => _printerState = value;
    }

    /// <summary>The recorded jobs in print order (at most the last 500).</summary>
    public IReadOnlyList<FakeRecordedJob> Jobs
    {
        get
        {
            lock (_lock)
            {
                return _jobs.ToArray();
            }
        }
    }

    public static bool IsEnabled(IConfiguration configuration) =>
        Enum.TryParse<LabelRelay>(configuration["LabelPrinting:Relay"], ignoreCase: true, out var relay)
        && relay == LabelRelay.Test
        && !string.Equals(configuration[SwitchKey], "false", StringComparison.OrdinalIgnoreCase);

    /// <summary>Called by the test relay: queues the job for the fake connector (no-op when inactive).</summary>
    public void Ring(Guid jobId)
    {
        if (Active)
        {
            _rings.Writer.TryWrite(jobId);
        }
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

        await foreach (var jobId in _rings.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await ServeAsync(jobId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Fake label connector failed on job {JobId}", jobId);
            }
        }
    }

    private async Task ServeAsync(Guid jobId, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<LabelPrintService>();
        var state = PrinterState;

        // The real connector checks the printer status before it fetches: a bad status refuses the job without a fetch.
        if (state is FakePrinterState.Offline or FakePrinterState.Paused)
        {
            var reason = state == FakePrinterState.Offline ? "printerOffline" : "printerPaused";
            await service.ReportAsync(jobId, sent: false, reason, cancellationToken);
            return;
        }

        if (await service.FetchAsync(jobId, cancellationToken) is not { } gzip)
        {
            logger.LogInformation("Fake label connector: job {JobId} gone before the fetch", jobId);
            return;
        }

        var labels = await DecodeLabelsAsync(scope.ServiceProvider, jobId, gzip, cancellationToken);
        lock (_lock)
        {
            _jobs.Add(new FakeRecordedJob(jobId, labels));
            if (_jobs.Count > MaxRecordedJobs)
            {
                _jobs.RemoveAt(0);
            }
        }

        if (state == FakePrinterState.NoResult)
        {
            return;
        }

        await service.ReportAsync(jobId, sent: true, reason: null, cancellationToken);
    }

    /// <summary>Reads the gzip job document like the connector does, decodes each image and pairs it with the snapshot item for its price.</summary>
    private static async Task<IReadOnlyList<FakeRecordedLabel>> DecodeLabelsAsync(
        IServiceProvider services,
        Guid jobId,
        byte[] gzip,
        CancellationToken cancellationToken)
    {
        using var json = JsonDocument.Parse(Gunzip(gzip));
        var entries = json.RootElement.GetProperty("labels").EnumerateArray().ToList();

        var db = services.GetRequiredService<KilianDbContext>();
        var items = await db.LabelPrintJobs.AsNoTracking()
            .Where(job => job.Id == jobId)
            .Select(job => job.Items)
            .FirstAsync(cancellationToken);
        var snapshot = JsonSerializer.Deserialize<List<LabelSnapshotItem>>(items, SnapshotJson)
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
