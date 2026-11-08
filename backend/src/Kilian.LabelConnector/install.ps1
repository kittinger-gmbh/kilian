#Requires -RunAsAdministrator
<#
.SYNOPSIS
    Installs or reconfigures the KILIAN Label Connector on the print server.

.DESCRIPTION
    Implements contracts/connector.md, "Install". Run as administrator on the print server.

    Default run:
      1. Uses the certificate given by -CertificateThumbprint, else reuses a valid "CN=kilian-label-connector" certificate in
         LocalMachine\My, else creates one (non-exportable key).
      2. Copies Kilian.LabelConnector.exe and the scripts to the install directory.
      3. Creates the Event Log source and the service KilianLabelConnector (automatic start, restart after 1 minute, runs as
         the virtual account NT SERVICE\KilianLabelConnector). The service is created but not started: the identity does not
         exist yet.
      4. Grants that account read access to the certificate's private key.
      5. Writes the public certificate as Base64 DER to kilian-label-connector.cer (or kilian-label-connector-<thumbprint>.cer
         for a renewed certificate) in the current directory, and prints the thumbprint.
      6. Writes appsettings.json from the parameters. Values that are not given are kept from an existing appsettings.json.
         If the service is running, it is restarted.

    -RenewCertificate creates a new certificate next to the old one, writes its .cer and prints it. It changes nothing else.
    After the identity deployment, run install.ps1 -CertificateThumbprint <new thumbprint> to switch to it; the other values
    are kept from appsettings.json.

    The connector client id (Connector:ClientId) comes from the identity deployment (labelConnectorClientId). Pass it with
    -ConnectorClientId, or set it in appsettings.json. Until it is set the service refuses to start and says which key is missing.

.PARAMETER KilianBaseUrl
    KILIAN's origin, for example https://kilian.example.at.

.PARAMETER TenantId
    The Entra tenant id.

.PARAMETER KilianClientId
    The client id of KILIAN's own app registration. The scope becomes api://<KilianClientId>/.default.

.PARAMETER ConnectorClientId
    The client id of kilian-label-connector-prod (Connector:ClientId).

.PARAMETER PrinterName
    The print queue name, for example "DYMO LabelWriter 450".

.PARAMETER CertificateThumbprint
    The thumbprint of an existing certificate in LocalMachine\My to use instead of creating one.

.PARAMETER RenewCertificate
    Creates a new certificate and prints it. Does not change the configuration.

.PARAMETER DotTab
    Printer:DotTab, from the printer spike.

.PARAMETER TopOffsetLines
    Printer:TopOffsetLines, from the printer spike.

.PARAMETER LabelLines
    Printer:LabelLines, the label pitch in raster lines, from the printer spike.

.PARAMETER InstallDir
    The install directory. Default: C:\Program Files\KILIAN Label Connector.

.EXAMPLE
    .\install.ps1 -KilianBaseUrl https://kilian.example.at -TenantId <tenant> -KilianClientId <kilian client id> -PrinterName "DYMO LabelWriter 450"

.EXAMPLE
    .\install.ps1 -RenewCertificate
#>
[CmdletBinding()]
param(
    [string] $KilianBaseUrl,
    [string] $TenantId,
    [string] $KilianClientId,
    [string] $ConnectorClientId,
    [string] $PrinterName,
    [string] $CertificateThumbprint,
    [switch] $RenewCertificate,
    [Nullable[int]] $DotTab,
    [Nullable[int]] $TopOffsetLines,
    [Nullable[int]] $LabelLines,
    [string] $InstallDir = 'C:\Program Files\KILIAN Label Connector'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$ServiceName = 'KilianLabelConnector'
$DisplayName = 'KILIAN Label Connector'
$EventSource = 'KILIAN Label Connector'
$CertificateSubject = 'CN=kilian-label-connector'
$ServiceAccount = "NT SERVICE\$ServiceName"
$ExeName = 'Kilian.LabelConnector.exe'
$ConfigPath = Join-Path $InstallDir 'appsettings.json'
$OutputDir = (Get-Location).Path

function Write-Step([string] $Message) {
    Write-Host "==> $Message"
}

function New-ConnectorCertificate {
    Write-Step 'Creating a certificate (non-exportable key, valid for 2 years)'
    return New-SelfSignedCertificate `
        -Subject $CertificateSubject `
        -CertStoreLocation 'Cert:\LocalMachine\My' `
        -KeyExportPolicy NonExportable `
        -KeySpec Signature `
        -NotAfter (Get-Date).AddYears(2)
}

function Export-PublicCertificate($Certificate, [string] $FileName) {
    $path = Join-Path $OutputDir $FileName
    # Base64 DER, one line: the value that infra/identity.bicep takes as labelConnectorCertificate.
    [IO.File]::WriteAllText($path, [Convert]::ToBase64String($Certificate.RawData), [Text.Encoding]::ASCII)
    return $path
}

function Grant-KeyRead($Certificate, [string] $Account) {
    Write-Step "Granting $Account read access to the private key"
    $key = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($Certificate)
    if ($null -eq $key) {
        throw 'The certificate has no RSA private key.'
    }

    if ($key -is [Security.Cryptography.RSACng]) {
        $keyFile = $key.Key.UniqueName
        $keyDir = Join-Path $env:ProgramData 'Microsoft\Crypto\Keys'
    }
    else {
        $keyFile = $key.CspKeyContainerInfo.UniqueKeyContainerName
        $keyDir = Join-Path $env:ProgramData 'Microsoft\Crypto\RSA\MachineKeys'
    }

    $keyPath = Join-Path $keyDir $keyFile
    if (-not (Test-Path -LiteralPath $keyPath)) {
        throw "The private key file was not found: $keyPath"
    }

    $acl = Get-Acl -LiteralPath $keyPath
    $rule = New-Object Security.AccessControl.FileSystemAccessRule($Account, 'Read', 'Allow')
    $acl.AddAccessRule($rule)
    Set-Acl -LiteralPath $keyPath -AclObject $acl
}

# Certificate-only run: renew and print, nothing else changes.
if ($RenewCertificate) {
    $certificate = New-ConnectorCertificate
    $cerPath = Export-PublicCertificate $certificate ("kilian-label-connector-{0}.cer" -f $certificate.Thumbprint.Substring(0, 8))
    Write-Host ''
    Write-Host "New certificate thumbprint: $($certificate.Thumbprint)"
    Write-Host "Expires: $($certificate.NotAfter.ToString('yyyy-MM-dd'))"
    Write-Host "Public certificate: $cerPath"
    Write-Host 'Deploy the identity with this certificate, then run:'
    Write-Host "  .\install.ps1 -CertificateThumbprint $($certificate.Thumbprint)"
    return
}

# Values: parameters first, then the existing appsettings.json (reinstall or certificate switch), then the defaults.
$existingConnector = @{}
$existingPrinter = @{}
if (Test-Path -LiteralPath $ConfigPath) {
    $existing = Get-Content -Raw -LiteralPath $ConfigPath | ConvertFrom-Json
    if ($existing.Connector) {
        foreach ($property in $existing.Connector.PSObject.Properties) { $existingConnector[$property.Name] = $property.Value }
    }

    if ($existing.Printer) {
        foreach ($property in $existing.Printer.PSObject.Properties) { $existingPrinter[$property.Name] = $property.Value }
    }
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

$baseUrl = Get-Value $KilianBaseUrl $existingConnector['KilianBaseUrl'] ''
$tenant = Get-Value $TenantId $existingConnector['TenantId'] ''
$connectorClient = Get-Value $ConnectorClientId $existingConnector['ClientId'] '<client id of kilian-label-connector-prod>'
$scope = if ($KilianClientId) { "api://$KilianClientId/.default" } else { Get-Value '' $existingConnector['KilianScope'] '' }
$printer = Get-Value $PrinterName $existingConnector['PrinterName'] 'DYMO LabelWriter 450'
$dotTab = Get-IntValue $DotTab $existingPrinter['DotTab'] 0
$topOffset = Get-IntValue $TopOffsetLines $existingPrinter['TopOffsetLines'] 0
$pitch = Get-IntValue $LabelLines $existingPrinter['LabelLines'] 300

Assert-Set $baseUrl 'KilianBaseUrl (-KilianBaseUrl)'
Assert-Set $tenant 'TenantId (-TenantId)'
Assert-Set $scope 'KilianScope (-KilianClientId)'
Assert-Set $printer 'PrinterName (-PrinterName)'

# 1. Certificate
if ($CertificateThumbprint) {
    $certificate = Get-Item -LiteralPath "Cert:\LocalMachine\My\$CertificateThumbprint" -ErrorAction Stop
    Write-Step "Using certificate $($certificate.Thumbprint)"
}
else {
    $certificate = Get-ChildItem -Path 'Cert:\LocalMachine\My' |
        Where-Object { $_.Subject -eq $CertificateSubject -and $_.NotAfter -gt (Get-Date) } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1
    if ($certificate) {
        Write-Step "Reusing the valid certificate $($certificate.Thumbprint)"
    }
    else {
        $certificate = New-ConnectorCertificate
    }
}

# Stop a running service before its files are replaced.
$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($service -and $service.Status -ne 'Stopped') {
    Write-Step 'Stopping the running service to replace its files'
    Stop-Service -Name $ServiceName -Force
    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
}

# 2. Files
Write-Step "Copying the connector to $InstallDir"
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
$sourceDir = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\')
$targetDir = [IO.Path]::GetFullPath($InstallDir).TrimEnd('\')
if ($sourceDir -ne $targetDir) {
    foreach ($file in @($ExeName, 'install.ps1', 'uninstall.ps1')) {
        $source = Join-Path $sourceDir $file
        if (-not (Test-Path -LiteralPath $source)) {
            throw "The file $file was not found next to install.ps1."
        }

        Copy-Item -LiteralPath $source -Destination $InstallDir -Force
    }
}

$exePath = Join-Path $InstallDir $ExeName

# 3. Event Log source
if (-not [Diagnostics.EventLog]::SourceExists($EventSource)) {
    Write-Step "Creating the Event Log source '$EventSource'"
    New-EventLog -LogName Application -Source $EventSource
}

# 4. Service: automatic start, restart after 1 minute, virtual service account.
if (-not $service) {
    Write-Step "Creating the service $ServiceName (not started)"
    New-Service -Name $ServiceName -BinaryPathName ('"{0}"' -f $exePath) -DisplayName $DisplayName `
        -Description 'Prints KILIAN labels on the shop label printer.' -StartupType Automatic | Out-Null
}
else {
    Set-Service -Name $ServiceName -StartupType Automatic
}

& sc.exe config $ServiceName "binPath=" ('"{0}"' -f $exePath) | Out-Null
& sc.exe config $ServiceName obj= $ServiceAccount | Out-Null
if ($LASTEXITCODE -ne 0) { throw "sc.exe could not set the service account to $ServiceAccount." }
& sc.exe failure $ServiceName reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'sc.exe could not set the recovery actions.' }

# 5. Key access for the service account. The account exists only once the service does, so this runs after step 4.
Grant-KeyRead $certificate $ServiceAccount

# 6. Public certificate for the identity deployment
$cerPath = Export-PublicCertificate $certificate 'kilian-label-connector.cer'

# 7. Configuration
Write-Step "Writing $ConfigPath"
$config = [ordered]@{
    Connector = [ordered]@{
        KilianBaseUrl = $baseUrl
        TenantId = $tenant
        ClientId = $connectorClient
        KilianScope = $scope
        CertificateThumbprint = $certificate.Thumbprint
        PrinterName = $printer
    }
    Printer = [ordered]@{
        Model = 'LW450'
        Dpi = 300
        DotTab = $dotTab
        TopOffsetLines = $topOffset
        LabelLines = $pitch
    }
}
$json = $config | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText($ConfigPath, $json, (New-Object Text.UTF8Encoding($false)))

# 8. Summary
Write-Host ''
Write-Host "Certificate thumbprint: $($certificate.Thumbprint)"
Write-Host "Expires: $($certificate.NotAfter.ToString('yyyy-MM-dd'))"
Write-Host "Public certificate: $cerPath"

$service = Get-Service -Name $ServiceName
if ($service.Status -eq 'Running') {
    Write-Step 'Restarting the service with the new configuration'
    Restart-Service -Name $ServiceName
}
else {
    Write-Host 'The service is installed but not started. Start it after the identity deployment:'
    Write-Host "  Start-Service $ServiceName"
}
