#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Installs, reconfigures or renews the certificate of one KILIAN printer on the computer it is connected to.

.DESCRIPTION
    Implements contracts/connector.md, "Install". Run as administrator on the computer the printer is connected to. One
    installation serves one printer (feature 011): the binaries are shared, everything else is per printer.

    Default run (per printer):
      1. Reuses a valid "CN=kilian-printer-<id>" certificate in LocalMachine\My, else creates one (non-exportable key, 2 years).
      2. Copies Kilian.LabelConnector.exe and the scripts to the install directory when they are missing or older (shared by
         all installations). A running service of another printer keeps its copy locked; stop it first in that case.
      3. Creates the Event Log source and the service KilianPrinter_<id:N> (automatic start, restart after 1 minute, runs as the
         virtual account NT SERVICE\KilianPrinter_<id:N>) with the argument --config
         C:\ProgramData\KILIAN\Printers\<id>\appsettings.json.
      4. Grants only that service account read access to the certificate's private key.
      5. Writes the configuration to C:\ProgramData\KILIAN\Printers\<id>\appsettings.json. Values that are not given are kept
         from an existing configuration of this printer.
      6. Writes the public certificate as kilian-printer-<id>.cer to the current directory and prints the next step.
      7. Starts the service. Until the certificate is uploaded in KILIAN, the service logs the refusal and retries every 5 minutes.

    -RenewCertificate creates a new certificate next to the old one and writes its .cer (kilian-printer-<id>-<thumbprint8>.cer).
    The configuration is switched to the new certificate only after you confirm in this script that you uploaded it in KILIAN
    ("Zugang erneuern"); the service is then restarted. The old certificate stays in LocalMachine\My until uninstall.ps1.
    Other values are not changed by a renewal.

    The connector client id (Connector:ClientId) comes from the identity deployment (labelConnectorClientId). Pass it with
    -ConnectorClientId, or keep it from the existing configuration. Until it is set the service refuses to start and says
    which key is missing.

.PARAMETER PrinterId
    The id of the printer in KILIAN (a GUID). Required for a printer installation. The printer's details page in KILIAN shows the
    complete command line.

.PARAMETER KilianBaseUrl
    KILIAN's origin, for example https://kilian.example.at.

.PARAMETER TenantId
    The Entra tenant id.

.PARAMETER KilianClientId
    The client id of KILIAN's own app registration. The scope becomes api://<KilianClientId>/.default.

.PARAMETER ConnectorClientId
    The client id of kilian-label-connector-prod (Connector:ClientId).

.PARAMETER PrinterName
    The print queue name on this computer, for example "DYMO LabelWriter 450". Required for a new configuration.

.PARAMETER Model
    The printer model, LW450 (labels, the default) or TSP143 (Star receipt printer, feature 012). Written as Printer:Model. A
    reinstall keeps the model of the existing configuration when the parameter is not given. KILIAN refuses jobs of the other
    kind: labels need an LW450, receipts a TSP143.

.PARAMETER RenewCertificate
    Creates a new certificate for this printer, writes its .cer and, after your confirmation in KILIAN, switches to it.

.PARAMETER DotTab
    Printer:DotTab, from the printer spike.

.PARAMETER TopOffsetLines
    Printer:TopOffsetLines, from the printer spike.

.PARAMETER LabelLines
    Printer:LabelLines, the label pitch in raster lines, from the printer spike.

.PARAMETER InstallDir
    The install directory for the shared binaries. Default: C:\Program Files\KILIAN Label Connector.

.EXAMPLE
    .\install.ps1 -PrinterId 3f2c9a1e-7b1d-4c55-9a0e-2d6f1b8e4c10 -KilianBaseUrl https://kilian.example.at -TenantId <tenant> -KilianClientId <kilian client id> -PrinterName "DYMO LabelWriter 450"

.EXAMPLE
    .\install.ps1 -PrinterId 3f2c9a1e-7b1d-4c55-9a0e-2d6f1b8e4c10 -RenewCertificate

.EXAMPLE
    .\install.ps1 -PrinterId 3f2c9a1e-7b1d-4c55-9a0e-2d6f1b8e4c10 -KilianBaseUrl https://kilian.example.at -TenantId <tenant> -KilianClientId <kilian client id> -PrinterName "DYMO LabelWriter 450"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $PrinterId,
    [string] $KilianBaseUrl,
    [string] $TenantId,
    [string] $KilianClientId,
    [string] $ConnectorClientId,
    [string] $PrinterName,
    [ValidateSet('LW450', 'TSP143')] [string] $Model,
    [switch] $RenewCertificate,
    [Nullable[int]] $DotTab,
    [Nullable[int]] $TopOffsetLines,
    [Nullable[int]] $LabelLines,
    [string] $InstallDir = 'C:\Program Files\KILIAN Label Connector'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$EventSource = 'KILIAN Label Connector'
$ExeName = 'Kilian.LabelConnector.exe'
$OutputDir = (Get-Location).Path

try {
    $printerGuid = [Guid]::Parse($PrinterId)
}
catch {
    throw '-PrinterId must be the printer id (a GUID) from its details page in KILIAN.'
}

$Id = $printerGuid.ToString('D')
$ServiceName = 'KilianPrinter_' + $printerGuid.ToString('N')
$ServiceAccount = "NT SERVICE\$ServiceName"
$DisplayName = "KILIAN Label Connector ($Id)"
$ServiceDescription = "Prints KILIAN labels on the shop label printer ($Id)."
$CertificateSubject = "CN=kilian-printer-$Id"
$CertificatePrefix = "kilian-printer-$Id"
$ConfigDir = Join-Path 'C:\ProgramData\KILIAN\Printers' $Id
$InstallHint = "-PrinterId $Id"
$NextStepText = 'Nächster Schritt: Diese Datei in KILIAN beim Drucker unter „Zertifikat hochladen“ auswählen.'
$RenewStepText = 'Nächster Schritt: Diese Datei in KILIAN beim Drucker unter „Zugang erneuern“ hochladen.'

$ConfigPath = Join-Path $ConfigDir 'appsettings.json'

function Write-Step([string] $Message) {
    Write-Host "==> $Message"
}

function New-ConnectorCertificate {
    # CNG key (not the legacy CAPI provider): its file is in %ProgramData%\Microsoft\Crypto\Keys, which Grant-KeyRead expects.
    Write-Step 'Creating a certificate (CNG key, non-exportable, valid for 2 years)'
    return New-SelfSignedCertificate `
        -Subject $CertificateSubject `
        -CertStoreLocation 'Cert:\LocalMachine\My' `
        -Provider 'Microsoft Software Key Storage Provider' `
        -KeyAlgorithm RSA `
        -KeyLength 2048 `
        -KeyUsage DigitalSignature `
        -KeyExportPolicy NonExportable `
        -NotAfter (Get-Date).AddYears(2)
}

function Get-ValidConnectorCertificate {
    return Get-ChildItem -Path 'Cert:\LocalMachine\My' |
        Where-Object { $_.Subject -eq $CertificateSubject -and $_.NotBefore -le (Get-Date) -and $_.NotAfter -gt (Get-Date) } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1
}

function Export-PublicCertificate($Certificate, [string] $FileName) {
    $path = Join-Path $OutputDir $FileName
    # Public certificate as PEM (ASCII, CRLF, 64-character lines), the format KILIAN's "Zertifikat hochladen" reads.
    $base64 = [Convert]::ToBase64String($Certificate.RawData)
    $lines = @(for ($offset = 0; $offset -lt $base64.Length; $offset += 64) {
            $base64.Substring($offset, [Math]::Min(64, $base64.Length - $offset))
        })
    $pem = (@('-----BEGIN CERTIFICATE-----') + $lines + @('-----END CERTIFICATE-----')) -join "`r`n"
    [IO.File]::WriteAllText($path, $pem + "`r`n", [Text.Encoding]::ASCII)
    return $path
}

# Finds the file of the certificate's private key. CNG keys live in Microsoft\Crypto\Keys; keys created by version 1.0.0 (CAPI,
# -KeySpec Signature) live in Microsoft\Crypto\RSA\MachineKeys, and may be reported as RSACng on .NET Framework, so every
# candidate name is looked up in every key directory.
function Find-KeyFile($Certificate) {
    $keyDirs = @(
        (Join-Path $env:ProgramData 'Microsoft\Crypto\Keys'),
        (Join-Path $env:ProgramData 'Microsoft\Crypto\RSA\MachineKeys'),
        (Join-Path $env:ProgramData 'Microsoft\Crypto\SystemKeys')
    )

    $key = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($Certificate)
    if ($null -eq $key) {
        throw 'The certificate has no RSA private key.'
    }

    $names = @()
    if ($key -is [Security.Cryptography.RSACng]) {
        $names += $key.Key.UniqueName
    }
    elseif ($key -is [Security.Cryptography.RSACryptoServiceProvider]) {
        $names += $key.CspKeyContainerInfo.UniqueKeyContainerName
    }

    # On .NET Framework the CAPI container name can also be read through the certificate; this throws for CNG keys.
    try {
        $names += $Certificate.PrivateKey.CspKeyContainerInfo.UniqueKeyContainerName
    }
    catch {
        Write-Verbose 'The certificate has no CAPI key container; using the CNG key name.'
    }

    $names = @($names | Where-Object { -not [string]::IsNullOrWhiteSpace([string] $_) } | Select-Object -Unique)
    if ($names.Count -eq 0) {
        throw 'The key container name of the certificate could not be read.'
    }

    $tried = @()
    foreach ($dir in $keyDirs) {
        foreach ($name in $names) {
            $path = Join-Path $dir $name
            $tried += $path
            if (Test-Path -LiteralPath $path -PathType Leaf) {
                return $path
            }
        }
    }

    throw "The private key file was not found. Tried: $($tried -join '; ')"
}

function Grant-KeyRead($Certificate, [string] $Account) {
    Write-Step "Granting $Account read access to the private key"
    $keyPath = Find-KeyFile $Certificate

    $acl = Get-Acl -LiteralPath $keyPath
    $rule = New-Object Security.AccessControl.FileSystemAccessRule($Account, 'Read', 'Allow')
    $acl.AddAccessRule($rule)
    Set-Acl -LiteralPath $keyPath -AclObject $acl
}

function Read-ExistingConfig {
    $connector = @{}
    $printer = @{}
    if (Test-Path -LiteralPath $ConfigPath) {
        $existing = Get-Content -Raw -LiteralPath $ConfigPath | ConvertFrom-Json
        if ($existing.PSObject.Properties['Connector']) {
            foreach ($property in $existing.Connector.PSObject.Properties) { $connector[$property.Name] = $property.Value }
        }

        if ($existing.PSObject.Properties['Printer']) {
            foreach ($property in $existing.Printer.PSObject.Properties) { $printer[$property.Name] = $property.Value }
        }
    }

    return @{ Connector = $connector; Printer = $printer }
}

function Get-Value([string] $Parameter, $Existing, [string] $Default) {
    if (-not [string]::IsNullOrWhiteSpace($Parameter)) { return $Parameter }
    if (-not [string]::IsNullOrWhiteSpace([string] $Existing)) { return [string] $Existing }
    return $Default
}

function Get-IntValue($Parameter, $Existing, [int] $Default) {
    if ($null -ne $Parameter) { return [int] $Parameter }
    if ($null -ne $Existing) { return [int] $Existing }
    return $Default
}

function Assert-Set([string] $Value, [string] $Key) {
    if ([string]::IsNullOrWhiteSpace($Value) -or $Value.Contains('<')) {
        throw "Missing value for $Key. Pass the parameter (see Get-Help .\install.ps1 -Full)."
    }
}

function Write-Config($Connector, $Printer) {
    New-Item -ItemType Directory -Force -Path $ConfigDir | Out-Null
    Write-Step "Writing $ConfigPath"
    $config = [ordered]@{
        Connector = [ordered]@{
            KilianBaseUrl = $Connector.KilianBaseUrl
            TenantId = $Connector.TenantId
            ClientId = $Connector.ClientId
            KilianScope = $Connector.KilianScope
            PrinterId = $Id
            CertificateThumbprint = $Connector.CertificateThumbprint
            PrinterName = $Connector.PrinterName
        }
        Printer = [ordered]@{
            Model = if ($Printer.Model) { [string] $Printer.Model } else { 'LW450' }
            Dpi = 300
            DotTab = $Printer.DotTab
            TopOffsetLines = $Printer.TopOffsetLines
            LabelLines = $Printer.LabelLines
        }
    }
    $json = $config | ConvertTo-Json -Depth 5
    [IO.File]::WriteAllText($ConfigPath, $json, (New-Object Text.UTF8Encoding($false)))
}

function Wait-ServiceGone([string] $Name) {
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Service -Name $Name -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 1
    }

    if (Get-Service -Name $Name -ErrorAction SilentlyContinue) {
        throw "The service $Name is still registered after 60 seconds. Restart the computer and run the script again."
    }
}

# Renewal: new certificate next to the old one, the configuration switches only after the Admin confirms the upload.
if ($RenewCertificate) {
    $existing = Read-ExistingConfig
    if ($existing.Connector.Count -eq 0) {
        throw "No configuration for $Id at $ConfigPath. Run install.ps1 $InstallHint first."
    }

    $service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if (-not $service) {
        throw "The service $ServiceName is not installed. Run install.ps1 $InstallHint first."
    }

    $certificate = New-ConnectorCertificate
    Grant-KeyRead $certificate $ServiceAccount
    $cerPath = Export-PublicCertificate $certificate ("{0}-{1}.cer" -f $CertificatePrefix, $certificate.Thumbprint.Substring(0, 8))

    Write-Host ''
    Write-Host "New certificate thumbprint: $($certificate.Thumbprint)"
    Write-Host "Expires: $($certificate.NotAfter.ToString('yyyy-MM-dd'))"
    Write-Host "Public certificate: $cerPath"
    Write-Host $RenewStepText
    Write-Host ''

    $answer = Read-Host 'Haben Sie die Datei in KILIAN hochgeladen? Mit j wird die Konfiguration auf das neue Zertifikat umgestellt, mit n bleibt sie unverändert'
    if ($answer -notmatch '^(j|J|y|Y|ja|yes)$') {
        Write-Host 'The configuration is unchanged. The new certificate stays in LocalMachine\My; run -RenewCertificate again to create another one.'
        return
    }

    $connector = $existing.Connector.Clone()
    $connector['CertificateThumbprint'] = $certificate.Thumbprint
    Write-Config $connector $existing.Printer

    Write-Step 'Restarting the service with the new certificate'
    Restart-Service -Name $ServiceName
    Write-Host "The service now uses $($certificate.Thumbprint)."
    return
}

# Values: parameters first, then this installation's existing configuration (reinstall), then the defaults.
$existing = Read-ExistingConfig
$existingConnector = $existing.Connector
$existingPrinter = $existing.Printer

$baseUrl = Get-Value $KilianBaseUrl $existingConnector['KilianBaseUrl'] ''
$tenant = Get-Value $TenantId $existingConnector['TenantId'] ''
$connectorClient = Get-Value $ConnectorClientId $existingConnector['ClientId'] '<client id of kilian-label-connector-prod>'
$scope = if ($KilianClientId) { "api://$KilianClientId/.default" } else { Get-Value '' $existingConnector['KilianScope'] '' }

Assert-Set $baseUrl 'KilianBaseUrl (-KilianBaseUrl)'
Assert-Set $tenant 'TenantId (-TenantId)'
Assert-Set $scope 'KilianScope (-KilianClientId)'

$printer = Get-Value $PrinterName $existingConnector['PrinterName'] ''
$selectedModel = Get-Value $Model $existingPrinter['Model'] 'LW450'
$dotTab = Get-IntValue $DotTab $existingPrinter['DotTab'] 0
$topOffset = Get-IntValue $TopOffsetLines $existingPrinter['TopOffsetLines'] 0
$pitch = Get-IntValue $LabelLines $existingPrinter['LabelLines'] 300
Assert-Set $printer 'PrinterName (-PrinterName)'

# Stop a running service of this printer before its files and registration are replaced.
$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($service -and $service.Status -ne 'Stopped') {
    Write-Step "Stopping $ServiceName to replace its files"
    Stop-Service -Name $ServiceName -Force
    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
}

# 1. Certificate
$certificate = Get-ValidConnectorCertificate
if ($certificate) {
    Write-Step "Reusing the valid certificate $($certificate.Thumbprint)"
}
else {
    $certificate = New-ConnectorCertificate
}

# 2. Files (shared by all installations): copy when missing or older.
Write-Step "Checking the connector files in $InstallDir"
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
$sourceDir = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\')
$targetDir = [IO.Path]::GetFullPath($InstallDir).TrimEnd('\')
if ($sourceDir -ne $targetDir) {
    foreach ($file in @($ExeName, 'install.ps1', 'uninstall.ps1')) {
        $source = Join-Path $sourceDir $file
        if (-not (Test-Path -LiteralPath $source)) {
            throw "The file $file was not found next to install.ps1."
        }

        $target = Join-Path $targetDir $file
        $sourceItem = Get-Item -LiteralPath $source
        $targetItem = Get-Item -LiteralPath $target -ErrorAction SilentlyContinue
        if (-not $targetItem -or $sourceItem.LastWriteTimeUtc -gt $targetItem.LastWriteTimeUtc) {
            Write-Step "Copying $file to $InstallDir"
            Copy-Item -LiteralPath $source -Destination $targetDir -Force
        }
    }
}

$exePath = Join-Path $targetDir $ExeName

# 3. Event Log source
if (-not [Diagnostics.EventLog]::SourceExists($EventSource)) {
    Write-Step "Creating the Event Log source '$EventSource'"
    New-EventLog -LogName Application -Source $EventSource
}

# 4. Service: recreated so that its command line carries --config of this printer. Automatic start, restart after 1 minute.
if ($service) {
    Write-Step "Removing the existing service $ServiceName to register it with its configuration"
    & sc.exe delete $ServiceName | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe could not delete $ServiceName." }
    Wait-ServiceGone $ServiceName
}

Write-Step "Creating the service $ServiceName"
New-Service -Name $ServiceName -BinaryPathName ('"{0}" --config "{1}"' -f $exePath, $ConfigPath) -DisplayName $DisplayName `
    -Description $ServiceDescription -StartupType Automatic | Out-Null

& sc.exe config $ServiceName obj= $ServiceAccount | Out-Null
if ($LASTEXITCODE -ne 0) { throw "sc.exe could not set the service account to $ServiceAccount." }
& sc.exe failure $ServiceName reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'sc.exe could not set the recovery actions.' }

# 5. Key access for this service account only. The account exists only once the service does, so this runs after step 4.
Grant-KeyRead $certificate $ServiceAccount

# 6. Configuration of this installation
Write-Config @{
    KilianBaseUrl = $baseUrl
    TenantId = $tenant
    ClientId = $connectorClient
    KilianScope = $scope
    CertificateThumbprint = $certificate.Thumbprint
    PrinterName = $printer
} @{
    Model = $selectedModel
    DotTab = $dotTab
    TopOffsetLines = $topOffset
    LabelLines = $pitch
}

# 7. Public certificate for KILIAN
$cerPath = Export-PublicCertificate $certificate ("{0}.cer" -f $CertificatePrefix)

Write-Host ''
Write-Host "Printer: $Id"
Write-Host "Model: $selectedModel (Printer:Model; change it with -Model LW450 or -Model TSP143)"

Write-Host "Certificate thumbprint: $($certificate.Thumbprint)"
Write-Host "Expires: $($certificate.NotAfter.ToString('yyyy-MM-dd'))"
Write-Host "Public certificate: $cerPath"
Write-Host $NextStepText
Write-Host ''

# 8. Start. Until the certificate is uploaded, the service logs the refusal and retries every 5 minutes.
Write-Step "Starting $ServiceName"
Start-Service -Name $ServiceName
