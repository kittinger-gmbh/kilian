# Data Model: Tax Rates, Proceeds Accounts and Categories

**Feature**: [spec.md](./spec.md) | **Research**: [research.md](./research.md)

Three new tables in the existing Azure SQL database (002), plus one history table shared by every kind,
which replaces `VendorHistoryEntries`. Names are English (FR-041). Ids are `uniqueidentifier`, assigned
by the server with `Guid.CreateVersion7()`, never changed, never reused, not shown in the UI (FR-033).
Every item table has `RowVersion rowversion` as concurrency token,
exposed as a strong ETag (`etag` in list items, `ETag` header), as for vendors. Name columns use the
collation `Latin1_General_100_CI_AS` (case-insensitive, accent-sensitive), are trimmed before validation
and storage, 1–100 characters, no control characters.

```text
TaxRates 1 ──< ProceedsAccounts 1 ──< Categories >── 0..1 Categories (parent, top-level only)
   (FK NO ACTION)                (FK NO ACTION)              (self FK NO ACTION)
```

## TaxRate (table `TaxRates`)

| Field | DB type | API (JSON) | Rules |
|---|---|---|---|
| `Id` | `uniqueidentifier`, PK | `id` | see above |
| `Percentage` | `decimal(5,2)`, **unique index**, CHECK `0 ≤ x ≤ 100` | `percentage` (number) | Required. 0–100 inclusive, at most two decimals (FR-003). Unique by value, active or not (FR-004). **Never changes** (FR-005): no update operation. |
| `IsActive` | `bit` | `isActive` | `true` on creation. |
| `RowVersion` | `rowversion` | `etag` / `ETag` | |

- **Sort**: `Percentage` descending (FR-007).
- **Derived (read only)**: `proceedsAccountCount` = accounts with `TaxRateId = Id` (any status).
- **Delete**: only when `proceedsAccountCount = 0` (FR-006), else 409 `inUse` with `count`; FK is the
  backstop. Later features that refer to tax rates add their own FK and count.

## ProceedsAccount (table `ProceedsAccounts`)

| Field | DB type | API (JSON) | Rules |
|---|---|---|---|
| `Id` | `uniqueidentifier`, PK | `id` | |
| `AccountNumber` | `smallint`, **unique index**, CHECK `4000 ≤ x ≤ 4999` | `accountNumber` (integer) | Required, whole number 4000–4999 (FR-009). Unique among all accounts. **Never changes.** UI accepts exactly four digits. |
| `Name` | `nvarchar(100)` CI_AS, **unique index** | `name` | Required, unique ignoring capitalisation and surrounding spaces (FR-010). The only editable attribute (FR-011). |
| `TaxRateId` | `uniqueidentifier`, FK → `TaxRates` NO ACTION, indexed | `taxRate` `{id, percentage, isActive}` (read), `taxRateId` (create) | Required. Must exist and be **active** at creation (FR-011, FR-026). **Never changes.** |
| `IsActive` | `bit` | `isActive` | `true` on creation. |
| `RowVersion` | `rowversion` | `etag` / `ETag` | |

- **Sort**: `AccountNumber` ascending (FR-013).
- **Derived**: `categoryCount` = categories with `ProceedsAccountId = Id` (any status, parents included).
- **Label** (UI, confirmations, links): "{accountNumber} – {name}", e.g. "4020 – Erlöse 20 %".
- **Delete**: only when `categoryCount = 0` (FR-012), else 409 `inUse`.

## Category (table `Categories`)

| Field | DB type | API (JSON) | Rules |
|---|---|---|---|
| `Id` | `uniqueidentifier`, PK | `id` | |
| `Name` | `nvarchar(100)` CI_AS; **unique index `(ParentId, Name)` with `HasFilter(null)`** | `name` | Required, unique among siblings; top-level names unique among top-level categories (FR-017). Editable. |
| `ParentId` | `uniqueidentifier NULL`, FK → `Categories` NO ACTION | `parentId` (string or null) | Set only at creation (FR-016). Must exist, be **top-level** and **active** (FR-015, FR-021). **Never changes.** |
| `ProceedsAccountId` | `uniqueidentifier`, FK → `ProceedsAccounts` NO ACTION, indexed | `proceedsAccount` `{id, accountNumber, name, isActive}` (read), `proceedsAccountId` (write) | Required for every category, parents included. Must be **active** when set or changed; an unchanged inactive account may be kept (FR-016). Editable. |
| `IsActive` | `bit` | `isActive` | `true` on creation. Cascades per the state rules below. |
| `RowVersion` | `rowversion` | `etag` / `ETag` | Bumped on every write to **any** category of the same family (research R6). |

- **Family**: a top-level category and all of its subcategories.
- **Derived (read only)**:
  - `displayName`: `Name` for top-level, `"{parent.Name} | {Name}"` for subcategories (FR-018).
  - `subcategoryCount` (any status) and `isLeaf = subcategoryCount == 0` (FR-019).
- **Invariants** (held by construction and checked in tests, SC-003):
  1. At most two levels: a category with `ParentId` has no subcategories; a category with subcategories
     has no `ParentId`. Holds because the parent must be top-level at creation and `ParentId` never changes.
  2. No active subcategory has an inactive parent.
- **Sort** (list): top-level by `Name`, each followed directly by its subcategories by `Name` (FR-022).
- **Delete**: only when `subcategoryCount = 0` (FR-020), else 409 `inUse`. Deleting the last subcategory
  makes the parent a leaf again.

### Validation error codes (all kinds)

| Field | Codes | HTTP |
|---|---|---|
| `percentage` | `required`, `outOfRange`, `tooManyDecimals` | 400 |
| `percentage` | `duplicate` | 409 |
| `accountNumber` | `required`, `invalidFormat`, `outOfRange` | 400 |
| `accountNumber` | `duplicate` | 409 |
| `name` | `required`, `tooLong`, `invalidCharacters` | 400 |
| `name` | `duplicate` | 409 |
| `taxRateId`, `proceedsAccountId` | `required` | 400 |
| `taxRateId`, `proceedsAccountId` | `notFound`, `inactive` | 409 |
| `parentId` | `notFound`, `inactive`, `notTopLevel` | 409 |
| `percentage`, `accountNumber`, `taxRateId`, `parentId` in an **update** body | `notChangeable` | 400 |
| `isActive` (`…/active`) | `required` | 400 |
| `""` | `invalidBody` | 400 |

Other refusals are 409 ProblemDetails with `code`:

- `inUse` + `count`: delete of a referenced tax rate / account / category with subcategories.
- `reactivationBlocked` + `blockedBy { type: "taxRate" | "proceedsAccount", id, percentage? , accountNumber?, name? }`.

Invalid input saves nothing (FR-038); all field errors of a request are returned together.

### State transitions

Tax rate and proceeds account (no cascades):

```text
POST ──► active ── PUT …/active {false} ──► inactive
           ▲                                   │
           └──── PUT …/active {true} ──────────┘   account only: refused (409 reactivationBlocked)
                                                   while its tax rate is inactive
either state ── DELETE (unreferenced) ──► deleted (history kept)
```

Category (`P` = top-level parent, `S` = subcategory):

| Action on | Precondition | Effect |
|---|---|---|
| deactivate `P` | — | `P` and all **active** `S` of `P` → inactive (one entry each; children `causedBy = P`) |
| deactivate `S` | — | only `S` → inactive |
| reactivate `P` | `P`'s account active | only `P` → active; its `S` stay inactive |
| reactivate `S`, `P` active | `S`'s account active | only `S` → active |
| reactivate `S`, `P` inactive | `S`'s account active **and** `P`'s account active | `S` and `P` → active (`P`'s entry `causedBy = S`); siblings stay inactive |
| create `S` under `P` | `P` exists, top-level, active; account active | new `S`, active |
| any state | no subcategories | DELETE → deleted |

- Setting `isActive` to its current value is a no-op: 200, no entry, ETag unchanged.
- An update with unchanged values is a no-op as for vendors.
- **Future (article feature)**: deleting a category with articles, adding a subcategory beneath a leaf
  with articles, and assigning articles to non-leaf or inactive categories must be refused there (FR-019 to
  FR-021, research R12).

## HistoryEntry (table `HistoryEntries`, replaces `VendorHistoryEntries`)

| Field | DB type | API (JSON) | Rules |
|---|---|---|---|
| `Id` | `bigint identity`, PK | `id` | Insertion order, tie-breaker. |
| `EntityType` | `tinyint` enum `Vendor`=0, `TaxRate`=1, `ProceedsAccount`=2, `Category`=3 | — (in the path) | |
| `EntityId` | `uniqueidentifier`, **no FK** | — (in the path) | Outlives the item. |
| `Event` | `tinyint` enum (`Created`, `Changed`, `Deactivated`, `Reactivated`, `Deleted`) | `event` | |
| `OccurredAt` | `datetimeoffset` (UTC) | `occurredAt` | From `TimeProvider`; same value for all entries of one action. |
| `ActorId` | `nvarchar(64)` | — | Entra `oid`. Personal data, never exposed. |
| `ActorName` | `nvarchar(256)` | `by` | Display name at that time. Personal data, Admins only. |
| `CausedById` | `uniqueidentifier NULL` | `causedBy.id` | Set on cascaded category status changes: the category the Admin acted on (FR-036). |
| `CausedByName` | `nvarchar(203) NULL` | `causedBy.displayName` | Its display name at that time (2 × 100 + " | "). |
| `Changes` | `nvarchar(max)` JSON | `changes` | `[{field, old, new}]`, see below. |

**Index**: `(EntityType, EntityId, OccurredAt, Id)`.

**Vendors**: the migration drops `VendorHistoryEntries` (the database holds no data; maintainer
decision) and vendor entries are written here with `EntityType = Vendor`, tracked fields `name`,
`calculationFactor`, `isActive` as in 002. `CausedBy*` stays `NULL`. The vendor API and its JSON do not
change.

**Tracked fields and value shapes**:

| Kind | `field` | value |
|---|---|---|
| vendor | `name`, `calculationFactor`, `isActive` | as in 002 |
| tax rate | `percentage` | number |
| | `isActive` | boolean |
| account | `accountNumber` | integer |
| | `name` | string |
| | `taxRate` | `{ id, percentage }` |
| | `isActive` | boolean |
| category | `name` | string |
| | `parent` | `{ id, name }` or `null` |
| | `proceedsAccount` | `{ id, accountNumber, name }` |
| | `isActive` | boolean |

`Created`: every field with `old: null` (a top-level category's `parent` is `new: null` and is omitted).
`Deleted`: every field with `new: null`. `Changed`: only changed editable fields (account `name`; category
`name`, `proceedsAccount`). `Deactivated` / `Reactivated`: `isActive` only. Reference values are
snapshots at the time of the action, so the history stays readable after renames and deletions.

Rules as for vendors: same transaction as the change, exactly one entry per affected item and action,
none for refused actions (SC-004), append-only, kept after deletion; `GET …/{id}/history` Admin-only,
newest first, 404 only if the id has no entries. `created` / `lastChanged` on `GET …/{id}` come from the
oldest and newest entry (`by` for Admins only). Renaming a parent writes no entry for its subcategories.

**Personal data** (Principle IV): `ActorId`, `ActorName` as in 002 (purpose: traceability of business
data; retention: as long as the records are kept; only `ActorName` leaves the server, only to Admins).

## Permissions (extend 002)

| Value | Granted to | Used by |
|---|---|---|
| `taxRates.view`, `proceedsAccounts.view`, `categories.view` | User and Admin | `GET` list and `GET /{id}` of that kind (actor names only for the matching `manage`) |
| `taxRates.manage`, `proceedsAccounts.manage`, `categories.manage` | Admin | all writes and `GET /{id}/history` of that kind; routes `/admin/steuersaetze`, `/admin/erloeskonten`, `/admin/kategorien` and their details pages |

## API views

- **`TaxRate`**: `id`, `percentage`, `isActive`, `proceedsAccountCount`, `etag`.
- **`TaxRateDetails`**: `TaxRate` + `created`, `lastChanged`, `proceedsAccounts[]` (`ProceedsAccountRef`).
- **`ProceedsAccount`**: `id`, `accountNumber`, `name`, `taxRate` (`TaxRateRef`), `isActive`,
  `categoryCount`, `etag`.
- **`ProceedsAccountDetails`**: + `created`, `lastChanged`, `categories[]` (`CategoryRef`).
- **`Category`**: `id`, `name`, `displayName`, `parentId`, `proceedsAccount` (`ProceedsAccountRef`),
  `isActive`, `isLeaf`, `subcategoryCount`, `etag`.
- **`CategoryDetails`**: + `created`, `lastChanged`, `parent` (`CategoryRef` or null),
  `subcategories[]` (`CategoryRef`).
- **References**: `TaxRateRef {id, percentage, isActive}`, `ProceedsAccountRef {id, accountNumber, name,
  isActive}`, `CategoryRef {id, displayName, isActive}`.
- **`CategoryStatusChange`**: `{ category: Category, changed: CategoryRef[] }`.
- **`HistoryEntry`**: `id`, `event`, `occurredAt`, `by`, `causedBy?`, `changes` (vendors: the 002 shape,
  `causedBy` never present).

Full schemas: [contracts/openapi.yaml](./contracts/openapi.yaml).
