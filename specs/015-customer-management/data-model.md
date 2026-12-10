# Data Model: Customer management (Kunden)

**Feature**: [spec.md](./spec.md) | **Research**: [research.md](./research.md)

One additive EF Core migration `AddCustomers` (SQL Server). Names in code and database are English; German appears only in the UI.
Conventions as in 002–014: `Guid` keys (`Guid.CreateVersion7()`), `rowversion` for ETags, `datetimeoffset` UTC, `nvarchar` with a
case-insensitive collation, history in `HistoryEntries`.

## New tables

### `Customers`

| Column | Type | Rules |
|---|---|---|
| `Id` | `uniqueidentifier` PK | |
| `Number` | `int` NOT NULL, unique | From sequence `CustomerNumbers` (start 1); internal, shown only for anonymised records |
| `Status` | `tinyint` NOT NULL | `1 Active`, `2 Deactivated`, `3 Anonymised` |
| `FirstName` | `nvarchar(100)` NULL | Required (trimmed, 1–100) while not anonymised; `NULL` once anonymised |
| `LastName` | `nvarchar(100)` NULL | Same |
| `Street` | `nvarchar(150)` NULL | Optional |
| `HouseNumber` | `nvarchar(30)` NULL | Optional; free text incl. "12/3/5" |
| `Plz` | `char(4)` NULL | Optional; `CHECK (Plz LIKE '[1-9][0-9][0-9][0-9]')` |
| `Place` | `nvarchar(100)` NULL | Optional ("Ort") |
| `Email` | `nvarchar(254)` NULL | Optional; format checked |
| `Phone` | `nvarchar(40)` NULL | Optional; digits, spaces, `+ / - ( )` |
| `DiscountLevelId` | `uniqueidentifier` NULL FK → `DiscountLevels` (no cascade) | |
| `CardEan` | `char(13)` NULL | Current card number; filtered unique index (`WHERE CardEan IS NOT NULL`); `NULL` once anonymised |
| `NameKey` | computed persisted | `lower(replace(FirstName+'|'+LastName+'|'+Plz+'|'+Place,' ',''))`, indexed (duplicate check, R10) |
| `AddressKey` | computed persisted | `lower(replace(Street+'|'+HouseNumber+'|'+Plz+'|'+Place,' ',''))`, indexed; `NULL` when street or PLZ is missing |
| `CreatedAt` | `datetimeoffset` NOT NULL | |
| `LastSaleAt` | `datetimeoffset` NULL | Set by `SaleRecorder` for sales (R6) |
| `RowVersion` | `rowversion` | ETag |

Indexes: `(Status, LastName, FirstName)`; `(Status, LastSaleAt)`; `(Status, CreatedAt)`; `NameKey`; `AddressKey`.
Whether the street is in the address directory is not stored: the details read checks it against the active version (Story 5, scenario 7).

`CHECK`: `Status = 3` ⇔ (`FirstName`, `LastName`, `CardEan` are `NULL`); `Status <> 3` ⇒ `FirstName`, `LastName`, `CardEan` NOT NULL.

**State transitions**

```text
Active ⇄ Deactivated            (customers.edit)
Active | Deactivated → Anonymised   (customers.manage or retention sweep; only with linked transactions; irreversible)
Active | Deactivated → (deleted)    (customers.edit or retention sweep; only without linked transactions)
```

An anonymised customer cannot be edited, reactivated, printed, linked or deleted.

### `CustomerCardNumbers` – every card number ever issued

| Column | Type | Rules |
|---|---|---|
| `Ean` | `char(13)` PK | Valid EAN-13 with prefix `2147391` (`CHECK`) |
| `CustomerId` | `uniqueidentifier` NULL | The holder; `NULL` after deletion, anonymisation or replacement (row kept: the number stays blocked) |
| `Origin` | `tinyint` NOT NULL | `1 Generated`, `2 Supplied` |
| `IssuedAt` | `datetimeoffset` NOT NULL | |

Inserted in the same transaction as the customer (or the card replacement). A duplicate key ⇒ `cardNumberTaken`.

### `DiscountLevels`

| Column | Type | Rules |
|---|---|---|
| `Id` | `uniqueidentifier` PK | |
| `Name` | `nvarchar(100)` NOT NULL, unique (CI) | Trimmed, 1–100 |
| `Percent` | `decimal(5,2)` NOT NULL | `CHECK (Percent BETWEEN 0 AND 100)` |
| `IsDefault` | `bit` NOT NULL | Filtered unique index `WHERE IsDefault = 1` |
| `RowVersion` | `rowversion` | ETag |

### Address directory (R2, R3)

`AddressDirectoryVersions`

| Column | Type | Rules |
|---|---|---|
| `Id` | `int` identity PK | |
| `ReferenceDate` | `date` NOT NULL | Stichtag of the source |
| `Status` | `tinyint` NOT NULL | `1 Importing`, `2 Active`, `3 Retired`, `4 Failed` |
| `SourceEtag` | `nvarchar(200)` NULL | |
| `SourceLastModified` | `datetimeoffset` NULL | |
| `PlaceCount`, `StreetCount` | `int` NOT NULL | |
| `StartedAt`, `FinishedAt` | `datetimeoffset` | |

Filtered unique index: at most one row with `Status = 2`.

`AddressPlaces` — PK `(VersionId, Plz, Place)`; `Plz char(4)`, `Place nvarchar(100)`.
`AddressStreets` — PK `(VersionId, Plz, Place, Street)`; `Street nvarchar(150)`.

`AddressDirectoryState` (single row, `Id = 1`)

| Column | Type | Rules |
|---|---|---|
| `LastCheckAt` | `datetimeoffset` NULL | Every job run |
| `LastSuccessAt` | `datetimeoffset` NULL | Last run that ended without error (imported or "unchanged") |
| `LastImportAt` | `datetimeoffset` NULL | Last version that became active |
| `LastError` | `nvarchar(1000)` NULL | Cleared on success; no personal data |
| `LastSourceEtag`, `LastSourceModified` | | For the conditional `GET` |

### `MaintenanceRuns` (operational, 90 days)

`Id`, `StartedAt`, `FinishedAt`, `Step` (`retention` | `addressDirectory`), `Outcome` (`ok` | `failed`), `Anonymised`, `Deleted`,
`Message` (no personal data). Older rows are deleted by the job itself.

## Changed tables

### `Categories` (feature 003)

| Column | Change |
|---|---|
| `NoCustomerDiscount` | **new** `bit NOT NULL DEFAULT 0`; history field `noCustomerDiscount` |

### `RegisterTransactions` (feature 010)

| Column | Change |
|---|---|
| `CustomerId` | **new** `uniqueidentifier NULL` FK → `Customers` (`NO ACTION`); index `(CustomerId, RecordedAt DESC)`; only for `Sale` and `Cancellation` (`CHECK`) |
| `CustomerDiscountLevelName` | **new** `nvarchar(100) NULL` – snapshot at link time |
| `CustomerDiscountPercent` | **new** `decimal(5,2) NULL` – snapshot at link time |
| `CustomerDiscountAmount` | **new** `decimal(9,2) NULL` – sum of the lines' customer-default discounts (sign as stored: positive amount; a cancellation stores the same positive value as its sale and is negated by `Kind` in the figures) |

`CHECK`: the three snapshot columns are all `NULL` iff `CustomerId IS NULL` — except after anonymisation, which never touches sales
(the `CustomerId` stays and points to the anonymised record).

### `RegisterSaleLines` (feature 010)

| Column | Change |
|---|---|
| `LineDiscount` | unchanged meaning: the line discount in euros, positive |
| `LineDiscountPercent` | **new** `decimal(5,2) NULL` – set when the discount was entered or defaulted as a percentage |
| `LineDiscountSource` | **new** `tinyint NOT NULL DEFAULT 0` – `0 None`, `1 Entered`, `2 CustomerDefault` |
| `CustomerDiscountEligible` | **new** `bit NOT NULL DEFAULT 1` – the eligibility recorded when the line was added |

Migration of existing rows: `LineDiscountSource = 1` where `LineDiscount > 0`, else `0`; `LineDiscountPercent = NULL`.
`CHECK`: `LineDiscountSource = 0` ⇔ `LineDiscount = 0`; `LineDiscountSource = 2` ⇒ `LineDiscountPercent IS NOT NULL`.

### `HistoryEntries`

`HistoryEntityType` + `Customer = 12`, `DiscountLevel = 13`. `HistoryEvent` + `Anonymised = 13`, `CardReplaced = 14`.
Customer history fields: `firstName`, `lastName`, `street`, `houseNumber`, `plz`, `place`, `email`, `phone`, `cardNumber` (personal,
removed on anonymisation) and `discountLevel` (`{id, name, percent}` snapshot), `status` (kept).

### Sequences

`CustomerCardNumbers` (`int`, 0–99 999, `NO CYCLE`, `NO CACHE`) — the counter of R4. `CustomerNumbers` (`int`, start 1, `NO CACHE`).

## Validation codes (API)

| Field | Codes |
|---|---|
| `firstName`, `lastName` | `required`, `tooLong` |
| `street`, `houseNumber`, `place` | `tooLong` |
| `plz` | `invalidFormat` (not four digits), `notInDirectory` (directory loaded and PLZ unknown) |
| `place` | `notInDirectory` (directory loaded and not a place of that PLZ) |
| `email` | `invalidFormat`, `tooLong` |
| `phone` | `invalidCharacters`, `tooLong` |
| `cardNumber` | `invalidFormat`, `invalidCheckDigit`, `outsideCustomerRange`, `cardNumberTaken` |
| `discountLevelId` | `notFound` |
| (generation) | `customerRangeExhausted` (409) |
| `name` (level) | `required`, `tooLong`, `duplicate` |
| `percent` (level) | `outOfRange`, `tooManyDecimals` |
| Article EANs | + `customerRange` (an article EAN with prefix `2147391`, FR-016) |
| Sale `customer` | `customerNotFound` (404 body code), `customerInactive` (409) |
| Sale lines | `lineDiscount.ambiguous`, `lineDiscountPercent.outOfRange`, `lineDiscountPercent.tooManyDecimals`, `lineDiscount.customerMismatch` |

## Refusal codes (409 unless noted)

`customerHasSales` (delete), `customerAnonymised` (any change to an anonymised record), `discountLevelInUse` (+ `customerCount`),
`customerInactive` (link/print/finalize), and the 006 print refusals unchanged. Stale `If-Match` → 412, missing → 428 (constitution).

## Retention sweep (FR-046a/b)

Due date = `coalesce(LastSaleAt, CreatedAt) + 3 years` (calendar years in Vienna time). Each run: for every customer not anonymised with
due date ≤ today → under the customer lock, delete (no linked transactions) or anonymise (otherwise), actor `system` / name
"automatisch". The Admin list "fällig in 30 Tagen" reads the same expression with `≤ today + 30`. A sale linking the customer moves
`LastSaleAt` and so the due date (FR-046b).
