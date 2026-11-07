# Implementation Plan: Inventory Count (Inventur)

**Branch**: `claude/inventur-inventory-management-96ba2d` | **Date**: 2026-11-07 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/006-inventur/spec.md`

## Summary

The shop counts a location ("Inventur") and books the differences into stock as of the end of the inventory day.
A new main section "Inventur" lists inventory runs (Admins: all; Users: open ones). In an open run, people scan
EANs: in "Automatikmodus" every scan adds one piece with the default valuation, with tone and status bar feedback;
otherwise a dialog takes count and valuation ("Bewertung merken" stores it on the article and revalues open runs).
The evaluation compares counted quantities with the stock at {Stichtag} 23:59:59. After the day has passed an Admin
closes the run and books the differences as one back-dated "Inventur" correction; the booked result is frozen.
On phones, the inventory EAN field and the 005 movement editors' search field get a camera scanner, and the
article list gets the stock filter "Negativer Bestand".

How:

- **Storage**: new tables `InventoryRuns`, `InventoryEntries`, `InventoryBookingLines`; `Articles.Valuation`;
  stock gets an effective time (`StockEntries.EffectiveAt`, `StockMovements.EffectiveAt`, `InventoryRunId`); fixed
  reason "Inventur" (`FixedKind = 5`) seeded. One additive migration (R3, R4, R6, R9).
- **API**: `/api/inventory-runs` (list, create, read, change, delete, close, reopen with revaluation preview,
  evaluation, booking preview, book), `…/scans` (auto mode, one request per scan), `…/lookup`, `…/entries`
  (CRUD, client ids for idempotency). Articles gain `valuation`; movement refs gain `effectiveAt` and
  `inventoryRun` (R5–R9).
- **Rules under races**: one unbooked run per location (filtered unique index) and ordered dates under a location
  lock (R4); booking locks run, articles, location in the 005 finalizer's order, compares expected numbers and
  happens once (R8).
- **UI**: `sections/inventory/` with list, capture and evaluation pages; scan queue, sticky focus, Web Audio
  tones; advanced search refactored into a reusable form for a dialog; a new `SegmentedControl`. Design
  guidelines 1.9.0 (R10–R14).
- **Camera scanner**: native `BarcodeDetector` where available, otherwise the lazily loaded ponyfill
  `barcode-detector` (zxing-wasm, self-hosted `.wasm`); one `CameraScanButton` feeding the fields' existing Enter
  handlers; CSP `'wasm-unsafe-eval'`, `Permissions-Policy: camera=(self)` (R17). The only new dependency.
- **Negative stock filter**: `stock=negative` on the article list (R16).
- **Cost**: no new Azure resource, €0/month (Constitution Check V).

Decisions and rejected alternatives are in [research.md](./research.md).

## Technical Context

- **Language/Version**: C# on .NET 10 (LTS); TypeScript 5.9 (strict), Node.js 24. Unchanged.
- **Primary Dependencies**: Backend none new: ASP.NET Core 10 minimal APIs, EF Core 10 (SqlServer),
  OpenTelemetry; `TimeZoneInfo` with the image's tzdata. Frontend: React 19, React Router, the existing API
  client; browser built-ins Web Audio API, `getUserMedia`, `BarcodeDetector`; **new**: `barcode-detector`
  (ponyfill on `zxing-wasm`, dynamically imported, exact version pinned in `package-lock.json`, R17).
- **Storage**: Azure SQL Database (existing). Three new tables, three new columns on existing tables, one
  replaced index, one seed row; `HistoryEntries` gains the entity type `InventoryRun` and the events `Closed`,
  `Reopened`, `Booked` ([data-model.md](./data-model.md)).
- **Testing**: as in 005: xUnit unit and integration tests against a real SQL Server (`KILIAN_TEST_SQL`),
  including parallel booking and scan-retry tests; Vitest + Testing Library + `vitest-axe` (mocked
  `AudioContext`, fake timers); Playwright + axe E2E against the container image; a seeded performance run
  before merge (R15).
- **Target Platform**: unchanged (Linux container on Azure Container Apps; browsers from 360 px; barcode
  scanners in keyboard-wedge mode, digits followed by Enter).
- **Project Type**: Web application (one deployable: ASP.NET Core host serving SPA and API, with database).
- **Performance Goals**: SC-001 scan feedback < 0,5 s (p95) at 5.000 articles (one request, EAN seek + insert,
  R5); SC-002 100 scans at 2 s intervals without loss (client queue, idempotent ids); SC-007 evaluation of 2.000
  articles / 5.000 entries < 2 s (p95) (three grouped queries, in-memory filter, R7).
- **Constraints**:
  - Constitution "Concurrency": `If-Match` on entry changes and deletes, run changes, delete, close, reopen and
    book; `articleEtag` for "Bewertung merken" (it changes the article); 412/428 with the German conflict message.
  - Exactly-once entries (client ids) and exactly-once booking; booked runs immutable (SC-006).
  - Stock at the Stichzeitpunkt includes exactly the movements effective before the end of that day in
    `Europe/Vienna` (SC-004, R2, R3).
  - WCAG 2.1 AA, keyboard-only and scanner-only use, German UI, English API and data names, 360 px, design
    guidelines (FR-013, FR-026).
  - Dev database Azure SQL Basic (5 DTU): stock sums by location use the covering index with `EffectiveAt`.
- **Scale/Scope**: 2–5 locations, 1–3 runs per year per location, up to ~5.000 entries and ~2.000 evaluated
  articles per run, a few people scanning at once. 3 new routes, 18 new API operations, 5 changed operations
  (`getArticle`, `createArticle`, `updateArticle`, `listArticles` with `stock=negative`, movement refs in
  `listStockMovements` / `listArticleStockMovements`); two changed security headers.
- **Camera**: SC-009 recognition < 1 s for 95 % of EAN-13 on a mid-range phone (native detector or WebAssembly,
  ~10 frames per second, R17).

No open "NEEDS CLARIFICATION" items remain; see [research.md](./research.md).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.* Checked against constitution
1.2.0 and [design-guidelines.md](../../.specify/memory/design-guidelines.md) 1.8.0.

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Every story starts with failing tests: unit (cutoff, valuation defaults, revaluation, evaluation filters, booking deltas, lowest stock), integration per endpoint against SQL Server, component + axe per page and dialog, one E2E journey per story at 360 and 1280 px (R15).</li><li>Race tests: parallel booking, scan retries with the same id, revaluation during a scan, run creation at one location.</li><li>Stock at the cutoff asserted against hand-computed sums including movements after it.</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>No new project or layer; one new frontend dependency (`barcode-detector`), justified in Complexity Tracking and loaded only when the camera opens; handlers use the `DbContext` like 005.</li><li>The camera feeds the fields' existing Enter handlers instead of a second lookup path (R17).</li><li>The booking reuses the correction movement and ledger; only an effective time is added (R3).</li><li>Evaluation filtered in memory instead of a composed SQL query (R7); tones synthesised instead of audio assets (R11); advanced search reused, not rebuilt (R12).</li><li>No export, no per-entry history, no scan statistics (spec assumptions).</li></ul> | ✅ |
| **III. Observability** | <ul><li>Structured logs per action (`InventoryRun {Id} {Event}`, `EntryCount`, `ArticleCount`, refusal `Code`); scans log only id and outcome (`matched`, `noArticle`, `invalidEan`), never EANs or names.</li><li>Booking duration and size visible in request traces; client scan failures reported through the existing error reporting with route and correlation id.</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>Four new permissions, deny by default; Users see open runs only (404 otherwise), all run management Admin-only (R1).</li><li>Camera: images are processed only in the browser and never sent or stored; the stream stops when the view closes or the page is hidden. Headers: `Permissions-Policy: camera=(self)` (still no microphone or location), CSP `script-src 'self' 'wasm-unsafe-eval'` (WebAssembly compile only, no string `eval`); the `.wasm` is self-hosted, so no new origin in the CSP. The new dependency is covered by `npm audit` and Dependabot.</li><li>All input validated server-side: dates, ids, quantities (8,3, > 0), valuations (7,2, ≥ 0), EAN input length, query filters and pages, body ≤ 16 KB.</li><li>Personal data unchanged in kind: actor id and display name in run history and entry stamps (shown to both roles on entries, like movement drafts).</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>No new Azure resource; €0/month. Cost driver is database size: ~5.000 entries and ~2.000 booking lines per run per year, well below 1 MB each.</li><li>One request per scan; entries paged by 25; evaluation bounded by the location's articles and paged by 50; revaluation is one set-based update; no N+1.</li></ul> | ✅ |
| **UI Design Guidelines** (1.8.0) | <ul><li>List page (3), server-paged table (3d), details-style run header with status badge (3h), status bar (4), dialogs (5), icons (6), German texts (7), accessibility (8).</li><li>Close/reopen use the existing deactivate/reactivate icons and colours (spec).</li><li>Additions in the implementing PR (R14): capture page, evaluation table with column filters, `SegmentedControl`, dialog variants, section icon. No deviation.</li></ul> | ✅ |
| **Platform constraints** | <ul><li>React + TS strict; .NET 10, nullable, warnings as errors.</li><li>OpenAPI generated and checked against [contracts/openapi.yaml](./contracts/openapi.yaml), merged with 001–005 by the contract test (later feature wins for `Permission`, `MovementRef`, `MovementReason` `FixedKind`, `ArticleInput`, `ArticleDetails`, `HistoryEvent`, `HistoryChange`); TS types regenerated.</li><li>Concurrency per constitution (rowversion ETags, `If-Match`, 412/428).</li><li>No new datastore, language or Azure service category.</li></ul> | ✅ |
| **Workflow gates** | <ul><li>Short-lived branch via PR; all suites including E2E against the locally built image green before the PR (CLAUDE.md).</li><li>CI and Bicep unchanged; app setting `Shop__TimeZone` defaults in code, no IaC change needed.</li><li>Migration additive (new tables, nullable columns, a column with default, index replaced): the 005 image still runs on the new schema, so rollback by image works.</li></ul> | ✅ |

**Post-design re-check (after Phase 1)**: [data-model.md](./data-model.md), [contracts/](./contracts/) and
[quickstart.md](./quickstart.md) add nothing beyond the above. Every changing operation requires `If-Match` except
the creations (`createInventoryRun`, `scanInventoryEntry`, `createInventoryEntry`, which are idempotent by client
id); every endpoint names its permission; lists are bounded (entries 25, evaluation 50 per page, runs ≤ a few
hundred); exactly-once booking rests on the run lock plus the unique filtered index on
`StockMovements.InventoryRunId`. **All gates pass.**

## Project Structure

### Documentation (this feature)

```text
specs/006-inventur/
├── spec.md
├── plan.md              # this file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/
│   ├── openapi.yaml     # inventory endpoints; redefined article, movement and history schemas
│   └── ui-routes.md     # routes, pages, dialogs, keyboard, German texts
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

New and changed paths only; everything else is as in [005's plan](../005-stockkeeping/plan.md#project-structure).

```text
.specify/memory/design-guidelines.md   # 1.9.0: capture page, evaluation table, SegmentedControl, dialogs, icon (R14)
backend/src/Kilian.Api/
├── Program.cs                         # + MapInventory(); ShopClock registration
├── Auth/Permissions.cs                # + 4 permissions (R1)
├── Hosting/ShopClock.cs               # Shop:TimeZone, cutoff for a date, "has passed" (R2)
├── Data/
│   ├── KilianDbContext.cs             # + 3 tables, columns, indexes, CHECKs, seed of "Inventur"
│   └── Migrations/                    # + AddInventory (generated, additive, back-fills EffectiveAt)
├── History/HistoryEntry.cs            # + InventoryRun = 8; HistoryEvent Closed, Reopened, Booked
├── MovementReasons/                   # FixedKind.Inventory = 5
├── Stock/                             # EffectiveAt on finalize; list/article movements by EffectiveAt;
│                                      # MovementRef + effectiveAt, inventoryRun; revert line limit (R8)
├── Hosting/SecurityHeaders.cs         # CSP + 'wasm-unsafe-eval'; Permissions-Policy camera=(self) (R17)
├── Articles/                          # + Valuation in entity, input, details, history; revaluation on update (R6);
│                                      # ArticleQuery: stock=negative (R16)
└── Inventory/
    ├── InventoryRun.cs, InventoryEntry.cs, InventoryBookingLine.cs
    ├── InventoryRunEndpoints.cs       # list, create, read, change, delete, close, reopen, history
    ├── InventoryEntryEndpoints.cs     # scans, lookup, entries CRUD
    ├── Valuation.cs                   # default, adjusted flag, revaluation (R6)
    ├── InventoryEvaluation.cs         # rows, filters, view, totals (R7)
    ├── InventoryBooking.cs            # preview, lowest stock, locked booking (R8)
    ├── InventoryResponses.cs, InventoryQuery.cs
    └── InventoryLog.cs
backend/tests/
├── Kilian.Api.UnitTests/Inventory/            # ShopClock, Valuation, InventoryEvaluation, booking deltas, lowest stock
└── Kilian.Api.IntegrationTests/Inventory/     # auth matrix, runs, scans, entries, revaluation, evaluation, booking, races
    (+ Stock/ EffectiveAt ordering and migration back-fill; Articles/ valuation field and revaluation)
frontend/src/
├── api/schema.d.ts                    # regenerated
├── i18n/de.ts                         # + inventory.*, articles valuation, nav.inventory
├── routes.tsx                         # + /inventur, /inventur/:id, /inventur/:id/auswertung
├── shell/sections.ts                  # + section "Inventur"
├── components/
│   ├── SegmentedControl.tsx (+ .module.css)   # radio group, arrow keys (R13)
│   ├── camera/                        # CameraScanButton, CameraScanDialog (+ .module.css), useCameraStream,
│   │                                  # loadDetector.ts (native or dynamic import of the ponyfill, self-hosted wasm) (R17)
│   └── Icons.tsx                      # + clipboard-check, camera
└── sections/
    ├── articles/                      # ArticleSearchForm/Results/Dialog split from ArticleSearchPage (R12);
    │                                  # form + details: "Bewertung"
    │                                  # list filter "Negativer Bestand" (R16)
    ├── stock/movementName.ts          # inventory corrections named by effectiveAt
    ├── stock/ArticleLookupField.tsx   # + CameraScanButton (single mode) (R17)
    └── inventory/
        ├── InventoryRunListPage.tsx (+ .module.css), InventoryRunDialog.tsx
        ├── InventoryRunHeader.tsx (+ .module.css)
        ├── InventoryCapturePage.tsx (+ .module.css)
        ├── ScanField.tsx, CountDialog.tsx, NoMatchDialog.tsx, EntryTable.tsx
        ├── InventoryEvaluationPage.tsx (+ .module.css), EvaluationFilters.tsx
        ├── ReopenDialog.tsx, BookingDialog.tsx
        ├── useScanQueue.ts, useStickyFocus.ts, useAutoMode.ts, feedbackTones.ts
        ├── useInventoryRun.ts, useEntries.ts, useEvaluation.ts, evaluationQuery.ts
        └── inventoryTexts.ts, types.ts
frontend/tests/
├── unit/inventory/                    # queue, focus, tones, dialogs, pages, axe
├── unit/camera/                       # fake detector: single/continuous, 1,5 s rule, track stop, refusal
├── unit/articles/                     # search dialog, valuation field, negative stock filter
└── e2e/
    ├── inventory-us{1..7}-*.spec.ts   # one journey per user story, 360 and 1280 px
    └── fixtures/ean13.y4m             # fake camera clip for the camera journeys (R17)
```

**Structure Decision**: Same two source roots, one image. Inventory is one feature folder in the API
(`Inventory/`) and one section folder in the frontend (`sections/inventory/`), routed as its own main section.
Stock and article changes stay in their existing folders. No infrastructure change.

## Complexity Tracking

| Choice | Why needed | Simpler alternative rejected because |
|---|---|---|
| `EffectiveAt` copied onto `StockEntries` (R3) | Stock at a past moment must be one index range per location (SC-004, SC-007) | Joining every ledger row with its movement turns each evaluation into a join over the whole ledger |
| Frozen `InventoryBookingLines` with name snapshots (R9) | A booked run must show its result unchanged forever (FR-025) | Recomputing from the ledger changes with later renames, revaluations and deletions |
| New dependency `barcode-detector` (R17) | Camera scanning on iPhones and Firefox, where the browser has no `BarcodeDetector` (FR-029) | Native-only leaves iOS without a camera scanner; a hand-written decoder is far more code than the dependency; it is dynamically imported, so nobody without the camera loads it |
| CSP `'wasm-unsafe-eval'` (R17) | The ponyfill decodes in WebAssembly, which the CSP must allow to compile | Without it the fallback cannot run; `'unsafe-eval'` would also allow string `eval` and is not needed |
| Client-created entry ids (R5) | Scans must be saved exactly once even when a response is lost (FR-009, SC-002) | Server ids make a retried scan a second entry |
