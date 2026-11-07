---

description: "Task list for the inventory count (Inventur)"
---

# Tasks: Inventory Count (Inventur)

**Input**: Design documents from `/specs/006-inventur/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/openapi.yaml](./contracts/openapi.yaml), [contracts/ui-routes.md](./contracts/ui-routes.md), [quickstart.md](./quickstart.md)

**Tests**: INCLUDED. Constitution Principle I (Test-First) and the plan require failing tests before implementation: backend unit tests, integration tests against a real SQL Server (including race tests), frontend component tests with axe, and one E2E journey per story.

**Organization**: Grouped by user story (US1–US7 of the spec). Paths are relative to the repository root.

## Format: `- [ ] [ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: US1–US7 (user story phases only)
- **Model**: the most cost-effective model for each task (rule in `CLAUDE.md`, "Model choice for tasks"). **Haiku is the default. Opus is never used.**
  - **Haiku**: everything fully specified by this file and the design documents with an existing file to copy the pattern from: unit tests, permission matrices, entities, input/response records, texts, list columns, pure helpers, dialogs built from `ConfirmDialog`/`FormDialog`, E2E journeys modelled on an existing spec, docs, running the test suites.
  - **Sonnet**: only where Haiku is likely to fail and a retry costs more than Sonnet: the EF model and migration with back-fill (T013, T014), the effective-time change of the 005 stock code (T015), the scan queue and sticky focus (T035), the capture page (T036), entry saves with "Bewertung merken" and revaluation (T042), the evaluation computation (T055), the booking transaction (T069), the reopen transaction (T070), the race tests (T066, T088), new UI patterns (`SegmentedControl` T057, evaluation page T058, camera scanner T080, T081).
  - **Escalation**: if a Haiku task fails twice (tests stay red, or the result contradicts the design documents), rerun it with Sonnet. If a task fails twice on Sonnet, stop work on it, leave it unchecked and ask the maintainer with a short summary (what was tried, which tests fail, the suspected cause); independent tasks may continue. Never switch to Opus. Record every escalation in the PR description.

## Rules for every task

- Follow `CLAUDE.md`: **install nothing on the host**; run .NET, Node, `dotnet ef`, Playwright, Python and SQL Server in Podman (`--rm`, named volumes). Backend tests need `KILIAN_TEST_SQL` pointing at the `kilian-sql` container (on Apple silicon without Rosetta use `mcr.microsoft.com/azure-sql-edge:latest`). Check `git status` afterwards; never commit `bin/`, `obj/`, `node_modules/` or `dist/`.
- API names, stored data and identifiers are English; all UI text is German and lives in `frontend/src/i18n/de.ts` (FR-026). Errors are codes, never prose. German wording in [contracts/ui-routes.md](./contracts/ui-routes.md) is binding.
- UI work follows `.specify/memory/design-guidelines.md`; the vendor page is the reference implementation; reuse `frontend/src/components/` (`RowActionButton`, `StatusBar`, `Icons`, `ConfirmDialog`, `FormDialog`, `HistoryList`, `BackLink`, `ListToolbar`, `DetailsParts`, `FilterControls`, `SearchableSelect`, `decimal`, `formatStamp`, `useDetails`), `frontend/src/sections/articles/Pagination.tsx`, `formatEuro.ts` and `frontend/src/sections/stock/formatQuantity.ts`, `useDecimalConfirm.tsx` before writing anything new. Close/reopen use the existing deactivate/reactivate icons and colours.
- Backend code follows `backend/src/Kilian.Api/Stock/` and `Articles/` (minimal API handlers, `Preconditions`, `ETags`, `JsonBody`, `SqlErrors`, `RowLocks` (`LockAsync`, `LockIdsAsync`), `HistoryEndpoints`, `CurrentUser`, `TimeProvider`, structured logs `"{Kind} {Id} {Event}"` with `Code` on refusals, no names or EANs in logs).
- Tests are written first and MUST fail for the right reason before the implementation task starts.
- Shared files touched by several stories (`backend/src/Kilian.Api/Program.cs`, `backend/src/Kilian.Api/Auth/Permissions.cs`, `backend/src/Kilian.Api/Data/KilianDbContext.cs`, `backend/src/Kilian.Api/Inventory/InventoryRunEndpoints.cs`, `backend/src/Kilian.Api/Inventory/InventoryEntryEndpoints.cs`, `backend/src/Kilian.Api/Articles/ArticleEndpoints.cs`, `backend/src/Kilian.Api/openapi.json`, `frontend/src/api/schema.d.ts`, `frontend/src/routes.tsx`, `frontend/src/shell/sections.ts`, `frontend/src/i18n/de.ts`, `frontend/src/sections/inventory/InventoryCapturePage.tsx`, `frontend/src/sections/inventory/InventoryEvaluationPage.tsx`): only one task at a time may edit them, even across stories running in parallel.
- After any change to an API shape: regenerate `backend/src/Kilian.Api/openapi.json` by building the API, then `npm run api:generate` and `npm run api:check` in the Node container (task T024 describes the run); the contract test merges `specs/*/contracts/openapi.yaml` (001–006) and must stay green.
- Volumes for tests and seeds follow the spec: up to ~5.000 entries and ~2.000 evaluated articles per run, 5.000 articles overall.
- Time-dependent tests use an injected `TimeProvider` (backend) or runs dated in the past (E2E); never sleep until midnight.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Confirm a green baseline. The only new package is `barcode-detector` (added in US7, T079).

- [X] T001 Run the baseline from `CLAUDE.md`: start `kilian-sql` on `kilian-net`, run `dotnet test backend` with `KILIAN_TEST_SQL`, and `npm ci && npm test && npm run lint && npm run build && npm run api:check` in `frontend/` in the Node 24 container; record any pre-existing failure for the PR description instead of fixing it here. Leave the SQL container running for later tasks. — Model: Haiku

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Permissions, history kinds, the three new tables, `Articles.Valuation`, the effective time of stock, the fixed reason "Inventur", the shop clock and the frontend section shell, shared by every story.

**⚠️ CRITICAL**: No user story work can begin until T002–T024 are complete.

### Tests first

- [X] T002 [P] Extend `backend/tests/Kilian.Api.UnitTests/Auth/PermissionTests.cs` with failing tests (research R1): `sections.inventory.view`, `inventory.view`, `inventory.count` granted to **User and Admin** (`UserGrants`); `inventory.manage` to **Admin only**; deny by default for no role; `Permissions.All` contains the four new constants. Extend the `GET /api/me` case in `backend/tests/Kilian.Api.IntegrationTests/Auth/RoleAuthorizationTests.cs` accordingly. — Model: Haiku
- [X] T003 [P] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Inventory/ShopClockTests.cs` (research R2): with `Shop:TimeZone = Europe/Vienna`, the cutoff of `2026-12-31` is `2027-01-01T00:00:00+01:00` as UTC (`2026-12-31T23:00:00Z`); of `2026-06-30` is `2026-06-30T22:00:00Z` (CEST); of the last Sunday of March and of October (DST switch days) correct; `Stichzeitpunkt = cutoff − 1 tick`; `HasPassed(date, now)` is `now ≥ cutoff`; `ClosableFrom(date) = date + 1 day`; an unknown time zone id fails at start with a clear message. — Model: Haiku
- [X] T004 [P] Extend `backend/tests/Kilian.Api.IntegrationTests/Data/SchemaConstraintsTests.cs` with failing raw-SQL tests per [data-model.md](./data-model.md): `InventoryRuns` unique filtered `(LocationId) WHERE Status <> 3` (a second unbooked run for a location fails with 2601, a second run after the first is booked succeeds); CHECK "`Status = 3 ⇔ MovementId IS NOT NULL AND BookedAt IS NOT NULL`"; `InventoryEntries.Quantity` `decimal(8,3)` with CHECK `Quantity > 0`, `Valuation` `decimal(7,2)` with CHECK `Valuation >= 0`; deleting a run cascades to its entries; deleting an article referenced by an entry fails with 547; `InventoryBookingLines` PK `(RunId, ArticleId)` without FK on `ArticleId`; `Articles.Valuation` `decimal(7,2) NULL`; `StockEntries.EffectiveAt` `datetimeoffset NOT NULL` with a default (an insert without it succeeds); `StockMovements.EffectiveAt` nullable and `InventoryRunId` unique where not null; the migration seeded the fixed reason "Inventur" with `FixedKind = 5`, active, with one `Created` history entry by "System"; after the migration every existing ledger row has `EffectiveAt` = its movement's `FinalizedAt` (test with rows inserted before applying the last migration, using the migrator as the existing back-fill tests do, or by asserting on a seeded fixture). — Model: Haiku
- [X] T005 [P] Write failing Vitest tests `frontend/tests/unit/inventory/inventoryRoutes.test.tsx` (patterns: `frontend/tests/unit/stock/stockRoutes.test.tsx`, `frontend/tests/unit/MainNav.test.tsx`): the header shows "Inventur" after "Artikelverwaltung" with `sections.inventory.view`; its sidebar shows "Inventuren"; the routes `/inventur`, `/inventur/:id`, `/inventur/:id/auswertung` render with the titles of [contracts/ui-routes.md](./contracts/ui-routes.md#routes) and require `inventory.view`; the phone menu lists the section with its sub-entry; zero axe violations. — Model: Haiku

### Implementation (backend)

- [X] T006 Extend `backend/src/Kilian.Api/Auth/Permissions.cs` with `InventorySectionView = "sections.inventory.view"`, `InventoryView = "inventory.view"`, `InventoryCount = "inventory.count"`, `InventoryManage = "inventory.manage"`; add all four to `All`, the first three to `UserGrants`; register the policies like the existing ones, until T002 passes. — Model: Haiku
- [X] T007 [P] In `backend/src/Kilian.Api/History/HistoryEntry.cs` append `InventoryRun = 8` to `HistoryEntityType` and `Closed = 6`, `Reopened = 7`, `Booked = 8` to `HistoryEvent` (append only, never renumber); map them in `backend/src/Kilian.Api/History/HistoryResponses.cs`. — Model: Haiku
- [X] T008 [P] Implement `backend/src/Kilian.Api/Hosting/ShopClock.cs` (options `Shop:TimeZone`, default `Europe/Vienna`, resolved once with `TimeZoneInfo.FindSystemTimeZoneById`; `CutoffFor(DateOnly)`, `StichzeitpunktFor(DateOnly)`, `HasPassed(DateOnly, DateTimeOffset)`, `ClosableFrom(DateOnly)`), registered as a singleton in `backend/src/Kilian.Api/Program.cs`, until T003 passes. — Model: Haiku
- [X] T009 [P] Create `backend/src/Kilian.Api/Inventory/InventoryRun.cs` (fields of [data-model.md](./data-model.md#inventoryrun-inventoryruns): `Id` via `Guid.CreateVersion7()`, `LocationId`, `InventoryDate` (`DateOnly`), `CutoffAt`, `Status` enum `InventoryStatus : byte { Open = 1, Closed = 2, Booked = 3 }`, `MovementId?`, stamps `CreatedAt`, `CreatedById` (max 64), `CreatedByName` (max 256), `LastChangedAt`, `LastChangedById`, `LastChangedByName`, `BookedAt?`, `BookedByName?`, `RowVersion`), `InventoryEntry.cs` (`Id` client-generated, `RunId`, `ArticleId`, `Quantity`, `Valuation`, `IsValuationAdjusted`, the same stamps, `RowVersion`) and `InventoryBookingLine.cs` (`RunId`, `ArticleId`, `ArticleName` max 200, `ManufacturerNumber?` max 50, `VendorName` max 100, `CalculationFactor`, `UnitValue`, `ValueBasis` enum `ValueBasis : byte { Valuation = 1, BuyingPrice = 2 }`, `StockBefore`, `Counted`, `CountedValue`, `Change`), styled like `backend/src/Kilian.Api/Stock/StockMovement.cs`. — Model: Haiku
- [X] T010 [P] Add `Valuation` (`decimal?`, "0.00–99999.99, two decimals; `NULL` = none") to `backend/src/Kilian.Api/Articles/Article.cs`; add `EffectiveAt` (`DateTimeOffset`) to `StockEntry` and `EffectiveAt?`, `InventoryRunId?` to `StockMovement` in `backend/src/Kilian.Api/Stock/StockMovement.cs`; add `Inventory = 5` to the fixed reason kind enum and its fixed Guid constant in `backend/src/Kilian.Api/MovementReasons/MovementReason.cs`. — Model: Haiku
- [X] T011 [P] Create `backend/src/Kilian.Api/Inventory/InventoryRunEndpoints.cs` and `InventoryEntryEndpoints.cs` with empty `MapInventoryRuns()` / `MapInventoryEntries()` route groups under `/api/inventory-runs` (style of `StockMovementEndpoints.MapStockMovements`) and `InventoryLog.cs` (pattern `Stock/StockLog.cs`: `InventoryRun {Id} {Event}` with `EntryCount`, `ArticleCount`, refusal `Code`; scans log id and outcome only); call the maps from `backend/src/Kilian.Api/Program.cs`. — Model: Haiku
- [X] T012 [P] Update `backend/tests/Kilian.Api.IntegrationTests/Stock/` and `MovementReasons/` tests that enumerate the fixed reasons (four → five, "Inventur" fixed, not selectable for corrections with `notAllowed`, refused for rename/deactivate/delete with `fixedReason`) so they fail until T013–T014; add a test in `backend/tests/Kilian.Api.IntegrationTests/Stock/EffectiveAtTests.cs`: finalizing any movement writes `StockMovements.EffectiveAt` and every ledger row's `EffectiveAt` equal to `FinalizedAt`; the movement list's "Abgeschlossen" section and `GET /api/articles/{id}/stock-movements` order by `EffectiveAt DESC, Id DESC`; `MovementRef` carries `effectiveAt` (`null` for drafts) and `inventoryRun` (`null`). — Model: Haiku
- [X] T013 Configure `backend/src/Kilian.Api/Data/KilianDbContext.cs` exactly per [data-model.md](./data-model.md): sets for the three new entities; `InventoryRuns`: `InventoryDate` `date`, `CutoffAt` `datetimeoffset`, `Status` `tinyint`, FK `LocationId` and `MovementId` `NoAction`, unique filtered index `(LocationId) WHERE [Status] <> 3`, indexes `(Status, InventoryDate DESC)`, `(LocationId, Status, InventoryDate DESC)`, CHECK of T004, `RowVersion`; `InventoryEntries`: key `Id` `ValueGeneratedNever`, run FK cascade, article FK `NoAction`, `Quantity` `HasPrecision(8, 3)` CHECK `> 0`, `Valuation` `HasPrecision(7, 2)` CHECK `>= 0`, indexes `(RunId, CreatedAt DESC, Id DESC)`, `(RunId, ArticleId) INCLUDE (Quantity, Valuation)`, `(ArticleId, IsValuationAdjusted) INCLUDE (RunId)`; `InventoryBookingLines`: PK `(RunId, ArticleId)`, run FK cascade, no article FK, precisions `CalculationFactor (3,2)`, `UnitValue (7,2)`, `StockBefore`/`Counted`/`Change` `(9,3)`, `CountedValue (12,2)`; `Articles.Valuation` `HasPrecision(7, 2)`; `StockEntries.EffectiveAt` with `HasDefaultValueSql("SYSUTCDATETIME()")` and the index `(LocationId, ArticleId) INCLUDE (Delta)` **replaced** by `(LocationId, ArticleId, EffectiveAt) INCLUDE (Delta)`; `StockMovements.EffectiveAt` nullable, index `(Status, FinalizedAt DESC, Id DESC)` **replaced** by `(Status, EffectiveAt DESC, Id DESC)`, `InventoryRunId` FK `NoAction` with unique filtered index; `HasData` seed of the fixed reason "Inventur" (`FixedKind = 5`). Depends on T009–T010. — Model: Sonnet
- [X] T014 Generate the migration `AddInventory` into `backend/src/Kilian.Api/Data/Migrations/` with `dotnet tool restore && dotnet ef migrations add AddInventory --project backend/src/Kilian.Api` in the SDK container (`kilian-nuget` volume); add `migrationBuilder.Sql` statements that back-fill `StockEntries.EffectiveAt` and `StockMovements.EffectiveAt` from `StockMovements.FinalizedAt` (finalized movements only) **before** the index replacement, and the seeded `Created` history entry of "Inventur" (actor id `system`, name "System"); confirm the migration only adds tables, nullable columns, a column with default, indexes and one seed row (the 005 image must keep working), and `dotnet ef migrations has-pending-model-changes` is clean. T004 must pass. Depends on T013. — Model: Sonnet
- [X] T015 Make the 005 stock code use the effective time (research R3), until T012 passes: `backend/src/Kilian.Api/Stock/MovementFinalizer.cs` sets `movement.EffectiveAt = now` and each ledger row's `EffectiveAt = now`; `MovementQuery.cs`/`MovementPage.cs` order and date the finalized section by `EffectiveAt`; `backend/src/Kilian.Api/Articles/ArticleMovements.cs` orders by `EffectiveAt` and returns it in `finalizedAt`; `MovementReferences.cs`/`MovementResponse.cs` add `effectiveAt` and `inventoryRun` (`InventoryRunRef {id, location LocationRef, inventoryDate}` or `null`) to `MovementRef`; the fixed reason "Inventur" is rejected for manual corrections (`notAllowed`) and protected like the other fixed reasons (`fixedReason`) in `MovementReasonEndpoints.cs`/`MovementDocument.cs`. — Model: Sonnet

### Implementation (frontend)

- [X] T016 [P] Add the four permission names to the `Permission` type in `frontend/src/session/hasPermission.ts` and the base texts to `frontend/src/i18n/de.ts`: navigation "Inventur", "Inventuren", page titles, run name "Inventur {Lagerort} zum {Datum}", status labels "Offen", "Geschlossen", "Ausgebucht", tab labels "Erfassung", "Auswertung", per [contracts/ui-routes.md](./contracts/ui-routes.md). — Model: Haiku
- [X] T017 [P] Add the icons clipboard-check (section) and camera (scanner) to `frontend/src/components/Icons.tsx` (24 × 24 stroke icons, `stroke="currentColor"`, width 2, round caps and joins, `aria-hidden="true"`, `focusable="false"`, `size` prop), in the style of the existing icons. — Model: Haiku
- [X] T018 Add the section "Inventur" to `frontend/src/shell/sections.ts` (path `/inventur`, `sections.inventory.view`, after "Artikelverwaltung", link "Inventuren" with `inventory.view`) and its header icon; in `frontend/src/routes.tsx` add the three routes with `RequirePermission` (`inventory.view`) and `handle.title`, each rendering a placeholder `h1` page (`frontend/src/sections/inventory/InventoryRunListPage.tsx`, `InventoryCapturePage.tsx`, `InventoryEvaluationPage.tsx`), until T005 passes. Depends on T016, T017. — Model: Haiku
- [X] T019 [P] Update `frontend/src/sections/stock/movementName.ts` (+ its test `frontend/tests/unit/stock/movementName.test.ts`, test first): a `MovementRef` with `inventoryRun` is named "Korrektur vom {effectiveAt dd.MM.yyyy}, {HH:mm}", every other movement by `createdAt` as before; the finalized section of `MovementListPage.tsx` and `frontend/src/sections/articles/ArticleMovements.tsx` show `effectiveAt`. Depends on T024. — Model: Haiku
- [X] T020 [P] Create `frontend/src/sections/inventory/types.ts` with aliases of the regenerated `frontend/src/api/schema.d.ts` shapes (`InventoryRun`, `InventoryRunDetails`, `InventoryArticle`, `InventoryEntry`, `InventoryEntrySaved`, `InventoryEntryPage`, `InventoryEvaluation`, `EvaluationRow`, `RevaluationPreview`, `BookingPreview`, `InventoryRefusal`; no hand-written duplicates) and `frontend/src/sections/inventory/inventoryTexts.ts` (`runName(run)` → "Inventur {Lagerort} zum {dd.MM.yyyy}", status label), with a unit test `frontend/tests/unit/inventory/inventoryTexts.test.ts` first. Depends on T024. — Model: Haiku
- [X] T021 [P] Extend `frontend/src/api/client.ts` `ConflictError` with the inventory codes (`runExists`, `dateNotAfterBooked`, `locked`, `booked`, `hasEntries`, `notOpen`, `notClosed`, `tooEarly`, `bookingChanged`, `noArticle`, `invalidEan`) and their details (`run`, `lastBookedDate`, `fields`, `count`, `closableFrom`, `preview`, `ean`, `input`), plus 422 handling for `noArticle`/`invalidEan` and the 412 `articleChanged` header, with failing tests first in `frontend/tests/unit/api/client.inventory.test.ts`. — Model: Haiku
- [X] T022 [P] Create `frontend/src/sections/inventory/feedbackTones.ts` (research R11: one lazily created `AudioContext`, resumed on the first `keydown`/`pointerdown` on the document; `playSuccess()` 880 Hz sine 120 ms, `playError()` two 220 Hz square pulses of 150 ms; no-ops when Web Audio is missing), with failing tests first in `frontend/tests/unit/inventory/feedbackTones.test.ts` (mocked `AudioContext`: one oscillator for success, two for error, resume after a gesture, silent without API). — Model: Haiku
- [X] T023 [P] Create `frontend/src/sections/inventory/useAutoMode.ts` (`localStorage` key `kilian.inventory.autoMode`, every read/write in `try/catch`, default off; Alt+A toggles while the capture page is mounted), with failing tests first in `frontend/tests/unit/inventory/useAutoMode.test.ts` (persisted, throws are swallowed, shortcut). — Model: Haiku
- [X] T024 Regenerate the API description: build the API so `backend/src/Kilian.Api/openapi.json` is updated, then `npm run api:generate && npm run api:check` in the Node container; rerun after every later task that changes an API shape (named in those tasks). Depends on T015. — Model: Haiku

**Checkpoint**: migration applied, permissions and section shell visible, 005 suites still green.

---

## Phase 3: User Story 1 - Start and manage inventory runs (Priority: P1) 🎯 MVP

**Goal**: Admins create, change, delete, close and reopen runs; Users see open runs only.

**Independent Test**: As Admin create a run for "Laden" on 31.12.2026, check the list row (date, location, 0 articles, 0,00 €, "Offen"), close and reopen with the icon actions (closing disabled before the next day), try a second run for "Laden" (refused); as User only open runs, no create/close/reopen.

### Tests for User Story 1

- [X] T025 [P] [US1] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Inventory/InventoryRunTests.cs` (helpers in a new `Inventory/InventoryApi.cs` modelled on `Stock/StockApi.cs`, with an injectable fake `TimeProvider` from `KilianFactory`): permission matrix of `listInventoryRuns`, `createInventoryRun`, `getInventoryRun`, `updateInventoryRun`, `deleteInventoryRun`, `closeInventoryRun`, `reopenInventoryRun`, `getInventoryRunHistory` (User: list only open runs, closed/booked → 404, every manage operation 403; no token 401); create with `locationId`/`inventoryDate` (`required`, `notFound`, 409 `inactive`, `invalidDate`), response fields of `InventoryRunDetails` (`stichzeitpunkt`, `cutoffPassed`, `closableFrom`, `hasEntries`, `movement: null`, stamps); 409 `runExists {run}` for a second unbooked run at a location; 409 `dateNotAfterBooked {lastBookedDate}` (seed a booked run directly in the database); update refused with `locked {fields}` once an entry exists (seed one) and allowed again after deleting it; delete refused `hasEntries {count}`, `booked`; close before `closableFrom` → `tooEarly`, close of a closed run → `notOpen`; reopen of an open run → `notClosed`; `If-Match` rules (428, 412 with the current run); list order `inventoryDate DESC`, then location name; `articleCount` and `inventoryValue` from seeded entries; history entries `Created`, `Changed` (`location`, `inventoryDate`), `Closed`, `Reopened`, `Deleted`. — Model: Haiku
- [X] T026 [P] [US1] Write failing Vitest tests `frontend/tests/unit/inventory/InventoryRunListPage.test.tsx` and `InventoryRunDialog.test.tsx` (patterns: vendor list and form dialog tests): Admin sees all runs with columns Stichtag, Lagerort, Artikel, Inventurwert, Status (text), the add button "Neue Inventur", pencil link to the capture page (open) or evaluation (closed/booked), deactivate icon "… schließen" disabled with the hint before `closableFrom`, reactivate icon "… wieder öffnen" on closed runs, none on booked; confirmations with the texts of the UI contract; User sees no add button and no close/reopen; empty texts for both roles; the dialog requires Lagerort and Stichtag, shows both read-only with "Ort und Stichtag sind festgelegt, sobald gezählt wurde." when `hasEntries`, maps `runExists`/`dateNotAfterBooked` to the German messages; zero axe violations. — Model: Haiku
- [X] T027 [P] [US1] Write the failing E2E journey `frontend/tests/e2e/inventory-us1-runs.spec.ts` (pattern: `stock-us1-master-data.spec.ts`; seed locations through the API): Admin creates a run for the day before yesterday, sees the row, closes and reopens it, gets the `runExists` message, creates and deletes a run for today (close disabled); User sees only open runs and no management actions; axe and overflow checks at 360 and 1280 px. — Model: Haiku

### Implementation for User Story 1

- [X] T028 [US1] Implement the run endpoints in `backend/src/Kilian.Api/Inventory/InventoryRunEndpoints.cs` (+ `InventoryResponses.cs`, `InventoryQuery.cs` for the list aggregates): list (role filter via `inventory.manage`), create and update (validation, `CutoffAt` from `ShopClock`, `runExists` from the unique index and a pre-check, `dateNotAfterBooked` and `locked` under an update lock on the location row via `RowLocks`), get (404 for Users on non-open runs), delete, close (`tooEarly`, `notOpen`), reopen (status change only here; revaluation is added in T070), history (`HistoryEndpoints`), stamps, history entries, structured logs, `If-Match`; run T024. Until T025 passes. — Model: Haiku
- [X] T029 [US1] Implement `frontend/src/sections/inventory/InventoryRunListPage.tsx` (+ `.module.css`), `InventoryRunDialog.tsx` (location via `SearchableSelect`, date input) and `useInventoryRuns.ts`, plus `InventoryRunHeader.tsx` (+ `.module.css`: back link, title with status badge, tabs "Erfassung"/"Auswertung" with `aria-current`, Admin actions "Bearbeiten", "Schließen"/"Wieder öffnen", "Löschen", the Stichzeitpunkt line) and `useInventoryRun.ts` (load with ETag, conflict handling), until T026 passes; the header is used by the placeholder pages from T018. — Model: Haiku

**Checkpoint**: US1 independently testable (spec Independent Test, quickstart scenario 1).

---

## Phase 4: User Story 2 - Count articles quickly with a barcode scanner (Priority: P2)

**Goal**: In auto mode every scan adds one piece with the default valuation, in order, exactly once, with tone and status bar feedback; focus always returns to the EAN field.

**Independent Test**: Enable "Automatikmodus", type a known EAN + Enter three times quickly → three entries of 1 at the top with success messages and tones; an unknown EAN → error message and tone, field empty and focused; reload → auto mode still on.

### Tests for User Story 2

- [X] T030 [P] [US2] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Inventory/ScanTests.cs`: `scanInventoryEntry` with a known EAN (spaces and hyphens removed) → 201, quantity 1, valuation = article `Valuation ?? BuyingPrice`, `isValuationAdjusted` false, stamps; the same `entryId` again → 200 with the stored entry and still one row; the same `entryId` in another run → 400 `invalidEntryId`; unknown valid EAN → 422 `noArticle {ean}`; 8/12/13 digits with wrong check digit and non-EAN text → 422 `invalidEan {input}`; deactivated article → 201 (entry saved, `article.isActive` false); closed run → 409 `notOpen`; User allowed, no-role 401/403; `listInventoryEntries` pages of 25 ordered `CreatedAt DESC, Id DESC` with `matchCount`; Users get 404 for entries of a closed run; logs contain no EAN. — Model: Haiku
- [X] T031 [P] [US2] Write failing Vitest tests `frontend/tests/unit/inventory/useScanQueue.test.ts` and `useStickyFocus.test.tsx` (fake timers, mocked API): scans are sent one at a time in input order; the input is cleared immediately on Enter; a network failure retries the same `entryId` up to 3 times, then reports "Scan konnte nicht gespeichert werden: {input}. Bitte erneut scannen." and continues with the next; each result calls the success or error callback once; the pending counter "{n} Scans werden gespeichert …"; focus returns to the field after a dialog closes, after save/delete and on `focusout` to a non-interactive target, but not when tabbing to the checkbox, a table button or a link. — Model: Haiku
- [X] T032 [P] [US2] Write failing Vitest tests `frontend/tests/unit/inventory/InventoryCapturePage.auto.test.tsx`: field labelled "EAN scannen oder eingeben" focused on load; checkbox "Automatikmodus" with hint; auto scan success → status bar "„{Artikel}“ +1" (deactivated: "(deaktiviert)"), `playSuccess`, new row on top marked "Neu" for 2 s; `noArticle`/`invalidEan` → error message and `playError`; `notOpen` → message, error tone, page read-only; entries table columns Artikel, Lieferant, EK netto, Bewertung, Anzahl with count line "{n} Einträge" and pagination; closed run read-only note; zero axe violations. — Model: Haiku
- [X] T033 [P] [US2] Write the failing E2E journey `frontend/tests/e2e/inventory-us2-auto-scan.spec.ts`: as User in an open run enable auto mode, type 30 known EANs with `keyboard.type` + Enter without waits → 30 rows in input order; an unknown EAN → error message; reload → auto mode on; keyboard only; axe and overflow at 360 and 1280 px. — Model: Haiku

### Implementation for User Story 2

- [X] T034 [US2] Implement `scanInventoryEntry` and `listInventoryEntries` in `backend/src/Kilian.Api/Inventory/InventoryEntryEndpoints.cs` (EAN normalisation via `Articles/Ean.cs`, one seek on `ArticleEans`, default valuation via a new `backend/src/Kilian.Api/Inventory/Valuation.cs` `DefaultFor(article)` returning value and basis, idempotent insert by `entryId` (catch the PK violation of a parallel retry and return the stored entry), run lock with `UPDLOCK` read of the status, 422/409 refusals, logs); run T024. Until T030 passes. — Model: Haiku
- [X] T035 [US2] Implement `frontend/src/sections/inventory/useScanQueue.ts` and `useStickyFocus.ts` (research R10) until T031 passes. — Model: Sonnet
- [X] T036 [US2] Implement `frontend/src/sections/inventory/ScanField.tsx`, `EntryTable.tsx` (read-only columns of the UI contract, "Neu" marker, "angepasst" text, `Pagination`), `useEntries.ts`, and fill `InventoryCapturePage.tsx` (+ `.module.css`) with header, field, checkbox (`useAutoMode`), queue, feedback (`StatusBar` + `feedbackTones`), table and the read-only state, until T032 passes. — Model: Sonnet

**Checkpoint**: US2 independently testable (quickstart scenario 2); SC-002 covered by T033.

---

## Phase 5: User Story 3 - Count with details and valuation (manual mode) (Priority: P3)

**Goal**: Without auto mode a dialog takes count and valuation, "Bewertung merken" stores the valuation on the article and revalues open runs; misses lead to the advanced search in a dialog.

**Independent Test**: With auto mode off scan a known EAN, type 24, Tab, change the valuation, tick "Bewertung merken", Enter → entry saved and the article shows the valuation; an unknown EAN → "Erweiterte Suche" → pick → count dialog; keyboard only.

### Tests for User Story 3

- [X] T037 [P] [US3] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Inventory/ValuationTests.cs`: `DefaultFor` (valuation set → value, basis `valuation`; else buying price, basis `buyingPrice`); `IsAdjusted(entered, default, remember)` = `!remember && entered ≠ default`; an edit back to the default clears the flag; `DefaultChanged(old article, new article)` true when `Valuation` changes, or when `BuyingPrice` changes while `Valuation` is null, false otherwise. — Model: Haiku
- [X] T038 [P] [US3] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Inventory/ManualEntryTests.cs`: `lookupInventoryArticle` by `ean` and by `articleId` (exactly one; both or none → 400) returns `InventoryArticle` with `vendor.calculationFactor`, `defaultValuation`, `valueBasis`, `etag`; misses 422 `noArticle`/`invalidEan`; `createInventoryEntry` validation per data-model (quantity `> 0`, ≤ 99999.999, three decimals; valuation 0–99999.99, two decimals), idempotent by `id`; adjusted flag set when the valuation differs without remembering; `rememberValuation` without `articles.edit` → 403, without `articleEtag` → 400 `required`, with a stale `articleEtag` → 412 with the current article and header `X-Kilian-Refusal: articleChanged`; with a current one → article `Valuation` updated, article history entry `valuation` old → new, all non-adjusted entries of the article in **open** runs revalued (adjusted ones and closed runs unchanged), `revaluedCount` returned; `updateArticle` with a changed `valuation`, and with a changed `buyingPrice` while `valuation` is null, revalues the same way; a changed `buyingPrice` with a stored valuation revalues nothing. — Model: Haiku
- [X] T039 [P] [US3] Write failing Vitest tests `frontend/tests/unit/inventory/CountDialog.test.tsx`, `NoMatchDialog.test.tsx`, `frontend/tests/unit/articles/ArticleSearchDialog.test.tsx` and `frontend/tests/unit/articles/ArticleFormPage.valuation.test.tsx`: count dialog content of the UI contract (compact data, "Kalkulation", Anzahl focused, Bewertung prefilled with the basis hint, "Bewertung merken" unticked and disabled without `articles.edit`), Enter saves from any field, Escape cancels, field errors with error tone, decimal confirmation via `useDecimalConfirm`, success message with the revaluation part, 412 `articleChanged` message and refreshed valuation; no-match dialog texts for EAN and text input with "Erweiterte Suche" focused; the search dialog shows the criteria and results of the search page with "Auswählen" per row and Enter on a row picks it; the existing `ArticleSearchPage` tests stay green (URL state); the article form has the optional field "Bewertung" after VK brutto with the hint and validation, details page "Preise" shows "Bewertung" ("–" when none), history label "Bewertung"; zero axe violations. — Model: Haiku
- [X] T040 [P] [US3] Write the failing E2E journey `frontend/tests/e2e/inventory-us3-manual.spec.ts` (quickstart scenarios 3 and 4): manual count with "Bewertung merken" and the article page check; an adjusted entry keeps its value after a remembered valuation; the advanced search path from a text input; keyboard only; axe and overflow at 360 and 1280 px. — Model: Haiku

### Implementation for User Story 3

- [X] T041 [P] [US3] Implement `backend/src/Kilian.Api/Inventory/Valuation.cs` (`DefaultFor`, `IsAdjusted`, `DefaultChanged`, `RevalueOpenRunsAsync(db, articleId, newDefault)` as one set-based `ExecuteUpdateAsync` on entries with `IsValuationAdjusted = false` in runs with `Status = Open`, returning the count) until T037 passes. — Model: Haiku
- [X] T042 [US3] Implement `lookupInventoryArticle` and `createInventoryEntry` in `backend/src/Kilian.Api/Inventory/InventoryEntryEndpoints.cs`, and `valuation` in `backend/src/Kilian.Api/Articles/` (`ArticleInput.cs` validation "0.00–99999.99, two decimals", `ArticleDetails.cs`, `ArticleHistory.cs` field `valuation`, `ArticleEndpoints.cs` update calling `Valuation.RevalueOpenRunsAsync` in the same transaction when `DefaultChanged`); the remember path checks `articles.edit` and `articleEtag`, updates the article, writes its history and revalues in one transaction; run T024. Until T038 passes. — Model: Sonnet
- [X] T043 [US3] Split `frontend/src/sections/articles/ArticleSearchPage.tsx` into `ArticleSearchForm.tsx` and `ArticleSearchResults.tsx` and make `useArticleSearch.ts` take an injected state store (URL for the page, `useState` for the dialog) per research R12; add `ArticleSearchDialog.tsx` (wide dialog "Artikel suchen", "Auswählen" per row). The page keeps its behaviour and tests. — Model: Haiku
- [X] T044 [US3] Implement `frontend/src/sections/inventory/CountDialog.tsx` and `NoMatchDialog.tsx`, wire manual mode in `InventoryCapturePage.tsx` (lookup → count dialog; miss or non-EAN → no-match dialog → search dialog → count dialog; save via `createInventoryEntry` with a client id; focus back to the field), and add the "Bewertung" field to `frontend/src/sections/articles/ArticleFormPage.tsx` and `ArticleDetailsPage.tsx` (+ `articleHistory.ts` label), until T039 passes. — Model: Haiku

**Checkpoint**: US3 independently testable (quickstart scenarios 3 and 4).

---

## Phase 6: User Story 4 - Review, correct and delete count entries (Priority: P4)

**Goal**: Entries can be edited (count, valuation, remember) and deleted from the table, with ETags.

**Independent Test**: Edit one entry's count and valuation through the dialog, delete another after confirmation, and check the run's article count and value in the list; a stale second edit gets the conflict message.

### Tests for User Story 4

- [X] T045 [P] [US4] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Inventory/EntryChangeTests.cs`: `updateInventoryEntry` with `If-Match` (428, 412 with the current entry), validation as on create, adjusted flag set/cleared, `rememberValuation` as in T038; `deleteInventoryEntry` with `If-Match`; both refused with 409 `notOpen` on closed and booked runs; Users may change and delete any person's entries of open runs; the run's `articleCount`/`inventoryValue` follow. — Model: Haiku
- [X] T046 [P] [US4] Write failing Vitest tests `frontend/tests/unit/inventory/EntryTable.actions.test.tsx`: pencil "Eintrag {Artikel} bearbeiten" opens the count dialog with count (focused, selected) and valuation, Enter saves; bin "Eintrag {Artikel} löschen" asks "Eintrag „{Artikel}“ ({Anzahl}) löschen?" and deletes; 412 → "changed in the meantime" message and reload; focus back in the EAN field after both; no actions on closed/booked runs with the notes of the UI contract; zero axe violations. — Model: Haiku
- [X] T047 [P] [US4] Write the failing E2E journey `frontend/tests/e2e/inventory-us4-entries.spec.ts` (quickstart scenario 5): edit and delete by keyboard, two-browser conflict, list values updated; axe and overflow at 360 and 1280 px. — Model: Haiku

### Implementation for User Story 4

- [X] T048 [US4] Implement `updateInventoryEntry` and `deleteInventoryEntry` in `backend/src/Kilian.Api/Inventory/InventoryEntryEndpoints.cs` (reuse the remember/revalue path of T042, run status check under the run lock, ETags, stamps); run T024. Until T045 passes. — Model: Haiku
- [X] T049 [US4] Add the edit and delete actions to `frontend/src/sections/inventory/EntryTable.tsx` and the edit mode of `CountDialog.tsx`, until T046 passes. — Model: Haiku

**Checkpoint**: US4 independently testable (quickstart scenario 5).

---

## Phase 7: User Story 5 - Compare counted and recorded stock (Priority: P5)

**Goal**: The evaluation lists every article with stock at the Stichzeitpunkt or with entries, with value basis, stock, counted and difference, a three-way view toggle, column filters and a value summary.

**Independent Test**: With stock A 10, B 5, D 3 at "Laden" before the date and a later movement for A, count A 3 and C 1; the evaluation shows A 10/3/−7 (later movement ignored), B 5/0/−5, C 0/1/+1, D 3/0/−3; check the three toggle states and each filter.

### Tests for User Story 5

- [X] T050 [P] [US5] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Inventory/InventoryEvaluationTests.cs` (pure function over in-memory rows): union of stock ≠ 0 and counted articles; `difference = counted − stock`; unit value and basis; `countedValue` from entries; view `differences` hides rows with difference 0, `missing` keeps rows with counted 0; filters `article` (name or manufacturer number contains, ignoring capitalisation), `vendorId`, `calculationFactor`, `valueBasis`, the three from–to ranges (inclusive, `invalidRange` when from > to); sort vendor name, article name, id; pages of 50; `matchCount`, `totalCount`; summary for shown and all rows (`countedValue`, `stockValue = Σ stock × unitValue`, `differenceValue = Σ difference × unitValue`); options (distinct vendors, factors). — Model: Haiku
- [X] T051 [P] [US5] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Inventory/EvaluationTests.cs`: stock at the Stichzeitpunkt excludes movements finalized after the cutoff (fake `TimeProvider` to finalize "after" the cutoff) and includes those before; before the cutoff `stockIsCurrent` is true and stock is current; negative stock rows are included; query validation codes of data-model; Users allowed on open runs, 404 on closed ones; a seeded run with 2.000 articles answers in under 2 s on the test database (log the time, assert generously). — Model: Haiku
- [X] T052 [P] [US5] Write failing Vitest tests `frontend/tests/unit/components/SegmentedControl.test.tsx`: `role="radiogroup"` with a label, one `role="radio"` per option with `aria-checked`, arrow keys move and select, Home/End, Tab enters on the checked option and leaves the group; zero axe violations. — Model: Haiku
- [X] T053 [P] [US5] Write failing Vitest tests `frontend/tests/unit/inventory/InventoryEvaluationPage.test.tsx`: summary block, toggle "Alle anzeigen" / "Nur Differenzen anzeigen" / "Nur Fehlende anzeigen", filter row (Artikel, Lieferant, Kalkulation, Wert, three ranges) with phone disclosure and "Filter zurücksetzen", count line "{n} von {total} Artikeln", table columns with "Bewertung"/"EK netto" text and signed differences, "Bestand zum …, 23:59:59" vs. the "Aktueller Bestand …" line, all state in the address, pagination; no admin actions for Users; zero axe violations. — Model: Haiku
- [X] T054 [P] [US5] Write the failing E2E journey `frontend/tests/e2e/inventory-us5-evaluation.spec.ts` (quickstart scenario 6, data seeded through the API with a transfer finalized after the run's date): rows and values, toggle by keyboard, filters in the address; axe and overflow at 360 and 1280 px. — Model: Haiku

### Implementation for User Story 5

- [X] T055 [US5] Implement `backend/src/Kilian.Api/Inventory/InventoryEvaluation.cs` (the pure computation of T050 plus the three queries of research R7: stock sums by location with `EffectiveAt < bound` on the covering index, counted sums by run, article/vendor data for the union in one query; booked runs read `InventoryBookingLines`) and `getInventoryEvaluation` in `InventoryRunEndpoints.cs`; run T024. Until T050 and T051 pass. — Model: Sonnet
- [X] T056 [US5] Implement `frontend/src/sections/inventory/evaluationQuery.ts` (address ⇄ query, pattern `articles/articleQuery.ts`) and `useEvaluation.ts`, with a unit test `frontend/tests/unit/inventory/evaluationQuery.test.ts` first. — Model: Haiku
- [X] T057 [US5] Implement `frontend/src/components/SegmentedControl.tsx` (+ `.module.css`, colours and focus per the guidelines) until T052 passes. — Model: Sonnet
- [X] T058 [US5] Implement `frontend/src/sections/inventory/InventoryEvaluationPage.tsx` (+ `.module.css`, with `InventoryRunHeader` from T029 on top) and `EvaluationFilters.tsx` (using `FilterControls`, `SearchableSelect`, `Pagination`) until T053 passes. — Model: Sonnet

**Checkpoint**: US5 independently testable (quickstart scenario 6); SC-004 and SC-007 covered by T051.

---

## Phase 8: User Story 6 - Close the run and book the differences (Priority: P6)

**Goal**: Admins close (from the day after the date), reopen with revaluation warning, and book the differences once as a back-dated "Inventur" correction; the booked result is frozen. The article list gains "Negativer Bestand".

**Independent Test**: Close the run, reopen it after a valuation change (warning lists the article), close again, book: the dialog shows the article count, value change, the irreversibility sentence and the negative-stock warning; afterwards one correction "Korrektur vom {Datum}, 23:59" with reason "Inventur", stock at the cutoff equals the counts, later movements still apply, the run is "Ausgebucht" with frozen columns, no reopen anywhere.

### Tests for User Story 6

- [X] T059 [P] [US6] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Inventory/InventoryBookingTests.cs`: booking lines from evaluation rows (ledger change only for difference ≠ 0, all rows frozen); `articleCount` and `valueChange` of the preview; lowest stock after the cutoff = `S(T) + d + min(0, min prefix sum of later deltas)` for negative `d` (cases: no later movements, later decrease below 0, later increase first then decrease); positive `d` never listed. — Model: Haiku
- [X] T060 [P] [US6] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Inventory/BookingTests.cs`: `getInventoryBookingPreview` (Admin only, closed runs, `negativeStock` with `lowestStock`); `bookInventoryRun` refuses open runs (`notClosed`), booked runs (`booked`), missing body fields (400), stale ETag (412), and differing expectations (409 `bookingChanged {preview}`, nothing written); a successful booking writes one finalized correction (reason "Inventur", `InventoryRunId`, `EffectiveAt = cutoff − 1 tick`, `FinalizedAt = now`, lines with `EnteredAs = NewCount`, `BaseStock` = stock before, `LocationId`), one ledger row per difference with the same `EffectiveAt`, the movement's `Created` and `Finalized` history entries, booking lines for all rows, run status `booked` with `MovementId`, `BookedAt`, `BookedByName`, history `Booked {movement, articleCount, valueChange}`; stock at the cutoff equals the counts; movements finalized after the cutoff still apply (current stock = counted + later deltas, negative allowed); the evaluation of a booked run returns the frozen rows (`frozen: true`) unchanged after renaming an article and changing its valuation; reopen of a booked run → 409 `booked`; the movement appears in the list as finalized with `effectiveAt` and `inventoryRun`, and can be reverted (revert draft with all lines, line limit lifted, 4 MB body accepted on save). — Model: Haiku
- [X] T061 [P] [US6] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Inventory/ReopenRevaluationTests.cs`: `getInventoryRevaluationPreview` lists per article the old and new valuation and entry count for non-adjusted entries of a closed run whose default changed while closed; empty when nothing changed and for open/booked runs; `reopenInventoryRun` applies exactly these changes in its transaction, leaves adjusted entries alone, and writes history `Reopened {revaluedEntries}`. — Model: Haiku
- [X] T062 [P] [US6] Write failing integration and Vitest tests for "Negativer Bestand" (research R16): `backend/tests/Kilian.Api.IntegrationTests/Articles/ArticleStockFilterTests.cs` (extend the existing stock filter tests) — `GET /api/articles?stock=negative` returns only articles with total stock `< 0` (seeded ledger rows), `inStock`/`noStock` exclude them, unknown values `invalidValue`; `frontend/tests/unit/articles/ArticleListPage.stock.test.tsx` — the "Bestand" quick filter offers "Negativer Bestand", writes `stock=negative` to the address, resets with "Filter zurücksetzen". — Model: Haiku
- [X] T063 [P] [US6] Write failing Vitest tests `frontend/tests/unit/inventory/ReopenDialog.test.tsx`, `BookingDialog.test.tsx` and `InventoryEvaluationPage.admin.test.tsx`: close confirmation text; reopen confirmation with the amber revaluation list only when the preview is not empty; booking dialog with article count, signed value change, the sentence "Danach kann die Inventur nicht mehr geöffnet werden.", the amber negative-stock list when present, confirm "Differenzen ausbuchen", `bookingChanged` replaces the numbers with "Die Zahlen haben sich geändert. Bitte erneut bestätigen."; admin actions per status (open: "Inventur schließen" disabled before `closableFrom`; closed: "Wieder öffnen" and "Differenzen ausbuchen"; booked: link to the correction, columns "Bestand alt", "Bestand neu", "Korrektur", no reopen); success messages; zero axe violations. — Model: Haiku
- [X] T064 [P] [US6] Write the failing E2E journey `frontend/tests/e2e/inventory-us6-book.spec.ts` (quickstart scenarios 7, 8 and 8a): close, reopen with warning, close, book with the negative-stock warning, check the movement list entry, the frozen evaluation, the missing reopen action and the "Negativer Bestand" filter in the article list; axe and overflow at 360 and 1280 px. — Model: Haiku

### Implementation for User Story 6

- [X] T065 [P] [US6] Add `stock=negative` (`ArticleStockFilter.Negative`, total `< 0`) to `backend/src/Kilian.Api/Articles/ArticleQuery.cs` and the list query, and the option "Negativer Bestand" to `frontend/src/sections/articles/ArticleFilters.tsx`, `articleQuery.ts` and `de.ts`; run T024. Until T062 passes. — Model: Haiku
- [X] T066 [US6] Write and pass `backend/tests/Kilian.Api.IntegrationTests/Inventory/BookingRaceTests.cs`: two parallel `bookInventoryRun` requests with the same `If-Match` → exactly one 200 and one 412 (or `booked`), exactly one movement with that `InventoryRunId`; a booking in parallel with a finalize of a transfer at the same location → both succeed or one waits, no deadlock left unretried, the negative-stock preview consistent with the committed order; two parallel run creations for one location → one 201, one `runExists`. — Model: Sonnet
- [X] T067 [P] [US6] Implement the pure parts in `backend/src/Kilian.Api/Inventory/InventoryBooking.cs` (lines from rows, preview numbers, lowest stock from ordered deltas) until T059 passes. — Model: Haiku
- [X] T068 [US6] Implement the negative-stock query (one windowed query over `StockEntries` of the location and the affected articles with `EffectiveAt ≥ CutoffAt`, ordered by `EffectiveAt, Id`) and `getInventoryBookingPreview` in `backend/src/Kilian.Api/Inventory/InventoryBooking.cs` / `InventoryRunEndpoints.cs`. — Model: Haiku
- [X] T069 [US6] Add `VendorId` (`uniqueidentifier NULL`, no FK, snapshot) to `InventoryBookingLines` (model, a migration, data-model.md) and use it in the frozen evaluation rows so the vendor filter and options work for booked runs; implement `bookInventoryRun` in `backend/src/Kilian.Api/Inventory/InventoryBooking.cs` per research R8 (execution strategy + transaction: run `UPDLOCK`, status and cutoff checks, evaluation, lock articles in id order then the location with `RowLocks`, compare expectations, insert movement/lines/ledger/history, booking lines, run status and stamps, commit; logs), and in the 005 code accept revert drafts of an inventory booking with up to the original's line count and a 4 MB save body (`backend/src/Kilian.Api/Stock/MovementDocument.cs`, `StockMovementEndpoints.cs` request size limit for that case); run T024. Until T060 and T066 pass. — Model: Sonnet
- [X] T070 [US6] Implement `getInventoryRevaluationPreview` and extend `reopenInventoryRun` with the revaluation inside its transaction (run lock, preview query, set-based update, history `Reopened {revaluedEntries}`) in `backend/src/Kilian.Api/Inventory/InventoryRunEndpoints.cs` and `Valuation.cs`; run T024. Until T061 passes. — Model: Sonnet
- [X] T071 [US6] Use singular/plural for "({n} Einträge)" in the reopen list ("1 Eintrag") and adjust ReopenDialog.test.tsx and the US6 E2E spec accordingly; name the close action "Inventur schließen" on the evaluation page and "Schließen" in the run header and list; make the list and header disable "Schließen" from the server's `closableFrom` (not the browser date, set in T029), implement `frontend/src/sections/inventory/ReopenDialog.tsx` and `BookingDialog.tsx` and the admin actions and booked columns in `InventoryEvaluationPage.tsx` / `InventoryRunHeader.tsx` / `InventoryRunListPage.tsx`, plus the "Aus {Inventur}" link on the 005 movement details page (`frontend/src/sections/stock/MovementDetailsPage.tsx`); add `inventoryRun` (`InventoryRunRef` or `null`) to the 005 list item `StockMovementListItem` (backend `MovementPage.cs`, contract `specs/006-inventur/contracts/openapi.yaml` as a redefined schema, run T024) so `MovementListPage.tsx` names inventory bookings with `movementRefName` ("Korrektur vom {effectiveAt}"), until T063 passes. — Model: Haiku

**Checkpoint**: US6 independently testable (quickstart scenarios 7–11); SC-005, SC-006 covered by T060 and T066.

---

## Phase 9: User Story 7 - Scan with the phone camera (Priority: P7)

**Goal**: A camera button next to the inventory EAN field and the 005 lookup field recognises EAN-8/EAN-13/UPC-A: continuous in inventory auto mode (messages above the camera), session mode in inventory manual mode (reopens after a save, not after a cancel), single in the movement editors.

**Independent Test**: In an open run (auto mode) the camera adds one entry per barcode and stays open, the same barcode counts again only after leaving the view or 1,5 s, messages are visible above the camera; in manual mode it closes, the count dialog opens and the camera reopens after "Speichern"; in a delivery it adds the line; refused access shows the message.

### Tests for User Story 7

- [X] T072 [P] [US7] Write failing Vitest tests `frontend/tests/unit/camera/loadDetector.test.ts`: uses the native `BarcodeDetector` when `getSupportedFormats()` contains `ean_13`, `ean_8`, `upc_a`; otherwise dynamically imports the ponyfill (mocked module) and configures `locateFile` to the bundled `.wasm` URL; formats restricted to the three; a failed import rejects with a typed error. — Model: Haiku
- [X] T073 [P] [US7] Write failing Vitest tests `frontend/tests/unit/camera/CameraScanDialog.test.tsx` and `CameraScanButton.test.tsx` (fake `getUserMedia`, fake `MediaStreamTrack` with `stop`, `getCapabilities().torch`, fake detector returning queued codes, fake timers): the button is hidden without `isSecureContext`, without `mediaDevices.getUserMedia` or without a `videoinput` from `enumerateDevices`; the dialog "Kamera-Scanner" requests `facingMode: "environment"`, shows the frame hint, "Licht" only with torch support, "Kamera schließen" and Escape close it; `once` mode calls `onCode` with the digits and closes; `continuous` mode stays open and ignores the same code while it is still detected and for 1,5 s after acceptance, accepts a different code at once; `session` mode closes on a code and reopens when the owner calls `resume()`; "Erkannt: {digits}" in an `aria-live="polite"` region; tracks stopped on close, unmount and `visibilitychange` to hidden; `NotAllowedError` → "Kein Kamerazugriff. Bitte den Zugriff in den Browsereinstellungen erlauben.", other start errors → "Die Kamera konnte nicht gestartet werden."; focus returns to the field; zero axe violations. — Model: Haiku
- [X] T074 [P] [US7] Write failing Vitest tests `frontend/tests/unit/inventory/InventoryCapturePage.camera.test.tsx` and extend `frontend/tests/unit/stock/ArticleLookupField.test.tsx`: in auto mode a camera code runs the scan queue and the status message is rendered above the open camera dialog (the `StatusBar` stacking order is above the dialog); in manual mode a code closes the camera, opens the count dialog, "Speichern" reopens the camera, "Abbrechen"/Escape leaves it closed with focus in the field; in the movement lookup field a camera code runs the same handler as typing + Enter and the camera closes. — Model: Haiku
- [X] T075 [P] [US7] Create the fake camera clip `frontend/tests/e2e/fixtures/ean13.y4m` (a short Y4M video showing the EAN-13 barcode of a seeded article, generated with a throwaway Python script in a `python:3` container — script kept in the scratchpad, not committed) and add a Chromium project option in `frontend/playwright.config.ts` that passes `--use-fake-device-for-media-stream --use-file-for-fake-video-capture=<fixture>` and grants the `camera` permission, used only by the camera specs. — Model: Haiku
- [X] T076 [P] [US7] Write the failing E2E journey `frontend/tests/e2e/inventory-us7-camera.spec.ts` with the fake camera: inventory auto mode adds entries from the camera and keeps it open with the message visible; manual mode reopens the camera after saving; in "Lieferung erfassen" the camera adds the line and focuses its count; with the permission denied the message appears; axe at 360 px. — Model: Haiku

### Implementation for User Story 7

- [X] T077 [US7] Change `backend/src/Kilian.Api/Hosting/SecurityHeaders.cs`: CSP `script-src 'self' 'wasm-unsafe-eval'` and `Permissions-Policy: camera=(self), microphone=(), geolocation=()`, with failing tests first in the existing security header tests under `backend/tests/Kilian.Api.IntegrationTests/Hosting/` (assert both header values exactly). — Model: Haiku
- [X] T078 [US7] Update the contract files of earlier features for the changed operations named in [contracts/openapi.yaml](./contracts/openapi.yaml) `info.description` (`specs/004-article-management/contracts/openapi.yaml`: `listArticles` `stock` enum + `negative`, `createArticle`/`updateArticle` notes; `specs/005-stockkeeping/contracts/openapi.yaml`: `listStockMovements`, `listArticleStockMovements`, `saveStockMovement` notes) so the contract test stays green. — Model: Haiku
- [X] T079 [US7] Add `barcode-detector` to `frontend/package.json` dependencies (latest stable at implementation time, exact version in `package-lock.json`, installed with `npm install barcode-detector` **in the Node container** with the `kilian-node-modules` volume); run `npm audit` in the container and record the result. — Model: Haiku
- [X] T080 [US7] Implement `frontend/src/components/camera/loadDetector.ts` (native or `import("barcode-detector/ponyfill")`, wasm bundled via a Vite `?url` import and passed to the module's `locateFile`/override setter), `useCameraStream.ts` and `CameraScanDialog.tsx` (+ `.module.css`: full-screen dialog, video `playsInline muted`, frame, "Erkannt" flash, "Licht", "Kamera schließen", `requestAnimationFrame` loop at most ~10 detections per second, modes `once`/`continuous`/`session`, the 1,5 s rule, track stop on close/unmount/hidden) until T072 and T073 pass; check that `npm run build` emits the detector as a separate chunk and the `.wasm` as an asset. — Model: Sonnet
- [X] T081 [US7] Implement `frontend/src/components/camera/CameraScanButton.tsx` and wire it into `frontend/src/sections/inventory/ScanField.tsx` / `InventoryCapturePage.tsx` (auto → `continuous`, manual → `session` with `resume()` after a saved entry, end of session on cancel or manual close) and `frontend/src/sections/stock/ArticleLookupField.tsx` (`once`); raise the `StatusBar` stacking order above the camera dialog (`frontend/src/components/StatusBar.module.css`), until T074 passes. — Model: Sonnet

**Checkpoint**: US7 independently testable with the fake camera (T076) and by hand on a phone (quickstart scenario 8b).

---

## Phase 10: Polish & Cross-Cutting Concerns

- [ ] T082 [P] Verify the personal-data and logging rules (Principles III/IV) with tests in `backend/tests/Kilian.Api.IntegrationTests/Inventory/InventoryPrivacyAndLoggingTests.cs` (pattern: `Stock/StockPrivacyAndLoggingTests.cs`): actor ids never serialized; one structured log line per action (`InventoryRun {Id} {Event}` with counts and refusal `Code`); scans log only id and outcome; no names, EANs, quantities or valuations of individual articles in logs. — Model: Haiku
- [ ] T083 [P] Write and pass `backend/tests/Kilian.Api.IntegrationTests/Inventory/InventoryReferenceTests.cs`: an article with entries in a run cannot be deleted (409 with the existing article refusal shape; extend `ArticleEndpoints.cs` delete mapping if needed); a run for a location deactivated later can still be completed and booked; a deactivated location cannot be chosen for a new run (`inactive`); run T024 if shapes change. — Model: Haiku
- [X] T084 [P] Amend `.specify/memory/design-guidelines.md` to 1.9.0 (research R14): section 3l "Inventory capture" (scan field always focused, Automatikmodus, tone + status bar feedback, entries table with "Neu"/"angepasst"), 3m "Evaluation table" (column filter row, `SegmentedControl`, value summary, booked columns), 3n "Camera scanner" (button, full-screen view, modes, status bar above the camera), dialog variants in section 5 (count, no-match, search, reopen revaluation warning, booking with negative-stock list), icons in section 6; changelog entry and reference files under `frontend/src/sections/inventory/` and `frontend/src/components/camera/`. — Model: Haiku
- [X] T085 [P] Review `frontend/src/sections/inventory/`, `frontend/src/components/camera/`, `frontend/src/components/SegmentedControl.tsx` and the changed article and stock files for user-facing strings outside `de.ts` and English text; confirm every new unit and E2E test runs axe. — Model: Haiku
- [ ] T086 Performance check per [quickstart.md](./quickstart.md) "Automated checks": write a throwaway Python script in the scratchpad (run in `docker.io/library/python:3`) that generates SQL for 5.000 articles, 2.000 with stock at one location, and a run with 5.000 entries; load it into the local `kilian-sql` database; time 100 `scanInventoryEntry` requests and 20 `getInventoryEvaluation` requests (different filters) with `curl -w '%{time_total}'` in a container; record p95 for the PR description (goals SC-001 < 0,5 s, SC-007 < 2 s); if a goal is missed, inspect the query plan and adjust indexes or the query shape in a separate commit (escalate to Sonnet after two failed Haiku attempts, to the maintainer after two failed Sonnet attempts); drop the seeded rows afterwards. Do not commit the script or the data. — Model: Haiku
- [ ] T087 [P] Give the 005 movement response `StockMovement` an `effectiveAt` so the details page titles an inventory booking "Korrektur vom {effectiveAt}" (backend `MovementResponse.cs`, contract, `MovementDetailsPage.tsx`, run T024); update `specs/006-inventur/quickstart.md` and `contracts/ui-routes.md` where the implementation had to deviate (texts, codes), and the 004/005 spec documents with an "Amended by 006" note: `specs/004-article-management/spec.md` and `data-model.md` (`Valuation`), `specs/005-stockkeeping/spec.md` and `data-model.md` (effective time, fixed reason "Inventur", negative stock after inventory bookings, "Negativer Bestand", camera in the lookup field, revert line limit). — Model: Haiku
- [ ] T088 Write and pass `backend/tests/Kilian.Api.IntegrationTests/Inventory/ScanRaceTests.cs`: 20 parallel scans with distinct ids → 20 entries; the same id sent 5 times in parallel → one entry; a "Bewertung merken" in parallel with scans of the same article → every entry ends with either the old default and `revaluedCount` covering it, or the new default (no lost update); a close in parallel with scans → scans after the close get `notOpen`, none is saved after the status change. — Model: Sonnet

---

## Phase 11: Full local test run (gate before the PR)

**Purpose**: `CLAUDE.md` "Before submitting a PR": every suite, including the Playwright E2E tests against the locally built image, passes locally. **Do not open or suggest a PR before T089–T095 are all green.** A suite that cannot run locally is named explicitly in the PR description.

- [ ] T089 Backend: start (or reuse) `kilian-sql` on `kilian-net` with a generated `KILIAN_SQL_PASSWORD` (never written to files or logs), then run `podman run --rm --network kilian-net -e KILIAN_TEST_SQL="Server=kilian-sql,1433;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True" -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend`; all unit, integration, race and contract tests green; `dotnet format backend --verify-no-changes`. — Model: Haiku
- [ ] T090 Migrations: `podman run --rm -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 sh -c "dotnet tool restore && dotnet ef migrations has-pending-model-changes --project backend/src/Kilian.Api"` reports no pending changes. — Model: Haiku
- [ ] T091 Frontend: `podman run --rm -v "$PWD":/work -v kilian-node-modules:/work/frontend/node_modules -w /work/frontend docker.io/library/node:24 sh -c "npm ci && npm test && npm run lint && npm run build && npm run api:check"` (unit + component tests with axe, ESLint + Prettier, typecheck in `build`, generated API types up to date); restore `frontend/tsconfig.tsbuildinfo` if the build changed it. — Model: Haiku
- [ ] T092 Image: `podman build -t kilian:ci .` succeeds. — Model: Haiku
- [ ] T093 Start the image as in the CI `image-e2e` job (`.github/workflows/ci.yml`): SQL container on `kilian-net` with a throwaway password, `podman run -d --name kilian-e2e --network kilian-net -p 8080:8080 -e ConnectionStrings__Kilian="Server=kilian-sql,1433;Database=kilian_e2e;User Id=sa;Password=…;TrustServerCertificate=True;Encrypt=True" -e ASPNETCORE_ENVIRONMENT=E2E -e Testing__EnableTestAuth=true -e Auth__TenantId=00000000-0000-0000-0000-000000000000 -e Auth__ClientId=00000000-0000-0000-0000-000000000001 kilian:ci`, and wait until `http://localhost:8080/health/ready` answers. — Model: Haiku
- [ ] T094 E2E: run the **whole** Playwright suite (all earlier features and `inventory-us1…us7`, `phone` and `desktop` projects, axe and overflow checks) in the `mcr.microsoft.com/playwright` image matching `@playwright/test` in `frontend/package-lock.json`, with the working directory mounted, `kilian-node-modules` as `node_modules`, and the base URL pointing at the running image: `npm ci && npm run e2e`. All green; on failure read `frontend/test-results`, fix, rebuild (T092) and rerun. If the same failure survives two fix attempts, escalate that fix to Sonnet; after two failed Sonnet attempts, ask the maintainer. — Model: Haiku
- [ ] T095 Manual scenarios of [quickstart.md](./quickstart.md) against the running image (scenario 8b, the phone camera, only if a phone can reach the machine over HTTPS; otherwise name it in the PR description as not run); then clean up: `podman rm -f kilian-e2e kilian-sql`, `podman network rm kilian-net` and any volume created only for this run; `git status` shows no `bin/`, `obj/`, `node_modules/`, `dist/`, test results, Y4M generator scripts or seed scripts. Write the PR description draft (summary, local results of T089–T095 with the performance numbers of T086, `npm audit` of T079, pre-existing failures from T001, escalations, suites that could not run locally) and only then suggest opening the PR to the maintainer. — Model: Haiku

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: none.
- **Foundational (Phase 2)**: depends on T001; blocks every story. Internal order: T002–T005 (tests, parallel) → T006–T011 (parallel) → T012 → T013 → T014 → T015 → T024; frontend T016, T017 (parallel) → T018; T019–T021 after T024; T022, T023 any time.
- **US1 (Phase 3)**: after Phase 2.
- **US2 (Phase 4)**: after Phase 2; its tests create runs directly through the database if US1 is not done; the capture page uses `InventoryRunHeader` from T029 (or a placeholder until then).
- **US3 (Phase 5)**: after US2 (capture page, entry endpoints file).
- **US4 (Phase 6)**: after US3 (count dialog edit mode, remember path).
- **US5 (Phase 7)**: after Phase 2; tests seed entries directly, so it can run in parallel with US2–US4 (shared-file rule: `InventoryRunEndpoints.cs`, `openapi.json`, `schema.d.ts`, `de.ts`).
- **US6 (Phase 8)**: after US5 (evaluation) and US1 (close/reopen); T065 ("Negativer Bestand") can run any time after Phase 2.
- **US7 (Phase 9)**: after US3 (manual mode for the session mode); T072, T073, T077, T079, T080 can start after Phase 2.
- **Polish (Phase 10)**: after all stories.
- **Full local test run (Phase 11)**: after Phase 10; the PR is suggested only after T095.

### User Story Dependencies

```text
Phase 2 ──► US1 (runs) ─────────────────────────────┐
   │                                                  ▼
   ├──► US2 (auto scan) ──► US3 (manual, valuation) ──► US4 (edit/delete)
   │                              │
   │                              └──► US7 (camera; component work can start after Phase 2)
   │
   └──► US5 (evaluation) ──► US6 (close, reopen, book; + "Negativer Bestand")
```

### Within Each User Story

- Tests first and failing → pure helpers (`Valuation`, `InventoryEvaluation`, `InventoryBooking`) → endpoint handlers → regenerate `openapi.json`/`schema.d.ts` (T024) → hooks and components → page → E2E against the image.

### Parallel Opportunities

- Phase 2: T002–T005 together; T006–T011 together; T016, T017, T022, T023 together.
- In each story, every [P] test task together, then the [P] building blocks.
- US5 can run in parallel with US2–US4; US7's camera components (T072, T073, T080) in parallel with US3–US6; T065 any time after Phase 2 (observe the shared-file rule).

---

## Parallel Example: User Story 2

```bash
# Tests together (all Haiku):
Task: "Integration ScanTests.cs"                        # T030
Task: "Vitest useScanQueue / useStickyFocus"            # T031
Task: "Vitest InventoryCapturePage.auto"                # T032
Task: "E2E inventory-us2-auto-scan.spec.ts"             # T033

# Then: T034 scan endpoint (Haiku) ∥ T035 queue + focus (Sonnet) → T036 capture page (Sonnet)
```

## Parallel Example: User Story 6

```bash
Task: "Unit InventoryBookingTests.cs"              # Haiku (T059)
Task: "Integration BookingTests.cs"                # Haiku (T060)
Task: "Integration ReopenRevaluationTests.cs"      # Haiku (T061)
Task: "Negativer Bestand tests"                    # Haiku (T062)
Task: "Vitest Reopen/Booking dialogs, admin page"  # Haiku (T063)
Task: "E2E inventory-us6-book.spec.ts"             # Haiku (T064)
# then T065, T067 (Haiku, parallel) → T068 (Haiku) → T069 booking (Sonnet) + T066 races (Sonnet) → T070 reopen (Sonnet) → T071 UI (Haiku)
```

---

## Implementation Strategy

### MVP First (User Story 1 only)

1. Phase 1 (baseline) and Phase 2 (permissions, migration with effective time, section shell).
2. Phase 3: runs can be created, closed and reopened.
3. **Stop and validate** with the US1 Independent Test and quickstart scenario 1.

The first increment useful in the shop is US1 + US2 + US5 (count with a scanner and see the differences); US6 makes it bookable.

### Incremental Delivery

1. Setup + Foundational → section visible, 005 unchanged in behaviour.
2. US1 runs → validate (MVP).
3. US2 auto scan → validate (SC-001, SC-002).
4. US3 manual mode and valuation → validate.
5. US4 entry corrections → validate.
6. US5 evaluation → validate (SC-004, SC-007).
7. US6 close, reopen, book, "Negativer Bestand" → validate (SC-005, SC-006, SC-008).
8. US7 camera → validate (SC-009 by hand).
9. Polish (privacy, references, guidelines, performance, races), then **Phase 11 full local test run including E2E**, then suggest the PR.

### Model budget

- 95 tasks: **80 Haiku**, **15 Sonnet**, **0 Opus**.
- Sonnet only for: T013, T014, T015 (schema, migration, effective time in 005 code), T035, T036 (scan queue, focus, capture page), T042 (remember and revaluation transaction), T055 (evaluation), T057, T058 (new UI patterns), T066, T088 (race tests), T069, T070 (booking and reopen transactions), T080, T081 (camera scanner).
- Escalation: Haiku → Sonnet after two failed attempts; Sonnet → maintainer after two failed attempts; never Opus.

## Notes

- [P] tasks = different files, no dependencies on incomplete tasks.
- Commit after each task or logical group; stop at any checkpoint to validate the story on its own.
- The migration is additive; rollback by image alone stays possible (plan, Workflow gates).
