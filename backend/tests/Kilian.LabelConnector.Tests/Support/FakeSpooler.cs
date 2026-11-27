using System.Collections.Concurrent;
using Kilian.LabelConnector;

namespace Kilian.LabelConnector.Tests;

/// <summary>
/// An in-memory print spooler for connector tests: settable status flags, attributes and job list, with the calls it
/// received recorded, including the queue (<see cref="EnumJobs"/>, <see cref="DeleteJob"/>) of feature 011.
/// </summary>
internal sealed class FakeSpooler(ConcurrentQueue<string>? log = null) : IRawPrinter
{
    private readonly ConcurrentQueue<string> _log = log ?? new ConcurrentQueue<string>();
    private int _writeCalls;

    /// <summary>Status flags returned by <see cref="GetStatus"/>.</summary>
    public PrinterStatusFlags Status { get; set; } = PrinterStatusFlags.None;

    /// <summary>Printer attributes (<c>PRINTER_ATTRIBUTE_*</c> bits) returned by <see cref="GetAttributes"/>.</summary>
    public uint Attributes { get; set; }

    /// <summary>Jobs in the queue, in the order the spooler lists them.</summary>
    public List<SpoolerJob> Jobs { get; } = [];

    /// <summary>Job ids passed to <see cref="DeleteJob"/>, in call order (also those that had vanished).</summary>
    public ConcurrentQueue<int> DeletedJobIds { get; } = new();

    /// <summary>Makes <see cref="EnumJobs"/> throw, as a queue that cannot be opened does.</summary>
    public Exception? EnumFailure { get; set; }

    /// <summary>Called after <see cref="EnumJobs"/> took its snapshot: a test removes jobs here to let them vanish before they are deleted.</summary>
    public Action? AfterEnumJobs { get; set; }

    /// <summary>Names of the RAW documents started, in order.</summary>
    public ConcurrentQueue<string> DocumentNames { get; } = new();

    /// <summary>The bytes received through <see cref="Write"/>.</summary>
    public long BytesWritten { get; private set; }

    /// <summary>Number of <see cref="Write"/> calls.</summary>
    public int WriteCalls => Volatile.Read(ref _writeCalls);

    /// <summary>Number of <see cref="EndDocument"/> calls.</summary>
    public int Ends { get; private set; }

    /// <summary>Number of <see cref="AbortDocument"/> calls.</summary>
    public int Aborts { get; private set; }

    /// <summary>The 1-based <see cref="Write"/> call that fails with an <see cref="IOException"/>, if set.</summary>
    public int? FailWriteOnCall { get; set; }

    /// <summary>Sequence of calls made, for ordering assertions (<c>status</c>, <c>start</c>, <c>write</c>, <c>end</c>).</summary>
    public ConcurrentQueue<string> Log => _log;

    /// <inheritdoc />
    public PrinterStatusFlags GetStatus()
    {
        _log.Enqueue("status");
        return Status;
    }

    /// <inheritdoc />
    public void StartDocument(string documentName)
    {
        DocumentNames.Enqueue(documentName);
        _log.Enqueue("start");
    }

    /// <inheritdoc />
    public void Write(ReadOnlySpan<byte> data)
    {
        var call = Interlocked.Increment(ref _writeCalls);
        if (call == FailWriteOnCall)
        {
            throw new IOException("The spooler rejected the write.");
        }

        BytesWritten += data.Length;
        _log.Enqueue("write");
    }

    /// <inheritdoc />
    public void EndDocument()
    {
        Ends++;
        _log.Enqueue("end");
    }

    /// <inheritdoc />
    public void AbortDocument() => Aborts++;

    /// <inheritdoc />
    public uint GetAttributes() => Attributes;

    /// <inheritdoc />
    public IReadOnlyList<SpoolerJob> EnumJobs()
    {
        _log.Enqueue("enum");
        if (EnumFailure is { } failure)
        {
            throw failure;
        }

        var snapshot = Jobs.ToArray();
        AfterEnumJobs?.Invoke();
        return snapshot;
    }

    /// <inheritdoc />
    public bool DeleteJob(int jobId)
    {
        DeletedJobIds.Enqueue(jobId);
        _log.Enqueue($"delete:{jobId}");
        return Jobs.RemoveAll(job => job.Id == jobId) > 0;
    }
}
