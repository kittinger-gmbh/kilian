# Connector Contract: receipt printers

**Feature**: [spec.md](../spec.md) | **Research**: [R11, R12, R26](../research.md) | **API**: [openapi.yaml](./openapi.yaml)
| **Builds on**: [011 connector.md](../../011-printer-selection/contracts/connector.md). Everything there holds: one Entra
registration, one certificate per device, the per-call assertion, one Windows service per installation, status and queue
reports, and clearing the queue.

**Revised 2026-12-04 (fiskaltrust cloud cashbox, research R26)**: the connector program has **no fiscal role** any more.
The "Middleware installation" (role `Middleware`, `/api/fiscal-connector`, `Kilian-Device-Assertion`, doorbells `sign`,
`probe`, `export`, `install.ps1 -Middleware -ConfigureFiscal`, DPAPI `fiscal.secrets`, `uninstall.ps1 -Middleware`) is
removed (tasks T134, T135). KILIAN's backend signs by calling the fiskaltrust cloud cashbox itself; nothing fiscal runs in
the shop and no fiscal credential ever reaches a connector.

The program stays `Kilian.LabelConnector` (Windows service per installation, .NET 10, `win-x64` single file), printer role
only (`Printer:Model` = `LW450` | `TSP143`):

| Device | Runs on | Web PubSub user | API prefix | Assertion header / `aud` |
|---|---|---|---|---|
| one printer: LW450 or **TSP143** (011) | the computer the printer is plugged into | `printer-<printerId>` | `/api/printer-connector` | `Kilian-Printer-Assertion` / `…/api/printer-connector` |

## Sequence: a sale

```text
Browser      KILIAN backend                   fiskaltrust cloud     Web PubSub        TSP143 installation   TSP143
  │ POST …/sales ──▶ record tx + FiscalReceipts(Pending)               │                     │              │
  │ ◀── 201 (fiscal: pending)       FiscalSigningWorker signalled      │                     │              │
  │                  POST {base}/sign (x-operation-id) ───────────────▶│                     │              │
  │ POST …/receipt-prints / auto print: wait ≤ 3 s for the signature   │                     │              │
  │                  ◀──────────────── 201 signed ──────────────────── │                     │              │
  │                  render receipt PBM, PrintJobs(Receipt)            │                     │              │
  │                  sendToUser printer-<id> {jobId} ─────────────────────────────────────▶ │ GET job (011) │
  │                  ◀────────────────────────────────────────────────────── job document ──│ Star raster, RAW ─▶│
  │                  ◀──────────────────────────────────────────────────── POST …/result {sent} ───────────│
  │ ◀── 200 {outcome: sent, variant: original, fiscal: signed}
```

If the signature has not arrived after 3 s, KILIAN marks the receipt as outage receipt and prints the original and the
Zweitschrift (two pages in one job). The `FiscalSigningWorker` catches up later (research R6, R26). The connector takes no
part in signing.

## Printer installations: changes for the TSP143

- **Configuration**:
  - `Printer:Model` (`LW450` | `TSP143`), written by `install.ps1 -Model`, default `LW450` for existing installations;
  - `PrinterName` = the local queue (for example "Star TSP143 (Theke)").

  The LW450 profile values stay as in 006/011; the TSP143 has none.
- **Job document**: `GET /api/printer-connector/jobs/{id}` (feature 011) gains:
  - `kind`: `labels` | `receipt`;
  - for `receipt`: `pages` (array of base64 PBM `P4`, 576 px wide, printed in order with a cut after each) and
    `documentName` (`KILIAN <jobId> B <Belegnummer> <Kassa>`).
- **Model check**: `labels` needs `LW450`, and `receipt` needs `TSP143`. A mismatch is `failed` / `printerError` without
  writing anything.
- **Encoding**: `StarRasterEncoder` (research R11; the bytes are fixed by spike S2), written RAW through `IRawPrinter`.
- **State and queue**: as in 011 R4. The TSP143 status mapping is confirmed by S2 (`PaperOut` → `noLabels`, shown as "Kein
  Papier"). Queue entries come from the document name: `labelCount` for labels, `receipt` ("Beleg … – Kassa …") for
  receipts.
- **Clearing the queue**: unchanged (011 R6). It removes the KILIAN documents of this installation only.

## Installation (`install.ps1`, extends 011 R9)

- **Printer (TSP143)**: `install.ps1 -PrinterId <id> -PrinterName "Star TSP143 (Theke)" -Model TSP143`. The steps are those
  of 011: certificate `CN=kilian-printer-<id>`, service `KilianPrinter_<id>`, `.cer` written for the upload in "Drucker".
- **Removed 2026-12-04**: `install.ps1 -Middleware -MiddlewareId <id> -ConfigureFiscal` and `uninstall.ps1 -Middleware`. An
  existing `KilianFiscalMiddleware` service on the print server is stopped and deleted by the maintainer (go-live
  checklist G2); the fiskaltrust Middleware 1.x service can be uninstalled as well.

## Logs (Windows Event Log, shared source)

Logged, each entry naming the printer id:

- the job id, kind and outcome.

Never logged: receipt contents, amounts, request or response bodies. (Fiscal operation logging now happens in the backend,
plan Principle III.)
