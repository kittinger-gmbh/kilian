# Tasks: Vendor Management (Lieferanten)

**Input**: Design documents from `/specs/002-vendor-management/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/openapi.yaml](./contracts/openapi.yaml), [contracts/ui-routes.md](./contracts/ui-routes.md), [quickstart.md](./quickstart.md)

**Tests**: INCLUDED. The constitution's Principle I (Test-First) and the plan require failing tests before implementation: unit, integration against a real SQL Server, component tests with axe, and one E2E journey per story.

**Organization**: Grouped by user story. Paths are relative to the repository root (`/Users/benedikt/Code/kilian`).

## Format: `- [ ] [ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: US1–US4 (user story phases only)
- **Model**: the model to run the task with. **Never Opus.** Haiku wherever the task is mechanical, fully specified by this file and the design documents, and touches one or two files. Sonnet where the task needs design judgement, concurrency/security care, runs a multi-step container workflow, or spans several files. If a Haiku task fails twice, rerun it with Sonnet (never Opus).

## Rules for every task

- Follow `CLAUDE.md`: **install nothing on the host**; run .NET, Node, `dotnet ef`, Playwright and SQL Server in Podman (`--rm`, named volumes). Backend tests need `KILIAN_TEST_SQL` pointing at the `kilian-sql` container (see [quickstart.md](./quickstart.md#local-sql-server)). Check `git status` afterwards; never commit `bin/`, `obj/`, `node_modules/` or `dist/`.
- API names, stored data and code identifiers are English; all UI text is German and lives in `frontend/src/i18n/de.ts` (FR-021). Errors are codes, never prose.
- Tests are written first and MUST fail for the right reason before the implementation task starts.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Tooling, packages and CI for the first database

- [X] T001 [P] Create `.config/dotnet-tools.json` pinning the `dotnet-ef` 10.x local tool (manifest only; do not install on the host). — Model: Haiku
- [X] T002 Add `Microsoft.EntityFrameworkCore.SqlServer` 10.x and `Microsoft.EntityFrameworkCore.Design` 10.x (`PrivateAssets=all`, build-time only) to `backend/Directory.Packages.props`, reference them in `backend/src/Kilian.Api/Kilian.Api.csproj`, and regenerate `backend/src/Kilian.Api/packages.lock.json` (and the test projects' lock files if they change) by running `dotnet restore --force-evaluate` in the SDK container. — Model: Sonnet
- [X] T003 [P] Add a section to `.editorconfig` marking `backend/src/Kilian.Api/Data/Migrations/**` as `generated_code = true`. — Model: Haiku
- [X] T004 [P] Update the backend test command in `CLAUDE.md` so it starts/uses the SQL Server container on the `kilian-net` network and passes `KILIAN_TEST_SQL` (copy the commands from [quickstart.md](./quickstart.md#local-sql-server) and the automated-checks table; keep the "never install on the host" rules intact). — Model: Haiku
- [X] T005 [P] Update `.github/workflows/ci.yml`: add a `mcr.microsoft.com/mssql/server:2022-latest` service container (throwaway password generated per run, never logged) to the backend job with `KILIAN_TEST_SQL` set; add a SQL Server container beside the app container in the E2E job with `ConnectionStrings__Kilian` set for the app; add a step running `dotnet ef migrations has-pending-model-changes`. Leave all existing gates unchanged. — Model: Sonnet

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Database, permissions, ETags, API client and shell pieces that every story needs

**⚠️ CRITICAL**: No user story work can begin until T006–T018 are complete (T019–T021 may run in parallel with the stories).

### Tests first

- [X] T006 [P] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Hosting/ETagsTests.cs`: rowversion `byte[8]` → quoted 16-hex-digit strong ETag (e.g. `"00000000000007D1"`) and back; `If-Match` parsing: missing → "missing", `*` → "missing" (bypass not allowed), weak (`W/"…"`), several values and malformed values → rejected, exactly one strong ETag → accepted. — Model: Haiku
- [X] T007 [P] Write failing unit tests in `backend/tests/Kilian.Api.UnitTests/Auth/` (extend the existing permission tests) for the new permissions: `vendors.view` is granted to **User and Admin**, `vendors.manage` to **Admin only**, deny by default for no role; `GET /api/me` lists both for Admins and `vendors.view` for Users. — Model: Haiku
- [X] T008 [P] Write failing Vitest tests for the API client's new `send(method, path, { body, etag })` in `frontend/tests/unit/api/client.send.test.ts`: sets `Content-Type` for bodies and `If-Match` when `etag` is given; returns the `ETag` response header; throws `ValidationError` (field → codes) on 400 and on 409 `errors`, `PreconditionFailedError` on 412, `NotFoundError` on 404, and keeps throwing the existing `ApiError`/`NetworkError` otherwise. — Model: Haiku

### Implementation

- [X] T009 Implement `backend/src/Kilian.Api/Hosting/ETags.cs` (format rowversion, parse/require `If-Match` exactly as in research R4: missing or `*` → 428; ETag mismatch → 412) until T006 passes. — Model: Sonnet
- [X] T010 Extend `backend/src/Kilian.Api/Auth/Permissions.cs` with `VendorsView` (`vendors.view`, added to `UserGrants`) and `VendorsManage` (`vendors.manage`, Admin only) until T007 passes; add the authorization policies the same way as the existing ones. — Model: Haiku
- [X] T011 [P] Create entities in `backend/src/Kilian.Api/Vendors/Vendor.cs` and `backend/src/Kilian.Api/Vendors/VendorHistoryEntry.cs` exactly per [data-model.md](./data-model.md). `Vendor`: `Id` Guid (assigned with `Guid.CreateVersion7()`, never reused); `Name` `nvarchar(100)`; `CalculationFactor` `decimal(3,2)`; `IsActive` `bit`; `RowVersion` `rowversion` concurrency token. `VendorHistoryEntry`: `Id` `bigint identity`; `VendorId` `uniqueidentifier` (indexed, **no foreign key**); `Event` `byte`-backed enum `Created|Changed|Deactivated|Reactivated|Deleted` stored as `tinyint`; `OccurredAt` `datetimeoffset` (UTC); `ActorId` `nvarchar(64)` (Entra `oid`, never exposed); `ActorName` `nvarchar(256)`; `Changes` `nvarchar(max)` JSON `[{field, old, new}]` keeping JSON value types. Nullable enabled, warnings-as-errors. — Model: Sonnet
- [X] T012 Create `backend/src/Kilian.Api/Data/KilianDbContext.cs`: `Vendors` and `VendorHistoryEntries` sets; `Vendor.Name` with collation `Latin1_General_100_CI_AS` and a **unique index** on `Name`; `RowVersion` as concurrency token; index `(VendorId, OccurredAt, Id)` on history; no foreign key between the tables. Create `backend/src/Kilian.Api/Data/DataExtensions.cs`: `AddKilianData` (connection string `ConnectionStrings:Kilian`, `EnableRetryOnFailure()`, `TimeProvider` registered as `TimeProvider.System`) and `MigrateAsync` at startup before listening (process exits if migration fails; research R2). Depends on T011. — Model: Sonnet
- [X] T013 Generate the initial EF Core migration into `backend/src/Kilian.Api/Data/Migrations/` with `dotnet ef migrations add InitialVendors` in the SDK container (`dotnet tool restore` first; use the `kilian-nuget` volume), then check `dotnet ef migrations has-pending-model-changes` is clean. Do not hand-edit generated files. Depends on T012. — Model: Sonnet
- [X] T014 Wire up `backend/src/Kilian.Api/Program.cs`: `AddKilianData()`, migrate on startup, an empty `MapVendors()` call (route group `/api/vendors`, to be filled by the stories) and keep `/health/ready` free of the database (research R11). Depends on T012. — Model: Sonnet
- [X] T015 Extend `backend/tests/Kilian.Api.IntegrationTests/Support/KilianFactory.cs`: read `KILIAN_TEST_SQL`, create a uniquely named database per test class, apply the migrations, drop it afterwards, expose a fixed fake `TimeProvider`; **fail (not skip)** with a clear message when `KILIAN_TEST_SQL` is missing; helpers to mint real JWTs for Admin, User and no-role callers (reuse 001's helpers). Depends on T012, T013. — Model: Sonnet
- [X] T016 Create `backend/tests/Kilian.Api.IntegrationTests/Contract/OpenApiContractTests.cs`: load `specs/*/contracts/openapi.yaml` of **all** features, merge `paths` and `components.schemas`, and compare with the generated OpenAPI document of the running app (research R12). It may fail until the vendor endpoints exist; keep it in the suite. — Model: Sonnet
- [X] T017 Extend `frontend/src/api/client.ts` with `send(method, path, { body, etag })` and the typed errors `ValidationError`, `PreconditionFailedError`, `NotFoundError` until T008 passes. Depends on T008. — Model: Sonnet
- [X] T018 [P] Make section sidebars data: extend `frontend/src/shell/sections.ts` with a list of links per section (Admin → "Lieferanten" → `/admin/lieferanten`, permission `vendors.manage`) and pass them through `frontend/src/shell/AppShell.tsx` to the sidebar component (`aria-label="Aktionen"`, `aria-current="page"` on the active link, also inside the phone sidebar dialog, which closes on navigation). Update the existing shell tests and add one for the Admin link; the "Admin" tab stays current on `/admin/lieferanten`. — Model: Sonnet

### Parallel, not blocking stories

- [X] T019 [P] Add all vendor texts from the "German texts" tables in [contracts/ui-routes.md](./contracts/ui-routes.md) (every key, including those below the part shown in the first table: confirmations, delete dialog, history events and labels, `vendors.saveFailed`, `vendors.deleted`, `vendors.history.*`) to `frontend/src/i18n/de.ts`, with the exact German wording from that file. — Model: Haiku
- [X] T020 [P] Create `infra/modules/sql.bicep`: logical server (Entra-only auth, SQL logins disabled, the app's user-assigned managed identity as Entra administrator, minimum TLS 1.2, firewall rule "Allow Azure services") and database `kilian`; SKU and free-limit settings explicit. Parameters for prod: **Basic 5 DTU, 2 GB**; for dev: **General Purpose serverless, `useFreeLimit: true`, `freeLimitExhaustionBehavior: AutoPause`, 0.5–1 vCore, auto-pause after 60 min**. See research R1 and R3. — Model: Sonnet
- [X] T021 [P] Wire the module in: `infra/main.bicep` (invoke `sql.bicep`, pass the connection string), `infra/modules/containerapp.bicep` (env var `ConnectionStrings__Kilian` = `Server=tcp:<server>.database.windows.net;Database=kilian;Authentication=Active Directory Managed Identity;User Id=<identity client id>;Encrypt=True`, no secret), `infra/env/dev.bicepparam` and `infra/env/prod.bicepparam` (SQL SKU / free-offer settings, explicit). Validate with `az bicep build`/what-if in a container only; never apply. Depends on T020. — Model: Sonnet

**Checkpoint**: Database, migrations, permissions, ETags and client plumbing ready; stories can begin.

---

## Phase 3: User Story 1 — Add vendors and see the vendor list (Priority: P1) 🎯 MVP

**Goal**: An Admin opens Admin → "Lieferanten", sees the list (or the empty message), adds vendors with name and factor, and the data persists.

**Independent Test**: Sign in as Admin, add two vendors, reload and sign in on another device; both are listed with the entered values; duplicates and invalid factors are refused. Users can read the list through the API but not create.

### Tests for User Story 1 (write first, must fail)

- [X] T022 [P] [US1] Unit tests `backend/tests/Kilian.Api.UnitTests/Vendors/VendorInputTests.cs` for validation and trimming: name trimmed; `required` (missing/empty/white space); `tooLong` (> 100 after trimming, exactly 100 ok); `invalidCharacters` (`\u0000`–`\u001F`, `\u007F`); factor `required` (missing/not a number); `outOfRange` (0.8, 0.99, 10, 25, 9.991); `tooManyDecimals` (2.555); accepted: 1.0, 1.00, 2.5, 9.99. All errors of a request returned together (FR-013). — Model: Haiku
- [X] T023 [P] [US1] Unit tests `backend/tests/Kilian.Api.UnitTests/Vendors/VendorHistoryTests.cs` for the `Created` entry: `changes` lists `name`, `calculationFactor`, `isActive` with `old: null` and values in their JSON types (string, number, boolean). — Model: Haiku
- [X] T024 [P] [US1] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Vendors/VendorAuthorizationTests.cs` for `GET /api/vendors` and `POST /api/vendors`: anonymous → 401, no role → 403, User → 200 on GET and 403 on POST, Admin → 200/201. Also a matrix row set for every other vendor endpoint of this feature is added by the later stories' tests. — Model: Sonnet
- [X] T025 [P] [US1] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Vendors/CreateVendorTests.cs`: 201 with `Location` and `ETag`, new vendor active; list sorted by name ignoring capitalisation; list items carry `etag`; 400 codes from T022 returned together and nothing saved; 409 `errors.name = ["duplicate"]` for `dekowelt gmbh` and `Dekowelt GmbH` against `Dekowelt GmbH` (also against a deactivated vendor, set up directly in the database); accent-sensitive ("Müller" ≠ "Muller"); **parallel insert race** (two simultaneous POSTs with the same name → exactly one 201, one 409); a `Created` history row exists in the same transaction (check via the database) and none for refused requests; oversize body (> 16 KB) refused; wrong content type → 415. — Model: Sonnet
- [X] T026 [P] [US1] Integration test `backend/tests/Kilian.Api.IntegrationTests/Vendors/PersistenceTests.cs`: data survives a new factory/host instance against the same database (SC-004). — Model: Haiku
- [X] T027 [P] [US1] Vitest tests `frontend/tests/unit/vendors/calculationFactor.test.ts`: parse `"2,5"` and `"2.5"` → 2.5, reject `"abc"` and `"1.000,5"`, format 2.5 → `"2,50"`, 1 → `"1,00"`. — Model: Haiku
- [X] T028 [P] [US1] Vitest + Testing Library + `vitest-axe` tests `frontend/tests/unit/vendors/VendorsPage.add.test.tsx`: empty state (`vendors.empty` + add button); list shows name and factor "2,50"; add dialog: German field errors with `aria-invalid`/`aria-describedby`, focus on first invalid field, values kept; server 409 duplicate shown at the name field; cancel saves nothing; confirmation in the `role="status"` live region; network failure shows `vendors.saveFailed` and keeps values; "Speichern" disabled and reads "Wird gespeichert …" while saving; axe finds no violations in page and dialog. — Model: Sonnet
- [X] T029 [P] [US1] Playwright E2E `frontend/tests/e2e/vendors-us1-add-list.spec.ts` at 360 px and 1280 px with axe scans: Admin finds "Lieferanten" in the sidebar, sees the empty message, adds "Dekowelt GmbH" with "2,5", sees "2,50", reloads and still sees it; invalid inputs refused; no horizontal page scroll at 360 px; a User opening `/admin/lieferanten` sees "Kein Zugriff". — Model: Sonnet

### Implementation for User Story 1

- [X] T030 [P] [US1] Implement `backend/src/Kilian.Api/Vendors/VendorInput.cs` (request body, trimming, validation to error codes per [data-model.md](./data-model.md); `decimal` parsing; no floating-point) until T022 passes. — Model: Sonnet
- [X] T031 [P] [US1] Implement `backend/src/Kilian.Api/Vendors/VendorHistory.cs` with the `Created` entry builder (diff of old/new, typed JSON values) until T023 passes; structure it so later stories add `Changed`, `Deactivated`, `Reactivated`, `Deleted` without rewriting. — Model: Sonnet
- [X] T032 [US1] Implement `GET /api/vendors` (all vendors, sorted by `Name` in the database, with `etag`; `vendors.view`) and `POST /api/vendors` (`vendors.manage`; read body by hand as JSON, 16 KB limit, unknown properties ignored; trim and validate; duplicate pre-check plus mapping of SQL errors 2601/2627 to 409 `name: duplicate`; vendor + `Created` history entry in the **same transaction**; `Location` and `ETag` headers; structured log `"Vendor {VendorId} {Event}"` without the name) in `backend/src/Kilian.Api/Vendors/VendorEndpoints.cs` until T024–T026 pass. Depends on T030, T031. — Model: Sonnet
- [X] T033 [US1] Regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts` (via the repo's existing generation commands, in containers) and make T016's contract test pass for the endpoints implemented so far. Depends on T032. — Model: Haiku
- [X] T034 [P] [US1] Create `frontend/src/sections/admin/vendors/calculationFactor.ts` (parse `,`/`.`; format with `Intl.NumberFormat("de-DE", { minimumFractionDigits: 2, maximumFractionDigits: 2 })`) until T027 passes. — Model: Haiku
- [X] T035 [P] [US1] Create `frontend/src/sections/admin/vendors/useVendors.ts`: load the list, `create`, refresh after every successful write, loading/error state, no data-fetching library. Depends on T017, T033. — Model: Sonnet
- [X] T036 [P] [US1] Create `frontend/src/sections/admin/vendors/VendorList.tsx` and `VendorList.module.css`: semantic `<table>` (visually hidden caption "Lieferanten", columns Name, Kalkulation right-aligned "2,50", Aktionen) from 768 px; stacked cards below via CSS only (same markup), `overflow-wrap: anywhere`, no horizontal page scroll at 360 px. Edit/deactivate/delete buttons are added by later stories. — Model: Sonnet
- [X] T037 [US1] Create `frontend/src/sections/admin/vendors/VendorFormDialog.tsx` in **add mode**: native modal `<dialog>` with `aria-labelledby`, fields "Name" (no `maxlength`, autocomplete off) and "Kalkulation" (`inputmode="decimal"`, hint "z. B. 2,5"), client checks mirroring the server, field errors mapped from codes to German, focus on "Name" at open and returned to the opener on close, Esc cancels, saving state, 409 duplicate at the name field, `vendors.saveFailed` on network failure. Written so US2 adds edit mode to the same component. Depends on T034, T019. — Model: Sonnet
- [X] T038 [US1] Create `frontend/src/sections/admin/vendors/VendorsPage.tsx` (h1, toolbar with "Lieferant hinzufügen", polite live region, loading / load-error with "Erneut versuchen" / empty states, list) and add the route `/admin/lieferanten` (permission `vendors.manage`, title "Lieferanten – kilian", "Kein Zugriff" for Users, no vendor request sent) in `frontend/src/routes.tsx` until T028 and T029 pass. Depends on T018, T035, T036, T037. — Model: Sonnet

**Checkpoint**: US1 is fully functional and independently testable — this is the MVP.

---

## Phase 4: User Story 2 — Edit a vendor (Priority: P2)

**Goal**: An Admin changes name and factor of any vendor; concurrent edits are detected; the edit dialog shows who created/last changed the vendor and offers the full history.

**Independent Test**: Edit a vendor's name and factor, reload; rename to another vendor's name (refused); two Admins editing the same vendor (second refused, current values shown); expand "Verlauf" and see one row per action.

### Tests for User Story 2 (write first, must fail)

- [X] T039 [P] [US2] Extend `backend/tests/Kilian.Api.UnitTests/Vendors/VendorHistoryTests.cs` for `Changed`: only changed fields among `name`, `calculationFactor`; name and factor changed together → **one** entry listing both; no changes → no entry (no-op); capitalisation-only rename counts as a change. — Model: Haiku
- [X] T040 [P] [US2] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Vendors/UpdateVendorTests.cs` for `PUT /api/vendors/{id}`: 200 with new `ETag`; validation codes as in T022 and nothing saved; 409 duplicate against another vendor; renaming to a different capitalisation of its **own** name succeeds; deactivated vendor can be edited and stays deactivated; no-op → 200, unchanged ETag, no history entry; `If-Match` missing or `*` → 428; unknown id → 404 (checked before the ETag); stale ETag → 412 and nothing changed; concurrent saves with the same ETag → one 200, one 412; one `Changed` history entry per successful save and none for refused ones; User → 403, anonymous → 401. — Model: Sonnet
- [X] T041 [P] [US2] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Vendors/VendorDetailsAndHistoryTests.cs`: `GET /api/vendors/{id}` returns the vendor with `ETag`, `created` and `lastChanged` with `at` always and `by` **only for Admins** (User → 200 without `by`); 404 for unknown id; `GET /api/vendors/{id}/history` newest first, Admin only (User → 403, anonymous → 401), 404 only when the id has no entries, **still returned after the vendor was deleted** (set up directly in the database), changes with typed values, `ActorId` never in the response. — Model: Sonnet
- [X] T042 [P] [US2] Vitest + axe tests `frontend/tests/unit/vendors/VendorFormDialog.edit.test.tsx` and `VendorHistory.test.tsx`: edit dialog loads current values; "Erstellt am … von …" and "Zuletzt geändert am …, … von …" shown (date `dd.MM.yyyy`, time `HH:mm`); history `<details>` collapsed on every open and fetched only on first open; one `<li>` per entry, newest first, German events ("Angelegt", "Geändert", "Deaktiviert", "Reaktiviert") and joined changes ("Name: Papierhaus → PapierHaus, Kalkulation: 2,50 → 2,80"; created shows only new values; `isActive` as "Aktiv"/"Deaktiviert"); history load failure shows `vendors.history.loadFailed` and reopening retries; 412 keeps the dialog open, shows `vendors.conflict`, replaces fields with current values and reloads an opened history; 404 closes the dialog with `vendors.gone` and refreshes; deactivated vendor shows "Status: Deaktiviert". — Model: Sonnet
- [X] T043 [P] [US2] Playwright E2E `frontend/tests/e2e/vendors-us2-edit.spec.ts` (360 px and 1280 px, axe): change factor 2,50 → 2,80; refused rename to another vendor's name; capitalisation-only rename; cancel keeps values; two browser contexts → second save refused with the conflict message; history shows all events with old → new values; name and factor changed together appear as one row. — Model: Sonnet

### Implementation for User Story 2

- [X] T044 [US2] Extend `backend/src/Kilian.Api/Vendors/VendorHistory.cs` with the `Changed` entry (one entry per action, no-op detection) until T039 passes. — Model: Sonnet
- [X] T045 [US2] In `backend/src/Kilian.Api/Vendors/VendorEndpoints.cs` implement `PUT /api/vendors/{id}` (existence check first → 404; `If-Match` rules from `ETags`; trim/validate; duplicate pre-check excluding the vendor's own id plus 2601/2627 mapping; `DbUpdateConcurrencyException` → 412 or 404 if the row is gone; `Changed` entry in the same transaction; no-op returns 200 unchanged; `ETag` header; structured log), `GET /api/vendors/{id}` (`vendors.view`; `created`/`lastChanged` from the vendor's oldest and newest history entry via the `(VendorId, OccurredAt, Id)` index; `by` only when the caller holds `vendors.manage`) and `GET /api/vendors/{id}/history` (`vendors.manage`, newest first, works for deleted vendors, 404 only without entries, never expose `ActorId`) until T040 and T041 pass. Depends on T044. — Model: Sonnet
- [X] T046 [US2] Regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts` and make T016 pass for the new operations. Depends on T045. — Model: Haiku
- [X] T047 [US2] Extend `frontend/src/sections/admin/vendors/useVendors.ts` with `get(id)`, `update(id, input, etag)`, `getHistory(id)` and conflict handling (412 → re-read via `GET`; 404 → refresh list). Depends on T046. — Model: Sonnet
- [X] T048 [P] [US2] Create `frontend/src/sections/admin/vendors/VendorHistory.tsx`: created/last-changed lines plus native `<details>`/`<summary>` "Verlauf", collapsed by default, lazy-loaded on first open, `<ol>` with one `<li>` per entry as specified in [contracts/ui-routes.md](./contracts/ui-routes.md#history-section-edit-dialog-fr-012e); changes wrap inside the row on narrow screens. Depends on T019. — Model: Sonnet
- [X] T049 [US2] Add **edit mode** to `frontend/src/sections/admin/vendors/VendorFormDialog.tsx` (loads `getVendor`, renders `VendorHistory`, sends `If-Match`, handles 412/404 as in the UI contract, "Bearbeiten" action with `aria-label="{name} bearbeiten"` in `VendorList.tsx`, wiring in `VendorsPage.tsx`) until T042 and T043 pass. Depends on T047, T048. — Model: Sonnet

**Checkpoint**: US1 and US2 work independently.

---

## Phase 5: User Story 3 — Deactivate, reactivate and hide deactivated vendors (Priority: P3)

**Goal**: Admins deactivate/reactivate vendors from the list; deactivated vendors are hidden by default and shown via "Deaktivierte anzeigen", clearly marked.

**Independent Test**: Deactivate a vendor (it disappears), switch the toggle on (listed with "Deaktiviert"), reactivate it (back in the default list).

### Tests for User Story 3 (write first, must fail)

- [X] T050 [P] [US3] Extend `VendorHistoryTests.cs` for `Deactivated` (`isActive: true → false`) and `Reactivated` (`false → true`), each a single entry. — Model: Haiku
- [X] T051 [P] [US3] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Vendors/VendorActiveTests.cs` for `PUT /api/vendors/{id}/active`: 200 and new `ETag` for both transitions; name and factor untouched; setting the current value is a no-op (200, unchanged ETag, no history entry); 400 `isActive: required` for a missing or non-boolean value; 428/404/412 rules; stale ETag from the list is refused; one history entry per successful action and none for refused ones; User → 403, anonymous → 401. — Model: Sonnet
- [X] T052 [P] [US3] Vitest + axe tests `frontend/tests/unit/vendors/VendorsPage.status.test.tsx`: toggle "Deaktivierte anzeigen" off on every open and not persisted; hides/shows deactivated vendors without a request; "Deaktiviert" badge as text, Status column only while the toggle is on; `vendors.onlyInactive` when only deactivated vendors exist and the toggle is off; deactivate/reactivate with accessible names (`{name} deaktivieren`) and confirmation in the live region; no confirmation dialog; after deactivating with the toggle off, focus moves to the next row's first action or the add button; 412 → `vendors.conflict` and list refresh; 404 → `vendors.gone`. — Model: Sonnet
- [X] T053 [P] [US3] Playwright E2E `frontend/tests/e2e/vendors-us3-deactivate.spec.ts` (360 px and 1280 px, axe): deactivate → disappears; toggle on → listed with "Deaktiviert"; reactivate → remains after toggling off; editing a deactivated vendor keeps it deactivated. — Model: Sonnet

### Implementation for User Story 3

- [X] T054 [US3] Extend `VendorHistory.cs` with the `Deactivated` and `Reactivated` entries until T050 passes. — Model: Haiku
- [X] T055 [US3] Implement `PUT /api/vendors/{id}/active` (body `{ "isActive": bool }`, validation code `required`, the ETag rules, same-transaction history entry, no-op handling, structured log) in `backend/src/Kilian.Api/Vendors/VendorEndpoints.cs` until T051 passes, then regenerate `openapi.json` and `schema.d.ts` and re-run T016. Depends on T054. — Model: Sonnet
- [X] T056 [US3] Extend `useVendors.ts` with `setActive(id, isActive, etag)` and the 412/404 handling for list actions. Depends on T055. — Model: Sonnet
- [X] T057 [US3] In `VendorList.tsx`, `VendorsPage.tsx` and its CSS module add: the "Deaktivierte anzeigen" checkbox (component state only), client-side filtering, the "Deaktiviert" text badge and Status column while the toggle is on, the "Deaktivieren"/"Reaktivieren" buttons with vendor-specific `aria-label`s, the `vendors.onlyInactive` state, and the focus handling after a row disappears, until T052 and T053 pass. Depends on T056. — Model: Sonnet

**Checkpoint**: US1–US3 work independently.

---

## Phase 6: User Story 4 — Delete a vendor created by mistake (Priority: P4)

**Goal**: Admins permanently delete a vendor after confirmation; history stays; the name becomes free again. The "has articles" refusal (FR-009, FR-012b) is **not built** here because articles do not exist yet; it is documented in the contract as "added by the article feature" (research R8).

**Independent Test**: Add a vendor, delete it after confirming, check it is gone (also with the toggle on) and its name can be reused; cancelling keeps it.

### Tests for User Story 4 (write first, must fail)

- [X] T058 [P] [US4] Extend `VendorHistoryTests.cs` for `Deleted`: all attributes with `new: null` and the old values. — Model: Haiku
- [X] T059 [P] [US4] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Vendors/DeleteVendorTests.cs` for `DELETE /api/vendors/{id}`: 204; vendor gone from list and `GET`; name can be reused; id never reused; `Deleted` history entry written in the same transaction and still returned by the history endpoint; 428 without `If-Match`; 404 for unknown or already deleted vendor (checked first); stale ETag → 412 and the vendor remains; delete racing an update → exactly one wins; User → 403, anonymous → 401. — Model: Sonnet
- [X] T060 [P] [US4] Vitest + axe tests `frontend/tests/unit/vendors/DeleteVendorDialog.test.tsx`: `<dialog role="alertdialog">` titled "Lieferant löschen?", names the vendor and states it cannot be undone, focus starts on "Abbrechen", "Endgültig löschen" is the danger button; cancel changes nothing; success shows `vendors.deleted` and refreshes the list; 412 → `vendors.conflict` and refresh; 404 → `vendors.gone` and refresh. — Model: Sonnet
- [X] T061 [P] [US4] Playwright E2E `frontend/tests/e2e/vendors-us4-delete.spec.ts` (360 px and 1280 px, axe): add, delete with confirmation in under 15 s, gone with and without the toggle, name reusable, cancel keeps the vendor. — Model: Sonnet

### Implementation for User Story 4

- [X] T062 [US4] Extend `VendorHistory.cs` with the `Deleted` entry until T058 passes. — Model: Haiku
- [X] T063 [US4] Implement `DELETE /api/vendors/{id}` (existence → 404 first, `If-Match` rules, delete and `Deleted` entry in one transaction, `DbUpdateConcurrencyException` handling, structured log) in `backend/src/Kilian.Api/Vendors/VendorEndpoints.cs` until T059 passes; leave a comment-free hook point so the article feature can add its 409 check inside the same transaction; regenerate `openapi.json` and `schema.d.ts` and re-run T016. Depends on T062. — Model: Sonnet
- [X] T064 [P] [US4] Create `frontend/src/sections/admin/vendors/DeleteVendorDialog.tsx` (as specified in [contracts/ui-routes.md](./contracts/ui-routes.md#delete-confirmation)). Depends on T019. — Model: Sonnet
- [X] T065 [US4] Add `remove(id, etag)` to `useVendors.ts`, the "Löschen" button (`aria-label="{name} löschen"`) to `VendorList.tsx` and the dialog wiring to `VendorsPage.tsx` until T060 and T061 pass. Depends on T063, T064. — Model: Sonnet

**Checkpoint**: All four user stories are independently functional.

---

## Phase 7: Polish & Cross-Cutting Concerns

- [X] T066 [P] Performance check for SC-005: seed 500 vendors in a throwaway database, measure list load and toggle in a Vitest/Playwright test (toggle must not trigger a request); record the result in the PR description, not in the repo. — Model: Sonnet
- [X] T067 [P] Review all vendor screens for English user-facing text and WCAG 2.1 AA (SC-007): search `frontend/src/sections/admin/vendors/` for hard-coded strings outside `de.ts`; confirm axe passes in every vendor test and E2E file. — Model: Haiku
- [X] T068 [P] Verify the data-model personal-data rules: `ActorId` never serialized, `by` absent for Users on `GET /api/vendors/{id}`, vendor names not logged; add or fix tests where a gap is found. — Model: Sonnet
- [X] T069 [P] Update `README.md` (and `CLAUDE.md` if T004 left gaps) for the database: local SQL Server via Podman, `KILIAN_TEST_SQL`, "use `podman build`" for the image, startup migrations, backward-compatible-migration rule (research R2). — Model: Haiku
- [X] T070 Run the full validation from [quickstart.md](./quickstart.md): backend tests, frontend tests/lint/`api:check`, `has-pending-model-changes`, image build and Playwright E2E, plus the manual scenarios; fix failures. Afterwards `git status` shows no `bin/`, `obj/`, `node_modules/`, `dist/`; remove the containers, network and volumes you created. — Model: Sonnet
- [ ] T071 Review the Bicep what-if output for dev and prod (SQL server, database, firewall rule, env var) without applying anything, and confirm the estimated added cost is ≈ €4.50/month in prod and €0 in dev. — Model: Sonnet

---

## Phase 8: UI refinements (user feedback)

**Purpose**: Changes requested after the first review of the vendor page (spec amendment of 2026-10-28, FR-019, FR-023..FR-025; [contracts/ui-routes.md](./contracts/ui-routes.md)). Frontend only; no API change.

- [X] T072 [P] Add the semantic tokens `--color-info`, `--color-row-alt` and the `*-bg` tints for danger/success/warning/info to `frontend/src/styles/tokens.css` with measured contrast (text ≥ 4.5 : 1, icons and borders ≥ 3 : 1), and the new German keys (`vendors.search.*`, `vendors.noResults`, `vendors.resultCount.*`, `vendors.statusBar.close`) to `de.ts`; remove the now unused visible action texts. — Model: Sonnet
- [X] T073 [P] Create inline SVG icons (`Icons.tsx`) and the 44 × 44 px `RowActionButton` (tone colour, `aria-label` + `title`, focus ring) in `frontend/src/sections/admin/vendors/`. — Model: Sonnet
- [X] T074 [P] Create the reusable `StatusBar.tsx` + `StatusBar.module.css` (always-present `role="status"` and `role="alert"` regions, tones success/warning/error with icon, 6 s auto-dismiss for success only, close button, reduced-motion safe, safe-area padding). — Model: Sonnet
- [X] T075 Rework `VendorList` (right-aligned "Aktionen" column, zebra banding, phone cards with right-aligned actions and banding) and `VendorsPage` (icon action buttons, switch `<input type="checkbox" role="switch">` and name search above the table, `noResults`, polite result count, status bar instead of the inline message, bottom padding, focus handling kept). Depends on T072–T074. — Model: Sonnet
- [X] T076 Update the unit tests (switch role, messages in the status bar, `role="alert"` for conflict/gone, icon buttons) and add `VendorsPage.search.test.tsx` and `StatusBar.test.tsx` (name-only search, case-insensitivity, combination with the switch, no-results, auto-dismiss with fake timers, close button, axe in the new states). Depends on T075. — Model: Sonnet
- [X] T077 Update the Playwright specs `vendors-us1..us4` (switch selector, icon buttons by accessible name and size, status bar position, `role="alert"` for conflicts) and add the search/status bar steps to `vendors-us1-add-list.spec.ts`. Depends on T075. — Model: Sonnet
- [X] T078 Update `spec.md` (amendment, clarifications, FR-019/FR-023..FR-025, assumptions), `contracts/ui-routes.md` and this task list. — Model: Sonnet
- [X] T079 Run eslint, prettier, `tsc`, `npm run api:check`, `brand:check`, the full Vitest suite and the vendor E2E specs against the rebuilt image; rebuild `kilian:local` and restart the local `kilian-dev` container. Depends on T076, T077. — Model: Sonnet

---

## Phase 9: UI refinements 2

**Purpose**: Further review feedback (spec clarifications of 2026-10-28, FR-017, FR-019, FR-026, FR-027; [contracts/ui-routes.md](./contracts/ui-routes.md)).

- [X] T080 [P] Add `PlusIcon` to `Icons.tsx` and turn "Lieferant hinzufügen" into a 44 × 44 px filled brand icon button (`aria-label` + `title`) at the right end of the list toolbar row, aligned with the row action buttons; phone layout wraps (search, then switch and button). — Model: Sonnet
- [X] T081 [P] Remove the Status column and the `showStatus` prop from `VendorList`; show the "Deaktiviert" badge next to the name in the Name cell; fixed column widths so toggling does not shift the layout; remove the unused `vendors.column.status` key. — Model: Sonnet
- [X] T082 Generalise `DeleteVendorDialog` with a `kind` (delete, deactivate, reactivate), add the `vendors.deactivate.*` / `vendors.reactivate.*` German keys, and make the row buttons open it; the `PUT .../active` call happens on confirm; focus handling after a vanished row kept. — Model: Sonnet
- [X] T083 Update the unit tests (three columns in both toggle states, badge in the name cell, icon add button, confirmation dialogs: cancel sends nothing, confirm sends `PUT` with `If-Match`, axe) and the Playwright specs `vendors-us1..us4`. Depends on T080–T082. — Model: Sonnet
- [X] T084 Update `spec.md` (FR-017, FR-019, FR-026, FR-027, US3 scenarios, clarifications), `contracts/ui-routes.md` and this task list. — Model: Sonnet
- [X] T085 Run eslint, prettier, `tsc`, `api:check`, `brand:check`, the full Vitest suite; rebuild `kilian:local`, restart `kilian-dev` without losing its environment and run the vendor E2E specs against it. Depends on T083. — Model: Sonnet

---

## Phase 10: Colour tweaks and design guidelines

**Purpose**: Review feedback of 2026-10-28 (spec clarification "Which colours do the add and deactivate buttons use?") and recording the design choices for future pages ([design-guidelines.md](../../.specify/memory/design-guidelines.md), constitution 1.2.0).

- [X] T086 [P] Add `--color-success-hover` and `--color-brand-bg` to `frontend/src/styles/tokens.css` with measured contrast; make the add button filled green and the deactivate row button and dialog confirm button exactly `--color-brand` (`RowActionButton` tone `accent`); reactivate stays green, edit blue, delete red; add `colourTokens.test.ts`. — Model: Sonnet
- [X] T087 [P] Update `spec.md` (clarification of 2026-10-28) and `contracts/ui-routes.md` for the new colours. — Model: Sonnet
- [X] T088 Write `.specify/memory/design-guidelines.md` from the implemented palette, layout, feedback, dialog, icon, text and accessibility choices. — Model: Sonnet
- [X] T089 Amend the constitution (1.1.0 → 1.2.0, "UI Design Guidelines"), extend the Constitution Check in `.specify/templates/plan-template.md`, add a "Design" pointer to `CLAUDE.md` and a UI row to this plan's Constitution Check. Depends on T088. — Model: Sonnet
- [X] T090 Run eslint, prettier, `tsc`, `api:check`, `brand:check`, the full Vitest suite; rebuild `kilian:local`, restart `kilian-dev` without losing its environment and run the vendor E2E specs against it. Depends on T086. — Model: Sonnet

---

## Phase 11: Vendor details page and history layout

**Purpose**: Review feedback of 2026-10-28 (spec clarifications "Can an Admin look at a single vendor without editing it?" and "How is a history entry laid out?", User Story 5, FR-028, FR-029).

- [X] T091 [P] Add the route `/admin/lieferanten/:id` (permission `vendors.manage`, fallback title "Lieferant"), turn the name in `VendorList` into a router link (rust, underlined, same bold look) and wrap the existing `VendorsPage` tests in a router. — Model: Sonnet
- [X] T092 [P] Split `useVendors.ts` so that `useVendorApi` (read vendor, history, save) works without loading the list; add `formatStamp.ts`. — Model: Sonnet
- [X] T093 Build `VendorDetailsPage` (back link, h1 with badge and the row action buttons edit / deactivate / reactivate / delete reusing `VendorFormDialog` and `DeleteVendorDialog`, data `<dl>` without the name, own section for created / last changed, loading / gone / error states, status bar, document title) and its CSS module; delete returns to the list with the message via router state. Depends on T091, T092. — Model: Sonnet
- [X] T094 Restructure `VendorHistory`: shared `HistoryList` with one `<li>` per entry, a header line "date, time · event von name" and one line per changed field; `VendorHistorySection` (expanded, h2) for the page; remove the history (collapsed `<details>`, `loadHistory`) from `VendorFormDialog`, which keeps only the created / last changed lines; new German keys, remove the old `vendors.history.entry/change/value/separator`. — Model: Sonnet
- [X] T095 Add `VendorDetailsPage.test.tsx`, replace `VendorHistory.test.tsx` by `VendorHistorySection.test.tsx` (per-field lines, retry), add the action tests to the details page tests, update the edit-dialog tests (no history), add `vendors-us5-details.spec.ts` and adjust `vendors-us2-edit.spec.ts` for the new history lines. Depends on T093, T094. — Model: Sonnet
- [X] T096 Update `spec.md` (US5, FR-012e, FR-028, FR-029, US2 scenarios 8/9, clarifications), `contracts/ui-routes.md`, `plan.md`, `.specify/memory/design-guidelines.md` (1.1.0: details page pattern, history entry layout) and this task list. — Model: Sonnet
- [X] T097 Run eslint, prettier, `tsc`, `api:check`, `brand:check`, the full Vitest suite; rebuild `kilian:local`, restart `kilian-dev` without losing its environment and run all vendor (us1..us5) and 001 E2E specs against it. Depends on T095. — Model: Sonnet

---

## Phase 12: Final trims

**Purpose**: Review feedback of 2026-10-28: the edit dialog no longer repeats the created / last changed lines; the details page shows them without a heading.

- [X] T098 [P] Remove the created / last changed lines from `VendorFormDialog` (the details page is the place for them) and adjust the edit-dialog tests. — Model: Haiku
- [X] T099 [P] Details page: the created / last changed block has no heading, is a `role="group"` with an `aria-label` and is separated by single horizontal lines; adjust `VendorDetailsPage.test.tsx` and `vendors-us2-edit.spec.ts` / `vendors-us5-details.spec.ts`. — Model: Haiku
- [X] T100 [P] Update `spec.md`, `contracts/ui-routes.md`, `plan.md` and the design guidelines for both trims. — Model: Haiku
- [X] T101 Run eslint, `tsc` and Vitest; rebuild `kilian:local`, restart `kilian-dev` without losing its environment and run all vendor (us1..us5) and 001 E2E specs against it. Depends on T098, T099. — Model: Sonnet

---

## Dependencies & Execution Order

### Phase dependencies

- **Setup (Phase 1)**: none. T002 before any backend work; T001 before T013.
- **Foundational (Phase 2)**: needs T002. Blocks all stories. T019–T021 do not block stories (T019 is needed by the UI tasks T037, T048, T064).
- **US1 (P1)** → **US2 (P2)** → **US3 (P3)** → **US4 (P4)**: each is independently testable after Phase 2, but all four edit `VendorEndpoints.cs`, `VendorHistory.cs`, `useVendors.ts`, `VendorList.tsx` and `VendorsPage.tsx`, so run the stories **sequentially in priority order** unless two people coordinate on those files.
- **Polish (Phase 7)**: after the stories you want to ship.

### Within a story

Tests (must fail) → entities/validation → endpoints → regenerate OpenAPI/types → frontend hook → components → page wiring → E2E green.

### Task-level dependencies (Phase 2)

T009 ← T006 · T010 ← T007 · T012 ← T011 · T013 ← T012 · T014 ← T012 · T015 ← T012, T013 · T017 ← T008 · T021 ← T020.

---

## Parallel Examples

**Phase 2 tests**: T006, T007, T008 together. **Phase 2 infra/text**: T019, T020 together.

**User Story 1 tests**:

```text
T022 VendorInputTests   T023 VendorHistoryTests   T024 VendorAuthorizationTests
T025 CreateVendorTests  T026 PersistenceTests     T027 calculationFactor.test
T028 VendorsPage.add.test   T029 vendors-us1 E2E
```

**User Story 1 implementation**: T030 + T031 together, then T032; T034 + T035 + T036 together, then T037, then T038.

---

## Implementation Strategy

### MVP first (User Story 1 only)

1. Phase 1 → Phase 2 (database, permissions, ETags, client).
2. Phase 3 (US1). **Stop and validate**: add vendors, reload, restart the app container, check duplicates and the 401/403 matrix.
3. Deploy to dev only after T020/T021 are done.

### Incremental delivery

US1 (add/list) → US2 (edit, concurrency, history) → US3 (deactivate, toggle) → US4 (delete) → US5 (details page). Each adds value without breaking the previous ones.

### Model selection summary

- **Haiku (22 of 79 tasks)**: manifest/config edits, small spec-driven unit tests, string tables, doc updates, regeneration of generated files, simple history-entry builders.
- **Sonnet (all others)**: EF Core/migrations, concurrency and security-sensitive endpoints, integration and component tests with races and accessibility, multi-file React work, CI and Bicep.
- **Opus**: never.

## Notes

- Each endpoint task regenerates `openapi.json` and `schema.d.ts`; the contract test (T016) must stay green after each story.
- FR-009/FR-012b (refuse deletion when articles exist) are intentionally deferred to the article feature; US4 acceptance scenarios 5–6 become verifiable then.
- Commit after each task or logical group; use `git status` to confirm no build output is staged.
