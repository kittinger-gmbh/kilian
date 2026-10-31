# Implementation Plan: Stockkeeping (Lagerhaltung)

**Branch**: `claude/stockkeeping-feature-spec-f34c45` | **Date**: 2026-10-31 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/005-stockkeeping/spec.md`

## Summary

The shop records how many pieces of each article are at each location. Admins maintain two new master data
kinds in the "Admin" section, "Lagerorte" and "Bewegungsgründe" (with four fixed reasons: Einkauf, Verkauf,
Umlagerung, Storno). Users and Admins enter stock movements from four new tiles on the start page:
deliveries from a vendor into one or more locations, transfers between two locations, and corrections with
an Admin-defined reason. Movements are shared drafts, saved automatically and finalized explicitly; a
finalized movement is undone by a "Storno" correction. "Lagerbewegungen" lists open drafts above finalized
movements. Articles show their stock per location, and the article list and search gain a stock column and
stock filters.

How:

- **Storage**: new tables in the existing Azure SQL database: `StockLocations`, `MovementReasons` (fixed
  reasons seeded by the migration), `StockMovements`, `StockMovementLocations`, `StockMovementLines`,
  `StockMovementLineCounts` and the immutable ledger `StockEntries`; stock is the sum of the ledger, read
  through covering indexes. One additive migration (R2, R3, R5).
- **API**: master data endpoints shaped like vendors; `/api/stock-movements` with create, whole-draft save
  (`PUT`, `If-Match`, server-side diff), finalize, discard, revert, list (two sections) and open count;
  `/api/articles/lookup` for the scanner path; `getArticle` and `listArticles` gain stock (R4–R11).
- **Rules under races**: finalizing locks the movement, the involved articles and locations (ascending
  id) in one transaction; the non-negative rule and the transfer limit are
  checked there (R6). One revert per movement by a unique filtered index (R7).
- **History**: one entry per editing pause, by merging saves of the same person within 60 s into their open
  entry (R8). Stamps stored on the movement for the list.
- **UI**: Start section gets sidebar links and tiles; one movement editor page per type with lookup field,
  lines table, autosave status and sticky action bar; list and details pages; two admin lists. New
  patterns go into the design guidelines 1.6.0 (R12, R13). No new dependency.
- **Cost**: no new Azure resource, €0/month at the current tier (see Constitution Check V).

Decisions and rejected alternatives are in [research.md](./research.md).

## Technical Context

- **Language/Version**: C# on .NET 10 (LTS); TypeScript 5.9 (strict), Node.js 24. Unchanged.
- **Primary Dependencies**: none new. Backend: ASP.NET Core 10 minimal APIs, EF Core 10 (SqlServer),
  OpenTelemetry. Frontend: React 19, React Router 8, the existing API client.
- **Storage**: Azure SQL Database (existing). Seven new tables, `HistoryEntries` gains three entity types and
  the `Finalized` event ([data-model.md](./data-model.md)).
- **Testing**: as in 004. xUnit unit and integration tests against a real SQL Server (`KILIAN_TEST_SQL`),
  including parallel finalize, deactivate and revert races; Vitest + Testing Library + `vitest-axe` (fake
  timers for autosave); Playwright + axe E2E against the container image; a seeded performance run before
  merge (R14).
- **Target Platform**: unchanged (Linux container on Azure Container Apps; browsers from 360 px wide;
  barcode scanners in keyboard-wedge mode, which type digits followed by Enter).
- **Project Type**: Web application (one deployable: ASP.NET Core host serving SPA and API, with database).
- **Performance Goals**: SC-001 scan to focused count < 1 s (p95) at 5.000 articles (one PK seek, R10);
  SC-003 a change stored within 2 s (debounce 700 ms, maximum wait 1,5 s, R4); SC-007 movement list and
  article list with stock column/filter < 1 s (p95) at 5.000 articles and 10.000 movements (R5, R11).
- **Constraints**:
  - Constitution "Concurrency": `If-Match` on every save, finalize, discard and master data change;
    412/428; German conflict message with the current state.
  - Stock never below 0 through transfers or corrections, also under simultaneous finalizations (FR-016,
    SC-005); drafts never affect stock (FR-012).
  - Exactly-once finalize; at most one revert per movement.
  - WCAG 2.1 AA, German UI, English API and data names, 360 px, design guidelines (FR-039).
  - The dev database is Azure SQL Basic (5 DTU, 2 GB): autosave writes only the diff; stock sums use
    covering indexes on `StockEntries`.
- **Scale/Scope**: about 5.000 articles, 2–5 locations, ~5 Admin-created reasons (plus the 4 fixed), ~10.000
  movements (~150.000 ledger rows), a few simultaneous users. 9 new routes (3 editors, list, movement page, 4 admin), 24 new API
  operations, 2 changed article operations, 2 changed refusals (article and vendor delete).

No open "NEEDS CLARIFICATION" items remain; all were resolved in [research.md](./research.md).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.* Checked against constitution
1.2.0 and [design-guidelines.md](../../.specify/memory/design-guidelines.md) 1.5.0.

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Every story starts with failing tests: unit (document validation, ledger deltas, revert lines, history coalescing, lookup classification), integration per endpoint against real SQL Server, component + axe per screen and dialog, one E2E journey per user story at 360 and 1280 px.</li><li>Explicit race tests: parallel transfers from one source, finalize vs. location deactivation, double finalize, parallel reverts (R14).</li><li>Stock sums are asserted after every finalize test.</li><li>Timing goals checked by a seeded run, not by timing tests in CI.</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>No new project, layer or dependency; `DbContext` from endpoint handlers as for the other kinds.</li><li>One movement table for all three types; whole-draft save instead of per-line endpoints (R4); revert reuses the correction type (R7); decimal confirmation is client-only (R9).</li><li>No reservations, no units, no booking date, no per-article movement view (spec assumptions).</li><li>Stock is the sum of one ledger table, without a balance table, at the expected volume (R5); the stored stamps are justified below.</li></ul> | ✅ (justified) |
| **III. Observability** | <ul><li>Structured logs per action (`StockMovement {Id} {Number} {Event}`, `Type`, `LineCount`, refusal `Code`); no names in logs.</li><li>Finalize duration and refusal codes visible in request traces; slow lookups visible as SQL dependencies in Azure Monitor.</li><li>Client autosave failures reported through the existing error reporting with route and correlation id.</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>Six new permissions, deny by default; master data changes Admin-only, movements both roles (R1).</li><li>All input validated server-side: names, quantities (range, three decimals), ids, line limits (500), body ≤ 512 KB, query parameters; `returnTo` restricted to movement routes (no open redirect).</li><li>Personal data unchanged in kind: actor `oid` and display name in history and in the movement stamps; names shown to Users for movements (documented purpose: shared drafts show who started and changed them). Stored stamps are covered by the same deletion process as history entries.</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>No new Azure resource; estimated added cost €0/month. Cost driver is database size: ~150.000 ledger rows ≈ 10 MB, lines and counts of the same order, far inside the 2 GB of the Basic tier.</li><li>Autosave debounced and diffed (no write storms); list and lookup are single requests with bounded results; stock sums and filters read covering indexes on the ledger; no N+1 (location names per page in one query).</li></ul> | ✅ |
| **UI Design Guidelines** (1.5.0) | <ul><li>Admin lists, details pages, history, tiles, status bar, confirmations, texts and accessibility per sections 1–8; article list additions per 3d.</li><li>Additions, amended in the implementing PR (R13): start page tiles (3c), movement editor (new 3h), lookup preview and decimal/finalize dialogs (5), quantity format (2).</li><li>No deviation.</li></ul> | ✅ |
| **Platform constraints** | <ul><li>React + TS strict; .NET 10, nullable, warnings as errors.</li><li>OpenAPI generated and checked against [contracts/openapi.yaml](./contracts/openapi.yaml), merged with 001–004 by the contract test (later feature wins for `Article`, `ArticleDetails`, `ArticlePage`, `ArticleRefusal`, `MasterDataRefusal`, `HistoryEvent`, `HistoryEntry`, `HistoryChange`, `Permission`); TS types regenerated.</li><li>Concurrency per constitution: rowversion ETags, `If-Match`, 412/428.</li><li>No new datastore, language or Azure service category.</li></ul> | ✅ |
| **Workflow gates** | <ul><li>Short-lived branch via PR; all suites (incl. E2E against the locally built image) green locally before the PR (CLAUDE.md).</li><li>CI and Bicep unchanged.</li><li>Migration is additive (new tables, seed rows): the 004 image still runs against the new schema, so rollback by image works.</li></ul> | ✅ |

**Post-design re-check (after Phase 1)**: [data-model.md](./data-model.md), [contracts/](./contracts/)
and [quickstart.md](./quickstart.md) add nothing beyond the above. Every changing operation requires
`If-Match` except the creations (`createStockLocation`, `createMovementReason`, `createStockMovement`, `revertStockMovement`); every endpoint names its
permission; list and lookup results are bounded (50 per page, 200 drafts, 50 lookup matches); the
non-negative rule rests on the finalize transaction that locks the affected articles; references rest on
FKs (`NO ACTION`, except the line's article with `SET NULL`), all covered by integration tests.
**All gates pass.**

## Project Structure

### Documentation (this feature)

```text
specs/005-stockkeeping/
├── spec.md
├── plan.md              # this file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/
│   ├── openapi.yaml     # stock endpoints; extended article and vendor schemas (merged with 001–004)
│   └── ui-routes.md     # routes, editors, list, admin pages, German texts
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

New and changed paths only; everything else is as in [004's plan](../004-article-management/plan.md#project-structure).

```text
.specify/memory/design-guidelines.md   # 1.6.0: start tiles, movement editor, dialogs, quantity format (R13)
backend/src/Kilian.Api/
├── Program.cs                         # + MapStockLocations(), MapMovementReasons(), MapStockMovements()
├── Auth/Permissions.cs                # + 6 permissions; view/edit of movements and view of master data in UserGrants
├── Data/
│   ├── KilianDbContext.cs             # + 7 tables, indexes, CHECKs, seed of fixed reasons
│   └── Migrations/                    # + AddStockkeeping (generated, additive)
├── History/HistoryEntry.cs            # + StockLocation = 5, MovementReason = 6, StockMovement = 7; HistoryEvent.Finalized
├── StockLocations/                    # entity, input, response, history, endpoints (vendor shape, + hasStock)
├── MovementReasons/                   # entity (+ FixedKind), input, response, history, endpoints (+ fixedReason)
├── Stock/
│   ├── StockMovement.cs, StockMovementLine.cs, StockMovementLocation.cs, StockMovementLineCount.cs
│   ├── StockEntry.cs
│   ├── Quantity.cs                    # parse/limits (8,3), sign rules per type
│   ├── MovementDocument.cs            # create/save body, validation, diff against the stored draft
│   ├── MovementLedger.cs              # deltas per type; revert lines from ledger rows
│   ├── MovementFinalizer.cs           # locked transaction of research R6
│   ├── MovementHistory.cs             # tracked fields, line changes, coalescing window
│   ├── MovementQuery.cs, MovementPage.cs, MovementResponse.cs
│   ├── ArticleLookup.cs               # GET /api/articles/lookup
│   └── StockMovementEndpoints.cs
├── Articles/                          # + stock in read and list (stock, stockLocationId); delete → 409 hasStockMovements
└── Vendors/                           # delete → 409 inUse when deliveries refer to the vendor
backend/tests/
├── Kilian.Api.UnitTests/Stock/                    # Quantity, MovementDocument, MovementLedger, MovementHistory, lookup input
└── Kilian.Api.IntegrationTests/
    ├── StockLocations/, MovementReasons/          # auth matrix, CRUD, unique names, fixed reasons, hasStock, inUse
    └── Stock/                                     # create/save/412, finalize per type, stock sums, races, revert, list, lookup
        (+ Articles/ stock read, list filters, delete refusal; Vendors/ delete refusal)
frontend/src/
├── api/schema.d.ts                    # regenerated
├── i18n/de.ts                         # + stock.*, stockLocations.*, movementReasons.*, start tiles
├── routes.tsx                         # + 5 start routes, 4 admin routes
├── shell/sections.ts                  # + 4 Start links, + 2 Admin links
├── components/
│   ├── IndexTile.tsx (+ .module.css)  # moved from AdminPage (used by start and admin)
│   └── Icons.tsx                      # + package, arrows left-right, sliders, list, map pin, bookmark
└── sections/
    ├── start/StartPage.tsx            # welcome + tiles (+ open count)
    ├── admin/AdminPage.tsx            # + 2 tiles
    ├── admin/stockLocations/          # list, form dialog, details, confirm texts, history labels
    ├── admin/movementReasons/         # same, + "Fest" badge, no actions for fixed reasons
    ├── articles/                      # list/search: "Bestand" column and filters; details: "Bestand" block;
    │                                  # form: presets and returnTo (research R10)
    └── stock/
        ├── MovementEditorPage.tsx (+ .module.css)  # start or load; type header; lines; action bar
        ├── DeliveryHeader.tsx, TransferHeader.tsx, CorrectionHeader.tsx
        ├── MovementLines.tsx (+ .module.css)
        ├── ArticleLookupField.tsx, LookupPreviewDialog.tsx, CreateArticlePrompt.tsx
        ├── FinalizeDialog.tsx, StockRefusalDialog.tsx
        ├── MovementListPage.tsx, MovementDetailsPage.tsx
        ├── useAutosave.ts, useDecimalConfirm.ts, useMovement.ts
        ├── movementDocument.ts        # editor state ⇄ save body, client validation
        ├── movementHistory.ts, formatQuantity.ts, movementTexts.ts
        └── types.ts
frontend/tests/
├── unit/stock/                        # autosave, decimal confirm, lookup flows, editors, list, details, axe
├── unit/admin/{stockLocations,movementReasons}/
├── unit/articles/                     # stock column, filters, details block, form presets
└── e2e/stock-us{1..7}-*.spec.ts       # one journey per user story, 360 and 1280 px
```

**Structure Decision**: Same two source roots, one image. Master data kinds are feature folders like the
existing ones; movements are one feature folder (`Stock/`) in the API and one section folder
(`sections/stock/`) in the frontend, routed under the Start section. No infrastructure change.

## Complexity Tracking

| Choice | Why needed | Simpler alternative rejected because |
|---|---|---|
| Stamps stored on `StockMovements` (R8) | The list shows date and who started/last changed for every draft and 50 finalized rows per request | Reading stamps from `HistoryEntries` as in 002–004 is one query per row (N+1) |
| Open-entry merge in `HistoryEntries` (R8) | Clarification: one history entry per editing pause with complete old/new values | One entry per autosave was rejected by the clarification; a deferred flush needs a timer or leaves the history incomplete |
| Finalize transaction that locks the affected articles (R6) | No transfer or correction may take more than is there, even when two are finalized at once (FR-016, SC-005) | A plain read-then-write lets two finalizations both see the old stock |
