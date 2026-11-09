namespace Kilian.LabelConnector;

/// <summary>
/// The Windows <c>PRINTER_STATUS_*</c> flags from <c>GetPrinter</c> level 2 (winspool.h). Values are the Win32 constants.
/// </summary>
[Flags]
public enum PrinterStatusFlags : uint
{
    None = 0,
    Paused = 0x00000001,
    Error = 0x00000002,
    PendingDeletion = 0x00000004,
    PaperJam = 0x00000008,
    PaperOut = 0x00000010,
    ManualFeed = 0x00000020,
    PaperProblem = 0x00000040,
    Offline = 0x00000080,
    IoActive = 0x00000100,
    Busy = 0x00000200,
    Printing = 0x00000400,
    OutputBinFull = 0x00000800,
    NotAvailable = 0x00001000,
    Waiting = 0x00002000,
    Processing = 0x00004000,
    Initializing = 0x00008000,
    WarmingUp = 0x00010000,
    TonerLow = 0x00020000,
    NoToner = 0x00040000,
    PagePunt = 0x00080000,
    UserIntervention = 0x00100000,
    OutOfMemory = 0x00200000,
    DoorOpen = 0x00400000,
    ServerUnknown = 0x00800000,
    PowerSave = 0x01000000,
}

/// <summary>
/// The configured print queue, as the worker uses it. The Windows implementation (WinspoolRawPrinter, T049) writes one RAW
/// spooler document per job. A queue that cannot be found reports <see cref="PrinterStatusFlags.Offline"/>.
/// </summary>
public interface IRawPrinter
{
    /// <summary>Status flags of the queue (<c>GetPrinter</c> level 2).</summary>
    PrinterStatusFlags GetStatus();

    /// <summary>Starts a RAW document (<c>StartDocPrinter</c>, datatype RAW).</summary>
    void StartDocument(string documentName);

    /// <summary>Writes document bytes (<c>WritePrinter</c>), in chunks.</summary>
    void Write(ReadOnlySpan<byte> data);

    /// <summary>Ends the document (<c>EndDocPrinter</c>).</summary>
    void EndDocument();

    /// <summary>Ends a document that failed, after the spooler has already received bytes or was never written.</summary>
    void AbortDocument();
}
