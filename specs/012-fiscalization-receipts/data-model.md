# Data Model: Fiscalization and Receipts

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Research**: [research.md](./research.md)

**Revised 2026-11-30**: built on feature 013's tables (`CardPayments`, `CardRefunds`, the card columns of
`RegisterTransactions`, `Registers.CardTerminalId`), which are on main. Where 013 defines a column or rule, it wins
(research R24).

**Revised 2026-12-04 (fiskaltrust cloud cashbox, research R26)**: `MiddlewareConnections`, `MiddlewareConnectionStates` and
`FiscalProbes` are **removed** by a second migration `RemoveMiddlewareConnection` (the system is not in production, so
no data is kept and the first migration is not edited). A new one-row table `FiscalConnectionStates` holds the last echo
result. Probes need no table any more: the connection check is an in-process call to the cloud cashbox. Credentials
(cashbox id, access token) are never stored. `FiscalRequests.HandedOutAt` becomes the lease that keeps two replicas from
signing one queue at the same time. Sections below marked "Removed" are history of the built state.

## Conventions

Conventions as in 002–010:

- `Guid` ids (UUIDv7, `uniqueidentifier`);
- `rowversion` concurrency tokens on master data;
- `datetimeoffset` stamps in UTC;
- enums as `tinyint`, English names;
- money `decimal(9,2)`;
- FKs `NO ACTION` unless stated.

**Stamps**: "stamp" means three columns: `…At datetimeoffset NULL`, `…ById uniqueidentifier NULL`,
`…ByName nvarchar(200) NULL`. All three are set together or not at all (`CHECK`).

**Migration**: one migration, `Fiscalization`, generated **after** main's `AddCardPayments` and
`CardPaymentDayOptional` (the branch's `20261127191827_Fiscalization` is regenerated after the rebase, not edited by
hand). The system is not in production (spec Assumptions).

- **Existing test registers**: the migration adds the new columns with safe defaults, and existing transactions get no
  `FiscalReceipts` row.
- **Sale and fiscalization**: these registers can sell again only after their start receipt. Their older transactions stay
  unsigned, which is allowed because nothing is live. `quickstart.md` describes clearing test data with `kilian-import
  --clear-test-data` (009) before go-live.

## Changed: `RegisterTransactions` (010)

| Change | Rule |
|---|---|
| `Kind` | + `Start = 5`, `Null = 6`, `Monthly = 7`, `Yearly = 8`, `Stop = 9`. `CHECK [Kind] BETWEEN 1 AND 9`. |
| `DayId` | becomes **nullable**: `CHECK (([Kind] BETWEEN 1 AND 4 AND [DayId] IS NOT NULL) OR ([Kind] BETWEEN 5 AND 9 AND [DayId] IS NULL))` |
| `Amount` | special receipts `Amount = 0`. 013's `CK_RegisterTransactions_Amount` becomes `[Amount] <> 0 OR ([Kind] IN (1, 2) AND ([Total] = 0 OR [CardAmount] IS NOT NULL)) OR [Kind] BETWEEN 5 AND 9` (013's text plus the last branch) |
| `CK_RegisterTransactions_SaleColumns` | 013's version (sales: `[Total] = [Amount] + ISNULL([CardAmount], 0)`) gains a third branch: for kinds 5–9 every sale, cash and card column (`Subtotal`, discount columns, `Total`, `PaymentMethod`, `Given`, `Change`, `TurnoverAfter`, `CancelsTransactionId`, `StockMovementId`, `Reason`, `CardAmount`, `CardPaymentId`, `CardRefundId`) is `NULL`. 013's `CK_RegisterTransactions_CardAmountKind` and `…_PaymentMethodCard` stay as they are |
| card columns (013) | unchanged; read by the request builder (pay items, research R4) and the receipt (payment parts) |
| index | filtered unique `(RegisterId) WHERE Kind = 5` (one start receipt) and `(RegisterId) WHERE Kind = 9` (one stop receipt) |
| new index | `(RegisterId, RecordedAt)` include `Kind, Number`: special receipts by period in the "Fiskalisierung" tab (research R25) |

- **Numbering**: special receipts take the next `Number` under the state lock. `BalanceAfter` = the unchanged balance, and
  `TurnoverAfter` is `NULL`.
- **Business days**: special receipts never set or require `RegisterStates.OpenDayId`.
- **Day figures**: `DayFigures` (010, as changed by 013) ignore kinds 5–9; they sum kinds 1–2 only.

## Changed: `Registers` (010)

| Column | Type | Rules |
|---|---|---|
| `ReceiptPrinterId` | `uniqueidentifier NULL` FK `Printers` (`NO ACTION`) | the register's "Bondrucker" (spec FR-043): a printer of type `Receipt` (`notReceiptPrinter`, `printerNotFound`); any status; several registers may share one |
| `FiscalQueueId` | `uniqueidentifier NULL` | fiskaltrust `ftQueueID`. Filtered unique `WHERE FiscalQueueId IS NOT NULL`. Changeable only while no start receipt exists. |
| `CashBoxIdentification` | `nvarchar(50) NULL` | Kassen-ID, from the connection check; `_`, `/`, `\` not allowed (fiskaltrust). |
| `FonRegistered` stamp | | step 2 "Kassa in FinanzOnline registriert" |
| `FonDeregistered` stamp | | step 4, only after the stop receipt |

Rules:

- `RowVersion` and ETag are as before; these columns are master data and change only by Admin actions.
- Reactivating a register that has a stop receipt is refused with 409 `registerStopped`.
- `CardTerminalId` (013) sits next to `ReceiptPrinterId`; the register `PUT` carries both (full replace for each).
- The stop receipt and a change of `FiscalQueueId` are refused with 013's 409 `cardPaymentRunning` while the register has
  an active card payment.
- History gains the changes of all columns above. Step stamps are shown as "FinanzOnline: Kassa registriert (am, von)".

## New: `RegisterFiscalStates` (1:1 with `Registers`, PK `RegisterId`)

This is the runtime state, kept apart from master data so that signing never changes the register's ETag (010 R3
pattern). It is locked together with `RegisterStates`, in the same order: register, state, fiscal state.

| Column | Type | Rules |
|---|---|---|
| `RegisterId` | `uniqueidentifier` PK, FK `Registers` (cascade) | |
| `Status` | `tinyint` | see the state machine below |
| `OpenOutageId` | `uniqueidentifier NULL` FK `FiscalOutages` | at most one open outage |
| `LastPeriodReceiptMonth` | `date NULL` | first day of the month of the last monthly or yearly receipt (R7) |
| `LastState` | `bigint NULL` | `ftState` of the latest response (diagnostics) |
| `CertificateSerial` | `nvarchar(100) NULL` | from the start receipt's QR data (R8) |
| `PendingCount` | `int` | number of `FiscalReceipts` rows `Pending`, maintained in the same transactions |

```text
Status values:
  NotFiscalized (0) ──connect──▶ Connected (1) ──start receipt──▶ InOperation (2)
  InOperation ──device failure / unreachable──▶ (OpenOutageId set; Status stays 2, UI shows "Ausfall seit …")
  InOperation ──stop receipt──▶ Stopped (3)   (irreversible)
```

The "Startbeleg prüfen" state is derived, not stored: `Status = 2` and the start receipt's `Checked` stamp is null.

## New: `FiscalReceipts` (1:1 with a `RegisterTransactions` row, PK `TransactionId`)

| Column | Type | Rules |
|---|---|---|
| `TransactionId` | PK, FK `RegisterTransactions` | |
| `RegisterId` | `uniqueidentifier` | copy, for the queue index |
| `QueueId` | `uniqueidentifier` | the register's `FiscalQueueId` at recording |
| `Number` | `int` | copy of the transaction number (order, R5) |
| `ReceiptCase` | `bigint` | v2 case of the original request (R4) |
| `RegisterName` | `nvarchar(100)` | snapshot for the receipt |
| `CompanyProfileVersionId` | FK `CompanyProfileVersions` | snapshot for the receipt |
| `Status` | `tinyint` | `Pending 0`, `Signed 1`, `SignedLate 2`, `DeviceFailed 3` |
| `OutageReceiptAt` | `datetimeoffset NULL` | set when printed as outage receipt (R6); switches the row to late mode |
| `OutageId` | `uniqueidentifier NULL` FK `FiscalOutages` | the outage this receipt belongs to |
| `ReceiptIdentification` | `nvarchar(50) NULL` | `ftReceiptIdentification` (Belegnummer), set with the result |
| `CashBoxIdentification` | `nvarchar(50) NULL` | from the response |
| `QrData` | `nvarchar(1000) NULL` | the RKSV machine-readable code (QR item `Data`) |
| `SignatureCaption` | `nvarchar(100) NULL` | `www.fiskaltrust.at` or `Sicherheitseinrichtung ausgefallen` |
| `TextSignatures` | `nvarchar(max) NULL` | JSON array of the other signature items to print (`Startbeleg`, `Sammelbeleg …`) |
| `State` | `bigint NULL` | `ftState` |
| `SignedAt` | `datetimeoffset NULL` | KILIAN time the result was stored |
| `ResponseMoment` | `datetimeoffset NULL` | `ftReceiptMoment` |
| `Checked` stamp | | BMF app check, only for kinds Start and Yearly |

Indexes:

- `(QueueId, Status, Number)` filtered `WHERE Status = 0`, for `next`;
- `(RegisterId, Number)`.

Rules:

- `Pending` → one final status, by a conditional update. After that, only the `Checked` stamp can change.
- `CHECK (Status = 0 OR ReceiptIdentification IS NOT NULL)`.

## New: `FiscalRequests` (the requests actually sent, per transaction)

| Column | Type | Rules |
|---|---|---|
| `OperationId` | `uniqueidentifier` PK | `x-operation-id`. Normal = transaction id; lookup = `UUIDv5(id, "lookup")`; late = `UUIDv5(id, "late")` (R6) |
| `TransactionId` | FK `FiscalReceipts` | |
| `Mode` | `tinyint` | `Normal 1`, `Lookup 2`, `Late 3` |
| `Body` | `nvarchar(max)` | exact JSON sent; never rebuilt (R5) |
| `BodyHash` | `binary(32)` | SHA-256 of `Body` |
| `CreatedAt` | `datetimeoffset` | |
| `HandedOutAt` | `datetimeoffset NULL` | last claim by `FiscalSigningWorker` (2026-12-04, was: hand-out by `next`). It is a **lease of 30 s**: the worker claims the head request of a queue with `UPDATE … SET HandedOutAt = @now WHERE OperationId = @op AND (HandedOutAt IS NULL OR HandedOutAt < @now − 30 s)`; 0 rows means another replica holds it. The cloud call times out after 10 s, so the lease outlasts it |
| `HttpStatus` | `smallint NULL` | cloud cashbox status (`200`, `201`, `409`, `429`, …) or `0` = unreachable |
| `ResponseBody` | `nvarchar(max) NULL` | verbatim |
| `CompletedAt` | `datetimeoffset NULL` | |

- **Normal rows**: the recorder inserts the `Normal` row together with `FiscalReceipts`.
- **Lookup and late rows**: the worker's `next` step creates them lazily for rows with `OutageReceiptAt`.
- **Retention**: every row is kept for 7 years (audit of what was sent, spec FR-052).

## New: `FiscalOutages`

| Column | Type | Rules |
|---|---|---|
| `Id` | PK | |
| `RegisterId` | FK `Registers` | |
| `Kind` | `tinyint` | `DeviceFailed 1`, `MiddlewareUnreachable 2` (value and name kept; it now means "fiskaltrust not reachable", shown as such) |
| `StartedAt` | `datetimeoffset` | time of the first affected transaction |
| `EndedAt` | `datetimeoffset NULL` | |
| `EndedByTransactionId` | `uniqueidentifier NULL` FK `RegisterTransactions` | the null receipt |
| `AffectedCount` | `int` | maintained as receipts join the outage |
| `Cause` | `nvarchar(200) NULL` | as reported (`fiscalNotConfigured`, `fiscalTimeout`, `fiscalUnreachable`, `credentialsRejected`, `scuFailed`; the old `middlewareNotConnected`/`middlewareTimeout` rows stay readable) |
| `Reported` stamp | | "Ausfall an FinanzOnline gemeldet" |

Rules:

- At most one open outage per register (filtered unique `(RegisterId) WHERE EndedAt IS NULL`).
- Both kinds can follow each other. If a device failure is reported while an "unreachable" outage is open, the open
  outage is kept and `Cause` is extended.

## Removed (2026-12-04): `FiscalProbes`

The table that backed the probe doorbell is dropped by `RemoveMiddlewareConnection`. The queue connection
(`connectRegisterQueue`) calls the cloud cashbox in-process (echo, and what spike S1 shows identifies the queue and
Kassen-ID, research R8, R26), with a 10 s timeout, and returns `fiscalNotConfigured`, `fiscalUnreachable`,
`fiscalCredentialsRejected`, `queueUnknown` or `queueInUse`. Nothing is stored for a probe.

## New (2026-12-04): `FiscalConnectionStates` (single row, `Id = 1`)

The last echo result of the fiskaltrust cloud cashbox. It is a report, never part of an ETag, and holds no secret.

| Column | Type | Rules |
|---|---|---|
| `Id` | `tinyint` PK `CHECK (Id = 1)` | seeded by the migration |
| `LastEchoAt` | `datetimeoffset NULL` | `NULL` = never checked |
| `Outcome` | `tinyint NULL` | `Ok 0`, `Unreachable 1`, `CredentialsRejected 2`; `NULL` = never checked |
| `HttpStatus` | `smallint NULL` | status of the echo (`0` or `NULL` when none) |
| `DurationMs` | `int NULL` | last echo duration (diagnostics) |

- **Effective status** (spec FR-048), computed and not stored: `notConfigured` while the options are incomplete (cashbox
  id, access token, POS system id or base URL missing; no database access needed), else from `Outcome`: `connected`
  (`Ok`), `unreachable`, `credentialsRejected`, or `unknown` ("Noch nicht geprüft") while never checked.
- **Written** by the echo (status request with refresh, at most once a minute; the queue probe) and by every signing attempt
  of `FiscalSigningWorker` (a successful sign sets `Ok`, a network failure `Unreachable`, 401/403 `CredentialsRejected`),
  by one conditional update of the single row (last writer wins, no history).
- No `HistoryEntityType` (nothing to change in KILIAN). `MiddlewareConnection = 12` is retired; `CompanyProfile = 13` stays.

## New: `FiscalSettings` (single row, `Id = 1`)

| Column | Type | Rules |
|---|---|---|
| `Id` | `tinyint` PK `CHECK (Id = 1)` | |
| `ScuRegistered` stamp | | step 1, shared by all registers |
| `RowVersion` | `rowversion` | ETag for the stamp action |

## New: `FiscalExports`

| Column | Type | Rules |
|---|---|---|
| `Id` | PK | |
| `RegisterId` | FK | |
| `From`, `To` | `date` | inclusive, `From ≤ To`, at most 400 days |
| `Status` | `tinyint` | `Requested 0`, `Ready 1`, `Failed 2`; **conditional** `ExternalPortal 3` (2026-12-04, only if spike S1 shows the cloud API cannot serve the DEP: a record that the Admin exported from the fiskaltrust portal; no `Content`) |
| `Requested` stamp | | |
| `CompletedAt` | `datetimeoffset NULL` | |
| `Content` | `varbinary(max) NULL` | gzip DEP-7 JSON; set to `NULL` 7 days after `CompletedAt` (cleanup on each new export request) |
| `ContentLength` | `bigint NULL` | uncompressed size, kept |
| `FailureReason` | `nvarchar(100) NULL` | |

Reminder rule: no `Ready` export with `To ≥ today − 92 days` (R9).

## New: `CompanyProfile` (single row, `Id = 1`) and `CompanyProfileVersions`

| Column | Type | Rules |
|---|---|---|
| `Id` | `tinyint` PK `CHECK (Id = 1)` | |
| `Name` | `nvarchar(100)` | required; at most 2 lines |
| `Street` | `nvarchar(100)` | required |
| `PostalCode` | `nvarchar(10)` | required; 4 digits when `Country` is "Österreich" |
| `Town` | `nvarchar(100)` | required |
| `Country` | `nvarchar(60)` | default "Österreich" |
| `VatId` | `nvarchar(20) NULL` | `^ATU\d{8}$` for Austria; else `^[A-Z]{2}[0-9A-Z+*.]{2,12}$` |
| `Phone`, `Email`, `Website` | `nvarchar(100) NULL` | e-mail format checked |
| `HeaderText`, `FooterText` | `nvarchar(200) NULL` | at most 4 lines |
| `LogoPbm` | `varbinary(max) NULL`, `CHECK (DATALENGTH(LogoPbm) <= 16000)` | binary PBM (`P4`), width ≤ 576, height ≤ 200 (SQL Server has no `varbinary(16000)`) |
| `LogoWidth`, `LogoHeight` | `smallint NULL` | set together with `LogoPbm` |
| `CurrentVersionId` | FK `CompanyProfileVersions` | |
| `RowVersion` | `rowversion` | ETag |

- **Before the first save**: the row is missing. `GET` answers 200 with empty fields and no ETag, and the first `PUT`
  creates it with `If-None-Match: *`.
- **Versions**: `CompanyProfileVersions` has the same data columns plus `Id` (PK), `CreatedAt`, `CreatedById`,
  `CreatedByName`. A version is inserted on every successful `PUT` and never updated or deleted.
- **History**: entity type `companyProfile` (`HistoryEntityType` 13).
- **Completeness** (needed for a start receipt): `Name`, `Street`, `PostalCode` and `Town` are not empty.
- **Validation codes** (400, `errors.<field> = [code]`, fixed by the T024 tests):

  | Field | Codes |
  |---|---|
  | `name`, `street`, `postalCode`, `town` | `required` |
  | `name` | `tooLong` (over 100), `tooManyLines` (over 2) |
  | `postalCode` (not 4 digits for Österreich) | `invalidFormat` |
  | `vatId` | `invalidFormat` |
  | `email` | `invalidFormat` |
  | `headerText`, `footerText` | `tooLong` (over 200), `tooManyLines` (over 4) |
  | `logo` | `invalidPbm`, `logoTooLarge` |

## Changed: `Printers` and `PrinterStates` (feature 011)

| Change | Rule |
|---|---|
| `Model` | `PrinterModel` + `TSP143 = 1`. Type derived: `TSP143` → `Receipt` ("Bondrucker"), `LW450` → `Label` ("Etikettendrucker"). Still fixed after creation. |
| `IsDefault` | new `CHECK (IsDefault = 0 OR Model = 0)`: only label printers can be the default. "Set default" on a receipt printer → 409 `notLabelPrinter`. |
| `PrinterStates.Status` | unchanged values; `noLabels` is shown as "Kein Papier" for type `Receipt` (frontend text map). |
| `PrinterStates.Queue` | `QueueEntry` gains `receipt` (`string`, e.g. `"Beleg ft1A3#42 – Kassa 1"`); exactly one of `labelCount` and `receipt` is set. |

- **Delete**: refused while a register's `ReceiptPrinterId` names the printer, with 409 `usedByRegisters { names }`.
  This is checked under feature 011's `printers` application lock and backed by the `NO ACTION` FK.
- Everything else (name, certificate, history, presence, effective status, availability) is unchanged from feature 011.

## Removed (2026-12-04): `MiddlewareConnections` and `MiddlewareConnectionStates`

Dropped by `RemoveMiddlewareConnection` together with their entity classes, the Entra `keyCredentials` entry named
`kilian-middleware-<id>`, the `middleware-<id>` Web PubSub user and the history entries of entity type `middlewareConnection`
(12). Feature 011's certificate-thumbprint uniqueness check then covers `Printers` only. Replaced by the read-only
`FiscalConnectionStates` above (research R26). The build state of 2026-12-03 is described in research R13 (history).

## Renamed and changed: `LabelPrintJobs` → `PrintJobs` (features 006, 011)

| Change | Rule |
|---|---|
| table | renamed `PrintJobs` |
| + `Kind` | `tinyint`: `Labels 0` (default, existing rows), `Receipt 1` |
| `Items`, `ArticleCount`, `LabelCount` | labels only; `NULL` / 0 for receipts (`CHECK` per kind) |
| + `Document` | `varbinary(max) NULL`: gzip job document for receipts (PBM pages, `documentName`) |
| `PrinterId` | unchanged (feature 011). A receipt job's printer must have type `Receipt`, a label job's type `Label`. |

Lifecycle, timeouts, per-printer routing and the 24 h deletion are unchanged (006 R9, 011 R7).

## New: `ReceiptPrints` (business record, kept 7 years)

| Column | Type | Rules |
|---|---|---|
| `Id` | PK | the client's `printId` (idempotency) or server-generated for automatic prints |
| `TransactionId` | FK `RegisterTransactions` | |
| `Variant` | `tinyint` | `Original 1`, `Copy 2`, `OutageOriginal 3`, `OutageDuplicate 4` (Zweitschrift) |
| `PrinterId` | `uniqueidentifier` | no FK: a printer may be deleted later (feature 011) while this record stays 7 years |
| `PrinterName` | `nvarchar(60)` | snapshot of the printer's name at printing |
| `JobId` | `uniqueidentifier` | the `PrintJobs` id (that row disappears after 24 h) |
| `JobId` NULL | | NULL while `Queued`, and for `Failed` rows that never reached the printer |
| `Requested` stamp | | person; "System" for automatic prints |
| `Automatic` | `bit` | 1 for the print started by the server after recording (research R23); 0 for "Beleg drucken" |
| `Outcome` | `tinyint` | `Pending 0`, `Sent 1`, `Failed 2`, `Unknown 3`, `Queued 4` (automatic, not yet claimed) |
| `Reason` | `nvarchar(30) NULL` | `printerUnavailable` (with the 011 status), `printerOffline`, `printerPaused`, `paperOut`, `printerError`, `notReached`, `expired` (automatic row still queued after 2 minutes) |

- **Automatic print** (research R23): every recording of a sale, cancellation or special receipt (not deposits and
  withdrawals, research R25) inserts one row `Automatic = 1`, `Variant = Original`,
  `Outcome = Queued`, `JobId = NULL` in its transaction, except a card sale settled from `Unclear` (spec FR-038), which
  gets none. `ReceiptAutoPrinter` claims it with `WHERE Outcome = 4`. Filtered index `(RequestedAt) WHERE Outcome = 4`
  for the recovery poll.
- **Original or copy**: the next print is a copy when any row of the transaction has `Variant ∈ {1, 3}` and
  `Outcome ∈ {Sent, Unknown}`; otherwise it is the original (spec FR-023).
- **Print status** in the transaction details:
  - "gedruckt";
  - "nicht gedruckt" when the latest original failed and none succeeded;
  - "unklar";
  - plus the number of copies.

## Changed: `CardPayments` (013)

| Column | Type | Rules |
|---|---|---|
| `CardType` | `varchar(20) NULL` | SumUp `card.type` from `FindTransaction` on success (for example `VISA`); printed as the brand |
| `CardLast4` | `char(4) NULL` | SumUp `card.last_4_digits`; `CHECK ([CardLast4] IS NULL OR [CardLast4] NOT LIKE '%[^0-9]%')` |

- Set together with 013's `SumUpTransactionId` and `TransactionCode` when the payment succeeds; never changed afterwards.
- Never logged, never in a list response other than the transaction details and the receipt (spec FR-032). This amends
  013's assumption "Personal data" (maintainer decision 2026-11-30).
- **Printed on**: the sale's receipt (card part) and the cancellation's receipt (through `CardRefunds.CardPaymentId`).

## Changed: `RegisterDayClosings` (010)

| Column | Type | Rules |
|---|---|---|
| `Denominations` | `nvarchar(1000) NULL` | JSON `[{ "value": 50.00, "count": 3 }, …]`, only non-zero counts, values from 010's denomination list; set only when the closing was counted "Nach Stückelung"; `Σ value × count = Counted` (checked by the endpoint, research R25) |

- Used by the day report (spec FR-029) at closing and for "Tagesbericht drucken" on a closed day. The report itself is
  not stored; its print is an operational `PrintJobs` row (24 h) and a log event.

## Changed: `TaxRates` (003)

| Column | Type | Rules |
|---|---|---|
| `RksvCategory` | `tinyint NULL` | `Normal 1`, `Reduced1 2`, `Reduced2 3`, `Zero 4`, `Special 5` |

- **Migration**: 20 → 1, 10 → 2, 13 → 3, 0 → 4.
- **Required**: once any register has `RegisterFiscalStates.Status ≥ 2`, every active tax rate needs a category when it is
  created or changed. A start receipt is refused while an active tax rate lacks one (`missingRksvCategory {names}`).
- **Marker**: A–E on receipts, in the order of the category values.

## Lock order and transactions (extends 010 R3, R6)

```text
Registers → RegisterStates → RegisterFiscalStates → CardPayments (013) → (articles by id) → StockLocations → FiscalOutages
```

013's settle order is register → state → card payment → articles → location; `RegisterFiscalStates` goes after the
state, before the card payment.

- **Recorders** (sale, cancellation, cash movement, special receipt, closing):
  - lock as above;
  - insert due monthly or yearly receipts first (R7);
  - insert the transaction, its `FiscalReceipts` row (`Pending`) and its `Normal` `FiscalRequests` row;
  - insert the automatic `ReceiptPrints` row (`Queued`) unless the card payment was `Unclear` (research R23);
  - increment `PendingCount`.
- **Card settle** (013 `RecordMode.CardSettled`): the same steps, with `FiscalGate` in no-refusal mode (research R22).
- **Card start** (013 `StartAsync`): `FiscalGate.Check` in the read-only check; due period receipts in their own locked
  transaction before the `CardPayments` insert.
- **`result`** (now called in-process by `FiscalSigningWorker`, no HTTP endpoint):
  - locks `RegisterFiscalStates` of the receipt's register;
  - updates the `FiscalReceipts` row conditionally;
  - opens, joins or ends an outage;
  - if it ended late signing (no pending outage rows left), records the closing null receipt in the same transaction:
    lock `RegisterStates`, next number.
- **Signing worker** (2026-12-04): runs outside any database transaction. It claims the head request by the lease update, calls the cloud cashbox with no lock held, then stores the answer in the `result` transaction above.
- **The 3 s outage mark**: one conditional update `SET OutageReceiptAt = @now WHERE TransactionId = @id AND Status = 0`
  inside a short transaction that also opens or joins the outage.

## Validation and error codes (new)

`missingRksvCategory`, `noReceiptPrinter`, `notReceiptPrinter`, `notFiscalized`, `startReceiptMissing`, `registerStopped`,
`queueInUse`, `queueUnknown`, `fiscalNotConfigured`, `fiscalUnreachable`, `fiscalCredentialsRejected` (replace `middlewareNotConnected`, `middlewareNotSetUp`, 2026-12-04), `companyProfileIncomplete`, `scuStepMissing`,
`startReceiptExists`, `dayOpen` (stop receipt), `confirmationMismatch`, `usedByRegisters` (printer delete),
`notLabelPrinter` (set default, feature 011 code reused), `printerUnavailable` / `printerNotFound` (feature 011 codes
reused for receipts), `invalidPbm`, `logoTooLarge`, `invalidVatId`, `exportRange`,
`exportNotReady`, `exportViaPortal` (only if spike S1 shows the cloud cannot serve the DEP, research R9), `denominations: sumMismatch | invalidValue` (closing), `cardPaymentRunning` (013 code reused: stop receipt and queue change while a card payment runs);
certificate upload codes of feature 011 stay for printers only (`certificateWrongDevice` and the middleware use are removed, 2026-12-04).

German texts per code are in [contracts/ui-routes.md](./contracts/ui-routes.md).
