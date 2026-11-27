# Data Model: Selectable Printers (Druckerverwaltung)

**Feature**: [spec.md](./spec.md) | **Research**: [research.md](./research.md) | **Date**: 2026-11-27

One migration `AddPrinters`: three new tables, one column on `LabelPrintJobs`, one history entity type. Additive; the 006 image
ignores the new column (nullable).

## Printers (new) — master data, Admin ETag

| Column | Type | Rules |
|---|---|---|
| `Id` | `uniqueidentifier` PK | `Guid.CreateVersion7()`; the printer id in the certificate subject, Web PubSub user and assertion `sub` |
| `Name` | `nvarchar(60)` | trimmed, 1–60 characters (FR-001) |
| `NameKey` | computed `UPPER(Name)`, persisted | unique index `UX_Printers_NameKey` (case-insensitive uniqueness, as `Registers`) |
| `Model` | `tinyint` | `PrinterModel`: `0 = LW450`; fixed after creation (FR-002) |
| `IsDefault` | `bit` | filtered unique index `UX_Printers_Default` on `IsDefault` `WHERE IsDefault = 1` |
| `CertificateDer` | `varbinary(4096)` null | public certificate (DER); null = "Noch nicht eingerichtet" |
| `CertificateThumbprint` | `char(40)` null | SHA-1 hex, upper case; unique filtered index `WHERE CertificateThumbprint IS NOT NULL` |
| `CertificateNotAfter` | `datetimeoffset` null | for the expiry warning (R10) |
| `RowVersion` | `rowversion` | ETag source (constitution) |

- **Type** is not stored: `PrinterModels.TypeOf(LW450) = Label` ("Etikettendrucker"). `PrinterType`: `Label`.
- **Default invariant** (FR-012–FR-015), checked under the application lock `printers` (R3):
  - create: `IsDefault = true` when no label printer exists, else `false`;
  - set default: one transaction sets the old default `false` and the new one `true`;
  - delete: refused (409 `defaultPrinter`) when `IsDefault` and another label printer exists; allowed for the last one.
- Created/changed by and at come from the history (as registers).

## PrinterStates (new) — reports, never part of the ETag

| Column | Type | Rules |
|---|---|---|
| `PrinterId` | `uniqueidentifier` PK, FK → `Printers` `ON DELETE CASCADE` | one row per printer, created with the printer |
| `Status` | `tinyint` null | `PrinterReportedStatus`: `0 ready`, `1 paused`, `2 noLabels`, `3 error`, `4 switchedOff`; null = never reported |
| `Message` | `nvarchar(200)` null | printer message as far as known (`error`) |
| `ReportedAt` | `datetimeoffset` null | last report |
| `Queue` | `nvarchar(max)` | JSON array of `QueueEntry` (max 50) + `more`; `[]` initially |
| `RefusedAttemptAt` | `datetimeoffset` null | last refused assertion naming this printer (FR-011) |

Reset on certificate upload/removal: `Status`, `Message`, `ReportedAt` = null, `Queue` = `[]` (the old installation's
report is no longer trusted).

### QueueEntry (JSON, not a table)

`{ "handedOverAt": "<ISO>", "labelCount": 24, "state": "waiting" | "printing" | "error" }` — `handedOverAt` is the
spooler's `Submitted` time; the job id is not exposed to browsers.

## Effective status (computed, never stored)

```text
CertificateDer is null                      → notSetUp       "Noch nicht eingerichtet"   unavailable
no Web PubSub connection for printer-<id>   → notConnected   "Nicht verbunden"           unavailable
ReportedAt is null                          → notConnected   (connected, first report pending)
Status = switchedOff                        → switchedOff    "Ausgeschaltet"             unavailable
Status = ready | paused | noLabels | error   → as reported    "Bereit" | "Pausiert" | "Keine Etiketten" | "Fehler"   available
```

`available` (FR-020a) is part of every printer response, so the frontend never re-derives it.

## PrinterCommands (new) — operational, purged after 24 h

| Column | Type | Rules |
|---|---|---|
| `Id` | `uniqueidentifier` PK | sent in the doorbell |
| `PrinterId` | `uniqueidentifier` | no FK (a deleted printer's command simply never completes) |
| `Command` | `tinyint` | `0 = clearQueue` |
| `CreatedAt` | `datetimeoffset` | rows older than 24 h removed before each insert (as `LabelPrintJobs`) |
| `ActorId` | `nvarchar(64)` | Entra `oid`, personal data, retained ≤ 24 h, never exposed |
| `Status` | `tinyint` | `0 Pending`, `1 Done`, `2 Failed`, `3 Expired` (no result in 10 s); conditional updates as 006 R9 |
| `RemovedJobs`, `RemovedLabels` | `int` null | set with `Done` |
| `CompletedAt` | `datetimeoffset` null | |

## LabelPrintJobs (changed)

| Column | Change |
|---|---|
| `PrinterId` | new, `uniqueidentifier` null (null only for rows written by the 006 image, purged within 24 h); no FK |

Fetch and result of a job are accepted only from the installation whose assertion names `PrinterId` (R7).

## History (changed)

- `HistoryEntityType.Printer = 10`.
- Events: `Created` (fields `name`, `model`, `isDefault`), `Changed` (`name`; `isDefault` on both printers of a default
  change; `certificate`: old/new expiry as ISO 8601 date-time, `null` when removed; the frontend shows "gültig bis dd.MM.yyyy"). No entry for status, queue or
  clearing (FR-005a). Entries are deleted with the printer (FR-005a), unlike other entities.

## Validation codes (API)

| Field / case | Code | Status |
|---|---|---|
| `name` missing, empty after trim, > 60 | `required`, `tooLong` | 400 |
| `name` taken (ignoring case) | `duplicate` | 409 |
| `model` missing or unknown | `required`, `invalidValue` | 400 |
| certificate file | `certificateInvalid`, `certificateExpired`, `certificateWrongPrinter`, `certificateTooLong` | 400 |
| certificate on another printer | `certificateInUse` | 409 |
| delete default while others exist | `defaultPrinter` | 409 |
| Graph write failed | `identityProviderUnavailable` | 503 |
| print: `printerId` missing / malformed | `required`, `invalidFormat` | 400 |
| print: printer unknown | `printerNotFound` | 404 |
| print: not a label printer | `notLabelPrinter` | 409 |
| print: printer unavailable | `printerUnavailable` (+ `printerStatus`) | 409 |
| clear queue: printer unavailable | `printerUnavailable` | 409 |
| connector: assertion missing/invalid | `printerAssertionInvalid` | 403 |
| stale `If-Match` / missing | — | 412 / 428 |

## State transitions

```text
Printer device:   notSetUp ──upload──▶ certificate set ──renew(upload)──▶ certificate set (new)
                      ▲                      │
                      └──────withdraw────────┘          delete ──▶ gone (Entra entry removed, connections closed)

PrinterCommand:   Pending ──result ok──▶ Done
                  Pending ──result error──▶ Failed
                  Pending ──10 s──▶ Expired   (first conditional update wins)
```
