---

description: "Task list for stockkeeping (Lagerhaltung)"
---

# Tasks: Stockkeeping (Lagerhaltung)

**Input**: Design documents from `/specs/005-stockkeeping/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/openapi.yaml](./contracts/openapi.yaml), [contracts/ui-routes.md](./contracts/ui-routes.md), [quickstart.md](./quickstart.md)

**Tests**: INCLUDED. Constitution Principle I (Test-First) and the plan require failing tests before implementation: backend unit tests, integration tests against a real SQL Server (including race tests), frontend component tests with axe, and one E2E journey per story.

**Organization**: Grouped by user story (US1–US7 of the spec). Paths are relative to the repository root.

## Format: `- [ ] [ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: US1–US7 (user story phases only)
- **Model**: the most cost-effective of Haiku and Sonnet for each task (rule in `CLAUDE.md`, "Model choice for tasks"). **Haiku is the default. Opus is never used.**
  - **Haiku**: everything fully specified by this file and the design documents with an existing file to copy the pattern from: unit tests, authorization matrices, entities, master data endpoints (vendor pattern), input/response records, texts, list columns, pure helpers, dialogs built from `ConfirmDialog`, E2E journeys modelled on an existing spec, running the test suites.
  - **Sonnet**: only where Haiku is likely to fail and a retry costs more than Sonnet: the EF model and migration (T014, T015), document diff and history coalescing (T034), `useAutosave` (T042), the draft save transaction (T046), the finalize transaction (T047, extended in T071 and T078), the movement editor page, a new UI pattern (T051), and the race tests (T068, T092).
  - **Escalation**: if a Haiku task fails twice (tests stay red, or the result contradicts the design documents), rerun it with Sonnet. If a task fails twice on Sonnet, stop work on it, leave it unchecked and ask the maintainer with a short summary (what was tried, which tests fail, the suspected cause); independent tasks may continue. Never switch to Opus. Record every escalation in the PR description.

## Rules for every task

- Follow `CLAUDE.md`: **install nothing on the host**; run .NET, Node, `dotnet ef`, Playwright, Python and SQL Server in Podman (`--rm`, named volumes). Backend tests need `KILIAN_TEST_SQL` pointing at the `kilian-sql` container (on Apple silicon without Rosetta use `mcr.microsoft.com/azure-sql-edge:latest`). Check `git status` afterwards; never commit `bin/`, `obj/`, `node_modules/` or `dist/`.
- API names, stored data and identifiers are English; all UI text is German and lives in `frontend/src/i18n/de.ts` (FR-039). Errors are codes, never prose. German wording in [contracts/ui-routes.md](./contracts/ui-routes.md) is binding.
- UI work follows `.specify/memory/design-guidelines.md`; the vendor page is the reference implementation; reuse `frontend/src/components/` (`RowActionButton`, `StatusBar`, `Icons`, `ConfirmDialog`, `HistoryList`, `BackLink`, `ListToolbar`, `DetailsParts`, `RelatedLinks`, `decimal`, `formatStamp`, `useDetails`) and `frontend/src/sections/articles/Pagination.tsx` before writing anything new.
- Backend code follows `backend/src/Kilian.Api/Vendors/` and `Articles/` (minimal API handlers, `Preconditions`, `ETags`, `JsonBody`, `SqlErrors`, `RowLocks`, `HistoryEndpoints`, structured logs `"{Kind} {Id} {Event}"` with `Code` on refusals, no names in logs).
- Tests are written first and MUST fail for the right reason before the implementation task starts.
- Shared files touched by several stories (`backend/src/Kilian.Api/Program.cs`, `backend/src/Kilian.Api/Auth/Permissions.cs`, `backend/src/Kilian.Api/Data/KilianDbContext.cs`, `backend/src/Kilian.Api/Stock/StockMovementEndpoints.cs`, `backend/src/Kilian.Api/Stock/MovementFinalizer.cs`, `backend/src/Kilian.Api/Articles/ArticleEndpoints.cs`, `backend/src/Kilian.Api/openapi.json`, `frontend/src/api/schema.d.ts`, `frontend/src/routes.tsx`, `frontend/src/shell/sections.ts`, `frontend/src/i18n/de.ts`, `frontend/src/sections/stock/MovementEditorPage.tsx`): only one task at a time may edit them, even across stories running in parallel.
- After any change to an API shape: regenerate `backend/src/Kilian.Api/openapi.json` by building the API, then `npm run api:generate` and `npm run api:check` in the Node container (as in features 002–004).
- Volumes for tests and seeds follow the spec: about 5.000 articles, 2–5 locations, ~5 Admin-created reasons, ~10.000 movements.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Confirm a green baseline. No new packages, projects or infrastructure (plan: "none new").

- [X] T001 Run the baseline from `CLAUDE.md`: start `kilian-sql` on `kilian-net`, run `dotnet test backend` with `KILIAN_TEST_SQL`, and `npm ci && npm test && npm run lint && npm run build && npm run api:check` in `frontend/` in the Node 24 container; record any pre-existing failure for the PR description instead of fixing it here. Leave the SQL container running for later tasks. — Model: Haiku

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Permissions, history kinds, all seven tables with the seeded fixed reasons in one migration, quantity rules, the start/admin shell (routes, sidebar, tiles, icons), shared by every story.

**⚠️ CRITICAL**: No user story work can begin until T002–T023 are complete.

### Tests first

- [X] T002 [P] Extend `backend/tests/Kilian.Api.UnitTests/Auth/PermissionTests.cs` with failing tests (research R1): `stockLocations.view`, `movementReasons.view`, `stockMovements.view`, `stockMovements.edit` are granted to **User and Admin** (`UserGrants`); `stockLocations.manage` and `movementReasons.manage` to **Admin only**; deny by default for no role; `Permissions.All` contains the six new constants. Extend the `GET /api/me` case in `backend/tests/Kilian.Api.IntegrationTests/Auth/RoleAuthorizationTests.cs` accordingly. — Model: Haiku
- [X] T003 [P] Extend `backend/tests/Kilian.Api.IntegrationTests/Data/SchemaConstraintsTests.cs` with failing raw-SQL tests per [data-model.md](./data-model.md): `StockLocations.Name` and `MovementReasons.Name` `nvarchar(100)` unique ignoring capitalisation ("Laden" vs "laden" fails with 2601); `MovementReasons.FixedKind` unique where not null; the migration seeded exactly four fixed reasons "Einkauf" (1), "Verkauf" (2), "Umlagerung" (3), "Storno" (4), active, each with one `Created` history entry by "System"; `StockMovements.Number` is identity, ascending, unique; the type CHECKs ("`Type = 1` ⇒ no source/destination; `Type = 2` ⇒ no vendor; `Type = 3` ⇒ no vendor, source, destination; `Status = 2` ⇒ `FinalizedAt IS NOT NULL`"); `RevertsMovementId` unique where not null; `StockMovementLines` unique `(MovementId, ArticleId, LocationId)` treats a NULL location as a value; deleting an article referenced only by a line sets `StockMovementLines.ArticleId` to NULL (`ON DELETE SET NULL`); deleting an article, location or reason referenced by `StockEntries` or a movement fails with 547; deleting a movement cascades to its lines, line counts and delivery locations; `StockEntries.Delta` CHECK `<> 0`; quantities are `decimal(8,3)` (`99999.999` accepted, `100000` refused). — Model: Haiku
- [X] T004 [P] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Stock/QuantityTests.cs` for `Quantity` (research R9, data-model): parse JSON numbers; at most three decimals (`1.2345` → `tooManyDecimals`); absolute value ≤ `99999.999` (`outOfRange`); delivery and transfer counts `> 0` (`notPositive`), delivery counts may be `0`; correction change any non-zero signed value; `HasDecimals(2.5)` true, `HasDecimals(3.000)` false. — Model: Haiku
- [X] T005 [P] Write failing Vitest tests `frontend/tests/unit/stock/formatQuantity.test.ts` (ui-routes "Quantities"): `15` → "15", `2.5` → "2,5", `1234.125` → "1.234,125"; signed changes `3` → "+3", `-2` → "−2" (U+2212); parsing "2,5" and "2.5" both → 2.5 via `frontend/src/components/decimal.ts`; more than three decimals → invalid. — Model: Haiku
- [X] T006 [P] Write failing Vitest tests `frontend/tests/unit/stock/stockRoutes.test.tsx` (patterns: `frontend/tests/unit/Sidebar.test.tsx`, `frontend/tests/unit/articles/articleRoutes.test.tsx`): the Start sidebar shows "Lieferung erfassen", "Umlagern", "Korrektur" (each with `stockMovements.edit`) and "Lagerbewegungen" (`stockMovements.view`) in this order; the Admin sidebar shows "Lagerorte" and "Bewegungsgründe" after "Kategorien" (with the `manage` permissions); `aria-current="page"` on "Lagerbewegungen" for `/start/lagerbewegungen/:id`; the phone menu lists them as sub-entries; route titles per [contracts/ui-routes.md](./contracts/ui-routes.md#routes); zero axe violations. — Model: Haiku
- [X] T007 [P] Write failing Vitest tests `frontend/tests/unit/components/IndexTile.test.tsx`: renders a `Link` with icon, title and an optional count line; the count line keeps its height while the count is `null`; zero axe violations. Update `frontend/tests/unit/AdminPage.test.tsx` to expect the two new tiles "Lagerorte" and "Bewegungsgründe" ("{n} aktiv"). — Model: Haiku

### Implementation (backend)

- [X] T008 Extend `backend/src/Kilian.Api/Auth/Permissions.cs` with `StockLocationsView = "stockLocations.view"`, `StockLocationsManage = "stockLocations.manage"`, `MovementReasonsView = "movementReasons.view"`, `MovementReasonsManage = "movementReasons.manage"`, `StockMovementsView = "stockMovements.view"`, `StockMovementsEdit = "stockMovements.edit"`; add all six to `All`, the four view/edit ones to `UserGrants`; register the policies like the existing ones, until T002 passes. — Model: Haiku
- [X] T009 [P] In `backend/src/Kilian.Api/History/HistoryEntry.cs` append `StockLocation = 5`, `MovementReason = 6`, `StockMovement = 7` to `HistoryEntityType` and `Finalized` (value 5) to `HistoryEvent` (append only, never renumber); map `finalized` in `backend/src/Kilian.Api/History/HistoryResponses.cs`. — Model: Haiku
- [X] T010 [P] Create `backend/src/Kilian.Api/StockLocations/StockLocation.cs` (`Id` via `Guid.CreateVersion7()`, `Name` with `NameMaxLength = 100`, `IsActive = true`, `RowVersion`) and `backend/src/Kilian.Api/MovementReasons/MovementReason.cs` (same plus `FixedKind` nullable enum `MovementReasonKind : byte { Purchase = 1, Sale = 2, Transfer = 3, Reversal = 4 }` and the four fixed Guids as constants), styled like `backend/src/Kilian.Api/Vendors/Vendor.cs`. — Model: Haiku
- [X] T011 [P] Create the movement entities in `backend/src/Kilian.Api/Stock/`: `StockMovement.cs` (fields of [data-model.md](./data-model.md#stockmovement-stockmovements): `Number` database-generated, `Type` enum `MovementType : byte { Delivery = 1, Transfer = 2, Correction = 3 }`, `Status` enum `MovementStatus : byte { Draft = 1, Finalized = 2 }`, `ReasonId?`, `VendorId?`, `SourceLocationId?`, `DestinationLocationId?`, `RevertsMovementId?`, the stamp fields `CreatedAt`, `CreatedById` (max 64), `CreatedByName` (max 256), `LastChangedAt`, `LastChangedById`, `LastChangedByName`, `FinalizedAt?`, `FinalizedByName?`, `RowVersion`, collections `Locations`, `Lines`), `StockMovementLocation.cs` (`MovementId`, `LocationId`, `Position` byte), `StockMovementLine.cs` (`Id` client-generated, `MovementId`, `Position` short, `ArticleId?`, `ArticleName` max 200, `LocationId?`, `Quantity?` decimal, `EnteredAs?` enum `EnteredAs : byte { Change = 1, NewCount = 2 }`, `BaseStock?` decimal, collection `Counts`), `StockMovementLineCount.cs` (`LineId`, `LocationId`, `Quantity`), `StockEntry.cs` (`Id` long, `MovementId`, `ArticleId`, `LocationId`, `Delta`). — Model: Haiku
- [X] T012 [P] Implement `backend/src/Kilian.Api/Stock/Quantity.cs` (parse from `JsonElement`, limits "at most three decimals, absolute value ≤ 99999.999", `notPositive` per type, `HasDecimals`) until T004 passes. — Model: Haiku
- [X] T013 Create `backend/src/Kilian.Api/StockLocations/StockLocationEndpoints.cs`, `backend/src/Kilian.Api/MovementReasons/MovementReasonEndpoints.cs` and `backend/src/Kilian.Api/Stock/StockMovementEndpoints.cs` with empty `MapStockLocations()`, `MapMovementReasons()`, `MapStockMovements()` route groups (`/api/stock-locations`, `/api/movement-reasons`, `/api/stock-movements`; style of `CategoryEndpoints.MapCategories`) and call them from `backend/src/Kilian.Api/Program.cs` after `MapArticles()`. — Model: Haiku
- [X] T014 Configure `backend/src/Kilian.Api/Data/KilianDbContext.cs` exactly per [data-model.md](./data-model.md): sets for all seven entities; `StockLocations`/`MovementReasons`: `Name` `nvarchar(100)` collation `NameCollation` with unique index, `RowVersion`; `MovementReasons.FixedKind` `tinyint` with unique filtered index `[FixedKind] IS NOT NULL` and `HasData` seed of the four fixed reasons (fixed Guids from T010); `StockMovements`: `Number` identity with unique index (as `Articles.ArticleNumber`), the four CHECK constraints of T003, FKs `ReasonId`, `VendorId`, `SourceLocationId`, `DestinationLocationId`, `RevertsMovementId` with `NoAction`, unique filtered index on `RevertsMovementId`, indexes `(Status, FinalizedAt DESC, Number DESC)`, `(Status, LastChangedAt DESC)`, `(VendorId)`, `(ReasonId)`, `(SourceLocationId)`, `(DestinationLocationId)`; `StockMovementLocations`: PK `(MovementId, LocationId)`, movement FK cascade, location FK no action; `StockMovementLines`: key `Id` `ValueGeneratedNever`, movement FK cascade, **article FK `SetNull`**, location FK no action, `Quantity` `HasPrecision(8, 3)`, `BaseStock` `HasPrecision(9, 3)`, unique index `(MovementId, ArticleId, LocationId)` with `HasFilter(null)`; `StockMovementLineCounts`: PK `(LineId, LocationId)`, line FK cascade, `Quantity` `(8, 3)`; `StockEntries`: identity `bigint`, `Delta` `(8, 3)` with CHECK `[Delta] <> 0`, FKs no action, indexes `(MovementId)`, `(ArticleId, LocationId) INCLUDE (Delta)`, `(LocationId, ArticleId) INCLUDE (Delta)`. Depends on T009–T011. — Model: Sonnet
- [X] T015 Generate the migration `AddStockkeeping` into `backend/src/Kilian.Api/Data/Migrations/` with `dotnet tool restore && dotnet ef migrations add AddStockkeeping --project backend/src/Kilian.Api` in the SDK container (`kilian-nuget` volume); add the four seeded `Created` history entries (actor id `system`, name "System") with `migrationBuilder.InsertData` if `HasData` cannot express them; confirm the migration only adds (no drop or alter of existing tables or columns) and `dotnet ef migrations has-pending-model-changes` is clean. T003 must pass. Depends on T014. — Model: Sonnet

### Implementation (frontend)

- [X] T016 [P] Add the six permission names to the `Permission` type in `frontend/src/session/hasPermission.ts` and the base texts to `frontend/src/i18n/de.ts`: navigation labels ("Lieferung erfassen", "Umlagern", "Korrektur", "Lagerbewegungen", "Lagerorte", "Bewegungsgründe"), page titles and tile lines of [contracts/ui-routes.md](./contracts/ui-routes.md#routes) and [#start-page-start](./contracts/ui-routes.md#start-page-start). — Model: Haiku
- [X] T017 [P] Implement `frontend/src/sections/stock/formatQuantity.ts` (`Intl.NumberFormat("de-DE", { maximumFractionDigits: 3 })`, signed variant with "+" and U+2212) and extend `frontend/src/components/decimal.ts` with a three-decimal parser, until T005 passes. — Model: Haiku
- [X] T018 [P] Add the icons package, arrows left-right, sliders, list, map pin, bookmark and search to `frontend/src/components/Icons.tsx` (24 × 24 stroke icons, `stroke="currentColor"`, width 2, round caps and joins, `aria-hidden="true"`, `focusable="false"`, `size` prop), in the style of `TruckIcon`. — Model: Haiku
- [X] T019 Move the tile of `frontend/src/sections/admin/AdminPage.tsx` into `frontend/src/components/IndexTile.tsx` (+ `IndexTile.module.css`, styles moved from `AdminPage.module.css`) with props `to`, `icon`, `title`, `countText`; make `AdminPage` use it and add the tiles "Lagerorte" (map pin, `/api/stock-locations`) and "Bewegungsgründe" (bookmark, `/api/movement-reasons`), until T007 passes. Depends on T018. — Model: Haiku
- [X] T020 Add the sidebar links to `frontend/src/shell/sections.ts`: Start `/start/lieferung` (`stockMovements.edit`), `/start/umlagern` (`stockMovements.edit`), `/start/korrektur` (`stockMovements.edit`), `/start/lagerbewegungen` (`stockMovements.view`); Admin `/admin/lagerorte` (`stockLocations.manage`), `/admin/bewegungsgruende` (`movementReasons.manage`) after "Kategorien". In `frontend/src/routes.tsx` add the nine routes of the UI contract with `RequirePermission` and `handle.title`, each rendering a placeholder `h1` page (`frontend/src/sections/stock/MovementEditorPage.tsx`, `MovementListPage.tsx`, `frontend/src/sections/admin/stockLocations/StockLocationsPage.tsx`, `StockLocationDetailsPage.tsx`, `frontend/src/sections/admin/movementReasons/MovementReasonsPage.tsx`, `MovementReasonDetailsPage.tsx`); `/start/lagerbewegungen/:id` marks "Lagerbewegungen" current. Until T006 passes. Depends on T016. — Model: Haiku
- [X] T021 [P] Create `frontend/src/sections/stock/types.ts` with the TypeScript shapes of `StockMovement`, `StockMovementLine`, `StockMovementDocument`, `StockMovementListItem`, `ArticleLookupResult`, `MovementRefusal` taken from the regenerated `frontend/src/api/schema.d.ts` (aliases, no hand-written duplicates). Depends on T023. — Model: Haiku
- [X] T022 [P] Extend `frontend/src/api/client.ts` `ConflictError` with the new codes (`hasStock`, `fixedReason`, `inUse`, `hasStockMovements`, `notDraft`, `notFinalized`, `alreadyReverted`, `noLines`, `incomplete`, `zeroQuantity`, `articleDeleted`, `locationInactive`, `stockChanged`, `insufficientStock`) and their details (`count`, `fields`, `lineIds`, `locationIds`, `movement`, `lines`), with failing tests first in `frontend/tests/unit/api/client.conflict.test.ts`. — Model: Haiku
- [X] T023 Regenerate `backend/src/Kilian.Api/openapi.json` (build the API in the SDK container) and `frontend/src/api/schema.d.ts` (`npm run api:generate`), then `npm run api:check`; extend `backend/tests/Kilian.Api.IntegrationTests/Contract/OpenApiContractTests.cs` so it merges `specs/005-stockkeeping/contracts/openapi.yaml` after 001–004 (later feature wins) if the merge is not already folder-driven. Repeat this task's commands whenever a later task changes an API shape. Depends on T013. — Model: Haiku

**Checkpoint**: Foundation ready — schema migrated with the fixed reasons, permissions in place, start and admin shells with placeholder pages.

---

## Phase 3: User Story 1 — Maintain locations and movement reasons (Priority: P1) 🎯 MVP

**Goal**: Admins add, rename, deactivate, reactivate and delete locations and reasons; the four fixed reasons cannot be changed.

**Independent Test**: As an Admin, create "Laden" and "Lager Keller", refuse "laden ", rename, deactivate/reactivate, delete an unused location; in "Bewegungsgründe" the four fixed reasons are active, marked "Fest" and have no actions; "Bruch" can be added, renamed, deactivated and deleted (spec US1).

### Tests for User Story 1 (write first, must fail)

- [X] T024 [P] [US1] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/StockLocations/StockLocationEndpointsTests.cs` (patterns: `Vendors/CreateVendorTests.cs`, `UpdateVendorTests.cs`, `VendorActiveTests.cs`, `DeleteVendorTests.cs`, `VendorAuthorizationTests.cs`): authorization matrix (User: list/read yes, everything else 403; no token 401); create (name "1 to 100 characters after trimming", no control characters, 409 `name: duplicate` ignoring capitalisation, active and deactivated alike); rename with `If-Match` (412 stale, 428 missing); deactivate/reactivate; delete unused; one history entry per successful action with old/new values; refused actions create none. `hasStock` and `inUse` are covered in T027. — Model: Haiku
- [X] T025 [P] [US1] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/MovementReasons/MovementReasonEndpointsTests.cs`: the same matrix as T024 for reasons; list returns the four fixed reasons with `fixedKind` `purchase`, `sale`, `transfer`, `reversal`; rename, deactivate and delete of a fixed reason → 409 `fixedReason` (also as Admin), nothing changed, no history entry; creating "einkauf" → 409 `name: duplicate`. — Model: Haiku
- [X] T026 [P] [US1] Write failing Vitest tests `frontend/tests/unit/stockLocations/StockLocationsPage.test.tsx` and `frontend/tests/unit/movementReasons/MovementReasonsPage.test.tsx` (patterns: `frontend/tests/unit/vendors/`): list sorted by name, search, "Deaktivierte anzeigen", add/edit dialog with field **Name**, confirmations for deactivate/reactivate/delete with the texts of [contracts/ui-routes.md](./contracts/ui-routes.md#admin-lagerorte-and-bewegungsgründe), the `hasStock`, `inUse`, `fixedReason` and `duplicate` messages of the "Messages" table; fixed reasons show the badge "Fest", the notes "Wird automatisch verwendet." / "Für den Verkauf reserviert." and no actions; details pages with status, stamps and "Verlauf"; zero axe violations. — Model: Haiku
- [X] T027 [P] [US1] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/StockLocations/StockLocationReferenceTests.cs`: seed a finalized `StockEntries` row directly in the database (the finalize endpoint comes in US2); deactivating a location whose stock sum for any article is not 0 → 409 `hasStock` with `count` = number of such articles; with all sums 0 → allowed; deleting a location or reason referenced by a movement (draft or finalized) → 409 `inUse` with the number of movements. — Model: Haiku
- [X] T028 [P] [US1] Write the failing E2E journey `frontend/tests/e2e/stock-us1-master-data.spec.ts` (pattern: `vendors-us1-add-list.spec.ts`, `admin-tiles.spec.ts`) for the US1 Independent Test, including the admin tiles, at 360 and 1280 px with axe and the overflow check. — Model: Haiku

### Implementation for User Story 1

- [X] T029 [US1] Implement `backend/src/Kilian.Api/StockLocations/` (`StockLocationInput.cs`, `StockLocationResponse.cs` with `StockLocationDetails`, `StockLocationHistory.cs`, handlers in `StockLocationEndpoints.cs`) by copying the vendor pattern without the factor: list, create, read (stamps via `HistoryEndpoints.ReadStamps`, actor shown with `stockLocations.manage`), rename, `…/active`, delete, history. Deactivation: in one transaction read the location with `UPDLOCK` (`RowLocks`), refuse with 409 `hasStock {count}` when `SELECT COUNT(*) FROM (SELECT ArticleId FROM StockEntries WHERE LocationId = @id GROUP BY ArticleId HAVING SUM(Delta) <> 0)` is > 0. Delete: pre-count movements referring to the location (movement source/destination, delivery locations, line locations, line counts, ledger) → 409 `inUse {count}`; map SQL 547 to the same. Until T024 and the location part of T027 pass. — Model: Haiku
- [X] T030 [US1] Implement `backend/src/Kilian.Api/MovementReasons/` the same way (no stock rule); every change, status change and delete of a row with `FixedKind` → 409 `fixedReason` before any other check; `fixedKind` in responses as `purchase|sale|transfer|reversal|null`. Until T025 and the reason part of T027 pass, then run T023. — Model: Haiku
- [X] T031 [P] [US1] Build `frontend/src/sections/admin/stockLocations/` (`StockLocationsPage.tsx`, `StockLocationList.tsx`, `StockLocationFormDialog.tsx`, `StockLocationDetailsPage.tsx`, `useStockLocations.ts`, `confirmTexts.ts`, `stockLocationHistory.ts`) by copying `frontend/src/sections/admin/vendors/` without the factor, with the texts of the UI contract; until the location part of T026 passes. — Model: Haiku
- [X] T032 [P] [US1] Build `frontend/src/sections/admin/movementReasons/` the same way, plus the "Fest" badge (text, `badge` style of the guidelines), the two notes and no row/detail actions for fixed reasons; until the reason part of T026 passes. — Model: Haiku
- [X] T033 [US1] Make T028 pass against the locally built image (build and start the image as in T101–T102). — Model: Haiku

**Checkpoint**: Master data usable; the MVP can be demonstrated in the admin section.

---

## Phase 4: User Story 2 — Record a delivery (Priority: P2)

**Goal**: A User records a delivery from one vendor into one or more locations by scanning or searching, creates missing articles on the way, and finalizes it; stock increases.

**Independent Test**: spec US2 Independent Test (scan, preview, create-article round trip, reload, finalize, stock per location).

### Tests for User Story 2 (write first, must fail)

- [X] T034 [US2] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Stock/MovementDocumentTests.cs` and `MovementHistoryTests.cs`: document validation for deliveries (vendor active when chosen or changed, 1–10 distinct active locations, at most 500 lines, line ids unique, an article at most once, counts only for the delivery's locations, "`≥ 0`; an empty field is no row"); the diff between stored draft and document (header changes; lines added, removed, changed; counts added, changed, removed) produces exactly the changed rows; history changes per data-model "History" (`vendor`, `locations`, `line` with old/new snapshots); coalescing: same person, last save < 60 s ago, newest entry theirs and `Changed` → merge (old kept, new replaced, fields back at old value dropped); otherwise append. Then implement `backend/src/Kilian.Api/Stock/MovementDocument.cs` (body parsing with `JsonBody`, validation codes of data-model "Validation codes", diff) and `backend/src/Kilian.Api/Stock/MovementHistory.cs` until they pass. — Model: Sonnet
- [X] T035 [P] [US2] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Stock/MovementLedgerTests.cs`: a delivery produces one `+count` entry per (line, location) with a count > 0 and none for 0 or empty; the `Finalized` history changes `lineCount` and `totalQuantity`. Implement `backend/src/Kilian.Api/Stock/MovementLedger.cs` (delivery part) until they pass. — Model: Haiku
- [X] T036 [P] [US2] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Stock/DeliveryDraftTests.cs` (helper `backend/tests/Kilian.Api.IntegrationTests/Stock/StockApi.cs` modelled on `Articles/ArticleApi.cs`): authorization (User may create, save, read; no token 401; no permission 403); `POST /api/stock-movements {type: "delivery", vendorId}` → 201 with `Location`, `ETag`, `number`, reason "Einkauf", stamps; `PUT` with the whole document and `If-Match` → 200, new ETag, only changed rows written (assert row counts and unchanged line `RowVersion`s are not needed: assert the history entry lists only the changes); a deactivated vendor or location when chosen → 409 `vendorId: inactive` / `locationIds: inactive`; a since-deactivated vendor kept unchanged → accepted; reason in the body ignored for deliveries; body > 512 KB → 413; more than 500 lines → `lines: tooMany`; the same article twice → `lines[1].articleId: duplicate`; two saves by the same User within 60 s → one `Changed` entry, after 60 s (inject `TimeProvider`) → two; a save by another User → separate entry. — Model: Haiku
- [X] T037 [P] [US2] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Stock/FinalizeDeliveryTests.cs`: finalize with `If-Match` → 200, status `finalized`, `finalized` stamp, ledger rows `+count` per location, `getArticle` stock afterwards; refusals `noLines`, `incomplete {fields}` (no vendor / no location), `zeroQuantity {lineIds}` (line total 0), `articleDeleted` (line article set to NULL by deleting the article as Admin), `locationInactive`; nothing written on refusal; finalizing twice → 412 or 409 `notDraft`; saving or deleting a finalized movement → 409 `notDraft`. — Model: Haiku
- [X] T038 [P] [US2] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Stock/ArticleLookupTests.cs` (research R10): valid EAN (8, 12 and 13 digits, with spaces/hyphens) of the vendor → `kind: ean`, `match`; EAN of another vendor's article → `otherVendor` with the vendor; unknown valid EAN → `kind: ean` without match; article number exact → first in `matches`; name contains, ignoring capitalisation, filtered by `vendorId`; deactivated articles included; more than 50 → 50 items and `matchCount`; `locationId` adds `stockAtLocation`; `input` missing or > 200 → 400; permission `stockMovements.view`. — Model: Haiku
- [X] T039 [P] [US2] Write failing Vitest tests `frontend/tests/unit/stock/ArticleLookupField.test.tsx`, `LookupPreviewDialog.test.tsx`, `CreateArticlePrompt.test.tsx`: Enter starts the lookup and never submits anything else; EAN hit → `onAdd(article)`, field cleared; text hits → preview dialog with columns Nr., Name, Kategorie, EANs, Bestand, arrow keys + Enter select, "Keiner passt – neuen Artikel anlegen" (delivery only); no hit → create prompt (delivery) or inline "Kein Artikel gefunden." (others); other vendor → inline error naming article and vendor, no prompt; texts per UI contract; zero axe violations. — Model: Haiku
- [X] T040 [P] [US2] Write failing Vitest tests `frontend/tests/unit/stock/useDecimalConfirm.test.tsx`: leaving a count field with `2,5` opens "Kommazahl bestätigen" naming article and value; "Übernehmen" releases the value; "Korrigieren" returns focus with the value selected; a confirmed value is not asked again until changed; values loaded from the server count as confirmed; unconfirmed values are not part of the document passed to autosave. — Model: Haiku
- [X] T041 [P] [US2] Write failing Vitest tests `frontend/tests/unit/stock/useAutosave.test.ts` with fake timers (research R4): the first change creates (`POST`), later changes `PUT` with the last ETag; debounce 700 ms, maximum wait 1,5 s under continuous changes; never two requests in flight, the next waits for the previous ETag; status "Wird gespeichert …" → "Gespeichert"; a network error → "Nicht gespeichert" + `retry()`; values on screen are never lost. (412/404/`notDraft` handling is tested in US3.) — Model: Haiku
- [X] T042 [US2] Implement `frontend/src/sections/stock/useAutosave.ts` (create on first change, serial queue, debounce 700 ms with maximum wait 1,5 s, ETag tracking, status and `retry`, replace the route with `/start/lagerbewegungen/{id}` after create) until T041 passes. — Model: Sonnet
- [X] T043 [P] [US2] Write failing Vitest tests `frontend/tests/unit/stock/DeliveryEditor.test.tsx`: header (vendor select of active vendors, location checkboxes, at least one), lookup disabled with "Bitte zuerst Lieferant und Lagerort wählen." until complete; lines table with one count column per chosen location, "Summe", remove button "{name} entfernen"; deactivated article badge and hint; removing a location with counts asks "Lagerort entfernen?"; scanning an article already in the list focuses its line and shows "„{name}“ ist bereits in der Liste."; footer "{lines} Artikel, Summe {total}"; action bar with autosave status, "Verwerfen" (only once saved) and "Abschließen"; finalize dialog summary "{lines} Artikel, insgesamt {total} Stück, in {locations}."; `?addArticle={id}` adds that article and focuses its count; phone layout as cards; zero axe violations. — Model: Haiku
- [X] T044 [P] [US2] Write failing Vitest tests `frontend/tests/unit/articles/ArticleFormPage.presets.test.tsx`: `?vendorId=…&ean=…&returnTo=/start/lagerbewegungen/{id}` presets vendor (select disabled, hint "Lieferant der Lieferung") and EAN, shows "Der Artikel wird nach dem Speichern zur Lieferung Nr. {n} hinzugefügt."; `name=` presets the name; after saving navigates to `{returnTo}?addArticle={articleId}`; "Abbrechen" to `returnTo`; a `returnTo` not starting with `/start/lagerbewegungen/` is ignored. — Model: Haiku
- [X] T045 [P] [US2] Write the failing E2E journey `frontend/tests/e2e/stock-us2-delivery.spec.ts` for the US2 Independent Test (scanner simulated with `keyboard.type(ean)` + `Enter` within 50 ms; create-article round trip; a reload in the middle; finalize; stock on the article page), at 360 and 1280 px with axe and the overflow check. — Model: Haiku

### Implementation for User Story 2

- [X] T046 [US2] Implement in `backend/src/Kilian.Api/Stock/StockMovementEndpoints.cs` (with `MovementResponse.cs`): `POST /api/stock-movements` (type, document so far; server sets reason "Einkauf" for deliveries; stamps; `Created` history), `GET /api/stock-movements/{id}` (`ETag`; lines in position order; `available` per line), `PUT /api/stock-movements/{id}` (`If-Match`; load the draft with its lines and counts; `notDraft`; validate with `MovementDocument`; write only the diff; update `LastChanged*`; record or merge the history entry with `MovementHistory` in the same transaction; return the movement), and `GET …/{id}/history`. Validate references inside the transaction (vendor and locations read with `UPDLOCK` when chosen or changed). Until T036 passes. Depends on T034. — Model: Sonnet
- [X] T047 [US2] Implement `backend/src/Kilian.Api/Stock/MovementFinalizer.cs` and `POST /api/stock-movements/{id}/finalize` per research R6 steps 1–7 for deliveries: `UPDLOCK` the movement; validate (`noLines`, `incomplete`, `zeroQuantity`, `articleDeleted`); lock the movement's articles and locations with `UPDLOCK` in ascending id; `locationInactive`; insert ledger rows from `MovementLedger`; set `Status`, `FinalizedAt`, `FinalizedByName`; `Finalized` history; one transaction. Structure it so transfers (T071) and corrections (T078) add their rules without changing the delivery path. Until T037 passes. — Model: Sonnet
- [X] T048 [US2] Implement `backend/src/Kilian.Api/Stock/ArticleLookup.cs` with `GET /api/articles/lookup` (register under the articles route group in `backend/src/Kilian.Api/Articles/ArticleEndpoints.cs` with permission `stockMovements.view`; reuse `Ean` normalisation of feature 004; PK seek on `ArticleEans` for EANs; number exact first, then name `LIKE`, max 50 plus `matchCount`; stock sums from `StockEntries` for the returned ids only), until T038 passes; then run T023. — Model: Haiku
- [X] T049 [P] [US2] Implement `frontend/src/sections/stock/useDecimalConfirm.ts` (with `ConfirmDialog`) until T040 passes. — Model: Haiku
- [X] T050 [P] [US2] Implement `frontend/src/sections/stock/ArticleLookupField.tsx`, `LookupPreviewDialog.tsx` and `CreateArticlePrompt.tsx` until T039 passes. — Model: Haiku
- [X] T051 [US2] Implement `frontend/src/sections/stock/movementDocument.ts` (editor state ⇄ save body, client-side line ids via `crypto.randomUUID()`, client validation mirroring the server codes), `useMovement.ts` (load by id, hold state, apply server responses), `DeliveryHeader.tsx`, `MovementLines.tsx` (+ `.module.css`, delivery columns), `FinalizeDialog.tsx`, and `frontend/src/sections/stock/MovementEditorPage.tsx` (+ `.module.css`) per [contracts/ui-routes.md](./contracts/ui-routes.md#movement-editor-startlieferung-startumlagern-startkorrektur-drafts) and research R12/R13: title, header, lookup field, lines table, sticky action bar (autosave status, "Verwerfen", "Abschließen"), `?addArticle` handling, the finalize flow and the read-only redirect to the details page for finalized movements. Until T043 passes. Depends on T042, T049, T050. — Model: Sonnet
- [X] T052 [US2] Extend `frontend/src/sections/articles/ArticleFormPage.tsx` with the presets and `returnTo` handling until T044 passes. — Model: Haiku
- [X] T053 [US2] Make T045 pass against the locally built image. — Model: Haiku

**Checkpoint**: Deliveries can be recorded and finalized; stock exists in the ledger.

---

## Phase 5: User Story 3 — Drafts survive reloads and can be discarded (Priority: P3)

**Goal**: Drafts are shared, conflict-safe, reload-safe and can be discarded.

**Independent Test**: spec US3 Independent Test (reload, browser restart, continue from the list, discard).

### Tests for User Story 3 (write first, must fail)

- [X] T054 [P] [US3] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Stock/DraftLifecycleTests.cs`: a draft started by User A can be read, saved, finalized and discarded by User B (shared drafts); `DELETE /api/stock-movements/{id}` with `If-Match` → 204, rows and lines gone, history kept with a `Deleted` entry listing the lines as old values, `getStockMovementHistory` still works; the number is not reused by the next movement; `DELETE` stale → 412 with the current movement in the body; missing `If-Match` → 428; finalized → 409 `notDraft`; save of a discarded draft → 404. — Model: Haiku
- [X] T055 [P] [US3] Extend `frontend/tests/unit/stock/useAutosave.test.ts` with failing tests: 412 → warning "Diese Lagerbewegung wurde inzwischen von {by} geändert. Der aktuelle Stand wird angezeigt.", state replaced by the server body, unsent changes dropped; 404 → error "Diese Lagerbewegung gibt es nicht mehr." and navigation to the list; 409 `notDraft` → info and navigation to the details page; unsaved changes → `beforeunload` prompt and router blocker dialog "Änderungen noch nicht gespeichert". — Model: Haiku
- [X] T056 [P] [US3] Write failing Vitest tests `frontend/tests/unit/stock/DiscardMovement.test.tsx`: "Verwerfen" dialog text per UI contract ("{Typ} Nr. {n} mit {lines} Artikeln wird gelöscht. Der Bestand ändert sich nicht."), success message and navigation to the list; drafts show "Begonnen von {by} am {date}, zuletzt geändert von {by} am {date}"; zero axe violations. — Model: Haiku
- [X] T057 [P] [US3] Write the failing E2E journey `frontend/tests/e2e/stock-us3-drafts.spec.ts` for the US3 Independent Test plus a two-context conflict (second browser context edits the same draft → conflict warning), at 360 and 1280 px with axe and the overflow check. — Model: Haiku

### Implementation for User Story 3

- [X] T058 [US3] Implement `DELETE /api/stock-movements/{id}` in `backend/src/Kilian.Api/Stock/StockMovementEndpoints.cs` (draft only, `If-Match`, `Deleted` history entry with the lines, cascade delete) and return the current movement as body of every 412 on movements (`MovementPreconditionFailed`), until T054 passes; then run T023. — Model: Haiku
- [X] T059 [US3] Extend `frontend/src/sections/stock/useAutosave.ts` and `MovementEditorPage.tsx` with the 412/404/`notDraft` paths, the leave guard and the discard flow (`ConfirmDialog`), and the draft stamp line, until T055 and T056 pass. — Model: Haiku
- [X] T060 [US3] Make T057 pass against the locally built image. — Model: Haiku

**Checkpoint**: Drafts are safe for reloads, devices and simultaneous edits.

---

## Phase 6: User Story 4 — Show stock on articles (Priority: P4)

**Goal**: Article details show stock per location and total; the article list and advanced search show the total and filter by stock (and by location in the advanced search).

**Independent Test**: spec US4 Independent Test plus the stock filters (clarification Q3 of `/speckit-clarify`).

### Tests for User Story 4 (write first, must fail)

- [X] T061 [P] [US4] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Articles/ArticleStockTests.cs` (seed ledger rows directly or finalize deliveries through `StockApi`): `getArticle` returns `stock {total, locations}` with only non-zero sums, sorted by location name, deactivated locations flagged; drafts not counted; `listArticles` items have `stockTotal`; `stock=inStock` / `noStock` / `all` filter by total `> 0` / `= 0`; `stockLocationId` keeps articles with stock `> 0` there and adds `stockAtLocation`; invalid `stock` or `stockLocationId` → 400 `invalidValue`; combination with the 004 filters and paging. — Model: Haiku
- [X] T062 [P] [US4] Write failing Vitest tests: `frontend/tests/unit/articles/ArticleListPage.stock.test.tsx` (column "Bestand" right-aligned in quantity format, quick filter "Bestand" with "Alle", "Mit Bestand", "Ohne Bestand" in the address as `stock=inStock|noStock`, reset by "Filter zurücksetzen", page back to 1), `ArticleSearchPage.stock.test.tsx` (fields "Bestand" and "Lagerort" with hint "Nur Artikel mit Bestand an diesem Lagerort.", result columns "Bestand" and "Bestand {Lagerort}"), `ArticleDetailsPage.stock.test.tsx` (section "Bestand" with table Lagerort/Menge, footer "Gesamt", "(deaktiviert)", "Kein Bestand."); zero axe violations. — Model: Haiku
- [X] T063 [P] [US4] Write the failing E2E journey `frontend/tests/e2e/stock-us4-article-stock.spec.ts` for the US4 Independent Test plus the stock filters, at 360 and 1280 px with axe and the overflow check. — Model: Haiku

### Implementation for User Story 4

- [X] T064 [US4] Extend `backend/src/Kilian.Api/Articles/ArticleQuery.cs`, `ArticlePage.cs`, `ArticleResponse.cs`, `ArticleDetails.cs` and `ArticleEndpoints.cs`: parse `stock` and `stockLocationId`; filters as subqueries on `StockEntries` (`SUM(Delta)` per article `> 0` / `= 0`; at the location `> 0`); `stockTotal` (and `stockAtLocation`) by one grouped query over the page's ids; `stock` block in the single read. Until T061 passes; then run T023. — Model: Haiku
- [X] T065 [US4] Extend `frontend/src/sections/articles/ArticleTable.tsx`, `ArticleFilters.tsx`, `articleQuery.ts`, `useArticleList.ts`, `ArticleSearchPage.tsx` and `ArticleDetailsPage.tsx` with the column, filters and block, using `formatQuantity`, until T062 passes. — Model: Haiku
- [X] T066 [US4] Make T063 pass against the locally built image. — Model: Haiku

**Checkpoint**: Stock is visible and filterable.

---

## Phase 7: User Story 5 — Transfer goods between locations (Priority: P5)

**Goal**: Move stock from one location to another, never more than is there.

**Independent Test**: spec US5 Independent Test (5 in "Lager Keller", 7 refused, 3 moved, totals unchanged).

### Tests for User Story 5 (write first, must fail)

- [X] T067 [P] [US5] Extend `backend/tests/Kilian.Api.UnitTests/Stock/MovementDocumentTests.cs` and `MovementLedgerTests.cs` with failing transfer cases: source and destination required, active, different (`destinationLocationId: sameAsSource`); one count per line, `> 0`; reason fixed to "Umlagerung" (a `reasonId` in the body is ignored); ledger `−q` at source and `+q` at destination per line. Implement the transfer parts of `MovementDocument.cs` and `MovementLedger.cs` until they pass. — Model: Haiku
- [X] T068 [P] [US5] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Stock/TransferTests.cs`: create and save a transfer; `available` per line = stock at the source; finalize moves the stock, total unchanged; more than available → 409 `insufficientStock` with `{lineId, articleId, locationId, available}`, nothing written; **race**: two transfers each taking the full source stock finalized in parallel (two `HttpClient`s, `Task.WhenAll`) → exactly one succeeds, the other gets `insufficientStock`, stock never negative; **race**: finalize vs. deactivating the source location in parallel → either the transfer succeeds and the deactivation is refused with `hasStock`, or the deactivation succeeds first and the transfer is refused with `locationInactive`. — Model: Sonnet
- [X] T069 [P] [US5] Write failing Vitest tests `frontend/tests/unit/stock/TransferEditor.test.tsx`: header "Von"/"Nach" (active locations, the other's choice disabled), lookup over all vendors, preview column "Bestand" at the source, lines with "Bestand {Von}" and "Menge", "Nur {n} vorhanden." while typing, no create prompt ("Kein Artikel gefunden."), finalize summary "{lines} Artikel, insgesamt {total} Stück, von {from} nach {to}.", the `insufficientStock` refusal dialog listing the lines; zero axe violations. — Model: Haiku
- [X] T070 [P] [US5] Write the failing E2E journey `frontend/tests/e2e/stock-us5-transfer.spec.ts` for the US5 Independent Test, at 360 and 1280 px with axe and the overflow check. — Model: Haiku

### Implementation for User Story 5

- [X] T071 [US5] Extend `backend/src/Kilian.Api/Stock/MovementFinalizer.cs` and `StockMovementEndpoints.cs` for transfers: server-set reason "Umlagerung"; after locking articles and locations, read the stock sums of all affected (article, location) pairs in one grouped query; any resulting stock below 0 → 409 `insufficientStock`; `available` in reads. Until T068 passes. — Model: Sonnet
- [X] T072 [US5] Implement `frontend/src/sections/stock/TransferHeader.tsx`, the transfer columns in `MovementLines.tsx`, `frontend/src/sections/stock/StockRefusalDialog.tsx` (insufficient stock part), and wire the transfer type into `MovementEditorPage.tsx`, until T069 passes. — Model: Haiku
- [X] T073 [US5] Make T070 pass against the locally built image. — Model: Haiku

**Checkpoint**: Stock can be moved safely between locations.

---

## Phase 8: User Story 6 — Correct stock (Priority: P6)

**Goal**: Corrections with an Admin-defined reason, entered as new count or change, never below zero, recalculated when the stock changed meanwhile.

**Independent Test**: spec US6 Independent Test.

### Tests for User Story 6 (write first, must fail)

- [X] T074 [P] [US6] Extend `backend/tests/Kilian.Api.UnitTests/Stock/MovementDocumentTests.cs` and `MovementLedgerTests.cs` with failing correction cases: reason must be an active Admin-created reason (fixed reasons → `reasonId: notAllowed`), `NULL` allowed in a draft, required to finalize (`incomplete`); each line needs an active `locationId` and `enteredAs`; an article at most once per location (`duplicate`); `newCount = BaseStock + Quantity` must be `≥ 0`; ledger = the signed change at the line's location. Implement the correction parts of `MovementDocument.cs` and `MovementLedger.cs` until they pass. — Model: Haiku
- [X] T075 [P] [US6] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Stock/CorrectionTests.cs`: create, save, finalize a correction with two lines (decrease and increase); below zero → `insufficientStock`; change of 0 → `zeroQuantity`; a line entered as new count whose `BaseStock` differs from the current stock (finalize a delivery in between) → 409 `stockChanged {lines[{lineId, baseStock, currentStock}]}`, nothing written; after saving the recalculated line, finalize succeeds; a line entered as change keeps its change; fixed reason in the body → 409 `reasonId: notAllowed`. — Model: Haiku
- [X] T076 [P] [US6] Write failing Vitest tests `frontend/tests/unit/stock/CorrectionEditor.test.tsx`: reason select of active Admin-created reasons only; without any: "Es gibt noch keinen Bewegungsgrund für Korrekturen." (+ link for Admins); location select next to the lookup; line columns Artikel, Lagerort, Bestand, Neuer Bestand, Änderung; typing one fills the other, "eingegeben" marker; "Der Bestand kann nicht unter 0 fallen (aktuell {n})."; "Bitte eine Änderung eingeben."; the `stockChanged` dialog with "Trotzdem abschließen" saving the recalculated lines and finalizing again; decimal confirmation for changes; zero axe violations. — Model: Haiku
- [X] T077 [P] [US6] Write the failing E2E journey `frontend/tests/e2e/stock-us6-correction.spec.ts` for the US6 Independent Test, at 360 and 1280 px with axe and the overflow check. — Model: Haiku

### Implementation for User Story 6

- [X] T078 [US6] Extend `backend/src/Kilian.Api/Stock/MovementFinalizer.cs` for corrections: reason required and allowed; the `stockChanged` check (step 5 of research R6) before the non-negative check; reuse the transfer's sums and `insufficientStock`. Until T075 passes; then run T023. — Model: Sonnet
- [X] T079 [US6] Implement `frontend/src/sections/stock/CorrectionHeader.tsx`, the correction columns in `MovementLines.tsx`, the `stockChanged` part of `StockRefusalDialog.tsx`, and wire the correction type into `MovementEditorPage.tsx`, until T076 passes. — Model: Haiku
- [X] T080 [US6] Make T077 pass against the locally built image. — Model: Haiku

**Checkpoint**: All three movement types work.

---

## Phase 9: User Story 7 — Review and revert stock movements (Priority: P7)

**Goal**: "Lagerbewegungen" in two sections, movement details, revert via a "Storno" correction, start page tiles with the open count.

**Independent Test**: spec US7 Independent Test.

### Tests for User Story 7 (write first, must fail)

- [X] T081 [P] [US7] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Stock/RevertTests.cs`: revert lines from ledger rows (one line per entry, `EnteredAs = change`, `Quantity = −Delta`, `BaseStock` = current stock); a transfer's revert adds back at the source and takes from the destination; implement the revert builder in `backend/src/Kilian.Api/Stock/MovementLedger.cs` until they pass. — Model: Haiku
- [X] T082 [P] [US7] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Stock/MovementListTests.cs`: `GET /api/stock-movements` returns `open` (all drafts, newest change first, max 200, with `createdBy`, `lastChangedBy`) and `finalized` (newest finalization first, 50 per page, `matchCount`, `pageCount`); filters `status`, `type`, `reasonId`, `locationId` (delivery locations, transfer source/destination, correction lines), `vendorId` apply to both; `sources`/`destinations` and `totalQuantity` per type (corrections sum absolute changes); invalid values → 400; `GET /api/stock-movements/open-count` → `{count}`. — Model: Haiku
- [X] T083 [P] [US7] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Stock/RevertEndpointTests.cs`: `POST …/{id}/revert` on a finalized delivery → 201 correction draft with reason "Storno" (not changeable: a `reasonId` in a later save is ignored), `reverts` set, lines with the opposite changes; the original's read shows `revertedBy` (draft, then finalized); a second revert → 409 `alreadyReverted` with the existing revert; discarding the revert draft allows a new revert; reverting a draft → 409 `notFinalized`; finalizing a revert that would make stock negative → `insufficientStock`. — Model: Haiku
- [X] T084 [P] [US7] Write failing Vitest tests `frontend/tests/unit/stock/MovementListPage.test.tsx` (sections "Offen ({n})" and "Abgeschlossen", columns per UI contract, "storniert" marker, filters in the address, count line and pagination, empty and no-match states), `MovementDetailsPage.test.tsx` (data block, read-only lines, stamps, "Verlauf" with the movement field labels and events "Angelegt", "Geändert", "Abgeschlossen", "Verworfen", "Stornieren" confirmation and navigation to the draft, `alreadyReverted` info), `StartPage.test.tsx` (four tiles, open count "{n} offen" / "1 offen" / "Keine offenen", "Noch kein Lagerort angelegt" without active locations); zero axe violations. — Model: Haiku
- [X] T085 [P] [US7] Write the failing E2E journey `frontend/tests/e2e/stock-us7-list-revert.spec.ts` for the US7 Independent Test, including the start tile count, at 360 and 1280 px with axe and the overflow check. — Model: Haiku

### Implementation for User Story 7

- [X] T086 [US7] Implement `backend/src/Kilian.Api/Stock/MovementQuery.cs`, `MovementPage.cs` and the list and open-count handlers in `StockMovementEndpoints.cs` per research R11 (two sections in one response; location names per page in one extra query; `totalQuantity` by a grouped subquery), until T082 passes. — Model: Haiku
- [X] T087 [US7] Implement `POST /api/stock-movements/{id}/revert` in `StockMovementEndpoints.cs` (finalized only; build lines from the ledger; reason "Storno"; `RevertsMovementId`; map 2601 on the unique index to 409 `alreadyReverted`; `Created` history with `reverts`) and `reverts`/`revertedBy` in movement reads, until T083 passes; then run T023. — Model: Haiku
- [X] T088 [P] [US7] Implement `frontend/src/sections/stock/MovementListPage.tsx` (reusing `ListToolbar`, `Pagination`, the phone filter disclosure of 004) and `frontend/src/sections/stock/movementHistory.ts` (field labels and line entry texts for `HistoryList`), until the list part of T084 passes. — Model: Haiku
- [X] T089 [P] [US7] Implement `frontend/src/sections/stock/MovementDetailsPage.tsx` (details page pattern 3a, `BackLink`, `RelatedLinks` for `reverts`/`revertedBy`, "Stornieren" with `ConfirmDialog`), and the revert title "Storno zu {Typ} Nr. {n}" plus the fixed reason text in `MovementEditorPage.tsx`/`CorrectionHeader.tsx`, until the details part of T084 passes. — Model: Haiku
- [X] T090 [P] [US7] Extend `frontend/src/sections/start/StartPage.tsx` with the four `IndexTile`s (icons package, arrows left-right, sliders, list; lines per UI contract; open count from `/api/stock-movements/open-count`; "Noch kein Lagerort angelegt" when `/api/stock-locations` has no active location), until the start part of T084 passes. — Model: Haiku
- [X] T091 [US7] Make T085 pass against the locally built image. — Model: Haiku

**Checkpoint**: All seven stories complete.

---

## Phase 10: Polish & Cross-Cutting Concerns

- [X] T092 [P] Write and pass `backend/tests/Kilian.Api.IntegrationTests/Stock/FinalizeRaceTests.cs`: double finalize of one draft in parallel → exactly one ledger write; two reverts of one movement in parallel → exactly one draft, the other `alreadyReverted`; after every test in `Stock/` assert that no (article, location) ledger sum is negative (shared helper in `StockApi.cs`). — Model: Sonnet
- [X] T093 [P] Write and pass `backend/tests/Kilian.Api.IntegrationTests/Stock/StockReferenceTests.cs`: deleting an article that only appears in a draft → allowed, the line's article becomes `null` and finalizing gives `articleDeleted`; deleting an article with finalized movements → 409 `hasStockMovements {count}` (extend `ArticleEndpoints.cs` delete with the pre-count and the 547 mapping); deleting a vendor with deliveries → 409 `hasStockMovements` (extend `backend/src/Kilian.Api/Vendors/VendorEndpoints.cs`); the frontend messages of the UI contract for both in `frontend/src/sections/articles/` and `frontend/src/sections/admin/vendors/` with Vitest tests. Run T023 afterwards. — Model: Haiku
- [X] T094 [P] Verify the personal-data and logging rules (Principles III/IV) with tests in `backend/tests/Kilian.Api.IntegrationTests/Stock/StockPrivacyAndLoggingTests.cs` (pattern: `Articles/ArticlePrivacyAndLoggingTests.cs`): `ActorId`/`CreatedById`/`LastChangedById` never serialized; one structured log line per action (`StockMovement {Id} {Number} {Event}` with `Type`, `LineCount`, refusal `Code`); no names, EANs or quantities of individual articles in logs. — Model: Haiku
- [X] T095 [P] Amend `.specify/memory/design-guidelines.md` to 1.6.0 (research R13): start page tiles from `IndexTile` (3c), new section 3h "Movement editor" (header row, lookup field, lines table with inputs, per-line messages, sticky action bar with autosave status), the dialog variants of section 5 (lookup preview, decimal confirmation, finalize summary, stock refusal), quantity format (2), the six new icons (6); changelog entry and reference files under `frontend/src/sections/stock/`. — Model: Haiku
- [X] T096 [P] Review `frontend/src/sections/stock/`, `frontend/src/sections/admin/stockLocations/`, `frontend/src/sections/admin/movementReasons/` and the changed article files for user-facing strings outside `de.ts` and English text; confirm every new unit and E2E test runs axe. — Model: Haiku
- [X] T097 Performance check per [quickstart.md](./quickstart.md) scenario 13: write a throwaway Python script in the scratchpad (run in `docker.io/library/python:3`) that generates SQL for 5.000 articles with 10.000 EANs, 5 locations and 10.000 finalized movements (~150.000 ledger rows); load it into the local `kilian-sql` database; time the listed requests with `curl -w '%{time_total}'` in a container and a 300-line delivery autosave in the browser; record the numbers for the PR description; if a goal (SC-001 < 1 s, SC-003 < 2 s, SC-007 < 1 s) is missed, inspect the query plan and adjust indexes or the query shape in a separate commit (escalate to Sonnet after two failed Haiku attempts, to the maintainer after two failed Sonnet attempts); drop the seeded rows afterwards. Do not commit the script or the data. — Model: Haiku

---

## Phase 11: Full local test run (gate before the PR)

**Purpose**: `CLAUDE.md` "Before submitting a PR": every suite, including the Playwright E2E tests against the locally built image, passes locally. **Do not open or suggest a PR before T098–T104 are all green.** A suite that cannot run locally is named explicitly in the PR description.

- [X] T098 Backend: start (or reuse) `kilian-sql` on `kilian-net` with a generated `KILIAN_SQL_PASSWORD` (never written to files or logs), then run `podman run --rm --network kilian-net -e KILIAN_TEST_SQL="Server=kilian-sql,1433;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True" -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend`; all unit, integration, race and contract tests green. — Model: Haiku
- [X] T099 Migrations: `podman run --rm -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 sh -c "dotnet tool restore && dotnet ef migrations has-pending-model-changes --project backend/src/Kilian.Api"` reports no pending changes. — Model: Haiku
- [X] T100 Frontend: `podman run --rm -v "$PWD":/work -v kilian-node-modules:/work/frontend/node_modules -w /work/frontend docker.io/library/node:24 sh -c "npm ci && npm test && npm run lint && npm run build && npm run api:check"` (unit + component tests with axe, ESLint + Prettier, TypeScript typecheck via `tsc --noEmit` in `build`, generated API types up to date). — Model: Haiku
- [X] T101 Image: `podman build -t kilian:ci .` succeeds. — Model: Haiku
- [X] T102 Start the image as in the CI `image-e2e` job (`.github/workflows/ci.yml`): SQL container on `kilian-net` with a throwaway password, `podman run -d --name kilian-e2e --network kilian-net -p 8080:8080 -e ConnectionStrings__Kilian="Server=kilian-sql,1433;Database=kilian_e2e;User Id=sa;Password=…;TrustServerCertificate=True;Encrypt=True" -e ASPNETCORE_ENVIRONMENT=E2E -e Testing__EnableTestAuth=true -e Auth__TenantId=00000000-0000-0000-0000-000000000000 -e Auth__ClientId=00000000-0000-0000-0000-000000000001 kilian:ci`, and wait until `http://localhost:8080/health/ready` answers. — Model: Haiku
- [X] T103 E2E: run the **whole** Playwright suite (all earlier features and `stock-us1…us7`, `phone` and `desktop` projects, axe and overflow checks) in `mcr.microsoft.com/playwright:v1.64.1-noble` (the version of `@playwright/test` in `frontend/package-lock.json`) with the working directory mounted, `kilian-node-modules` as `node_modules`, and the base URL pointing at the running image (`--network host` or the `kilian-net` address, as the Playwright config expects): `npm ci && npm run e2e`. All green; on failure read `frontend/test-results`, fix, rebuild (T101) and rerun. If the same failure survives two fix attempts, escalate that fix to Sonnet; after two failed Sonnet attempts, ask the maintainer. — Model: Haiku
- [X] T104 Manual scenarios 1–15 of [quickstart.md](./quickstart.md) against the running image (including the negative-stock query of scenario 12); then clean up: `podman rm -f kilian-e2e kilian-sql`, `podman network rm kilian-net` and any volume created only for this run; `git status` shows no `bin/`, `obj/`, `node_modules/`, `dist/`, test results or seed scripts. Write the PR description draft (summary, local results of T098–T104 with the performance numbers of T097, pre-existing failures from T001, suites that could not run locally) and only then suggest opening the PR to the maintainer. — Model: Haiku

---

## Phase 12: Review feedback round 3

**Purpose**: the maintainer's review of the running preview, decided in [change-plan.md](./change-plan.md) (C1–C10). Every task writes or adjusts its tests first (unit, integration, E2E as named), updates nothing outside its listed files except targeted edits in `frontend/src/i18n/de.ts`, and leaves the spec documents to T105. Shared rules: Podman only, nothing committed by subagents, Playwright run only in T112.

- [X] T105 Docs: amend the spec documents to C1–C10. 005: `spec.md` (requirements, user stories US1/US2/US4/US7 scenarios, edge cases, entities), `data-model.md` (Article.ManufacturerNumber, StockMovement without Number, MovementRef), `contracts/openapi.yaml` (articles schemas and errors from 004 as far as 005's contract carries them, `mode` on the lookup, `GET /api/articles/{id}/stock-movements`, `hasStock` on article deactivation, MovementRef, list items without numbers), `contracts/ui-routes.md` (lookup flow, list, details badge, editor titles, article details sections), `quickstart.md` (scenarios 1, 3, 5, 9, 11 and new ones for C8–C10), `research.md` only where a decision is reversed. 004: `specs/004-article-management/` spec, data-model, contracts and quickstart: an "Amended by 005 (2026-11-01)" note plus the changed statements (no article number, manufacturer number, deactivation refused with stock, details layout). Admin tiles (C1) in the spec that introduced them (grep `aktive`). `.specify/memory/design-guidelines.md` to 1.8.0: admin tile count line, fixed shell (C7), details page grid and collapsible sections (C8), status badge on movement titles (C9); changelog entry. — Model: Sonnet
- [X] T106 [P] Admin tiles (C1): all count lines "{n} aktiv" (`frontend/src/i18n/de.ts` keys `adminTiles.*`, the admin index page and its tests, the E2E text checks in `frontend/tests/e2e/us2-shell.spec.ts` and the admin tile specs). — Model: Haiku
- [X] T107 [P] Fixed header and sidebar (C7): shell layout CSS (`frontend/src/shell/`), main element as scroll container from 768 px; check the editor's sticky action bar, `StatusBar` offset, focus scrolling (`scroll-margin-bottom`), the phone menu, dialogs; unit test of the shell structure where useful; an E2E check in `us2-shell.spec.ts` that scrolling a long page keeps the header and sidebar in view (desktop) and no horizontal scrolling at 360 px. — Model: Haiku
- [X] T108 Articles (C2, C3): backend entity, EF configuration (ArticleNumber as a shadow identity property with its indexes, ManufacturerNumber with the filtered unique index), additive migration, create/update validation and the 409 `manufacturerNumberAssigned`, list/search/details responses and sorting without the number, advanced search criterion, history, lookup text search (name or manufacturer number, exact manufacturer number first, no article number), OpenAPI regeneration and frontend API types; frontend: article form field and conflict message, list column "Hersteller-Nr.", details field (in today's layout; T111 rearranges), advanced search field, removal of every article-number display (`ArticleDetailsPage`, `EanListField`, `types.ts`, `client.ts`, lookup preview column, `MovementLines`, `MovementEditorPage`, `ArticleLookupField` and its "Artikelnummer … gehört zu" message); backend and frontend tests; E2E specs that use article numbers. — Model: Sonnet (migration, cross-cutting)
- [X] T109 [P] Delivery lookup flow (C5), after T108: `mode=text` on `GET /api/articles/lookup` (`backend/src/Kilian.Api/Stock/ArticleLookup.cs`), the EAN-miss dialog with "search by name or manufacturer number" and "create with this EAN", the two create buttons for text misses and in the preview, the `manufacturerNumber` preset of the article form (`ArticleFormPage.tsx` presets only), the editor's create handler (`MovementEditorPage.tsx`, the create callback only); files `ArticleLookupField.tsx`, `LookupPreviewDialog.tsx`, `CreateArticlePrompt.tsx`; tests in `ArticleLookupTests.cs`, `ArticleLookupField.test.tsx`, `LookupPreviewDialog.test.tsx`, `CreateArticlePrompt.test.tsx`, `ArticleFormPage.presets.test.tsx`, `stock-us2-delivery.spec.ts`. — Model: Haiku
- [X] T110 [P] Movements (C4, C6, C9), after T108: drop `StockMovements.Number` with a migration, `MovementRef` with `createdAt`, ordering ties by id, titles and messages "{Typ} vom {Datum}, {Uhrzeit}", revert notes, list without number column and without the status filter (date cell links), status badge on details ("Abgeschlossen"/"Storniert") and editor ("Offen"); files under `backend/src/Kilian.Api/Stock/` (not `ArticleLookup.cs`), `frontend/src/sections/stock/` (not the lookup files of T109; in `MovementEditorPage.tsx` only title, badge and messages), start page tile texts if they name numbers; tests in `backend/tests/**/Stock/`, `frontend/tests/unit/stock/`, `stock-us3…us7` E2E specs. — Model: Sonnet (migration)
- [X] T111 [P] Article details and deactivation (C8, C10), after T108: `GET /api/articles/{id}/stock-movements` (new endpoint file under `backend/src/Kilian.Api/Articles/` reading `StockEntries` with the movement, reason and location; pages of 50, newest first), 409 `hasStock` on deactivation in the article endpoints (same transaction, row lock as for locations), the details page grid layout, collapsible "Lagerbewegungen" (loaded on first expand, "Weitere laden") and collapsible "Verlauf" (a reusable `Collapsible` component in `frontend/src/components/`), the refusal message in the list and details actions (`ArticleActionButtons.tsx`, `ArticleDetailsPage.tsx`); tests: integration (endpoint, permission, paging, refusal, race with a delivery finalize), unit (details page, collapsible with axe, refusal), E2E `stock-us4-article-stock.spec.ts` and the article details/deactivation specs. — Model: Sonnet (new UI pattern, locking)
- [X] T112 Gate: the Phase 11 run again (T098–T103) on a fresh E2E database with this session's container names, `dotnet format backend --verify-no-changes`, the restored `frontend/tsconfig.tsbuildinfo`; then restart the maintainer's preview (`kilian-005-app`, Entra IDs, database `kilian_local`) on the new image and leave it running. — Model: Haiku (run by the coordinator)
- [X] T113 Header locking and vendor check (C11, C12): backend save (`PUT /api/stock-movements/{id}`) refuses 409 `vendorMismatch` (line ids) and 409 `headerLocked` (fields), finalize re-checks the vendor match; OpenAPI annotations and regeneration; frontend: vendor, source/destination, correction location and reason disabled with their hints while lines exist (`DeliveryHeader.tsx`, `TransferHeader.tsx`, `CorrectionHeader.tsx`, `MovementEditorPage.tsx`), the refusals handled in autosave and finalize (lines marked, "Abschließen" disabled via `validate()`), lookup gating verified for all three types; docs: spec.md, data-model.md (validation codes), contracts/openapi.yaml, contracts/ui-routes.md, quickstart.md (scenarios 3, 7, 8), design guidelines 3h if the locked-field pattern is new (no version bump beyond 1.8.0 unless needed); tests: integration (save and finalize refusals per type, unlock after removing all lines, revert drafts), unit (locked fields with hints, refusal handling), E2E (stock-us2, us5, us6: field disabled after adding an article, enabled again after removing it). — Model: Sonnet (state handling, server rules)
- [X] T114 Gate: as T112. — Model: Haiku (run by the coordinator)
- [X] T115 Deactivated articles and lookup limits (C13, C14): backend lookup (`ArticleLookup.cs`: `MaxMatches` 20, `input: tooShort` below 3 characters for text lookups), save refuses new lines with deactivated articles and finalize refuses all such lines with 409 `articleInactive` (`StockMovementEndpoints.cs`, `MovementFinalizer.cs`), OpenAPI annotations and regeneration; frontend: lookup field (minimum length message without request, EAN hit on a deactivated article), preview (deactivated rows not selectable, "more than 20" note), refusal handling in autosave and finalize (lines marked, "Abschließen" disabled); docs: spec.md (withdraw the rule that deliveries may add deactivated articles; C13, C14), data-model.md, contracts/openapi.yaml, contracts/ui-routes.md, quickstart.md, research.md R10/R15 where they state the old rule; tests: integration (lookup limit and minimum, save/finalize refusals per type, revert), unit (field, preview, refusals), E2E (stock-us2: deactivated article not selectable, short input message; adjust specs that add deactivated articles). — Model: Sonnet (server rules, state handling)
- [X] T116 Gate: as T112. — Model: Haiku (run by the coordinator)

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: none.
- **Foundational (Phase 2)**: depends on T001; blocks every story. Internal order: T002–T007 (tests, parallel) → T008–T012 (parallel) → T013 → T014 → T015; frontend T016–T018 (parallel) → T019, T020; T023 after T013 (and again after each API change); T021, T022 after T023.
- **US1 (Phase 3)**: after Phase 2.
- **US2 (Phase 4)**: after Phase 2; uses locations from US1 in its tests (seed them through the database if US1 is not done).
- **US3 (Phase 5)**: after US2 (extends the save endpoint, `useAutosave` and the editor).
- **US4 (Phase 6)**: after Phase 2; tests seed ledger rows directly, so it can run in parallel with US2/US3 (shared-file rule: `ArticleEndpoints.cs`, `openapi.json`, `schema.d.ts`).
- **US5 (Phase 7)**: after US2 (finalizer, editor, lookup).
- **US6 (Phase 8)**: after US5 (reuses the stock sums and `insufficientStock` in the finalizer).
- **US7 (Phase 9)**: list and start tiles after US2; revert after US6 (a revert is a correction).
- **Polish (Phase 10)**: after all stories.
- **Full local test run (Phase 11)**: after Phase 10; the PR is suggested only after T104.

### User Story Dependencies

```text
Phase 2 ──► US1 (master data)
   │
   ├──► US2 (delivery: save, finalize, lookup, editor) ──► US3 (drafts: conflicts, discard)
   │                    │
   │                    └──► US5 (transfer) ──► US6 (correction) ──► US7 revert
   │                    └──────────────────────────────────────────► US7 list, tiles
   └──► US4 (stock on articles; seeds ledger rows itself)
```

### Within Each User Story

- Tests first and failing → domain helpers (`MovementDocument`, `MovementLedger`, `MovementHistory`) → endpoint handlers → regenerate `openapi.json`/`schema.d.ts` (T023) → hooks and components → editor/page → E2E against the image.

### Parallel Opportunities

- Phase 2: T002–T007 together; T008–T012 together; T016–T018 together.
- In each story, every [P] test task together, then the [P] building blocks (e.g. US2: T049, T050 alongside T046–T048).
- US1 and US4 can run in parallel with US2 once Phase 2 is done (observe the shared-file rule).
- US7's list (T082, T084, T086, T088, T090) can start after US2, in parallel with US5/US6.

---

## Parallel Example: User Story 2

```bash
# Tests together (Haiku unless noted):
Task: "Unit MovementLedgerTests.cs (delivery)"          # Haiku  (T035)
Task: "Integration DeliveryDraftTests.cs"               # Haiku  (T036)
Task: "Integration FinalizeDeliveryTests.cs"            # Haiku  (T037)
Task: "Integration ArticleLookupTests.cs"               # Haiku  (T038)
Task: "Vitest lookup field / preview / prompt"          # Haiku  (T039)
Task: "Vitest useDecimalConfirm"                        # Haiku  (T040)
Task: "Vitest useAutosave"                              # Haiku  (T041)
Task: "Vitest DeliveryEditor, ArticleFormPage presets"  # Haiku  (T043, T044)
Task: "E2E stock-us2-delivery.spec.ts"                  # Haiku  (T045)

# Then: T034 MovementDocument + MovementHistory (Sonnet) → T046 save endpoint (Sonnet) → T047 finalizer (Sonnet)
#       T048 lookup, T049, T050, T052 (Haiku, parallel) → T042 useAutosave (Sonnet) → T051 editor page (Sonnet)
```

## Parallel Example: User Story 7

```bash
Task: "Unit RevertTests.cs"                 # Haiku (T081)
Task: "Integration MovementListTests.cs"    # Haiku (T082)
Task: "Integration RevertEndpointTests.cs"  # Haiku (T083)
Task: "Vitest list / details / start page"  # Haiku (T084)
Task: "E2E stock-us7-list-revert.spec.ts"   # Haiku (T085)
# then T086, T087 (backend) and T088–T090 (frontend, parallel), all Haiku
```

---

## Implementation Strategy

### MVP First (User Story 1 only)

1. Phase 1 (baseline) and Phase 2 (permissions, migration with fixed reasons, shells).
2. Phase 3: locations and reasons in the admin section.
3. **Stop and validate** with the US1 Independent Test and quickstart scenario 1.

The first increment useful in the shop is US1 + US2 + US4 (record deliveries and see the stock).

### Incremental Delivery

1. Setup + Foundational → shells visible.
2. US1 master data → validate (MVP).
3. US2 delivery → validate (SC-001, SC-002).
4. US3 drafts → validate (SC-003).
5. US4 stock on articles → validate (SC-004).
6. US5 transfer → validate (SC-005).
7. US6 correction → validate.
8. US7 list and revert → validate (SC-006, SC-008).
9. Polish (races, references, privacy, guidelines, performance), then **Phase 11 full local test run including E2E**, then suggest the PR.

### Model budget

- 104 tasks: **93 Haiku**, **11 Sonnet**, **0 Opus**.
- Sonnet only for: T014–T015, T034, T042, T046, T047, T071, T078, T051, T068, T092 (see "Format" above).
- Escalation: Haiku → Sonnet after two failed attempts; Sonnet → maintainer after two failed attempts.

## Notes

- [P] tasks = different files, no dependencies on incomplete tasks.
- Commit after each task or logical group; stop at any checkpoint to validate the story on its own.
- The migration is additive; rollback by image alone stays possible (plan, Workflow gates).
