<#
.SYNOPSIS
  Sends a file to a Windows printer queue as RAW data (spike S2). Prints nothing else, changes nothing.
.EXAMPLE
  .\send-raw.ps1 -Printer "Star TSP143 (Theke)" -Path .\ruler-ff-eject.bin
#>
param(
    [Parameter(Mandatory)][string]$Printer,
    [Parameter(Mandatory)][string]$Path
)

$ErrorActionPreference = 'Stop'
$bytes = [System.IO.File]::ReadAllBytes((Resolve-Path $Path))

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class RawPrint {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public class DOCINFO { public string pDocName; public string pOutputFile; public string pDataType; }
    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);
    [DllImport("winspool.drv", SetLastError = true)] public static extern bool ClosePrinter(IntPtr handle);
    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern int StartDocPrinter(IntPtr handle, int level, [In] DOCINFO info);
    [DllImport("winspool.drv", SetLastError = true)] public static extern bool EndDocPrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)] public static extern bool StartPagePrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)] public static extern bool EndPagePrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    public static extern bool WritePrinter(IntPtr handle, byte[] data, int count, out int written);
}
'@

$handle = [IntPtr]::Zero
if (-not [RawPrint]::OpenPrinter($Printer, [ref]$handle, [IntPtr]::Zero)) {
    throw "OpenPrinter failed for '$Printer' (Win32 error $([Runtime.InteropServices.Marshal]::GetLastWin32Error())). Check the exact queue name with Get-Printer."
}
try {
    $doc = New-Object RawPrint+DOCINFO
    $doc.pDocName = "S2 " + (Split-Path $Path -Leaf)
    $doc.pDataType = 'RAW'
    if ([RawPrint]::StartDocPrinter($handle, 1, $doc) -eq 0) {
        throw "StartDocPrinter failed (RAW rejected by the driver?), error $([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
    }
    [void][RawPrint]::StartPagePrinter($handle)
    $written = 0
    if (-not [RawPrint]::WritePrinter($handle, $bytes, $bytes.Length, [ref]$written)) {
        throw "WritePrinter failed, error $([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
    }
    [void][RawPrint]::EndPagePrinter($handle)
    [void][RawPrint]::EndDocPrinter($handle)
    Write-Host "Sent $written of $($bytes.Length) bytes to '$Printer' as RAW."
}
finally {
    [void][RawPrint]::ClosePrinter($handle)
}
