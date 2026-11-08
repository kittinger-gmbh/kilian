# Research: Inventory Count (Inventur)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

Each section records a decision, why it was taken, and the alternatives that were rejected. The Technical
Context of the plan has no open "NEEDS CLARIFICATION" items; the questions below came from reading the spec
against the code of features 004 and 005.

## R1. Permissions

**Decision**: Four new permissions, deny by default (`Auth/Permissions.cs`):

| Permission | Admin | User | Grants |
|---|---|---|---|
| `sections.inventory.view` | ✅ | ✅ | The "Inventur" section in the header and phone menu |
| `inventory.view` | ✅ | ✅ | List runs, open a run, its entries and its evaluation. Without `inventory.manage`, only **open** runs exist for the caller: closed and booked runs are left out of the list and answer 404 |
| `inventory.count` | ✅ | ✅ | Scan, add, change and delete entries of open runs; the lookup; "Bewertung merken" (also needs `articles.edit`, which Users have) |
| `inventory.manage` | ✅ | – | Create, change, delete, close, reopen and book runs; see closed and booked runs; revaluation and booking previews |

**Rationale**: Same split as `stockMovements.view/edit` and the master data `view/manage` pairs; the "only open
runs" rule is a query filter on `inventory.manage`, so the server enforces FR-002 and SC-008. A 404 (not 403)
for a User and a closed run matches the spec edge case "the inventory is not open" without revealing more.

**Alternatives**: One `inventory.edit` for both roles with the role check in code (rejected: every other feature
expresses role differences as permissions, and the frontend gates by permission).

## R2. Stichzeitpunkt and the shop time zone

**Decision**: The run stores `InventoryDate` (`date`) and the derived `CutoffAt` (`datetimeoffset`), the first
instant of the following day in the shop time zone, converted to UTC: `Stichzeitpunkt = CutoffAt − 1 tick`.
The time zone comes from configuration `Shop:TimeZone` (default `Europe/Vienna`), resolved once at start with
`TimeZoneInfo.FindSystemTimeZoneById` (the `aspnet:10.0-noble-chiseled-extra` image ships tzdata and ICU).

- "Stock at the Stichzeitpunkt" is `SUM(Delta) WHERE EffectiveAt < CutoffAt` (R3).
- "Has the Stichzeitpunkt passed" is `now ≥ CutoffAt` (close and book, FR-006).
- Before that, "Bestand" is `SUM(Delta) WHERE EffectiveAt < min(now, CutoffAt)`, which equals the current stock
  because nothing is effective in the future.
- The booking's movement is effective at `CutoffAt − 1 tick` (`datetimeoffset(7)` keeps the tick), i.e. after
  everything of the inventory day and before the first movement of the next day; it is shown as 23:59:59.

**Rationale**: One comparison with an exclusive upper bound avoids the "23:59:59.5" gap of an inclusive
23:59:59 bound. Computing `CutoffAt` once at create/change keeps every query a plain index range. Daylight
saving is handled by the conversion (31.12. is CET, a run on 30.06. is CEST); unit tests cover both.

**Alternatives**: Storing local times (rejected: all stamps are UTC `datetimeoffset` today); computing the
bound in every query (rejected: needs the time zone in SQL).

## R3. Effective time of movements

**Decision**: Stock gets an explicit effective time.

- `StockEntries.EffectiveAt datetimeoffset NOT NULL DEFAULT SYSUTCDATETIME()`; the migration back-fills it from
  the movement's `FinalizedAt`. The finalizer (005) writes `FinalizedAt` explicitly; the booking writes
  `CutoffAt − 1 tick`. Ledger rows are immutable, so the copy can never drift.
- The covering index `(LocationId, ArticleId) INCLUDE (Delta)` becomes `(LocationId, ArticleId, EffectiveAt)
  INCLUDE (Delta)`; the article-side index is unchanged (article stock is always "now").
- `StockMovements.EffectiveAt datetimeoffset NULL` (set on finalize, `NULL` for drafts) and
  `StockMovements.InventoryRunId` (unique filtered FK). The movement list's "Abgeschlossen" section and the
  article's "Lagerbewegungen" are ordered and dated by `EffectiveAt` instead of `FinalizedAt` (identical for
  every movement except inventory bookings). `MovementRef` gains `effectiveAt` and `inventoryRun`; a movement with
  `inventoryRun` is named after `effectiveAt` ("Korrektur vom 31.12.2026, 23:59", spec Story 6, scenario 8), every
  other movement after `createdAt` as before.

**Rationale**: Stock at a past moment needs a time on every ledger row; joining the movement for each sum would
turn the stock sums into a join over ~150.000 rows. The `DEFAULT` keeps the migration additive: the 005 image
does not know the column and still inserts valid rows after a rollback.

**Alternatives**: Re-dating the booking's `FinalizedAt` (rejected: `FinalizedAt` is "when and by whom" in the
history and on the movement page); a separate "inventory ledger" (rejected: stock must stay one sum, FR-012 of
005).

**Consequence**: Stock at the Stichzeitpunkt can no longer change after it has passed, except through another
inventory booking at the same location, which R4 orders. So the booking does not need to lock the stock it
reads; it locks the run, the articles and the location only to serialize with finalizations for the
negative-stock warning (R8).

## R4. One unbooked run per location, ordered dates

**Decision**: Filtered unique index `(LocationId) WHERE Status <> 3` (booked). On create and on a date change the
server also refuses a date on or before the latest booked run's date of the location (`dateNotAfterBooked`),
under an update lock on the location row, so two Admins cannot slip a run in between.

**Rationale**: Bookings are back-dated (R3). An earlier-dated booking would change the stock at a later
booking's Stichzeitpunkt and silently invalidate its frozen result; the spec rule added during planning
(FR-004) prevents it.

## R5. Count entries, scans and idempotency

**Decision**:

- `InventoryEntries`: one row per scan or manual entry (clarification Q1), with a **client-created id**
  (`Guid` v4/v7 from `crypto.randomUUID()`), `ArticleId`, `Quantity decimal(8,3) > 0`, `Valuation decimal(7,2)`,
  `IsValuationAdjusted bit`, created/last changed stamps, `RowVersion`.
- Auto mode: `POST /api/inventory-runs/{id}/scans {entryId, ean}`: one request does the EAN seek on
  `ArticleEans`, reads the default valuation and inserts the entry. Manual mode: `GET …/lookup?ean=` or
  `?articleId=`, then `POST …/entries {id, articleId, quantity, valuation, rememberValuation, articleEtag}`.
- A repeated `POST` with an id that already exists in the run returns the stored entry with `200` instead of
  `201` (no second row); the same id in another run is `400 invalidEntryId`.

**Rationale**: A scanner sends Enter faster than a request completes (SC-002). The client serializes scans in a
queue (R10); when a response is lost and the request is retried, the client id makes the retry harmless, so
"each exactly once" (FR-009) holds without server-side scan tokens. One request per auto scan keeps SC-001
(< 0,5 s p95) to one round trip.

**Alternatives**: Increment a per-article row (rejected by clarification Q1); lookup then create in auto mode
(two round trips per scan).

## R6. Valuation rules (FR-015 – FR-017, clarification Q2)

**Decision**:

- `Articles.Valuation decimal(7,2) NULL`, 0,00–99.999,99. Default valuation = `Valuation ?? BuyingPrice`;
  basis `valuation` or `buyingPrice`.
- Saving an entry: `IsValuationAdjusted = !rememberValuation && valuation ≠ default`. With `rememberValuation`
  the server checks `If-Match`-style the `articleEtag` the client got from the lookup (stale → `412` with the
  current article in the body, constitution "Concurrency"), sets `Articles.Valuation`, writes the article
  history (`valuation`, old → new) and revalues — all in one transaction.
- **Revaluation** = `UPDATE InventoryEntries SET Valuation = @default WHERE ArticleId = @a AND IsValuationAdjusted = 0
  AND RunId IN (open runs)`. It runs whenever an article's default changes: "Bewertung merken", `updateArticle`
  when `valuation` changes, or when `buyingPrice` changes while `valuation` is `NULL`. The response of the entry
  save reports `revaluedCount` for the success message.
- Editing an entry back to the current default clears `IsValuationAdjusted` (spec Story 3, scenario 5a).
- **Reopen** (FR-006): `GET …/revaluation` lists entries of a closed run that are not adjusted and whose valuation
  differs from today's default, grouped per article (old → new); `POST …/reopen` applies the same update for
  that run inside its transaction. The dialog shows the warning only when the preview is not empty.

**Rationale**: A set-based update over an index `(ArticleId, IsValuationAdjusted) INCLUDE (RunId)` touches only
the affected rows; open runs are few (one per location).

**Alternatives**: Computing entry values on read from the article (rejected: individual adjustments and frozen
closed runs need stored values); a revaluation job (rejected: the spec wants it at the moment of change).

## R7. Evaluation (FR-019 – FR-021)

**Decision**: `GET /api/inventory-runs/{id}/evaluation` computes the rows in the API and filters, sorts and pages
them in memory:

1. Stock sums of the location: `StockEntries WHERE LocationId = @l AND EffectiveAt < @bound GROUP BY ArticleId`
   (index seek, R3), keeping sums ≠ 0.
2. Counted sums: `InventoryEntries WHERE RunId = @r GROUP BY ArticleId` (and the counted value Σ q × v).
3. The union of both article id sets, joined with `Articles` and `Vendors` in one query (name, manufacturer
   number, vendor, calculation factor, valuation, buying price, `IsActive`).
4. Derived columns, view (`all|differences|missing`), column filters, sort (vendor, name, id), page of 50,
   count line and the value summary for the shown and all rows; plus the filter options (vendors and factors
   that occur).

For a booked run the rows come from the frozen `InventoryBookingLines` (R9) instead of steps 1–3.

**Rationale**: A location holds at most a few thousand articles; three grouped queries and a few thousand rows in
memory answer well inside SC-007 (2 s at 2.000 articles), and the filter logic stays plain C# with unit tests.
Paging matches the article list pattern (design guidelines 3d) and keeps the DOM small.

**Alternatives**: One composed SQL query (rejected: the union, derived columns and range filters make it hard
to read and test, without a measurable benefit at this size); loading all rows into the browser (rejected:
up to 5.000 rows in the DOM on a phone).

## R8. Booking (FR-022 – FR-025)

**Decision**: `GET …/booking-preview` returns `{articleCount, valueChange, negativeStock[{article, lowestStock}]}`;
`POST …/book` with `If-Match` (the run's ETag) and `{expectedArticleCount, expectedValueChange}`:

1. Lock the run (`UPDLOCK`), check `Status = closed` (`notClosed`) and `now ≥ CutoffAt` (defensive; closing
   already requires it).
2. Compute the evaluation (R7, all rows); lock the affected articles in id order, then the location (same lock
   order as the 005 finalizer, so the two cannot deadlock).
3. If the article count or value change differs from the expectation → `409 bookingChanged` with the new
   preview; nothing written (spec Story 6, scenario 6).
4. Insert one `StockMovements` row (type correction, status finalized, reason "Inventur", `InventoryRunId`,
   `EffectiveAt = CutoffAt − 1 tick`, `FinalizedAt = now`), one line per article with a difference
   (`LocationId`, `Quantity` = change, `EnteredAs = NewCount`, `BaseStock` = stock before), one ledger row each
   with the same `EffectiveAt`; the movement's `Created` and `Finalized` history entries.
5. Insert `InventoryBookingLines` for **all** evaluated rows (also those without difference); set
   `Status = booked`, `MovementId`; history `Booked`; commit.

A second booking request gets `412` (stale ETag) or `notClosed`; the filtered unique index on
`StockMovements.InventoryRunId` is the last guard (SC-006).

**Negative stock warning** (clarification Q3): for every article with a negative change `d`, the lowest stock
after the booking is `S(T) + d + min(0, min prefix sum of the deltas effective after T)`, computed with one
windowed query over `StockEntries` of the location and those articles with `EffectiveAt ≥ CutoffAt`. Booking is
allowed; 005's "never below 0" rule is not checked for inventory bookings (spec FR-023).

**Line limit**: 005 limits drafts to 500 lines and 512 KB. A booking may have thousands of lines; the server writes
them directly. "Stornieren" of an inventory booking creates a revert draft with as many lines; for revert drafts
the line limit becomes the original's line count and the save body limit is raised to 4 MB on that endpoint.

**Rationale**: Freezing all rows (not only the differences) lets the booked evaluation show every row unchanged
(FR-025). The expected numbers turn the "recalculated, confirm again" rule into a simple compare.

**Alternatives**: One correction movement per article (rejected: thousands of movements in the list); the 005
finalize path on a server-created draft (rejected: its non-negative check would refuse what Q3 allows).

## R9. Booked and frozen data

**Decision**: `InventoryBookingLines (RunId, ArticleId, ArticleName, ManufacturerNumber, VendorName,
CalculationFactor, UnitValue, ValueBasis, StockBefore, Counted, Change)`; snapshots of names so the booked
evaluation is unchanged by later renames or deletions (FR-025). `Counted` is also the "Bestand neu".

## R10. Scanner input, focus and the scan queue (frontend)

**Decision**:

- `ScanField`: a plain text input (not `type="number"`: manual mode also accepts name text, which then leads to the
  advanced search) with `autoFocus` and `autoComplete="off"`. Enter takes the value, clears the field **at once** and pushes
  `{entryId, input}` onto a queue; the field never waits for the server.
- `useScanQueue`: processes one request at a time, in order; each result triggers its own feedback (R11) and the
  table update; a network failure retries the same `entryId` up to 3 times, then reports an error for that scan
  and continues with the next.
- `useStickyFocus(ref)`: returns focus to the field after a dialog closes, after save/delete, and on `focusout`
  when the new target is `null` or not an interactive element (so clicks into empty space or on text bring
  the scanner input back, while Tab to the checkbox, table and links still works).
- "Automatikmodus" is stored in `localStorage` (`kilian.inventory.autoMode`, read and written inside `try/catch`)
  and toggled with Space on the checkbox or the shortcut Alt+A (announced in the hint text).

**Rationale**: Clearing before the response is what lets a scanner fire scans back to back (SC-002); a single
queue keeps order.

## R11. Audible and visual feedback (FR-012)

**Decision**: Web Audio API tones generated in code, no audio files and no dependency: success = one short
880 Hz sine (120 ms), error = two 220 Hz square pulses (2 × 150 ms). One shared `AudioContext`, created lazily and
resumed on the first key press or click on the page (browsers allow audio after a user gesture; a scanner's
keystrokes count). Visual feedback is the existing `StatusBar` (success/error tone, `role="status"` /
`role="alert"`), with the article name and count; the new row in the table is marked "Neu" as text for 2 s.

**Rationale**: Two synthetic tones are a few lines and work offline; colour and text carry the same
information, so muted devices lose nothing.

**Alternatives**: Audio files (asset handling and caching for two beeps); the Vibration API (not on desktops).

## R12. Advanced search in a dialog

**Decision**: Split `ArticleSearchPage` into `ArticleSearchForm` + `ArticleSearchResults` (feature 004 code).
`useArticleSearch` gets its state from an injected store: the page keeps the URL (`useSearchParams`), the
dialog uses `useState`. The dialog (`ArticleSearchDialog`) shows the same criteria and results with an
"Auswählen" action per row; Enter on a focused row picks it.

**Rationale**: Reuse as the user asked, without duplicating the criteria parsing and validation.

## R13. UI structure

**Decision**: New section folder `frontend/src/sections/inventory/` and route prefix `/inventur`:

| Route | Page |
|---|---|
| `/inventur` | `InventoryRunListPage` (list; Admin: all runs, add button opens `InventoryRunDialog`) |
| `/inventur/:id` | `InventoryCapturePage` ("Erfassung": scan field, Automatikmodus, entries table; read-only when not open) |
| `/inventur/:id/auswertung` | `InventoryEvaluationPage` (toggle, filters, table, summary, close/reopen/book) |

The two run pages share a header (`InventoryRunHeader`: title "Inventur {Lagerort} zum {Stichtag}", status
badge, tabs "Erfassung" / "Auswertung", Admin actions "Bearbeiten", "Schließen"/"Wieder öffnen"). The three-way
toggle is a new `SegmentedControl` component (radio group semantics, arrow keys). Texts are in
[contracts/ui-routes.md](./contracts/ui-routes.md).

## R14. Design guideline additions (1.9.0, amended in the implementing PR)

New sections: 3l "Inventory capture" (scan field always focused, Automatikmodus checkbox, feedback with tone and
status bar, entries table with "Neu" marker and "angepasst" text), 3m "Evaluation table" (column filter row,
`SegmentedControl`, value summary, booked columns), section 5 dialog variants (count dialog, no-match dialog
with "Erweiterte Suche", advanced search dialog, reopen revaluation warning, booking confirmation with
negative-stock list), section 3n "Camera scanner" (button next to scan/lookup fields, full-screen camera view,
continuous and single mode), section 6 two new icons (clipboard-check for the section, camera for the scanner). Close/reopen reuse the
deactivate/reactivate icons and colours.

## R16. "Negativer Bestand" filter (FR-028)

**Decision**: `GET /api/articles?stock=` gains the value `negative` (`ArticleStockFilter.Negative`: total stock
`< 0`), next to `all`, `inStock`, `noStock`; the article list's quick filter offers "Negativer Bestand". The advanced
search keeps its three options (the request named only the list).

**Rationale**: Inventory bookings are the first way to negative stock (clarification Q3); the filter is the same
`HAVING`-style condition on the existing stock sum, no new index.

## R17. Camera scanner (FR-029 – FR-031)

**Decision**:

- **Recognition**: the browser's `BarcodeDetector` (Shape Detection API; Chrome and Edge on Android, ChromeOS,
  macOS) when it supports `ean_13`, `ean_8` and `upc_a`; otherwise the ponyfill `barcode-detector` (npm, same API,
  backed by `zxing-wasm`), **loaded with a dynamic `import()` only when the camera opens**, so the main bundle and
  every user with a hand scanner are unaffected. iOS Safari and Firefox need the ponyfill.
- **Self-hosted WebAssembly**: the ponyfill by default fetches its `.wasm` from a CDN; we bundle it as a Vite asset
  (`?url` import) and point the module's `locateFile` to it, so `connect-src 'self'` stays as is. The CSP gains
  `'wasm-unsafe-eval'` in `script-src` (needed to compile WebAssembly; it does not allow `eval` of strings).
- **Camera**: `navigator.mediaDevices.getUserMedia({ video: { facingMode: "environment" } })` in a full-screen
  `CameraScanDialog` (`<video playsInline muted>`); frames are passed to `detect()` with `requestAnimationFrame`,
  at most ~10 per second. Light switch via `MediaStreamTrack.applyConstraints({ advanced: [{ torch: true }] })`
  where `getCapabilities().torch` exists. The stream's tracks are stopped on close, on unmount and on
  `visibilitychange` to hidden.
- **Permissions**: the header `Permissions-Policy` changes from `camera=()` to `camera=(self)`; the button is shown
  only when `window.isSecureContext && navigator.mediaDevices?.getUserMedia` exist (whether a camera exists is
  known only after `enumerateDevices`, which is checked before showing the button).
- **Modes**: `continuous` (inventory auto mode: stays open; the `StatusBar` gets a stacking order above the camera
  dialog so messages stay visible), `session` (inventory manual mode: closes on a code, the capture page keeps a
  `cameraSession` flag and reopens the dialog after the count dialog saved; a cancel or closing the camera by hand
  ends the session) and `once` (movement editors).
- **Integration**: one component `CameraScanButton` with `onCode(digits)` and the mode above.
  `ScanField` (inventory) and `ArticleLookupField` (005 editors) call their existing Enter handler with the digits,
  so the lookups, dialogs, queue and feedback stay single-sourced. In continuous mode a code is ignored while it
  is still in view, and for 1,5 s after it was accepted (`lastCode`, `lastSeenAt`).
- **Formats**: only `ean_13`, `ean_8`, `upc_a`; the recognisers validate the check digit, other formats are
  ignored.

**Rationale**: Native detection costs nothing where it exists; the ponyfill is the smallest maintained way to the
same API on iOS (a few hundred KB of WebAssembly, fetched only by phones that open the camera). Reusing the
fields' Enter handlers keeps one code path for typed, hand-scanned and camera input.

**Alternatives**: `@zxing/browser` (JavaScript decoder: slower on phones, a different API and larger main-thread
cost); `html5-qrcode` (bundles its own UI, unmaintained); native only (rejected: no iOS support, and iPhones are
the likely phones); a native app (out of scope).

**Tests**: unit tests with a fake detector (`detect()` returning queued codes) for the continuous/once modes, the
1,5 s rule, track stopping and the refusal message; E2E in Chromium with `--use-fake-device-for-media-stream
--use-file-for-fake-video-capture=<barcode.y4m>` (a generated EAN-13 test clip in `frontend/tests/e2e/fixtures/`)
for one inventory and one delivery journey; the iOS path is checked by hand on a phone (quickstart).

## R15. Tests and checks

- **Unit (backend)**: cutoff computation (CET/CEST, end of year), default valuation and adjusted flag, revaluation
  selection, evaluation filters/view/totals, booking deltas, lowest-stock computation.
- **Integration (backend, real SQL Server)**: permission matrix (User sees only open runs, 404 for others);
  run lifecycle (one unbooked run per location, date after last booked, lock after first entry, close before
  cutoff refused); scans (unknown/invalid EAN, deactivated article, idempotent retry, closed run refused);
  entries CRUD with ETags; remember valuation with stale `articleEtag` (412); revaluation on article update and
  on reopen; evaluation with movements after the cutoff; booking (exactly once under parallel requests,
  `bookingChanged`, negative warning, frozen result, ledger at cutoff); movement list/article movements ordered
  by `EffectiveAt`; migration back-fill.
- **Component (frontend, Vitest + Testing Library + `vitest-axe`)**: scan queue order and retry, focus return,
  tones (mocked `AudioContext`), count dialog keyboard flow, advanced search dialog, entries table, evaluation
  toggle/filters, booking and reopen dialogs.
- **E2E (Playwright against the image, 360 and 1280 px)**: one journey per user story; Story 2 types 30 EANs with
  `keyboard.type` + Enter without waits and checks 30 rows in order. The time-dependent stories use runs dated in
  the past, so no clock control is needed.
- **Camera and negative filter**: see R16 and R17; the negative filter gets an integration test (total < 0 after a
  booking with a later transfer) and a component test.
- **Performance run before merge**: seeded 5.000 articles, 2.000 with stock at one location, 5.000 entries:
  scan p95 < 0,5 s, evaluation p95 < 2 s.
