# Data Model: Stockkeeping

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Research**: [research.md](./research.md)

Names in code, API and database are English (FR-039); German UI labels are in
[contracts/ui-routes.md](./contracts/ui-routes.md). Existing tables are described in
[003's](../003-tax-accounts-categories/data-model.md) and [004's](../004-article-management/data-model.md)
data models; only additions and changes are listed here. All ids are `uniqueidentifier` created with
`Guid.CreateVersion7()` by the server, except line ids, which the client creates (research R3, R4). Every
FK is `ON DELETE NO ACTION` unless stated.

**Amended 2026-11-01** (change plan C2–C4, C10): `Articles` gains `ManufacturerNumber` and keeps `ArticleNumber` as an
unused shadow column; `StockMovements.Number` is dropped; `MovementRef` is `{id, type, status, createdAt}`; an article with
stock cannot be deactivated. Section "Article (004) changes" below.

**Amended 2026-11-07** (feature 006, section "Amended by 006" below): `StockMovements.EffectiveAt` and `StockEntries.EffectiveAt`
(effective time, back-filled from `FinalizedAt`); `MovementReasons.FixedKind` `5` "Inventur"; `StockMovements.InventoryRunId`;
negative stock possible after inventory bookings; movement lists ordered by the effective time.

## Amended by 006 (2026-11-07)

| Object | Change |
|---|---|
| `MovementReason.FixedKind` | New value `5` `inventory` ("Inventur"): active, seeded by the migration with one `Created` history entry by "System", `CorrectionDirection` `0`. Like the other fixed reasons it cannot be renamed, deactivated, deleted or have its direction changed (`fixedReason`) and is not selectable for corrections (`notAllowed`); only inventory bookings set it. |
| `StockMovement.EffectiveAt` | New `datetimeoffset NULL`. Set on finalize: `FinalizedAt` for every movement, except an inventory booking, which takes the run's Stichzeitpunkt (`inventoryDate` 23:59:59.9999999 in the shop time zone); `NULL` for drafts. |
| `StockMovement.InventoryRunId` | New `uniqueidentifier NULL`, unique where not `NULL`: the run a booking came from. Its revert (`RevertsMovementId`) carries no run. |
| `StockEntry.EffectiveAt` | New `datetimeoffset NOT NULL` with a default: the movement's `EffectiveAt` at finalize, never changed. Stock at a moment = `SUM(Delta)` of the rows with `EffectiveAt` before it. Existing rows are back-filled with their movement's `FinalizedAt`. |
| Ordering | The finalized section of "Lagerbewegungen" and `GET /api/articles/{id}/stock-movements` order by `EffectiveAt DESC, Id DESC` (index `(Status, EffectiveAt DESC, Id DESC)` replaces the `FinalizedAt` order); drafts stay by `CreatedAt DESC, Id DESC`. |
| Negative stock (replaces "no location is ever negative", FR-016) | Transfers and manual corrections (including reverts) are still refused when a count would go below 0. An inventory booking may leave a location below 0; its preview lists these articles (`negativeStock`). Total stock below 0 is the article list filter `stock=negative` ("Negativer Bestand"). |
| Revert of an inventory booking | Its save body accepts up to the line count of the original (can exceed 500 lines) and up to 4 MB; other drafts keep 500 lines. |
| `MovementRef` / `StockMovement` (API) | `effectiveAt` (`null` for drafts); `StockMovement` also `inventoryRun` (`null` unless it is a booking). |
| `Articles` / `InventoryEntries` | `InventoryEntries.ArticleId` references `Articles` with `NO ACTION`: an article with count entries cannot be deleted (`hasInventoryEntries`, see 006). |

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
| `CorrectionDirection` | `tinyint NOT NULL DEFAULT 0` | `0` both (default, existing rows and the fixed reasons), `1` increase only, `2` decrease only; API: `both|increase|decrease`. Checked per correction line on finalize (`directionNotAllowed`); not changeable on fixed reasons (`fixedReason`) |
| `RowVersion` | `rowversion` | ETag |

Seed (migration): the four fixed reasons, active, each with one `Created` history entry by "System".

## StockMovement (`StockMovements`)

| Field | Type | Rules |
|---|---|---|
| `Id` | PK | Orders ties of the lists (descending) |
| `Type` | `tinyint` | `1` delivery, `2` transfer, `3` correction; set on create, never changed |
| `Status` | `tinyint` | `1` draft, `2` finalized (state machine below) |
| `ReasonId` | FK → `MovementReasons`, `NULL` | Delivery: purchase; transfer: transfer; revert: reversal (all set by the server); other correction: an active Admin-created reason, `NULL` until chosen; required to finalize (FR-009) |
| `VendorId` | FK → `Vendors`, `NULL` | Delivery only; active when chosen or changed; may be deactivated later (spec edge case); required to finalize |
| `SourceLocationId` | FK → `StockLocations`, `NULL` | Transfer only; active; ≠ destination |
| `DestinationLocationId` | FK → `StockLocations`, `NULL` | Transfer only; active |
| `RevertsMovementId` | FK → `StockMovements`, `NULL`, unique filtered index `WHERE … IS NOT NULL` | Set on a revert draft; the original must be finalized; one revert per movement (FR-037) |
| `CreatedAt`, `CreatedById`, `CreatedByName` | `datetimeoffset`, `nvarchar(64)`, `nvarchar(256)` | Set on create (research R8); `CreatedAt` names the movement in the interface ("Lieferung vom 01.11.2026, 14:32", FR-017) |
| `LastChangedAt`, `LastChangedById`, `LastChangedByName` | same | Set on every successful create, save, finalize |
| `FinalizedAt`, `FinalizedByName` | `datetimeoffset NULL`, `nvarchar(256) NULL` | Set on finalize; the movement's date in the list |
| `RowVersion` | `rowversion` | ETag; changes on every save (also when only lines change) |

Indexes: `(Status, FinalizedAt DESC, Id DESC)`; `(Status, CreatedAt DESC, Id DESC)`; `(Status, LastChangedAt DESC)`;
`(VendorId)`, `(ReasonId)`, `(SourceLocationId)`, `(DestinationLocationId)`. The column `Number` and its indexes are
dropped by a migration of this release (the stock tables are not in production yet, so the previous image is unaffected);
drafts are listed by `CreatedAt DESC, Id DESC`, finalized movements by `FinalizedAt DESC, Id DESC`.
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
The movements of one article (`GET /api/articles/{id}/stock-movements`) read the rows of the article joined with their
finalized movement, ordered by the movement's `FinalizedAt DESC`, then `StockEntries.Id DESC`.

### Stock (derived)

Stock is never stored separately (research R5): the stock of an article at a location is
`SUM(StockEntries.Delta)` for the pair, the **total stock** the sum over all its locations (FR-012,
FR-013). "Mit Bestand" ⇔ total `> 0` (no location is ever negative, FR-016). Only the finalize
transaction inserts entries, under a lock on the affected articles (research R6).

## Article (004) changes (`Articles`)

| Field | Type | Rules |
|---|---|---|
| `ManufacturerNumber` | `nvarchar(50) NULL`, collation `Latin1_General_100_CI_AS` | Optional "Herstellerartikelnummer": any characters, trimmed, 1–50 characters; an empty value is stored as `NULL`. Unique per vendor ignoring capitalisation: filtered unique index `(VendorId, ManufacturerNumber) WHERE ManufacturerNumber IS NOT NULL`. A duplicate is refused with `manufacturerNumberAssigned` (the article that holds it); changing `VendorId` re-checks at the new vendor |
| `ArticleNumber` | `int IDENTITY(1,1)` (unchanged in the database) | **No longer part of the API or any screen.** The column and its indexes stay in this release (modelled in EF as a shadow identity property, never read or written by the code), so the previous image keeps working after a rollback (constitution, Deployment); dropping it is a follow-up once this release runs in production |

The migration is additive (new column and index), old images ignore the column. Lists and searches sort by `Name`, then
`Id`. Deactivating an article (`PUT /api/articles/{id}/active`, `isActive: false`) reads the article with `UPDLOCK`, sums
its `StockEntries` in the same transaction and refuses with `hasStock {stockTotal}` when the total is not 0 (research R15);
it takes the same article lock as finalizing (R6), so the two serialize.

## History (`HistoryEntries`, shared)

New `HistoryEntityType`: `StockLocation = 5`, `MovementReason = 6`, `StockMovement = 7`. New
`HistoryEvent.Finalized = 5`. For movements, `Deleted` means discarded ("Verworfen").

| Kind | Fields (`changes[].field`) |
|---|---|
| Location | `name` (string), `isActive` (boolean) |
| Reason | `name` (string), `isActive` (boolean), `correctionDirection` (string `both|increase|decrease`) |
| Movement header | `vendor` `{id, name}`, `locations` (array of `{id, name}`), `sourceLocation`, `destinationLocation` `{id, name}`, `reason` `{id, name}`, `reverts` `{id, type, createdAt}` (on `Created` only) |
| Article (004) | new field `manufacturerNumber` (string; `null` for none) |
| Movement line | `line`: old/new `{article {id, name}, location? {id, name}, quantity?, counts? [{location {id, name}, quantity}], enteredAs?}`; `old: null` = added, `new: null` = removed |
| Finalized | `lineCount` (number), `totalQuantity` (number) |

Coalescing (research R8): a save by the person who made the movement's last change, less than 60 s after
it, whose newest entry is their `Changed` entry, merges into that entry instead of adding one.

## API representations (summary)

See [contracts/openapi.yaml](./contracts/openapi.yaml). Key shapes:

- `StockLocation` / `MovementReason`: `{id, name, isActive, etag}`; reasons add `fixedKind`
  (`purchase|sale|transfer|reversal|null`) and `correctionDirection` (`both|increase|decrease`); details add `created`, `lastChanged`.
- `MovementRef`: `{id, type, status, createdAt}`; the interface names a movement from `type` and `createdAt`.
- `StockMovement`: `{id, type, status, reason, vendor, locations[], sourceLocation,
  destinationLocation, lines[], reverts, revertedBy, created, lastChanged, finalized, etag}` (`reverts` and
  `revertedBy` are `MovementRef`s); each line
  `{id, article {id, name, manufacturerNumber, isActive} | null, articleName, location, quantity, counts[],
  enteredAs, baseStock, available}` where `available` is the current stock at the relevant location
  (transfer source, correction location) for display.
- `StockMovementDocument` (save body): header ids plus `lines[]` with `{id, articleId, locationId?,
  quantity?, counts?[{locationId, quantity}], enteredAs?, baseStock?}`.
- `Article` (list item) loses `articleNumber`, gains `manufacturerNumber` (string or `null`), `stockTotal` and, with
  `stockLocationId`, `stockAtLocation`; `ArticleDetails` gains `stock {total, locations[{location {id, name, isActive}, quantity}]}`.
- `ArticleMovementPage` (`GET /api/articles/{id}/stock-movements?page=`): `{items[{movement MovementRef, finalizedAt,
  reason ReasonRef, location LocationRef, change}], page, pageSize: 50, pageCount, matchCount}`; one item per ledger
  row (movement and location), `change` the signed `Delta`.
- Lookup (`GET /api/articles/lookup`): `mode` `auto` (default) or `text`; articles are `{id, name, manufacturerNumber,
  vendor, categoryDisplayName, isActive, eans, stockTotal, stockAtLocation}`.

## Validation codes

Field errors (`ValidationProblemDetails.errors`, 400) and refusals (409, `code`). The German texts are in
[contracts/ui-routes.md](./contracts/ui-routes.md#messages).

| Where | Codes |
|---|---|
| Location / reason `name` | `required`, `tooLong`, `invalidCharacters`; 409 field error `duplicate` (as vendors) |
| Location status / delete | 409 `hasStock {count}` (articles with stock), `inUse {count}` (movements) |
| Reason `correctionDirection` | `invalid` (unknown value); a missing value means `both` on create and unchanged on update |
| Reason change / status / delete | 409 `fixedReason`, `inUse {count}` |
| Movement header | `vendorId`, `locationIds`, `sourceLocationId`, `destinationLocationId`, `reasonId`: `notFound`, `inactive`, `notAllowed` (fixed reason for a correction, or a change of a system-set reason); `locationIds`: `tooMany`, `duplicate`; `destinationLocationId`: `sameAsSource` |
| Movement lines | `lines`: `tooMany`; `lines[i].id`: `invalidLine`; `lines[i].articleId`: `required`, `notFound`, `duplicate`; `lines[i].quantity`, `lines[i].counts[j].quantity`: `invalidNumber`, `outOfRange`, `tooManyDecimals`, `notPositive` (delivery, transfer); `lines[i].counts[j].locationId`: `required`, `duplicate`, `notInMovement`; `lines[i].locationId`: `required`, `inactive`; `lines[i].enteredAs`: `required` |
| Save (`PUT`) | 409 `articleInactive {lineIds}` (lines that are new in this save, not in the stored draft, whose article is deactivated, C13; checked after `vendorMismatch`), 409 `vendorMismatch {lineIds}` (delivery: lines whose article belongs to another vendor than the movement's; checked after the field errors), 409 `headerLocked {fields}` (the stored draft has lines and the document still has lines, and a transfer's `sourceLocationId` / `destinationLocationId`, or a correction's `reasonId` (not on reverts) or `locationId` (a line at a location the draft's lines do not use) changed; checked before the field errors). The correction's location is stored on its lines only; the editor shows the lines' location as the header's |
| Finalize | 409 `notDraft`, `noLines`, `incomplete {fields}` (`fields`: `vendor`, `locations` for a delivery; `source`, `destination` for a transfer; `reason`, `lineLocations` for a correction, where a line has no location), `zeroQuantity {lineIds}`, `articleDeleted {lineIds}`, `articleInactive {lineIds}` (any line with a deactivated article, also in revert drafts; checked with the articles locked, C13), `vendorMismatch {lineIds}` (delivery: an article moved to another vendor since it was added; checked with the articles locked), `directionNotAllowed {lineIds, direction}` (corrections: lines against the reason's allowed direction, checked against the reason as stored at that moment; not for reverts), `locationInactive {locationIds}`, `stockChanged {lines[{lineId, baseStock, currentStock}]}`, `insufficientStock {lines[{lineId, articleId, locationId, available}]}` |
| Revert | 409 `notFinalized`, `alreadyReverted {movement {id, type, status, createdAt}}` |
| Article manufacturer number (004) | `manufacturerNumber`: `tooLong` (above 50 after trimming); 409 `manufacturerNumberAssigned {manufacturerNumber, article {id, name}}` when another article of the vendor holds it (like `eanAssigned`) |
| Article deactivate (004) | 409 `hasStock {stockTotal}` (total stock of the article is not 0) |
| Article delete (004) | 409 `hasStockMovements {count}` (finalized movements) |
| Vendor delete (002) | 409 `hasStockMovements {count}` (deliveries, any status) |
| Lookup query | `input`: `required`, `tooLong`; `mode`: `invalidValue` |
| Article movements | `page`: `outOfRange` (below 1); a page beyond the last returns no items |
| Article list (004) | `stock`: `invalidValue`; `stockLocationId`: `invalidValue`; `manufacturerNumber`: `tooLong` |
| Movement list | `status` (still accepted, not sent by the page), `type`: `invalidValue`; ids: `invalidValue`; `page`: `outOfRange` |
