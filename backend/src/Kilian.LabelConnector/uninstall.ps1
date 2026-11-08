#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Stops and removes the KILIAN Label Connector service and its program files.

.DESCRIPTION
    Implements contracts/connector.md, "Install" (uninstall). The service is stopped and deleted, and the program files are
    removed from the install directory. The certificate stays in LocalMachine\My unless -RemoveCertificate is given, because
    the identity may still refer to it. The Event Log source is kept, so that earlier events stay readable.

.PARAMETER RemoveCertificate
    Also removes every "CN=kilian-label-connector" certificate from LocalMachine\My. Remove the identity's reference first.

.PARAMETER InstallDir
    The install directory. Default: C:\Program Files\KILIAN Label Connector.

.EXAMPLE
    .\uninstall.ps1

.EXAMPLE
    .\uninstall.ps1 -RemoveCertificate
#>
[CmdletBinding()]
param(
    [switch] $RemoveCertificate,
    [string] $InstallDir = 'C:\Program Files\KILIAN Label Connector'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$ServiceName = 'KilianLabelConnector'
$CertificateSubject = 'CN=kilian-label-connector'

# 1. Service
$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($service) {
    if ($service.Status -ne 'Stopped') {
        Write-Host "==> Stopping $ServiceName"
        Stop-Service -Name $ServiceName -Force
        $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
    }

    Write-Host "==> Deleting the service $ServiceName"
    & sc.exe delete $ServiceName | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "sc.exe could not delete $ServiceName."
    }
}
else {
    Write-Host "==> The service $ServiceName is not installed"
}

# 2. Program files. This script is removed last, by hand, together with the folder.
foreach ($file in @('Kilian.LabelConnector.exe', 'appsettings.json', 'install.ps1')) {
    $path = Join-Path $InstallDir $file
    if (Test-Path -LiteralPath $path) {
        Write-Host "==> Removing $path"
        Remove-Item -LiteralPath $path -Force
    }
}

# 3. Certificate, only on request
if ($RemoveCertificate) {
    $certificates = @(Get-ChildItem -Path 'Cert:\LocalMachine\My' | Where-Object { $_.Subject -eq $CertificateSubject })
    if ($certificates.Count -eq 0) {
        Write-Host "==> No $CertificateSubject certificate in LocalMachine\My"
    }

    foreach ($certificate in $certificates) {
        Write-Host "==> Removing certificate $($certificate.Thumbprint)"
        Remove-Item -LiteralPath "Cert:\LocalMachine\My\$($certificate.Thumbprint)" -Force
    }
}
else {
    Write-Host 'The certificate was kept. Pass -RemoveCertificate to remove it.'
}

Write-Host ''
Write-Host "Uninstalled. Delete the folder $InstallDir (with uninstall.ps1) when you no longer need it."
