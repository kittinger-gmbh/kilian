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

/// <summary>The <c>PRINTER_ATTRIBUTE_*</c> bits of <c>GetPrinter</c> level 2 that the connector reads.</summary>
public static class PrinterAttributes
{
    /// <summary><c>PRINTER_ATTRIBUTE_WORK_OFFLINE</c>: the user (or the USB port being gone) put the queue to "use printer offline".</summary>
    public const uint WorkOffline = 0x00000400;
}

/// <summary>
/// The configured print queue, as the worker uses it. The Windows implementation (WinspoolRawPrinter, T049) writes one RAW
/// spooler document per job. A queue that cannot be found reports <see cref="PrinterStatusFlags.Offline"/>.
/// </summary>
public interface IRawPrinter
{
    /// <summary>Status flags of the queue (<c>GetPrinter</c> level 2).</summary>
    PrinterStatusFlags GetStatus();

    /// <summary>
    /// The printer attributes (<c>GetPrinter</c> level 2, <c>Attributes</c>: <c>PRINTER_ATTRIBUTE_*</c> bits), for example
    /// <see cref="PrinterAttributes.WorkOffline"/>. A queue that cannot be opened returns 0 (its status already says offline).
    /// </summary>
    uint GetAttributes();

    /// <summary>Starts a RAW document (<c>StartDocPrinter</c>, datatype RAW).</summary>
    void StartDocument(string documentName);

    /// <summary>Writes document bytes (<c>WritePrinter</c>), in chunks.</summary>
    void Write(ReadOnlySpan<byte> data);

    /// <summary>Ends the document (<c>EndDocPrinter</c>).</summary>
    void EndDocument();

    /// <summary>Ends a document that failed, after the spooler has already received bytes or was never written.</summary>
    void AbortDocument();

    /// <summary>The jobs of the queue (<c>EnumJobs</c> level 1), in the order the spooler lists them. Throws when the queue cannot be opened.</summary>
    IReadOnlyList<SpoolerJob> EnumJobs();

    /// <summary>
    /// Deletes one job (<c>SetJob</c> with <c>JOB_CONTROL_DELETE</c>). <c>false</c> when the job no longer exists (it printed or was deleted
    /// meanwhile), which is not an error. Throws for any other failure.
    /// </summary>
    bool DeleteJob(int jobId);
}
