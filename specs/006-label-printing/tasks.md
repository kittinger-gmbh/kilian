---

description: "Task list for label printing (Etikettendruck)"
---

# Tasks: Label Printing (Etikettendruck)

**Input**: Design documents from `/specs/006-label-printing/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/openapi.yaml](./contracts/openapi.yaml), [contracts/connector.md](./contracts/connector.md), [contracts/ui-routes.md](./contracts/ui-routes.md), [quickstart.md](./quickstart.md)

**Tests**: INCLUDED. Constitution Principle I (Test-First) and the plan require failing tests before implementation: unit tests (golden PBM images, barcode vectors), integration tests against a real SQL Server (auth matrix, state machine, races), connector tests, frontend component tests with axe, and one E2E journey per story.

**Organization**: Grouped by user story (US1–US3 of the spec). Paths are relative to the repository root.

## Format: `- [ ] [ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: US1–US3 (user story phases only)
- **Model**: the most cost-effective of Haiku and Sonnet for each task (rule in `CLAUDE.md`, "Model choice for tasks"). **Haiku is the default. Opus is never used.**
  - **Haiku**: everything fully specified by the design documents with an existing file to copy the pattern from: unit tests, authorization matrices, entities, options and input records, texts, pure helpers (price format, barcode patterns), dialogs modelled on `ConfirmDialog`, E2E journeys modelled on an existing spec, running the test suites.
  - **Sonnet**: only where Haiku is likely to fail and a retry costs more: the EF model and migration with SQL backfill and its test (T007, T010, T011, T014), `MainEan.Resolve`, the save rule and history coalescing (T012, T017, T019), the glyph generator and renderer (T029, T031), the job state machine and print service (T037), the Web PubSub relay (T038), the LW450 encoder (T045), the connector worker, listener and winspool P/Invoke (T047, T048, T049), Bicep and identity (T052, T053), `useLabelPrint` (T058), the EAN list field radio group (T022), the delivery line buttons with live totals (T068), and the race tests (T040, T041).
  - **Escalation**: if a Haiku task fails twice (tests stay red, or the result contradicts the design documents), rerun it with Sonnet. If a task fails twice on Sonnet, stop work on it, leave it unchecked and ask the maintainer with a short summary (what was tried, which tests fail, the suspected cause); independent tasks may continue. Never switch to Opus. Record every escalation in the PR description.

## Rules for every task

- Follow `CLAUDE.md`: **install nothing on the host**; run .NET, Node, `dotnet ef`, Playwright and Python (glyph generator) in Podman (`--rm`, named volumes). Backend tests need `KILIAN_TEST_SQL` pointing at the `kilian-sql` container (on Apple silicon without Rosetta use `mcr.microsoft.com/azure-sql-edge:latest`). Check `git status` afterwards; never commit `bin/`, `obj/`, `node_modules/` or `dist/`.
- The Windows-only parts of the connector (`WinspoolRawPrinter`, service hosting) cannot be run on Linux; everything else in the connector is built and tested on Linux behind `IRawPrinter` fakes. Real-printer steps are manual (Phase 7) and are listed, not executed by the agent.
- API names, stored data and identifiers are English; all UI text is German and lives in `frontend/src/i18n/de.ts`. Errors are codes, never prose. German wording in [contracts/ui-routes.md](./contracts/ui-routes.md) is binding.
- UI work follows `.specify/memory/design-guidelines.md`; the vendor page is the reference implementation; reuse `frontend/src/components/` (`RowActionButton`, `StatusBar`, `Icons`, `ConfirmDialog`) before writing anything new.
- Backend code follows `backend/src/Kilian.Api/Articles/` and `Stock/` (minimal API handlers, `Preconditions`, `JsonBody`, structured logs without names).
- Tests are written first and MUST fail for the right reason before the implementation task starts.
- Shared files touched by several stories (`backend/src/Kilian.Api/Program.cs`, `backend/src/Kilian.Api/Auth/Permissions.cs`, `backend/src/Kilian.Api/Auth/AuthExtensions.cs`, `backend/src/Kilian.Api/Data/KilianDbContext.cs`, `backend/src/Kilian.Api/Articles/ArticleEndpoints.cs`, `backend/src/Kilian.Api/openapi.json`, `frontend/src/api/schema.d.ts`, `frontend/src/i18n/de.ts`, `frontend/src/components/Icons.tsx`, `frontend/src/sections/stock/MovementLines.tsx`): only one task at a time may edit them, even across stories running in parallel.
- After any change to an API shape: regenerate `backend/src/Kilian.Api/openapi.json` by building the API, then `npm run api:generate` and `npm run api:check` in the Node container. The contract test merges [contracts/openapi.yaml](./contracts/openapi.yaml) with 001–005.
- The count limit is **50 labels per article** (not 500); the 500 limit applies to the number of articles (items) in one request.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Green baseline and the new connector project skeleton.

- [ ] T001 Run the baseline from `CLAUDE.md`: start `kilian-sql` on `kilian-net`, run `dotnet test backend` with `KILIAN_TEST_SQL`, and `npm ci && npm test && npm run lint && npm run build && npm run api:check` in `frontend/` in the Node 24 container; record any pre-existing failure for the PR description instead of fixing it here. Leave the SQL container running. — Model: Haiku
- [ ] T002 Add the packages `Azure.Identity`, `Azure.Messaging.WebPubSub` (KILIAN) and `Microsoft.Extensions.Hosting.WindowsServices` (connector only) to `backend/Directory.Packages.props`, reference the first two from `backend/src/Kilian.Api/Kilian.Api.csproj`, restore with lock files (`packages.lock.json`) inside the SDK container (`kilian-nuget` volume). Pin the newest stable versions at least two weeks old. — Model: Haiku
- [ ] T003 Create the projects `backend/src/Kilian.LabelConnector/Kilian.LabelConnector.csproj` (.NET 10 worker, `win-x64` publish profile self-contained, nullable, warnings as errors, `Microsoft.Extensions.Hosting.WindowsServices`) with a minimal `Program.cs`, and `backend/tests/Kilian.LabelConnector.Tests/Kilian.LabelConnector.Tests.csproj` (xUnit, same style as `backend/tests/Kilian.Api.UnitTests/Kilian.Api.UnitTests.csproj`); add both to `backend/Kilian.slnx`. `dotnet build backend` and `dotnet test backend` must pass on Linux. The `windows`-only code goes behind `[SupportedOSPlatform("windows")]` so the Linux build compiles. — Model: Haiku

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Permission, schema (main EAN columns, sequence, job table) in one migration with backfill, the main-EAN rule on every article save, and API shape plumbing. Every story needs these.

**⚠️ CRITICAL**: No user story work can begin until T004–T020 are complete.

### Tests first

- [ ] T004 [P] Extend `backend/tests/Kilian.Api.UnitTests/Auth/PermissionTests.cs` with failing tests: `labels.print` is granted to **User and Admin**, denied by default for no role, and contained in `Permissions.All`. Extend the `GET /api/me` case in `backend/tests/Kilian.Api.IntegrationTests/Auth/RoleAuthorizationTests.cs` accordingly. — Model: Haiku
- [ ] T005 [P] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Articles/MainEanTests.cs` for `MainEan.Resolve(current, kept, added, requested)` per [data-model.md](./data-model.md#main-ean-rule-mainean-resolve-research-r3): (1) requested `mainEan` in the new list wins; (2) else the kept current main; (3) else the kept EAN with the lowest `AddedOrder`; (4) else the first new EAN in request order, the generated custom EAN after all listed ones; (5) empty list → none; requested not in the list → `notInList`; one EAN is always main; adding a further EAN keeps the main; removing the main picks the earliest remaining. — Model: Haiku
- [ ] T006 [P] Extend `backend/tests/Kilian.Api.IntegrationTests/Data/SchemaConstraintsTests.cs` with failing raw-SQL tests: `ArticleEans.IsMain` is `bit NOT NULL` default 0; a second `IsMain = 1` for the same article fails with 2601 (filtered unique index `UX_ArticleEans_OneMain`); `AddedOrder` is `bigint NOT NULL`, strictly increasing from the sequence `ArticleEanOrder` (`NO CACHE`, no cycle), index `IX_ArticleEans_ArticleId_AddedOrder` exists; `LabelPrintJobs` has the columns of the data model with CHECKs `ArticleCount BETWEEN 1 AND 500`, `LabelCount BETWEEN 1 AND 25000`, `Status BETWEEN 0 AND 4`, index `IX_LabelPrintJobs_CreatedAt`. — Model: Haiku
- [ ] T007 [P] Write failing integration test `backend/tests/Kilian.Api.IntegrationTests/Articles/MainEanMigrationTests.cs` for the backfill (FR-005, SC-005): seed legacy `ArticleEans` rows and `HistoryEntries` (`EntityType = 4`, `Changes` with `field = 'ean'`, `new.ean`) in a database migrated to the previous migration, migrate to `AddLabelPrinting`, and assert every article with EANs has exactly one main EAN, it is the earliest added by history (`OccurredAt`, entry `Id`, array index), EANs without a history row rank after all others by `Ean`, articles without EANs have none, and a newly inserted EAN gets an `AddedOrder` above all backfilled ones. — Model: Sonnet

### Implementation

- [ ] T008 Extend `backend/src/Kilian.Api/Auth/Permissions.cs` with `LabelsPrint = "labels.print"`, add it to `All` and `UserGrants`, register the policy like the existing ones, until T004 passes. — Model: Haiku
- [ ] T009 [P] Add `IsMain` (bool) and `AddedOrder` (long) to `backend/src/Kilian.Api/Articles/ArticleEan.cs`. Create `backend/src/Kilian.Api/Labels/LabelPrintJob.cs` (columns of [data-model.md](./data-model.md#labelprintjob-labelprintjobs-operational-not-business-data); `Id` from the client `jobId`; `LabelPrintStatus : byte { Pending = 0, Fetched = 1, Sent = 2, Failed = 3, Expired = 4 }`; `Reason` `varchar(32)` nullable; `ActorId` `nvarchar(64)`; `Items` JSON `nvarchar(max)`; `ItemsHash` `binary(32)`). — Model: Haiku
- [ ] T010 Configure `backend/src/Kilian.Api/Data/KilianDbContext.cs` per [data-model.md](./data-model.md): `ArticleEans.IsMain` default `false` with filtered unique index `UX_ArticleEans_OneMain (ArticleId) WHERE IsMain = 1`; `AddedOrder` default `NEXT VALUE FOR ArticleEanOrder` with the sequence (`bigint`, start 1, increment 1, `NO CACHE`, no cycle) and index `(ArticleId, AddedOrder)`; `LabelPrintJobs` with the three CHECKs and the `CreatedAt` index. Depends on T009. — Model: Sonnet
- [ ] T011 Generate the migration `AddLabelPrinting` into `backend/src/Kilian.Api/Data/Migrations/` with `dotnet tool restore && dotnet ef migrations add AddLabelPrinting --project backend/src/Kilian.Api` in the SDK container. Edit it so the columns are added nullable, the SQL backfill of [data-model.md](./data-model.md#migration-backfill-fr-005) runs (rank by history via `OPENJSON`, number with `NEXT VALUE FOR ArticleEanOrder`, mark the lowest per article as main), then both columns become `NOT NULL` and the indexes are created. The migration only adds. T006 and T007 must pass; `dotnet ef migrations has-pending-model-changes` is clean. Depends on T010. — Model: Sonnet
- [ ] T012 [P] Create `backend/src/Kilian.Api/Articles/MainEan.cs` with `Resolve` until T005 passes (pure function, no database access). — Model: Sonnet
- [ ] T013 [P] Create `backend/src/Kilian.Api/Labels/LabelPrintingOptions.cs` (`Relay` = `WebPubSub` | `Test` | `None`, `WebPubSubEndpoint`, `Hub` = `labels`, `FetchTimeout` 5 s, `ResultTimeout` 20 s; `Test` is refused at startup unless the E2E test-auth switch is on, `Hosting/TestAuth/TestAuthGuard.cs` style; empty endpoint means `None`) and register it in `backend/src/Kilian.Api/Program.cs`. — Model: Haiku
- [ ] T014 Add the app role `LabelConnector` handling to `backend/src/Kilian.Api/Auth/AuthExtensions.cs`: app-only tokens with `roles` containing `LabelConnector` are accepted and a policy `LabelConnector` is registered; user tokens must not satisfy it and connector tokens must not satisfy any user permission policy (both tested later in T035). — Model: Sonnet
- [ ] T015 Add the English API shapes to the article and stock responses: `ArticleEanResponse.isMain` in `backend/src/Kilian.Api/Articles/ArticleDetails.cs`; `ArticleInput.mainEan` (optional, nullable, normalised like `eans` entries, codes `invalidFormat`, `invalidLength`, `invalidCheckDigit`, `notInList`) in `backend/src/Kilian.Api/Articles/ArticleInput.cs`; `mainEan` (string or null) on `LineArticle` in `backend/src/Kilian.Api/Stock/MovementResponse.cs` and on the lookup match in `backend/src/Kilian.Api/Stock/ArticleLookup.cs` (always the article's current main EAN, even when another EAN matched); history field `mainEan` in `HistoryChange`. — Model: Haiku

### Tests for the save rule

- [ ] T016 [P] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Articles/MainEanEndpointTests.cs` (pattern: the existing tests in `backend/tests/Kilian.Api.IntegrationTests/Articles/`): creating with one EAN makes it main; creating with two EANs makes the first in request order main; adding a further EAN keeps the main; `mainEan` switch is saved, exactly one `isMain`, and the history entry has one line `{ field: "mainEan", old, new }` after the `ean` changes in the same entry; removing the main picks the earliest added of the remaining; removing the last EAN leaves none and writes `mainEan` old → `null`; first EAN on an article without EANs becomes main; `mainEan` not in the list → 400 `mainEan: notInList` and nothing changes; `Created` with EANs records `{ field: "mainEan", old: null, new: ean }`; delete of an article writes no `mainEan` line; `ArticleDetails.eans` is ordered main first, then by `AddedOrder`; a stale `If-Match` is still 412. — Model: Haiku
- [ ] T017 Apply `MainEan.Resolve` in `ReplaceEansAsync` in `backend/src/Kilian.Api/Articles/ArticleEndpoints.cs` (new EANs get `AddedOrder` from the default in list order, the generated custom EAN last; inside the save transaction; the 400 `notInList` before any change) and order the details response main first. Depends on T011, T012, T015. — Model: Sonnet
- [ ] T018 [P] Extend `backend/tests/Kilian.Api.UnitTests/Articles/` history tests (`ArticleHistoryTests`) with failing cases for `mainEan` diffs: unchanged → no line; switch, implicit set on first EAN, implicit move on removal of the main, and set to `null` all give one line. — Model: Haiku
- [ ] T019 Extend `backend/src/Kilian.Api/Articles/ArticleHistory.cs` with the `mainEan` change (placed after the `ean` changes in the same entry; value is the normalised EAN string or `null`) until T016 history cases and T018 pass. — Model: Sonnet

### Frontend plumbing

- [ ] T020 Build the API (regenerate `backend/src/Kilian.Api/openapi.json`), then `npm run api:generate` and `npm run api:check` in the Node container so `frontend/src/api/schema.d.ts` has `isMain`, `mainEan`, and the `labels.print` permission; check the contract test merging [contracts/openapi.yaml](./contracts/openapi.yaml) (it will list the label endpoints as missing until Phase 4; keep that test pending with a note, do not delete it). Run again after each later API change. — Model: Haiku

**Checkpoint**: Every article with EANs has exactly one main EAN, saved and recorded in history. No label exists yet.

---

## Phase 3: User Story 2 — Choose the main EAN of an article (Priority: P1)

**Goal**: The User sees and chooses the main EAN in the article form; the details page and history show it.

**Independent Test**: Create an article with EAN "4006381333931" → marked "Haupt-EAN"; add a custom EAN, first stays main; mark the custom EAN, save, details page and history show the change; remove it, the first EAN is main again.

(Phase order note: US2 is built before US1 because US1 needs a defined main EAN; both are P1.)

### Tests first

- [ ] T021 [P] [US2] Write failing Vitest tests `frontend/tests/unit/articles/EanListField.main.test.tsx` per [contracts/ui-routes.md](./contracts/ui-routes.md#ean-list-field-form-page-design-guidelines-3f): one EAN shows the badge "Haupt-EAN" and no radio; two or more show a radio group (visually hidden legend "Haupt-EAN (für Etiketten)", each radio named "{ean} als Haupt-EAN", the checked row also shows the badge); the first added EAN becomes main; adding keeps the main; removing the main checks the first remaining EAN and shows `role="status"` "Neue Haupt-EAN: {ean}."; the generated placeholder is listed last without radio and shows "wird Haupt-EAN" on an empty list; main EAN first, added order after; arrow keys move within the group; zero axe violations. — Model: Haiku

### Implementation

- [ ] T022 [US2] Extend `frontend/src/sections/articles/EanListField.tsx` (+ `EanListField.module.css`) with the main EAN radio group, badge, order, auto-move on removal and the status text, and send `mainEan` (checked EAN, or `null` for an empty list) from the form in `frontend/src/sections/articles/ArticleFormPage.tsx`; map `mainEan: notInList` to "Bitte wählen Sie eine Haupt-EAN." at the list. Texts go to `frontend/src/i18n/de.ts` (`articles.ean.main.*`). Depends on T020, T021. — Model: Sonnet
- [ ] T023 [P] [US2] Write failing Vitest tests `frontend/tests/unit/articles/ArticleDetailsPage.mainEan.test.tsx`: the "EANs" group lists the main EAN first with the text badge "Haupt-EAN", then the others with "Eigene EAN" as before; "Keine." without EANs; the history shows "Haupt-EAN: 4 006381 333931 → 2 100000 000014" and `null` as "—"; axe clean. — Model: Haiku
- [ ] T024 [US2] Update `frontend/src/sections/articles/ArticleDetailsPage.tsx` and `frontend/src/sections/articles/articleHistory.ts` (label "Haupt-EAN") until T023 passes. Depends on T020. — Model: Haiku
- [ ] T025 [US2] Write the E2E journey `frontend/tests/e2e/labels-us2-main-ean.spec.ts` (pattern: `frontend/tests/e2e/articles-us2-eans.spec.ts`): create the article, check the badge; add a custom EAN, first stays main; switch the main, save, check details order and history line; remove the custom EAN, first is main again. At 360 and 1280 px, keyboard only, axe. (The printed-label assertion is added in T067 once printing exists.) — Model: Haiku

**Checkpoint**: Story 2 works independently without a printer.

---

## Phase 4: User Story 1 — Print labels from the article details page (Priority: P1) 🎯 MVP

**Goal**: One confirmed action on the article details page prints labels on the shop's LW450, without the browser dialog.

**Independent Test**: "Stumpenkerze rot" (EAN 4006381333931, VK brutto 9,90): "Etiketten drucken", 3, confirm → 3 labels, each scanning as 4006381333931 with "€ 9,90"; German confirmation. In CI the fake connector holds the decoded labels.

### Tests first — label rendering (backend, Linux)

- [ ] T026 [P] [US1] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Labels/LabelPriceTests.cs`: `LabelPrice.Format` → "€ 9,90", "€ 1.234,50", "€ 99.999,99", "€ 0,50" (de-DE, thousands separator, two decimals, invariant of server culture). — Model: Haiku
- [ ] T027 [P] [US1] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Labels/EanBarcodeTests.cs`: module patterns for EAN-13 (e.g. 4006381333931 with guard bars; 13 digits including UPC-A with leading 0 and custom 21… EANs) and EAN-8 (96385074) against GS1 reference vectors (95 and 67 modules plus quiet zones); wrong length or bad check digit is refused. — Model: Haiku
- [ ] T028 [P] [US1] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Labels/LabelRendererTests.cs` plus a test helper `backend/tests/Kilian.Api.UnitTests/Labels/EanImageDecoder.cs` (reads bars back from a PBM to digits): golden 300 × 300 px PBM files committed under `backend/tests/Kilian.Api.UnitTests/Labels/Golden/` for "4006381333931 / 9,90", "96385074 / 1.234,50" and "2100000000014 / 99.999,99"; nothing drawn within the 1 mm (12 px) safe area edge; whole-pixel modules (EAN-13 at 2 px = 226 px, EAN-8 at 3 px = 243 px); the decoder reads every golden image back to its EAN; the widest price still fits the safe area. Write the PBM header and size checks first; the golden files are produced by T031 and then committed after a visual review. — Model: Haiku
- [ ] T029 [US1] Create `tools/labels/make_glyphs.py` (Pillow, DejaVu Sans and DejaVu Sans Bold; glyphs `0–9`, `€`, `,`, `.` and space in two sizes: digits ≈ 2,2 mm and price ≈ 4 mm) that writes `backend/src/Kilian.Api/Labels/LabelGlyphs.cs` with the bitmap tables and the Bitstream Vera licence notice. Run it once in `docker.io/library/python:3` (`pip install pillow` inside the container only, never on the host) and commit the generated file. — Model: Sonnet
- [ ] T030 [P] [US1] Create `backend/src/Kilian.Api/Labels/LabelPrice.cs` and `backend/src/Kilian.Api/Labels/EanBarcode.cs` until T026 and T027 pass (barcode: symbology by length, left/right/guard patterns, bar height ≈ 10 mm, guards 5 modules longer; grouped digit text "4 006381 333931" and "9638 5074"). — Model: Haiku
- [ ] T031 [US1] Create `backend/src/Kilian.Api/Labels/LabelFormat.cs` (S0929120: 25,4 × 25,4 mm, 300 dpi, 300 × 300 px, 1 mm safe area), `LabelImage.cs` (1-bit image, binary PBM `P4` writer) and `LabelRenderer.cs` (layout per research R4: barcode, digits, centred bold price) until T028 passes; review the three golden images visually before committing them. Depends on T029, T030. — Model: Sonnet
- [ ] T032 [P] [US1] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Labels/LabelJobDocumentTests.cs` and `LabelPrintInputTests.cs`: job document has the `format` block, one entry per item in request order with `copies` and base64 PBM, is gzip; input validation codes per [data-model.md](./data-model.md#validation-codes) (`jobId` required/invalidFormat; `items` required/tooMany > 500; `articleId` required/invalidFormat/duplicateInList; `count` required/notWholeNumber/outOfRange for < 1 or > 50). — Model: Haiku
- [ ] T033 [US1] Create `backend/src/Kilian.Api/Labels/LabelJobDocument.cs` (gzip by the endpoint with `GZipStream`, no global response compression) and `LabelPrintInput.cs` (parse and validate from `JsonElement` like `Stock/Quantity.cs`) until T032 passes. Depends on T031. — Model: Haiku

### Tests first — endpoints and state machine (backend, SQL Server)

- [ ] T034 [P] [US1] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Labels/LabelPrintEndpointTests.cs` for `POST /api/label-prints` ([contracts/openapi.yaml](./contracts/openapi.yaml)): valid request snapshots main EAN and price at insert (FR-010) and returns `LabelPrintResult` with article and label counts; `noEan` 409 with `articleId`; `articleNotFound` 404; `jobIdReused` 409 for the same `jobId` with another items hash; same `jobId` and items returns the first outcome; 400 codes of T032; no relay configured → `failed` / `printerOffline`; deactivated article can be printed; printing writes no history entry and no stock change (FR-017); body ≤ 64 KB; a structured log line `LabelPrint {JobId} {Outcome} {Reason} {ArticleCount} {LabelCount} {DurationMs}` with `ArticleIds` and no names. — Model: Haiku
- [ ] T035 [P] [US1] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Labels/LabelAuthMatrixTests.cs`: no token → 401, no role → 403, User and Admin may `POST /api/label-prints`; a user token on the three connector endpoints → 403; a connector token (test token with role `LabelConnector`) on user endpoints → 403 and on `GET /api/articles` → 403. Add the connector test token to the test-auth support in `backend/tests/Kilian.Api.IntegrationTests/Support/`. — Model: Haiku
- [ ] T036 [P] [US1] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Labels/LabelJobStateTests.cs` with `FakeTimeProvider` and a test relay that plays the connector: `Pending → Fetched` on `GET /api/label-connector/jobs/{id}` (gzip document), second fetch 410; `Fetched → Sent` via result `sent` → outcome `sent`; result `failed` with reason from `Fetched` or from `Pending` (printer status, nothing fetched) → `failed` with that reason; result in any other state 409; not fetched after 5 s → `Expired`, `failed` / `notReached`, and a late fetch 410; fetched without result after 20 s → `unknown` and a late result is still accepted and logged; expiry racing a concurrent fetch (the fetch wins → wait for the result); result enum validation (`required`, `invalidValue`); purge deletes rows older than 24 h before each insert; `GET negotiate` returns `{ url }` for connector tokens only. — Model: Haiku
- [ ] T037 [US1] Implement the job lifecycle: `backend/src/Kilian.Api/Labels/ILabelRelay.cs` (`IsConnectorOnlineAsync`, `RingAsync(jobId)`, `ConnectUrlAsync`), `TestLabelRelay.cs`, `LabelPrintService.cs` (validate → read articles → snapshot EAN and price → purge → insert → ring → poll every 250 ms by primary key → outcome; every transition one conditional `ExecuteUpdateAsync … WHERE Status = @from`; log line of T034), `LabelPrintingEndpoints.cs` (`POST /api/label-prints`, permission `labels.print`) and `LabelConnectorEndpoints.cs` (`negotiate`, `jobs/{id}`, `jobs/{id}/result`, policy `LabelConnector`); wire `AddLabelPrinting()`, `MapLabelPrinting()`, `MapLabelConnector()` in `backend/src/Kilian.Api/Program.cs`. T034–T036 must pass. Depends on T011, T013, T014, T033. — Model: Sonnet
- [ ] T038 [US1] Implement `backend/src/Kilian.Api/Labels/WebPubSubLabelRelay.cs` (`Azure.Messaging.WebPubSub` with `DefaultAzureCredential` and the managed identity, hub from options, `SendToUser` of `{"jobId":"…"}` as the doorbell, no data; negotiate token for the connector user id; with an empty endpoint `Relay = None`). It is exercised only by deployment checks (T053); unit-test the doorbell JSON and the `None` behaviour with a fake. Depends on T037. — Model: Sonnet
- [ ] T039 [US1] Rebuild the API, regenerate `openapi.json` and `frontend/src/api/schema.d.ts` (`npm run api:generate`, `npm run api:check`); the contract test against [contracts/openapi.yaml](./contracts/openapi.yaml) must now pass, including the "later feature wins" merge for `ArticleEan`, `ArticleInput`, `ArticleRefusal`, `LineArticle`, `LookupArticle`, `HistoryChange` and `Permission`. Depends on T037. — Model: Haiku
- [ ] T040 [P] [US1] Write the race tests `backend/tests/Kilian.Api.IntegrationTests/Labels/LabelRaceTests.cs`: two parallel POSTs with different `jobId`s are both completed and not mixed (SC-006); two parallel POSTs with the same `jobId` yield one job; a duplicated doorbell (two parallel fetches) → one 200 and one 410; expiry racing a late fetch never prints after `failed`; exactly the requested labels per job. — Model: Sonnet
- [ ] T041 [US1] Fix any defects the race tests (T040) reveal in `LabelPrintService.cs` and the connector endpoints; if none, record "no defects" in the PR description. Depends on T040. — Model: Sonnet

### Tests first — test connector and E2E support

- [ ] T042 [P] [US1] Create the E2E fake connector under `backend/src/Kilian.Api/Hosting/TestAuth/` (compiled in, only reachable with the test-auth switch and `LabelPrinting__Relay=Test`): `FakeLabelConnector` fetches each job document, decodes every image with `EanImageDecoder` (move the decoder from the test project into `backend/src/Kilian.Api/Hosting/TestAuth/EanImageDecoder.cs`, and reference the same source from the unit tests), records copies, decoded EANs and the snapshot (EAN, price, count); `GET /api/test/label-jobs` exposes them; `POST /api/test/label-printer {state}` with `offline`, `paused`, `noResult` (gives `unknown`) or `ok`. Add an integration test that guards both endpoints with the test-auth switch (404 otherwise). — Model: Haiku
- [ ] T043 [P] [US1] Extend the CI guard that keeps test switches out of infrastructure to also reject `LabelPrinting__Relay` (look for the existing guard in `.github/workflows/ci.yml` and `backend/src/Kilian.Api/Hosting/TestAuth/TestAuthGuard.cs`); add a test for the startup refusal of `Relay = Test` without the switch. — Model: Haiku

### Tests first — connector (Linux, fakes)

- [ ] T044 [P] [US1] Write failing tests in `backend/tests/Kilian.LabelConnector.Tests/` per [contracts/connector.md](./contracts/connector.md): `PbmTests` (reads valid P4 300 × 300; rejects wrong size and bad header); `Lw450EncoderTests` (byte-exact output against committed streams under `Golden/` for the three golden PBM files: header, `copies` × label, `TopOffsetLines` blank lines, raster lines plain or compressed where shorter, form feed per label; no scaling; format mismatch dpi ≠ 300 or label wider than the head is refused); `JobWorkerTests` (de-duplication of the last 100 `jobId`s; strictly one job at a time in arrival order; printer status flag → reason table with no fetch on a bad status and result `failed` for the Pending job; fetch 410 → log and no result; fetch error → no result; format mismatch → `failed` / `printerError`; error before the first byte → `failed` / `printerError`; error after the first byte → no result; result retried once after 2 s on a network error; 409 not retried); `DoorbellListenerTests` (fake socket: valid `{"jobId"}` frame rings the worker, other frames ignored with a warning, close or error → back-off 1, 2, 4 … 60 s and a new negotiate); a `LabelCalibration` test helper that writes `artifacts/labels/calibration.json` (frame at the image edges, 1 mm safe area, 10-px ruler, then the three golden labels). The golden stream files are produced by T045 and committed after review against DYMO's *LabelWriter 450 Series Technical Reference*. — Model: Haiku
- [ ] T045 [US1] Implement `backend/src/Kilian.LabelConnector/Pbm.cs` and `Lw450Encoder.cs` (reset, bytes per line, `DotTab`, label length from `LabelLines`, 300 × 300 dpi mode, per entry `copies` times: `TopOffsetLines` blank lines, image rows as raster lines, form feed; streamed in 16 KB chunks, never scaled) and `PrinterProfile.cs` (`Model` selects the encoder, only `LW450`) until the encoder and PBM tests pass. Depends on T044. — Model: Sonnet
- [ ] T046 [P] [US1] Implement `backend/src/Kilian.LabelConnector/ConnectorOptions.cs`, `appsettings.json` (placeholders as in [contracts/connector.md](./contracts/connector.md#configuration-appsettingsjson-next-to-kilianlabelconnectorexe); invalid or missing value stops the service at start with an Event Log error naming the key) and `KilianClient.cs` (`ClientCertificateCredential` for scope `api://<kilian client id>/.default`, token cached until shortly before expiry, negotiate, fetch the gzip job document, post the result). Test against a fake HTTP handler. — Model: Haiku
- [ ] T047 [US1] Implement `backend/src/Kilian.LabelConnector/JobWorker.cs` and `IRawPrinter.cs` (`GetStatus`, `Write`) until the worker tests pass (single consumer channel, last-100 de-duplication, status → reason table, error-before/after-first-byte rules, one retry after 2 s). Depends on T044, T045, T046. — Model: Sonnet
- [ ] T048 [US1] Implement `backend/src/Kilian.LabelConnector/DoorbellListener.cs` (`ClientWebSocket`, no subprotocol, keep-alive 30 s, text frame `{"jobId"}`, reconnect with back-off 1, 2, 4 … 60 s starting again at negotiate) and wire the host in `Program.cs` (`UseWindowsService`, Event Log source `KILIAN Label Connector`, events per the table in the contract, certificate expiry warning within 30 days). Depends on T047. — Model: Sonnet
- [ ] T049 [US1] Implement `backend/src/Kilian.LabelConnector/WinspoolRawPrinter.cs` (P/Invoke `winspool.drv`: `GetPrinter` level 2 for status flags, `StartDocPrinter` with document name `KILIAN Etiketten {jobId}` and datatype `RAW`, `WritePrinter` in 16 KB chunks, `EndDocPrinter`; `[SupportedOSPlatform("windows")]`), and the console mode `--file <document.json>` that encodes a job document with the printer profile and writes it to the queue without contacting KILIAN. It compiles on Linux but cannot be run there; note this in the PR description. Depends on T047. — Model: Sonnet
- [ ] T050 [P] [US1] Write `backend/src/Kilian.LabelConnector/install.ps1` and `uninstall.ps1` per [contracts/connector.md](./contracts/connector.md#install-installps1-run-as-administrator-on-the-print-server) (non-exportable certificate in `LocalMachine\My`, key read access for `NT SERVICE\KilianLabelConnector`, `.cer` export and thumbprint output, copy to `C:\Program Files\KILIAN Label Connector\`, service with automatic start and restart after 1 minute, `appsettings.json` from parameters, `-RenewCertificate`, `-RemoveCertificate`). Not executable here; review by reading only. — Model: Haiku

### Infrastructure

- [ ] T051 [P] [US1] Add the CI steps in `.github/workflows/ci.yml`: connector build and tests are already in `dotnet test backend`; add a `dotnet publish backend/src/Kilian.LabelConnector -r win-x64 --self-contained` step packaged with the two scripts and `appsettings.json` as the workflow artifact `kilian-label-connector-win-x64.zip`. — Model: Haiku
- [ ] T052 [US1] Create `infra/modules/webpubsub.bicep` (SKU `Free_F1` as explicit parameter, `disableLocalAuth: true`, hub `labels`, role assignment "Web PubSub Service Owner" for the app identity), extend `infra/main.bicep` (`deployLabelRelay` param, module call) and `infra/modules/containerapp.bicep` (`LabelPrinting__WebPubSubEndpoint`, `LabelPrinting__Hub`), and add `deployLabelRelay` to `infra/env/*.bicepparam`. `az bicep build` in a container must pass; the Bicep `what-if` is run by the pipeline. Check the Free tier per region and subscription (research R2) and record the result in the PR description. — Model: Sonnet
- [ ] T053 [US1] Extend `infra/identity.bicep` and `infra/identity-fallback.sh` with the app role `LabelConnector` on the KILIAN app registration, the connector app registration with the `labelConnectorCertificate` credential (Base64 DER public part) and its role assignment, and the output `labelConnectorClientId`. `az bicep build` must pass. Depends on T052. — Model: Sonnet

### Frontend

- [ ] T054 [P] [US1] Write failing Vitest tests `frontend/tests/unit/labels/formatLabelPrice.test.ts` with the same vectors as the backend ("€ 9,90", "€ 1.234,50", "€ 99.999,99") and `frontend/tests/unit/labels/labelTexts.test.ts` (all reason texts of [contracts/ui-routes.md](./contracts/ui-routes.md#quantity-dialog-labelprintdialog), the unknown text, the network error text, singular "1 Etikett für …"). — Model: Haiku
- [ ] T055 [P] [US1] Write failing Vitest tests `frontend/tests/unit/labels/useLabelPrint.test.tsx`: `print(items)` creates one `jobId` per call, ignores a second call while one runs (FR-015), maps `sent` / `failed` / `unknown` / 409 `noEan` / network and 5xx to results, and keeps the entered data on failure. — Model: Haiku
- [ ] T056 [P] [US1] Write failing Vitest tests `frontend/tests/unit/labels/LabelPrintDialog.test.tsx` per [contracts/ui-routes.md](./contracts/ui-routes.md#quantity-dialog-labelprintdialog): loads the article on open ("Wird geladen …", "Drucken" disabled), shows name, "Haupt-EAN: 4 006381 333931" and "Preis auf dem Etikett: € 9,90"; no EAN → "Für Etiketten wird eine EAN benötigt." and disabled; field "Anzahl Etiketten" focused and selected, prefill 1 or the prop value; the rounded-up hint "Die Liefermenge {total} wurde auf {count} aufgerundet."; invalid input (empty, 0, negative, 2,5, 51) → "Bitte geben Sie eine ganze Zahl von 1 bis 50 ein." and the dialog stays open; total above 50 → "Pro Druck sind höchstens 50 Etiketten möglich. Bitte drucken Sie in mehreren Teilen."; Enter confirms, Escape cancels, focus returns to the opener; busy state "Wird gedruckt …" ignores repeat Enter or click; outcomes (closes with status bar success; stays open with `role="alert"` otherwise); axe clean. — Model: Haiku
- [ ] T057 [P] [US1] Write failing Vitest tests `frontend/tests/unit/articles/ArticleActionButtons.print.test.tsx`: "Etiketten drucken für „{name}“" `RowActionButton` (printer icon, tone info) before the edit action; opens the dialog with prefill 1; without EAN it is disabled with `disabledReason` and the muted hint "Für Etiketten wird eine EAN benötigt." under the action row; hidden without `labels.print`; axe clean. — Model: Haiku
- [ ] T058 [US1] Implement `frontend/src/sections/labels/formatLabelPrice.ts`, `labelTexts.ts`, `types.ts` and `useLabelPrint.ts` (generated client `createLabelPrint`, `crypto.randomUUID()` per confirm, in-flight guard) until T054 and T055 pass; texts go to `frontend/src/i18n/de.ts` (`labels.*`). Depends on T039. — Model: Sonnet
- [ ] T059 [P] [US1] Add the icons `printer` (printer body with a sheet) and `printerStack` (three stacked labels with a down arrow, clearly a different shape) to `frontend/src/components/Icons.tsx` following the stroke rules of the design guidelines section 6; extend the icon test if one exists. — Model: Haiku
- [ ] T060 [US1] Implement `frontend/src/sections/labels/LabelPrintDialog.tsx` (+ `LabelPrintDialog.module.css`; native `<dialog>`, pattern `frontend/src/components/ConfirmDialog.tsx`; props: article id, prefill, optional hint and limit message) until T056 passes. Depends on T058, T059. — Model: Haiku
- [ ] T061 [US1] Add "Etiketten drucken" and the no-EAN hint to `frontend/src/sections/articles/ArticleActionButtons.tsx` (used by `ArticleDetailsPage.tsx`) until T057 passes. Depends on T060. — Model: Haiku
- [ ] T062 [US1] Write the E2E journey `frontend/tests/e2e/labels-us1-details.spec.ts` (pattern: `frontend/tests/e2e/stock-us2-delivery.spec.ts`; run with `LabelPrinting__Relay=Test`): print 3 labels for "Stumpenkerze rot" and `GET /api/test/label-jobs` holds 3 labels with EAN "4006381333931" and price "€ 9,90", status bar "3 Etiketten für „Stumpenkerze rot“ gedruckt."; invalid counts refused; `POST /api/test/label-printer {state:"offline"}` keeps the dialog open with the printer-not-reachable text; an article without EAN shows the hint. At 360 and 1280 px, keyboard only, axe. — Model: Haiku

**Checkpoint**: Story 1 works end to end against the fake connector. Real-printer verification follows in Phase 7.

---

## Phase 5: User Story 3 — Print labels for a delivery line (Priority: P2)

**Goal**: In a delivery draft, two icon buttons per line print labels (dialog, or the whole line total at once); a finalized delivery offers "Alle Etiketten drucken".

**Independent Test**: Delivery for "Dekowelt" with "Laden" 6 and "Lager Keller" 18: "Etiketten für Liefermenge drucken" prints 24 at once; "Etiketten drucken…" with 2 prints 2; an article without EAN has disabled buttons and a hint; a finalized delivery prints all lines in one job.

### Tests first

- [ ] T063 [P] [US3] Write failing Vitest tests `frontend/tests/unit/stock/MovementLines.print.test.tsx` per [contracts/ui-routes.md](./contracts/ui-routes.md#delivery-editor-movementlines-deliveries-in-status-draft): two icon-only 44 × 44 px buttons per delivery line between "Summe" and remove, icons `printer` and `printerStack`, tooltips and accessible names "Etiketten drucken für „{name}“" and "{count} Etiketten für Liefermenge drucken für „{name}“" (count = total rounded up); total = sum of counts as currently entered including unsaved input, invalid counts as 0; whole total 1–50 prints at once without a dialog; 2,5 opens the dialog prefilled with 3 and the rounded-up hint; 60 opens it with the limit message; total empty or 0 disables the second button but not the first; during a direct print both buttons of the line are disabled and the second reads "Etiketten werden gedruckt …"; outcomes go to the status bar (errors prefixed „{name}“: ); counts and autosave untouched on failure; no main EAN → both disabled with "Keine EAN – keine Etiketten möglich." linked by `aria-describedby`; no print buttons for transfers and corrections; phone: buttons in the card action row; axe clean. — Model: Haiku
- [ ] T064 [P] [US3] Write failing Vitest tests `frontend/tests/unit/labels/BulkLabelPrintDialog.test.tsx` per [contracts/ui-routes.md](./contracts/ui-routes.md#finalized-delivery-movementdetailspage): table "Artikel", "Liefermenge", "Etiketten" in line order; field labelled "Etiketten für „{name}“" prefilled with the rounded-up total, "gerundet" marker linked by `aria-describedby`; lines without EAN show "Keine EAN – wird übersprungen" without a field; live total "Insgesamt {labels} Etiketten für {articles} Artikel." (`role="status"`); each field 0–50 whole, error "Bitte geben Sie eine ganze Zahl von 0 bis 50 ein." with focus on the first invalid field; all 0 → "Bitte geben Sie mindestens ein Etikett an."; request omits lines with 0 and keeps line order; success text "{labels} Etiketten für {articles} Artikel gedruckt."; failure keeps all counts; card rows below 768 px with `data-label`; axe clean. — Model: Haiku
- [ ] T065 [P] [US3] Write failing Vitest tests `frontend/tests/unit/stock/MovementDetailsPage.print.test.tsx`: "Alle Etiketten drucken" (outline rust, printer icon and text) in the header actions for finalized deliveries including reverted ones; never for transfers, corrections or discarded drafts; disabled with the hint "Keine Artikel mit EAN." when no line has a main EAN; opens the bulk dialog. — Model: Haiku

### Implementation

- [ ] T066 [US3] Implement `frontend/src/sections/labels/BulkLabelPrintDialog.tsx` (+ `BulkLabelPrintDialog.module.css`; wide variant like `frontend/src/sections/stock/LookupPreviewDialog.tsx`) until T064 passes. Depends on T058, T059. — Model: Haiku
- [ ] T067 [US3] Add `frontend/src/sections/stock/MovementDetailsPage.tsx` action "Alle Etiketten drucken" (finalized deliveries only) until T065 passes, and add the printed-label assertion (custom EAN on the label, via `GET /api/test/label-jobs`) to `frontend/tests/e2e/labels-us2-main-ean.spec.ts`. Depends on T066. — Model: Haiku
- [ ] T068 [US3] Add the two print `RowActionButton`s with live line totals to `frontend/src/sections/stock/MovementLines.tsx` (+ `MovementLines.module.css`), using `useLabelPrint` and `LabelPrintDialog` with prefill, rounded-up hint and limit-message props; the editor state supplies `mainEan` per line from the extended `LineArticle`/lookup shapes (T015) and the unsaved totals; until T063 passes. Depends on T060, T063. — Model: Sonnet
- [ ] T069 [US3] Write the E2E journey `frontend/tests/e2e/labels-us3-delivery.spec.ts` (pattern: `frontend/tests/e2e/stock-us2-delivery.spec.ts`): 6 + 18 gives 24 labels at once and the button name says "24 Etiketten …"; 2,5 opens the dialog prefilled with 3; 60 opens it with the limit message; an article without EAN has disabled buttons and the hint; a failed print leaves the delivery and counts unchanged; a finalized delivery: "Alle Etiketten drucken", one line set to 0, one job in line order, confirmation names labels and articles ("48 Etiketten für 5 Artikel gedruckt."). At 360 and 1280 px, keyboard only, axe. — Model: Haiku

**Checkpoint**: All three stories work against the fake connector.

---

## Phase 6: Polish & Cross-Cutting Concerns

- [ ] T070 [P] Amend `.specify/memory/design-guidelines.md` to 1.9.0 (research R11): 3f main EAN radio and badge and list order; 3a "Etiketten drucken" action and hint on details pages; 3h print buttons in delivery lines and the bulk action; 5 quantity and bulk print dialogs; 6 the icons `printer` and `printerStack`; update the version line and changelog. — Model: Haiku
- [ ] T071 [P] Add an integration test `backend/tests/Kilian.Api.IntegrationTests/Labels/LabelPrivacyTests.cs`: the actor `oid` appears only in `LabelPrintJobs` (purged after 24 h) and in logs, never in responses; the connector document and doorbell contain no user data; no article names in the print log line. — Model: Haiku
- [ ] T072 [P] Update documentation: add a "Label printing" section to `README.md` (what it is, the shop connector, link to [quickstart.md](./quickstart.md#shop-setup)) and note the Web PubSub resource and cost (Free_F1, €0) in the infrastructure docs where the other Azure resources are listed. — Model: Haiku
- [ ] T073 Run the quickstart "Automated checks" section in full and fix gaps: coverage of the listed unit, integration, connector, component and E2E cases; `dotnet format backend --verify-no-changes`; `dotnet ef migrations has-pending-model-changes` clean. — Model: Haiku

---

## Phase 7: Full local test run and manual validation (gate before the PR)

- [ ] T074 Run the full backend suite with `KILIAN_TEST_SQL` (`dotnet test backend`, including connector tests), and in the Node 24 container `npm ci && npm test && npm run lint && npm run build && npm run api:check`. All green. — Model: Haiku (run by the coordinator)
- [ ] T075 Build the image `podman build -t kilian:ci .`, set up the containers as in the CI `image-e2e` job (SQL Server with readiness wait, app with the test-auth switch and `LabelPrinting__Relay=Test`) and run the Playwright suite in the `mcr.microsoft.com/playwright` image matching `frontend/package.json`. All green, including the existing 001–005 specs. Clean up containers, networks and volumes created; check `git status` for stray `bin/`, `obj/`, `dist/`, `node_modules/`. — Model: Haiku (run by the coordinator)
- [ ] T076 MANUAL (maintainer, shop, real printer; not run by the agent): printer spike per [quickstart.md](./quickstart.md#printer-spike-first-implementation-task-research-r5) (calibration document via `Kilian.LabelConnector.exe --file`, measure `DotTab`, `TopOffsetLines`, `LabelLines`, confirm the 1 mm safe area, scan with every shop scanner); write the measured values into the connector's `appsettings.json` defaults and, if the safe area must widen, `LabelFormat.cs` plus the golden files. Then the shop setup and scenarios M1–M10; record M1, M4 and M8 (scanner models, timings) in the PR description. The PR states explicitly that Windows-only code and the real printer were not run in CI. — Model: n/a (maintainer)

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: none.
- **Foundational (Phase 2)**: after Phase 1; blocks every story. Internal order: T004–T007 (tests, parallel) → T008–T009, T012–T013, T015 (parallel) → T010 → T011 → T016, T018 (tests) → T017, T019 → T020.
- **US2 (Phase 3)**: after Phase 2.
- **US1 (Phase 4)**: after Phase 2; the rendering, connector and infrastructure tracks are independent of US2 and can run in parallel with it (observe the shared-file rule). Tracks: rendering T026–T033; endpoints T034–T041 (after T033); connector T044–T050 (needs the golden PBM files from T031 for T045); infrastructure T051–T053 (after T037 for the app settings); frontend T054–T062 (needs T039).
- **US3 (Phase 5)**: after US1 (reuses `useLabelPrint` and `LabelPrintDialog`) and after Phase 2 (`LineArticle.mainEan`).
- **Polish (Phase 6)**: after all stories.
- **Full local test run (Phase 7)**: after Phase 6; the PR is suggested only after T075. T076 is the maintainer's gate before relying on real printing.

### User Story Dependencies

```text
Phase 2 ──► US2 (main EAN UI)
        └─► US1 (print pipeline) ──► US3 (delivery lines, bulk)
```

### Within Each Story

- Failing tests first, then implementation; shared-file edits one at a time.
- Rendering before job document; endpoints before frontend client; encoder before worker; worker before listener.

### Parallel Opportunities

- Phase 2: T004–T007 together; T008, T009, T012, T013, T015 together.
- US1: T026–T028, T030, T032, T034–T036, T042–T044, T046, T050, T051, T054–T057, T059 are independent files.
- US2 and the US1 backend rendering and connector tracks can run in parallel once Phase 2 is done.

## Parallel Example: User Story 1 (tests first)

```text
Task: "Unit tests LabelPrice in backend/tests/Kilian.Api.UnitTests/Labels/LabelPriceTests.cs"
Task: "Unit tests EanBarcode in backend/tests/Kilian.Api.UnitTests/Labels/EanBarcodeTests.cs"
Task: "Integration tests POST /api/label-prints in backend/tests/Kilian.Api.IntegrationTests/Labels/LabelPrintEndpointTests.cs"
Task: "Connector tests in backend/tests/Kilian.LabelConnector.Tests/"
Task: "Vitest LabelPrintDialog in frontend/tests/unit/labels/LabelPrintDialog.test.tsx"
```

## Implementation Strategy

### MVP First (US2 + US1)

1. Phase 1 (baseline, packages, connector skeleton) and Phase 2 (permission, migration with backfill, main-EAN rule).
2. Phase 3: main EAN in the form and on the details page.
3. Phase 4: rendering, endpoints and state machine, the fake connector, the dialog and the details action. **STOP and VALIDATE** against the fake connector (T062), then build the real connector and infrastructure and run the printer spike (T076).

### Incremental Delivery

1. Foundation → US2 → US1 (MVP, deployable with `deployLabelRelay = false`: prints answer `printerOffline`).
2. Shop setup and printer spike → real labels.
3. US3 delivery lines and bulk printing.
4. Polish and the full local run, then suggest the PR.

## Notes

- [P] tasks = different files, no dependencies.
- Model escalation and failures are recorded in the PR description.
- Do not commit generated build output or the glyph generator's Python caches.
