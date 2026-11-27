# Connector Contract: KILIAN ⇄ printer connector installations

**Feature**: [spec.md](../spec.md) | **Research**: [R1–R6, R9](../research.md) | **API**: [openapi.yaml](./openapi.yaml)

Replaces [006 connector.md](../../006-label-printing/contracts/connector.md) where it differs; job document, LW450 encoding,
format check and result retry stay as there. One **installation** = one Windows service serving one printer. Several may run
on the same computer. No inbound port, no business data, no secret.

## Identity

| What | Value |
|---|---|
| App registration (shared) | `kilian-label-connector-<env>`, app role `LabelConnector` |
| Certificate (per installation) | `CN=kilian-printer-<printerId>`, RSA 2048, non-exportable, 2 years, `LocalMachine\My` |
| Entra credential (per printer) | `keyCredentials` entry, `displayName = kilian-printer-<printerId>`, written by KILIAN |
| Web PubSub user | `printer-<printerId>` |
| Windows service | `KilianPrinter_<printerId:N>`, account `NT SERVICE\KilianPrinter_<printerId:N>` |
| Configuration | `C:\ProgramData\KILIAN\Printers\<printerId>\appsettings.json` (service argument `--config`) |

## Every call to KILIAN

1. `Authorization: Bearer <token>`: client credentials with the certificate (`ClientCertificateCredential`), scope
   `api://<kilian client id>/.default`, cached until 5 minutes before expiry (006).
2. `Kilian-Printer-Assertion: <jws>`: made fresh per call (cheap), RS256 with the same key:
   - header `{"alg":"RS256","typ":"JWT","x5t":"<base64url SHA-1 thumbprint>"}`
   - payload `{"sub":"<printerId>","aud":"<KilianBaseUrl>/api/printer-connector","iat":<now>,"exp":<now+120>}`
3. `403` with code `printerAssertionInvalid` means the certificate is not (or no longer) the printer's: log an Event Log
   error "Zertifikat ist in KILIAN nicht für diesen Drucker hinterlegt", stop calling for 5 minutes, then retry from
   negotiate. The service keeps running so an Admin can upload the certificate without a restart.

## Sequence

```text
Connector                      KILIAN                               Web PubSub (hub "labels")
  │ GET /api/printer-connector/negotiate ─▶ assertion ok?            │
  │ ◀──────────── { url for user printer-<id> } ───────────────────── │
  │ ── WebSocket connect ─────────────────────────────────────────────▶│
  │ PUT /api/printer-connector/state {status, queue} ─▶ PrinterStates │
  │                                   │ print (printerId)           │
  │ ◀── {"jobId":"…"} ───────────────────────────── sendToUser(printer-<id>)
  │ GET …/jobs/{id} ─▶ job.PrinterId == sub? else 410                │
  │ POST …/jobs/{id}/result                                           │
  │                                   │ clear queue                 │
  │ ◀── {"commandId":"…","command":"clearQueue"} ── sendToUser(printer-<id>)
  │ POST …/commands/{id}/result {done, removedJobs, removedLabels}    │
  │ PUT …/state (queue now empty)                                     │
```

## Web PubSub

As 006, with the negotiate path `/api/printer-connector/negotiate`. Text frames:

| Frame | Meaning |
|---|---|
| `{"jobId":"<uuid>"}` | a job for this printer (006) |
| `{"commandId":"<uuid>","command":"clearQueue"}` | clear this printer's KILIAN jobs |
| anything else | ignored, warning logged |

KILIAN closes the user's connections when the certificate is replaced or removed or the printer is deleted; the reconnect
then fails at negotiate.

## Worker (one per installation)

Jobs and commands share **one** queue and one consumer, in arrival order (no interleaving, research R6).

- **Job**: 006 steps (de-duplicate, check status, fetch, check format, print, report). The spooler document name is
  `KILIAN <jobId> <labelCount>` (label count = sum of copies).
- **clearQueue**: `EnumJobs` level 1 on the configured queue; for each job whose `pDocument` starts with `KILIAN ` and whose
  `pUserName` is the service account: `SetJob(…, JOB_CONTROL_DELETE)`. Sum `labelCount` from the document names (`0` when
  unparsable; in the state report's queue an unparsable entry counts as `1`, because `labelCount` must be ≥ 1). Report `done` with the counts, or `failed` when the queue cannot be opened; jobs that vanished meanwhile
  are not errors. Then send a state report.
- De-duplication covers command ids as well (last 100 ids).

## State reporting

A timer every **2 s** reads `GetPrinter` level 2 and `EnumJobs` level 1 and builds the report. It is sent with
`PUT /api/printer-connector/state` when it differs from the last report that KILIAN accepted, and always after a (re)connect.
A failed send is retried on the next tick.

| Spooler (first match wins) | `status` |
|---|---|
| `PRINTER_STATUS_OFFLINE`, `NOT_AVAILABLE`, `SERVER_UNKNOWN`, attribute `WORK_OFFLINE`, or queue not found | `switchedOff` |
| `PAUSED` | `paused` |
| `PAPER_OUT`, `PAPER_PROBLEM` | `noLabels` |
| `ERROR`, `PAPER_JAM`, `DOOR_OPEN`, `USER_INTERVENTION` | `error` (`message`: the flag names in German, e.g. "Papierstau") |
| otherwise | `ready` |

| Spooler job (`JOB_STATUS_*`) | queue `state` |
|---|---|
| `PRINTING` | `printing` |
| `ERROR`, `OFFLINE`, `PAPEROUT`, `BLOCKED_DEVQ`, `USER_INTERVENTION` | `error` |
| otherwise | `waiting` |

`handedOverAt` = the job's `Submitted` time (UTC). At most 50 entries, oldest first; the rest counted in `queueMore`. Jobs
of other programs or users are never listed.

The 006 job reason table is unchanged; `printerOffline` now also covers `switchedOff` states.

## Configuration (`appsettings.json` per installation)

```json
{
  "Connector": {
    "KilianBaseUrl": "https://kilian.example.at",
    "TenantId": "<tenant id>",
    "ClientId": "<client id of kilian-label-connector-prod>",
    "KilianScope": "api://<kilian client id>/.default",
    "PrinterId": "<printer id from KILIAN>",
    "CertificateThumbprint": "<thumbprint in LocalMachine\\My>",
    "PrinterName": "DYMO LabelWriter 450"
  },
  "Printer": { "Model": "LW450", "Dpi": 300, "DotTab": 0, "TopOffsetLines": 0, "LabelLines": 300 }
}
```

`PrinterId` must be a GUID; validation names the key as in 006. The certificate's subject must be
`CN=kilian-printer-<PrinterId>`, else the service stops at start with an Event Log error.

## Install (`install.ps1`, administrator, on the computer the printer is connected to)

`.\install.ps1 -PrinterId <id> -KilianBaseUrl … -TenantId … -KilianClientId … -ConnectorClientId … -PrinterName "<queue>"`
(the printer's details page in KILIAN shows this line filled in except `-PrinterName`).

1. Reuse a valid `CN=kilian-printer-<id>` certificate in `LocalMachine\My`, else create one (non-exportable, 2 years).
2. Copy the binaries to `C:\Program Files\KILIAN Label Connector\` if missing or older (shared by all installations).
3. Create the service `KilianPrinter_<id:N>` (automatic, restart after 1 minute, virtual account) with
   `--config C:\ProgramData\KILIAN\Printers\<id>\appsettings.json`; grant only that account read access to the key.
4. Write the configuration; write `kilian-printer-<id>.cer` to the current directory and print:
   "Nächster Schritt: Diese Datei in KILIAN beim Drucker unter „Zertifikat hochladen“ auswählen."
5. Start the service. Until the certificate is uploaded it logs the refusal and retries every 5 minutes (see above).

- `install.ps1 -PrinterId <id> -RenewCertificate`: new certificate next to the old one, switch the configuration after the
  Admin confirms in the script that it was uploaded ("Zugang erneuern" in KILIAN), restart the service.
- `uninstall.ps1 -PrinterId <id>` removes one service and its configuration (`-RemoveCertificate` also the certificate).
- `uninstall.ps1 -Legacy` removes the 006 service `KilianLabelConnector` and its certificate (FR-023).

## Logs (Windows Event Log, source `KILIAN Label Connector`)

006 events, each with `printerId`, plus: state report sent / failed (Information / Warning, only on change), command
handled (Information: commandId, outcome, counts), assertion refused (Error).
