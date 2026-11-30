using System.Collections.Concurrent;

namespace Kilian.LabelConnector.Tests;

/// <summary>A printer that records what it is asked to do. It can fail on a chosen <c>Write</c> call (1-based).</summary>
internal sealed class FakeRawPrinter(ConcurrentQueue<string> log) : IRawPrinter
{
    private int _writeCalls;

    public PrinterStatusFlags Status { get; set; } = PrinterStatusFlags.None;

    public uint Attributes { get; set; }

    public int? FailWriteOnCall { get; set; }

    public int WriteCalls => Volatile.Read(ref _writeCalls);

    public long BytesWritten { get; private set; }

    public ConcurrentQueue<string> DocumentNames { get; } = new();

    public int Ends { get; private set; }

    public int Aborts { get; private set; }

    public PrinterStatusFlags GetStatus()
    {
        log.Enqueue("status");
        return Status;
    }

    public uint GetAttributes() => Attributes;

    public void StartDocument(string documentName)
    {
        DocumentNames.Enqueue(documentName);
        log.Enqueue("start");
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        var call = Interlocked.Increment(ref _writeCalls);
        if (call == FailWriteOnCall)
        {
            throw new IOException("The spooler rejected the write.");
        }

        BytesWritten += data.Length;
        log.Enqueue("write");
    }

    public void EndDocument()
    {
        Ends++;
        log.Enqueue("end");
    }

    public void AbortDocument() => Aborts++;

    public IReadOnlyList<SpoolerJob> EnumJobs() => [];

    public bool DeleteJob(int jobId) => false;
}
