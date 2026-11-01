# Data Model: Stockkeeping

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Research**: [research.md](./research.md)

Names in code, API and database are English (FR-039); German UI labels are in
[contracts/ui-routes.md](./contracts/ui-routes.md). Existing tables are described in
[003's](../003-tax-accounts-categories/data-model.md) and [004's](../004-article-management/data-model.md)
data models; only additions and changes are listed here. All ids are `uniqueidentifier` created with
`Guid.CreateVersion7()` by the server, except line ids, which the client creates (research R3, R4). Every
FK is `ON DELETE NO ACTION` unless stated.

## StockLocation (`StockLocations`)

| Field | Type | Rules |
|---|---|---|
| `Id` | PK | never changes |
| `Name` | `nvarchar(100)`, collation `Latin1_General_100_CI_AS`, unique index | Trimmed; 1–100 characters; no control characters; unique ignoring capitalisation, active and deactivated alike (FR-004) |
| `IsActive` | `bit` | `true` on create; deactivation refused while any article's stock at the location is not 0 (`hasStock`, FR-005) |
| `RowVersion` | `rowversion` | ETag |

Delete refused while any movement, delivery location, line or ledger row refers to it (`inUse` with the
number of movements, FR-006).

## MovementReason (`MovementReasons`)

| Field | Type | Rules |
|---|---|---|
| `Id` | PK | fixed Guids for the four seeded reasons |
| `Name` | as `StockLocations.Name` | same rules (FR-007) |
| `IsActive` | `bit` | `true` on create |
| `FixedKind` | `tinyint NULL`, unique filtered index `WHERE FixedKind IS NOT NULL` | `1` purchase ("Einkauf"), `2` sale ("Verkauf"), `3` transfer ("Umlagerung"), `4` reversal ("Storno"); `NULL` for Admin-created reasons. Rows with a value cannot be renamed, deactivated or deleted (`fixedReason`, FR-008) |
| `RowVersion` | `rowversion` | ETag |

Seed (migration): the four fixed reasons, active, each with one `Created` history entry by "System".

## StockMovement (`StockMovements`)

| Field | Type | Rules |
|---|---|---|
| `Id` | PK | |
| `Number` | `int IDENTITY(1,1)`, unique | Shown as "Nr. 1042"; never changes, never reused (FR-017) |
| `Type` | `tinyint` | `1` delivery, `2` transfer, `3` correction; set on create, never changed |
| `Status` | `tinyint` | `1` draft, `2` finalized (state machine below) |
| `ReasonId` | FK → `MovementReasons`, `NULL` | Delivery: purchase; transfer: transfer; revert: reversal (all set by the server); other correction: an active Admin-created reason, `NULL` until chosen; required to finalize (FR-009) |
| `VendorId` | FK → `Vendors`, `NULL` | Delivery only; active when chosen or changed; may be deactivated later (spec edge case); required to finalize |
| `SourceLocationId` | FK → `StockLocations`, `NULL` | Transfer only; active; ≠ destination |
| `DestinationLocationId` | FK → `StockLocations`, `NULL` | Transfer only; active |
| `RevertsMovementId` | FK → `StockMovements`, `NULL`, unique filtered index `WHERE … IS NOT NULL` | Set on a revert draft; the original must be finalized; one revert per movement (FR-037) |
| `CreatedAt`, `CreatedById`, `CreatedByName` | `datetimeoffset`, `nvarchar(64)`, `nvarchar(256)` | Set on create (research R8) |
| `LastChangedAt`, `LastChangedById`, `LastChangedByName` | same | Set on every successful create, save, finalize |
| `FinalizedAt`, `FinalizedByName` | `datetimeoffset NULL`, `nvarchar(256) NULL` | Set on finalize; the movement's date in the list |
| `RowVersion` | `rowversion` | ETag; changes on every save (also when only lines change) |

Indexes: unique `(Number)`; `(Status, FinalizedAt DESC, Number DESC)`; `(Status, LastChangedAt DESC)`;
`(VendorId)`, `(ReasonId)`, `(SourceLocationId)`, `(DestinationLocationId)`.
CHECK: `Type = 1` ⇒ no source/destination; `Type = 2` ⇒ no vendor; `Type = 3` ⇒ no vendor, source,
destination; `Status = 2` ⇒ `FinalizedAt IS NOT NULL`.

### State transitions

```text
            create (POST)                     finalize (POST …/finalize, If-Match)
  (none) ───────────────▶ draft ─────────────────────────────────────▶ finalized
                            │  ▲                                           │
                save (PUT)  └──┘                                           │ revert (POST …/revert)
                            │                                              ▼
      discard (DELETE) ◀────┘                                 new correction draft (RevertsMovementId)
      row and lines deleted; history kept
```

- Only drafts can be saved, discarded or finalized (`notDraft` otherwise); only finalized movements can be
  reverted (`notFinalized`).
- A finalized movement is never changed again, except that its `revertedBy` (read side) points to the
  revert.

## StockMovementLocation (`StockMovementLocations`)

The destination locations of a delivery (FR-031).

| Field | Type | Rules |
|---|---|---|
| `MovementId` | FK → `StockMovements`, `ON DELETE CASCADE`; PK part | delivery only |
| `LocationId` | FK → `StockLocations`; PK part | active when added; 1–10 per delivery |
| `Position` | `tinyint` | order of the columns in the editor |

Removing a location deletes the line counts for it in the same save (the client confirms first).

## StockMovementLine (`StockMovementLines`)

| Field | Type | Rules |
|---|---|---|
| `Id` | PK, created by the client | stable across saves; a reused id of another movement → `invalidLine` |
| `MovementId` | FK → `StockMovements`, `ON DELETE CASCADE` | |
| `Position` | `smallint` | 0-based order in the editor; at most 500 lines |
| `ArticleId` | FK → `Articles`, **`NULL`, `ON DELETE SET NULL`** | Required on save; becomes `NULL` when an Admin deletes an article that only appears in drafts; finalizing then fails with `articleDeleted` |
| `ArticleName` | `nvarchar(200)` | Snapshot at the last save, shown for deleted articles |
| `LocationId` | FK → `StockLocations`, `NULL` | Correction only: the location corrected (active) |
| `Quantity` | `decimal(8,3) NULL` | Transfer: count `> 0`, `NULL` while empty. Correction: signed change `≠ 0` to finalize |
| `EnteredAs` | `tinyint NULL` | Correction only: `1` change, `2` new count (FR-033) |
| `BaseStock` | `decimal(9,3) NULL` | Correction only: the stock at `LocationId` the line was entered against; compared on finalize (`stockChanged`) |

Unique `(MovementId, ArticleId, LocationId)` without filter (a `NULL` location counts as a value), so an
article appears once per delivery or transfer, and once per location in a correction (FR-025).
For a correction entered as new count, `newCount = BaseStock + Quantity` and must be `≥ 0`.

## StockMovementLineCount (`StockMovementLineCounts`)

A delivery line's count per destination location.

| Field | Type | Rules |
|---|---|---|
| `LineId` | FK → `StockMovementLines`, `ON DELETE CASCADE`; PK part | |
| `LocationId` | FK → `StockLocations`; PK part | must be one of the delivery's locations |
| `Quantity` | `decimal(8,3)` | `≥ 0`; an empty field is no row; the line's sum must be `> 0` to finalize |

## StockEntry (`StockEntries`) — ledger

Written once per affected (article, location) when a movement is finalized; never changed or deleted.

| Field | Type | Rules |
|---|---|---|
| `Id` | `bigint IDENTITY`, PK | |
| `MovementId` | FK → `StockMovements` | |
| `ArticleId` | FK → `Articles` (`NO ACTION`: an article with entries cannot be deleted, FR-034) | |
| `LocationId` | FK → `StockLocations` | |
| `Delta` | `decimal(8,3)`, CHECK `<> 0` | Delivery `+count`; transfer `−q` at source and `+q` at destination; correction the signed change |

Indexes: `(MovementId)`; `(ArticleId, LocationId) INCLUDE (Delta)`; `(LocationId, ArticleId) INCLUDE (Delta)` (the stock sums).

### Stock (derived)

Stock is never stored separately (research R5): the stock of an article at a location is
`SUM(StockEntries.Delta)` for the pair, the **total stock** the sum over all its locations (FR-012,
FR-013). "Mit Bestand" ⇔ total `> 0` (no location is ever negative, FR-016). Only the finalize
transaction inserts entries, under a lock on the affected articles (research R6).

## History (`HistoryEntries`, shared)

New `HistoryEntityType`: `StockLocation = 5`, `MovementReason = 6`, `StockMovement = 7`. New
`HistoryEvent.Finalized = 5`. For movements, `Deleted` means discarded ("Verworfen").

| Kind | Fields (`changes[].field`) |
|---|---|
| Location, reason | `name` (string), `isActive` (boolean) |
| Movement header | `vendor` `{id, name}`, `locations` (array of `{id, name}`), `sourceLocation`, `destinationLocation` `{id, name}`, `reason` `{id, name}`, `reverts` `{id, number}` (on `Created` only) |
| Movement line | `line`: old/new `{article {id, name}, location? {id, name}, quantity?, counts? [{location {id, name}, quantity}], enteredAs?}`; `old: null` = added, `new: null` = removed |
| Finalized | `lineCount` (number), `totalQuantity` (number) |

Coalescing (research R8): a save by the person who made the movement's last change, less than 60 s after
it, whose newest entry is their `Changed` entry, merges into that entry instead of adding one.

## API representations (summary)

See [contracts/openapi.yaml](./contracts/openapi.yaml). Key shapes:

- `StockLocation` / `MovementReason`: `{id, name, isActive, etag}`; reasons add `fixedKind`
  (`purchase|sale|transfer|reversal|null`); details add `created`, `lastChanged`.
- `StockMovement`: `{id, number, type, status, reason, vendor, locations[], sourceLocation,
  destinationLocation, lines[], reverts, revertedBy, created, lastChanged, finalized, etag}`; each line
  `{id, article {id, articleNumber, name, isActive} | null, articleName, location, quantity, counts[],
  enteredAs, baseStock, available}` where `available` is the current stock at the relevant location
  (transfer source, correction location) for display.
- `StockMovementDocument` (save body): header ids plus `lines[]` with `{id, articleId, locationId?,
  quantity?, counts?[{locationId, quantity}], enteredAs?, baseStock?}`.
- `Article` (list item) gains `stockTotal` and, with `stockLocationId`, `stockAtLocation`;
  `ArticleDetails` gains `stock {total, locations[{location {id, name, isActive}, quantity}]}`.

## Validation codes

Field errors (`ValidationProblemDetails.errors`, 400) and refusals (409, `code`). The German texts are in
[contracts/ui-routes.md](./contracts/ui-routes.md#messages).

| Where | Codes |
|---|---|
| Location / reason `name` | `required`, `tooLong`, `invalidCharacters`; 409 field error `duplicate` (as vendors) |
| Location status / delete | 409 `hasStock {count}` (articles with stock), `inUse {count}` (movements) |
| Reason change / status / delete | 409 `fixedReason`, `inUse {count}` |
| Movement header | `vendorId`, `locationIds`, `sourceLocationId`, `destinationLocationId`, `reasonId`: `notFound`, `inactive`, `notAllowed` (fixed reason for a correction, or a change of a system-set reason); `locationIds`: `tooMany`, `duplicate`; `destinationLocationId`: `sameAsSource` |
| Movement lines | `lines`: `tooMany`; `lines[i].id`: `invalidLine`; `lines[i].articleId`: `required`, `notFound`, `duplicate`; `lines[i].quantity`, `lines[i].counts[j].quantity`: `invalidNumber`, `outOfRange`, `tooManyDecimals`, `notPositive` (delivery, transfer); `lines[i].counts[j].locationId`: `required`, `duplicate`, `notInMovement`; `lines[i].locationId`: `required`, `inactive`; `lines[i].enteredAs`: `required` |
| Finalize | 409 `notDraft`, `noLines`, `incomplete {fields}` (`fields`: `vendor`, `locations` for a delivery; `source`, `destination` for a transfer; `reason`, `lineLocations` for a correction, where a line has no location), `zeroQuantity {lineIds}`, `articleDeleted {lineIds}`, `locationInactive {locationIds}`, `stockChanged {lines[{lineId, baseStock, currentStock}]}`, `insufficientStock {lines[{lineId, articleId, locationId, available}]}` |
| Revert | 409 `notFinalized`, `alreadyReverted {movement {id, number, status}}` |
| Article delete (004) | 409 `hasStockMovements {count}` (finalized movements) |
| Vendor delete (002) | 409 `hasStockMovements {count}` (deliveries, any status) |
| Lookup query | `input`: `required`, `tooLong` |
| Article list (004) | `stock`: `invalidValue`; `stockLocationId`: `invalidValue` |
| Movement list | `status`, `type`: `invalidValue`; ids: `invalidValue`; `page`: `outOfRange` |
