# Connector Contract: KILIAN ⇄ shop label connector

**Feature**: [spec.md](../spec.md) | **Research**: [R1, R2, R5–R7, R9](../research.md) | **API**: [openapi.yaml](./openapi.yaml)

The connector (`Kilian.LabelConnector`) is a Windows service on the shop's print server. It has no inbound port,
no business data and no secret. It knows the printer (model and placement) and nothing about the label layout; KILIAN
knows the label format and layout and nothing about the printer. This file fixes what it exchanges with KILIAN and Web PubSub, and how it is
configured and installed.

## Sequence

```text
Browser        KILIAN (Container App)          Web PubSub (hub "labels")        Connector (shop)          Spooler / LW450
   │ POST /api/label-prints │                          │                             │                         │
   │───────────────────────▶│ validate, snapshot,      │                             │                         │
   │                        │ insert job (Pending)     │                             │                         │
   │                        │ sendToUser ────────────▶ │ ─── text frame {jobId} ───▶ │                         │
   │                        │                          │                             │ GET …/jobs/{id}          │
   │                        │ ◀──────────────────────────────────────────────────────│ (Pending → Fetched)     │
   │                        │ ── 200 job document (images) ─────────────────────────▶ │ encode, RAW job ───────▶│
   │                        │                          │                             │ EndDocPrinter ok         │
   │                        │ ◀──────────────── POST …/jobs/{id}/result {sent} ──────│ (Fetched → Sent)        │
   │ ◀── 200 {outcome:sent} │                          │                             │                         │
```

## Connection to Web PubSub

1. Get a token: client credentials with a certificate (`ClientCertificateCredential`), scope
   `api://<kilian client id>/.default`. The token carries `roles: ["LabelConnector"]`.
2. `GET /api/label-connector/negotiate` returns `{ url }`.
3. Open a `ClientWebSocket` to `url`, with no subprotocol and keep-alive every 30 s.
4. Each incoming **text frame** is the doorbell: JSON `{"jobId":"<uuid>"}`. Anything else is ignored and logged as a
   warning.
5. On close or error, reconnect with back-off of 1, 2, 4 … 60 s, starting again at step 2. The token from step 1 is
   cached until shortly before it expires.

The doorbell is not trusted. The only effect of a doorbell is a `GET` to KILIAN for that id, and KILIAN hands out a
job at most once.

## Job processing (`JobWorker`)

There is a single consumer, and jobs are processed strictly one after another, in arrival order.

1. **De-duplicate**: skip a `jobId` seen among the last 100.
2. **Check the queue**: `GetPrinter` level 2 on the configured queue. A status flag means the job is not fetched, and
   the connector reports `failed` with the matching reason:

   | Status flag | `reason` |
   |---|---|
   | `PRINTER_STATUS_OFFLINE`, or queue not found | `printerOffline` |
   | `PRINTER_STATUS_PAUSED` | `printerPaused` |
   | `PRINTER_STATUS_PAPER_OUT`, `PAPER_PROBLEM` | `paperOut` |
   | `PRINTER_STATUS_ERROR`, `PAPER_JAM`, `DOOR_OPEN`, `NOT_AVAILABLE` | `printerError` |

   The job is not fetched, so no label can print. The result call accepts `failed` for a `Pending` job.
3. **Fetch**: `GET /api/label-connector/jobs/{id}`.
   - `410` means stop and log. It covers already handled, expired and purged jobs.
   - Any other error means log and report nothing, so KILIAN reports `unknown` or `failed` / `notReached` by its own
     timers.
4. **Check the format**: the document's `format` must match the printer profile: dpi 300, label width within the
   head. Every image must be a valid PBM of exactly that size. Otherwise the connector reports `failed` /
   `printerError` and writes an Event Log error naming the mismatch. It never scales.
5. **Print**: `StartDocPrinter` (document name `KILIAN Etiketten {jobId}`, datatype `RAW`), then `WritePrinter` with
   the encoder's output (below) in 16 KB chunks, then `EndDocPrinter`.
   - If an error occurs **before the first byte was written**, the connector reports `failed` / `printerError`.
   - If it occurs **after**, it reports nothing (KILIAN: `unknown`) and writes an Event Log error.
6. **Report**: `POST /api/label-connector/jobs/{id}/result` with `{"outcome":"sent"}`. One retry after 2 s on a
   network error. A `409` is logged, not retried.

## Job document (`GET …/jobs/{id}`)

The job document is `application/json` with `Content-Encoding: gzip`, schema `LabelJobDocument`
([openapi.yaml](./openapi.yaml)):

- `format`: `{ widthMm: 25.4, heightMm: 25.4, dpi: 300 }`, the label format S0929120.
- `labels`: one entry per article in request order, with `copies` (1–50) and `image`, a base64 binary PBM (`P4`) of
  exactly 300 × 300 px, where 1 is black. KILIAN draws everything inside a 1 mm safe area (research R4).

## Printer encoding (`Lw450Encoder`, research R5)

The encoder turns a document into one LabelWriter 450 command stream, produced while it is written to the spooler:

- **Header**: reset, bytes per line, `DotTab`, label length (`LabelLines`), 300 × 300 dpi mode.
- **Labels**: per entry in order, `copies` times: `TopOffsetLines` blank lines, then each image row as one raster line
  (plain, or compressed where that is shorter), then a form feed.
- One image pixel is one printer dot: there is no scaling and no dithering.

Command codes follow DYMO's *LabelWriter 450 Series Technical Reference*. Connector tests compare the encoder's
output byte for byte with committed streams for the golden PBM files.

## Configuration (`appsettings.json` next to `Kilian.LabelConnector.exe`)

```json
{
  "Connector": {
    "KilianBaseUrl": "https://kilian.example.at",
    "TenantId": "<tenant id>",
    "ClientId": "<client id of kilian-label-connector-prod>",
    "KilianScope": "api://<kilian client id>/.default",
    "CertificateThumbprint": "<thumbprint in LocalMachine\\My>",
    "PrinterName": "DYMO LabelWriter 450"
  },
  "Printer": {
    "Model": "LW450",
    "Dpi": 300,
    "DotTab": 0,
    "TopOffsetLines": 0,
    "LabelLines": 300
  }
}
```

`Printer` is the printer profile. `Model` selects the encoder; `LW450` is the only one. The placement values shown are
placeholders: the printer spike sets the defaults ([quickstart](../quickstart.md#printer-spike-first-implementation-task-research-r5)).
A change of roll or printer position is a config change and a service restart, with no KILIAN deployment.

There are no secrets in the file. Ids and thumbprints are not secret. A missing or invalid value stops the service
at start with an Event Log error naming the key.

## Install (`install.ps1`, run as administrator on the print server)

1. If no certificate is given, create one: `New-SelfSignedCertificate -Subject "CN=kilian-label-connector"
   -CertStoreLocation Cert:\LocalMachine\My -KeyExportPolicy NonExportable -KeySpec Signature -NotAfter
   (Get-Date).AddYears(2)`.
2. Grant `NT SERVICE\KilianLabelConnector` read access to the private key.
3. Write the public certificate (Base64 DER) to `kilian-label-connector.cer` and print its thumbprint. The maintainer
   passes the content to `infra/identity.bicep` as `labelConnectorCertificate`
   ([quickstart](../quickstart.md#shop-setup)).
4. Copy the files to `C:\Program Files\KILIAN Label Connector\`, then
   `New-Service -Name KilianLabelConnector -StartupType Automatic` with recovery set to restart after 1 minute.
5. Write `appsettings.json` from the parameters and start the service.

- `install.ps1 -RenewCertificate` creates a new certificate next to the old one and prints it. After the identity
  deployment it switches the thumbprint and restarts the service.
- `uninstall.ps1` stops and removes the service. The certificate is removed only with `-RemoveCertificate`.

## Logs (Windows Event Log, source `KILIAN Label Connector`)

| Event | Level | Data |
|---|---|---|
| Connected / reconnecting | Information / Warning | attempt, delay |
| Job handled | Information | jobId, outcome, reason, bytes, duration |
| Job not handled (410, fetch error, write error after start) | Warning / Error | jobId, status or exception |
| Certificate expires within 30 days | Warning | expiry date |
| Configuration invalid | Error | key |

No user data: the connector never learns who printed or which article.
