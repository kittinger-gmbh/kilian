# Data Model: Point of Sale and Checkout (Kassa)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Research**: [research.md](./research.md)

Conventions as in 002–009: `Guid` ids (UUIDv7, `uniqueidentifier`), `rowversion` concurrency tokens on master data,
`datetimeoffset` stamps in UTC, enums as `tinyint`, English names. Money `decimal(9,2)` (±9.999.999,99), sale counts
`decimal(5,1)`, tax rates `decimal(5,2)` (as `TaxRates.Value`). FKs `NO ACTION` unless stated.

## Changed: `ProceedsAccounts` (feature 003)

| Column | Change |
|---|---|
| `AccountNumber smallint` | `CHECK` now `BETWEEN 2000 AND 2999 OR BETWEEN 4000 AND 4999` |
| `TaxRateId uniqueidentifier` | becomes **nullable**; `CHECK ((AccountNumber BETWEEN 2000 AND 2999 AND TaxRateId IS NULL) OR (AccountNumber BETWEEN 4000 AND 4999 AND TaxRateId IS NOT NULL))` |

Derived, not stored: `Kind` = `Asset` (2000–2999) | `Proceeds` (4000–4999). Uniqueness of number and name across both kinds
(existing indexes). Rules:

- Categories accept only `Proceeds` accounts (`accountKind` 400 otherwise); registers only `Asset` accounts.
- Delete refused while a category, a register or a sale line refers to the account (`inUse` with counts).

## Changed: `StockMovements` (feature 005)

- `MovementType`: + `Sale = 4`. A `Sale` movement is created finalized, never a draft: `Status = Finalized`,
  `SourceLocationId` = register location, `ReasonId` = fixed "Verkauf" (sale) or "Storno" (cancellation), `VendorId`,
  `DestinationLocationId`, `RevertsMovementId` `NULL`; `CreatedAt = FinalizedAt = EffectiveAt = RecordedAt` of the
  transaction; stamps = the person who finalized.
- Lines: `Quantity` = sale count (positive = sold, negative = returned); for cancellations the negated count. Ledger
  `StockEntries.Delta = −Quantity` at the source location; lines with the same article are merged per movement (a basket
  has one line per article anyway).
- Revert of a `Sale` movement → 409 `notRevertable`.

## Changed: `StockLocations` (feature 005)

Deactivation refused with 409 `usedByRegisters {names}` while an active register uses the location.

## New: `Registers`

| Column | Type | Rules |
|---|---|---|
| `Id` | `uniqueidentifier` PK | the register identifier; never reused (FR-006) |
| `Name` | `nvarchar(100)` | trimmed, 1–100; unique ignoring case (`NameKey` computed upper, unique index) |
| `LocationId` | FK → `StockLocations` | active when set or changed |
| `AccountId` | FK → `ProceedsAccounts` | asset kind; active when set or changed; changeable only while `RegisterStates.LastNumber = 0` (`accountLocked`) |
| `IsActive` | `bit` | deactivate only while `RegisterStates.OpenDayId IS NULL` (`dayOpen`) |
| `RowVersion` | `rowversion` | ETag |

Delete only while `LastNumber = 0` (`hasTransactions`); deletes the state row too. History: `HistoryEntityType.Register = 9`
(created, changed name/location/account, deactivated, reactivated, deleted).

## New: `RegisterStates` (1:1 with `Registers`, PK = `RegisterId`)

| Column | Type | Meaning |
|---|---|---|
| `RegisterId` | PK, FK → `Registers` (`CASCADE`) | |
| `Balance` | `decimal(9,2)` | current cash; `CHECK (Balance >= 0)`; starts 0,00 (FR-007) |
| `LastNumber` | `int` | number of the latest transaction; starts 0 |
| `TurnoverTotal` | `decimal(11,2)` | sum of sale and cancellation totals since creation (FR-033) |
| `OpenDayId` | FK → `RegisterDays`, nullable | the day currently open, if any |

Locked `WITH (UPDLOCK, ROWLOCK)` by every transaction, closing and reopening (research R3).

## New: `RegisterDays`

| Column | Type | Rules |
|---|---|---|
| `Id` | PK | |
| `RegisterId` | FK | unique (`RegisterId`, `Date`) |
| `Date` | `date` | calendar date in the shop time zone (`ShopClock`) |
| `OpenedAt` | `datetimeoffset` | time of the first transaction |
| `OpeningBalance` | `decimal(9,2)` | `Balance` before the first transaction |
| `Status` | `tinyint` | `Open = 1`, `Closed = 2` |

State transitions:

```text
(none) --first transaction of date D--> Open --closing (counted = balance)--> Closed
Closed --reopen (D = today, latest day)--> Open
```

Day rules for a new transaction at time `now` (today = `ShopClock.ToShopTime(now).Date`), research R5:
`OpenDayId` set with `Date < today` → `dayNotClosed {date}`; today's day `Closed` → `dayClosed`; else today's day (create).
Closing of an earlier unclosed day is allowed at any later time and refers to that day.

## New: `RegisterDayClosings`

| Column | Type | Rules |
|---|---|---|
| `Id` | PK | |
| `DayId` | FK → `RegisterDays` | several per day when reopened |
| `RegisterId` | FK | index (`RegisterId`, `ClosedAt DESC`) |
| `Counted` | `decimal(9,2)` | = `Expected` (FR-040) |
| `Expected` | `decimal(9,2)` | `Balance` at closing |
| `LastNumber` | `int` | the latest transaction number included |
| `Figures` | `nvarchar(max)` JSON | snapshot of the day figures (FR-036) at closing: opening balance, sales count, gross turnover, returns, cancellations (count, total), discounts, per tax rate (rate, gross, net, tax), deposits, withdrawals |
| `ClosedAt`, `ClosedById`, `ClosedByName` | | |
| `ReopenedAt`, `ReopenedById`, `ReopenedByName` | nullable | set by "Tag wieder öffnen" |

Denomination counts are not stored: counting by denomination is a frontend helper that sums into `Counted` (values in cents:
notes 50000, 20000, 10000, 5000, 2000, 1000, 500; coins 200, 100, 50, 20, 10, 5, 2, 1).

## New: `RegisterTransactions`

| Column | Type | Rules |
|---|---|---|
| `Id` | `uniqueidentifier` PK | client-generated for every kind (idempotency, R6); later the fiskaltrust `cbReceiptReference` and `x-operation-id` (R15) |
| `RegisterId` | FK | unique (`RegisterId`, `Number`) |
| `Number` | `int` | `LastNumber + 1` under the state lock; gap-free (FR-031) |
| `Kind` | `tinyint` | `Sale = 1`, `Cancellation = 2`, `Deposit = 3`, `Withdrawal = 4` |
| `DayId` | FK → `RegisterDays` | index (`DayId`, `Number DESC`) incl. `Kind`, `Amount`, `RecordedAt` |
| `RecordedAt` | `datetimeoffset` | server time |
| `RecordedById`, `RecordedByName` | | |
| `Amount` | `decimal(9,2)` | signed effect on the balance: sale/cancellation total, +deposit, −withdrawal; ≠ 0 except a sale with total 0,00 |
| `BalanceAfter` | `decimal(9,2)` | ≥ 0 |
| `Subtotal` | `decimal(9,2)` null | sales/cancellations: sum of line totals |
| `DiscountKind` | `tinyint` null | `Amount = 1`, `Percent = 2` |
| `DiscountValue` | `decimal(9,2)` null | entered value (euros or percent) |
| `DiscountAmount` | `decimal(9,2)` null | resulting euros |
| `Total` | `decimal(9,2)` null | = `Amount` for sales/cancellations |
| `PaymentMethod` | `tinyint` null | `Cash = 1` |
| `Given`, `Change` | `decimal(9,2)` null | only when given was entered |
| `TurnoverAfter` | `decimal(11,2)` null | sales/cancellations (FR-033) |
| `CancelsTransactionId` | FK → self, null | unique filtered index (`WHERE NOT NULL`) → cancelled at most once |
| `StockMovementId` | FK → `StockMovements`, null | sales/cancellations |
| `Reason` | `nvarchar(200)` null | deposits/withdrawals, trimmed 1–200 |

No update or delete through the API. `CHECK`s tie the nullable columns to `Kind`.

## New: `RegisterSaleLines`

| Column | Type | Rules |
|---|---|---|
| `TransactionId` | FK | PK (`TransactionId`, `Position`) |
| `Position` | `smallint` | basket order |
| `ArticleId` | FK → `Articles` (`NO ACTION`: blocks deletion, FR-034) | |
| `ArticleName` | `nvarchar(200)` | copy at finalize |
| `Ean` | `char(13)` null | scanned EAN |
| `Count` | `decimal(5,1)` | ≠ 0, −999,9…999,9 |
| `UnitPrice` | `decimal(9,2)` | > 0 |
| `LineDiscount` | `decimal(9,2)` | ≥ 0, ≤ abs(line amount); sign follows the count when applied |
| `DistributedDiscount` | `decimal(9,2)` | share of the transaction discount (FR-021) |
| `LineTotal` | `decimal(9,2)` | line amount − sign × line discount − distributed discount |
| `TaxRate` | `decimal(5,2)` | copy of the rate's value |
| `TaxRateId` | FK → `TaxRates` | |
| `AccountId` | FK → `ProceedsAccounts` | proceeds account of the category at finalize |

Cancellation lines: same columns with `Count`, `LineDiscount` (kept positive; sign follows count), `DistributedDiscount`,
`LineTotal` negated.

## New: `RegisterSaleTaxTotals`

PK (`TransactionId`, `TaxRateId`); `TaxRate decimal(5,2)`, `Gross`, `Net`, `Tax` `decimal(9,2)` (FR-032). Sum of `Gross` =
`Total`.

## Validation codes (400 `ValidationProblemDetails`, field → codes)

| Field | Codes |
|---|---|
| `name` (register) | `required`, `tooLong`, `nameTaken` (409) |
| `locationId`, `accountId` | `required`, `notFound`, `inactive`, `accountKind` |
| `accountNumber` | `outOfRange` (message names 2000–2999 and 4000–4999), `taken` |
| `taxRateId` | `required` (proceeds), `notAllowed` (asset) |
| `lines` | `required`, `tooMany` (> 200), `duplicateArticle` |
| `lines[i].count` | `required`, `zero`, `outOfRange`, `tooManyDecimals` |
| `lines[i].unitPrice` | `outOfRange` |
| `lines[i].lineDiscount` | `negative`, `tooManyDecimals`, `exceedsLine` |
| `discount` | `withReturns`, `exceedsSubtotal`, `outOfRange`, `tooManyDecimals` |
| `given` | `belowTotal`, `notAllowed` (total ≤ 0) |
| `amount` (cash movement) | `required`, `notPositive`, `tooLarge`, `tooManyDecimals` |
| `reason` | `required`, `tooLong` |
| `counted` | `required`, `negative`, `tooManyDecimals` |

## Refusal codes (409 `PosRefusal`)

`registerInactive`, `dayClosed`, `dayNotClosed {date}`, `articleInactive {article: {id, name}}`, `articleDeleted {article: {id}}`,
`insufficientCash {available}`, `alreadyCancelled {cancellation: {id, number}}`, `isCancellation`, `notASale`,
`locationInactive {location: "<name>"}` (cancellation), `countMismatch {expected, counted, difference}`, `lastNumberChanged {figures}`,
`notReopenable`, `noOpenDay` (closing without an open day), `idConflict` (id used on another register).
