# Data Model: Card Payments with SumUp Solo (Kartenzahlung)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Research**: [research.md](./research.md)

One migration `AddCardPayments`: three new tables, new nullable columns, one changed enum. Money is `decimal(9,2)` in euros as in
feature 010; SumUp amounts are integer cents at the client boundary only (`MinorUnits`). Times are `datetimeoffset` (server time).

## New: `CardTerminals`

| Column | Type | Rules |
|---|---|---|
| `Id` | `uniqueidentifier` PK | UUIDv7, never reused |
| `Name` | `nvarchar(60)` | trimmed, 1–60; unique ignoring case (computed `NameKey`, unique index) |
| `ReaderId` | `varchar(40)` | SumUp reader id (`rdr_…`); unique; set at pairing |
| `DeviceIdentifier` | `varchar(64)` NULL | SumUp `device.identifier` (serial), shown to Admins |
| `DeviceModel` | `varchar(20)` | `solo` or `virtual-solo` (sandbox) |
| `MenuLockActive` | `bit` | true only after SumUp confirmed the settings PATCH with `PinVersion` |
| `MenuLockError` | `varchar(30)` NULL | failure code of the last lock attempt that proved nothing (`readerOffline`, `actionFailed`, `timeout`, `serviceUnavailable`, `configuration`); NULL after a 2xx or an "unsupported" answer. `unsupportedFirmware`/`unsupportedModel` are not stored as errors: they set `MenuLockSupport = unsupported` |
| `MenuLockSupport` | `varchar(12)` | `supported`, `unsupported`, `unknown` (default `unknown`): the proof of the last menu lock attempt (R17): 2xx → `supported`, 422 firmware/model → `unsupported`, any other failure leaves it unchanged. Never changed by status reads. New in migration `AddMenuLockSupport` |
| `PinVersion` | `varchar(64)` NULL | Key Vault secret version holding the PIN the device has; NULL before the first successful lock. Never the PIN |
| `IsActive` | `bit` | default 1 |
| `RowVersion` | `rowversion` | ETag source |

- Delete: allowed only when no register refers to it (`terminalAssigned`) and no active card payment exists (`cardPaymentRunning`).
  Deleting unpairs at SumUp (`DELETE reader`; 404 there counts as done) and deletes the PIN secret. `CardPayments.TerminalId` is
  `SET NULL`; payments keep `TerminalName`.
- Deactivate: refused while a card payment on it is active (`cardPaymentRunning`).
- A terminal is usable for payments when `IsActive && !(MenuLockSupport = supported && !MenuLockActive)` (was `IsActive && MenuLockActive`; FR-005, FR-040).
- Derived lock state (API `menuLock.state`, not stored): `supported` and active → `active`; `supported` and not active → `inactive`; `unsupported` → `unavailable`; `unknown` → `unknown`.
- Transitions (only by a lock attempt at pairing or by the Admin action, R17): `unknown|unsupported|supported → supported` on 2xx; `unknown|supported → unsupported` on a 422 firmware/model answer (a lock that was active and its `PinVersion` are kept); other failures change nothing but `MenuLockError`. Status reads change nothing. Pairing sets the initial value.
- **Migration `AddMenuLockSupport`** (additive, on top of the existing `AddCardPayments`): add the column; backfill `MenuLockSupport = 'supported'` where `MenuLockActive = 1`, `'unsupported'` where `MenuLockError IN ('unsupportedFirmware','unsupportedModel')`, else `'unknown'` (stays so until an Admin retries); set `MenuLockError = NULL` where the new support is `unsupported`. CHECK `MenuLockSupport IN ('supported','unsupported','unknown')`. Down: drop the column.

## Changed: `Registers` (feature 010)

| Column | Type | Rules |
|---|---|---|
| `CardTerminalId` | `uniqueidentifier` NULL FK → `CardTerminals.Id` (`NO ACTION`) | at most one terminal; many registers may share one; only an active terminal can be set; part of the register's history (`cardTerminal` field) and ETag |

Register deactivation is additionally refused while the register has an active card payment (`cardPaymentRunning`).

## New: `CardPayments`

One attempt to charge an amount for one pending sale (FR-031). Not a register transaction; no number.

| Column | Type | Rules |
|---|---|---|
| `Id` | `uniqueidentifier` PK | server UUIDv7; also sent as SumUp checkout `description` reference and `affiliate.foreign_transaction_id` |
| `RegisterId` | `uniqueidentifier` FK | |
| `TerminalId` | `uniqueidentifier` NULL FK (`SET NULL`) | |
| `TerminalName` | `nvarchar(60)` | copied at start |
| `SaleId` | `uniqueidentifier` | the client's sale id (010 R6); unique; becomes `RegisterTransactions.Id` on success |
| `DayId` | `uniqueidentifier` NULL, FK → `RegisterDays` | the business day that was open at start; the sale is recorded on it (R5). `null` when none was open: a start never begins a day (a refused payment would leave a day without sales that demands a closing); the settled sale then begins or uses today's day |
| `SaleRequest` | `nvarchar(max)` | JSON of the validated `SaleInput` (lines, discount) plus `cashPart`, `given`; ≤ 64 KB |
| `Total` | `decimal(9,2)` | server-computed sale total; > 0 |
| `CashPart` | `decimal(9,2)` | 0 ≤ `CashPart` < `Total` |
| `Amount` | `decimal(9,2)` | `Total − CashPart`; > 0; what the terminal charges |
| `Status` | `tinyint` | see state machine |
| `Progress` | `tinyint` NULL | last reader state while running: `waitingForCard`, `waitingForPin`, `waitingForSignature`, `processing` |
| `CheckoutId` | `varchar(64)` NULL | SumUp `checkout_id` after create |
| `ClientTransactionId` | `varchar(64)` NULL | SumUp `client_transaction_id` |
| `SumUpTransactionId` | `varchar(64)` NULL | SumUp transaction `id` (needed for refunds), looked up on success |
| `TransactionCode` | `varchar(32)` NULL | SumUp `transaction_code`, shown in sale details |
| `FailureCode` | `varchar(30)` NULL | KILIAN code (R11) for failed/timedOut/start errors |
| `StartedAt` | `datetimeoffset` | |
| `Deadline` | `datetimeoffset` | `StartedAt + 60 s` |
| `AbortRequestedAt` | `datetimeoffset` NULL | set by "Zahlung abbrechen" |
| `LastCheckedAt` | `datetimeoffset` NULL | last SumUp lookup; throttles to one per 2 s (R4) |
| `EndedAt` | `datetimeoffset` NULL | set on every final status |
| `StartedById`, `StartedByName` | | person |
| `ResolvedById`, `ResolvedByName`, `ResolvedAt` | NULL | Admin resolution of `unclear` |

Indexes: unique `SaleId`; filtered unique `(RegisterId)` and `(TerminalId)` `WHERE Status IN (1,2,3,4)` (one active payment per
register and per terminal, R9; an `unclear` payment therefore blocks a shared terminal for every register); `(Status, Deadline)` for the sweeper. `SaleRequest` is kept after the payment ends (diagnosis);
rows are retained like transactions (010 FR-034).

**ETag** (constitution "Concurrency"): computed from `Id`, `Status` and `AbortRequestedAt`; abort and resolve require it in `If-Match`. Polling fields (`Progress`, `LastCheckedAt`) do not change it.

### State machine (`Status`)

| Value | Name | Active | Meaning / entered when |
|---|---|---|---|
| 1 | `starting` | yes | row inserted, SumUp create checkout not yet answered |
| 2 | `running` | yes | SumUp accepted the checkout (`checkout_id` stored) |
| 3 | `timingOut` | yes | deadline passed; terminate sent; waiting up to 20 s for SumUp's final status |
| 4 | `unclear` | yes | no final status from SumUp after the timeout window; checked every 30 s |
| 5 | `succeeded` | no | SumUp `successful`; the sale is recorded in the same database transaction |
| 6 | `failed` | no | SumUp `failed` (declined, PIN, card removed …) or create checkout refused (`terminalBusy`, `terminalOffline`, …) |
| 7 | `aborted` | no | SumUp `failed`/`cancelled` after "Zahlung abbrechen" |
| 8 | `timedOut` | no | SumUp `failed`/`cancelled` after the 60 s timeout |
| 9 | `resolvedFailed` | no | `unclear` resolved by an Admin as failed (SumUp re-checked first) |

Transitions (every one `UPDATE … WHERE Id = @id AND Status = @from`; first writer wins):

```text
starting ──create ok──▶ running ──successful──▶ succeeded
   │                      │  └──failed/cancelled──▶ failed | aborted (AbortRequestedAt set)
   └──create refused──▶ failed
running ──now > Deadline──▶ timingOut ──successful──▶ succeeded
                               ├──failed/cancelled──▶ timedOut (aborted if AbortRequestedAt)
                               └──20 s without final──▶ unclear ──successful──▶ succeeded
                                                           ├──failed/cancelled──▶ timedOut
                                                           └──Admin resolve (after 5 min, SumUp re-checked)──▶ resolvedFailed
```

`successful` wins from every active status, also after an abort request (FR-027). `starting` older than 30 s without a checkout id
(crash during create) is resolved by the sweeper: SumUp is asked for the reader's checkout by client reference; none → `failed`
(`serviceUnavailable`).

## New: `CardRefunds`

| Column | Type | Rules |
|---|---|---|
| `Id` | `uniqueidentifier` PK | |
| `OriginalTransactionId` | `uniqueidentifier` FK → `RegisterTransactions` | unique (one refund per sale, like one cancellation) |
| `CancellationId` | `uniqueidentifier` | the client's cancellation id (010 R6); becomes the cancellation's transaction id |
| `CardPaymentId` | `uniqueidentifier` FK → `CardPayments` | the original card part |
| `Amount` | `decimal(9,2)` | the full card part |
| `Status` | `tinyint` | 1 `pending`, 2 `succeeded`, 3 `failed` |
| `FailureCode` | `varchar(30)` NULL | `refundNotAllowed`, `notRefundable`, `serviceUnavailable` |
| `RequestedAt`, `EndedAt` | `datetimeoffset` | |
| `RequestedById`, `RequestedByName` | | |

A `failed` refund row is replaced (status back to `pending`) by a later retry with a new cancellation id; `succeeded` is final.

## Changed: `RegisterTransactions` (feature 010)

| Column | Type | Rules |
|---|---|---|
| `Amount` | unchanged | still the signed effect on the **cash** balance: the cash part of a sale, the negated cash part of a cancellation |
| `CardAmount` | `decimal(9,2)` NULL | sale: card part (> 0); cancellation: negated card part (< 0); NULL otherwise |
| `CardPaymentId` | `uniqueidentifier` NULL FK → `CardPayments`, unique | sales with a card part |
| `CardRefundId` | `uniqueidentifier` NULL FK → `CardRefunds`, unique | cancellations with a card part |
| `PaymentMethod` | `tinyint` | + `2 = card`, `3 = cashAndCard` |
| `Given`, `Change` | unchanged | refer to the cash part; NULL for card-only |

CHECKs (new): for sales and cancellations `Total = Amount + ISNULL(CardAmount, 0)`; `CardAmount IS NULL OR Kind IN (1, 2)`;
`PaymentMethod = 1 ⇔ CardAmount IS NULL`. Old rows satisfy them (`Total = Amount`, `CardAmount` NULL).

`RegisterLedger.Book(state, cashEffect, turnoverDelta)` is called with `(Amount, Total)`: the balance moves by cash only, the turnover
total by the sale total (010 FR-033).

## Changed: day figures (`DayFigures`, closings snapshot)

| Field | Rule |
|---|---|
| `grossTurnover` | `Σ Total` of sales and cancellations (was `Σ Amount`; equal for cash-only days) |
| `cashTurnover` | `Σ Amount` of sales and cancellations |
| `cardTurnover` | `Σ CardAmount` of sales and cancellations (refunds negative) |
| `cardCount` | number of sales with a card part (refunds are listed in `cardPayments` but do not lower the count) |
| `paymentMethods` | `[{ method: cash, count, total }, { method: card, count, total }]`; a split sale counts in both |
| `cardPayments` | list: time, transaction number, kind (`sale`/`cancellation`), amount, terminal name, transaction code |
| `expectedBalance` | unchanged formula (`opening + Σ Amount`), so card parts never count (FR-032) |

Closing snapshots taken before this feature have no card fields; readers default them to 0 / empty.

## History

`HistoryEntityType.CardTerminal` (next free value; coordinate with feature 012). Events: `created` (name), `changed` (name),
`deactivated`, `reactivated`, `menuLockActivated` and `menuLockFailed` (code; a "not supported" answer is neither, R17), `pinViewed`, `pinRenewed`, `deleted`. Never the PIN.
Register history gains field `cardTerminal` (name, old → new).

## Validation codes (400 `ValidationProblemDetails`, field → codes)

| Field | Codes |
|---|---|
| `name` (terminal) | `required`, `tooLong`, `duplicate` |
| `pairingCode` | `required`, `format` (not 8–9 alphanumerics after removing spaces) |
| `cashPart` | `negative`, `tooManyDecimals`, `notBelowTotal` (a cash part ≥ total is a cash sale, not a card start) |
| `given` | `belowCashPart`, `notAllowed` (no cash part) |
| `cardTerminalId` (register) | `notFound`, `inactive` |
| plus every code of 010 `SaleInput` | |

## Refusal codes (409 `PosRefusal` / `CardTerminalRefusal`)

| Code | When | German text (frontend) |
|---|---|---|
| `noCardTerminal` | register has no usable terminal | "Dieser Kassa ist kein Kartenterminal zugeordnet." |
| `terminalInactive` | assigned terminal deactivated | "Das Kartenterminal ist deaktiviert." |
| `menuLockUnavailable` | renew the PIN while the menu lock is not active (activating or retrying is never refused) | "Die Software des Terminals unterstützt die Menüsperre noch nicht." |
| `menuLockInactive` | firmware supports the lock but it is not active (never for `unsupported`/`unknown`) | "Die Menüsperre des Kartenterminals ist nicht aktiv. Bitte einen Admin verständigen." |
| `terminalOffline` | SumUp `OFFLINE` / `READER_OFFLINE` | FR-030 "Terminal offline" |
| `terminalBusy` | other active payment on the terminal / `READER_BUSY` | FR-030 "Terminal busy" |
| `cardPaymentRunning` | register already has an active payment; or closing, reopening, register/terminal deactivation, terminal deletion while one runs | "Auf dieser Kassa läuft gerade eine Kartenzahlung." |
| `serviceUnavailable` | SumUp 429/5xx/timeout/network, unknown error | FR-030 "SumUp not reachable" |
| `configuration` | SumUp 401/403 | "Die Kartenzahlung ist nicht richtig eingerichtet. Bitte einen Admin verständigen." |
| `abortNotPossible` | abort while the device is processing | FR-030 "Abort no longer possible" |
| `noCardPayment` | abort while the register has no active card payment | "Auf dieser Kassa läuft keine Kartenzahlung." |
| `notUnclear` | resolve on a payment that is not `unclear` or younger than 5 min | "Die Zahlung kann noch nicht als fehlgeschlagen markiert werden." |
| `cardRefundFailed` | refund refused/failed (`detail.code`: `refundNotAllowed`, `notRefundable`, `serviceUnavailable`) | FR-030 "Card refund failed" |
| `pairingCodeInvalid` | SumUp 404/409 on create reader | FR-030 "Pairing code invalid or expired" |
| `terminalAssigned` | delete while assigned (`detail.registers`) | "Das Kartenterminal ist noch folgenden Kassen zugeordnet: {Kassen}." |
| `pinUnavailable` | renew while offline, or no PIN yet | "Das Kartenterminal ist nicht erreichbar. Die bisherige PIN bleibt gültig." |
| plus every code of 010 FR-028 at start | | |

Payment outcome codes in `CardPaymentResponse.failureCode`: `declined`, `aborted`, `timedOut`, `terminalOffline`, `terminalBusy`,
`serviceUnavailable`, `configuration`, `resolvedFailed`.
