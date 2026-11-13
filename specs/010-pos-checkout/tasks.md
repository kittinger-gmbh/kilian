---

description: "Task list for the point of sale and checkout (Kassa)"
---

# Tasks: Point of Sale and Checkout (Kassa)

**Input**: Design documents from `/specs/010-pos-checkout/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/openapi.yaml](./contracts/openapi.yaml), [contracts/pos-math.json](./contracts/pos-math.json), [contracts/ui-routes.md](./contracts/ui-routes.md), [quickstart.md](./quickstart.md)

**Tests**: INCLUDED. Constitution Principle I (Test-First): every story starts with failing tests (xUnit unit and integration against real SQL Server, Vitest + Testing Library + `vitest-axe`, Playwright + axe). The shared money fixture [contracts/pos-math.json](./contracts/pos-math.json) is tested on both sides before `PosMath` / `posMath.ts` exist.

**Organization**: Grouped by user story (US1–US7 of the spec). Paths are relative to the repository root.

**Phase order differs from the priority order on purpose** (dependencies, not importance): US4 (accounts and registers, P4) comes first because a register must exist before anything can be sold ("Story 4 provides the setup", spec US1); US3 (overview, P3) comes before US2 (closing, P2) because the closing screen shows the overview figures. The backend tests of US1–US3 and US5–US7 create registers through the test helper of T008 (direct `KilianDbContext` inserts), not through the admin screens.

## Format: `- [ ] [ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: US1–US7 (user story phases only)
- **Model**: the most cost-effective of Haiku and Sonnet for each task (rule in `CLAUDE.md`, "Model choice for tasks"). **Haiku is the default. Opus is never used.**

## Model policy and escalation

- **Haiku (default)**: everything fully specified by this file and the design documents: tests, records and DTOs, simple CRUD and endpoints, validation, routes, texts (`de.ts`), small components and pages that follow an existing pattern, the design-guideline section, fixture copying, regenerating API types, running the test suites and the Podman verification.
- **Sonnet**: only where Haiku is likely to fail and a retry costs more:
  - transactions and row locking: `RegisterLedger`, `SaleRecorder` (finalize and cancellation), lock order in `RowLocks`, register endpoints with deactivation/delete guards, location deactivation guard, day closing and reopening under the state lock;
  - race and concurrency tests: parallel sales, repeated finalize id, close-vs-sale, double cancel, parallel withdrawals, register-vs-location races;
  - the EF migration and the in-place changes to `ProceedsAccounts` (nullable tax rate, range `CHECK`, ripple through categories and the import tool);
  - `PosMath` / `posMath.ts` (largest-remainder distribution, rounding vectors);
  - new UI patterns and complex state: touch `NumberPad`, basket reducer, sales screen with leave guard, payment step, `DenominationCount` and the closing screen.
- **Escalation**: if a Haiku task fails twice (tests stay red, or the result contradicts the design documents), rerun it with Sonnet. If a task fails twice on Sonnet, stop work on it, leave it unchecked and ask the maintainer with a short summary (what was tried, which tests fail, the suspected cause); independent tasks may continue. **Never switch to Opus.** Record every escalation in the PR description (T144).

## Rules for every task

- Follow `CLAUDE.md`: **install nothing on the host**; run Node, .NET and SQL Server in Podman (`--rm`, named volumes `kilian-node-modules`, `kilian-nuget`). Backend tests need `KILIAN_TEST_SQL` pointing at the `kilian-sql` container on `kilian-net` (on Apple silicon without Rosetta use `mcr.microsoft.com/azure-sql-edge:latest`). Never run `npm ci`, `npm install` or `dotnet restore` directly on the host. Check `git status` afterwards; never commit `bin/`, `obj/`, `dist/`, `node_modules/` or caches.
- UI work follows `.specify/memory/design-guidelines.md` (colours, tables, dialogs, status bar, German texts, accessibility); the vendor page is the reference implementation, section 3p (T003) governs the touch layout. All texts live in `frontend/src/i18n/de.ts` with the binding wording of [contracts/ui-routes.md](./contracts/ui-routes.md); API and data names are English.
- Backend code style follows `backend/src/Kilian.Api` (file-scoped namespaces, XML summaries on public types, `sealed`, nullable, warnings as errors). Handlers use `KilianDbContext` directly; user transactions run inside `Database.CreateExecutionStrategy().ExecuteAsync(...)` and lock in the order **register → register state → articles → locations** (research R6, T020).
- Money is `decimal(9,2)`, counts `decimal(5,1)`; the server recomputes every amount with `PosMath` and ignores client totals (research R7).
- Tests are written first and MUST fail for the right reason before the implementation task starts. `OpenApiContractTests` stays red for the 010 paths until the last endpoint exists (T130); that is expected, do not "fix" it earlier.
- Shared files touched by several tasks (`backend/src/Kilian.Api/Program.cs`, `backend/src/Kilian.Api/Data/KilianDbContext.cs`, `backend/src/Kilian.Api/Pos/SaleRecorder.cs`, `backend/src/Kilian.Api/Pos/SaleDocument.cs`, `frontend/src/routes.tsx`, `frontend/src/i18n/de.ts`, `frontend/src/sections/pos/SalePage.tsx`, `frontend/src/sections/pos/basketReducer.ts`, `frontend/src/shell/sections.ts`) are edited by one task at a time: the tasks that edit them are not marked [P] against each other.
- Regenerating API types: after the backend builds, `backend/src/Kilian.Api/openapi.json` is regenerated by the build; then `npm run api:generate` (Node container) refreshes `frontend/src/api/schema.d.ts`; `npm run api:check` must pass.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Green baseline, the shared fixture, the guideline section the UI tasks refer to.

- [X] T001 Run the baseline from `CLAUDE.md`: create `kilian-net`, start `kilian-sql` with a generated password, run `dotnet test backend` with `KILIAN_TEST_SQL` and the frontend `npm ci && npm test && npm run lint` in Podman; record any pre-existing failure for the PR description instead of fixing it here (note whether `OpenApiContractTests` already reports the unimplemented 010 paths). Leave the SQL container running for later tasks. — Model: Haiku
- [X] T002 Copy `specs/010-pos-checkout/contracts/pos-math.json` to `backend/tests/Fixtures/pos-math.json` (canonical test copy, the spec file stays the source) and add it to `backend/tests/Kilian.Api.UnitTests/Kilian.Api.UnitTests.csproj` as `<Content Include="..\Fixtures\pos-math.json" CopyToOutputDirectory="PreserveNewest" />`. The frontend suite reads the same file by relative path (`../backend/tests/Fixtures/pos-math.json` from `frontend/`, available because Podman mounts the whole checkout). — Model: Haiku
- [ ] T003 Add guideline section **3p "Kassa"** to `.specify/memory/design-guidelines.md` and raise its version to 1.14.0 (research R11, FR-045/046): primary targets 56 × 56 px, other targets ≥ 44 px, 8 px gaps; total and change in 2.5 rem semibold tabular figures; two columns ≥ 1024 px (basket left, actions right), stacked below with a sticky action bar; `NumberPad` (0–9, ",", "−" where allowed, backspace, "OK") in a dialog; scan field always present, refocused after each action, `inputmode="none"` on coarse pointers with a "Tastatur" toggle; register tiles with status text plus icon; basket line layout (struck-through amount, "Rücknahme" tag); denomination grid. Add the new files to "Reference files". — Model: Haiku

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Money math on both sides, day rules, permissions, the data model and migration, lock order, `NumberPad`, shared texts and the "Kassa" section. Shared by every story.

**⚠️ CRITICAL**: No user story work can begin until T004–T024 are complete.

### Tests first

- [X] T004 [P] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Pos/PosMathTests.cs` that load `backend/tests/Fixtures/pos-math.json` and check every vector group (`lineAmount`, `lineTotal`, `percentDiscount`, `distribution`, `taxFromGross`, `quickSelects`, `denominationsCents`) against `PosMath` (research R7); add property checks for `distribution`: shares sum exactly to the discount, none negative, none more than one cent from `discount × total_i / subtotal`, ties go to the first line. — Model: Haiku
- [X] T005 [P] Write failing tests `frontend/tests/unit/pos/posMath.test.ts` that load `../backend/tests/Fixtures/pos-math.json` (relative to `frontend/`) and check the same vector groups against `frontend/src/sections/pos/posMath.ts`, plus the same distribution properties as T004. — Model: Haiku
- [X] T006 [P] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Pos/DayRulesTests.cs` for `DayRules` (research R5, data-model "State transitions"): `OpenDayId` day older than today → `dayNotClosed {date}`; today's day closed → `dayClosed`; no day → create today's with `OpeningBalance = Balance`; open earlier day with later closing allowed; today's open day reused; the 23:59:58 / 00:00:01 edge uses the given instant, not a device clock. — Model: Haiku
- [X] T007 [P] Extend `backend/tests/Kilian.Api.UnitTests/Auth/PermissionTests.cs` and `frontend/tests/unit/permissions.test.tsx`: `sections.pos.view`, `pos.sell`, `registers.view` for Admin and User; `registers.manage` Admin only (research R1); unknown permissions still denied by default. — Model: Haiku
- [X] T008 [P] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Pos/PosSchemaTests.cs` with a test helper `backend/tests/Kilian.Api.IntegrationTests/Pos/PosTestData.cs` (`SeedRegister(location, account)`, `SeedAssetAccount`, `SeedArticle…`, direct `KilianDbContext` inserts): `RegisterStates.Balance >= 0` CHECK; unique (`RegisterId`, `Number`); unique filtered index on `CancelsTransactionId`; `ProceedsAccounts` CHECK accepts 2700 without tax rate and 4020 with, refuses 3000, refuses 2700 with and 4020 without a tax rate; unique `Registers.NameKey` ignoring case; `NO ACTION` FKs refuse deleting an article, tax rate, account, location or register that a transaction refers to; cascade from `Registers` to `RegisterStates` only. — Model: Haiku
- [X] T009 [P] Write failing component tests `frontend/tests/unit/pos/NumberPad.test.tsx`: keys 0–9, decimal comma, "−" only when allowed, backspace, "OK"; hardware keyboard types into the same value; max decimals respected; every button ≥ 56 px class; focus trap and Escape inside the dialog; `vitest-axe` clean. — Model: Haiku
- [X] T010 [P] Update `frontend/tests/unit/MainNav.test.tsx`, `frontend/tests/unit/Sidebar.test.tsx`, `frontend/tests/unit/AppShell.test.tsx` and `frontend/tests/unit/start/` (start page) to expect the section "Kassa" after "Start" for both roles and the start tile "Kassa" ("Verkaufen und Kassa abschließen"), not shown without `sections.pos.view`. — Model: Haiku
- [X] T011 [P] Create the E2E helper `frontend/tests/e2e/posHelpers.ts`: seed tax rates, accounts, location, register and articles through the API (pattern of `frontend/tests/e2e/seedTaxRate.ts`, `freeMasterData.ts`), `expectTouchTargets(page, {primary: 56, other: 44, gap: 8})`, `expectNoHorizontalOverflow(page)`, axe run, and projects/viewports for 360, 1024 (touch emulation, `hasTouch`) and 1280 px. — Model: Haiku

### Implementation

- [X] T012 Implement `backend/src/Kilian.Api/Pos/PosMath.cs` (pure, static; research R7): line amount (round half away from zero), line total (sign-aware line discount), percent discount, largest-remainder `Distribute` in integer cents (fraction = `discount × total_i mod subtotal`, ties first in basket order), tax from gross, quick selects, until T004 passes. — Model: Sonnet
- [X] T013 Implement `frontend/src/sections/pos/posMath.ts` with the same functions on integer cents (no floating point for money; German formatting helpers `formatEuro`/count format stay in their existing modules), until T005 passes. — Model: Sonnet
- [X] T014 [P] Implement `backend/src/Kilian.Api/Pos/DayRules.cs` (pure: given state, today and now returns `UseDay`/`CreateDay`/`Refuse(dayClosed|dayNotClosed, date)`) until T006 passes. — Model: Haiku
- [X] T015 [P] Add the four permissions to `backend/src/Kilian.Api/Auth/Permissions.cs` and to the Admin and User role sets (R1), until T007 (backend part) passes. — Model: Haiku
- [X] T016 [P] Create the entities and enums in `backend/src/Kilian.Api/Registers/Register.cs` and `backend/src/Kilian.Api/Pos/` (`RegisterState.cs`, `RegisterDay.cs`, `RegisterDayClosing.cs`, `RegisterTransaction.cs` with `TransactionKind`, `DiscountKind`, `PaymentMethod`; `RegisterSaleLine.cs`, `RegisterSaleTaxTotal.cs`) with the columns of [data-model.md](./data-model.md); XML summaries; no EF configuration yet. — Model: Haiku
- [X] T017 Change `backend/src/Kilian.Api/ProceedsAccounts/ProceedsAccount.cs` in place (research R2): `TaxRateId` becomes `Guid?`, add derived `Kind` (`Asset` 2000–2999, `Proceeds` 4000–4999), keep the class name; fix every compile and nullable fallout in `backend/src/Kilian.Api/ProceedsAccounts/`, `backend/src/Kilian.Api/Categories/`, `backend/src/Kilian.Api/TaxRates/` and the legacy import tool `backend/src/Kilian.Import/` (it only creates 4xxx accounts and must keep working); existing tests of 003 and 009 stay green. — Model: Sonnet
- [X] T018 Configure the model in `backend/src/Kilian.Api/Data/KilianDbContext.cs`: seven new `DbSet`s with keys, indexes (unique `Registers.NameKey`, `(RegisterId, Number)`, `(DayId, Number DESC)` including `Kind, Amount, RecordedAt`, `RegisterDayClosings (RegisterId, ClosedAt DESC)`, filtered unique `CancelsTransactionId`), `CHECK`s tying the nullable `RegisterTransactions` columns to `Kind`, `Balance >= 0`, FKs `NO ACTION` (cascade only `RegisterStates`), replace `CK_ProceedsAccounts_AccountNumber` by the range and tax-rate `CHECK`s of R2, `MovementType.Sale = 4` in `backend/src/Kilian.Api/Stock/StockMovement.cs`, `HistoryEntityType.Register = 9` in `backend/src/Kilian.Api/History/HistoryEntry.cs`. — Model: Sonnet
- [X] T019 Generate the migration `AddPointOfSale` in `backend/src/Kilian.Api/Data/Migrations/` in the SDK container (`dotnet ef migrations add AddPointOfSale --project backend/src/Kilian.Api`), review that it is additive apart from the `TaxRateId` nullability and the replaced `CHECK`, and that `dotnet ef migrations has-pending-model-changes` is clean; T008 must pass against it. — Model: Sonnet
- [X] T020 Extend `backend/src/Kilian.Api/Data/RowLocks.cs`: document the lock order register → register state → articles → locations (next to the existing order) and add helpers `LockRegisterAsync` and `LockStateAsync` (`WITH (UPDLOCK, ROWLOCK)`, state keyed by `RegisterId`), throwing without an active transaction as the existing `LockAsync` does. — Model: Sonnet
- [X] T021 [P] Create `backend/src/Kilian.Api/Pos/PosRefusal.cs` (409 body `{code, …extras}` for the codes of [data-model.md](./data-model.md#refusal-codes-409-posrefusal) plus `noOpenDay` from the OpenAPI contract, mapped to `ProblemDetails`-style JSON as in `MovementRefusal`) and `backend/src/Kilian.Api/Pos/PosLog.cs` (source-generated `LoggerMessage`s: `RegisterTransaction {RegisterId} {Number} {Kind}`, `LineCount`, refusal `Code`, day close/reopen events; no article names, no amounts of individual customers; constitution III). — Model: Haiku
- [X] T022 Implement `frontend/src/components/NumberPad.tsx` and `NumberPad.module.css` (research R11): props `value`, `onChange`, `allowNegative`, `maxDecimals`, `integerOnly`, opens in the existing dialog component, 56 px keys, hardware keyboard input into the same field, `aria` labels, until T009 passes. — Model: Sonnet
- [X] T023 Add all texts of [contracts/ui-routes.md](./contracts/ui-routes.md) and the validation/refusal messages of [data-model.md](./data-model.md) to `frontend/src/i18n/de.ts` (`pos.*`, `registers.*`, `accounts.*` renamed from "Erlöskonten" to "Konten", type labels "Aktivkonto"/"Erlöskonto", range message, refusal texts per code, aria-live announcements). — Model: Haiku
- [X] T024 Add the section "Kassa" (`/kassa`, `sections.pos.view`, after "Start") to `frontend/src/shell/sections.ts` with the register sidebar entries Verkauf / Übersicht / Tagesabschlüsse / Tagesabschluss / Kasse wechseln (permission `pos.sell`), add the new permissions to the `Permission` type in `frontend/src/session/hasPermission.ts`, and add the start tile "Kassa" in `frontend/src/sections/start/StartPage.tsx`, until T007 (frontend part) and T010 pass. Routes themselves are added by the stories. — Model: Haiku

**Checkpoint**: the model migrates, math is tested on both sides, `NumberPad` exists, the section is visible; no endpoint yet.

---

## Phase 3: User Story 4 - Set up registers and cash accounts (Priority: P4, but required first) 🎯 MVP part 1

**Goal**: Accounts 2000–2999 next to 4000–4999, "Konten" in the UI, Admin management of registers with the deletion, deactivation and location guards.

**Independent Test**: Add account 2700 without tax rate, check 2700 is not offered for categories and 4020 not for registers; add two registers on the same location and account, both 0,00 €; deactivating the location is refused; deactivate one register and it leaves the selection list (spec US4).

### Tests for User Story 4

- [X] T025 [P] [US4] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/ProceedsAccounts/AccountKindTests.cs`: `Kind` from the number (2000, 2999 → Asset; 4000, 4999 → Proceeds; 1999, 3000, 5000 → none/refused), tax-rate rule per kind. — Model: Haiku
- [X] T026 [P] [US4] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/ProceedsAccounts/AssetAccountTests.cs`: create 2700 without tax rate → 201 with `kind: asset`; with `taxRateId` → `taxRateId: notAllowed`; 4020 without → `required`; 3000 → `accountNumber: outOfRange` naming both ranges; uniqueness of number and name across kinds; `GET ?kind=asset|proceeds`; `createCategory`/`updateCategory` with an asset account → `accountId: accountKind`; delete refused with `inUse` counting registers (and categories) ; existing 003 behaviour unchanged. — Model: Haiku
- [X] T027 [P] [US4] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Registers/RegisterAuthorizationTests.cs`: 401 without token; `registers.view` for both roles; create/update/delete/active/history `registers.manage` Admin only (403 for User). — Model: Haiku
- [X] T028 [P] [US4] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Registers/RegisterEndpointsTests.cs`: create (balance 0,00, `dayStatus: none`, ETag), duplicate name ignoring case and trim → 409 `nameTaken`, name 1–100, location/account `notFound`/`inactive`/`accountKind`, two registers on the same location and account, `If-Match` 428/412, history entries (created, changed, deactivated, reactivated, deleted), deactivate refused with `dayOpen` while a day is open, delete refused with `hasRegisterTransactions`, delete of an untouched register removes its state row, `accountLocked` after the first transaction, location change allowed. — Model: Haiku
- [X] T029 [P] [US4] Write failing race tests `backend/tests/Kilian.Api.IntegrationTests/Registers/RegisterRaceTests.cs`: deactivating a location while a register is created or moved to it in parallel (exactly one outcome, never an active register on an inactive location); deactivating a register while its first sale is recorded (lock order register → state, no deadlock); parallel create with the same name (one 201, one 409). — Model: Sonnet
- [X] T030 [P] [US4] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/StockLocations/StockLocationRegisterTests.cs`: deactivating a location used by an active register → 409 `usedByRegisters {names}` naming all of them; allowed again after the registers got another location or were deactivated; only active locations accepted for registers. — Model: Haiku
- [X] T031 [P] [US4] Write failing component tests in `frontend/tests/unit/admin/registers/` (list per design-guidelines section 3, search, "Deaktivierte anzeigen", form dialog with active locations and asset accounts only, account disabled with hint after the first transaction, details page with history, refusal messages `dayOpen`/`hasRegisterTransactions`/`nameTaken`, confirmations per section 5, axe) . — Model: Haiku
- [X] T032 [P] [US4] Write failing component tests in `frontend/tests/unit/admin/proceedsAccounts/` (column "Typ", segmented filter Alle/Aktivkonten/Erlöskonten, form shows the type after four digits, tax rate only for 4xxx, out-of-range message) and `frontend/tests/unit/categories/` (category form offers only proceeds accounts); update `frontend/tests/unit/AdminPage.test.tsx` (tiles "Konten" and "Kassen" with "{n} aktiv"). — Model: Haiku
- [X] T033 [P] [US4] Write failing E2E `frontend/tests/e2e/pos-us4-setup.spec.ts` (quickstart scenarios 1–2 at 360, 1024, 1280 px with axe) and update `frontend/tests/e2e/master-data-us2-proceeds-accounts.spec.ts` and `frontend/tests/e2e/admin-tiles.spec.ts` for the rename to "Konten" and the redirect `/admin/erloeskonten` → `/admin/konten`. — Model: Haiku

### Implementation for User Story 4

- [X] T034 [US4] Change `backend/src/Kilian.Api/ProceedsAccounts/` in place (research R2): `ProceedsAccountInput`/`UpdateInput` with optional `taxRateId`, validation `required`/`notAllowed`/`outOfRange`, `kind` and nullable `taxRate` in `ProceedsAccountResponse`, `?kind=` filter on the list, delete refusal counting registers and sale lines, history for the changed fields, until T025 and T026 (accounts part) pass. — Model: Sonnet
- [X] T035 [P] [US4] Make `backend/src/Kilian.Api/Categories/` accept only active proceeds accounts (`accountId: accountKind`) and add `kind` to the account reference in category responses, until the category cases of T026 pass. — Model: Haiku
- [X] T036 [P] [US4] Create `backend/src/Kilian.Api/Registers/RegisterInput.cs`, `RegisterResponse.cs` (with `balance`, `dayStatus` from the state/day rows, `location`/`account` refs) and `RegisterHistory.cs` (`Created`, `Changed`, `Deactivated`, `Reactivated`, `Deleted` with `HistoryEntityType.Register`), vendor shape. — Model: Haiku
- [X] T037 [US4] Implement `backend/src/Kilian.Api/Registers/RegisterEndpoints.cs` (`listRegisters`, `createRegister`, `getRegister`, `updateRegister`, `deleteRegister`, `setRegisterActive`, `getRegisterHistory` per [contracts/openapi.yaml](./contracts/openapi.yaml)): ETag/`If-Match`, creating the `RegisterStates` row with the register, locking register then location on create/update (T020), `dayOpen`, `accountLocked`, `hasRegisterTransactions`, `nameTaken`, until T027, T028 and T029 pass. — Model: Sonnet
- [X] T038 [US4] Change `backend/src/Kilian.Api/StockLocations/StockLocationEndpoints.cs`: deactivation locks the location, then checks active registers and answers 409 `usedByRegisters {names}`, until T030 and T029 pass. — Model: Sonnet
- [X] T039 [US4] Register `MapRegisters()` in `backend/src/Kilian.Api/Program.cs` and add the OpenAPI documentation helpers (`backend/src/Kilian.Api/Hosting/OpenApiExtensions.cs` pattern, body limit 16 KB, `If-Match` documentation). — Model: Haiku
- [X] T040 [P] [US4] Change `frontend/src/sections/admin/proceedsAccounts/` ("Konten"): "Typ" column, segmented filter, form with type hint and tax rate only for 4xxx (`accountNumber.ts`), out-of-range message, texts in `de.ts`, until T032 (accounts part) passes. — Model: Haiku
- [X] T041 [P] [US4] Change the category form in `frontend/src/sections/admin/categories/` to offer only active proceeds accounts (uses `kind` of the account reference), until T032 (categories part) passes. — Model: Haiku
- [X] T042 [P] [US4] Create `frontend/src/sections/admin/registers/` (`RegisterList.tsx`, `RegisterFormDialog.tsx`, `RegisterDetailsPage.tsx`, `useRegisters.ts`, `registerHistory.ts`, `confirmTexts.ts`; pattern of `frontend/src/sections/admin/proceedsAccounts/`) until T031 passes. — Model: Haiku
- [X] T043 [US4] Add the routes `/admin/kassen[/:id]` and `/admin/konten[/:id]` (the old `/admin/erloeskonten[/:id]` redirects with replace) to `frontend/src/routes.tsx`, route titles in `frontend/src/shell/useRouteTitle.ts`, the tiles "Konten" and "Kassen" ("{n} aktiv", `useActiveCount.ts`) in `frontend/src/sections/admin/AdminPage.tsx` and the admin sidebar links in `frontend/src/shell/sections.ts`, until T032 (tiles) and T033 pass. — Model: Haiku
- [X] T044 [US4] Amend the contract files of the earlier features that the header of [contracts/openapi.yaml](./contracts/openapi.yaml) names for accounts, categories, locations and history (`ProceedsAccount*`, `AccountKind`, `AccountRef`, `MasterDataRefusal`, `HistoryEntityType`, `createCategory`/`updateCategory`, `setStockLocationActive`; find the files with `grep -l` in `specs/*/contracts/openapi.yaml`), regenerate `openapi.json` and `frontend/src/api/schema.d.ts` (see rules), `OpenApiContractTests` register/account paths green. — Model: Haiku
- [X] T045 [US4] Run the US4 suites in Podman (backend tests of T025–T030 with `KILIAN_TEST_SQL`, frontend tests of T031–T032, lint, typecheck, `api:check`) and report red tests; the E2E T033 runs with the full E2E in T141. — Model: Haiku

**Checkpoint**: an Admin can set up accounts and registers; registers can be listed and read by both roles.

---

## Phase 4: User Story 1 - Sell articles at a register (Priority: P1) 🎯 MVP part 2

**Goal**: Select a register, scan or search articles into a basket held in the browser, line discounts, counts and returns, pay cash, finalize: stock, balance, numbered record and tax totals follow, idempotently.

**Independent Test**: With one register and articles with stock, scan two articles, scan the first again, set the second's count to 3, discount 1,00 €, pay with "50 €", check change, finalize; stock fell by 2 and 3, the balance rose by the total, the sale has number 1 (spec US1; [quickstart.md](./quickstart.md) scenarios 3, 5, 7).

### Tests for User Story 1

- [ ] T046 [P] [US1] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Pos/SaleDocumentTests.cs` for `SaleDocument.Validate` (without transaction discount): `lines` required, > 200 `tooMany`, `duplicateArticle`; `count` zero/outOfRange/tooManyDecimals (0,25 refused, 1,5 and −0,5 allowed); `unitPrice` outOfRange; `lineDiscount` negative/tooManyDecimals/exceedsLine; `given` belowTotal and `notAllowed` for total ≤ 0. — Model: Haiku
- [ ] T047 [P] [US1] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Pos/SaleEndpointTests.cs` (quickstart scenario 5 numbers): number 1.., balance, `BalanceAfter`, turnover total, lines copy name/EAN/tax rate/account at finalize, tax totals (gross/net/tax per rate, sum = total), one finalized `Sale` movement with reason "Verkauf" and ledger rows, stock may become negative, return line raises stock, total 0,00 allowed, negative total allowed (Auszahlung) while cash suffices, client totals ignored, price as sent accepted if 0 < price ≤ 99.999,99, `given`/`change` stored, 201 with `Location`, 404 for unknown register. — Model: Haiku
- [ ] T048 [P] [US1] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Pos/SaleRefusalTests.cs`, one per code: `registerInactive`, `dayClosed`, `dayNotClosed {date}`, `articleInactive {articleId,name}`, `articleDeleted`, `insufficientCash {available}`, `given` below total (400), 413 over 64 KB, 415; nothing recorded in any refusal (no number consumed, no stock change). — Model: Haiku
- [ ] T049 [P] [US1] Write failing tests `backend/tests/Kilian.Api.IntegrationTests/Pos/SaleIdempotencyTests.cs`: repeating the same `id` returns 200 with the same number and records nothing twice (no second movement, balance once); the same id on another register → 409 `idConflict`; two parallel requests with the same id → exactly one 201 and one 200, one number consumed. — Model: Sonnet
- [ ] T050 [P] [US1] Write failing race tests `backend/tests/Kilian.Api.IntegrationTests/Pos/SaleRaceTests.cs`: 10 parallel sales on one register → numbers 1–10 without gaps or duplicates and exact balance/turnover; parallel sales of the same article from two registers both succeed and the stock equals before minus both; a sale racing a deactivation of its article → either recorded before or refused `articleInactive`, never inconsistent; no deadlock between sale and location/article edits (lock order). — Model: Sonnet
- [ ] T051 [P] [US1] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Pos/PosAuthorizationTests.cs` (matrix for `recordSale`, `getRegisterTransaction`: 401, 403 without `pos.sell`/`registers.view`, both roles allowed). — Model: Haiku
- [ ] T052 [P] [US1] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Pos/SaleReferenceTests.cs`: deleting an article, tax rate or account referenced by a sale line → 409 `inUse` (FR-034); `GET /api/stock/movements?type=sale` lists the sale movement with `registerTransaction` link (register id, name, number); `revertStockMovement` of a sale movement → 409 `notRevertable`; inventory (007) sees the movement through `EffectiveAt`. — Model: Haiku
- [ ] T053 [P] [US1] Write failing tests `backend/tests/Kilian.Api.IntegrationTests/Pos/PosLoggingTests.cs`: a captured log of a sale contains register id, number, kind, line count and refusal codes but no article names, EANs or amounts (constitution III/IV; pattern `Stock/StockPrivacyAndLoggingTests.cs`). — Model: Haiku
- [ ] T054 [P] [US1] Write failing unit tests `frontend/tests/unit/pos/basketReducer.test.ts`: scan adds count 1 or raises the existing line by 1; plus/minus skip 0 (1 − 1 → −1, −1 + 1 → 1); direct count entry with one decimal, comma and point, range ±999,9; remove line; line discount validation (> 0, ≤ |count × price|), line total via `posMath`; totals (subtotal, line discounts, total); price frozen at add; reset after finalize. — Model: Haiku
- [ ] T055 [P] [US1] Write failing unit tests `frontend/tests/unit/pos/useScan.test.ts`: input with spaces/hyphens removed; valid EAN → lookup (mocked): one active → add, deactivated → error naming the article, none → error with the scanned value and "Erweiterte Suche" action; not a valid EAN (e.g. "Duftkerze") → opens the search dialog with `initial.q`, nothing added even for one result; focus returns to the scan field. — Model: Haiku
- [ ] T056 [P] [US1] Write failing component tests `frontend/tests/unit/pos/SalePage.test.tsx`: layout classes ≥ 1024 / stacked, scan field label and focus, messages in the status bar, `aria-live` announcement on add, "Erweiterte Suche" adds an active article and disables deactivated rows, leave guard (`useBlocker` dialog "Verkauf verwerfen?", `beforeunload` while lines exist, none when empty), "Verkauf verwerfen" confirmation, "Bezahlen" enabled with ≥ 1 line, axe. — Model: Haiku
- [ ] T057 [P] [US1] Write failing component tests `frontend/tests/unit/pos/PaymentStep.test.tsx`: "Zu zahlen", method "Bar" selected, quick selects per `quickSelects` vectors, change "Rückgeld", given below total → message and disabled finalize, "Auszahlung" for negative totals, no money fields for 0,00, finalize sends one request with the client-generated id and reuses it on retry, success status "Verkauf {Nr} über {Summe} abgeschlossen." and empty basket, refusal dialogs per code keep the basket, "Zurück" keeps the basket, axe. — Model: Haiku
- [ ] T058 [P] [US1] Write failing component tests `frontend/tests/unit/pos/RegisterSelectionPage.test.tsx`: tiles with name, location, "Kassastand", status text and icon for `none`/`open`/`closed`/`closingMissing` ("Tagesabschluss für {Datum} fehlt"), preselection from `localStorage` `kilian.pos.lastRegister` (try/catch tolerant), single register preselected, deactivated last register not preselected, no active register message (+ "Kassen verwalten" for Admins), `closingMissing` opens the closing route, axe. — Model: Haiku
- [ ] T059 [P] [US1] Write failing tests for `frontend/src/sections/articles/ArticleSearchDialog.tsx` in `frontend/tests/unit/articles/`: `initial.q` prefills and searches immediately; `pickActiveOnly` shows "Deaktiviert" and disables "Auswählen" for inactive rows; existing behaviour unchanged. — Model: Haiku
- [ ] T060 [P] [US1] Write failing component tests in `frontend/tests/unit/stock/` for the movement list and details: type "Verkauf" label and filter, link "Aus Verkauf {Nr} ({Kassa})", no "Stornieren" on sale movements. — Model: Haiku
- [ ] T061 [P] [US1] Write failing E2E `frontend/tests/e2e/pos-us1-sell.spec.ts` (quickstart scenarios 3, 5, 7 at 360, 1024 touch, 1280 px with axe, overflow and target-size checks from T011; scan via typed EAN + Enter). — Model: Haiku

### Implementation for User Story 1

- [ ] T062 [US1] Create `backend/src/Kilian.Api/Pos/SaleDocument.cs` (request records `SaleInput`, `SaleLineInput`; validation with the codes of [data-model.md](./data-model.md#validation-codes-400-validationproblemdetails-field--codes), decimals and ranges) until T046 passes. — Model: Haiku
- [ ] T063 [US1] Create `backend/src/Kilian.Api/Pos/RegisterLedger.cs` (research R3/R5): inside the execution strategy and a transaction lock the register and its state (T020), apply `DayRules` with `ShopClock` and `TimeProvider`, create the day when missing, assign `LastNumber + 1`, check `Balance + amount >= 0` (`insufficientCash`), update balance, turnover and `OpenDayId`, return the numbers for the caller to store. — Model: Sonnet
- [ ] T064 [US1] Create `backend/src/Kilian.Api/Pos/SaleRecorder.cs` finalize (research R6/R7/R8): idempotency check by `id`, register/state lock via `RegisterLedger`, articles locked in id order, location locked after the articles, `articleInactive`/`articleDeleted`, category → account → tax rate copy, server-side recomputation with `PosMath`, tax totals, `given ≥ total`, insert transaction, lines, tax totals, one finalized `Sale` movement (reason `MovementReason.SaleId`, `EffectiveAt = RecordedAt`, lines with `Quantity` = count) and ledger rows via `backend/src/Kilian.Api/Stock/MovementLedger.cs`, log with `PosLog`, until T047, T048, T049, T050 pass. — Model: Sonnet
- [ ] T065 [US1] Create `backend/src/Kilian.Api/Pos/SaleEndpoints.cs` (`recordSale` 201/200 with `Location`, `getRegisterTransaction`; JSON body limit 64 KB, 415; permissions `pos.sell` + `registers.view`; transaction response/detail records `RegisterTransactionDetails`) and register `MapPos()` in `backend/src/Kilian.Api/Program.cs`, until T051 passes. — Model: Haiku
- [ ] T066 [US1] Change `backend/src/Kilian.Api/Stock/MovementQuery.cs`, `MovementResponse.cs` and `StockMovementEndpoints.cs`: `type=sale` filter, `registerTransaction` link (register id, name, number), `revertStockMovement` of `Sale` → 409 `notRevertable`, until T052 (movement part) passes. — Model: Haiku
- [ ] T067 [P] [US1] Extend the delete guards of `backend/src/Kilian.Api/Articles/`, `backend/src/Kilian.Api/TaxRates/` (and the account guard of T034) so sale lines and tax totals produce 409 `inUse` instead of an FK error, until T052 (guard part) passes. — Model: Haiku
- [ ] T068 [US1] Amend the earlier contract files for `StockMovement` (`registerTransaction`), `MovementRefusal` (`notRevertable`), `MovementType` (`sale`), `listStockMovements`, `revertStockMovement`, `deleteArticle`, `deleteTaxRate`; regenerate `openapi.json` and `schema.d.ts`; `api:check` green. — Model: Haiku
- [ ] T069 [P] [US1] Create `frontend/src/sections/pos/types.ts` (API type aliases from `schema.d.ts`), `frontend/src/sections/pos/lastRegister.ts` (`localStorage` `kilian.pos.lastRegister`, every access in try/catch) and `frontend/src/sections/pos/usePosApi.ts` (typed calls for registers, lookup, sale) following `frontend/src/sections/stock/useMovement.ts`. — Model: Haiku
- [ ] T070 [US1] Implement `frontend/src/sections/pos/basketReducer.ts` (`useReducer` state: lines with frozen price, count rules, line discount, removal, totals via `posMath`, `discard`, `finalized`), until T054 passes. — Model: Sonnet
- [ ] T071 [P] [US1] Implement `frontend/src/sections/pos/useScan.ts` (EAN classification with `frontend/src/sections/articles/ean.ts`, lookup via the existing `GET /api/articles/lookup`, error texts, search-dialog hand-over, refocus) until T055 passes. — Model: Haiku
- [ ] T072 [P] [US1] Add `initial.q` and `pickActiveOnly` to `frontend/src/sections/articles/ArticleSearchDialog.tsx` (and `useArticleSearch.ts`/`ArticleSearchResults.tsx` as needed) until T059 passes. — Model: Haiku
- [ ] T073 [P] [US1] Create `frontend/src/sections/pos/BasketLines.tsx` and `BasketLines.module.css` (line layout of [contracts/ui-routes.md](./contracts/ui-routes.md): name, "{Anzahl} × {Einzelpreis}", "Rücknahme" tag, struck-through amount with discount, 56 px −/+ and count button opening `NumberPad`, "Rabatt", "Entfernen" 44 px). — Model: Haiku
- [ ] T074 [US1] Implement `frontend/src/sections/pos/SalePage.tsx` and `SalePage.module.css`: layout per section 3p, scan field with `inputmode="none"` on coarse pointers and "Tastatur" toggle, "Erweiterte Suche", status-bar messages, `aria-live`, totals, "Bezahlen", "Verkauf verwerfen", `useBlocker` + `beforeunload` leave guard, register switch guard, closed/blocked banners as read-only text for now, until T056 passes. — Model: Sonnet
- [ ] T075 [US1] Implement `frontend/src/sections/pos/PaymentStep.tsx` (step of the sales page, no route change): "Zu zahlen" 2.5 rem, "Bar", `NumberPad` for "Gegeben", quick selects from `posMath`, change, "Auszahlung", id generated when the step opens and reused on retry, 409 refusal dialogs per code with the basket kept, success status, until T057 passes. — Model: Sonnet
- [ ] T076 [US1] Implement `frontend/src/sections/pos/RegisterSelectionPage.tsx` (tiles, status line with text and icon, preselection, "Kassa öffnen" 56 px, empty state) until T058 passes. — Model: Haiku
- [ ] T077 [US1] Add the routes `/kassa` and `/kassa/:id` to `frontend/src/routes.tsx` (permissions `sections.pos.view`, `pos.sell`), titles in `frontend/src/shell/useRouteTitle.ts`, and the register sidebar entries "Verkauf" and "Kasse wechseln". — Model: Haiku
- [ ] T078 [P] [US1] Change `frontend/src/sections/stock/` (`movementKinds.tsx`, `MovementListPage.tsx`, `useMovementList.ts`, `MovementDetailsPage.tsx`): type "Verkauf" label and filter, link to the register transaction, no revert action, until T060 passes. — Model: Haiku
- [ ] T079 [US1] Run the US1 suites in Podman (backend tests of T046–T053 incl. the 10-way race several times, frontend tests of T054–T060, lint, typecheck, `api:check`) and report red tests. — Model: Haiku

**Checkpoint**: US4 + US1 is the MVP: registers can be set up and cash sales recorded with correct stock, numbers and balance.

---

## Phase 5: User Story 3 - Register overview (Priority: P3)

**Goal**: "Übersicht" with balance, day figures, turnover per tax rate and the day's transactions with details.

**Independent Test**: After one sale with a 20 % and a 10 % article, one return and one withdrawal (seeded directly), the overview figures match a hand calculation and every transaction opens its details (spec US3, quickstart scenario 9). The closings list of spec US3 scenario 3 is built and tested in Phase 6 because closings only exist after US2.

### Tests for User Story 3

- [ ] T080 [P] [US3] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Pos/DayFiguresTests.cs` for `DayFigures` over in-memory transaction rows: opening balance, sales count, gross turnover (sales minus cancellations), returns total, cancellations (count, total), discounts, per tax rate gross/net/tax, deposits, withdrawals, expected balance. — Model: Haiku
- [ ] T081 [P] [US3] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Pos/OverviewEndpointTests.cs`: figures vs hand calculation (20 %/10 % sale, return, withdrawal), expected balance = balance, `date` parameter for another day, invalid date → 400, transactions newest first, 50 per page, `lastNumber` for the closing, `getRegisterTransaction` lines/tax totals/cancellation links fields, a transaction of another register → 404, authorization matrix. — Model: Haiku
- [ ] T082 [P] [US3] Write failing component tests in `frontend/tests/unit/pos/` for `RegisterOverviewPage` (balance most prominent, definition list, tax table, transaction table with "Storniert" tag, paging 50, `?datum=`) and `TransactionDetailsPage` (title per kind, lines table columns, totals, tax table, "Gegeben"/"Rückgeld", links), axe. — Model: Haiku
- [ ] T083 [P] [US3] Write failing E2E `frontend/tests/e2e/pos-us3-overview.spec.ts` (quickstart scenario 9, three viewports, axe). — Model: Haiku

### Implementation for User Story 3

- [ ] T084 [US3] Create `backend/src/Kilian.Api/Pos/DayFigures.cs` (one grouped query over the day's transactions and tax totals, research R15a; also used for the closing snapshot) until T080 passes. — Model: Haiku
- [ ] T085 [US3] Create `backend/src/Kilian.Api/Pos/OverviewEndpoints.cs` (`getRegisterOverview` incl. paging, `date`, `dayStatus`, `lastNumber`) and extend `SaleEndpoints.cs` details with the cancellation links, until T081 passes. — Model: Haiku
- [ ] T086 [P] [US3] Create `frontend/src/sections/pos/RegisterOverviewPage.tsx` and `TransactionDetailsPage.tsx` (texts of [contracts/ui-routes.md](./contracts/ui-routes.md); the "Stornieren" action comes in Phase 9) until T082 passes. — Model: Haiku
- [ ] T087 [US3] Add the routes `/kassa/:id/uebersicht` and `/kassa/:id/buchungen/:transactionId` to `frontend/src/routes.tsx`, route titles and the sidebar entry "Übersicht". — Model: Haiku
- [ ] T088 [US3] Regenerate `openapi.json` and `schema.d.ts`; amend nothing else (overview paths are in the 010 contract); `api:check` green. — Model: Haiku
- [ ] T089 [US3] Run the US3 suites in Podman and report red tests. — Model: Haiku

**Checkpoint**: staff can see balance, figures and each transaction.

---

## Phase 6: User Story 2 - Close the business day (Priority: P2)

**Goal**: Cash count by total or denomination, closing only on an exact match, blocked register after midnight, reopening of today's closing, closings list.

**Independent Test**: After two sales enter a count 0,10 € too low → refused showing −0,10 €; count by denomination to the exact balance → closed; a new sale is refused; with a fake clock past midnight an unclosed day blocks sales and the tile shows it (spec US2, quickstart scenarios 10–12; spec US3 scenario 3).

### Tests for User Story 2

- [ ] T090 [P] [US2] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Pos/DayClosingTests.cs`: `countMismatch {expected, counted, difference}` for lower and higher counts, `lastNumberChanged` carries the current overview, `noOpenDay`, `counted` required/negative/tooManyDecimals, closing records counted, expected, last number, figures snapshot, time and person, closed day refuses sale with `dayClosed`, reopen (only today's, latest, not yet reopened, else `notReopenable`), closing kept and marked reopened, second closing after new sales, `listDayClosings` newest first with paging, authorization (both roles). — Model: Haiku
- [ ] T091 [P] [US2] Write failing race tests `backend/tests/Kilian.Api.IntegrationTests/Pos/DayClosingRaceTests.cs`: close racing a sale (exactly one order wins; if the sale wins the closing answers `lastNumberChanged`; if the closing wins the sale answers `dayClosed`; the balance never disagrees with the closing's `Expected`); two parallel closings → one 201, one 409; parallel reopen → one 200, one 409. — Model: Sonnet
- [ ] T092 [P] [US2] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Pos/MidnightTests.cs` with a fake `TimeProvider` registered in `KilianFactory`: sale at 23:59:58 belongs to that day, at 00:00:01 to the next; an unclosed earlier day → every sale answers `dayNotClosed {date}` and `dayStatus` is `closingMissing`; closing it is recorded for the earlier date with the actual `ClosedAt`; afterwards the new day opens with the balance as `OpeningBalance`; reopening an earlier day's closing → `notReopenable`. — Model: Haiku
- [ ] T093 [P] [US2] Write failing unit tests `frontend/tests/unit/pos/denominations.test.ts` (sums from the `denominationsCents` fixture, integers from 0 only) and component tests `DenominationCount.test.tsx` and `DayClosingPage.test.tsx`: segmented "Gesamtbetrag" | "Nach Stückelung" keeps the calculated total when switching, subtotals as typed, running "Gezählt", difference line "Fehlbetrag −…"/"Überschuss +…"/"Stimmt" with sign and text, hint text, "Tag abschließen" disabled unless equal, `lastNumberChanged` dialog and refresh, success status and navigation to the selection page, denomination fields ≥ 56 px, axe. — Model: Haiku
- [ ] T094 [P] [US2] Write failing component tests for `DayClosingsPage` (columns, "Wieder geöffnet" tag, row → overview of that day, "Tag wieder öffnen" confirmation only for today's latest closing), for the sales page banners ("Der Kassentag ist abgeschlossen." + "Tag wieder öffnen", "Tagesabschluss für {Datum} fehlt." + "Zum Tagesabschluss") and for the selection page `closingMissing` flow, axe. — Model: Haiku
- [ ] T095 [P] [US2] Write failing E2E `frontend/tests/e2e/pos-us2-closing.spec.ts` (quickstart scenarios 10 and 12, three viewports, axe, touch targets). — Model: Haiku

### Implementation for User Story 2

- [ ] T096 [US2] Create `backend/src/Kilian.Api/Pos/DayClosingEndpoints.cs` (`closeDay`, `reopenDay`; research R5): under the register state lock check open day, `expectedLastNumber` (`lastNumberChanged`), `counted == Balance` (`countMismatch`), write the closing with `DayFigures` snapshot, set the day `Closed` and `OpenDayId` null; reopen sets the stamp and the day `Open` again; logs via `PosLog`; until T090, T091 and T092 pass. — Model: Sonnet
- [ ] T097 [US2] Add `listDayClosings` (paged 50, newest first, reopened marked) to `backend/src/Kilian.Api/Pos/OverviewEndpoints.cs` and register the closing endpoints in `MapPos()`. — Model: Haiku
- [ ] T098 [P] [US2] Create `frontend/src/sections/pos/denominations.ts` (denomination list in cents from the fixture, sum helper) until the denominations part of T093 passes. — Model: Haiku
- [ ] T099 [US2] Implement `frontend/src/sections/pos/DenominationCount.tsx` (one row per denomination "500 €" … "1 Cent", 56 px count field with `NumberPad` in integer mode, subtotal, running total) until its part of T093 passes. — Model: Sonnet
- [ ] T100 [US2] Implement `frontend/src/sections/pos/DayClosingPage.tsx` (heading, figures summary from the overview, "Soll-Bestand", mode switch, difference line, hint, "Tag abschließen", `lastNumberChanged` handling, only `counted` is sent) until T093 passes. — Model: Sonnet
- [ ] T101 [P] [US2] Implement `frontend/src/sections/pos/DayClosingsPage.tsx` until T094 (list part) passes. — Model: Haiku
- [ ] T102 [US2] Change `frontend/src/sections/pos/SalePage.tsx` and `RegisterSelectionPage.tsx`: blocking banners with the actions "Tag wieder öffnen" (confirmation per [contracts/ui-routes.md](./contracts/ui-routes.md)) and "Zum Tagesabschluss", `closingMissing` opens the closing route, until T094 passes. — Model: Haiku
- [ ] T103 [US2] Add the routes `/kassa/:id/tagesabschluesse` and `/kassa/:id/tagesabschluss` to `frontend/src/routes.tsx`, route titles and the sidebar entries. — Model: Haiku
- [ ] T104 [US2] Regenerate `openapi.json` and `schema.d.ts`; `api:check` green. — Model: Haiku
- [ ] T105 [US2] Run the US2 suites in Podman (race tests several times) and report red tests. — Model: Haiku

**Checkpoint**: days can be counted, closed, blocked and reopened.

---

## Phase 7: User Story 5 - Deposits and withdrawals (Priority: P5)

**Goal**: Einlage and Entnahme with amount and reason, balance changes, refusal below zero.

**Independent Test**: On a register with 0,00 € deposit 100,00 € "Wechselgeld", withdraw 150,00 € (refused), withdraw 60,00 € → balance 40,00 € (spec US5, quickstart scenario 4).

### Tests for User Story 5

- [ ] T106 [P] [US5] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Pos/CashMovementTests.cs`: deposit and withdrawal change the balance and take the next number, `insufficientCash` for a withdrawal above the balance, `amount` required/notPositive/tooLarge (> 99.999,99)/tooManyDecimals, `reason` required/tooLong (200), the day refusals (`dayClosed`, `dayNotClosed`, `registerInactive`), repeated `id` → 200 without double booking, deposits are not turnover, 16 KB body limit, authorization. — Model: Haiku
- [ ] T107 [P] [US5] Write failing race tests `backend/tests/Kilian.Api.IntegrationTests/Pos/CashMovementRaceTests.cs`: parallel withdrawals totalling more than the balance → the balance never falls below 0 and numbers stay gap-free; a withdrawal racing a sale that adds the cash. — Model: Sonnet
- [ ] T108 [P] [US5] Write failing component tests `frontend/tests/unit/pos/CashMovementDialog.test.tsx` (title Einlage/Entnahme, amount via `NumberPad`, reason with suggestions "Wechselgeld"/"Bankeinzahlung", messages for empty reason, 0, negative, > 2 decimals, success "Einlage {Nr} über {Betrag} gespeichert.", refusal text "In der Kassa sind nur {Betrag}.", axe). — Model: Haiku
- [ ] T109 [P] [US5] Write failing E2E `frontend/tests/e2e/pos-us5-cash.spec.ts` (quickstart scenario 4, three viewports). — Model: Haiku

### Implementation for User Story 5

- [ ] T110 [US5] Create `backend/src/Kilian.Api/Pos/CashMovementInput.cs` and `CashMovementEndpoints.cs` (`recordCashMovement` using `RegisterLedger`, client id idempotency, validation codes, 16 KB limit) and register them in `MapPos()`, until T106 and T107 pass. — Model: Haiku
- [ ] T111 [P] [US5] Implement `frontend/src/sections/pos/CashMovementDialog.tsx` until T108 passes. — Model: Haiku
- [ ] T112 [US5] Add the buttons "Einlage" and "Entnahme" to `frontend/src/sections/pos/SalePage.tsx` (side panel / action bar) opening the dialog. — Model: Haiku
- [ ] T113 [US5] Regenerate `openapi.json` and `schema.d.ts`, run the US5 suites in Podman and report red tests. — Model: Haiku

**Checkpoint**: change money can be put in and taken out.

---

## Phase 8: User Story 6 - Discount the whole sale (Priority: P6)

**Goal**: Transaction discount by amount or percent, distributed over lines for tax and turnover, forbidden with returns.

**Independent Test**: Basket 20,00 € (20 %) + 10,00 € (10 %), 10 % discount → total 27,00 €; details show 2,00 / 1,00 and tax totals 18,00/3,00 and 9,00/0,82 (spec US6, quickstart scenario 6).

### Tests for User Story 6

- [ ] T114 [P] [US6] Extend `backend/tests/Kilian.Api.UnitTests/Pos/SaleDocumentTests.cs` with failing discount cases: `discount` withReturns, exceedsSubtotal, outOfRange (≤ 0, > 100 %), tooManyDecimals. — Model: Haiku
- [ ] T115 [P] [US6] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Pos/SaleDiscountTests.cs`: 10 % of 30,00 € → 27,00 €, `DiscountKind`/`Value`/`Amount` stored, `DistributedDiscount` per line (2,00/1,00), tax totals from the discounted gross, amount discount, distribution of 0,01 € over equal lines (first in basket order), sum of shares equals the discount, `withReturns` refusal. — Model: Haiku
- [ ] T116 [P] [US6] Extend `frontend/tests/unit/pos/basketReducer.test.ts` with failing cases: percent discount recalculated when lines change, amount discount kept, amount discount removed with a German message when it exceeds the subtotal, discount refused with return lines. — Model: Haiku
- [ ] T117 [P] [US6] Write failing component tests `frontend/tests/unit/pos/DiscountDialog.test.tsx` (segmented "Betrag" | "Prozent", `NumberPad`, validation messages, disabled with the hint "Bei Rücknahmen ist kein Rabatt auf den Verkauf möglich.", totals "Zwischensumme / Rabatt 10 % −3,00 € / Summe", "Entfernen", axe). — Model: Haiku
- [ ] T118 [P] [US6] Write failing E2E `frontend/tests/e2e/pos-us6-discount.spec.ts` (quickstart scenario 6, three viewports). — Model: Haiku

### Implementation for User Story 6

- [ ] T119 [US6] Add the transaction discount to `backend/src/Kilian.Api/Pos/SaleDocument.cs` (kind, value, codes) until T114 passes. — Model: Haiku
- [ ] T120 [US6] Extend `backend/src/Kilian.Api/Pos/SaleRecorder.cs`: percent/amount discount via `PosMath`, `PosMath.Distribute` into `DistributedDiscount` per line, tax totals from the discounted line totals, stored discount fields, until T115 passes. — Model: Haiku
- [ ] T121 [US6] Extend `frontend/src/sections/pos/basketReducer.ts` with the discount actions and the recalculation/removal rules until T116 passes. — Model: Sonnet
- [ ] T122 [P] [US6] Implement `frontend/src/sections/pos/DiscountDialog.tsx` until T117 passes. — Model: Haiku
- [ ] T123 [US6] Show subtotal, discount and total and the "Rabatt auf Verkauf" button in `frontend/src/sections/pos/SalePage.tsx`; include the discount in the sale request (`PaymentStep.tsx`). — Model: Haiku
- [ ] T124 [US6] Run the US6 suites in Podman and report red tests. — Model: Haiku

**Checkpoint**: whole-sale discounts work and are booked correctly per tax rate.

---

## Phase 9: User Story 7 - Cancel a finalized sale (Priority: P7)

**Goal**: Whole-sale cancellation as a linked counter transaction on today's day, once only, restoring cash and stock.

**Independent Test**: Finalize 2 × A (20 %) + 1 × B (10 %) with discounts, cancel; the cancellation has the next number, negated lines and totals, balance and stock are back, "Stornieren" no longer offered on either (spec US7, quickstart scenario 8).

### Tests for User Story 7

- [ ] T125 [P] [US7] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Pos/CancelSaleTests.cs`: 201 with the next number, lines negated (count, line discount sign rule, distributed discount, line total) with the same unit price/tax rate/account, tax totals negated, balance falls by the total, stock restored by a `Sale` movement with reason "Storno" at the original location, turnover reduced, links both ways, `alreadyCancelled {cancellationId, number}`, `isCancellation`, `notASale`, `insufficientCash`, `locationInactive {name}`, deactivated articles do not block, original day closed → recorded on today's day and the closed day unchanged, today closed → `dayClosed`, quickstart numbers (Storno 4), authorization. — Model: Haiku
- [ ] T126 [P] [US7] Write failing race tests `backend/tests/Kilian.Api.IntegrationTests/Pos/CancelRaceTests.cs`: parallel double cancel → one 201, one 409 `alreadyCancelled`, balance and stock changed once; cancel racing a location deactivation (no deadlock, consistent outcome); cancel racing a sale on the same register (gap-free numbers). — Model: Sonnet
- [ ] T127 [P] [US7] Write failing component tests for `TransactionDetailsPage` cancellation (action "Stornieren" only for sales not cancelled, confirmation "Verkauf {Nr} stornieren?" / "{Betrag} werden ausgezahlt. Der Bestand wird zurückgebucht.", cancel does nothing, "Storniert" tag with link, "Storno zu Verkauf {Nr}" with link back, refusal dialogs, axe) in `frontend/tests/unit/pos/TransactionDetailsPage.test.tsx` and for the movement details link "Aus Storno {Nr}" in `frontend/tests/unit/stock/`. — Model: Haiku
- [ ] T128 [P] [US7] Write failing E2E `frontend/tests/e2e/pos-us7-cancel.spec.ts` (quickstart scenario 8, three viewports). — Model: Haiku

### Implementation for User Story 7

- [ ] T129 [US7] Add cancellation to `backend/src/Kilian.Api/Pos/SaleRecorder.cs` (research R4/R8; FR-030a–030f): lock register, state, the original transaction row, then the location (inactive → `locationInactive`), reject `alreadyCancelled`/`isCancellation`/`notASale` (unique filtered index as the last guard), apply the day rules for today, copy and negate lines and tax totals, `Sale` movement with `MovementReason.ReversalId` and reversed quantities, update balance/turnover, until T125 and T126 pass. — Model: Sonnet
- [ ] T130 [US7] Add `cancelSale` to `backend/src/Kilian.Api/Pos/SaleEndpoints.cs` (201 with the cancellation, `Location`, refusals as `PosRefusal`); with this endpoint the 010 paths of `OpenApiContractTests` turn green. — Model: Haiku
- [ ] T131 [US7] Add the "Stornieren" action and confirmation to `frontend/src/sections/pos/TransactionDetailsPage.tsx` and the "Aus Storno {Nr}" link to `frontend/src/sections/stock/MovementDetailsPage.tsx`, until T127 passes. — Model: Haiku
- [ ] T132 [US7] Regenerate `openapi.json` and `schema.d.ts`, `api:check` green. — Model: Haiku
- [ ] T133 [US7] Run the US7 suites in Podman (race tests several times) and report red tests. — Model: Haiku

**Checkpoint**: all seven stories work end to end.

---

## Phase 10: Polish, Verification & Cross-Cutting Concerns

- [ ] T134 [P] Create the seeding script `backend/tests/Seed/pos-performance.sql` (T-SQL run with `sqlcmd` inside the `kilian-sql` container): 5.000 articles, 2 registers, 365 days × 150 transactions (~55.000 transactions, ~165.000 lines, tax totals, ledger rows) following [data-model.md](./data-model.md) so the state rows stay consistent. — Model: Haiku
- [ ] T135 Quickstart performance check (R15a): seed with T134 on a throwaway database, run the image, measure scan → line < 1 s (p95), finalize < 500 ms (p95), overview and closings list < 1 s; record the numbers for the PR description. — Model: Haiku
- [ ] T136 [P] Update `README.md` with a short "Kassa" paragraph (what is recorded, link to [quickstart.md](./quickstart.md)) including the sentence that fiscalization (RKSV) and receipts are missing and the version must not be the only register of a business under the Registrierkassenpflicht; keep commands Podman-based. — Model: Haiku
- [ ] T137 [P] Remove the temporary state: confirm no `TODO`s, `dotnet format backend --verify-no-changes` and `dotnet build backend -c Release` clean (warnings as errors), `dotnet list backend package --vulnerable --include-transitive` clean, `OpenApiContractTests` green. — Model: Haiku
- [ ] T138 Frontend verification in Podman (CLAUDE.md "Before submitting a PR"): `podman run --rm -v "$PWD":/work -v kilian-node-modules:/work/frontend/node_modules -w /work/frontend docker.io/library/node:24 sh -c "npm ci && npm test && npm run lint && npx tsc --noEmit && npm run api:check"`. — Model: Haiku
- [ ] T139 Backend verification in Podman: full `dotnet test backend` with `KILIAN_TEST_SQL` against the `kilian-sql` container (unit, integration, contract, race tests, `Kilian.Import.Tests`); all green. — Model: Haiku
- [ ] T140 EF verification in Podman: `dotnet tool restore && dotnet ef migrations has-pending-model-changes --project backend/src/Kilian.Api` reports no pending changes. — Model: Haiku
- [ ] T141 Build the image and run the full Playwright E2E locally exactly as the CI `image-e2e` job does: `podman build -t kilian:ci .`, SQL Server (or azure-sql-edge) and the image on `kilian-net` with the E2E test-auth settings, Playwright container matching the version in `frontend/package.json`; all suites incl. `pos-us1…us7` and the earlier ones green at 360, 1024 (touch) and 1280 px. If a suite cannot run locally, say so explicitly in the PR description. — Model: Haiku
- [ ] T142 Walk through the manual validation scenarios 1–13 of [quickstart.md](./quickstart.md) against the running image (scenario 11 via the fake-clock integration test, scenario 12 with two browsers, scenario 13 with touch emulation) and note deviations. — Model: Haiku
- [ ] T143 Clean up: `podman rm -f kilian-sql` (and the image container), `podman network rm kilian-net`, remove unused volumes you created; `git status` shows no `bin/`, `obj/`, `dist/`, `node_modules/`, reports or seed output. — Model: Haiku
- [ ] T144 Draft the PR description: summary, the verification results of T135 and T138–T142, every model escalation (task, from → to, reason), suites not run locally, and the fiscalization caveat of the spec. Do not open or update the PR until T138–T142 are green. — Model: Haiku

---

## Dependencies & Execution Order

- **Setup (T001–T003)**: first; T002 before T004/T005.
- **Foundational (T004–T024)**: after Setup. Tests T004–T011 in parallel. T012 → T004; T013 → T005; T016 → T017 → T018 → T019 (T008 turns green here); T020 after T018; T014, T015, T021, T023, T024 in parallel after their tests; T022 → T009. **Blocks all stories.**
- **US4 (T025–T045)**: after Foundational. Tests T025–T033 in parallel; T034 → T035; T036 → T037 → T039; T038 independent of T037 but touches the location endpoints; T040–T042 in parallel; T043 after T040–T042; T044 after the backend tasks.
- **US1 (T046–T079)**: after US4 (needs registers; backend tests only need T008/T016 helpers). Tests T046–T061 in parallel. T062 → T063 → T064 → T065 → T066; T067 parallel; T068 after T066/T067. Frontend: T069 first; T070 → T074 → T075; T071–T073 and T078 in parallel; T076 and T077 after T069.
- **US3 (T080–T089)**: after US1 (needs transactions and the register pages). T084 → T085; T086 parallel to the backend; T087 after T086.
- **US2 (T090–T105)**: after US3 (the closing screen shows the overview figures; uses `DayFigures`). T096 → T097; T098 → T099 → T100; T101 parallel; T102 after T074 and T100.
- **US5 (T106–T113)**: after US1 (reuses `RegisterLedger`); independent of US2/US3 except the overview listing deposits (T081 covers it with seeded data).
- **US6 (T114–T124)**: after US1; T119 → T120; T121 → T123.
- **US7 (T125–T133)**: after US1 and US3 (details page, links); T129 → T130 → T131.
- **Polish (T134–T144)**: last; T135 needs T134; T138–T141 need all stories; T144 after T135 and T138–T142.

### Parallel opportunities

- Foundational tests: T004–T011 together.
- US4: T025–T033 together; T035/T036 together; T040–T042 together.
- US1: T046–T061 together; T071–T073 and T078 together.
- US5, US6 and US7 can run in parallel on different workers after US1 (US7 also needs US3), as long as the shared files (`SaleRecorder.cs`, `SaleDocument.cs`, `SalePage.tsx`, `basketReducer.ts`, `routes.tsx`, `de.ts`) are edited one task at a time.

### Parallel example: User Story 1

```text
Worker A: T046 → T062            Worker B: T047, T048 → T063 → T064
Worker C: T054 → T070 → T074     Worker D: T055 → T071, T059 → T072, T073
then: T049, T050 (races, after T064) → T065 → T066 → T068 → T075 → T079
```

## Implementation Strategy

### MVP first

1. Phases 1–2: shared fixture, tested math on both sides, data model and migration, `NumberPad`, the "Kassa" section.
2. Phase 3 (US4) + Phase 4 (US1): an Admin sets up a register and staff sell for cash with correct stock, numbering and balance. **Stop and validate** with quickstart scenarios 1–5 and 7 (the register is not yet usable in a business under the Registrierkassenpflicht; see the spec).
3. Phase 5 (US3): overview, so the balance and the day can be checked.

### Incremental delivery

4. Phase 6 (US2): day closing, the control that makes a register usable day to day.
5. Phases 7–9 (US5, US6, US7): deposits and withdrawals, whole-sale discount, cancellation; independent of each other.
6. Phase 10: performance check, documentation, the full local verification of `CLAUDE.md` "Before submitting a PR" (frontend unit tests, lint, typecheck, `api:check`, backend tests with the SQL container, EF pending-changes check, image build and Playwright E2E in Podman), then the PR.
