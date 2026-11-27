#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Removes the KILIAN Label Connector service of one printer, or the legacy 006 installation.

.DESCRIPTION
    Implements contracts/connector.md, "Install" (uninstall).

    -PrinterId <id>: stops and deletes the service KilianPrinter_<id:N> and removes its configuration folder
    C:\ProgramData\KILIAN\Printers\<id>. The certificate CN=kilian-printer-<id> stays in LocalMachine\My unless
    -RemoveCertificate is given, because KILIAN may still refer to it. Remove the printer's certificate reference in KILIAN first.

    -Legacy: stops and deletes the 006 service KilianLabelConnector and removes its certificate CN=kilian-label-connector
    from LocalMachine\My (FR-023).

    The shared program files in the install directory are removed only when no other KILIAN printer service and no legacy
    service remains. The Event Log source is kept, so that earlier events stay readable.

.PARAMETER PrinterId
    The id of the printer whose service is removed (a GUID).

.PARAMETER RemoveCertificate
    Also removes every "CN=kilian-printer-<id>" certificate of that printer from LocalMachine\My.

.PARAMETER Legacy
    Removes the 006 installation: the service KilianLabelConnector and its certificate.

.PARAMETER InstallDir
    The install directory of the shared binaries. Default: C:\Program Files\KILIAN Label Connector.

.EXAMPLE
    .\uninstall.ps1 -PrinterId 3f2c9a1e-7b1d-4c55-9a0e-2d6f1b8e4c10

.EXAMPLE
    .\uninstall.ps1 -PrinterId 3f2c9a1e-7b1d-4c55-9a0e-2d6f1b8e4c10 -RemoveCertificate

.EXAMPLE
    .\uninstall.ps1 -Legacy
#>
[CmdletBinding()]
param(
    [string] $PrinterId,
    [switch] $RemoveCertificate,
    [switch] $Legacy,
    [string] $InstallDir = 'C:\Program Files\KILIAN Label Connector'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $PrinterId -and -not $Legacy) {
    throw 'Pass -PrinterId <id> to remove one printer, or -Legacy to remove the 006 installation.'
}

$LegacyServiceName = 'KilianLabelConnector'
$LegacyCertificateSubject = 'CN=kilian-label-connector'
$ConfigRoot = 'C:\ProgramData\KILIAN\Printers'

function Remove-ConnectorService([string] $Name) {
    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if (-not $service) {
        Write-Host "==> The service $Name is not installed"
        return
    }

    if ($service.Status -ne 'Stopped') {
        Write-Host "==> Stopping $Name"
        Stop-Service -Name $Name -Force
        $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
    }

    Write-Host "==> Deleting the service $Name"
    & sc.exe delete $Name | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "sc.exe could not delete $Name."
    }

    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Service -Name $Name -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 1
    }
}

function Remove-ConnectorCertificates([string] $Subject) {
    $certificates = @(Get-ChildItem -Path 'Cert:\LocalMachine\My' | Where-Object { $_.Subject -eq $Subject })
    if ($certificates.Count -eq 0) {
        Write-Host "==> No $Subject certificate in LocalMachine\My"
    }

    foreach ($certificate in $certificates) {
        Write-Host "==> Removing certificate $($certificate.Thumbprint)"
        Remove-Item -LiteralPath "Cert:\LocalMachine\My\$($certificate.Thumbprint)" -Force
    }
}

if ($PrinterId) {
    $printerGuid = [Guid]::Parse($PrinterId)
    $id = $printerGuid.ToString('D')
    $serviceName = 'KilianPrinter_' + $printerGuid.ToString('N')
    $certificateSubject = "CN=kilian-printer-$id"

    # 1. Service
    Remove-ConnectorService $serviceName

    # 2. Configuration of this printer
    $configDir = Join-Path $ConfigRoot $id
    if (Test-Path -LiteralPath $configDir) {
        Write-Host "==> Removing $configDir"
        Remove-Item -LiteralPath $configDir -Recurse -Force
    }

    # 3. Certificate, only on request
    if ($RemoveCertificate) {
        Remove-ConnectorCertificates $certificateSubject
    }
    else {
        Write-Host "The certificate $certificateSubject was kept. Pass -RemoveCertificate to remove it."
    }
}

if ($Legacy) {
    # 006 installation (FR-023)
    Remove-ConnectorService $LegacyServiceName
    Remove-ConnectorCertificates $LegacyCertificateSubject
}

# 4. Shared program files: only when no connector service is left. This script is removed last, by hand, with the folder.
$remaining = @(Get-Service -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'KilianPrinter_*' -or $_.Name -eq $LegacyServiceName })
if ($remaining.Count -eq 0) {
    foreach ($file in @('Kilian.LabelConnector.exe', 'appsettings.json', 'install.ps1')) {
        $path = Join-Path $InstallDir $file
        if (Test-Path -LiteralPath $path) {
            Write-Host "==> Removing $path"
            Remove-Item -LiteralPath $path -Force
        }
    }

    Write-Host ''
    Write-Host "Uninstalled. Delete the folder $InstallDir (with uninstall.ps1) when you no longer need it."
}
else {
    Write-Host ''
    Write-Host "Program files kept: $($remaining.Count) other KILIAN connector service(s) still use them."
}
