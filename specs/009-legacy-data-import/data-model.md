# Data Model: Legacy Data Import

**Feature**: [spec.md](./spec.md) | **Research**: [research.md](./research.md)

The import adds **no table and no column** to kilian. It reads the old schema, builds an in-memory
model, checks it, and writes kilian's existing entities (002–005 data models). This document fixes
what is read, how it maps, and which checks apply.

## Legacy schema read

Only these tables and columns are read (FR-004, FR-005); a missing one is a precondition error
(FR-020). Everything else in the backup is ignored.

| Table | Columns read | Not read (no counterpart) |
|---|---|---|
| `taxRates` | `taxRateId`, `taxRate` (int, percent) | `shoeppingKey` |
| `accounts` | `accountId` (char(4)), `taxRate` (→ `taxRates.taxRateId`) | — |
| `vendor` | `vendorID`, `label` (nvarchar(50)), `calculation` (decimal(3,1)) | — |
| `category` | `categoryID`, `parent`, `label`, `account` (char(4), no FK) | `oldCatID`, `matchString` |
| `article` | `articleID`, `ean` (varchar(18)), `manufArt` (nvarchar(20)), `label` (nvarchar(255)), `vendor`, `price_buy`, `price_sell` (decimal(6,2)), `category`, `timestamp` | `account`, `comments`, `oldID`, `picture`, `parent`, `isShoeppingProduct`, `shoeppingUnit` |
| `location` | `locationID`, `label`, `barcode` (only to name an unnamed box) | `parent` |
| `stock` | `stockID`, `articleID`, `locationIn`, `locationOut`, `amount` (decimal(10,1)), `timestamp`, `comment`, `usr` (both grouping only, never written) | — |
| `inventory` | `articleID`, `price`, `timestamp` (buying-price source only, R13) | `inventoryID`, `locationID`, `amount`, `deviceID`, `calculation`, `invYear` |

Never read: `inventoryCorrection`, `inventoryCorrection2`, `stockTemp`, `csv`, `sysVar`,
`dtproperties`, `sysdiagrams`, all views, functions and procedures.

## In-memory model

Built once per run from the restored database (`LegacyData`), then derived (`ImportModel`).

| Record | Fields | Notes |
|---|---|---|
| `LegacyVendor` | OldId, Name (trimmed, control characters removed), Factor | |
| `LegacyCategory` | OldId, ParentOldId?, Name, AccountNumber (int?) | |
| `LegacyArticle` | OldId, Ean?, ManufacturerNumber?, Name, VendorOldId?, CategoryOldId?, BuyingPrice?, SellingPrice?, CreatedAt (old `timestamp`) | |
| `LegacyLocation` | OldId, Label?, Barcode?, IsBookkeeping | Bookkeeping: ids 1, 2, 3, 44 (R10) |
| `LegacyMovementRow` | OldId, ArticleOldId, FromOldId, ToOldId, Amount, Timestamp, Comment, User | |
| `LegacyStocktakePrice` | ArticleOldId, Price, Timestamp | rows with price > 0 only |
| `VendorGroup` | Members (old ids), Name, Factor, chosen by | after merge (R6) |
| `ArticleGroup` | Members (old ids), Survivor (old id), Eans (union), Name, CategoryOldId, Prices, ManufacturerNumber | singleton or merge (R7) |
| `PlannedMovement` | Type, ReasonKey, Vendor?, Source?, Destination?, OccurredAt (UTC), Lines | after classification and grouping (R8) |
| `Finding` | Severity (Blocking/Warning), Code, OldIds, Name, Value, Message (German) | |

## Mapping to kilian

Ids are new `Guid.CreateVersion7()` values; the old→new mapping exists only in memory and the
report. All records are created active unless stated. Every created record gets one history entry
`Created` by actor id `legacy-import`, name "Datenübernahme", `OccurredAt` = import time (FR-014),
using the kind's existing `…History.Created` snapshot.

| kilian entity | From | Rules |
|---|---|---|
| `TaxRate` | `taxRates` used by an imported proceeds account | `Percentage` = `taxRate`. Tax rates with the same percentage become one kilian tax rate, because kilian keeps percentages unique; every proceeds account of those old rates points to that one tax rate. |
| `ProceedsAccount` | `accounts` used by an imported category | `AccountNumber` = `accountId`; `Name` = "Erlöskonto <number>"; `TaxRateId` mapped |
| `Vendor` | `VendorGroup` with at least one imported article | `Name` from the member with the lowest old id; `CalculationFactor` = common or chosen factor |
| `Category` | category with an imported article, plus its top-level parent | `Name`, `ParentId`, `ProceedsAccountId` mapped from `account` |
| `Article` | `ArticleGroup` | Name, vendor (group), category, prices (buying price derived per R13), `ManufacturerNumber` (trimmed, empty → null) |
| `ArticleEan` | group's EANs, normalised by `Ean.Normalise` | 12 digits → leading 0 |
| `StockLocation` | non-bookkeeping old place used by an imported movement | `Name` = label or "Kiste <barcode>"; `IsActive = false` when its final stock is 0 for every article |
| `MovementReason` | created once if any movement needs it | "Korrektur (Altsystem)", `CorrectionDirection = Both`, `FixedKind = null`, `IsActive = false` (FR-013) |
| `StockMovement` (+ `Locations`, `Lines`, `Counts`) | `PlannedMovement` | `Status = Finalized`; all stamps = `OccurredAt`, actor "Datenübernahme"; see research R8 |
| `StockEntry` | `MovementLedger.ForDelivery/ForTransfer/ForCorrection` | unchanged ledger arithmetic |
| `HistoryEntry` (movements) | `Created` + `Finalized` at `OccurredAt` | `MovementHistory.Created`, `MovementLedger.FinalizedChanges` |

### Old movement classification

See [research.md R8](./research.md#r8-old-movement-rows--kilian-movements). Normalisation before
classification: a negative amount swaps source and destination; amount 0 and rows whose source and
destination are both bookkeeping or identical are skipped and counted.

## Checks

Run on the complete model before any write (R6). **B** = blocking (run stops before writing),
**W** = warning (reported, run continues), **Q** = operator question.

| Code | Sev. | Condition | Report lists |
|---|---|---|---|
| `articleNoVendor` | B | `vendor` null or not an existing vendor | old id, name, EAN |
| `articleNoCategory` | B | `category` null or not an existing category | old id, name, EAN |
| `articleNoName` | B | `label` empty after trimming | old id, EAN, vendor |
| `articleNoSellingPrice` | B | `price_sell` null or ≤ 0 | old id, name, EAN |
| `articleInParentCategory` | B | category has sub-categories | old id, name, EAN, category |
| `categoryUnknownAccount` | B | category with articles (or a sub-category with articles) whose `account` is not in `accounts`, or whose account has no `taxRate` or one not in `taxRates` | old id, name, account |
| `categoryNoName` | B | category with articles (or a sub-category with articles) whose `label` is empty after cleaning | old id, account |
| `eanInvalid` | B | `Ean.Normalise` fails | old id, name, EAN, reason (format/length/check digit) |
| `eanShared` | B | one normalised EAN on articles of different merge groups | EAN, every article (old id, name) |
| `movementUnknownArticle` | B | carried-over `stock` rows whose `articleID` is not an existing old article | `stock` row old ids, the article id |
| `locationNameDuplicate` | B | two imported locations with the same name ignoring case | old ids, name |
| `valueOutOfRange` | B | price > 99,999.99, factor outside 1.00–9.99, quantity outside kilian's precision, name longer than kilian allows | old id, field, value |
| `vendorFactorDiffers` | Q / B | vendors merged by name with different factors (Q: asked, or answered in advance); a pre-given `--vendor-factor` answer that matches none of the factors is refused (B, exit 2) | old ids, names, factors, answer |
| `vendorMerged` | W | vendors merged by name | old ids, names, resulting name and factor |
| `manufacturerNumberShared` | W | same vendor group and manufacturer number on several articles | vendor, number, articles (old id, name, EAN, created) |
| `articlesMerged` | W | an `ArticleGroup` with more than one member | old ids → survivor |
| `buyingPriceDerived` | W | buying price missing or ≤ 0 | old id, name, derived price, source |
| `textCleaned` | W | control characters removed from a name | old id, kind, field |
| `notImportedEmpty` | W | vendor, category, location, account or tax rate without imported use | kind, old id, name |
| `movementRowsSkipped` | W | counts of skipped rows per reason (amount 0, no real place, empty group) | counts |
| `negativeStock` | W | final stock of an (article, location) below 0 | article, location, stock |

## Run state

```text
Start → Preconditions ─fail→ Refused (exit 2)
      → Restore & read ─fail→ Failed (exit 3)
      → Checks ─refused --vendor-factor→ Refused (exit 2, nothing written)
      → Checks ─blocking→ Blocked (exit 1, nothing written, no question asked)
      → Questions ─no answer→ Aborted (exit 5)
      → Write (one transaction; with --clear-test-data the clearing of R17 comes first) → Verify ─difference→ Rolled back (exit 3)
      → Trial: roll back (exit 0) | Real: commit (exit 0)
Always: stop the embedded SQL Server (the restored copy goes with the container); restore the Entra administrator snapshot (R16), then the firewall snapshot, if taken (exit 4 if either fails).
```

## Snapshot files (production runs)

Written next to the report, only with `--azure-sql-server`, and read only by the restore commands.
They never hold a token, a secret or a connection string.

- `<report>.firewall.json`: the firewall rules as they were before the run (name, start and end IP).
- `<report>.admin.json` (R16): the server and the previous Entra administrator.

```json
{
  "server": "/subscriptions/<sub>/resourceGroups/<rg>/providers/Microsoft.Sql/servers/<server>",
  "savedAt": "2026-11-10T09:00:00Z",
  "previousAdministrator": "none"
}
```

When an administrator was set, `previousAdministrator` is an object instead:
`{ "login": "<Anmeldename>", "objectId": "<Objekt-ID>", "principalType": "User" }`.

## Test data clearing (R17)

Only with `--clear-test-data`; the steps run in this order inside the write transaction, before the
first write:

| Step | Tables | Note |
|---|---|---|
| 1 | `StockMovementLineCounts`, `StockMovementLines`, `StockMovementLocations` | movement details first |
| 2 | `StockEntries`, `HistoryEntries` | ledger and history |
| 3 | `StockMovements` | |
| 4 | `ArticleEans`, `Articles` | |
| 5 | `Categories` | children before parents |
| 6 | `Vendors` | |
| 7 | `StockLocations` | |
| 8 | `MovementReasons` where `FixedKind IS NULL` | the four fixed reasons stay |
| 9 | `ProceedsAccounts`, `TaxRates` | |

Any other app data table of the kilian model is added at the place its foreign keys require; a
unit test checks that the list covers every table except `__EFMigrationsHistory`. Before the first
write every cleared table must hold only the kept rows, otherwise the run ends with exit code 3 and a
rollback.
