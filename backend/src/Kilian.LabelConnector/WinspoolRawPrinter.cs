using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Kilian.LabelConnector;

/// <summary>
/// The configured print queue through <c>winspool.drv</c>: one RAW spooler document per job. It compiles on every platform but
/// runs on Windows only; it is verified on the print server, not in CI.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WinspoolRawPrinter(string printerName) : IRawPrinter
{
    private const int ChunkSize = 16 * 1024;
    private const uint JobControlDelete = 5;
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorInvalidParameter = 87;

    private nint _handle;
    private bool _documentOpen;

    /// <inheritdoc />
    /// <remarks>A queue that cannot be opened (unknown name) reports <see cref="PrinterStatusFlags.Offline"/>.</remarks>
    public PrinterStatusFlags GetStatus() => ReadInfo() is { } info ? (PrinterStatusFlags)info.Status : PrinterStatusFlags.Offline;

    /// <inheritdoc />
    public uint GetAttributes() => ReadInfo()?.Attributes ?? 0;

    /// <summary><c>GetPrinter</c> level 2, or <c>null</c> when the queue cannot be opened or read.</summary>
    private PrinterInfo2? ReadInfo()
    {
        if (!OpenPrinter(printerName, out var handle, nint.Zero))
        {
            return null;
        }

        try
        {
            _ = GetPrinter(handle, 2, nint.Zero, 0, out var needed);
            if (needed == 0)
            {
                return null;
            }

            var buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                return GetPrinter(handle, 2, buffer, needed, out _) ? Marshal.PtrToStructure<PrinterInfo2>(buffer) : null;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            ClosePrinter(handle);
        }
    }

    public void StartDocument(string documentName)
    {
        if (!OpenPrinter(printerName, out _handle, nint.Zero))
        {
            _handle = nint.Zero;
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"The print queue '{printerName}' could not be opened.");
        }

        var info = new DocInfo1 { DocName = documentName, OutputFile = null, DataType = "RAW" };
        if (StartDocPrinter(_handle, 1, ref info) == 0)
        {
            var error = Marshal.GetLastWin32Error();
            Close();
            throw new Win32Exception(error, "StartDocPrinter failed.");
        }

        _documentOpen = true;
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        if (_handle == nint.Zero)
        {
            throw new InvalidOperationException("No document is open.");
        }

        var buffer = Marshal.AllocHGlobal(Math.Min(data.Length, ChunkSize));
        try
        {
            while (!data.IsEmpty)
            {
                var count = Math.Min(data.Length, ChunkSize);
                Marshal.Copy(data[..count].ToArray(), 0, buffer, count);
                if (!WritePrinter(_handle, buffer, count, out var written) || written != count)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "WritePrinter failed.");
                }

                data = data[count..];
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void EndDocument()
    {
        try
        {
            if (_documentOpen)
            {
                _documentOpen = false;
                if (!EndDocPrinter(_handle))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "EndDocPrinter failed.");
                }
            }
        }
        finally
        {
            Close();
        }
    }

    public void AbortDocument()
    {
        if (_documentOpen)
        {
            _documentOpen = false;
            if (_handle != nint.Zero)
            {
                _ = AbortPrinter(_handle);
            }
        }

        Close();
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>EnumJobs</c> level 1 (<c>JOB_INFO_1W</c>). The spooler reports <c>Submitted</c> in UTC. Throws a <see cref="Win32Exception"/> when
    /// the queue cannot be opened or listed. Not verified in CI: it runs on the print computer only (quickstart, status spike).
    /// </remarks>
    public IReadOnlyList<SpoolerJob> EnumJobs()
    {
        if (!OpenPrinter(printerName, out var handle, nint.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"The print queue '{printerName}' could not be opened.");
        }

        try
        {
            if (!EnumJobsW(handle, 0, uint.MaxValue, 1, nint.Zero, 0, out var needed, out _))
            {
                var error = Marshal.GetLastWin32Error();
                if (error != ErrorInsufficientBuffer)
                {
                    throw new Win32Exception(error, "EnumJobs failed.");
                }
            }

            if (needed == 0)
            {
                return [];
            }

            var buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!EnumJobsW(handle, 0, uint.MaxValue, 1, buffer, needed, out _, out var returned))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "EnumJobs failed.");
                }

                var size = Marshal.SizeOf<JobInfo1>();
                var jobs = new List<SpoolerJob>((int)returned);
                for (var index = 0; index < returned; index++)
                {
                    var info = Marshal.PtrToStructure<JobInfo1>(buffer + (index * size));
                    jobs.Add(new SpoolerJob(
                        (int)info.JobId,
                        Marshal.PtrToStringUni(info.Document) ?? string.Empty,
                        Marshal.PtrToStringUni(info.UserName) ?? string.Empty,
                        ToUtc(info.Submitted),
                        info.Status));
                }

                return jobs;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            ClosePrinter(handle);
        }
    }

    /// <inheritdoc />
    /// <remarks><c>SetJob</c> with <c>JOB_CONTROL_DELETE</c>; the service account owns its documents. <c>ERROR_INVALID_PARAMETER</c> means the job is gone.</remarks>
    public bool DeleteJob(int jobId)
    {
        if (!OpenPrinter(printerName, out var handle, nint.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"The print queue '{printerName}' could not be opened.");
        }

        try
        {
            if (SetJob(handle, (uint)jobId, 0, nint.Zero, JobControlDelete))
            {
                return true;
            }

            var error = Marshal.GetLastWin32Error();
            return error == ErrorInvalidParameter ? false : throw new Win32Exception(error, $"SetJob (delete) failed for job {jobId}.");
        }
        finally
        {
            ClosePrinter(handle);
        }
    }

    private static DateTimeOffset ToUtc(SystemTime time) =>
        time.Year == 0
            ? DateTimeOffset.UnixEpoch
            : new DateTimeOffset(time.Year, time.Month, time.Day, time.Hour, time.Minute, time.Second, time.Milliseconds, TimeSpan.Zero);

    private void Close()
    {
        if (_handle != nint.Zero)
        {
            ClosePrinter(_handle);
            _handle = nint.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfo1
    {
        public string DocName;
        public string? OutputFile;
        public string DataType;
    }

    /// <summary>PRINTER_INFO_2W, field order as in winspool.h; <c>Status</c> and <c>Attributes</c> are read.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PrinterInfo2
    {
        public nint ServerName;
        public nint PrinterName;
        public nint ShareName;
        public nint PortName;
        public nint DriverName;
        public nint Comment;
        public nint Location;
        public nint DevMode;
        public nint SepFile;
        public nint PrintProcessor;
        public nint Datatype;
        public nint Parameters;
        public nint SecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint Jobs;
        public uint AveragePpm;
    }

    /// <summary>SYSTEMTIME.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year;
        public ushort Month;
        public ushort DayOfWeek;
        public ushort Day;
        public ushort Hour;
        public ushort Minute;
        public ushort Second;
        public ushort Milliseconds;
    }

    /// <summary>JOB_INFO_1W, field order as in winspool.h.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct JobInfo1
    {
        public uint JobId;
        public nint PrinterName;
        public nint MachineName;
        public nint UserName;
        public nint Document;
        public nint Datatype;
        public nint StatusText;
        public uint Status;
        public uint Priority;
        public uint Position;
        public uint TotalPages;
        public uint PagesPrinted;
        public SystemTime Submitted;
    }

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenPrinter(string name, out nint handle, nint defaults);

    [DllImport("winspool.drv", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClosePrinter(nint handle);

    [DllImport("winspool.drv", EntryPoint = "GetPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPrinter(nint handle, uint level, nint buffer, uint size, out uint needed);

    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint StartDocPrinter(nint handle, uint level, ref DocInfo1 info);

    [DllImport("winspool.drv", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WritePrinter(nint handle, nint buffer, int count, out int written);

    [DllImport("winspool.drv", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EndDocPrinter(nint handle);

    [DllImport("winspool.drv", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AbortPrinter(nint handle);

    [DllImport("winspool.drv", EntryPoint = "EnumJobsW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumJobsW(nint handle, uint firstJob, uint noJobs, uint level, nint buffer, uint size, out uint needed, out uint returned);

    [DllImport("winspool.drv", EntryPoint = "SetJobW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetJob(nint handle, uint jobId, uint level, nint job, uint command);
}
