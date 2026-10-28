# Research: Tax Rates, Proceeds Accounts and Categories

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-10-28

Each entry records a decision, why it was made, and what was rejected. Everything decided in
[001 research](../001-app-foundation/research.md) and [002 research](../002-vendor-management/research.md)
still applies (Azure SQL via EF Core and managed identity, startup migrations, rowversion ETags,
error codes instead of prose, native dialogs, StatusBar, test strategy). This file covers only what is new.

**In one line**: three tables linked by **foreign keys without cascade**, rules that depend on another
item's status checked with **locked reads in one transaction**, a **family rowversion** for categories so
cascade confirmations are never stale, one **history table** shared with vendors, and the vendor
UI generalised into shared components for three more list/details pages.

---

## R1. Permissions

- **Decision**: Six new code-defined permissions, following `vendors.view` / `vendors.manage`:

  | Permission | Holders | Used by |
  |---|---|---|
  | `taxRates.view`, `proceedsAccounts.view`, `categories.view` | User and Admin (`UserGrants`) | list and single read |
  | `taxRates.manage`, `proceedsAccounts.manage`, `categories.manage` | Admin | create, update, active, delete, history; the routes |

- **Rationale**: Same model as vendors; the later article feature needs exactly `categories.view` (and
  maybe `taxRates.view`), and per-kind names make endpoint metadata self-explanatory. Six constants cost
  nothing at runtime.
- **Alternatives considered**: *One pair `masterData.view` / `masterData.manage`*: fewer constants and
  identical holders today, but then vendors would be the odd one out, and a later "accountant" role (read
  accounts but not categories) would need a split anyway. Not chosen, but no strong objection; the
  constants are trivially merged later.

## R2. Tables, keys and constraints

- **Decision**:
  - `TaxRates(Id, Percentage decimal(5,2), IsActive, RowVersion)`, **unique index on `Percentage`**, CHECK
    `Percentage BETWEEN 0 AND 100`. Because the value is a `decimal`, "20", "20,0" and "20.00" are the
    same stored value, so numeric equality (FR-004) is the index's equality.
  - `ProceedsAccounts(Id, AccountNumber smallint, Name nvarchar(100) CI_AS, TaxRateId, IsActive,
    RowVersion)`, unique indexes on `AccountNumber` and `Name`, CHECK `AccountNumber BETWEEN 4000 AND 4999`,
    FK `TaxRateId → TaxRates` **ON DELETE NO ACTION**.
  - `Categories(Id, Name nvarchar(100) CI_AS, ParentId NULL, ProceedsAccountId, IsActive, RowVersion)`,
    FK `ParentId → Categories` and `ProceedsAccountId → ProceedsAccounts`, both **NO ACTION**; unique index
    on `(ParentId, Name)`. SQL Server treats `NULL`s as equal in a unique index, so top-level names are
    unique among each other and subcategory names among siblings (FR-017) with one index. EF Core adds
    `WHERE [ParentId] IS NOT NULL` to unique indexes on nullable columns by default, which would drop
    top-level names from the check; the index is therefore configured with `HasFilter(null)`.
  - Ids are `Guid.CreateVersion7()` assigned by the server (FR-033), as for vendors.
  - **One migration** (`AddTaxRatesAccountsCategories`): the three new tables, their indexes and
    constraints, and the shared history table that replaces `VendorHistoryEntries` (R7). Dropping
    `VendorHistoryEntries` is not backward-compatible: the 002 image no longer runs against the new
    schema. Accepted because the database holds no data yet (maintainer decision); rollback is by
    restoring the database together with the image, not by the image alone.
- **Rationale**: Every "must never happen" rule that can be expressed per row or per reference lives in the
  database, where concurrent requests cannot slip past it: a referenced row cannot be deleted (FK error
  547 → 409 `inUse`), duplicates cannot be inserted (2601/2627 → 409 `duplicate`), ranges cannot be
  violated even by a bug. The API still checks first to return field-specific errors (FR-038).
- **Alternatives considered**: *Soft references (no FK) with application checks*: racy without locks
  everywhere. *`ON DELETE CASCADE` / `SET NULL`*: contradicts FR-006, FR-012, FR-020. *Account number as
  string*: needs its own format check in SQL; an integer with CHECK is exact.

## R3. Value formats and validation

- **Decision**:
  - **Percentage**: JSON number, C# `decimal`. Codes: `required` (missing/not a number), `outOfRange`
    (< 0 or > 100), `tooManyDecimals` (`value * 100` not whole). The UI accepts `,` or `.` (FR-039) and
    formats with `Intl.NumberFormat("de-DE", { maximumFractionDigits: 2 })` plus a no-break space and
    "%": "20 %", "7,5 %" (FR-007). Parsing is the vendor `calculationFactor` parser generalised to
    `components/decimal.ts`.
  - **Account number**: JSON integer. Codes: `required` (missing, not a number), `invalidFormat` (not a
    whole number), `outOfRange` (outside 4000–4999). The UI accepts exactly `^\d{4}$` and shows one message
    for every wrong input ("Die Kontonummer muss eine vierstellige Zahl von 4000 bis 4999 sein.") before
    sending, so "4 020", "+4020", "400" and "40200" never reach the API (US2-4, edge case).
  - **Names**: as vendors: trimmed, 1–100 characters, no control characters; codes `required`, `tooLong`,
    `invalidCharacters`, `duplicate` (409). The separator " | " is allowed (spec assumption).
  - **References** in bodies (`taxRateId`, `proceedsAccountId`, `parentId`): codes `required`,
    `notFound`, `inactive`; `parentId` additionally `notTopLevel` (the parent is a subcategory, FR-015,
    FR-021). State-dependent codes are returned with **409**, format codes with **400**, all as
    `ValidationProblemDetails`, so the form shows them at the field.
- **Rationale**: Same error contract as vendors; German texts stay in `de.ts`.

## R4. Display name, leaf status and sorting

- **Decision**:
  - `displayName` is **computed when reading**, never stored: `parent.Name + " | " + Name` for
    subcategories, `Name` otherwise. Every category response carries it (FR-018), so it always reflects the
    current names; a rename of the parent changes the children's display names at once.
  - `isLeaf` (= no subcategories of any status) and `subcategoryCount` are computed in the same query
    (FR-019). A parent whose subcategories are all deactivated is still not a leaf.
  - **Sorting** on the server, using the CI collation: tax rates by `Percentage` descending (FR-007),
    accounts by `AccountNumber` ascending (FR-013), categories as a flat list in tree order: top-level by
    `Name`, each immediately followed by its subcategories by `Name` (FR-022). The client groups the flat
    list into the tree without re-sorting.
- **Rationale**: No denormalised text to keep in sync; at ≤ 500 categories the computation is free.
- **Alternatives considered**: *A persisted computed column* cannot reference another row; *a stored
  `DisplayName` column* must be rewritten for all children on every parent rename.

## R5. Status and reference rules under concurrency (FR-026, FR-028a, FR-034)

- **Decision**: Every write that depends on the status of another row runs in **one explicit transaction**
  (inside EF Core's execution strategy) and first reads that row with
  `SELECT … WITH (UPDLOCK, ROWLOCK)` (helper `RowLocks`). A concurrent deactivation or delete of the
  same row waits for the transaction and then sees the new reference (FK) or the new status.

  | Action | Rows read with update lock | Refused (409) when |
  |---|---|---|
  | Create account | tax rate | `taxRateId`: `notFound` / `inactive` |
  | Reactivate account | tax rate | `reactivationBlocked` by the tax rate |
  | Create category | proceeds account; parent (if any) | `proceedsAccountId`: `notFound`/`inactive`; `parentId`: `notFound`/`inactive`/`notTopLevel` |
  | Update category with a different account | new proceeds account | `proceedsAccountId`: `notFound`/`inactive` (an unchanged inactive account is allowed, FR-016) |
  | Reactivate category | own account; parent and parent's account if the parent is reactivated too | `reactivationBlocked` by the first deactivated account (own before parent's) |
  | Deactivate / delete tax rate, account, category | (the row itself is updated/deleted, which takes the lock) | delete: FK violation → `inUse` |

  - **Lock order** is always tax rate → account → parent category → subcategory, so the paths above cannot
    deadlock against each other. A deadlock that still happens (error 1205) is retried by
    `EnableRetryOnFailure`, which treats it as transient.
  - **Delete pre-check**: the API counts references first to answer `inUse` with the count; the FK is the
    backstop for a reference created at the same moment (error 547 → recount → 409).
  - Deactivating a tax rate or account never touches the items that use them (spec assumption).
- **Rationale**: Exactly one of two simultaneous actions wins, and the loser gets a German message (edge
  case "at the same moment"); no item ever refers to a deleted row or gets a deactivated one.
- **Alternatives considered**: *`SERIALIZABLE` isolation*: range locks on whole indexes, more deadlocks.
  *`sp_getapplock` per kind*: serialises all writes of a kind, coarser than needed. *Optimistic check
  only (read, then insert)*: the deactivation can commit between read and insert.

## R6. Category cascades and the family rowversion (FR-028, FR-029, SC-003)

- **Decision**:
  - `PUT /api/categories/{id}/active` with the **target's** `If-Match`:
    - deactivate a parent → the parent and every **active** subcategory become inactive;
    - reactivate a subcategory whose parent is inactive → the parent becomes active too (its other
      subcategories stay inactive);
    - reactivate a parent → only the parent; deactivate a subcategory → only the subcategory.
  - One transaction; one history entry per changed category; the entries of the extra categories carry
    `causedBy` (id and display name of the target) (FR-036). The response lists every changed category,
    so the status bar can say how many changed.
  - **Family rowversion**: every successful write to a category (create, update, active, delete) also
    executes `UPDATE Categories SET Name = Name WHERE <same family> AND Id <> @id` in the same
    transaction. "Family" = the top-level category and all of its subcategories. SQL Server bumps
    `rowversion` on any update, even with unchanged values, so **every category's ETag changes whenever
    anything in its family changes**.
  - The UI builds the confirmation (which subcategories will be deactivated, whether the parent will be
    reactivated, or that subcategories stay deactivated) from the item it shows and sends that item's
    ETag. If a subcategory was added, renamed, deactivated or reactivated, or the parent's status changed
    since, the ETag no longer matches → 412 → the UI shows the "changed in the meantime" message and the
    current state. So the confirmation names exactly the categories the action then changes.
- **Rationale**: Uses the constitution's ETag mechanism as is; no second precondition format.
- **Trade-off**: an Admin editing "Kerzen" gets 412 if another Admin renamed its sibling "Kugeln" in the
  same minute. With a handful of Admins this is rare and harmless (re-read and save again).
- **Alternatives considered**: *Client sends the expected list of affected ids*: works, but duplicates the
  cascade logic and adds a non-standard precondition. *ETag computed from the family's rowversions*: the
  ETag would no longer match the row's own concurrency token, so EF Core's `DbUpdateConcurrencyException`
  could not be used for the final check. *No guarantee*: violates SC-003.

## R7. History

- **Decision**:
  - One table **`HistoryEntries`** for every kind with history, vendors included: `Id`, `EntityType`
    (tinyint: `Vendor`, `TaxRate`, `ProceedsAccount`, `Category`), `EntityId`, `Event` (the vendor enum
    values: `Created`, `Changed`, `Deactivated`, `Reactivated`, `Deleted`), `OccurredAt`, `ActorId`,
    `ActorName`, `CausedById` (nullable), `CausedByName` (nullable, display name of the causing category
    at that time), `Changes` (JSON). Index `(EntityType, EntityId, OccurredAt, Id)`. No FK, so entries
    outlive the item. Every later feature with history adds an `EntityType` value, not a table.
  - **Vendors move in**: the migration drops `VendorHistoryEntries` (no data to keep, maintainer
    decision) and `VendorHistoryEntry` / `VendorEvent` / `VendorChange` give way to the shared
    `HistoryEntry`, `HistoryEvent` and `HistoryChange`. `VendorHistory` keeps only the vendor's tracked
    fields; `GET /api/vendors/{id}/history` and the vendor `created` / `lastChanged` stamps read through
    the shared reader. The vendor JSON is unchanged (`causedBy` is never set for vendors and is omitted).
    The OpenAPI schemas become shared too: 002's `VendorHistoryEntry`, `VendorHistoryEvent` and
    `VendorHistoryChange` are replaced by `HistoryEntry`, `HistoryEvent` and `HistoryChange` (003
    contract; 002's contract now references them), and the vendor details page uses the shared
    `HistoryList`.
  - Same rules as vendors (002 R7): same transaction, one entry per affected item per action, append-only,
    no-op requests write nothing, Admin-only `GET …/{id}/history`, newest first, 404 only when no entries
    exist; `created` / `lastChanged` stamps on `GET …/{id}` with `by` for Admins only.
  - **Reference values** in `changes` are snapshots, so the history stays readable after renames and
    deletions: `taxRate` → `{ "id", "percentage" }`, `proceedsAccount` → `{ "id", "accountNumber",
    "name" }`, `parent` → `{ "id", "name" }` (or `null` for top-level). Plain values keep their JSON type.
  - Tracked fields: tax rate `percentage`, `isActive`; account `accountNumber`, `name`, `taxRate`,
    `isActive`; category `name`, `parent`, `proceedsAccount`, `isActive`. `Created` lists all with
    `old: null`, `Deleted` all with `new: null`; `Changed` only what changed.
  - Renaming a parent does **not** write entries for its subcategories (their own attributes did not
    change, only their derived display name), although their rowversions are bumped (R6).
- **Rationale**: One entity, one writer, one reader, one index and one response schema for all history.
  Vendors use the same code from the start, so there is no second history implementation to keep in step.
- **Alternatives considered**: *A table per kind shaped like `VendorHistoryEntries`*: four copies of the
  same entity, mapping and reader. *A shared table for the new kinds only, vendors later*: two history
  implementations side by side; it only made sense to spare existing data, and there is none. *Copying
  vendor rows into the new table in the migration*: not needed with an empty database.

## R8. API shape

- **Decision** (full contract in [contracts/openapi.yaml](./contracts/openapi.yaml)):

  | Operation | Tax rates `/api/tax-rates` | Accounts `/api/proceeds-accounts` | Categories `/api/categories` |
  |---|---|---|---|
  | list (`view`) | `GET /` | `GET /` | `GET /` |
  | read (`view`) | `GET /{id}` | `GET /{id}` | `GET /{id}` |
  | create (`manage`) | `POST /` `{percentage}` | `POST /` `{accountNumber, name, taxRateId}` | `POST /` `{name, proceedsAccountId, parentId?}` |
  | update (`manage`) | — (405) | `PUT /{id}` `{name}` | `PUT /{id}` `{name, proceedsAccountId}` |
  | status (`manage`) | `PUT /{id}/active` | `PUT /{id}/active` | `PUT /{id}/active` (cascades, R6) |
  | delete (`manage`) | `DELETE /{id}` | `DELETE /{id}` | `DELETE /{id}` |
  | history (`manage`) | `GET /{id}/history` | `GET /{id}/history` | `GET /{id}/history` |

  - **List items** carry what the list and the confirmations need, in the one list query: tax rate
    `proceedsAccountCount`; account `taxRate {id, percentage, isActive}`, `categoryCount`; category
    `displayName`, `parentId`, `proceedsAccount {id, accountNumber, name, isActive}`, `isLeaf`,
    `subcategoryCount`. Every item has `isActive` and `etag`.
  - **Details** (`GET /{id}`) add `created`, `lastChanged` and the related items as small references with
    status (FR-031): tax rate → `proceedsAccounts[]`; account → `categories[]` (with display names);
    category → `parent` or `subcategories[]`. One request per details page.
  - **Refusals** beyond field errors are `409` ProblemDetails with a `code` extension:
    - `inUse` with `count` (FR-006, FR-012, FR-020): accounts using the rate, categories using the
      account, subcategories of the category;
    - `reactivationBlocked` with `blockedBy {type, id, label}` (FR-028a), where `label` is the neutral
      reference (`percentage` or `accountNumber` and `name`), formatted by the UI as "10 %" or "4020 –
      Erlöse 20 %" and linked to its details page.
  - Status responses: tax rates and accounts return the item; categories return
    `{ category, changed: [{id, displayName, isActive}] }` (R6).
- **Rationale**: Mirrors vendors; one request per screen (Principle V).

## R9. Fixed attributes (FR-005, FR-009, FR-011, FR-016)

- **Decision**: Update bodies contain only the editable fields. If an update body contains a fixed field
  (`percentage`; `accountNumber`, `taxRateId`; `parentId`), the request is refused with **400**
  `errors.<field> = ["notChangeable"]`, even if the value equals the current one. Tax rates have no update
  operation at all; `PUT /api/tax-rates/{id}` answers **405** (ASP.NET routing, the path exists for other
  methods).
- **Rationale**: SC-002 demands that every attempt to change a fixed attribute is *refused*, not silently
  ignored (vendor bodies ignore unknown properties; these named properties are the exception).
- **Alternatives considered**: *Ignore them like unknown properties*: a client would believe the change
  succeeded. *Refuse only differing values*: needs a read before validation for no gain.

## R10. Backend code organisation

- **Decision**: Feature folders `TaxRates/`, `ProceedsAccounts/`, `Categories/` with entity, inputs,
  responses, history builder and endpoints, written in the style of `Vendors/`. Code that would otherwise
  exist four times moves out of `VendorEndpoints` into small static helpers, and vendors use them too:
  - `Hosting/Preconditions` (404 → 428 → 412 order of 002 R4, comparing the rowversion),
  - `Hosting/JsonBody` (415, invalid body, lenient property reading),
  - `Data/SqlErrors` (unique and FK violations),
  - `History/` (entry entity, change diff, history and stamp reading; replaces the vendor-only history
    types, R7).
  No generic repository, no generic "master data endpoint" class: each kind's rules differ enough that a
  generic abstraction would be mostly parameters.
- **Rationale**: Principle II: remove duplication that exists, do not anticipate variation that does not.
  Vendor integration tests guard the refactoring.

## R11. Frontend

- **Decision**:
  - **Shared components** (design guidelines section 9, "second table page"): move `RowActionButton`,
    `StatusBar`, `Icons`, the confirmation dialog (generalised from `DeleteVendorDialog` to
    `ConfirmDialog` with title, body and confirm label), `HistoryList`, `formatStamp`, the list/table and
    toolbar CSS, and the decimal parser to `frontend/src/components/`. New shared pieces: `BackLink`,
    `ListToolbar` (search, switch, add button), `RelatedLinks` (list of related items with status badge).
  - **Routes** (ASCII slugs of the German names): `/admin/steuersaetze`, `/admin/erloeskonten`,
    `/admin/kategorien`, each with `/:id`. Sidebar order: Lieferanten, Steuersätze, Erlöskonten,
    Kategorien.
  - **Back button** (FR-032): a "Zurück" link-styled button. If the router location was reached inside the
    app (`location.key !== "default"`), it calls `navigate(-1)`; otherwise (bookmark, reload, new tab) it
    navigates to the list of that kind. Browser back/forward therefore behave identically. The vendor
    details page adopts the same component (its text becomes "Zurück"; the guidelines are amended).
  - **Category tree**: the same `<table>` as the other lists; subcategory rows follow their parent with a
    left indent (1.5 rem, on phones 1 rem plus a left border) and the parent's id in `data-parent`. Parent
    rows start with a 44 × 44 px toggle button (`aria-expanded`, `aria-controls` = ids of its child rows,
    `aria-label` "{Name} einklappen" / "{Name} ausklappen", chevron icon) and, when collapsed, the text
    "{n} Unterkategorien ausgeblendet". The toolbar adds two icon buttons "Alle einklappen" /
    "Alle ausklappen" (common "chevrons up/down together" and "chevrons apart" icons). State is a
    `Set` of collapsed ids in component state: empty on every visit (FR-023). While a search term is set,
    parents of matches are shown expanded regardless of the set (FR-024).
  - **Not selectable for articles** (FR-022): parent rows show a text badge "Nicht für Artikel wählbar".
  - **Cascade confirmations** are built by a pure function (`cascade.ts`) from the category and its
    family in the loaded data and covered by unit tests for every case of FR-029.
  - **Selects** for tax rate and proceeds account are native `<select>` elements listing only active items
    (an item's current inactive account is added as a disabled-looking but selected option on edit, FR-016),
    labelled "20 %" and "4020 – Erlöse 20 %". The add button is disabled with a hint and link when no
    active tax rate / account exists (US2-2, US3-2).
  - **Data loading**: one small hook per kind (`useTaxRates`, …) as `useVendors`; details pages load the
    item and, on demand, its history; the account and category forms load the list of the referenced kind
    when the dialog opens.
- **Rationale**: Native elements and existing patterns; no tree or form library (Principle II).
- **Alternatives considered**: *ARIA `treegrid`*: heavy keyboard model for a two-level list; a table
  with disclosure buttons is simpler and fully accessible. *Persisting the collapsed state*: explicitly
  not wanted (FR-023).

## R12. Rules that apply once articles exist

- **Decision**: Not built now (as 002 R8): no article table, no article counts, no "has articles" checks.
  The places where the article feature must add them are marked in the code (category delete, add
  subcategory, deactivate/reactivate texts) and listed in [data-model.md](./data-model.md). The
  confirmation text "existing articles stay unchanged" is shown already, since it is true.
- **Rationale**: Principle II; the article feature owns its references.

## R13. Observability

- **Decision**: One structured log per action: `"{Kind} {Id} {Event}"` plus `CascadeCount` for category
  status changes and `Code` for 409 refusals. No names in logs. No new alerts: failures surface through
  the existing 5xx and restart alerts.

## R14. Testing

- **Decision**: As 002 R12, plus:
  - **Race tests** with two parallel requests against real SQL Server, asserting that exactly one of the
    allowed outcomes occurs: create account ↔ delete / deactivate tax rate; create subcategory ↔ delete /
    deactivate parent; reactivate subcategory ↔ deactivate parent; duplicate percentage, account number,
    account name and sibling name.
  - **Family ETag tests**: adding, renaming, (de)activating or deleting a subcategory changes the ETag of
    the parent and of every sibling.
  - **History tests** per event and kind, including cascades with `causedBy` and "no entry for refused
    actions".
  - **Authorization matrix** for all 20 operations × {anonymous, no role, User, Admin}.
  - **E2E** `master-data-us1…us5` at 360 and 1280 px with axe and the horizontal overflow check, one per
    user story.
