# KILIAN Label Connector

The label connector is a Windows service that receives print jobs from KILIAN and sends them to a label printer on the shop's
print server. It has no inbound port and holds no business data. The contract is in
[contracts/connector.md](../../../specs/011-printer-selection/contracts/connector.md); the 006 installation it replaces is
described in [specs/006-label-printing/quickstart.md](../../../specs/006-label-printing/quickstart.md#shop-setup).

## One installation per printer

Each label printer has its own installation: one Windows service `KilianPrinter_<printerId>`, one certificate
`CN=kilian-printer-<printerId>` in `LocalMachine\My` and one configuration
`C:\ProgramData\KILIAN\Printers\<printerId>\appsettings.json`. Several installations may run on the same computer; they share
the program files in `C:\Program Files\KILIAN Label Connector\`.

The printer id is shown on the printer's details page in KILIAN, together with the install command filled in except for the
Windows queue name (`-PrinterName`). Run the command in an administrator PowerShell on the computer the printer is connected to:

```powershell
.\install.ps1 -PrinterId <printer id> -KilianBaseUrl <KILIAN address> -TenantId <tenant id> `
  -KilianClientId <KILIAN client id> -ConnectorClientId <connector client id> -PrinterName "<Druckerwarteschlange>"
```

The script:

1. reuses a valid certificate of the printer or creates one (CNG key, non-exportable, 2 years);
2. copies the program files if they are missing or older;
3. creates the service (automatic start, virtual account `NT SERVICE\KilianPrinter_<printerId>`, which alone may read the key);
4. writes the configuration and `kilian-printer-<printerId>.cer` to the current directory.

The script ends with "Nächster Schritt: Diese Datei in KILIAN beim Drucker unter „Zertifikat hochladen“ auswählen."

## Certificate upload

1. In KILIAN, open the printer under **Administration › Drucker** and choose **Zertifikat hochladen**.
2. Select the `.cer` file written by `install.ps1`. The file is the public certificate in PEM format (`-----BEGIN CERTIFICATE-----`).
   KILIAN stores the public certificate, writes its key credential to the connector app registration and shows the expiry date
   and thumbprint. Files written by versions 1.0.0 and 1.0.1, which hold the bare Base64 of the same certificate without the PEM
   lines, are accepted too.
3. The service keeps running. Until the certificate is uploaded it logs that KILIAN refuses it and retries every 5 minutes, so
   no restart is needed after the upload.

A connector that presents a certificate KILIAN does not know for this printer is refused (the printer shows the refused
attempt on its details page).

## Renewing the access ("Zugang erneuern")

```powershell
.\install.ps1 -PrinterId <printer id> -RenewCertificate
```

A new certificate is created next to the old one. The script asks whether the new `.cer` file has been uploaded in KILIAN
("Zugang erneuern"). Answer `j` to switch the configuration to the new certificate and restart the service; answer `n` to keep
the configuration unchanged (the new certificate stays in `LocalMachine\My`, and running the command again creates another one).

## Troubleshooting

- **"The private key file was not found" while granting read access to the key.** This happened with version 1.0.0, whose
  certificate key is a legacy CAPI key, and the 1.0.0 script looked for it in the wrong folder. Re-run the newer
  `install.ps1` with the same `-PrinterId` and parameters: it reuses the existing certificate, finds its key in
  `%ProgramData%\Microsoft\Crypto\RSA\MachineKeys` and grants the service account read access. No new certificate is needed,
  so the upload in KILIAN stays valid.

## Removing one printer

```powershell
.\uninstall.ps1 -PrinterId <printer id>                        # removes the service and the configuration
.\uninstall.ps1 -PrinterId <printer id> -RemoveCertificate     # also removes the certificate
```

The program files stay while other installations use them. To withdraw the access in KILIAN instead ("Zugang entziehen"),
use the printer's details page: the connector is refused from then on, and the service keeps running until it is removed here.

## Replacing the 006 installation

The single 006 service `KilianLabelConnector` is removed with:

```powershell
.\uninstall.ps1 -Legacy                       # removes the service and its certificate (FR-023)
```

Then install each printer with `install.ps1 -PrinterId …` as above. Labels are printed through a printer only after its
installation is running and its certificate is uploaded.

## Checks

- The Windows Event Log, source `KILIAN Label Connector`, records every job and command (with `printerId`), state reports
  (on change) and refused assertions (Error).
- The printer's status and queue are shown in KILIAN on its printer page ("Druckerstatus").

## Releases

The connector is released on GitHub by the workflow `connector-release` (`.github/workflows/connector-release.yml`). To cut a
release, tag the commit with a version and push the tag:

```bash
git tag connector-v1.0.0
git push origin connector-v1.0.0
```

The version is the part after `connector-v` and must be semver (`1.0.0`, or `1.1.0-rc.1` for a pre-release, which GitHub marks
as pre-release). To rebuild an existing tag, run the workflow manually in GitHub Actions and enter the tag.

Each release holds two files:

- `kilian-label-connector-win-x64-<version>.zip`: the self-contained build with `install.ps1`, `uninstall.ps1`,
  `appsettings.json` and this README. This is the package the shop installs.
- `kilian-label-connector-win-x64-<version>.zip.sha256`: the SHA-256 checksum of the zip.

Download both from the release page (**Releases** in the repository). Before installing, verify the zip on the print server in
PowerShell; the hash must match the value in the `.sha256` file:

```powershell
(Get-FileHash -Algorithm SHA256 .\kilian-label-connector-win-x64-<version>.zip).Hash
Get-Content .\kilian-label-connector-win-x64-<version>.zip.sha256
```

The two values are compared case-insensitively; the `.sha256` file starts with the hash, followed by the file name.
