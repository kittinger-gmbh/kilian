# Research: Stockkeeping (Lagerhaltung)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-10-31

Each entry records a decision, why it was made, and what was rejected. Everything decided in
[001](../001-app-foundation/research.md) to [004](../004-article-management/research.md) still applies
(Azure SQL via EF Core, startup migrations, Guid v7 ids, rowversion ETags, FKs without cascade, locked reads
for status rules, the shared `HistoryEntries` table, error codes instead of prose, shared frontend
components, server-paged lists). This file covers only what is new.

**In one line**: locations and reasons are two more master data kinds shaped like vendors; a movement is
**one draft document** saved whole by a debounced, serial autosave (`PUT` with `If-Match`, server-side diff);
finalizing writes an **immutable ledger** (`StockEntries`) in one transaction that locks the affected
articles; stock is always the **sum of the ledger**, read through a covering index (no balance table at the
expected volume); a revert is a correction draft built from the original's ledger rows.

---

## R1. Permissions

- **Decision**: Six new code-defined permissions:

  | Permission | Holders | Used by |
  |---|---|---|
  | `stockLocations.view` | User and Admin | list and read locations (movement screens, filters) |
  | `stockLocations.manage` | Admin | create, rename, (de)activate, delete, history; admin page |
  | `movementReasons.view` | User and Admin | list and read reasons |
  | `movementReasons.manage` | Admin | create, rename, (de)activate, delete, history; admin page |
  | `stockMovements.view` | User and Admin | movement list, open count, movement read and history, article lookup |
  | `stockMovements.edit` | User and Admin | create, save, finalize, discard, revert |

  Stock on articles (list column, filters, details block) needs only `articles.view`. The Start section's
  sidebar links require `stockMovements.edit` (entry screens) and `stockMovements.view` (list).
- **Rationale**: FR-001/FR-002. Same view/manage split as 002/003, so the admin pages and endpoints follow
  the existing permission-per-endpoint rule. Movement history shows actor names to Users (like articles),
  since they do the work and the list shows who started and changed a draft (clarification).
- **Alternatives considered**: *Reuse `articles.edit` for movements*: couples two things a later role model
  may separate (for example a cashier who sells but does not book deliveries). *One `stock.manage` for both
  master data kinds*: breaks the one-kind-one-permission pattern of the admin tiles.

## R2. Master data: locations and reasons

- **Decision**:
  - `StockLocations(Id, Name nvarchar(100) CI_AS unique, IsActive, RowVersion)` and
    `MovementReasons(Id, Name nvarchar(100) CI_AS unique, IsActive, FixedKind tinyint NULL, RowVersion)`.
    Endpoints, validation, history and UI mirror vendors without the factor: list (all, client-side search
    and switch, as the admin lists), read with stamps, create, rename (`PUT`), `…/active`, delete, history.
  - `FixedKind` (`purchase` 1, `sale` 2, `transfer` 3, `reversal` 4) marks the four fixed reasons; a unique
    filtered index `(FixedKind) WHERE FixedKind IS NOT NULL` keeps one row per kind. The migration seeds
    them with fixed Guids, names "Einkauf", "Verkauf", "Umlagerung", "Storno", and one `Created` history
    entry each with actor name "System". Every rename, status change and delete of a fixed reason → 409
    `fixedReason`. Their names are protected by the ordinary unique name index (FR-008).
  - Deactivating a location: inside the transaction, `UPDLOCK` the location row and refuse with 409
    `hasStock {articleCount}` if any article's ledger sum at it is not 0 (FR-005). Finalizing reads every
    involved location with `UPDLOCK` (R6), so the two serialize.
  - Delete: FKs with `NO ACTION` from movements, delivery locations, lines and ledger; SQL error 547 → 409
    `inUse {movementCount}` (FR-006, FR-007), with a pre-check for the friendly count.
  - The admin index gains two tiles ("Lagerorte" with a map-pin icon, "Bewegungsgründe" with a bookmark
    icon) and the sidebar two links, in this order after "Kategorien".
- **Rationale**: Same rules as the other master data, so the same tests and components apply (FR-010).
  Seeding in the migration guarantees the fixed reasons exist in every environment, including fresh test
  databases, without startup code. A stable `FixedKind` lets code find "Einkauf" without depending on its
  German name.
- **Alternatives considered**: *Hard-coded fixed reasons outside the table*: every movement list, filter and
  FK would need a union. *Fixed reasons identified by name*: breaks if the business ever wants a different
  wording. *Allow deactivating a location with stock*: leaves stock that no screen can move (spec
  assumption).

## R3. Movement storage

- **Decision**:
  - `StockMovements`: `Id` (no number: reversed 2026-11-01, R15), `Type` (`delivery` 1,
    `transfer` 2, `correction` 3), `Status` (`draft` 1, `finalized` 2), `ReasonId` FK (set by type for
    deliveries/transfers/reverts, chosen for other corrections, nullable while a correction draft has none),
    `VendorId` FK NULL (deliveries), `SourceLocationId` / `DestinationLocationId` FK NULL (transfers),
    `RevertsMovementId` FK NULL with a unique filtered index (one revert draft or revert per movement,
    FR-037), stamps (R8), `RowVersion`.
  - `StockMovementLocations(MovementId, LocationId, Position)`: the chosen destination locations of a
    delivery, in the order shown (FR-031).
  - `StockMovementLines`: `Id` (client-generated Guid, stable across saves), `MovementId` (cascade),
    `Position`, `ArticleId` FK **NULL, `ON DELETE SET NULL`** plus `ArticleName` snapshot, and per type:
    transfer `Quantity`; correction `LocationId`, `Quantity` (signed change), `EnteredAs` (`change` /
    `newCount`), `BaseStock` (the stock the line was entered against). Unique `(MovementId, ArticleId,
    LocationId)` with `HasFilter(null)` enforces FR-025 (location is null for deliveries and transfers).
  - `StockMovementLineCounts(LineId, LocationId, Quantity)`: a delivery line's count per location; an empty
    count is no row.
  - Quantities are `decimal(8,3)` (± 99.999,999, three decimals, FR-018).
- **Rationale**: One row per thing the user edits keeps the server-side diff (R4) and the history (R8)
  simple. `SET NULL` on the article is what the spec's edge case needs: an Admin may delete an article that
  only appears in drafts; the line then shows "Artikel gelöscht" and blocks finalizing (`articleDeleted`).
  An article with **finalized** movements stays undeletable through the ledger FK (FR-034, R5). Client
  line ids make autosave idempotent: resending the same document changes nothing.
- **Alternatives considered**: *One JSON column with the whole draft*: no FKs, so deleting a location or
  reason could not be refused, and the list could not filter by location. *One table per movement type*:
  three copies of draft handling, history and listing. *Delivery counts as one line per (article,
  location)*: an article just scanned, without counts yet, would have no row to exist in.

## R4. Autosave (FR-020 – FR-022)

- **Decision**:
  - The draft is created by `POST /api/stock-movements {type, …header}` on the **first choice** in the entry
    screen (vendor or location for deliveries and transfers, reason or first line for corrections), not on
    opening the tile; the route is then replaced with `/start/lagerbewegungen/{id}`. Opening a tile and
    leaving again leaves nothing behind, and React's double effects cannot create two drafts.
  - Every later change is saved with `PUT /api/stock-movements/{id}` carrying the **whole draft** (header and
    all lines with their client ids) and `If-Match`. The server loads the draft, diffs header, lines and
    counts by id, writes only what changed, bumps the rowversion and returns the new ETag and the draft.
  - Client: one `useAutosave` hook per editor. Changes are debounced 700 ms with a maximum wait of 1,5 s;
    at most one request is in flight and the next one waits for its ETag (no parallel saves, so a user
    never conflicts with themselves). Status text: "Wird gespeichert …", "Gespeichert", or "Nicht
    gespeichert" with "Erneut versuchen" (live region). While unsaved changes exist, leaving the page asks
    for confirmation (`beforeunload` and the router's blocker).
  - Values that still wait for the decimal confirmation (R9) are held back from the document until
    confirmed, so every stored decimal value is a confirmed one and a reload never asks again.
  - 412 → the "changed in the meantime" message (constitution), the current draft is loaded and the
    client's unsent changes are dropped. 404 (discarded elsewhere) → "Diese Lagerbewegung gibt es nicht
    mehr." 409 `notDraft` (finalized elsewhere) → the read-only page.
  - Limits: 500 lines, 10 delivery locations, body at most 512 KB (413 above), validated per field. These
    are guards, far above the expected use (a few dozen lines, 2 to 5 locations).
- **Rationale**: A whole-document save is the simplest client (one queue, one ETag, one conflict path) and
  the server diff keeps database writes proportional to the change. Debounce plus maximum wait meets the
  2-second rule (SC-003) while a scanner adds lines in quick succession. A serial queue is required anyway
  by `If-Match`.
- **Alternatives considered**: *Per-line endpoints (`POST/PUT/DELETE …/lines/{lineId}`)*: many small
  requests, each needing the draft's ETag, so they must be serialized anyway, and history coalescing gets
  harder. *Local storage as the draft store*: no device change (FR-021), lost when the browser data is
  cleared. *Saving every keystroke*: needless load on the 5-DTU database.

## R5. Stock: ledger, summed on read

- **Decision**:
  - `StockEntries(Id bigint IDENTITY, MovementId FK, ArticleId FK NO ACTION, LocationId FK NO ACTION,
    Delta decimal(8,3))`: written once when a movement is finalized, never changed. Delivery: `+count` per
    location; transfer: `−q` at source, `+q` at destination; correction: the signed change at its location.
  - **Stock is `SUM(Delta)`** per (article, location), and per article for the total (FR-012, FR-013). Covering
    indexes `(ArticleId, LocationId) INCLUDE (Delta)` and `(LocationId, ArticleId) INCLUDE (Delta)`.
  - Article reads: `getArticle` gains `stock {total, locations[{location, quantity}]}` (non-zero sums,
    sorted by location name). `listArticles` items gain `stockTotal` (grouped sum over the page's 50 ids);
    new parameters `stock=all|inStock|noStock` (the article's ledger sum `> 0` / `= 0`, valid because no
    location is ever negative) and `stockLocationId` (sum at that location `> 0`, plus `stockAtLocation`
    per item).
- **Rationale**: At the expected volume (about 5.000 articles, 10.000 movements, so roughly 150.000 ledger
  rows) a grouped sum over a covering index is a few milliseconds, also for the stock filter over all
  articles (SC-007). One table is the single source of truth: there is nothing to keep in sync, no
  invariant to test, and a revert undoes exactly what was booked (R7).
- **Alternatives considered**: *Ledger plus a balance table `StockLevels`*: needed only from hundreds of
  thousands of ledger rows on; it adds a second write per entry and an invariant to guard (Principle II).
  It can be added later without changing the API. *Balance only*: no audit trail, and "revert exactly the
  effect" would need type-specific reconstruction from lines. *A `StockTotal` column on `Articles`*: would
  bump the article's rowversion and ETag on every movement, so someone editing an article would get false
  "changed in the meantime" conflicts.

## R6. Finalizing under concurrency (FR-016, FR-024, FR-032, FR-033)

- **Decision**: `POST /api/stock-movements/{id}/finalize` with `If-Match`, in one transaction:
  1. Read the movement with `UPDLOCK`; not a draft → 409 `notDraft`; stale → 412.
  2. Validate the document: lines present (`noLines`), every quantity valid and non-zero (`zeroQuantity`;
     a delivery line's total > 0), no deleted article (`articleDeleted`), header complete (vendor and
     locations, source ≠ destination, reason for corrections).
  3. Lock the movement's **articles** (`SELECT … FROM Articles WITH (UPDLOCK) WHERE Id IN (…)`, ascending
     id) and **locations** (same, ascending id); any deactivated location → `locationInactive` (this also
     serializes with location deactivation, FR-005). Every ledger insert happens under the lock of its
     article, so the sums read next cannot change until commit.
  4. Read the current sums of all affected (article, location) pairs in one grouped query.
  5. Corrections: for every line entered as new count whose `BaseStock` differs from the current sum →
     409 `stockChanged` with `{lineId, baseStock, currentStock}` per line and nothing written; the client
     shows the lines, recalculates the change from the new count, saves, and finalizes again after the
     user confirms (FR-033).
  6. Compute the deltas; any resulting stock below 0 → 409 `insufficientStock` with
     `{lineId, articleId, locationId, available}` per line.
  7. Insert the ledger rows, set `Status = finalized` and the finalized stamp, write the `Finalized`
     history entry, commit; return the movement with its new ETag.
  - A second finalize (double click or second device) gets 412 or `notDraft`: exactly once.
  - The editors show the source stock per line from the draft read (`available` per line, refreshed on
    each save response) and check while typing (FR-032), but only step 6 is authoritative.
- **Rationale**: Locking the article rows serializes exactly the finalizations that touch the same
  articles, which is what makes "never take more than is there" hold under simultaneous finalizations
  (SC-005). Taking the locks in ascending id order means two finalizations cannot deadlock. An article save
  waits at most for one short finalize transaction; it does not change the article's rowversion.
- **Alternatives considered**: *Range locks (`UPDLOCK, HOLDLOCK`) on the ledger index per pair*: same
  effect, but one query per pair to keep the lock order. *Optimistic retry*: more code for no gain at a few
  users. *Reserving stock for open transfers*: not asked for; drafts must not affect stock (FR-012).
  *Serializable transaction*: escalates locks broadly on the small database.

## R7. Revert ("Stornieren", FR-037)

- **Decision**: `POST /api/stock-movements/{id}/revert` (finalized only, else 409 `notFinalized`) creates a
  correction draft with reason `reversal` ("Storno", not changeable), `RevertsMovementId = id`, and one
  line per ledger row of the original with `EnteredAs = change`, `Quantity = −Delta`, `BaseStock` = the
  current stock. The unique filtered index on `RevertsMovementId` refuses a second revert while a draft or
  a finalized revert exists (2601 → 409 `alreadyReverted` with the revert's id, type, status and creation time);
  discarding the revert draft deletes the row and frees the slot. Lines can be edited or removed; finalizing follows R6,
  so a revert that would make stock negative is refused until adjusted (clarification Q2). Reads of a
  movement include `revertedBy {id, type, status, createdAt}` and `reverts {id, type, status, createdAt}`.
- **Rationale**: Building from the ledger is exact for every type (a transfer's revert adds back at the
  source and takes from the destination automatically). The unique index makes "only once" race-free.
- **Alternatives considered**: *Revert as its own movement type*: the spec says it templates a correction;
  a fourth type adds nothing. *Finalize the revert immediately*: the spec lets the user check it first.

## R8. History and stamps of movements (FR-026, clarification Q2)

- **Decision**:
  - New `HistoryEntityType`: `StockLocation = 5`, `MovementReason = 6`, `StockMovement = 7`; new
    `HistoryEvent.Finalized = 5`. For movements, `Deleted` is shown as "Verworfen".
  - Movement entries: `Created` (header fields, and `reverts` for a revert), `Changed` (header fields; one
    change per line added, removed or changed, with `{article {id, name}, location?, quantity/counts}` as
    old/new), `Finalized` (line count and total), `Deleted` (the draft's lines as old values).
  - **Coalescing**: on a save, if the movement's `LastChangedById` is the same person, their last save was
    less than 60 s ago, and the newest history entry of the movement is that person's `Changed` entry, the
    server **merges** this save's changes into that entry (old values kept from the entry, new values from
    this save, fields back at their old value dropped, `OccurredAt` = time of this save). Otherwise it
    appends a new entry. An entry is "open" only within that window; after it, nothing ever changes it.
  - Stamps live on the movement (`CreatedAt/ById/ByName`, `LastChangedAt/ById/ByName`,
    `FinalizedAt/ByName`) and are set in the same transaction as the history entry. The list needs them
    for 50 rows plus all drafts; reading them from `HistoryEntries` per row would be N+1.
- **Rationale**: Merging into the open entry needs no timer or background job and keeps the rule "one
  entry per editing pause" exact. Merging happens in the same transaction as the save, so nothing is lost
  (SC-008). The table stays append-only for every closed entry, which is what "cannot be changed through
  the application" protects.
- **Alternatives considered**: *One entry per autosave*: rejected in the clarification. *Pending snapshot
  on the movement, flushed later*: needs a flush trigger (timer, next read) and leaves the history
  incomplete until then. *Stamps from history as in 002–004*: fine for one item, too slow for lists.

## R9. Decimal counts (FR-018, FR-019)

- **Decision**: Client-side rule `hasDecimals(value) = value % 1 !== 0` after parsing with comma or point
  (shared `decimal.ts`). On blur (and on Enter) of a count field with such a value, a `ConfirmDialog`
  "Kommazahl bestätigen" names article and value ("2,5 Stück von Stumpenkerze rot übernehmen?");
  "Übernehmen" keeps it and releases it to autosave; "Korrigieren" returns to the field with the value
  selected. Confirmed values are remembered per field and value in the editor state; stored decimals count
  as confirmed. The server accepts any value within the limits (the confirmation is a UX guard, not a rule).
- **Rationale**: The spec asks for a prompt, not for a rule the data interface could enforce.
- **Alternatives considered**: *A per-article "allows decimals" flag*: not asked for. *A server flag
  `decimalConfirmed` per count*: storage for a UI concern, since unconfirmed values are never sent (R4).

## R10. Article lookup in movements (FR-027 – FR-030, SC-001)

- **Decision**: `GET /api/articles/lookup?input=&vendorId=&locationId=` (permission
  `stockMovements.view`), one request per Enter:
  - `input` normalised as in 004 (spaces and hyphens removed). If it is a **valid EAN**: PK seek on
    `ArticleEans`; returns `{kind: "ean", match}` where `match` is the article (with `stockAtLocation` when
    `locationId` is given) if it belongs to `vendorId` (or no vendor is given), otherwise `{kind: "ean",
    otherVendor: {article, vendor}}`; nothing → `{kind: "ean"}`.
  - Digits of EAN length (8, 12 or 13) whose check digit is wrong → `{kind: "invalidEan"}` (not searched; the
    editors show "{input} ist keine gültige EAN."). Other lengths are text.
  - Otherwise: `{kind: "text", matches}` with the articles whose manufacturer number equals the input first, then
    those whose name or manufacturer number contains it (ignoring capitalisation), by name, filtered by
    vendor when given, deactivated included and marked, at most 20 (change plan C14), with `matchCount`; the preview says
    "{n} Treffer, die ersten 20 werden angezeigt. Bitte die Suche genauer fassen." above 20. A text lookup needs 3
    characters (400 `input: tooShort`). (Amended 2026-11-01, R15: the article number is
    gone, so the text search no longer reports `otherVendor`; manufacturer numbers are unique per vendor
    only.) `mode=text` skips the EAN classification and always searches as text.
  - The editors decide what to do (add, preview, offer creation for deliveries only).
  - Creating an article from a delivery: navigate to `/artikelverwaltung/artikel/neu?vendorId=…&ean=…`
    (or `&name=…` or `&manufacturerNumber=…`) `&returnTo=/start/lagerbewegungen/{id}`. The form presets those fields (vendor fixed),
    and after saving returns to `returnTo?addArticle={articleId}`; the editor adds the line, focuses its
    count and autosaves. "Abbrechen" returns without the parameter. `returnTo` must start with
    `/start/lagerbewegungen/` (no open redirect).
- **Rationale**: The scanner path must be one indexed request (SC-001); a dedicated endpoint returns
  exactly what the editor needs, including the "other vendor" case that the list endpoint cannot express.
  004 planned that the first stock-related feature adds the EAN lookup.
- **Alternatives considered**: *Reuse `listArticles` with `q`*: `q` matches EAN substrings and gives no
  "belongs to another vendor" answer. *Creating the article in a dialog inside the delivery*: duplicates
  the article form with its price suggestion and EAN field.

## R11. Movement list (FR-035, clarification Q3)

- **Decision**: `GET /api/stock-movements?status=all|open|finalized&type=&reasonId=&fromLocationId=&fromVendorId=&toLocationId=
  &page=` returns `{open: [...], finalized: {items, page, pageSize: 50, pageCount, matchCount}}`. `open`
  holds every matching draft, newest created first (not paged, at most 200, spec assumes a handful); the
  finalized section is ordered by `FinalizedAt DESC, Id DESC` and paged by offset (drafts by `CreatedAt DESC, Id DESC`).
  Row: date,
  type, reason, vendor, source and destination location names, article count (sum of counts; for
  corrections of absolute changes). `fromLocationId`, `fromVendorId` and `toLocationId` mirror the
  Von/Nach columns (delivery: vendor and locations; transfer: source and destination; correction: the
  locations of lines that decrease and increase). `date` is the creation date for drafts. Locations per row come from a
  second query over the page's ids (distinct location and direction), the count from a grouped subquery.
  `GET /api/stock-movements/open-count` → `{count}` for the start tile.
  Indexes: `(Status, FinalizedAt DESC, Id DESC)`, `(Status, CreatedAt DESC, Id DESC)`, `(Status, LastChangedAt DESC)`, and FK indexes used
  by the filters. The `status` parameter stays in the API; the page no longer sends it (R15).
- **Rationale**: One request draws both sections; the tile needs only a number. Filters by location look at
  delivery locations, transfer source/destination and correction lines, via `EXISTS`.
- **Alternatives considered**: *Two list requests*: twice the round trips for the same page. *Stored row
  summaries on the movement*: one more thing to keep in sync on every save.

## R12. UI structure

- **Decision**:
  - The Start section gets sidebar links "Lieferung erfassen", "Umlagern", "Korrektur", "Lagerbewegungen"
    (phone menu sub-entries per guidelines 3c), and the start page shows them as tiles below the welcome
    line. The tile component of `AdminPage` moves to `components/IndexTile.tsx` (now used twice,
    guidelines 9). New icons in `Icons.tsx`: package (delivery), arrows left-right (transfer), sliders
    (correction), list (movements), map pin (locations), bookmark (reasons).
  - Routes: `/start/lieferung`, `/start/umlagern`, `/start/korrektur` (new movement, before the first save),
    `/start/lagerbewegungen` (list), `/start/lagerbewegungen/:id` (draft → its editor; finalized → details
    page). Admin: `/admin/lagerorte`, `/admin/lagerorte/:id`, `/admin/bewegungsgruende`,
    `/admin/bewegungsgruende/:id`.
  - Frontend folder `sections/stock/`: `MovementEditorPage` (loads or starts a movement and renders the
    type's header and lines), `DeliveryHeader`, `TransferHeader`, `CorrectionHeader`, `MovementLines`
    (a table with inputs per line; delivery: one column per location), `ArticleLookupField` (Enter →
    lookup), `LookupPreviewDialog`, `CreateArticlePrompt`, `useAutosave`, `useDecimalConfirm`,
    `MovementListPage`, `MovementDetailsPage`, `movementHistory.ts`, `formatQuantity.ts`. Admin folders
    `sections/admin/stockLocations/` and `sections/admin/movementReasons/` copy the vendor structure without
    the factor.
  - `ArticleFormPage` accepts `vendorId`, `ean`, `name`, `returnTo` (R10). The article list, search and
    details gain the stock column, filters and block.
- **Rationale**: Reuses the list, details, dialog, status bar and tile patterns; only the editor (inputs in
  a table, scan field, autosave status, sticky action bar) is new, and is added to the guidelines (R13).
- **Alternatives considered**: *A new header section "Lager"*: the input asks for the entries on the start
  page; a fourth header tab adds navigation without need. *A wizard with steps*: the scanner workflow needs
  header and lines on one screen.

## R13. Design guideline additions (1.6.0, amended in the implementing PR)

- Section 3c: index tiles also on the start page, from `IndexTile`; a tile may show a count line
  ("3 offen").
- New section 3h **Movement editor**: header fields in a row (stacked on phones), the lookup field with
  label "Artikel suchen (EAN, Herstellerartikelnummer oder Name)" and Enter to search, a lines table with numeric
  inputs (right-aligned, `inputmode="decimal"`, 44 px targets; delivery: one column per location, header =
  location name; phone: cards with one labelled input per location), per-line messages in amber or red
  below the inputs, line remove as trash icon button; a sticky bottom action bar with the autosave status
  (left), "Verwerfen" (outline red) and "Abschließen" (filled green, disabled with a reason text while
  invalid).
- New dialog variants (section 5): lookup preview (table in a dialog, row selection with arrow keys and
  Enter, "Keiner passt – neuen Artikel anlegen"), decimal confirmation, finalize confirmation with summary,
  and the "stock changed" / "insufficient stock" refusal listing the affected lines.
- Quantity format: `Intl.NumberFormat("de-DE", {maximumFractionDigits: 3})`, `tabular-nums`, right-aligned;
  changes with sign ("+3", "−2", true minus sign).

## R14. Tests and checks

- Unit (backend): quantity parsing and limits, delivery/transfer/correction document validation, ledger
  delta computation per type, revert line building, history diff and coalescing window, lookup input
  classification (shared EAN vectors of 004).
- Integration (real SQL Server): permission matrix for all new endpoints; master data rules (unique names,
  fixed reasons, `hasStock`, `inUse`); autosave diff and 412; finalize per type with the resulting
  stock sums; **races**: two transfers emptying the same source finalized in parallel (exactly one
  succeeds), finalize vs. location deactivation, double finalize, two reverts in parallel; article delete
  with draft-only lines (`SET NULL`) vs. finalized lines (refused); vendor delete with deliveries refused.
- Frontend: component tests with axe for every new screen and dialog; `useAutosave` with fake timers
  (debounce, maximum wait, serial queue, 412 path); decimal confirmation; lookup flows (EAN hit, preview,
  none, other vendor).
- E2E (Playwright against the image, 360 and 1280 px): one journey per user story, including a reload in
  the middle of a delivery and the create-article round trip; a scanner is simulated by typing the EAN
  followed by Enter.
- Seeded performance run before merge: 5.000 articles, 5 locations, 10.000 finalized movements (about
  150.000 ledger rows), plus one 300-line delivery; measures SC-001, SC-003 and SC-007.
