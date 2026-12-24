using System.Collections.Concurrent;
using System.Text.Json;
using Kilian.LabelConnector.Tests;

namespace Kilian.LabelConnector;

/// <summary>Receipt jobs and the model check in the worker (feature 012, contracts/connector.md, "Printer installations: changes for the TSP143").</summary>
public sealed class ReceiptJobTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentQueue<string> _log = new();
    private readonly ObservableTimeProvider _time = new();
    private readonly FakeKilianJobClient _client;
    private readonly FakeRawPrinter _printer;
    private readonly FakeReceiptEncoder _encoder = new();
    private readonly CancellationTokenSource _cts = new();
    private JobWorker _worker = null!;

    public ReceiptJobTests()
    {
        _client = new FakeKilianJobClient(_log, _time);
        _printer = new FakeRawPrinter(_log);
    }

    public void Dispose() => _cts.Cancel();

    private void Start(string model, IReceiptEncoder? encoder = null)
    {
        _worker = new JobWorker(
            _client,
            _printer,
            new PrinterProfile { Model = model },
            _time,
            new CapturingLogger<JobWorker>(),
            receiptEncoder: encoder ?? _encoder);
        _ = _worker.RunAsync(_cts.Token);
    }

    private async Task<PostedResult> RunJobAsync(Guid jobId)
    {
        var before = _client.Posted.Count;
        _worker.Ring(jobId);
        await Eventually.TrueAsync(() => _client.Posted.Count > before, $"job {jobId} to be reported");
        return _client.Posted.Last();
    }

    [Fact]
    public async Task A_receipt_job_on_a_TSP143_is_encoded_written_under_the_document_name_and_reported_sent()
    {
        var jobId = Guid.NewGuid();
        var name = $"KILIAN {jobId} B 2026-0000042 Kassa 1";
        _client.Fetch = _ => Task.FromResult<LabelJobDocument?>(TestDocuments.Receipt(name, [1, 2, 3], [4, 5]));
        Start("TSP143");

        var posted = await RunJobAsync(jobId);

        Assert.Equal(new PostedResult(jobId, JobOutcome.Sent, null), posted);
        Assert.Equal(name, Assert.Single(_printer.DocumentNames));
        Assert.Equal(5, _printer.BytesWritten);
        Assert.Equal(1, _printer.Ends);
        Assert.Equal(2, _encoder.LastPages!.Count);
    }

    [Fact]
    public async Task A_receipt_job_on_an_LW450_fails_with_printerError_and_writes_nothing()
    {
        var jobId = Guid.NewGuid();
        _client.Fetch = _ => Task.FromResult<LabelJobDocument?>(TestDocuments.Receipt());
        Start("LW450");

        var posted = await RunJobAsync(jobId);

        Assert.Equal(new PostedResult(jobId, JobOutcome.Failed, JobFailureReason.PrinterError), posted);
        AssertNothingWritten();
    }

    [Fact]
    public async Task A_labels_job_on_a_TSP143_fails_with_printerError_and_writes_nothing()
    {
        var jobId = Guid.NewGuid();
        _client.Fetch = _ => Task.FromResult<LabelJobDocument?>(TestDocuments.Single());
        Start("TSP143");

        var posted = await RunJobAsync(jobId);

        Assert.Equal(new PostedResult(jobId, JobOutcome.Failed, JobFailureReason.PrinterError), posted);
        AssertNothingWritten();
    }

    [Fact]
    public async Task A_receipt_without_pages_or_document_name_fails_with_printerError_and_writes_nothing()
    {
        var noName = Guid.NewGuid();
        var noPages = Guid.NewGuid();
        _client.Fetch = id => Task.FromResult<LabelJobDocument?>(id == noName
            ? TestDocuments.Receipt(documentName: null)
            : new LabelJobDocument { Kind = JobKind.Receipt, Pages = [], DocumentName = "KILIAN x B 1 K" });
        Start("TSP143");

        Assert.Equal(JobFailureReason.PrinterError, (await RunJobAsync(noName)).Reason);
        Assert.Equal(JobFailureReason.PrinterError, (await RunJobAsync(noPages)).Reason);
        AssertNothingWritten();
    }

    [Fact]
    public async Task The_placeholder_encoder_makes_a_receipt_fail_with_printerError()
    {
        var jobId = Guid.NewGuid();
        _client.Fetch = _ => Task.FromResult<LabelJobDocument?>(TestDocuments.Receipt());
        Start("TSP143", new UnimplementedReceiptEncoder());

        var posted = await RunJobAsync(jobId);

        Assert.Equal(new PostedResult(jobId, JobOutcome.Failed, JobFailureReason.PrinterError), posted);
        Assert.Equal(0, _printer.Ends);
        Assert.Equal(0, _printer.BytesWritten);
    }

    [Fact]
    public async Task An_encoder_failure_before_the_first_byte_fails_with_printerError_and_aborts_the_document()
    {
        var jobId = Guid.NewGuid();
        _encoder.Failure = new InvalidDataException("bad page");
        _client.Fetch = _ => Task.FromResult<LabelJobDocument?>(TestDocuments.Receipt());
        Start("TSP143");

        var posted = await RunJobAsync(jobId);

        Assert.Equal(new PostedResult(jobId, JobOutcome.Failed, JobFailureReason.PrinterError), posted);
        Assert.Equal(1, _printer.Aborts);
        Assert.Equal(0, _printer.Ends);
    }

    [Fact]
    public void The_placeholder_encoder_says_that_Star_raster_encoding_is_not_implemented_yet()
    {
        var exception = Assert.Throws<NotSupportedException>(() => new UnimplementedReceiptEncoder().Encode([[1]], Stream.Null));

        Assert.Equal("Star raster encoding is not implemented yet (spike S2)", exception.Message);
    }

    [Theory]
    [InlineData("""{"format":{"widthMm":25.4,"heightMm":25.4,"dpi":300},"labels":[{"copies":2,"image":"UDQK"}]}""")]
    [InlineData("""{"kind":"labels","format":{"widthMm":25.4,"heightMm":25.4,"dpi":300},"labels":[{"copies":2,"image":"UDQK"}]}""")]
    public void A_document_without_kind_or_with_kind_labels_is_a_labels_job(string json)
    {
        var document = JsonSerializer.Deserialize<LabelJobDocument>(json, Json)!;

        Assert.Equal(JobKind.Labels, document.Kind);
        Assert.Single(document.Labels);
    }

    [Fact]
    public void A_receipt_document_carries_pages_and_the_document_name()
    {
        const string json = """{"kind":"receipt","pages":["UDQK","UDQL"],"documentName":"KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 B 2026-0000042 Kassa 1"}""";

        var document = JsonSerializer.Deserialize<LabelJobDocument>(json, Json)!;

        Assert.Equal(JobKind.Receipt, document.Kind);
        Assert.Equal(2, document.Pages!.Count);
        Assert.Equal([0x50, 0x34, 0x0A], document.Pages[0]);
        Assert.Equal("KILIAN 6f1c7b2e-3d4a-4b8e-9c10-2a5e7d8f9a01 B 2026-0000042 Kassa 1", document.DocumentName);
    }

    private void AssertNothingWritten()
    {
        Assert.Empty(_printer.DocumentNames);
        Assert.Equal(0, _printer.BytesWritten);
        Assert.Equal(0, _encoder.Encodes);
    }
}
