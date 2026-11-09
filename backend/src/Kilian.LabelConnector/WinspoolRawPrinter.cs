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

    private nint _handle;
    private bool _documentOpen;

    /// <inheritdoc />
    /// <remarks>A queue that cannot be opened (unknown name) reports <see cref="PrinterStatusFlags.Offline"/>.</remarks>
    public PrinterStatusFlags GetStatus()
    {
        if (!OpenPrinter(printerName, out var handle, nint.Zero))
        {
            return PrinterStatusFlags.Offline;
        }

        try
        {
            _ = GetPrinter(handle, 2, nint.Zero, 0, out var needed);
            if (needed == 0)
            {
                return PrinterStatusFlags.Offline;
            }

            var buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!GetPrinter(handle, 2, buffer, needed, out _))
                {
                    return PrinterStatusFlags.Offline;
                }

                return (PrinterStatusFlags)Marshal.PtrToStructure<PrinterInfo2>(buffer).Status;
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

    /// <summary>PRINTER_INFO_2W, field order as in winspool.h; only <c>Status</c> is read.</summary>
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
}
