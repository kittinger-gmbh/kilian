# Data Model: Inventory Count (Inventur)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Research**: [research.md](./research.md)

Names in code, API and database are English (FR-026); German UI labels are in
[contracts/ui-routes.md](./contracts/ui-routes.md). Existing tables are described in
[004's](../004-article-management/data-model.md) and [005's](../005-stockkeeping/data-model.md) data models; only
additions and changes are listed here. Ids are `uniqueidentifier`; run ids are created by the server with
`Guid.CreateVersion7()`, entry ids by the client (research R5). Every FK is `ON DELETE NO ACTION` unless stated.

## InventoryRun (`InventoryRuns`)

| Field | Type | Rules |
|---|---|---|
| `Id` | PK | never changes |
| `LocationId` | FK → `StockLocations` | Active when chosen (`inactive`); not changeable once the run has an entry (`locked`) |
| `InventoryDate` | `date` | The Stichtag; after the date of every booked run of the location (`dateNotAfterBooked`, research R4); not changeable once the run has an entry (`locked`) |
| `CutoffAt` | `datetimeoffset` | Derived on create and date change: start of `InventoryDate + 1 day` in `Shop:TimeZone`, as UTC (research R2). Stichzeitpunkt = `CutoffAt − 1 tick` |
| `Status` | `tinyint` | `1` open, `2` closed, `3` booked (state machine below) |
| `MovementId` | FK → `StockMovements`, `NULL` | The booking's correction; set on booking |
| `CreatedAt`, `CreatedById`, `CreatedByName` | `datetimeoffset`, `nvarchar(64)`, `nvarchar(256)` | Set on create |
| `LastChangedAt`, `LastChangedById`, `LastChangedByName` | same | Set on create, change, close, reopen, book (not on entry changes) |
| `BookedAt`, `BookedByName` | `datetimeoffset NULL`, `nvarchar(256) NULL` | Set on booking |
| `RowVersion` | `rowversion` | ETag |

Indexes: unique filtered `(LocationId) WHERE Status <> 3` (one unbooked run per location, FR-004);
`(Status, InventoryDate DESC)`; `(LocationId, Status, InventoryDate DESC)`.
CHECK: `Status = 3 ⇔ MovementId IS NOT NULL AND BookedAt IS NOT NULL`.
Delete allowed only while `Status <> 3` and no entries exist (`hasEntries`, `booked`).

### State transitions

```text
            create (Admin)          close (Admin, If-Match, now ≥ CutoffAt)
  (none) ─────────────────▶ open ───────────────────────────────────────▶ closed
                             ▲  │                                          │  │
                             │  └─ entries added/changed/deleted           │  │ book (Admin, If-Match,
                             │                                             │  │ expected numbers)
                             └──────── reopen (Admin, If-Match) ───────────┘  ▼
                                       + revaluation of entries            booked (final)
```

- Entries can only be added, changed or deleted while `open` (`notOpen`).
- `close` before `CutoffAt` → `tooEarly {closableFrom}` (the date after the Stichtag).
- `reopen` and `book` need `closed` (`notClosed`); nothing leaves `booked` (`booked`).

## InventoryEntry (`InventoryEntries`)

| Field | Type | Rules |
|---|---|---|
| `Id` | PK, created by the client | A repeated create with the same id in the same run returns the stored entry; in another run → `invalidEntryId` |
| `RunId` | FK → `InventoryRuns`, `ON DELETE CASCADE` | Run must be open |
| `ArticleId` | FK → `Articles` (`NO ACTION`: an article with entries cannot be deleted, spec edge case) | Any article, active or deactivated |
| `Quantity` | `decimal(8,3)` | `> 0`, ≤ 99999.999, at most three decimals (FR-011); auto mode always `1` |
| `Valuation` | `decimal(7,2)` | 0.00–99999.99, two decimals |
| `IsValuationAdjusted` | `bit` | `true` when saved with a valuation other than the article's default and without "Bewertung merken"; cleared when edited back to the default (research R6) |
| `CreatedAt`, `CreatedById`, `CreatedByName` | as runs | Orders the entries table (`CreatedAt DESC, Id DESC`) |
| `LastChangedAt`, `LastChangedById`, `LastChangedByName` | as runs | |
| `RowVersion` | `rowversion` | ETag for change and delete |

Indexes: `(RunId, CreatedAt DESC, Id DESC)`; `(RunId, ArticleId) INCLUDE (Quantity, Valuation)` (counted sums);
`(ArticleId, IsValuationAdjusted) INCLUDE (RunId)` (revaluation).
CHECKs: `Quantity > 0`, `Valuation >= 0`.

Entries have no history of their own; the stamps show who counted and who changed them.

## InventoryBookingLine (`InventoryBookingLines`)

The frozen evaluation of a booked run (research R9), one row per evaluated article, also those without
difference.

| Field | Type | Rules |
|---|---|---|
| `RunId` | FK → `InventoryRuns`, PK part | |
| `ArticleId` | `uniqueidentifier`, PK part, **no FK** | The article may be deleted later; the snapshot stays |
| `ArticleName`, `ManufacturerNumber`, `VendorName` | `nvarchar(200)`, `nvarchar(50) NULL`, `nvarchar(100)` | Snapshots at booking |
| `VendorId` | `uniqueidentifier NULL`, **no FK** | Snapshot of the vendor's id, so the vendor filter and options of the booked evaluation work; `NULL` only for rows written before the column existed |
| `CalculationFactor` | `decimal(3,2)` | Snapshot of the vendor's factor |
| `UnitValue` | `decimal(7,2)` | The "Wert" used: valuation if set, else buying price |
| `ValueBasis` | `tinyint` | `1` valuation ("Bewertung"), `2` buying price ("EK netto") |
| `StockBefore` | `decimal(9,3)` | "Bestand alt": stock at the Stichzeitpunkt before booking |
| `Counted` | `decimal(9,3)` | "Gezählt" and "Bestand neu" |
| `CountedValue` | `decimal(12,2)` | Σ quantity × valuation of the article's entries |
| `Change` | `decimal(9,3)` | `Counted − StockBefore`; a ledger row exists exactly when it is not 0 |
| `Eans` | `varchar(279)`, default `''` | Snapshot of the article's EANs (at most 20 of 13 digits) main EAN first, then in the order added, joined by `,`; empty for rows written before the column existed |

## InventoryBookingLineValuation (`InventoryBookingLineValuations`)

The frozen valuation groups of a booking line: one row per distinct `(IsAdjusted, UnitValue)` of the article's entries at booking, keyed by its position in the documented order.
An article without entries has none. The evaluation of a booked run serves these (and `Eans`) instead of the current data.

| Field | Type | Rules |
|---|---|---|
| `RunId`, `ArticleId` | FK → `InventoryBookingLines` (cascade), PK parts | |
| `Position` | `int`, PK part | Index of the group in the documented order (0 = first) |
| `IsAdjusted` | `bit` | Entries took an adjusted valuation |
| `UnitValue` | `decimal(7,2)` | The valuation of these entries |
| `Counted` | `decimal(9,3)` | Σ quantity of the group; the groups of a line sum to `InventoryBookingLine.Counted` |
| `CountedValue` | `decimal(12,2)` | Σ quantity × valuation of the group |

Migration `AddBookingLineValuations` back-fills one group (`Position = 0`, `IsAdjusted = 0`, the line's `UnitValue`, `Counted`, `CountedValue`) for every existing line with `Counted > 0`; their `Eans` stay empty.

The evaluation row's `valuations` (also of open runs) are ordered: not adjusted first, then adjusted, each by `unitValue` descending.

## Article (004) changes (`Articles`)

| Field | Type | Rules |
|---|---|---|
| `Valuation` | `decimal(7,2) NULL` | Optional "Bewertung", 0.00–99999.99, two decimals; `NULL` = none. Shown in the "Preise" group, editable in the article form, recorded in the article history as `valuation`. Default valuation of new entries: `Valuation ?? BuyingPrice` |

When the default changes (`Valuation` changed, or `BuyingPrice` changed while `Valuation IS NULL`) — by
`updateArticle` or by "Bewertung merken" — all entries of the article with `IsValuationAdjusted = 0` in runs with
`Status = 1` take the new default in the same transaction (FR-017).

## Stock (005) changes

| Table | Field | Type | Rules |
|---|---|---|---|
| `StockEntries` | `EffectiveAt` | `datetimeoffset NOT NULL DEFAULT SYSUTCDATETIME()` | Back-filled from the movement's `FinalizedAt`; written explicitly by the finalizer (`= FinalizedAt`) and the booking (`= CutoffAt − 1 tick`). Index `(LocationId, ArticleId) INCLUDE (Delta)` replaced by `(LocationId, ArticleId, EffectiveAt) INCLUDE (Delta)` |
| `StockMovements` | `EffectiveAt` | `datetimeoffset NULL` | `NULL` for drafts; set on finalize (`= FinalizedAt`) and booking (`= CutoffAt − 1 tick`); back-filled. Replaces `FinalizedAt` in the index `(Status, EffectiveAt DESC, Id DESC)`, the order and date of "Abgeschlossen" and of the article's "Lagerbewegungen" |
| `StockMovements` | `InventoryRunId` | FK → `InventoryRuns`, `NULL`, unique filtered `WHERE … IS NOT NULL` | Set on the booking's correction; at most one per run (SC-006) |
| `MovementReasons` | `FixedKind` | (existing) | New value `5` inventory ("Inventur"), seeded active with a `Created` history entry by "System"; not selectable for manual corrections (`notAllowed`), not renamable, deactivatable or deletable (`fixedReason`) |

Stock at a location at a moment `t`: `SUM(Delta) WHERE LocationId = @l AND EffectiveAt < t` (research R3). Current
stock and all 005 sums are unchanged (all rows). Because only inventory bookings are back-dated, stock may now
be negative at a location after a confirmed booking (clarification Q3); 005's filters keep their definition
("Mit Bestand" total > 0, "Ohne Bestand" total = 0), the article list adds "Negativer Bestand" (total < 0,
`stock=negative`, FR-028), and an article with total ≠ 0 still cannot be deactivated.

Revert drafts (005 R7) of a booking keep its line count: the 500-line limit is `max(500, original line count)`
for revert drafts, and the save body limit for them is 4 MB.

## History (`HistoryEntries`, shared)

New `HistoryEntityType.InventoryRun = 8`. New `HistoryEvent` values `Closed = 6`, `Reopened = 7`, `Booked = 8`.

| Kind | Fields (`changes[].field`) |
|---|---|
| Run `Created` / `Changed` | `location` `{id, name}`, `inventoryDate` (string `yyyy-MM-dd`) |
| Run `Reopened` | `revaluedEntries` (number) |
| Run `Booked` | `movement` (`MovementRef`), `articleCount` (number of corrected articles), `valueChange` (number) |
| Run `Deleted`, `Closed` | none |
| Article (004) | new field `valuation` (number or `null`) |

## Derived values

- **Run list** per run: `articleCount` = distinct `ArticleId` of its entries; `inventoryValue` = Σ `Quantity ×
  Valuation` of its entries (booked runs: the same, from the stored entries, which no longer change).
- **Evaluation row** (open/closed runs, research R7): `stock` = stock at `min(now, CutoffAt)`; `counted` = Σ entry
  quantities; `difference = counted − stock`; `unitValue` / `valueBasis` from the article now; `countedValue` = Σ
  entry quantity × valuation. Rows: articles with `stock ≠ 0` or with entries. Booked runs read
  `InventoryBookingLines`.
- **Value summary**: `countedValue` = Σ row `countedValue`; `stockValue` = Σ `stock × unitValue`;
  `differenceValue` = Σ `difference × unitValue`; for the filtered rows and for all rows.
- **Booking preview**: `articleCount` = rows with `difference ≠ 0`; `valueChange` = Σ `difference × unitValue`;
  `negativeStock` = articles whose lowest stock after `CutoffAt` would be below 0 (research R8).

## API representations (summary)

See [contracts/openapi.yaml](./contracts/openapi.yaml). Key shapes:

- `InventoryRunRef`: `{id, location LocationRef, inventoryDate}`; the interface names it "Inventur {Lagerort} zum
  {dd.MM.yyyy}".
- `InventoryRun` (list item): `{id, location, inventoryDate, status (open|closed|booked), articleCount,
  inventoryValue, etag}`; `InventoryRunDetails` adds `stichzeitpunkt` (`CutoffAt − 1 tick` as date-time),
  `cutoffPassed`, `closableFrom` (date), `hasEntries`, `movement` (`MovementRef` or `null`), `created`,
  `lastChanged`, `booked` (stamp or `null`).
- `InventoryArticle` (lookup): `{id, name, manufacturerNumber, vendor {id, name, calculationFactor},
  categoryDisplayName, buyingPrice, sellingPrice, valuation, defaultValuation, valueBasis, isActive, etag}`.
- `InventoryEntry`: `{id, article {id, name, isActive}, vendor VendorRef, buyingPrice, valuation,
  isValuationAdjusted, quantity, created, lastChanged, etag}`; `InventoryEntrySaved` adds `revaluedCount`.
- `InventoryEntryPage`: `{items, page, pageSize: 25, pageCount, matchCount}`.
- `InventoryEvaluation`: `{rows[], page, pageSize: 50, pageCount, matchCount, totalCount, stockAt, frozen,
  summary {shown, all} each {articleCount, countedValue, stockValue, differenceValue}, options {vendors[],
  calculationFactors[]}}`; row `{article {id, name, manufacturerNumber, isActive}, vendor {id, name},
  calculationFactor, unitValue, valueBasis, stock, counted, difference, countedValue}` (booked: `stock` is
  "Bestand alt", `counted` "Bestand neu", `difference` the applied correction).
- `RevaluationPreview`: `{items[{article {id, name}, oldValuation, newValuation, entryCount}]}`.
- `BookingPreview`: `{articleCount, valueChange, negativeStock[{article {id, name}, lowestStock}]}`.
- `MovementRef` (005) gains `effectiveAt` (date-time or `null`) and `inventoryRun` (`InventoryRunRef` or `null`).

## Validation codes

Field errors (`ValidationProblemDetails.errors`, 400) and refusals (409, `code`). German texts are in
[contracts/ui-routes.md](./contracts/ui-routes.md#messages).

| Where | Codes |
|---|---|
| Run input | `locationId`: `required`, `notFound`, `inactive` (409); `inventoryDate`: `required`, `invalidDate` |
| Run create / change | 409 `runExists {run InventoryRunRef}` (unbooked run at the location), `dateNotAfterBooked {lastBookedDate}`, `locked {fields}` (location or date changed while entries exist), `booked` |
| Run delete | 409 `hasEntries {count}`, `booked` |
| Close | 409 `notOpen`, `tooEarly {closableFrom}` |
| Reopen | 409 `notClosed`, `booked` |
| Book | 409 `notClosed`, `booked`, `tooEarly {closableFrom}`, `bookingChanged {preview BookingPreview}`; body `expectedArticleCount`: `required`; `expectedValueChange`: `required` |
| Scan | `entryId`: `required`, `invalidEntryId`; `ean`: `required`, `tooLong`; 409 `notOpen`; result `noArticle {ean}` and `invalidEan {input}` are 422 with code (nothing saved) |
| Lookup | `ean` or `articleId` (exactly one): both given → `exclusive` on both fields (400); neither → `required` on both (400); `ean`: `tooLong` (400); `articleId`: `invalidValue` (400); not found → 422 `noArticle` (`ean` or `articleId` member); invalid EAN → 422 `invalidEan {input}` |
| Entry create / change | `id`: `required`, `invalidEntryId`; `articleId`: `required`, `notFound`; `quantity`: `required`, `invalidNumber`, `notPositive`, `outOfRange`, `tooManyDecimals`; `valuation`: `required`, `invalidNumber`, `outOfRange`, `tooManyDecimals`; `articleEtag`: `required` when `rememberValuation`; 409 `notOpen`; 412 stale entry ETag (body: current entry) or stale `articleEtag` (body: current `InventoryArticle`, code `articleChanged`) |
| Entry delete | 409 `notOpen`; 412 |
| Evaluation query | `view`: `invalidValue`; `vendorId`, `valueBasis`, `calculationFactor`: `invalidValue`; range bounds: `invalidNumber`, `invalidRange`; `article`: `tooLong`; `page`: `outOfRange` |
| Article (004) | `valuation`: `invalidNumber`, `outOfRange`, `tooManyDecimals`; delete: 409 `hasInventoryEntries {count}` (count entries of any run) besides `hasStockMovements` |
| Article list (004/005) | `stock`: `invalidValue` (now `all`, `inStock`, `noStock`, `negative`) |
| Movement reason (005) | the fixed reason "Inventur" as the other fixed reasons: `fixedReason`, and `notAllowed` as a correction's reason |
