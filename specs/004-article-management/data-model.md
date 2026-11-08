# Data Model: Article Management

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Research**: [research.md](./research.md)

Names in code, API and database are English (FR-038); German UI labels are in
[contracts/ui-routes.md](./contracts/ui-routes.md). Existing tables (`Vendors`, `TaxRates`,
`ProceedsAccounts`, `Categories`, `HistoryEntries`) are described in
[003's data model](../003-tax-accounts-categories/data-model.md); only additions are listed here.

**Amended by 005 (2026-11-01)**: `ArticleNumber` is no longer part of the model's API (the column and its indexes stay in
the database for one release, see the table); `ManufacturerNumber` is added; deactivating an article with stock is refused
(`hasStock`). Details in [005's data model](../005-stockkeeping/data-model.md#article-004-changes-articles).

## Article (`Articles`)

| Field | Type | Rules |
|---|---|---|
| `Id` | `uniqueidentifier`, PK | `Guid.CreateVersion7()` by the server; never changes |
| `ArticleNumber` | `int`, `IDENTITY(1,1)`, unique index | **Amended by 005:** kept in the database for reversibility (a rollback to the previous image needs it), modelled as a shadow identity property with its indexes, never read or written by the code, not in the API or on any screen; dropping it is a follow-up once 005 runs in production (FR-004 as amended) |
| `ManufacturerNumber` | `nvarchar(50) NULL`, collation `Latin1_General_100_CI_AS` | **Added by 005:** optional "Herstellerartikelnummer"; trimmed, 1–50 characters, any characters; empty is stored as `NULL`. Unique per vendor ignoring capitalisation: filtered unique index `(VendorId, ManufacturerNumber) WHERE ManufacturerNumber IS NOT NULL`; changing the vendor re-checks it (FR-004) |
| `Name` | `nvarchar(200)`, collation `Latin1_General_100_CI_AS` | Trimmed; 1–200 characters; no control characters; not unique (FR-005) |
| `VendorId` | `uniqueidentifier`, FK → `Vendors.Id`, `ON DELETE NO ACTION` | Required; on create or change the vendor must be active (FR-006) |
| `CategoryId` | `uniqueidentifier`, FK → `Categories.Id`, `ON DELETE NO ACTION` | Required; on create or change the category must be active and a leaf (FR-006) |
| `BuyingPrice` | `decimal(7,2)` | `> 0` and `≤ 99999.99`, at most two decimals; CHECK constraint (FR-007) |
| `SellingPrice` | `decimal(7,2)` | Same rules; may be below `BuyingPrice` (FR-013) |
| `IsActive` | `bit` | `true` on create (FR-008) |
| `RowVersion` | `rowversion` | Concurrency token and ETag; also bumped when only EANs change (research R7) |

Indexes: unique `(ArticleNumber)` (kept, unused); `(Name, ArticleNumber) INCLUDE (VendorId, CategoryId, SellingPrice,
BuyingPrice, IsActive)` (kept; after 005 the list order is name, then `Id`, served by an added `(Name, Id)` index with
the same included columns); the filtered unique index on `(VendorId, ManufacturerNumber)`; `(VendorId, IsActive)`;
`(CategoryId, IsActive)`.

## Valuation (`Articles.Valuation`) — added by 007 (2026-11-07)

| Field | Type | Rules |
|---|---|---|
| `Valuation` | `decimal(7,2) NULL` | Optional "Bewertung" (euro). `NULL` = none (shown as "–"). When set: `≥ 0` and `≤ 99999.99`, at most two decimals; CHECK `Valuation >= 0`. Not part of the uniqueness or the list order. |

- Default value of inventory entries (feature 007): the stored valuation when set, otherwise `BuyingPrice` (EK netto).
  An entry keeps its own valuation; `InventoryEntries.IsValuationAdjusted` marks entries changed by hand.
- Written by the article create and change (`valuation` on `ArticleInput`, `null` removes it) and by "Bewertung merken" in
  the inventory count (requires `articles.edit`); a change revalues the article's entries in open runs (research R6).
- History: change field `valuation` (label "Bewertung"); the details page shows it in "Preise".
- Validation codes: `valuation`: `invalidNumber`, `outOfRange`, `tooManyDecimals`.
- Refusal of a delete: `hasInventoryEntries {count}` (409) when count entries of any inventory run refer to the article
  (`InventoryEntries.ArticleId`, `NO ACTION`); next to `hasStockMovements {count}`.

## ArticleEan (`ArticleEans`)

| Field | Type | Rules |
|---|---|---|
| `Ean` | `varchar(13)`, **PK** | Normalised: 8 or 13 digits (UPC-A stored with leading `0`); valid GS1 check digit; CHECK `Ean NOT LIKE '%[^0-9]%' AND LEN(Ean) IN (8, 13)`. Unique across all articles (FR-016) |
| `ArticleId` | `uniqueidentifier`, FK → `Articles.Id`, `ON DELETE CASCADE` | The article carrying the EAN; deleting the article frees its EANs (FR-003) |
| `IsCustom` | computed, persisted `bit` | `LEN(Ean) = 13 AND LEFT(Ean, 7) = '2100000'` (FR-017) |
| `CustomSlot` | computed, persisted `varchar(13)` | `''` for a custom EAN, else the EAN itself; only exists for the one-custom-EAN index (SQL Server allows no computed column in an index filter) |

Indexes: PK `(Ean)` (complete-EAN lookup, SC-003); `(ArticleId)`; unique `(ArticleId, CustomSlot)` named `UX_ArticleEans_OneCustom` (at most one custom EAN per article; other EANs are unique by the PK anyway).

Per article: 0–20 EANs (`tooMany` above).

## Sequence `CustomEanNumbers`

`int`, start 0, min 0, max 99999, increment 1, `NO CYCLE`, `NO CACHE`. A generated custom EAN is
`"2100000" + n.ToString("D5") + checkDigit`. If that EAN already exists (entered by hand), the next value
is taken. Exhausted → `customRangeExhausted` (research R5).

## History (`HistoryEntries`, shared)

New `HistoryEntityType.Article = 4`. One entry per created, changed, deactivated, reactivated or deleted
article, in the same transaction; entries outlive the article.

| Field (`changes[].field`) | Value |
|---|---|
| `name` | string |
| `manufacturerNumber` | string (`null` for none; added by 005) |
| `vendor` | snapshot `{ id, name }` |
| `category` | snapshot `{ id, displayName }` |
| `buyingPrice`, `sellingPrice` | number |
| `isActive` | boolean |
| `ean` | `{ ean, isCustom }`; one change per added (`old: null`) or removed (`new: null`) EAN |

`Created`: all fields with `old: null`, one `ean` change per initial EAN. `Changed`: only what changed.
`Deleted`: all fields with `new: null` (EANs included). No-op updates write nothing.

## Derived values (not stored)

- **Vendor `activeArticleCount`**: `COUNT(*)` of articles with that `VendorId` and `IsActive = 1`.
- **Category `activeArticleCount`**: same per `CategoryId`; for a parent, the sum over its subcategories
  (parents never carry articles).
- **Article counts for refusals** (`hasArticles.count`): all articles, any status.
- **List `totalCount` / `matchCount`**: all articles / articles matching the query (research R4).

## Validation codes

Field errors (`400`, `ValidationProblemDetails.errors`):

| Field | Codes |
|---|---|
| `name` | `required`, `tooLong`, `invalidCharacters` |
| `manufacturerNumber` | `tooLong` (above 50 characters after trimming; added by 005) |
| `vendorId`, `categoryId` | `required` |
| `buyingPrice`, `sellingPrice` | `required`, `outOfRange`, `tooManyDecimals` |
| `eans` | `tooMany`, `customLimit` |
| `eans[i]` | `invalidFormat`, `invalidLength`, `invalidCheckDigit`, `duplicateInList` |
| `isActive` | `required` |
| `""` | `invalidBody` |
| query: `sellingPriceFrom`… , `page` | `invalidNumber`, `outOfRange`, `rangeReversed` (on the `…From` field) |
| query: `ean` | `invalidPattern` (only digits and `?`, 1–13 characters) |
| query: `name` | `tooManyWords` (more than 10) |
| query: `manufacturerNumber` | `tooLong` (above 50 characters; added by 005) |
| query: `status` | `invalidValue` |

State refusals (`409`):

| Situation | Response |
|---|---|
| Vendor not found / deactivated | `errors.vendorId = ["notFound" \| "inactive"]` |
| Category not found / deactivated / has subcategories | `errors.categoryId = ["notFound" \| "inactive" \| "notLeaf"]` |
| EAN on another article | `code: eanAssigned`, `ean`, `article { id, name }` |
| Manufacturer number held by another article of the vendor (005) | `code: manufacturerNumberAssigned`, `manufacturerNumber`, `article { id, name }` |
| Deactivate an article whose total stock is not 0 (005) | `code: hasStock`, `stockTotal` |
| Custom range exhausted | `code: customRangeExhausted` |
| Vendor or category delete, add subcategory beneath a leaf, with articles | `code: hasArticles`, `count` |

## State transitions

```text
          create (articles.edit)
              │
              ▼
   ┌──────── Active ◄────────┐
   │  deactivate │ reactivate │   (articles.edit, If-Match, confirmation; deactivate refused while stock ≠ 0, 005)
   │             ▼            │
   │         Deactivated ─────┘
   │             │
   └─────────────┴──► deleted   (articles.delete = Admin only, If-Match, confirmation; history kept)
```

Editing is allowed in both states and does not change the status.

## Rules enforced by the article feature in existing kinds

| Place | Rule | Before (002/003) |
|---|---|---|
| `DELETE /api/vendors/{id}` | refused with `hasArticles` while any article references the vendor (FK backstop) | marked, not built (002 R8) |
| `DELETE /api/categories/{id}` | refused with `hasArticles` while any article references the category | marked (003 R12) |
| `POST /api/categories` with `parentId` of a leaf | refused with `hasArticles` while the parent has articles; parent read with `UPDLOCK` | marked (003 R12) |
| Category deactivation | unchanged: articles keep the category (confirmation text already says so) | — |
