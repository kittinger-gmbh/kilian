---

description: "Task list for tax rates, proceeds accounts and categories"
---

# Tasks: Tax Rates, Proceeds Accounts and Categories (Steuersätze, Erlöskonten, Kategorien)

**Input**: Design documents from `/specs/003-tax-accounts-categories/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/openapi.yaml](./contracts/openapi.yaml), [contracts/ui-routes.md](./contracts/ui-routes.md), [quickstart.md](./quickstart.md)

**Tests**: INCLUDED. Constitution Principle I (Test-First) and the plan require failing tests before implementation: backend unit tests, integration tests against a real SQL Server (including race tests), frontend component tests with axe, and one E2E journey per story.

**Organization**: Grouped by user story. Paths are relative to the repository root.

## Format: `- [ ] [ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: US1–US5 (user story phases only)
- **Model**: the cheapest model that can do the task reliably. **Opus is not used for any task.**
  - **Haiku**: mechanical work fully specified by this file and the design documents, touching one or two files, with an existing file to copy the pattern from (validation and history unit tests, input/response records, authorization matrices, regenerating generated files, texts, small pure functions whose tests already exist).
  - **Sonnet**: work that needs design judgement or care with concurrency, transactions, accessibility or security; refactorings across several files; endpoint handlers; page components; E2E journeys; anything whose failures need diagnosis in a multi-step container workflow.
  - If a Haiku task fails twice, rerun it with Sonnet. If a Sonnet task is stuck, split it or ask the maintainer; do not switch to Opus.

## Rules for every task

- Follow `CLAUDE.md`: **install nothing on the host**; run .NET, Node, `dotnet ef`, Playwright and SQL Server in Podman (`--rm`, named volumes). Backend tests need `KILIAN_TEST_SQL` pointing at the `kilian-sql` container (on Apple silicon without Rosetta use `mcr.microsoft.com/azure-sql-edge:latest`). Check `git status` afterwards; never commit `bin/`, `obj/`, `node_modules/` or `dist/`.
- API names, stored data and identifiers are English; all UI text is German and lives in `frontend/src/i18n/de.ts` (FR-041). Errors are codes, never prose.
- UI work follows `.specify/memory/design-guidelines.md`; the vendor page is the reference implementation. German wording in [contracts/ui-routes.md](./contracts/ui-routes.md) is binding.
- Tests are written first and MUST fail for the right reason before the implementation task starts.
- Shared files touched by several stories (`backend/src/Kilian.Api/Program.cs`, `frontend/src/routes.tsx`, `frontend/src/shell/sections.ts`, `backend/src/Kilian.Api/openapi.json`, `frontend/src/api/schema.d.ts`): only one task at a time may edit them, even across stories running in parallel.
- Rules that apply only once articles exist get no code and no tests now (research R12); leave the hook points named in the tasks.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Confirm a green baseline before refactoring vendor code. No new packages, projects or infrastructure are needed (plan: "no new dependency").

- [X] T001 Run the baseline from `CLAUDE.md`: start `kilian-sql` on `kilian-net`, run `dotnet test backend` with `KILIAN_TEST_SQL`, and `npm ci && npm test && npm run lint && npm run api:check` in `frontend/` in the Node 24 container; record any pre-existing failure in the PR description instead of fixing it here. Leave the SQL container running for later tasks. — Model: Haiku

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Shared backend helpers, the shared history table, the three new tables in one migration, permissions, and the shared frontend components. Vendors move onto the shared code with unchanged behaviour.

**⚠️ CRITICAL**: No user story work can begin until T002–T026 are complete (T027 may run in parallel with the stories).

### Tests first

- [X] T002 [P] Extend `backend/tests/Kilian.Api.UnitTests/Auth/PermissionTests.cs` with failing tests for six new permissions: `taxRates.view`, `proceedsAccounts.view`, `categories.view` granted to **User and Admin** (`UserGrants`); `taxRates.manage`, `proceedsAccounts.manage`, `categories.manage` to **Admin only**; deny by default for no role; `GET /api/me` lists all six for Admins and the three `*.view` for Users. — Model: Haiku
- [X] T003 [P] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/History/HistoryChangeTests.cs` for the generalised `HistoryChange` diff helper (replacing `VendorChange`/`Diff`): `Created` lists every field with `old: null`; `Deleted` every field with `new: null`; `Changed` only differing fields; identical values → empty list (no-op); JSON value types kept for string, number, boolean, `null` and object snapshots such as `{ "id", "percentage" }`. Port the existing assertions of `backend/tests/Kilian.Api.UnitTests/Vendors/VendorHistoryTests.cs` so vendor entries keep exactly their 002 shape. — Model: Haiku
- [X] T004 [P] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Data/SchemaConstraintsTests.cs` that insert rows with raw SQL against the migrated test database and assert the database itself enforces: unique `TaxRates.Percentage` (`20` and `20.00` collide); CHECK `Percentage` 0–100 (`-0.01`, `100.01` refused; `0`, `100` accepted); CHECK `ProceedsAccounts.AccountNumber` 4000–4999; unique `AccountNumber`; unique `ProceedsAccounts.Name` ignoring capitalisation (`Erlöse 20 %` vs `erlöse 20 %`); unique `Categories (ParentId, Name)` **including two top-level categories with the same name** (proves `HasFilter(null)`) while the same subcategory name under two different parents is allowed; FKs `ProceedsAccounts.TaxRateId`, `Categories.ProceedsAccountId`, `Categories.ParentId` are NO ACTION (deleting a referenced row fails with error 547); table `HistoryEntries` exists and `VendorHistoryEntries` does not. — Model: Sonnet
- [X] T005 [P] Write failing Vitest tests `frontend/tests/unit/api/client.conflict.test.ts`: a 409 ProblemDetails **without** `errors` but with `code` throws a new `ConflictError` exposing `code`, `count` (for `inUse`) and `blockedBy { type, id, label }` (for `reactivationBlocked`); a 409 **with** `errors` still throws `ValidationError`; a 405 throws `ApiError`. — Model: Haiku
- [X] T006 [P] Write failing Vitest + axe tests `frontend/tests/unit/components/BackLink.test.tsx`: text "Zurück" with an `aria-hidden` arrow icon, at least 44 px high; when `location.key !== "default"` it calls `navigate(-1)`; when the page was opened directly (`key === "default"`) it navigates to the `fallback` path prop; zero axe violations. — Model: Haiku
- [X] T007 [P] Write failing Vitest tests `frontend/tests/unit/components/decimal.test.ts` for the generalised decimal parser (from `frontend/src/sections/admin/vendors/calculationFactor.ts`): `"7,5"` and `"7.5"` → 7.5; `"20,00"` → 20; `"abc"`, `""`, `"1.000,5"` rejected; exposes the number of decimal places so callers can enforce "at most two". Keep the vendor cases of `frontend/tests/unit/vendors/calculationFactor.test.ts` passing. — Model: Haiku
- [X] T008 [P] Write failing Vitest + axe tests `frontend/tests/unit/components/ListToolbar.test.tsx`: labelled search input with the given placeholder; switch `<input type="checkbox" role="switch">` "Deaktivierte anzeigen", off on mount; add icon button at the right end with `aria-label` = `title`; a disabled variant uses `aria-disabled="true"`, stays focusable and shows its tooltip; extra buttons can be placed between switch and add button (needed for "Alle einklappen"/"Alle ausklappen"). — Model: Haiku
- [X] T009 [P] Write failing Vitest + axe tests `frontend/tests/unit/components/RelatedLinks.test.tsx`: renders an `h2` heading prop and a list of links to given paths, each followed by a "Deaktiviert" text badge when inactive; empty list shows "Keine."; zero axe violations. — Model: Haiku

### Implementation (backend)

- [X] T010 Extend `backend/src/Kilian.Api/Auth/Permissions.cs` with `TaxRatesView`, `ProceedsAccountsView`, `CategoriesView` (added to `UserGrants`) and `TaxRatesManage`, `ProceedsAccountsManage`, `CategoriesManage` (Admin only), and their policies exactly like `VendorsView`/`VendorsManage`, until T002 passes. — Model: Haiku
- [X] T011 Move the generic helpers out of `backend/src/Kilian.Api/Vendors/VendorEndpoints.cs` into `backend/src/Kilian.Api/Hosting/Preconditions.cs` (existence → 404, missing/`*` `If-Match` → 428, rowversion mismatch → 412, in that order, research R10), `backend/src/Kilian.Api/Hosting/JsonBody.cs` (415, 16 KB limit, `invalidBody`, lenient property reading, plus a helper that reports named **fixed** properties as present so later update inputs can refuse them with `notChangeable`), and `backend/src/Kilian.Api/Data/SqlErrors.cs` (`IsUniqueViolation` for 2601/2627, `IsForeignKeyViolation` for 547). `VendorEndpoints` uses them; vendor API behaviour unchanged; all vendor integration tests stay green. — Model: Sonnet
- [X] T012 [P] Create `backend/src/Kilian.Api/Data/RowLocks.cs`: a helper that reads one row of a given entity set by id `WITH (UPDLOCK, ROWLOCK)` (via `FromSql`) inside the current transaction and throws `InvalidOperationException` when no transaction is active (research R5). Document the lock order tax rate → account → parent category → subcategory in its XML doc comment. — Model: Sonnet
- [X] T013 Create `backend/src/Kilian.Api/History/HistoryEntry.cs` (entity per [data-model.md](./data-model.md#historyentry-table-historyentries-replaces-vendorhistoryentries): `Id` `bigint identity`; `EntityType` `tinyint` enum `Vendor`=0, `TaxRate`=1, `ProceedsAccount`=2, `Category`=3; `EntityId` `uniqueidentifier`, **no FK**; `Event` `tinyint` enum `Created`, `Changed`, `Deactivated`, `Reactivated`, `Deleted`; `OccurredAt` `datetimeoffset` (UTC, from `TimeProvider`, same value for all entries of one action); `ActorId` `nvarchar(64)`; `ActorName` `nvarchar(256)`; `CausedById` `uniqueidentifier NULL`; `CausedByName` `nvarchar(203) NULL`; `Changes` `nvarchar(max)` JSON), `backend/src/Kilian.Api/History/HistoryChange.cs` (`{field, old, new}` + `Diff`), and `backend/src/Kilian.Api/History/HistoryEndpoints.cs` (shared `GET …/{id}/history` handler: newest first, 404 only when the id has no entries; and the `created` / `lastChanged` stamp reader with `by` only for callers holding the kind's `manage` permission). Switch `backend/src/Kilian.Api/Vendors/VendorHistory.cs` and `VendorEndpoints.cs` to write/read `HistoryEntry` with `EntityType = Vendor`; delete `backend/src/Kilian.Api/Vendors/VendorHistoryEntry.cs`; rename the OpenAPI schemas in `backend/src/Kilian.Api/Hosting/OpenApiExtensions.cs` to `HistoryEntry`, `HistoryEvent`, `HistoryChange` (`causedBy` omitted when null). Until T003 passes and vendor tests stay green (after T015/T016). — Model: Sonnet
- [X] T014 [P] Create the entities `backend/src/Kilian.Api/TaxRates/TaxRate.cs` (`Id` Guid via `Guid.CreateVersion7()`, `Percentage` decimal, `IsActive`, `RowVersion`), `backend/src/Kilian.Api/ProceedsAccounts/ProceedsAccount.cs` (`Id`, `AccountNumber` short, `Name`, `TaxRateId` + navigation `TaxRate`, `IsActive`, `RowVersion`) and `backend/src/Kilian.Api/Categories/Category.cs` (`Id`, `Name`, `ParentId` nullable + navigations `Parent`/`Subcategories`, `ProceedsAccountId` + navigation, `IsActive`, `RowVersion`), styled like `Vendors/Vendor.cs`. — Model: Haiku
- [X] T015 Configure `backend/src/Kilian.Api/Data/KilianDbContext.cs` exactly per [data-model.md](./data-model.md): sets `TaxRates`, `ProceedsAccounts`, `Categories`, `HistoryEntries` (remove `VendorHistoryEntries`); `Percentage` `decimal(5,2)`, **unique index**, CHECK `0 ≤ x ≤ 100`; `AccountNumber` `smallint`, **unique index**, CHECK `4000 ≤ x ≤ 4999`; `ProceedsAccounts.Name` and `Categories.Name` `nvarchar(100)` collation `Latin1_General_100_CI_AS`; unique index on `ProceedsAccounts.Name`; **unique index `(ParentId, Name)` with `HasFilter(null)`**; FKs `TaxRateId → TaxRates`, `ProceedsAccountId → ProceedsAccounts`, `ParentId → Categories`, all `DeleteBehavior.NoAction`, with indexes on `TaxRateId` and `ProceedsAccountId`; `RowVersion` as concurrency token on all three; history index `(EntityType, EntityId, OccurredAt, Id)`. Depends on T013, T014. — Model: Sonnet
- [X] T016 Generate the migration `AddTaxRatesAccountsCategories` into `backend/src/Kilian.Api/Data/Migrations/` with `dotnet tool restore && dotnet ef migrations add AddTaxRatesAccountsCategories --project backend/src/Kilian.Api` in the SDK container (`kilian-nuget` volume); confirm it creates the four tables with constraints and **drops `VendorHistoryEntries`**; check `dotnet ef migrations has-pending-model-changes` is clean; do not hand-edit generated files. T004 must pass. Depends on T015. — Model: Sonnet
- [X] T017 Create `backend/src/Kilian.Api/TaxRates/TaxRateEndpoints.cs`, `backend/src/Kilian.Api/ProceedsAccounts/ProceedsAccountEndpoints.cs` and `backend/src/Kilian.Api/Categories/CategoryEndpoints.cs` with empty `MapTaxRates()`, `MapProceedsAccounts()`, `MapCategories()` route groups (`/api/tax-rates`, `/api/proceeds-accounts`, `/api/categories`) and call them from `backend/src/Kilian.Api/Program.cs` next to `MapVendors()`. — Model: Haiku
- [X] T018 Update `specs/002-vendor-management/contracts/openapi.yaml` to reference the shared `HistoryEntry`, `HistoryEvent`, `HistoryChange` schemas defined in [contracts/openapi.yaml](./contracts/openapi.yaml) instead of `VendorHistoryEntry`, `VendorHistoryEvent`, `VendorHistoryChange`; regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts` (`npm run api:generate` in the Node container); adjust vendor frontend type imports; `OpenApiContractTests` passes for the vendor operations (new operations are added by the stories). Depends on T013, T016. — Model: Sonnet

### Implementation (frontend)

- [X] T019 Add `ConflictError` (`code`, `count?`, `blockedBy?`) to `frontend/src/api/client.ts` and throw it for 409 without `errors` until T005 passes. — Model: Haiku
- [X] T020 Move the vendor page's generic parts to `frontend/src/components/` (design guidelines section 9, research R11): `RowActionButton` (+ CSS module), `StatusBar` (+ CSS module), `Icons.tsx`, `DeleteVendorDialog` generalised to `ConfirmDialog` (props: title, body, confirm label, tone; `role="alertdialog"`; focus starts on "Abbrechen"), `VendorHistory` generalised to `HistoryList` (field-label map as prop; renders a cascaded entry's `causedBy` as the line "Ausgelöst durch: {displayName}", text, not a link), `formatStamp.ts`, `decimal.ts` (parser from `calculationFactor.ts`; vendor formatting stays in `calculationFactor.ts`), and the shared list/table CSS (banding, fixed layout ≥ 768 px, cards below). Update all imports in `frontend/src/sections/admin/vendors/`; move the matching tests from `frontend/tests/unit/vendors/` to `frontend/tests/unit/components/`; vendor behaviour and tests unchanged; T007 passes. — Model: Sonnet
- [X] T021 [P] Add icons to `frontend/src/components/Icons.tsx`: `ChevronDown`, `ChevronRight`, `CollapseAll` (chevrons pointing together), `ExpandAll` (chevrons pointing apart), `FolderPlus` ("Unterkategorie hinzufügen"), `ArrowLeft` (back), as inline SVG `aria-hidden` with `currentColor`, matching the existing icons' size and stroke. Depends on T020. — Model: Haiku
- [X] T022 [P] Create `frontend/src/components/BackLink.tsx` (+ CSS module) until T006 passes. Depends on T021. — Model: Haiku
- [X] T023 Extract `frontend/src/components/ListToolbar.tsx` (+ CSS module) from `frontend/src/sections/admin/vendors/VendorsPage.tsx` (search, switch, extra-buttons slot, add button incl. the `aria-disabled` variant with tooltip) and use it on the vendor page until T008 passes and vendor tests stay green. Depends on T020. — Model: Sonnet
- [X] T024 [P] Create `frontend/src/components/RelatedLinks.tsx` (+ CSS module) until T009 passes. Depends on T020. — Model: Haiku
- [X] T025 [P] Add every German text from [contracts/ui-routes.md](./contracts/ui-routes.md) to `frontend/src/i18n/de.ts` under `taxRates.*`, `proceedsAccounts.*`, `categories.*` and `common.*` (back link, "Keine.", related-items headings, "Ausgelöst durch", "Nicht für Artikel wählbar", "{n} Unterkategorien ausgeblendet", "Alle einklappen"/"Alle ausklappen", route titles, gone messages, history field labels), with singular forms for n = 1 as plural functions like the existing vendor keys. Wording exactly as in that file. — Model: Haiku
- [X] T026 Switch `frontend/src/sections/admin/vendors/VendorDetailsPage.tsx` to `BackLink` (text "Zurück", fallback `/admin/lieferanten`) and update `frontend/tests/unit/vendors/VendorDetailsPage.test.tsx` and any vendor E2E step that looked for "Zurück zu Lieferanten". Depends on T022. — Model: Haiku

### Parallel, not blocking stories

- [X] T027 [P] Amend `.specify/memory/design-guidelines.md`: add the tree list (indentation 1.5 rem desktop / 1 rem + 3 px `--color-border` left border on cards, 44 × 44 px row toggle with `aria-expanded`/`aria-controls`, collapse/expand-all icon buttons, collapsed count text), the "Zurück" back link returning to the previous page (`BackLink`), related-item links on details pages (`RelatedLinks`), and update section 9 and "Reference files" to point at `frontend/src/components/`. Extend, never relax, existing rules. — Model: Sonnet

**Checkpoint**: Shared helpers, shared history, schema, permissions and shared components ready; vendor tests green. Stories can begin.

---

## Phase 3: User Story 1 — Maintain tax rates (Priority: P1) 🎯 MVP

**Goal**: Admins list, add, deactivate, reactivate and delete tax rates on `/admin/steuersaetze`; no edit exists.

**Independent Test**: Sign in as Admin, open "Steuersätze", add 20 % and 10 %, reload, check both are listed; deactivate 10 % and check it is hidden until "Deaktivierte anzeigen" is on; delete it; adding 20 % again is refused.

### Tests for User Story 1 (write first, must fail)

- [X] T028 [P] [US1] Unit tests `backend/tests/Kilian.Api.UnitTests/TaxRates/TaxRateInputTests.cs`: `percentage` `required` (missing, `null`, string, boolean); `outOfRange` (`-0.01`, `100.01`); `tooManyDecimals` (`7.555`, i.e. `value * 100` not whole); accepted `0`, `100`, `7.5`, `20.00` (stored as 20). — Model: Haiku
- [X] T029 [P] [US1] Unit tests `backend/tests/Kilian.Api.UnitTests/TaxRates/TaxRateHistoryTests.cs`: `Created` lists `percentage` (number) and `isActive` (boolean) with `old: null`; `Deactivated`/`Reactivated` list only `isActive`; `Deleted` lists both with `new: null`. — Model: Haiku
- [X] T030 [P] [US1] Integration tests `backend/tests/Kilian.Api.IntegrationTests/TaxRates/TaxRateAuthorizationTests.cs` (pattern: `Vendors/VendorAuthorizationTests.cs`): all six tax-rate operations × {anonymous → 401, no role → 403, User, Admin}; User gets 200 on `GET` list and `GET /{id}` and 403 on create, active, delete and history; `PUT /api/tax-rates/{id}` → **405**. — Model: Haiku
- [X] T031 [P] [US1] Integration tests `backend/tests/Kilian.Api.IntegrationTests/TaxRates/TaxRateTests.cs`: `POST` 201 with `Location` and `ETag`, new rate active; list sorted by `percentage` descending with `proceedsAccountCount` (accounts inserted directly via the DbContext) and `etag`; 400 codes from T028 and nothing saved; 409 `errors.percentage = ["duplicate"]` for `20` and `20.00` against an active **and** a deactivated 20; `PUT …/active` both transitions with new ETag, no-op (200, ETag unchanged, no history entry), 400 `isActive: required`; 404 → 428 → 412 order on active and delete; `DELETE` 204; `DELETE` of a used rate → 409 `code: inUse` with `count`; exactly one history entry per successful action and none for refused ones (SC-004). — Model: Sonnet
- [X] T032 [P] [US1] Integration race test `backend/tests/Kilian.Api.IntegrationTests/TaxRates/TaxRateRaceTests.cs`: two parallel `POST {percentage: 20}` (repeat 20 times) → exactly one 201 and one 409 `duplicate`, never 500. — Model: Sonnet
- [X] T033 [P] [US1] Vitest tests `frontend/tests/unit/taxRates/formatPercentage.test.ts`: 20 → "20 %", 7.5 → "7,5 %", 0 → "0 %", 13.25 → "13,25 %" (no-break space before "%", no trailing zeros, FR-007). — Model: Haiku
- [X] T034 [P] [US1] Vitest + axe tests `frontend/tests/unit/taxRates/TaxRatesPage.test.tsx`: empty state "Es gibt noch keine Steuersätze."; rows "20 %", count column right-aligned; search "7,5" finds "7,5 %"; switch hides/shows deactivated with "Deaktiviert" badge; add dialog "Steuersatz hinzufügen" with every field message from the UI contract, values kept, server 409 duplicate shown at the field; **no edit action** on rows; deactivate/reactivate confirmation texts (n = 0 omits the count sentence, n = 1 singular); delete confirmation names "20 %" and says it cannot be undone; `inUse` message in the status bar; 412 → conflict warning and refresh; 404 → gone and refresh. — Model: Sonnet
- [X] T035 [P] [US1] Playwright E2E `frontend/tests/e2e/master-data-us1-tax-rates.spec.ts` at 360 px and 1280 px with axe and the horizontal-overflow check: the Independent Test above, plus invalid inputs ("-1", "101", "7,555", "abc") refused and a User opening `/admin/steuersaetze` sees "Kein Zugriff" with no tax-rate request. — Model: Sonnet

### Implementation for User Story 1

- [X] T036 [P] [US1] Create `backend/src/Kilian.Api/TaxRates/TaxRateInput.cs` (body `{percentage}`, `decimal`, codes per data-model) until T028 passes. — Model: Haiku
- [X] T037 [P] [US1] Create `backend/src/Kilian.Api/TaxRates/TaxRateHistory.cs` (Created, Deactivated, Reactivated, Deleted builders on `HistoryChange`) until T029 passes. — Model: Haiku
- [X] T038 [P] [US1] Create `backend/src/Kilian.Api/TaxRates/TaxRateResponse.cs` (`TaxRate` view: `id`, `percentage`, `isActive`, `proceedsAccountCount`, `etag`) and `TaxRateActiveInput` if the vendor one cannot be reused. — Model: Haiku
- [X] T039 [US1] Implement in `backend/src/Kilian.Api/TaxRates/TaxRateEndpoints.cs`: `GET /` (one query with the account count subquery, sorted descending; `taxRates.view`), `GET /{id}` (basic view; details added in US5), `POST /` (pre-check duplicate, `SqlErrors` backstop → 409 `duplicate`, entity + `Created` entry in one transaction), `PUT /{id}/active` (no-op handling), `DELETE /{id}` (count pre-check → 409 `inUse` + `count`; FK 547 backstop → recount → 409), `GET /{id}/history` via `HistoryEndpoints` (`taxRates.manage`); `Preconditions` for 404/428/412; one structured log per action (`"TaxRate {Id} {Event}"`, `Code` on 409, no names) until T030–T032 pass. Leave a marked hook in delete where later features add their reference counts. Depends on T036–T038. — Model: Sonnet
- [X] T040 [US1] Regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts` and make `OpenApiContractTests` pass for the tax-rate operations. Depends on T039. — Model: Haiku
- [X] T041 [P] [US1] Create `frontend/src/sections/admin/taxRates/formatPercentage.ts` (`Intl.NumberFormat("de-DE", { maximumFractionDigits: 2 })` + no-break space + "%") until T033 passes. — Model: Haiku
- [X] T042 [US1] Create `frontend/src/sections/admin/taxRates/useTaxRates.ts` following `useVendors.ts`: list, `create`, `setActive(id, isActive, etag)`, `remove(id, etag)`, refresh after writes, 412/404 handling. Depends on T019, T040. — Model: Haiku
- [X] T043 [P] [US1] Create `frontend/src/sections/admin/taxRates/TaxRateFormDialog.tsx` (add only, copying the add mode of `VendorFormDialog.tsx`): field "Steuersatz in %" (`inputmode="decimal"`, hint "z. B. 20 oder 7,5"), client checks with `components/decimal.ts` mirroring the server, field messages from `de.ts`. Depends on T025. — Model: Haiku
- [X] T044 [US1] Create `frontend/src/sections/admin/taxRates/TaxRateList.tsx` and `TaxRatesPage.tsx` (h1, `ListToolbar` with placeholder "Steuersatz suchen", list states, row actions Deaktivieren/Reaktivieren and Löschen via `RowActionButton`, `ConfirmDialog` texts, `StatusBar`, focus handling); add route `/admin/steuersaetze` (permission `taxRates.manage`, title "Steuersätze – KILIAN") to `frontend/src/routes.tsx` and the sidebar link "Steuersätze" after "Lieferanten" to `frontend/src/shell/sections.ts`, until T034 and T035 pass. Depends on T042, T043. — Model: Sonnet

**Checkpoint**: US1 is fully functional and independently testable — the MVP.

---

## Phase 4: User Story 2 — Maintain proceeds accounts (Priority: P2)

**Goal**: Admins maintain proceeds accounts (number 4000–4999 and tax rate fixed, name editable) on `/admin/erloeskonten`, with reference and status rules safe under concurrency.

**Independent Test**: With tax rates in place, add account 4020 "Erlöse 20 %" with 20 %, rename it, check number and tax rate cannot be changed, try 4020 again and 3999 and 5000, deactivate and reactivate it, delete it.

### Tests for User Story 2 (write first, must fail)

- [X] T045 [P] [US2] Unit tests `backend/tests/Kilian.Api.UnitTests/ProceedsAccounts/ProceedsAccountInputTests.cs`: `accountNumber` `required` (missing, not a number), `invalidFormat` (`4020.5`), `outOfRange` (`3999`, `5000`, `400`, `40200`); `name` trimmed, `required`, `tooLong` (> 100 after trimming; exactly 100 ok), `invalidCharacters` (`\u0000`–`\u001F`, `\u007F`); `taxRateId` `required`; update input accepts only `name` and returns `notChangeable` for `accountNumber` and `taxRateId` whenever present, even with the current value. — Model: Haiku
- [X] T046 [P] [US2] Unit tests `backend/tests/Kilian.Api.UnitTests/ProceedsAccounts/ProceedsAccountHistoryTests.cs`: `Created` lists `accountNumber` (integer), `name`, `taxRate` `{id, percentage}`, `isActive`; `Changed` only `name`; `Deactivated`/`Reactivated` only `isActive`; `Deleted` all with `new: null`. — Model: Haiku
- [X] T047 [P] [US2] Integration tests `backend/tests/Kilian.Api.IntegrationTests/ProceedsAccounts/ProceedsAccountAuthorizationTests.cs`: all seven account operations × {anonymous, no role, User, Admin}; User may only `GET` list and `GET /{id}`. — Model: Haiku
- [X] T048 [P] [US2] Integration tests `backend/tests/Kilian.Api.IntegrationTests/ProceedsAccounts/ProceedsAccountTests.cs`: create 201; `taxRateId` `notFound` / `inactive` → 409 at the field; duplicate number (also against a deactivated account) and name (`erlöse 20 %`, ` Erlöse 20 % `) → 409; list sorted by number with `taxRate {id, percentage, isActive}`, `categoryCount`, `etag`; `PUT /{id}` renames (200, new ETag), no-op, own-name capitalisation change allowed, `notChangeable` 400 for `accountNumber`/`taxRateId`; deactivated account can be renamed; active transitions; reactivation with an inactive tax rate → 409 `reactivationBlocked` with `blockedBy { type: "taxRate", id, label }`; delete 204 and number/name reusable afterwards; delete with categories → 409 `inUse` + `count`; 404/428/412; history per action, none for refusals. — Model: Sonnet
- [X] T049 [P] [US2] Integration race tests `backend/tests/Kilian.Api.IntegrationTests/ProceedsAccounts/ProceedsAccountRaceTests.cs` (each repeated 20 times, two parallel requests): create account ‖ delete its tax rate → either 201 + 409 `inUse` or 204 + 409 `taxRateId: notFound`; create account ‖ deactivate tax rate → never an account created with an inactive rate (check the stored rows); reactivate account ‖ deactivate tax rate → never an active account with an inactive rate unless the reactivation committed first; parallel duplicate number and duplicate name → one 201, one 409. — Model: Sonnet
- [X] T050 [P] [US2] Vitest tests `frontend/tests/unit/proceedsAccounts/accountNumber.test.ts`: accepts exactly `^\d{4}$` within 4000–4999; rejects "4 020", "+4020", "400", "40200", "3999", "5000", "abc"; `formatAccountLabel` → "4020 – Erlöse 20 %". — Model: Haiku
- [X] T051 [P] [US2] Vitest + axe tests `frontend/tests/unit/proceedsAccounts/ProceedsAccountsPage.test.tsx`: columns Konto / Steuersatz (with "Deaktiviert" badge) / Kategorien / Aktionen; search by number or name; no active tax rate → add button `aria-disabled` with tooltip and the hint with link "Zu den Steuersätzen"; add dialog select offers only active rates, highest first, no preselection; number message for every wrong input before sending; duplicate number/name messages; tax rate inactive message reloads the options; edit dialog shows number and tax rate as read-only text with the note and only "Name" editable; deactivate/reactivate texts with the "Kategorien" count; `reactivationBlocked` message with a link to the rate, error tone, stays until closed. — Model: Sonnet
- [X] T052 [P] [US2] Playwright E2E `frontend/tests/e2e/master-data-us2-proceeds-accounts.spec.ts` at 360 px and 1280 px with axe and overflow check: the Independent Test above, the no-active-rate hint, and reactivation blocked by a deactivated rate with the link opening "Steuersätze". — Model: Sonnet

### Implementation for User Story 2

- [X] T053 [P] [US2] Create `backend/src/Kilian.Api/ProceedsAccounts/ProceedsAccountInput.cs` and `ProceedsAccountUpdateInput.cs` (using `JsonBody`'s fixed-property helper) until T045 passes. — Model: Haiku
- [X] T054 [P] [US2] Create `backend/src/Kilian.Api/ProceedsAccounts/ProceedsAccountHistory.cs` until T046 passes. — Model: Haiku
- [X] T055 [P] [US2] Create `backend/src/Kilian.Api/ProceedsAccounts/ProceedsAccountResponse.cs` (`ProceedsAccount` view, `TaxRateRef {id, percentage, isActive}`, `ProceedsAccountRef {id, accountNumber, name, isActive}`). — Model: Haiku
- [X] T056 [US2] Implement all account operations in `backend/src/Kilian.Api/ProceedsAccounts/ProceedsAccountEndpoints.cs`: create and reactivate run in one explicit transaction inside the execution strategy and read the tax rate with `RowLocks` first (409 `taxRateId: notFound`/`inactive`; 409 `reactivationBlocked`); update refuses fixed fields with 400 `notChangeable`; duplicate pre-checks plus `SqlErrors` mapping for number and name; list in one query with `categoryCount`; delete with count pre-check and FK backstop; history and stamps via `HistoryEndpoints`; structured logs. Until T047–T049 pass. Depends on T053–T055. — Model: Sonnet
- [X] T057 [US2] Regenerate `openapi.json` and `schema.d.ts`; `OpenApiContractTests` passes for the account operations. Depends on T056. — Model: Haiku
- [X] T058 [P] [US2] Create `frontend/src/sections/admin/proceedsAccounts/accountNumber.ts` until T050 passes. — Model: Haiku
- [X] T059 [US2] Create `frontend/src/sections/admin/proceedsAccounts/useProceedsAccounts.ts` (as `useTaxRates.ts`, plus `update(id, {name}, etag)` and loading the active tax rates when the dialog opens). Depends on T057. — Model: Haiku
- [X] T060 [US2] Create `frontend/src/sections/admin/proceedsAccounts/ProceedsAccountFormDialog.tsx` (+ CSS module) with add and edit modes per the UI contract (native `<select>` labelled "20 %"; read-only number and rate in edit mode; field messages; 412/404 handling as for vendors). Depends on T058, T059. — Model: Sonnet
- [X] T061 [US2] Create `frontend/src/sections/admin/proceedsAccounts/ProceedsAccountList.tsx` and `ProceedsAccountsPage.tsx` (toolbar placeholder "Nummer oder Name suchen", disabled add button + hint when no active rate, row actions Bearbeiten/Deaktivieren/Reaktivieren/Löschen, `reactivationBlocked` status message with link); add route `/admin/erloeskonten` (`proceedsAccounts.manage`, title "Erlöskonten – KILIAN") in `frontend/src/routes.tsx` and the sidebar link "Erlöskonten" after "Steuersätze" in `frontend/src/shell/sections.ts`, until T051 and T052 pass. Depends on T060. — Model: Sonnet

**Checkpoint**: US1 and US2 work independently.

---

## Phase 5: User Story 3 — Maintain categories in two levels (Priority: P3)

**Goal**: Admins maintain categories as a collapsible two-level tree on `/admin/kategorien`; name and account editable, parent fixed; the family ETag keeps confirmations current.

**Independent Test**: With accounts in place, add "Weihnachten", its subcategories "Kerzen" and "Kugeln", and "Geschenkpapier"; "Kerzen" has no "Unterkategorie hinzufügen"; rename "Kugeln", change its account; collapse/expand "Weihnachten" and use "Alle einklappen"/"Alle ausklappen"; check which categories are marked as not selectable for articles.

### Tests for User Story 3 (write first, must fail)

- [X] T062 [P] [US3] Unit tests `backend/tests/Kilian.Api.UnitTests/Categories/CategoryInputTests.cs`: `name` rules as for accounts (trimmed, 1–100, no control characters, " | " allowed); `proceedsAccountId` `required`; `parentId` optional; update input accepts `name` and `proceedsAccountId` and returns 400 `notChangeable` for `parentId` whenever present. — Model: Haiku
- [X] T063 [P] [US3] Unit tests `backend/tests/Kilian.Api.UnitTests/Categories/CategoryHistoryTests.cs`: `Created` lists `name`, `parent` `{id, name}` (omitted for top-level), `proceedsAccount` `{id, accountNumber, name}`, `isActive`; `Changed` only `name` and/or `proceedsAccount` (one entry for both); `Deleted` all with `new: null`. — Model: Haiku
- [X] T064 [P] [US3] Unit tests `backend/tests/Kilian.Api.UnitTests/Categories/CategoryDisplayNameTests.cs`: top-level → own name; subcategory → "Weihnachten | Kerzen"; a name containing " | " is kept verbatim. — Model: Haiku
- [X] T065 [P] [US3] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Categories/CategoryAuthorizationTests.cs`: all seven category operations × {anonymous, no role, User, Admin}; User `GET` list and `GET /{id}` return 200 including `displayName`. — Model: Haiku
- [X] T066 [P] [US3] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Categories/CategoryTests.cs`: create top-level and subcategory (201); `parentId` `notFound`, `inactive` (parent deactivated directly via DbContext for now), `notTopLevel` → 409; `proceedsAccountId` `notFound`/`inactive` → 409; duplicate sibling name ignoring capitalisation → 409, same name under a different parent allowed, duplicate top-level name → 409; list in tree order (top-level by name, each followed by its subcategories by name) with `displayName`, `parentId`, `proceedsAccount` ref, `isLeaf`, `subcategoryCount`, `etag`; `PUT` changes name and account; keeping an unchanged **inactive** account is allowed, changing to an inactive one is 409; `parentId` in the body → 400 `notChangeable`; renaming a parent changes the subcategories' `displayName` and writes **no** history entries for them; delete leaf 204; delete parent with subcategories → 409 `inUse` + `count`; deleting the last subcategory makes the parent `isLeaf: true`; delete of an account used by a category → 409 `inUse`; 404/428/412; one history entry per action, none for refusals. — Model: Sonnet
- [X] T067 [P] [US3] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Categories/CategoryFamilyETagTests.cs` (research R6): adding, renaming and deleting a subcategory changes the ETag of the parent **and every sibling**; a write in one family leaves another family's ETags unchanged; a request with a family member's stale ETag → 412 and nothing changed. — Model: Sonnet
- [X] T068 [P] [US3] Integration race tests `backend/tests/Kilian.Api.IntegrationTests/Categories/CategoryRaceTests.cs` (each 20 times, two parallel requests): create subcategory ‖ delete its parent → never a subcategory with a missing parent; create category ‖ delete its account; create category ‖ deactivate its account (via `PUT /api/proceeds-accounts/{id}/active`) → never a new category with an inactive account; parallel duplicate sibling names → one 201, one 409. — Model: Sonnet
- [X] T069 [P] [US3] Vitest tests `frontend/tests/unit/categories/buildTree.test.ts`: the flat server list becomes parents with children without re-sorting; with "Deaktivierte anzeigen" off deactivated categories are hidden and a deactivated parent hides its whole family; a search matching a subcategory returns it with its parent, expanded regardless of the collapsed set; a matching parent shows all its visible subcategories; search matches the own name, case-insensitive. — Model: Haiku
- [X] T070 [P] [US3] Vitest + axe tests `frontend/tests/unit/categories/CategoriesPage.test.tsx`: indented subcategory rows with visually hidden "Unterkategorie von {parent}"; parent toggle 44 × 44 px with `aria-expanded`, `aria-controls` (child row ids), `aria-label`/`title` "{Name} einklappen"/"{Name} ausklappen"; collapsed parent shows "{n} Unterkategorien ausgeblendet"; "Alle einklappen"/"Alle ausklappen" icon buttons act on all visible parents; all expanded on every mount; "Nicht für Artikel wählbar" badge only on parents; "Unterkategorie hinzufügen" only on top-level rows; no active account → disabled add button and hint with "Zu den Erlöskonten"; add-subcategory dialog title "Unterkategorie von Weihnachten hinzufügen", parent shown as text, account preselected with the parent's account only if active; edit dialog keeps a deactivated current account selected as "4010 – Alt (deaktiviert)" and shows the parent as read-only text; duplicate / account inactive / parent unavailable messages; delete confirmation names the display name; `inUse` message with the subcategory count. — Model: Sonnet
- [X] T071 [P] [US3] Playwright E2E `frontend/tests/e2e/master-data-us3-categories.spec.ts` at 360 px and 1280 px with axe and overflow check (tree indentation and toggles stay usable at 360 px): the Independent Test above, search "kerzen" while collapsed, delete of a parent refused with the count. — Model: Sonnet

### Implementation for User Story 3

- [X] T072 [P] [US3] Create `backend/src/Kilian.Api/Categories/CategoryInput.cs` and `CategoryUpdateInput.cs` until T062 passes. — Model: Haiku
- [X] T073 [P] [US3] Create `backend/src/Kilian.Api/Categories/CategoryHistory.cs` (Created, Changed, Deleted; status entries follow in US4) until T063 passes. — Model: Haiku
- [X] T074 [P] [US3] Create `backend/src/Kilian.Api/Categories/CategoryResponse.cs` (`Category` view, `CategoryRef {id, displayName, isActive}`, display-name helper) until T064 passes. — Model: Haiku
- [X] T075 [US3] Create `backend/src/Kilian.Api/Categories/CategoryFamily.cs` with the family rowversion bump: `UPDATE Categories SET Name = Name WHERE (Id = @topLevelId OR ParentId = @topLevelId) AND Id <> @id`, executed inside the current transaction after every category write (research R6). — Model: Sonnet
- [X] T076 [US3] Implement list, get (basic view), create, update, delete and history in `backend/src/Kilian.Api/Categories/CategoryEndpoints.cs`: one explicit transaction per write inside the execution strategy; `RowLocks` in the order account → parent (create) or new account (update with a different account); `notTopLevel`/`inactive`/`notFound` codes; fixed-field refusal; list in tree order with `displayName`, `isLeaf`, `subcategoryCount` in one query; delete with subcategory count pre-check and FK backstop; family bump (T075) on every write; history and stamps; structured logs; marked hook points for the article feature in delete and add-subcategory (R12). Until T065–T068 pass. Depends on T072–T075. — Model: Sonnet
- [X] T077 [US3] Regenerate `openapi.json` and `schema.d.ts`; `OpenApiContractTests` passes for the category operations implemented so far. Depends on T076. — Model: Haiku
- [X] T078 [P] [US3] Create `frontend/src/sections/admin/categories/buildTree.ts` until T069 passes. — Model: Haiku
- [X] T079 [US3] Create `frontend/src/sections/admin/categories/useCategories.ts` (as `useProceedsAccounts.ts`; loads active accounts when the dialog opens). Depends on T077. — Model: Haiku
- [X] T080 [US3] Create `frontend/src/sections/admin/categories/CategoryFormDialog.tsx` (+ CSS module): add top-level, add subcategory (preselection rule, FR-016) and edit mode per the UI contract. Depends on T079. — Model: Sonnet
- [X] T081 [US3] Create `frontend/src/sections/admin/categories/CategoryTree.tsx` and `CategoryTree.module.css`: same `<table>` as the other lists, subcategory rows after their parent with `data-parent` and indentation (1.5 rem; on cards 1 rem + 3 px left border), toggle buttons, collapsed count, badges, row actions incl. "Unterkategorie hinzufügen" (`FolderPlus`) on top-level rows only; leaf top-level rows reserve the toggle width. Depends on T078. — Model: Sonnet
- [X] T082 [US3] Create `frontend/src/sections/admin/categories/CategoriesPage.tsx`: `ListToolbar` with placeholder "Kategorie suchen" and the two collapse/expand-all buttons, collapsed state as a `Set` in component state (empty on every visit), dialogs, delete confirmation, status bar; add route `/admin/kategorien` (`categories.manage`, title "Kategorien – KILIAN") in `frontend/src/routes.tsx` and sidebar link "Kategorien" after "Erlöskonten" in `frontend/src/shell/sections.ts`, until T070 and T071 pass. Depends on T080, T081. — Model: Sonnet

**Checkpoint**: US1–US3 work independently.

---

## Phase 6: User Story 4 — Deactivate and reactivate categories (Priority: P4)

**Goal**: Category status changes cascade (parent → active subcategories on deactivate; subcategory → parent on reactivate), with confirmations naming exactly what changes (SC-003).

**Independent Test**: Deactivate "Weihnachten" with three subcategories: the confirmation names all three and all four are deactivated; reactivate "Kerzen": the confirmation says "Weihnachten" is reactivated too, and "Kugeln" stays deactivated.

### Tests for User Story 4 (write first, must fail)

- [X] T083 [P] [US4] Unit tests `backend/tests/Kilian.Api.UnitTests/Categories/CategoryFamilyTests.cs` for the cascade planner, one test per row of the state-transition table in [data-model.md](./data-model.md#state-transitions): deactivate parent → parent + **active** subcategories only; deactivate subcategory → only itself; reactivate parent → only parent; reactivate subcategory with active parent → only itself; reactivate subcategory with inactive parent → itself + parent, siblings unchanged; blocked when own account inactive, then when the parent's account inactive (own checked first); setting the current value → empty plan. — Model: Haiku
- [X] T084 [P] [US4] Extend `backend/tests/Kilian.Api.UnitTests/Categories/CategoryHistoryTests.cs`: `Deactivated`/`Reactivated` list only `isActive`; entries for cascaded categories carry `causedBy` (id and display name of the category acted on), the target's entry does not. — Model: Haiku
- [X] T085 [P] [US4] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Categories/CategoryActiveTests.cs` for `PUT /api/categories/{id}/active`: every planner case end-to-end; response `{ category, changed: [{id, displayName, isActive}] }`; one history entry per changed category with `causedBy` on cascaded ones; `reactivationBlocked` with `blockedBy { type: "proceedsAccount", … }` for the own and for the parent's account; no-op; 400 `isActive: required`; 404/428/412; creating a subcategory beneath a deactivated parent → 409 `parentId: inactive`; after a random sequence of 50 deactivations/reactivations no active subcategory has an inactive parent (SC-003). Add the active operation to `CategoryAuthorizationTests.cs`. — Model: Sonnet
- [X] T086 [P] [US4] Extend `backend/tests/Kilian.Api.IntegrationTests/Categories/CategoryRaceTests.cs`: reactivate subcategory ‖ deactivate parent and create subcategory ‖ deactivate parent (20 times each) → invariant holds afterwards; stale confirmation: read the parent's ETag, add a subcategory, then deactivate the parent with the old ETag → 412 and nothing changed. — Model: Sonnet
- [X] T087 [P] [US4] Vitest tests `frontend/tests/unit/categories/cascade.test.ts`: every FR-029 confirmation text from the UI contract (deactivate parent with 1 and 3 active subcategories, already deactivated subcategories not named; deactivate leaf/subcategory; reactivate subcategory with deactivated parent; reactivate parent with deactivated subcategories; reactivate with nothing extra) and the success texts "{n} Kategorien deaktiviert." / "1 Kategorie reaktiviert.". — Model: Haiku
- [X] T088 [P] [US4] Vitest + axe tests `frontend/tests/unit/categories/CategoriesPage.status.test.tsx`: Deaktivieren/Reaktivieren open the status dialog with the cascade text; confirm sends the target's ETag; status bar names the count from `changed`; cancel sends nothing; `reactivationBlocked` message with a link to the account; "Unterkategorie hinzufügen" on a deactivated parent is `aria-disabled` with tooltip "Weihnachten muss zuerst reaktiviert werden."; 412 → conflict warning and refresh. — Model: Sonnet
- [X] T089 [P] [US4] Playwright E2E `frontend/tests/e2e/master-data-us4-category-status.spec.ts` at 360 px and 1280 px with axe: the Independent Test above, plus quickstart scenario 5 (two browser contexts; adding a subcategory in one makes the other's deactivation fail with "changed in the meantime", after which the confirmation names the new subcategory). — Model: Sonnet

### Implementation for User Story 4

- [X] T090 [US4] Add the cascade planner to `backend/src/Kilian.Api/Categories/CategoryFamily.cs` (pure function over the target, its family and the relevant accounts' status) until T083 passes. — Model: Sonnet
- [X] T091 [P] [US4] Extend `backend/src/Kilian.Api/Categories/CategoryHistory.cs` with `Deactivated`/`Reactivated` and `causedBy` until T084 passes. — Model: Haiku
- [X] T092 [US4] Implement `PUT /api/categories/{id}/active` in `backend/src/Kilian.Api/Categories/CategoryEndpoints.cs`: one transaction; `RowLocks` in the order own account → parent's account → parent → subcategories; plan with T090; apply; one entry per changed category; family bump; `CascadeCount` in the structured log; response `CategoryStatusChange`. Until T085 and T086 pass. Depends on T090, T091. — Model: Sonnet
- [X] T093 [US4] Regenerate `openapi.json` and `schema.d.ts`; `OpenApiContractTests` passes for all category operations. Depends on T092. — Model: Haiku
- [X] T094 [P] [US4] Create `frontend/src/sections/admin/categories/cascade.ts` (pure function building title, body and success text from the category and its family in the loaded list) until T087 passes. — Model: Haiku
- [X] T095 [US4] Create `frontend/src/sections/admin/categories/CategoryStatusDialog.tsx` (on `ConfirmDialog`, texts from `cascade.ts`), add `setActive` to `useCategories.ts`, and wire Deaktivieren/Reaktivieren and the disabled "Unterkategorie hinzufügen" into `CategoryTree.tsx` and `CategoriesPage.tsx`, until T088 and T089 pass. Depends on T093, T094. — Model: Sonnet

**Checkpoint**: US1–US4 work independently.

---

## Phase 7: User Story 5 — Look at an item and follow its relationships (Priority: P5)

**Goal**: Details pages for tax rates, accounts and categories with related-item links, history and a "Zurück" link that returns to where the Admin came from.

**Independent Test**: Open "Weihnachten | Kerzen", follow its account, then the account's tax rate, use "Zurück" twice and arrive at "Weihnachten | Kerzen"; the tax rate page has no edit action.

### Tests for User Story 5 (write first, must fail)

- [X] T096 [P] [US5] Integration tests `backend/tests/Kilian.Api.IntegrationTests/TaxRates/TaxRateDetailsTests.cs` (pattern: `Vendors/VendorDetailsAndHistoryTests.cs`): `GET /api/tax-rates/{id}` returns `TaxRateDetails` with `created`/`lastChanged` (`by` only for Admins) and `proceedsAccounts[]` as `ProceedsAccountRef` with status; history newest first, 404 for an unknown id. — Model: Haiku
- [X] T097 [P] [US5] Integration tests `backend/tests/Kilian.Api.IntegrationTests/ProceedsAccounts/ProceedsAccountDetailsTests.cs`: `ProceedsAccountDetails` with stamps and `categories[]` as `CategoryRef` (display names, status). — Model: Haiku
- [X] T098 [P] [US5] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Categories/CategoryDetailsTests.cs`: `CategoryDetails` with stamps, `parent` (`CategoryRef`) for subcategories and `subcategories[]` for parents; `displayName` reflects a parent rename immediately. — Model: Haiku
- [X] T099 [P] [US5] Vitest + axe tests `frontend/tests/unit/taxRates/TaxRateDetailsPage.test.tsx`: `BackLink` first; `h1` "20 %" with "Deaktiviert" badge when inactive; status; stamps; "Erlöskonten mit diesem Steuersatz" links with badges or "Keine."; history expanded, newest first, with labels "Steuersatz"/"Status"; actions deactivate/reactivate and delete only (**no edit**); gone message "Dieser Steuersatz existiert nicht mehr." with the back link; after delete → list with status message. — Model: Haiku
- [X] T100 [P] [US5] Vitest + axe tests `frontend/tests/unit/proceedsAccounts/ProceedsAccountDetailsPage.test.tsx`: `h1` "4020 – Erlöse 20 %"; tax rate as link "20 %" + badge; "Kategorien mit diesem Erlöskonto" by display name; edit, status and delete actions; gone message; history labels. — Model: Haiku
- [X] T101 [P] [US5] Vitest + axe tests `frontend/tests/unit/categories/CategoryDetailsPage.test.tsx`: `h1` and browser title "Weihnachten | Kerzen – KILIAN"; account link; parent link (subcategories) or "Unterkategorien" links (parents); "Für Artikel wählbar": "Ja" / "Nein – hat Unterkategorien"; status dialog with cascade text; cascaded history entries show "Ausgelöst durch: Weihnachten"; gone message. — Model: Haiku
- [X] T102 [P] [US5] Playwright E2E `frontend/tests/e2e/master-data-us5-details.spec.ts` at 360 px and 1280 px with axe: the Independent Test above; a details URL opened in a new tab → "Zurück" leads to the list; an item deleted in another tab → "existiert nicht mehr"; a User opening any details URL sees "Kein Zugriff" and no data request. — Model: Sonnet

### Implementation for User Story 5

- [X] T103 [P] [US5] Extend `GET /api/tax-rates/{id}` in `backend/src/Kilian.Api/TaxRates/TaxRateEndpoints.cs` and `TaxRateResponse.cs` to return `TaxRateDetails` (stamps via `HistoryEndpoints`, related accounts in the same request) until T096 passes. — Model: Haiku
- [X] T104 [P] [US5] Extend `GET /api/proceeds-accounts/{id}` in `backend/src/Kilian.Api/ProceedsAccounts/ProceedsAccountEndpoints.cs` and `ProceedsAccountResponse.cs` to return `ProceedsAccountDetails` until T097 passes. — Model: Haiku
- [X] T105 [P] [US5] Extend `GET /api/categories/{id}` in `backend/src/Kilian.Api/Categories/CategoryEndpoints.cs` and `CategoryResponse.cs` to return `CategoryDetails` until T098 passes. — Model: Haiku
- [X] T106 [US5] Regenerate `openapi.json` and `schema.d.ts`; `OpenApiContractTests` passes for all 20 operations against the merged 001 + 002 + 003 contract. Depends on T103–T105. — Model: Haiku
- [X] T107 [US5] Create `frontend/src/sections/admin/taxRates/TaxRateDetailsPage.tsx` (+ CSS module) per the UI contract's details-page table, using `BackLink` (fallback `/admin/steuersaetze`), `RelatedLinks`, `HistoryList`, the same row actions as the list; add route `/admin/steuersaetze/:id` with title "20 % – KILIAN" (fallback "Steuersatz – KILIAN") until T099 passes. This page sets the pattern for T108 and T109. Depends on T106. — Model: Sonnet
- [X] T108 [US5] Create `frontend/src/sections/admin/proceedsAccounts/ProceedsAccountDetailsPage.tsx` following T107, with the edit action opening `ProceedsAccountFormDialog`; add route `/admin/erloeskonten/:id` until T100 passes. Depends on T107. — Model: Haiku
- [X] T109 [US5] Create `frontend/src/sections/admin/categories/CategoryDetailsPage.tsx` following T107, with edit (`CategoryFormDialog`), status (`CategoryStatusDialog`) and delete actions; add route `/admin/kategorien/:id` until T101 passes. Depends on T107. — Model: Sonnet
- [X] T110 [US5] Make item names links to their details pages in `TaxRateList.tsx`, `ProceedsAccountList.tsx` and `CategoryTree.tsx`; keep `aria-current="page"` on the matching sidebar link on details pages (`frontend/src/shell/sections.ts`), until T102 passes. Depends on T107–T109. — Model: Haiku

**Checkpoint**: All five user stories are independently functional.

---

## Phase 8: Polish & Cross-Cutting Concerns

- [X] T111 [P] Performance tests for SC-007 following `frontend/tests/unit/vendors/VendorsPage.performance.test.tsx`: `frontend/tests/unit/taxRates/TaxRatesPage.performance.test.tsx` (50 rates), `frontend/tests/unit/proceedsAccounts/ProceedsAccountsPage.performance.test.tsx` (200), `frontend/tests/unit/categories/CategoriesPage.performance.test.tsx` (500, incl. collapse/expand all and search); switch, search and collapse send no request. — Model: Haiku
- [X] T112 [P] Review `frontend/src/sections/admin/{taxRates,proceedsAccounts,categories}/` and `frontend/src/components/` for hard-coded user-facing strings outside `de.ts` and English text (SC-009); confirm every new unit and E2E test runs axe. — Model: Haiku
- [X] T113 [P] Verify personal-data and logging rules (Principle III/IV): `ActorId` never serialized; `by` absent for Users on all three `GET /{id}`; no names in logs for the new kinds; one log line per action with `CascadeCount`/`Code` where applicable; add tests in the existing integration test folders where a gap is found. — Model: Sonnet
- [X] T114 Run the full validation from [quickstart.md](./quickstart.md): backend tests with `KILIAN_TEST_SQL`, frontend `npm ci && npm test && npm run lint && npm run api:check`, `dotnet ef migrations has-pending-model-changes`, `podman build -t kilian:local .`, Playwright E2E with the matching `mcr.microsoft.com/playwright` image, and the manual scenarios 1–10; fix failures. Afterwards `git status` shows no `bin/`, `obj/`, `node_modules/`, `dist/`; remove the containers, network and volumes you created. — Model: Sonnet

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: none.
- **Foundational (Phase 2)**: depends on T001; blocks every story. Internal order: T002–T009 (tests, parallel) → T010, T011, T012, T014 (parallel) → T013 → T015 → T016 → T017, T018; frontend T019, T020 → T021 → T022, T023, T024 → T026; T025 and T027 any time.
- **US1 (Phase 3)**: after Phase 2.
- **US2 (Phase 4)**: after Phase 2. Its UI and race tests create tax rates through the API, so it needs T039 (US1 backend); the frontend part needs no US1 UI.
- **US3 (Phase 5)**: after Phase 2 and T056 (accounts API, used by its tests and race tests).
- **US4 (Phase 6)**: after US3 (extends the category endpoints, tree and race tests).
- **US5 (Phase 7)**: after US1–US4 for the respective kind (details pages reuse each kind's dialogs and actions). T103/T104/T105 can start as soon as the matching backend story is done.
- **Polish (Phase 8)**: after all stories.

### User Story Dependencies (the data chain)

```text
Phase 2 ──► US1 (tax rates) ──► US2 (accounts) ──► US3 (categories) ──► US4 (category status)
                 │                    │                  │                      │
                 └────────────────────┴──────────────────┴──────────────────────┴──► US5 (details)
```

Each story is still independently testable: its tests seed the referenced items through the API or the DbContext.

### Within Each User Story

- Tests first and failing → inputs/history/responses → endpoints → regenerate `openapi.json`/`schema.d.ts` → hook → dialog → list/page → route and sidebar link.

### Parallel Opportunities

- Phase 2: T002–T009 together; T010, T011, T012, T014 together; T021–T025 together after T020; T027 alongside everything.
- Within each story every task marked [P] in "Tests" runs together, and the input/history/response tasks run together.
- Backend of one story and frontend of the previous story can overlap (e.g. T053–T056 while T041–T044 are in progress), observing the shared-file rule above.

---

## Parallel Example: User Story 1

```bash
# Tests together (Haiku: T028, T029, T030, T033; Sonnet: T031, T032, T034, T035):
Task: "Unit tests TaxRateInputTests.cs"            # Haiku
Task: "Unit tests TaxRateHistoryTests.cs"          # Haiku
Task: "Integration TaxRateAuthorizationTests.cs"   # Haiku
Task: "Integration TaxRateTests.cs"                # Sonnet
Task: "Integration TaxRateRaceTests.cs"            # Sonnet
Task: "Vitest formatPercentage.test.ts"            # Haiku
Task: "Vitest TaxRatesPage.test.tsx"               # Sonnet
Task: "E2E master-data-us1-tax-rates.spec.ts"      # Sonnet

# Then the building blocks together (all Haiku):
Task: "TaxRateInput.cs"  Task: "TaxRateHistory.cs"  Task: "TaxRateResponse.cs"  Task: "formatPercentage.ts"
```

## Parallel Example: User Story 3

```bash
# Tests together:
Task: "CategoryInputTests.cs / CategoryHistoryTests.cs / CategoryDisplayNameTests.cs"   # Haiku
Task: "CategoryAuthorizationTests.cs / buildTree.test.ts"                               # Haiku
Task: "CategoryTests.cs / CategoryFamilyETagTests.cs / CategoryRaceTests.cs"            # Sonnet
Task: "CategoriesPage.test.tsx / master-data-us3-categories.spec.ts"                    # Sonnet
```

---

## Implementation Strategy

### MVP First (User Story 1 only)

1. Phase 1 (baseline) and Phase 2 (shared helpers, migration, shared components; vendor tests green).
2. Phase 3: tax rates.
3. **Stop and validate** with the US1 Independent Test and quickstart scenario 1.

### Incremental Delivery

1. Setup + Foundational → vendors unchanged on the shared code.
2. US1 tax rates → validate → demo (MVP).
3. US2 accounts → validate.
4. US3 categories tree → validate.
5. US4 category cascades → validate (SC-003).
6. US5 details pages → validate (SC-006).
7. Polish and full quickstart run, then the PR.

### Model budget

- 114 tasks: **69 Haiku**, **45 Sonnet**, **0 Opus**.
- Haiku carries the unit tests, authorization matrices, inputs/history/response records, regeneration, texts, pure helpers and the pages that copy an established pattern; Sonnet carries refactorings, transactions and locking, endpoint handlers, race and family-ETag tests, dialogs and pages that set a pattern, E2E journeys and the final validation.

## Notes

- [P] tasks = different files, no dependencies on incomplete tasks.
- Commit after each task or logical group; stop at any checkpoint to validate the story on its own.
- The migration is not backward-compatible (drops `VendorHistoryEntries`); acceptable while the database is empty (maintainer decision, research R2/R7).
