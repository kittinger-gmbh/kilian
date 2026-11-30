namespace Kilian.LabelConnector;

/// <summary>
/// A write-only stream onto an <see cref="IRawPrinter"/>. It remembers whether a byte reached the spooler, which decides
/// what the worker reports after an error (contracts/connector.md, "Print").
/// </summary>
public sealed class RawPrinterStream(IRawPrinter printer) : Stream
{
    /// <summary>True once a <c>Write</c> call has succeeded.</summary>
    public bool BytesWritten { get; private set; }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        printer.Write(buffer);
        BytesWritten = true;
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
