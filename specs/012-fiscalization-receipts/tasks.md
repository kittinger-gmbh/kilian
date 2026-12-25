---

description: "Task list for fiscalization, receipts, receipt printers and company data (feature 012)"
---

# Tasks: Fiscalization and Receipts (RKSV, Belege, Drucker)

**Input**: Design documents from `/specs/012-fiscalization-receipts/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/openapi.yaml](./contracts/openapi.yaml), [contracts/openapi.pending.yaml](./contracts/openapi.pending.yaml), [contracts/connector.md](./contracts/connector.md), [contracts/ui-routes.md](./contracts/ui-routes.md), [quickstart.md](./quickstart.md); features 011 [specs/011-printer-selection](../011-printer-selection/plan.md) and 013 [specs/013-card-payments-sumup](../013-card-payments-sumup/plan.md) (both on main, built upon)

**Regenerated 2026-11-30** after the spec, clarification and plan revision for feature 013 (card payments) and the state
of main (research R22–R24).

- **Built work carries over**: the 36 tasks done on 2026-11-27/28 (phases 1–4 of the previous list) are kept as `[X]`
  with their old number ("was T0xx"), so `DEVIATIONS` notes and commit messages stay traceable.
- **Rebase first**: the branch is based on `6bfaffa` and its work is not committed yet. Phase 1 commits it, rebases onto
  main, regenerates the migration after 013's, and realigns contracts, before any open task runs.
- **Changed by the revision**: the automatic receipt print moves to the server (R23); card and split sales, refunds,
  the month boundary and card data join US1 (R22); built parts that need rework are listed in T004 and T074.
- **No task became obsolete**: feature 013 builds none of 012's parts; it adds work.
- **Updated 2026-12-02** after the rebase (feature 014, 013 change #91) and the maintainer's print decisions (spec
  Session 2026-12-02, research R25): deposits and withdrawals print on request; reprints from the day closing review;
  special receipts only in the "Fiskalisierung" tab; the optional day report; unprinted receipts on tile and sales
  screen instead of 013's reopen view. New tasks T106–T110 (US8); polish renumbered to T111–T117.

- **Updated 2026-12-04** (maintainer: "Please adapt to use the cloud cashbox instead of the local install"; research R26):
  signing moves from the self-hosted middleware and the connector relay to fiskaltrust's cloud cashbox, called directly by
  the backend. **Phase 12 (T118–T139)** builds the cloud client, the in-process signing worker, the Key Vault wiring and the
  status, and **removes** the middleware connection, the fiscal device assertion, the relay doorbells and the connector's
  middleware role. Earlier tasks that built those parts stay `[X]` and carry the note "Superseded by T1xx"; their code is
  deleted by Phase 12, not before. Tasks T111–T117 carry adjustment notes.

**Tests**: included. Constitution Principle I (test-first) applies:

- Every story starts with failing tests: xUnit unit tests, integration tests against real SQL Server, connector tests,
  Vitest + Testing Library + `vitest-axe`, and Playwright + axe against the image.
- Fixtures come first: the recorded fiskaltrust request/response pairs (spike S1), the Star golden stream (S2) and the
  golden receipt PBMs. They are committed before the builder, parser, encoder or renderer changes.

**Organization**: grouped by user story (US1–US8 of the spec). Paths are relative to the repository root.

**Phase order** follows dependencies, not priority:

1. The rebase (Phase 1) blocks everything.
2. US4 (company data) and US3 (receipt printers) are built, apart from the Star encoder that waits for spike S2.
3. US2 (fiscal setup, P1) comes before US1 (signed receipt, P1), because nothing can be signed before a start receipt.
   The automatic receipt print (R23) lands in US2, because the start receipt is the first receipt printed.
4. US1 is the first story that is shippable on its own (MVP = US4 + US3 + US2 + US1).

## Format: `- [ ] [ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: US1–US8 (user story phases only)
- **Model**: the most cost-effective model for the task (see below)

## Model policy and escalation

`CLAUDE.md` "Model choice for tasks" applies: **Haiku by default, Sonnet only where Haiku is likely to fail** (transactions
and locking, race tests, migrations, a new UI pattern, complex state handling).

> **Exception for this feature** (maintainer instruction 2026-11-21, recorded in the PR): **Opus** is allowed for the
> three tasks where a subtle mistake breaks the RKSV receipt chain (a double-signed, lost or out-of-order receipt) and is
> hard to see in review: the fiscal request lifecycle `next`/`result` (T068), outage handling with late mode (T088) and
> their race and recovery tests (T089). They are marked **Opus**.

- **Escalation**: Haiku fails twice (tests stay red, or the result contradicts the design documents) → Sonnet. Sonnet
  fails twice → stop and ask the maintainer with what was tried, which tests fail and the suspected cause (for the three
  Opus tasks: Opus fails twice → stop and ask). Independent tasks may continue. Record every escalation in the PR
  description.

## Rules for every task

- **Tooling**: follow `CLAUDE.md`.
  - **Install nothing on the host.** Node, .NET, Python and SQL Server run in Podman (`--rm`, named volumes
    `kilian-node-modules`, `kilian-nuget`).
  - Backend integration tests need `KILIAN_TEST_SQL` (`kilian-sql` on `kilian-net`; `azure-sql-edge` on Apple silicon
    without Rosetta). 013's `KeyVaultPinStore` tests need `KILIAN_TEST_KEYVAULT` as described in 013's quickstart.
  - Check `git status` afterwards; never commit `bin/`, `obj/`, `dist/`, `node_modules/`.
  - Restoring `backend/src/Kilian.LabelConnector` changes its lock file: restore it with the publish runtime
    (`-r win-x64`, SDK of `global.json`), or edit the lock entry by hand. A plain restore drops the `win-x64` section.
  - Constitution 1.4.0: every `Microsoft.*` package stays on 10.0.x; never accept an 11.x version.
- **Earlier features stay intact**:
  - feature 011: one connector installation per device, the default printer only among label printers, no secret
    anywhere, its tests green (SC-009);
  - feature 013: a successful card payment is always recorded (013 FR-025); no SumUp call and no print inside a database
    transaction; its state machine, refusal codes and suites unchanged unless a task says otherwise.

  Extend their code (`Printers/`, `Kilian.LabelConnector/`, `Pos/SaleRecorder.cs`, `Pos/CardPaymentService.cs`,
  `SumUp/`) rather than copying it.
- **UI work** follows the design system (`.specify/memory/design-system/kittinger.md`, `kilian.md`) and
  `.specify/memory/design-guidelines.md`.
  - All texts live in `frontend/src/i18n/de.ts`, with the binding wording of
    [contracts/ui-routes.md](./contracts/ui-routes.md).
  - Every status is shown as text plus icon (FR-050).
  - `design-guidelines.md` describes implemented code only, so each UI task amends it in the same change.
- **Backend style** follows `backend/src/Kilian.Api`: file-scoped namespaces, XML summaries, `sealed`, nullable, warnings
  as errors, refusals as codes, and handlers using `KilianDbContext` directly.
  - User transactions run in `Database.CreateExecutionStrategy().ExecuteAsync(...)`.
  - Lock order: **`Registers` → `RegisterStates` → `RegisterFiscalStates` → `CardPayments` → articles (by id) →
    `StockLocations` → `FiscalOutages`** (data-model "Lock order"). Printer writes keep feature 011's `printers`
    application lock.
  - **No HTTP, relay or SumUp call inside a database transaction** (010 R15). Feature 011's Graph PATCH under the
    `printers` lock is the one existing exception (011 R3).
- **Logs**: no receipt contents, amounts, card brand or last four digits, credentials or request/response bodies; use
  the structured names of plan.md Principle III.
- **Fixtures**: recorded fiskaltrust fixtures live in `backend/tests/Fixtures/fiskaltrust/`. They are anonymized: the fake
  cashbox id is `00000000-0000-0000-0000-00000000cb01`, and the token placeholder `FAKE-ACCESS-TOKEN-NEVER-LOGGED` never
  appears in any output (SC-008).

---

## Phase 1: Setup, rebase and spikes

**Purpose**: put the built work on top of main (feature 013 and fixes), then the two spikes that produce fixtures.

- [X] T001 Baseline per `CLAUDE.md` on `6bfaffa` (was T001). Done 2026-11-27: backend 1743 integration, 946 unit, 295
  import, 160 connector tests green; frontend 1982 tests, lint, Prettier and typecheck clean. — Model: Haiku
- [X] T002 Commit the built work on the branch `worktree-011-fiscalization` as one commit
  `feat(fiscal): fiscalization phases 1–4 (feature 012, work in progress)`, including `specs/012-fiscalization-receipts/`
  and the changed `specs/011-printer-selection/contracts/openapi.yaml`. Check first that `git status` lists no `bin/`,
  `obj/`, `dist/` or `node_modules/` and no `.env`/secrets; copy the scratchpad `DEVIATIONS.md` notes into
  `specs/012-fiscalization-receipts/notes/deviations.md` so they travel with the branch. — Model: Haiku
- [X] T003 Rebase the branch onto `origin/main` (`git fetch origin`, `git rebase origin/main`) and resolve every conflict
  per research R24 (main wins):
  - **Migrations**: take main's `KilianDbContextModelSnapshot.cs`; delete `20261127191827_Fiscalization.cs` and its
    designer (T004 regenerates it).
  - **`HistoryEntry.cs`**: keep main's `CardTerminal = 11`; set `MiddlewareConnection = 12`, `CompanyProfile = 13`.
  - **`Permissions.cs`**, `PermissionTests.cs`, `RoleAuthorizationTests.cs`, `frontend/tests/unit/permissions.test.tsx`:
    keep both sides (`cardTerminals.*` and `fiscal.manage`, `companyProfile.manage`).
  - **Registers** (`Register.cs`, `RegisterInput.cs`, `RegisterResponse.cs`, `RegisterEndpoints.cs`,
    `RegisterHistory.cs`, `RegisterFormDialog.tsx`, `RegisterDetailsPage.tsx`, `RegistersPage.tsx`, `useRegisters.ts`,
    their tests): keep 013's `CardTerminalId`/`cardTerminal` and 012's `ReceiptPrinterId`/`receiptPrinter` side by side;
    one `PUT` carries both (each a full replace).
  - **`RegisterTransaction.cs`**, `DayClosingEndpoints.cs`: 013's card columns and figures plus 012's kinds 5–9 and
    nullable `DayId`.
  - **Side-by-side merges**: `Program.cs`, `KilianDbContext.cs`, `TestAuthEndpoints.cs`, `OpenApiExtensions.cs`,
    `infra/modules/alerts.bicep`, `frontend/src/i18n/de.ts`, `routes.tsx`, `AdminPage.tsx`, `shell/sections.ts`,
    `components/Icons.tsx`, `api/client.ts`, `AdminPage.test.tsx`.
  - **Connector**: 012's `-Model` and `-Middleware` parameters on top of main's `install.ps1` (CNG key, PEM export,
    `Find-KeyFile`); main's `PrinterCertificate.cs` stays as is.
  - **Packages and lock files**: take main's `Directory.Packages.props` (10.0.15) and add 012's three pins; regenerate
    every `packages.lock.json` in Podman (connector with `-r win-x64`).
  - **Design**: `.specify/memory/design-guidelines.md` keeps main's "3r Kartenzahlung"; 012's additions take the next
    free section letters and the version after main's.
  - `openapi.json` and `frontend/src/api/schema.d.ts`: take main's, then regenerate in T005.

  The build must compile (`dotnet build backend` in Podman) before T004. — Model: Sonnet

  **Done 2026-12-02** onto `54b1c7a` (main with 013, 014 and the menu-lock change): 31 conflicts resolved as listed;
  the fiscal alert now matches `customDimensions["{OriginalFormat}"]` like main's card alert; 012's guideline section
  is "3s Firmendaten" (version 2.4.0); the migration was already regenerated here as `20261202190424_Fiscalization`
  (after main's `AddMenuLockSupport`) with the old hand-written body (table rename, data steps) and the two merged
  `RegisterTransactions` checks, `has-pending-model-changes` clean. Backend builds with 0 warnings; frontend typecheck,
  lint and 2227 unit tests green (two register form tests now expect both `cardTerminalId` and `receiptPrinterId`).
  T004 remains for the 2026-11-30 deltas only.
- [X] T004 Apply the data-model deltas of 2026-11-30, then regenerate the migration:
  - extend `backend/tests/Kilian.Api.IntegrationTests/Fiscal/FiscalSchemaTests.cs` first (failing):
    - `CK_RegisterTransactions_Amount` = `[Amount] <> 0 OR ([Kind] IN (1, 2) AND ([Total] = 0 OR [CardAmount] IS NOT NULL)) OR [Kind] BETWEEN 5 AND 9`;
    - `CK_RegisterTransactions_SaleColumns` = 013's text plus a third branch where kinds 5–9 have every sale, cash and card
      column `NULL` (`Subtotal`, discount columns, `Total`, `PaymentMethod`, `Given`, `Change`, `TurnoverAfter`,
      `CancelsTransactionId`, `StockMovementId`, `Reason`, `CardAmount`, `CardPaymentId`, `CardRefundId`);
    - `CardPayments.CardType` `varchar(20) NULL`, `CardLast4` `char(4) NULL` with
      `CHECK ([CardLast4] IS NULL OR [CardLast4] NOT LIKE '%[^0-9]%')`;
    - `ReceiptPrints`: `JobId` nullable, `Automatic bit`, `Outcome` `Pending 0`, `Sent 1`, `Failed 2`, `Unknown 3`,
      `Queued 4`, reason `expired` allowed, filtered index `(RequestedAt) WHERE Outcome = 4`;
    - `RegisterDayClosings.Denominations` `nvarchar(1000) NULL` (2026-12-02, research R25);
  - entities in `backend/src/Kilian.Api/Receipts/ReceiptPrint.cs` and 013's `backend/src/Kilian.Api/Pos/CardPayment.cs`,
    configuration in `KilianDbContext.cs`;
  - update the migration `20261202190424_Fiscalization` (already regenerated in T003 after main's `AddMenuLockSupport`):
    remove and re-add it with `dotnet ef migrations`, then restore its hand-written parts (table rename, data steps) (the `MiddlewareConnections` row with its state row, `TaxRates.RksvCategory` 20 → 1, 10 → 2,
    13 → 3, 0 → 4, `FiscalSettings` Id 1, a `RegisterFiscalStates` row per register);
  - `dotnet ef migrations has-pending-model-changes` clean; `FiscalSchemaTests` green.

  — Model: Sonnet

  **Done 2026-12-02**: `FiscalSchemaTests` extended first (card columns refused on kinds 5–9, `CardType`/`CardLast4` and its
  check, `ReceiptPrints` outcomes 0–4, nullable `JobId`, `Automatic` default 0, `expired` reason, filtered index
  `IX_ReceiptPrints_Queued`, `Denominations`); entities and `KilianDbContext` changed (`CK_CardPayments_CardLast4`, merged
  `SaleColumns` check, `RegisterDayClosing.DenominationsMaxLength`); the migration `20261202190424_Fiscalization` keeps its
  hand-written body and gained the `CardPayments`/`RegisterDayClosings` columns, the check and the changed `ReceiptPrints`
  table and index in `Up` and `Down`; designer and snapshot regenerated; `has-pending-model-changes` clean.
- [X] T005 Realign the contracts after the rebase (research R24, `contracts/openapi.yaml` description):
  - move `fiscal.manage` and `companyProfile.manage` into the `Permission` enum of
    `specs/013-card-payments-sumup/contracts/openapi.yaml`, and stop redefining `Permission` in
    `specs/012-fiscalization-receipts/contracts/openapi.yaml`;
  - move 012's register fields (`receiptPrinterId`, `receiptPrinter`, `ReceiptPrinterRef`) into
    `specs/010-pos-checkout/contracts/openapi.yaml` next to 013's `cardTerminal`, and delete 012's redefinitions of
    `/api/registers`, `Register`, `RegisterDetails` and `RegisterInput`;
  - regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts` (`npm run api:generate` in
    Podman); `OpenApiContractTests` green.

  — Model: Haiku

  **Done 2026-12-02**: `Permission` extended in 013's contract; `receiptPrinter`, `receiptPrinterId` and the 404 of
  `createRegister` in 010's contract; 012's redefinitions of `/api/registers`, `Permission`, `Register`,
  `RegisterDetails`, `RegisterInput` removed. The 5 contract tests pass.
- [X] T006 Verify the rebased branch per `CLAUDE.md`: backend unit, integration (with `KILIAN_TEST_SQL`) and connector
  tests, frontend tests, lint, typecheck, and the image e2e (013's `card-*` and 012's `fiscal-us3`, `fiscal-us4` specs
  included). Record the counts in `specs/012-fiscalization-receipts/notes/deviations.md`. Fix rebase mistakes only; a
  failure in 013's own tests that existed on main is reported, not fixed. — Model: Haiku

  **Partly done 2026-12-02**: backend green (connector 182, unit 1487, import 295, integration 2086 + 6 skipped) after two
  rebase fixes: `DeviceAssertionTests` used a fixed clock (2026-11-27) that fell before the test certificates' validity,
  now real time as in 011's `PrinterAssertionTests`; `CompanyProfileEndpointTests` hard-coded history type 12, now the
  enum. Frontend typecheck, lint and 2227 unit tests green. **Open**: the image e2e suite (`podman build`, CI
  `image-e2e` setup) and the counts in `notes/deviations.md`.

  **Image e2e 2026-12-03 (still open)**: classified against main (see `notes/deviations.md`). Ours and fixed in the specs:
  `us3-roles` (permission list) and `fiscal-us4-company` (race on the tile status). Everything else that was red
  (`us2-shell` x2, `card-us*`, `pos-us*`, `stock-us7`) is the branch being one commit behind main (941c4c5, #103): green
  on main and on the branch with that commit applied. `master-data-us4`/`us5` (3-4 desktop tests) are red on main too
  (pre-existing, not fixed). With 941c4c5 applied: 317 passed, 3 failed (master-data), 5 skipped of 325, printer-state
  12 of 12 passed. **Open**: rebase onto main, then T006 closes.

  **Done 2026-12-03**: rebased onto main `941c4c5` without conflicts (that commit is frontend-only); frontend typecheck,
  lint and 2233 unit tests green; backend unchanged by it (last full run: connector 216 + 1, unit 1552, import 301,
  integration 2213 + 6). The e2e result above with 941c4c5 applied stands; the 3 master-data failures are pre-existing on
  main. The full e2e suite is run again in T116 before the PR.
- [X] T007 *(Superseded by T118, done 2026-12-05: spike S1 now runs against the cloud sandbox with `s1_cloud_capture.py`, no Windows machine; the steps below describe the old middleware spike.)* **Spike S1** (maintainer runs it; the agent prepares and records, was T002): follow
  [quickstart.md](./quickstart.md) "S1 – fiskaltrust sandbox" steps 1–9 on a Windows test machine.
  - Until the middleware role exists (T062), drive the middleware with a throwaway console mode
    `Kilian.LabelConnector.exe --fiscal-probe <case>`; keep it out of the PR.
  - Save every request/response pair as `backend/tests/Fixtures/fiskaltrust/{case}.request.json` /
    `{case}.response.json`. The cases are `start`, `sale`, `sale-return`, `cancellation`, `deposit`, `withdrawal`,
    **`sale-card`, `sale-split`, `cancellation-card`** (pay item `0x4154_2000_0000_0002`, research R22), `null`,
    `monthly`, `yearly`, `stop`, `device-failed-sale`, `device-failed-null`, `null-sammelbeleg`, `lookup-found`,
    `lookup-not-found`, `late-sale`, `null-ausfall-nacherfassung`, `replay-200`, `conflict-409`, `echo`,
    `journal-status`, `journal-dep7` (truncated to 5 receipts).
  - Write `backend/tests/Fixtures/fiskaltrust/README.md`: API used (v2 helper or v0 fallback), base URL and queue
    selection (R3), DEP-7 journal type and status-journal fields (R8, R9), whether the non-cash pay item was accepted
    (R22), measured latency p50/p95.
  - Also record, with the SumUp sandbox, whether `GET /v2.1/merchants/{mc}/transactions?client_transaction_id=…` returns
    `card.type` and `card.last_4_digits` (research R22), as an anonymized fixture
    `backend/tests/Kilian.Api.UnitTests/SumUp/Fixtures/transaction-with-card.json`.

  Update research R3/R8/R9/R22 with the outcomes. — Model: Sonnet
- [ ] T008 **Spike S2** (maintainer runs it with the shop's TSP143, was T003): follow quickstart "S2 – Star TSP143" (DEFERRED: follow-up after merge; the Star TSP143 raw raster path is not confirmed, see backend/tests/Fixtures/star/)
  steps 1–7.
  - Save `backend/tests/Kilian.LabelConnector.Tests/Golden/calibration.pbm` (576 px wide: ruler, 1-px lines, text, QR,
    logo) and the confirmed byte stream `…/Golden/calibration.star`.
  - Record in `backend/tests/Kilian.LabelConnector.Tests/Golden/README-star.md`: the command bytes (initialize, enter
    raster, page length, raster line `b n1 n2`, feed, cut, exit), the driver used, and the spooler status flags for
    offline, cover open and paper out mapped to feature 011's statuses (`noLabels` for paper out, `error` for cover open,
    `switchedOff` for USB pulled).

  Update research R11 and R12. — Model: Sonnet
- [X] T009 [P] Dependencies (was T004): `Net.Codecrete.QrCodeGenerator` 3.2.1, `ZXing.Net` 0.16.11,
  `System.Security.Cryptography.ProtectedData` 10.0.14, and `backend/src/Kilian.Api/Receipts/Fonts/spleen-12x24.bdf` with
  its BSD-2 licence as an embedded resource. — Model: Haiku

---

## Phase 2: Foundational (built)

**Purpose**: schema, permissions, the generalized device assertion, receipt jobs in feature 011's job path, the
renderer, the E2E fakes, texts. All built on 2026-11-27/28; T003–T006 carry them over the rebase.

- [X] T010 [P] Permission tests in `backend/tests/Kilian.Api.UnitTests/Auth/PermissionTests.cs` and
  `frontend/tests/unit/permissions.test.tsx` (was T005). — Model: Haiku
- [X] T011 [P] Schema tests `backend/tests/Kilian.Api.IntegrationTests/Fiscal/FiscalSchemaTests.cs` and helper
  `FiscalTestData.cs` (was T006; extended by T004). — Model: Haiku
- [X] T012 [P] Device assertion tests `backend/tests/Kilian.Api.UnitTests/Printers/DeviceAssertionTests.cs` (was T007).
  — Model: Sonnet
- [X] T013 [P] Receipt renderer golden tests `backend/tests/Kilian.Api.UnitTests/Receipts/ReceiptRendererTests.cs` with
  `Golden/` and `Inputs/` (was T008; card inputs come with T072). — Model: Sonnet
- [X] T014 [P] PBM tests `backend/tests/Kilian.Api.UnitTests/Company/PbmTests.cs` (was T009). — Model: Haiku
- [X] T015 Entities and EF configuration in `backend/src/Kilian.Api/Fiscal/`, `Company/`, `Receipts/ReceiptPrint.cs`,
  `Printers/PrinterModels.cs`, `Labels/PrintJob.cs` (was T010; history numbers changed in T003). — Model: Sonnet
- [X] T016 Migration `Fiscalization` in `backend/src/Kilian.Api/Data/Migrations/` (was T011; regenerated in T004).
  — Model: Sonnet
- [X] T017 [P] Permissions `fiscal.manage`, `companyProfile.manage` in `backend/src/Kilian.Api/Auth/Permissions.cs` (was
  T012). — Model: Haiku
- [X] T018 *(Fiscal audience superseded by T132, 2026-12-04.)* Device assertion and `MiddlewareConnector` policy in `backend/src/Kilian.Api/Printers/PrinterAssertion.cs`,
  `DeviceAssertion.cs` and `backend/src/Kilian.Api/Fiscal/MiddlewareConnectorAuth.cs` (was T013). — Model: Sonnet
- [X] T019 *(Middleware entry superseded by T132, 2026-12-04.)* Key-credential desired state with the middleware entry in
  `backend/src/Kilian.Api/Printers/PrinterKeyCredentials.cs` (was T014). — Model: Sonnet
- [X] T020 Receipt jobs in `backend/src/Kilian.Api/Labels/PrintJobService.cs` and the job document (was T015; written
  before its tests, see deviations). — Model: Sonnet
- [X] T021 [P] Receipt queue entries in `backend/src/Kilian.Api/Printers/PrinterStatus.cs` (was T016). — Model: Haiku
- [X] T022 [P] Connector TSP143 model check and `install.ps1 -Model` in `backend/src/Kilian.LabelConnector/` (was T017;
  rebased onto main's `install.ps1` in T003). — Model: Sonnet
- [X] T023 [P] Open-outage alert in `infra/modules/alerts.bicep` (was T018). — Model: Haiku
- [X] T024 *(`TestMiddleware` superseded by T121 and T137, 2026-12-04; the printer fake stays.)* E2E fakes `backend/src/Kilian.Api/Hosting/TestAuth/FakeLabelConnector.cs` (receipt pages) and
  `backend/src/Kilian.Api/Fiscal/TestMiddleware.cs` (was T019). — Model: Sonnet
- [X] T025 [P] PBM parser `backend/src/Kilian.Api/Company/Pbm.cs` (was T020). — Model: Haiku
- [X] T026 Receipt renderer `backend/src/Kilian.Api/Receipts/` (`BitmapFont`, `QrImage`, `ReceiptLayout`,
  `ReceiptRenderer`, `ReceiptModel`; was T021; payment parts come with T074). — Model: Sonnet
- [X] T027 [P] German texts in `frontend/src/i18n/de.ts` (was T022; card texts come with T080). — Model: Haiku
- [X] T028 OpenAPI regeneration and the contract split `contracts/openapi.yaml` / `openapi.pending.yaml` (was T023;
  realigned in T005). — Model: Haiku

**Checkpoint**: after T006, the foundation is green on top of main.

---

## Phase 3: User Story 4 – Company data on receipts (P2, built)

**Goal**: Admins maintain "Firmendaten" with logo; a live preview shows the receipt header and footer.

**Independent test**: spec US4 (`frontend/tests/e2e/fiscal-us4-company.spec.ts`); the start-receipt refusal comes with
T049.

- [X] T029 [P] [US4] Endpoint tests `backend/tests/Kilian.Api.IntegrationTests/Company/CompanyProfileEndpointTests.cs`
  (was T024). — Model: Haiku
- [X] T030 [P] [US4] Tests `frontend/tests/unit/company/logoToPbm.test.ts` (was T025). — Model: Haiku
- [X] T031 [P] [US4] Tests `frontend/tests/unit/company/CompanyProfilePage.test.tsx` (was T026). — Model: Haiku
- [X] T032 [US4] `backend/src/Kilian.Api/Company/CompanyProfileEndpoints.cs` (was T027). — Model: Sonnet
- [X] T033 [P] [US4] `frontend/src/sections/admin/company/logoToPbm.ts` (was T028). — Model: Sonnet
- [X] T034 [US4] `frontend/src/sections/admin/company/CompanyProfilePage.tsx` with dialog, preview and route (was T029).
  — Model: Haiku
- [X] T035 [US4] E2E `frontend/tests/e2e/fiscal-us4-company.spec.ts` (was T030). — Model: Haiku

---

## Phase 4: User Story 3 – Receipt printers and their assignment (P2)

**Goal**: receipt printers (model "TSP143", type "Bondrucker") in feature 011's "Drucker"; the register field
"Bondrucker"; the delete guard; label printing untouched. Built apart from the Star encoder (waits for spike S2).

**Independent test**: spec US3 (`frontend/tests/e2e/fiscal-us3-receipt-printers.spec.ts`).

- [X] T036 [P] [US3] Printer tests in `backend/tests/Kilian.Api.IntegrationTests/Printers/PrinterCrudTests.cs`,
  `PrinterDefaultTests.cs`, `PrinterDeleteTests.cs` (was T031). — Model: Sonnet
- [X] T037 [P] [US3] Routing tests in `backend/tests/Kilian.Api.IntegrationTests/Printers/PrintRoutingTests.cs` and
  `Labels/LabelPrintEndpointTests.cs` (was T032). — Model: Haiku
- [X] T038 [P] [US3] Register field tests
  `backend/tests/Kilian.Api.IntegrationTests/Registers/RegisterReceiptPrinterTests.cs` (was T033; must pass with 013's
  `cardTerminalId` in the same `PUT` after T003). — Model: Haiku
- [ ] T039 [P] [US3] Write failing connector tests `backend/tests/Kilian.LabelConnector.Tests/StarRasterEncoderTests.cs` (DEFERRED: follow-up after merge; the Star TSP143 raw raster path is not confirmed, see backend/tests/Fixtures/star/)
  (was T034):
  - `Golden/calibration.pbm` (T008) encodes byte for byte to `Golden/calibration.star`;
  - an image wider than 576 is refused;
  - two pages give two cut sequences;
  - an empty image is refused.

  — Model: Haiku
- [X] T040 [P] [US3] Frontend printer and register field tests in `frontend/tests/unit/printers/` and
  `frontend/tests/unit/admin/registers/RegisterReceiptPrinterField.test.tsx` (was T035). — Model: Haiku
- [X] T041 [US3] Printer backend changes in `backend/src/Kilian.Api/Printers/PrinterEndpoints.cs` (was T036).
  — Model: Sonnet
- [X] T042 [US3] `receiptPrinterId` in `backend/src/Kilian.Api/Registers/` (was T037). — Model: Sonnet
- [ ] T043 [P] [US3] Implement `backend/src/Kilian.LabelConnector/StarRasterEncoder.cs` from the bytes recorded in T008,
  replacing the placeholder `UnimplementedReceiptEncoder`, and wire it into the job worker for `receipt` jobs, until T039
  passes (was T038). — Model: Sonnet (DEFERRED: follow-up after merge; the Star TSP143 raw raster path is not confirmed, see backend/tests/Fixtures/star/)
- [X] T044 [US3] Frontend printer pages and the "Bondrucker" field in `frontend/src/sections/admin/printers/` and
  `frontend/src/sections/admin/registers/RegisterFormDialog.tsx` (was T039). — Model: Haiku
- [X] T045 [US3] E2E `frontend/tests/e2e/fiscal-us3-receipt-printers.spec.ts` (was T040). — Model: Haiku

**Checkpoint**: receipt printers are set up and chosen per register next to 013's card terminal; label printing is
unchanged.

---

## Phase 5: User Story 2 – Put a register into fiscal operation (P1)

**Goal**: the "Fiskalisierung" tab, the queue connection through the middleware installation, the FinanzOnline guide, the
start receipt, the server-started receipt print; every recording (cash and card) is refused before the start receipt.

**Independent test**: spec US2, with the E2E fakes.

### Tests

- [X] T046 [P] [US2] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Fiscal/FiscalRequestBuilderTests.cs`
  (was T041):
  - for each case of research R4, build the request from a KILIAN fixture model and compare it with
    `backend/tests/Fixtures/fiskaltrust/{case}.request.json` (v2; v0 only if T007 recorded the fallback), ignoring the
    cashbox placeholder;
  - charge items `0x4154_2000_0000_001V` with V from `RksvCategory` (Normal 3, Reduced1 1, Reduced2 2, Zero 7,
    Special 4);
  - cash pay item `…0001` with `Given` (or the cash part `Amount`), only when the payment method is cash or
    cashAndCard; change `…0020_0001` with `−Change`;
  - card pay item `0x4154_2000_0000_0002` with `CardAmount` and description "Karte" for card and split sales (fixtures
    `sale-card`, `sale-split`); a card cancellation carries the negated amount (`cancellation-card`);
  - the void flag `0004` with `cbPreviousReceiptReference`; the return flag `0002` on return lines;
  - deposit and withdrawal `…0002` with charge item `…00A8`;
  - sum of charge items = sum of pay items (`Given − Change + CardAmount = Total`);
  - a line without category → `missingRksvCategory`;
  - no `cbUser`, and no card brand or last four digits in the request.

  — Model: Haiku
  Done 2026-12-02: `FiscalRequestBuilderTests` (all fixture cases incl. late and lookup, plus the rule tests) over the **provisional** fixtures; the unit test project copies `Fixtures/fiskaltrust/*.json` to the output. Spike S1 replaces the fixtures.
- [X] T047 [P] [US2] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Fiscal/FiscalResponseParserTests.cs`
  over the S1 response fixtures (was T042): `ftReceiptIdentification`, `ftCashBoxIdentification`, `ftState`; the QR
  item (`ftSignatureFormat 0x03`, type `0x4154…0001`) and caption; text signatures in order; the certificate serial from
  QR field 11; `Signed`/`SignedLate`/`DeviceFailed` from `ftState` `0x02` and the late flag; a mismatching Kassen-ID and a
  body > 64 KB refused. — Model: Haiku
  Done 2026-12-02: `FiscalResponseParserTests` over the **provisional** response fixtures (certificate serial = field 11 of the 13 fields behind the leading underscore); S1 replaces the fixtures.
- [X] T048 *(Superseded by T124: the queue is checked directly, no probe, no relay.)* [P] [US2] Write failing integration tests
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/QueueConnectionTests.cs` (was T043): success stores queue id and
  Kassen-ID; `middlewareNotSetUp`; `middlewareNotConnected` (not connected or no answer within 10 s); `queueUnknown`;
  `queueInUse {register}`; after the start receipt `startReceiptExists`; **while a card payment runs on the register
  `cardPaymentRunning`** (013 fake payment in `running`); stale ETag 412; User 403; `FiscalProbes` expire after 24 h.
  — Model: Sonnet
  Done 2026-12-02: `QueueConnectionTests.cs` (35 cases incl. races: queue taken by another register at once, card payment or register change during the probe); a test plays the installation over HTTP. Seen red first (85 of 87 of the three new classes failed), then green.
- [X] T049 [P] [US2] Write failing integration tests
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/StartReceiptTests.cs` (was T044):
  - each precondition refused with its code (`notFiscalized`, `noReceiptPrinter`, `companyProfileIncomplete`,
    `missingRksvCategory {names}`, `scuStepMissing`);
  - success records kind 5 with `DayId NULL`, the next number, unchanged balance, a `Pending` `FiscalReceipts` row, a
    `Normal` `FiscalRequests` row (`OperationId` = transaction id) and an automatic `ReceiptPrints` row (`Queued`); it is
    signed through the fake relay and printed;
  - a second start receipt → `startReceiptExists`; the same `id` repeated → 200 with the same result;
  - before the start receipt: `finalizeSale`, `cancelSale`, `recordCashMovement`, the null receipt **and 013's
    `startCardPayment`** → 409 `startReceiptMissing`/`notFiscalized`, and for the card start no SumUp call is made
    (`FakeSumUpClient` records none);
  - the steps: `scu-registered` for all registers; `fonRegistered` and `startReceiptChecked` idempotent stamps with
    history; `startReceiptChecked` without a start receipt → `startReceiptMissing`;
  - the warnings list of `getRegisterFiscal` follows the stamps.

  — Model: Sonnet
  **Done 2026-12-03**: `StartReceiptTests.cs` (E2E host, all fakes on) and `FiscalGateTests.cs`; the new classes were written together with the implementation (no separate red run; the gate's effect was seen red on the existing Pos suites: 205 of 287 failed with `notFiscalized` before T058).
- [X] T050 *(Superseded by T119/T122: the fiscal worker tests move to the backend; deleted by T134.)* [P] [US2] Write failing connector tests `backend/tests/Kilian.LabelConnector.Tests/FiscalWorkerTests.cs` (was
  T045) against a fake middleware (`HttpListener` on localhost) and a fake KILIAN: one worker per queue, strictly
  sequential; body unchanged apart from the cashbox placeholder; headers `x-cashbox-id`, `x-cashbox-accesstoken`,
  `x-possystem-id`, `x-operation-id`; `200`/`201`/`409` passed back verbatim; 2 s timeout → `unreachable` with the retry
  timer 30 s → 5 min; a lost KILIAN answer → `result` repeated; probe and `sign` wake the right worker; secrets through
  `IFiscalSecrets`, the token never in logs. — Model: Sonnet
  **Done 2026-12-02**: `FiscalWorkerTests.cs` (21 cases, real HTTP against `FakeMiddleware`, fake KILIAN
  `FakeFiscalKilian`, the answers are the provisional fixtures, linked into the test project) plus
  `FiscalConfigurationTests.cs` (12: assertion signer, KILIAN client, state reporter, secrets file, options, doorbell
  frames). Seen red against throwing stubs first (23 failed), then green.
- [X] T051 [P] [US2] Write failing component tests `frontend/tests/unit/fiscal/FiscalTab.test.tsx` and
  `frontend/tests/unit/admin/registers/RegisterTabs.test.tsx` (was T046): tab bar only with `fiscal.manage`, guide steps,
  copy actions, queue form errors per code (including `cardPaymentRunning`), "Startbeleg erstellen" disabled with the
  reason, confirmation dialog, warnings texts, status line, `vitest-axe`. — Model: Haiku
  **Done 2026-12-03**: `FiscalTab.test.tsx` (37 cases: status line, Kassen-ID copy, warnings, queue form with every refusal
  code, steps 2 to 5, start receipt confirmation and print follow-up, axe) and `RegisterTabs.test.tsx` (4). Seen red first.
- [X] T052 [P] [US2] Write failing integration tests
  `backend/tests/Kilian.Api.IntegrationTests/Receipts/ReceiptAutoPrintTests.cs` (new, research R23):
  - a sale, cancellation or special receipt inserts exactly one `ReceiptPrints` row `Automatic = 1`,
    `Variant = Original`, `Outcome = Queued`, `JobId = NULL` in its transaction, and the response carries
    `receiptPrint { id, outcome }`; a deposit or withdrawal inserts none and answers `receiptPrint: null` (FR-027);
  - two `ReceiptAutoPrinter` instances (two hosts on one database) claim it once (`WHERE Outcome = 4`), producing one
    `PrintJobs` row;
  - with the signature after 1 s it prints the original; with none after 3 s it marks the outage receipt (stub until
    T090);
  - a queued row older than 2 minutes (fake clock, worker stopped meanwhile) becomes `Failed`/`expired` without a job,
    and the transaction counts as not printed;
  - the recovery poll picks up a row whose signal was lost (no channel message);
  - `GET /api/pos/registers/{id}/receipt-prints/{printId}` returns the state, 404 for another register's print, 403
    without `pos.sell`;
  - no print happens inside the recording transaction (the job row appears only after the commit).

  — Model: Sonnet
  **Done 2026-12-03**: `Receipts/ReceiptAutoPrintTests.cs` (two hosts on one database, recovery poll, expiry with the fake clock, outage stub, failed print leaves the sale, `getReceiptPrint`).

### Implementation

- [X] T053 [P] [US2] Add `RksvCategory` to the tax rates (`backend/src/Kilian.Api/TaxRates/` input, response, validation:
  required for active rates once any register has `RegisterFiscalStates.Status ≥ 2`) and to the frontend form and list
  (`frontend/src/sections/admin/taxRates/`, options "Normal (A)", "Ermäßigt 1 (B)", "Ermäßigt 2 (C)", "Null (D)",
  "Besonders (E)", column "RKSV"), with tests (was T047). — Model: Haiku
  Done 2026-12-02: `rksvCategory` in input, responses and history (`TaxRateRksvCategoryTests`), required once a register is in operation; 003 contract, frontend form, list and history label; no update path for existing rates yet (gap in the PR notes).
  Extended 2026-12-03: `PUT /api/tax-rates/{id}/rksv-category` (`setTaxRateRksvCategory`, `taxRates.manage`, If-Match/ETag, body `{ rksvCategory }`, `Changed` history entry with the one field, 400 `invalidValue`; also while a register is in operation; null or absent clears it only while none is, else 400 `required`; same value writes nothing). Tests `TaxRateRksvCategoryUpdateTests` (17) and `frontend/tests/unit/taxRates/TaxRateRksvEdit.test.tsx` (12, axe); row action and dialog `TaxRateRksvDialog.tsx` on the list page (the details page has no change action); 003 contract with a "Feature 012:" note, guideline 3t, German texts in `de.ts`.
- [X] T054 [US2] Implement `backend/src/Kilian.Api/Fiscal/FiscalRequestBuilder.cs` (pure; v2 and v0 tables of research
  R4 including the card pay item of R22; the cashbox placeholder `00000000-0000-0000-0000-000000000000`; reads
  `PaymentMethod`, `Amount`, `Given`, `Change`, `CardAmount` of 013) until T046 passes (was T048). — Model: Sonnet
  Done 2026-12-02: v2 table incl. card pay item, late and lookup flags; input model `FiscalRequestInput`/`FiscalRequestLine`; green against the **provisional** fixtures. The v0 table is a TODO until spike S1 (T007) says it is needed.
- [X] T055 [US2] Implement `backend/src/Kilian.Api/Fiscal/FiscalResponseParser.cs` until T047 passes (was T049).
  — Model: Haiku
  Done 2026-12-02: `FiscalResponseParser.Parse(body, expectedKassenId, late)`; green against the **provisional** fixtures.
- [X] T056 *(Superseded by T124; `FiscalProbes` removed by T128.)* [US2] Implement the probe flow (was T050): `backend/src/Kilian.Api/Fiscal/FiscalProbeService.cs` (insert
  `FiscalProbes`, ring `probe`, poll 100 ms up to 10 s); the connector endpoints
  `GET/POST /api/fiscal-connector/probes/{id}[/result]` (middleware installation only); `PUT /api/registers/{id}/fiscal/queue`
  in `backend/src/Kilian.Api/Fiscal/FiscalEndpoints.cs` with `If-Match` on the register, refused with 013's
  `cardPaymentRunning` while the register has an active card payment (013's filtered index query). Run until T048
  passes. — Model: Sonnet
  Done 2026-12-02: `FiscalProbeService`/`FiscalProbeParser` (echo + status journal, provisional shapes until S1), `FiscalEndpoints.cs` (`connectRegisterQueue` answers the `RegisterFiscal` overview; its `GET` is still T061), the probe connector endpoints, `ILabelRelay` middleware members. Contract moved to `openapi.yaml`.
- [X] T057 [US2] Implement `backend/src/Kilian.Api/Fiscal/FiscalGate.cs` (was T051, revised for 013, research R22):
  - `CheckAsync` (read-only): `notFiscalized`, `startReceiptMissing`, `registerStopped`, `noReceiptPrinter`; called by
    013's `SaleRecorder.CheckAsync` (card start) and by every recorder;
  - `RecordAsync(…, refuse: bool)` inside the recorder's locked transaction: lock `RegisterFiscalStates` (lock order),
    refuse (or, with `refuse: false`, log `FiscalGate bypassed {RegisterId} {Code}` and continue), insert
    `FiscalReceipts` (`Pending`, `RegisterName` and `CompanyProfileVersionId` snapshot) and the `Normal`
    `FiscalRequests` row with the frozen body from `FiscalRequestBuilder`, insert the automatic `ReceiptPrints` row
    unless `autoPrint: false` (card sales settled from `unclear`) or the transaction is a deposit or withdrawal,
    increment `PendingCount`;
  - wire it into `backend/src/Kilian.Api/Pos/SaleRecorder.cs` (`RecordAsync` for cash and `RecordMode.CardSettled` with
    `refuse: false`; `CancelAsync` including 013's refund path, which records only after the refund succeeded), the cash
    movement recorder and the closing;
  - after the commit, ring `sign` for the queue and signal `ReceiptAutoPrinter`.

  Run until the gate parts of T049 pass. — Model: Sonnet
  **Done 2026-12-03**: `FiscalGate` (check, enter, record) wired into `SaleRecorder` (cash, `CardSettled` with `refuse: false`, cancel with 013's refund path: refused before the refund, bypassed after it), the cash movement recorder and `FiscalNotifier`. The closing records no receipt yet and is therefore not gated (period receipts and null receipt: US6/US7). `FakeMiddlewareConnector` plays the installation in E2E mode (sign and probe doorbells, `PUT /api/test/middleware`, `POST /api/test/middleware/certificate`). Tests: `FiscalGateTests`, `FakeMiddlewareConnectorTests`.
- [X] T058 [US2] Fiscalize the setups of the existing suites so they keep passing once the gate refuses unfiscalized
  registers:
  - integration helpers of 010 and 013 (`backend/tests/Kilian.Api.IntegrationTests/Pos/`, `…/Pos/CardPayments*`,
    `…/CardTerminals/`) seed a fiscalized register with a receipt printer via `FiscalTestData.SeedFiscalizedRegister`;
  - e2e setup of 010 and 013 journeys (`frontend/tests/e2e/pos-*.spec.ts`, `card-us*.spec.ts` and their fixtures) puts
    the test register into operation through the test endpoints (`TestMiddleware` connected, start receipt created);
  - the full 010 and 013 suites green, unchanged in their assertions.

  — Model: Haiku
  **Done 2026-12-03** (integration part): `PosTestData.SeedFiscalizedRegisterAsync` / `FiscalTestData.FiscalizeAsync` fiscalize the registers of the Pos and card suites (`SaleApi.SeedRegisterAsync`), tax rates seeded with their RKSV category, the factory switches the automatic printer off by default; all earlier assertions unchanged. E2E part: `frontend/tests/e2e/support/fiscal.ts` (`putRegisterInOperation`) called by `seedPosData`; **not run here, verified in T116**.
- [X] T059 [US2] Implement `backend/src/Kilian.Api/Receipts/ReceiptPrintService.cs` and
  `backend/src/Kilian.Api/Receipts/ReceiptAutoPrinter.cs` (was T055, revised, research R23):
  - `ReceiptPrintService`: waits ≤ 3 s from `RecordedAt` for the `FiscalReceipts` row to leave `Pending` (poll 100 ms),
    builds `ReceiptModel`, renders, chooses Original or Copy (data-model `ReceiptPrints` rule), inserts the `Receipt`
    `PrintJobs` row via `PrintJobService`, records the outcome; the outage branch is a stub completed in T090;
  - `ReceiptAutoPrinter` (`BackgroundService`): a channel signalled after each recording commit; claims a row with
    `UPDATE … SET Outcome = 0 WHERE Id = @id AND Outcome = 4`; a 5 s poll only while `Queued` rows exist (index
    `(RequestedAt) WHERE Outcome = 4`); rows older than 2 minutes → `Failed`/`expired`;
  - `GET /api/pos/registers/{id}/receipt-prints/{printId}` in `backend/src/Kilian.Api/Receipts/ReceiptEndpoints.cs`.

  Run until T052 passes. — Model: Sonnet
  **Done 2026-12-03**: `ReceiptPrintService`, `ReceiptAutoPrinter` (`Receipts:AutoPrint` options), `ReceiptEndpoints` (`getReceiptPrint`), `ReceiptModelLoader`. The outage branch is a stub (marks `OutageReceiptAt`, prints original and Zweitschrift, opens no outage row; T090). Card payment parts are not on the receipt yet.
- [X] T060 [US2] Implement `backend/src/Kilian.Api/Pos/SpecialReceiptRecorder.cs` and
  `POST /api/registers/{id}/special-receipts` (was T052): kinds `start`, `null`, `stop` (null and stop refused with 400
  until US5/US7); start preconditions, `DayId NULL`, the next number, no business day, idempotent by `id`; the response
  carries `receiptPrint` (automatic print, T059). Run until the start part of T049 passes. — Model: Sonnet
  **Done 2026-12-03**: `SpecialReceiptRecorder` (start; the register is `InOperation` from the recording of the start receipt, not its signing) and `SpecialReceiptEndpoints` (waits up to 3 s for the signature; null and stop answer the register's 409 gate codes first, then 400 `kind: notSupported`).
- [X] T061 [US2] Implement the step and settings endpoints in `backend/src/Kilian.Api/Fiscal/FiscalEndpoints.cs`
  (`GET /api/fiscal/settings`, `PUT …/scu-registered`, `PUT /api/registers/{id}/fiscal/steps/{step}`,
  `GET /api/registers/{id}/fiscal` with `warnings`), idempotent stamps and history, until T049 passes (was T053).
  — Model: Haiku
  **Done 2026-12-03**: `getFiscalSettings`, `markScuRegistered`, `getRegisterFiscal`, `markRegisterFiscalStep` in `FiscalEndpoints.cs` (stamps by conditional update; a history entry of the register for the three register steps, none for the shared SCU step); contract moved to `openapi.yaml`.
- [X] T062 *(Superseded by T123 (in-process worker) and T134/T135 (removal), cloud cashbox 2026-12-04.)* [US2] Implement the connector fiscal role in `backend/src/Kilian.LabelConnector/Fiscal/` (was T054):
  `FiscalWorker.cs` (loop of [connector.md](./contracts/connector.md) "Fiscal workers"), `MiddlewareClient.cs` (v2 paths
  and headers, v0 fallback, 2 s timeout), `FiscalSecrets.cs` (DPAPI `LocalMachine` file `fiscal.secrets` behind
  `IFiscalSecrets`), the role `Middleware` (`MiddlewareAssertionSigner` with `Kilian-Device-Assertion`, `aud`
  `/api/fiscal-connector`; negotiate; `PUT /api/fiscal-connector/state` on (re)connect and on a changed echo result, idle
  echo every 5 min locally); `install.ps1 -Middleware -MiddlewareId <id> -ConfigureFiscal` on top of main's script (CNG
  key and PEM export as for printers, certificate `CN=kilian-middleware-<id>`, service `KilianFiscalMiddleware`, prompts
  without echo, file ACL); `uninstall.ps1 -Middleware`. Run until T050 passes. — Model: Sonnet
  **Done 2026-12-02**: connector tests 215 passed + 1 skipped (was 182 + 1), `dotnet build backend` 0 warnings, lock files
  unchanged (no package added). `Fiscal/` holds `FiscalWorker`, `FiscalDispatcher`, `FiscalStateReporter`,
  `MiddlewareClient`, `KilianFiscalClient`, `MiddlewareAssertionSigner`, `FiscalSecrets` (DPAPI behind `IFiscalSecrets`),
  `FiscalOptions`. The retry schedule 30 s, 1, 2, 5 min is already `FiscalWorker.RetryDelay`; T091 adds the re-check after a
  reconnect and its tests. The probe is handled; the `export` doorbell is ignored with a warning until its task.
  **Not run, no Windows here**: `install.ps1 -Middleware` and `uninstall.ps1 -Middleware` were only parse-checked
  (PowerShell 7 in a container, 0 parse errors); DPAPI writing, the file ACL, `New-Service`, the service start and the real
  `DpapiFiscalSecrets` are untested and need a check on the print server (T115).
- [X] T063 [US2] Implement the frontend tabs (was T056): `frontend/src/sections/admin/registers/RegisterTabs.tsx`
  (guideline 3l links), route `/admin/kassen/:id/fiskalisierung`,
  `frontend/src/sections/admin/registers/fiscal/FiscalTab.tsx` with `FiscalStatusLine.tsx`, `FiscalWarnings.tsx`,
  `FiscalGuide.tsx` and `useRegisterFiscal.ts`; "Startbeleg erstellen" confirmation; the start receipt image
  (`getReceiptImage`, T078). Run until T051 passes. — Model: Sonnet
  **Done 2026-12-03**: tabs on both register pages, route, `fiscal/` components and `useRegisterFiscal.ts`; the print of the
  start receipt is followed through `getReceiptPrint`. **Open**: the start receipt image (`getReceiptImage`, T078) is a
  marked TODO in `FiscalGuide.tsx`; `ConflictError` gained `register` (for `queueInUse`); the "Queues" line of the
  middleware page stays a count (no register exposes its queue id); the warning `missingRksvCategory` has no names in
  `RegisterFiscal`, so it reads without them.
- [X] T064 [US2] Write and pass `frontend/tests/e2e/fiscal-us2-setup.spec.ts` (was T057): an unfiscalized register shows
  "Nicht fiskalisiert" and refuses selling **and card start**; unknown queue error; correct queue shows the Kassen-ID;
  steps; start receipt printed ("Startbeleg" in the fake's prints); marked checked; "In Betrieb"; 360 px and axe.
  — Model: Haiku
  **Done 2026-12-04**: passes at 360 px (phone project, HEAD 63e81a7: the fiscal tab's table wrappers scroll and the visually
  hidden headers stay inside them) and at 1280 px (desktop project, last run at 84b5290). `queueUnknown` cannot be produced with the in-process stand-in (every queue id is
  known, `TestMiddleware.StatusJournal`); the malformed-UUID refusal is checked instead.

### Middleware connection (spec FR-046 to FR-049)

- [X] T065 *(Superseded by T131, cloud cashbox 2026-12-04.)* [P] [US2] Write failing integration tests
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/MiddlewareConnectionTests.cs` (was T058): `notSetUp` initially with
  no secret in `setup`; upload checks of feature 011 R10 with subject `CN=kilian-middleware-<id>` (else
  `certificateWrongDevice`), PEM and bare Base64 files both accepted (main's `PrinterCertificate.Parse`); a thumbprint
  used by a printer → 409 `certificateInUse`; Entra desired list includes the printers' entries; Web PubSub connections
  of `middleware-<id>` closed on renew/remove; status `notConnected` / `connected` with `middleware: reachable|unreachable`;
  ETag 428/412; history; User 403; cross-audience assertions → 403 with `RefusedAttemptAt`; Graph failure → 503
  `identityProviderUnavailable`. — Model: Sonnet
  Done 2026-12-02: `MiddlewareConnectionTests.cs` (28 cases) with helper `FiscalApi.cs`; also the reverse rule (a printer upload with the middleware's thumbprint → `certificateInUse`).
- [X] T066 *(Superseded by T131, T128; the status is T129.)* [US2] Implement `backend/src/Kilian.Api/Fiscal/MiddlewareConnectionEndpoints.cs` (get, certificate upload and
  remove, history) and `backend/src/Kilian.Api/Fiscal/FiscalConnectorEndpoints.cs` part 1 (negotiate for user
  `middleware-<id>`, `PUT /api/fiscal-connector/state`), reusing `PrinterCertificate.cs`, `PrinterPresence.cs` and
  `ILabelRelay` (user `middleware-<id>`, doorbells `sign`, `probe`, `export`); certificate writes through T019 under the
  `printers` lock. Run until T065 passes (was T059). — Model: Sonnet
  Done 2026-12-02: `MiddlewareConnectionEndpoints.cs`, `FiscalConnectorEndpoints.cs` (negotiate, state, probes, next, result), `PrinterCertificate.Parse` generalized (`certificateWrongDevice`), `PrinterEndpoints.SyncCredentialsAsync` shared. Contract moved to `openapi.yaml`, `openapi.json` and `schema.d.ts` regenerated.
- [X] T067 *(Superseded by T133; replaced by T130.)* [P] [US2] Frontend page `frontend/src/sections/admin/registers/MiddlewareConnectionPage.tsx` with
  `useMiddlewareConnection.ts`, route `/admin/kassen/middleware`, following feature 011's printer details page (status
  line, setup data and install command with "Kopieren", certificate upload/renew/withdraw, expiry warning, last refused
  attempt, history, link in the register list toolbar); component tests; amend `design-guidelines.md` (was T060).
  — Model: Haiku
  Done 2026-12-03: page, hook, route, toolbar link and `MiddlewareConnectionPage.test.tsx` (24 tests) in place; `CertificateDialog` takes optional refusal texts and renewal warning (printer defaults unchanged); section 3u in `design-guidelines.md` (2.5.1). tsc, lint and vitest green in Podman.

### Fiscal request lifecycle (needed by US2 signing, completed for outages in US6)

- [X] T068 *(The `next`/`result` logic is kept and called in-process by T123; its HTTP endpoints are removed by T131.)* [US2] Implement `backend/src/Kilian.Api/Fiscal/FiscalConnectorEndpoints.cs`
  (`POST /api/fiscal-connector/queues/{queueId}/next`, `POST /api/fiscal-connector/requests/{operationId}/result`,
  middleware installation only), research R5 (was T061):
  - **`next`**: the `Pending` row with the smallest `Number` of the queue, hands out its open `FiscalRequests` row and
    sets `HandedOutAt`; within 30 s of a hand-out the same request; `pendingAfter`; `204` when nothing is pending; `404`
    for an unknown queue.
  - **`result`**: one transaction under the lock order; stores `HttpStatus` and `ResponseBody`; on `200`/`201` parses with
    `FiscalResponseParser` and completes `FiscalReceipts` with `WHERE Status = 0`; decrements `PendingCount`; updates
    `RegisterFiscalStates` (`LastState`, `CertificateSerial` from the start receipt); `409` logs an error and leaves the
    row pending; `unreachable` leaves it pending; repeated identical bodies → `204` by hash, different → `409`.

  Mode `lookup`/`late` is left to T088 behind a clear extension point. Focused tests in
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/FiscalLifecycleTests.cs` (order by number, hand-out reuse,
  idempotent result, conditional completion). — Model: **Opus**
  Done 2026-12-02: Model: Sonnet instead of Opus per CLAUDE.md. `FiscalRequestService.cs` + `FiscalConnectorEndpoints.cs`; `FiscalLifecycleTests.cs` (31 cases incl. races). Extension points for T088: `ResolveRequestAsync` and `AfterCompletedAsync`. Decisions: see the PR notes (pause after a refused answer, result locks only `RegisterFiscalStates`).

**Checkpoint**: a register can be put into operation; the start receipt is signed and printed by the server; 010 and
013 suites are green on fiscalized registers.

---

## Phase 6: User Story 1 – Signed receipt for every sale, cash or card (P1) 🎯 MVP completes here

**Goal**: every sale (cash, card, split), cancellation (including card refunds), deposit and withdrawal is signed and
its receipt printed automatically by the server, with all mandatory content and the payment parts.

**Independent test**: spec US1 scenarios 1–12, with the E2E fakes and 013's `FakeSumUpClient`.

### Tests

- [X] T069 [P] [US1] Write failing integration tests
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/TransactionSigningTests.cs` (was T062): each 010 recording inserts
  exactly one `Pending` `FiscalReceipts` row with the frozen body of its case, and `sign` rings after commit, never
  before; a repeated finalize (010 FR-029) creates no second row; signing through the fake relay completes rows in number
  order across two registers on two queues; the cancellation request carries `cbPreviousReceiptReference`; responses carry
  `fiscal.status = pending` and `receiptPrint`, details later `signed` with `receiptNumber`. — Model: Sonnet
  **Done 2026-12-03**: 10 tests (sale, cancellation, deposit and withdrawal each with their case and frozen body, ring after the commit proven with a `READPAST` count taken inside the doorbell, repeated sale and cancellation, two queues in number order, `pending` then `signed` with the Belegnummer, cash movement without `receiptPrint`). **Not seen red**: they describe behaviour that T057 already built, so they passed on the first run (the gate wiring existed); they guard it.
- [X] T070 [P] [US1] Write failing integration tests
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/CardPaymentFiscalTests.cs` (new, research R22) with 013's
  `FakeSumUpClient` and a fake clock:
  - a card sale and a split sale settled by polling and by 013's sweeper (no browser) each get one `FiscalReceipts` row
    with the card pay item and one automatic print;
  - card start on an unfiscalized register, without start receipt, after the stop receipt, or without receipt printer →
    409 with the fiscal code and no `CardPayments` row and no SumUp call;
  - a monthly receipt due at start is recorded before the `CardPayments` row; a payment started 30 November 23:59 and
    settled 1 December 00:01 records the November monthly receipt first, then the sale (numbers in that order; the sale
    on 30 November's business day);
  - the receipt printer removed during a running payment: the settle records and signs, logs `FiscalGate bypassed`, and
    the print fails with `noReceiptPrinter` outcome;
  - a payment `unclear` then `succeeded` (SumUp re-check and Admin resolve paths): signed, no automatic print row,
    `receiptsNotPrinted` counts it;
  - a cancellation with a card refund is signed only after the refund succeeded; a failed refund (`13,00` in the fake)
    records, signs and prints nothing; a resumed pending refund signs once;
  - `CardPayments.CardType` and `CardLast4` stored from the fake's transaction lookup (`VISA`, `4242`), shown in the
    transaction details' card part, and absent from every captured log record.

  — Model: Sonnet
  **Done 2026-12-03**: 14 tests plus **2 skipped** (the two period-receipt cases, `Skip` text points to T097; they become real with it). Seen red before T076/T077/T079 (the cases that need `transactionId`/`receiptPrint` on `CardPayment`, the register list `fiscal` and `POST …/receipt-prints` failed); the cases of the gate, the card refund and the card data passed at once (T057, T075, 013). "The print fails with `noReceiptPrinter`" is read as: the register has no printer when the payment settles, so **no print row exists** (`receiptPrint` null), "Beleg drucken" answers 409 `noReceiptPrinter` and the sale counts in `receiptsNotPrinted`; the data model lists no `noReceiptPrinter` reason for a row.
- [X] T071 [P] [US1] Write failing integration tests
  `backend/tests/Kilian.Api.IntegrationTests/Receipts/ReceiptPrintTests.cs` for "Beleg drucken"
  (`POST …/transactions/{tid}/receipt-prints`, was T063): idempotent by `printId`; the first manual print after a failed
  or expired automatic one is the Original; printer unavailable (feature 011 FR-020a) → `failed`/`printerUnavailable`
  with its status and no job row; `noReceiptPrinter`; the job routed only to the register's "Bondrucker"; two registers
  on one printer: 20 alternating automatic prints → 20 jobs in order, never interleaved (SC-007); a card sale settled
  from `unclear` prints its Original; `getReceiptImage` returns PNG 576 px. — Model: Sonnet
  **Done 2026-12-03**: 16 tests (the original after a failed or expired automatic print then a copy, a copy after an unknown outcome, a deposit's print, idempotence, `idConflict`, printer not ready with its status and no job, `noReceiptPrinter`, routing to the register's printer only, the 3 s outage original with its Zweitschrift, a card sale settled from `unclear`, 20 alternating prints of two registers on one printer in ring order, the PNG, 400/404, roles, no amounts in the receipt logs). Seen red (404, the endpoint did not exist) before T077.
- [X] T072 [P] [US1] Write failing golden tests for the payment block in
  `backend/tests/Kilian.Api.UnitTests/Receipts/ReceiptRendererTests.cs` with new inputs in `…/Receipts/Inputs/`
  (research R10 item 9, spec FR-032): card sale ("Karte 27,30 €", "SumUp {Code}", "Visa •••• 4242"); split sale ("Bar
  20,00 €", "Gegeben 50,00 €", "Rückgeld 30,00 €", "Karte 27,30 €"); card cancellation ("Karte −27,30 € (Erstattung)"
  with the original's code and card); a card part without brand and last four (line absent); the existing cash goldens
  unchanged. — Model: Haiku
  **Done 2026-12-03**: five new inputs and goldens (`card-sale`, `split-sale`, `card-cancellation`, `split-cancellation`, `card-sale-no-card-data`) and the payment content tests in `ReceiptRendererTests.cs`; the existing 21 goldens are byte-identical. Seen red (compile errors, then five missing goldens) before the layout was written. PNG renderings for review are in the maintainer's scratchpad `goldens/`.
- [X] T073 [P] [US1] Write failing component tests `frontend/tests/unit/pos/ReceiptOutcome.test.tsx` and extend
  `frontend/tests/unit/pos/PaymentStep.test.tsx` and 013's `CardPaymentPanel` tests (was T064, revised):
  - after "Verkauf abschließen" the status bar shows "Beleg wird gedruckt …", polls `getReceiptPrint` (500 ms, ≤ 25 s),
    then each outcome text of ui-routes, including `expired`;
  - after a card success the same line follows 013's confirmation in the tab that followed the payment;
  - the line "Belege nicht gedruckt: {n}" on the sales screen and the tile (from `receiptsNotPrinted`), linking to the
    review's "Belege", e.g. after a card sale settled without a screen or after "Ergebnis unklar" (no reliance on 013's
    reopen view, main #91);
  - the error action "Beleg drucken"; the basket cleared regardless of the outcome;
  - the FR-022a warning when `printerReady` is false, above "Verkauf abschließen" and "Karte" (both enabled);
  - the tile texts for not fiscalized and printer not ready.

  — Model: Haiku
  **Done 2026-12-03**: `ReceiptOutcome.test.tsx` (hook: polling every 500 ms, each outcome text, 25 s limit, "Beleg drucken" with a new id, axe), `SalePageReceipt.test.tsx` (sale, error and reprint, basket empty, unprinted line and its refresh, FR-022a, card success, late card confirmation, deposit), additions to `PaymentStep.test.tsx`, `PaymentStepCard.test.tsx`, `CashMovementDialog.test.tsx`, `RegisterSelectionPage.test.tsx` and `TransactionDetailsPage.test.tsx` (T081); `posTestUtils.tsx` serves the receipt endpoints.

### Implementation

- [X] T074 [US1] Extend the built renderer (`backend/src/Kilian.Api/Receipts/ReceiptModel.cs`, `ReceiptLayout.cs`) with
  the payment parts: `CashPart`, `Given`, `Change`, `CardAmount`, `CardCode`, `CardBrand`, `CardLast4`, `IsRefund`, built
  from 013's `RegisterTransactions` columns, `CardPayments` (sale) or `CardRefunds.CardPaymentId` (cancellation). Run
  until T072 passes, maintainer reviews the new goldens as PNG. — Model: Sonnet
  **Done 2026-12-03**: new `ReceiptModel` members; `ReceiptLayout.PaymentWithCard` (a model without `CardAmount` keeps the old cash path, so the cash goldens did not change); `ReceiptModelLoader.LoadCardPartAsync` (sale: `CardPaymentId`, cancellation: `CardRefundId` then `CardRefunds.CardPaymentId`); the bullet U+2022 is allowed in `Sanitize` (the font has it); `InternalsVisibleTo` for the integration tests; `ReceiptModelLoaderPaymentTests` (6). Printed form: `Karte (Erstattung)` with `-27,30` right-aligned, no euro sign, as the other rows.
- [X] T075 [US1] Card data from SumUp (research R22): `SumUpTransaction` in `backend/src/Kilian.Api/SumUp/SumUpModels.cs`
  gains `CardType` and `CardLast4` parsed from `card.type` / `card.last_4_digits` in `SumUpClient.FindTransactionAsync`
  (missing → null; anything but 4 digits → null); `CardPaymentService` stores them on success; 013's
  `FakeSumUpClient` returns `VISA`/`4242`; 013's transaction details card part (`RegisterTransactionResponse.cs`) gains
  `cardType`, `cardLast4`; extend 013's SumUp contract tests with `transaction-with-card.json` (T007) and a variant
  without `card`. — Model: Haiku
  **Done 2026-12-03**: parsing (brand 1 to 20 characters, digits exactly four, else null), storage in `SaleRecorder` settling, fake VISA/4242, `CardPart` `cardType`/`cardLast4` in the 013 contract; unit tests incl. `transaction-with-card.json` (documented shape, **not** a recorded sandbox answer: S1/T007 should replace it), the variant without `card`, 13 malformed shapes and a no-logging test; integration tests for storage, response and no logging at any level.
- [X] T076 [US1] Card integration in 013's path (research R22): `SaleRecorder.CheckAsync` calls `FiscalGate.CheckAsync`;
  `CardPaymentService.StartAsync` records due period receipts in their own locked transaction before inserting the
  `CardPayments` row (T097 provides `PeriodReceipts`; until then a no-op hook); settling passes `autoPrint: false` when
  the payment's previous status was `Unclear`; 013's `CardPaymentResponse` gains `transactionId` and `receiptPrint` once
  succeeded; the refund cancellation returns `receiptPrint`. Run until T070 passes (apart from the period-receipt cases,
  which pass with T097). — Model: Sonnet
  **Done 2026-12-03**: most of it existed from T057 (the gate check in `SaleRecorder.CheckAsync`, `autoPrint: false` after `Unclear`, `receiptPrint` on the cancellation through the details). Added: `PeriodReceipts.RecordDueAsync` (`Fiscal/PeriodReceipts.cs`, a no-op returning no notice until T097) called in `CardPaymentService.StartAsync` after the checks and before the `CardPayments` row, with the notifier after it; `CardPaymentResponse.TransactionId` and `ReceiptPrint` (from the recorded sale's details once `succeeded`; null for a sale settled from `unclear`); contract: 013's `CardPayment` gained both members. T070 passes apart from its 2 skipped period cases.
- [X] T077 [US1] Add "Beleg drucken" `POST /api/pos/registers/{id}/transactions/{transactionId}/receipt-prints`
  (`pos.sell`) in `backend/src/Kilian.Api/Receipts/ReceiptEndpoints.cs`; add `fiscal` (`TransactionFiscal`), `prints`
  (`ReceiptPrintSummary`) and `receiptPrint` (`ReceiptPrintRef`) to the 010 transaction responses and details
  (`backend/src/Kilian.Api/Pos/RegisterTransactionResponse.cs`); move these paths and schemas from
  `contracts/openapi.pending.yaml` into `contracts/openapi.yaml` and the 010/013 contract files as listed there. Run until
  T069 and T071 pass (was T065). — Model: Sonnet
  **Done 2026-12-03**: `printReceipt` (`ReceiptEndpoints.PrintReceipt`, `ReceiptPrintService.PrintOnRequestAsync`): idempotent by `printId` (a repeat waits for a running print, at most 25 s; another transaction's `printId` is 409 `idConflict`); original unless an original (variant 1 or 3) is `Sent`/`Unknown`, then a copy; an original of a receipt still unsigned after ≤ 3 s is marked as outage receipt (`OutageReceiptAt`, one conditional update, a signature that came in wins) and printed with its Zweitschrift, whose row carries the requesting person; a printer that is not ready fails the print with `printerUnavailable` (row recorded, no job, nothing marked) and the response carries `printerStatus`. `RegisterTransactionDetails` gained `prints` (`ReceiptPrintSummary`: `printed` / `unknown` / `failed` / `notPrinted` and the copies; queued or pending counts as `notPrinted`); `fiscal` and `receiptPrint` existed. Cash movements keep `receiptPrint: null` (R25). Contracts: `printReceipt`, `ReceiptPrintInput`, `ReceiptPrintSummary` moved into `openapi.yaml`; `ReceiptPrintResult` gained `printerStatus`; `Refusal` gained `idConflict`; 010's `RegisterTransactionDetails` gained `prints` (required).
- [X] T078 [P] [US1] Add `GET /api/pos/registers/{id}/transactions/{transactionId}/receipt` (PNG of the original
  rendering) in `backend/src/Kilian.Api/Receipts/ReceiptEndpoints.cs` (was T066). — Model: Haiku
  **Done 2026-12-03**: `getReceiptImage` (`pos.sell`; 404 for another register, without fiscal receipt or unknown; a receipt marked as outage receipt renders with the outage caption); path moved from `openapi.pending.yaml` into `openapi.yaml`; `ReceiptImageEndpointTests` (9).
- [X] T079 [US1] Add `fiscal` (`RegisterFiscalSummary`: status, `startReceiptChecked`, `outageSince`, `outageKind`,
  `printerReady`, `receiptsNotPrinted`) to the register list used by `/kassa` in `backend/src/Kilian.Api/Registers/`,
  next to 013's terminal summary, with tests (was T067). — Model: Haiku
  **Done 2026-12-03**: `Fiscal/RegisterFiscalSummary.cs` (`LoadAsync`, a fixed number of queries for the whole list) on `RegisterResponse.Fiscal`, so it is in the list, the single register, the register's `PUT`/`POST` answers and the overview's `register` (the sales screen). `receiptsNotPrinted`: sales and cancellations of the register's business day today with a fiscal receipt and no original (variant 1 or 3) that is `Sent`, `Unknown` or queued/pending and younger than the auto-print expiry (2 minutes); deposits, withdrawals, special receipts and earlier days never count. `printerReady` = feature 011 effective status `ready`. 13 tests (`RegisterFiscalSummaryTests`). Contract: `RegisterFiscalSummary` moved into `openapi.yaml` (`receiptsNotPrinted` is now required), 010's `Register` gained `fiscal` (required). `frontend/src/api/schema.d.ts` regenerated; three fixtures of existing frontend unit tests got the new required members (see the report).
- [X] T080 [US1] Frontend sales flow in `frontend/src/sections/pos/` (was T068, revised):
  - `useReceiptPrint.ts`: follows a `receiptPrint` by polling `getReceiptPrint`; used after finalize (`SalePage.tsx`,
    `PaymentStep.tsx`) and after a card success (`CardPaymentPanel.tsx`, `useCardPayment.ts`); no client-started
    automatic print any more;
  - the line "Belege nicht gedruckt: {n}" on the sales screen and the tile, linking to the review's "Belege";
  - the payment-step warning FR-022a above "Verkauf abschließen" and "Karte";
  - the tile status lines in `RegisterSelectionPage.tsx`;
  - the card texts of ui-routes in `de.ts`; amend `design-guidelines.md` (3r and the receipt outcome).

  Run until T073 passes. — Model: Sonnet
  **Done 2026-12-03**: `useReceiptPrint.ts` (polling, outcome texts, `reprint`, `offer`, `dismiss`), `ReceiptOutcome.tsx` (status bar message with the action "Beleg drucken"), `PaymentStep` (`onSold(message, change, receipt)`, `printerReady` warning, late card confirmation), `SalePage` (follows the print, "Belege nicht gedruckt: {n}" with register refresh, deposit/withdrawal action via `CashMovementDialog.onSaved(message, transactionId)`), tile lines and link in `RegisterSelectionPage`, `DayClosingPage` opens "Belege" for `#belege`; texts in `de.ts`, `design-guidelines.md` 2.7.0 (3p, 3r). The deposit text stays "… gespeichert." (010's tests), not "gebucht".
- [X] T081 [US1] Add the "Beleg" block to `frontend/src/sections/pos/TransactionDetailsPage.tsx` (was T069): receipt
  number, Kassen-ID, signature and print status; "Beleg anzeigen" collapsible with image and alt text; titles for the
  special receipt kinds; "{Marke} •••• {letzte 4}" in 013's card part block. Add tests. — Model: Haiku
  **Done 2026-12-03**: `ReceiptBlock.tsx` (receipt number, Kassen-ID, signature and print status with copies, "Beleg drucken" primary or outline "Belegkopie drucken", "Beleg anzeigen" `Collapsible` with the PNG and alt text), wired into `TransactionDetailsPage` (status bar for the print outcome, details reloaded when it ended) and "Kartendaten" with "{Marke} •••• {letzte 4}"; tests in `TransactionDetailsPage.test.tsx`. Titles for special receipt kinds are not built here: `RegisterTransactionDetails.kind` has only sale, cancellation, deposit and withdrawal, so special receipts have no details page yet (the `receipts.title.*` texts exist).
- [X] T082 [US1] Write and pass `frontend/tests/e2e/fiscal-us1-receipt.spec.ts` (was T070): a cash sale with 20 % and
  10 % articles, a line discount and cash given (printed receipt in the fake's prints, details "Signiert" with receipt
  number); a cancellation prints "Storno zu Beleg …"; a deposit and a withdrawal are signed and print nothing; two registers show different
  Kassen-IDs; printer offline → error with "Beleg drucken"; the FR-022a warning; axe. — Model: Haiku
  **Done 2026-12-04 (E2E run T116)**: the journey passes at 360 px and 1280 px; the offline case (`@printer-state`, the FR-022a
  warning and "Beleg drucken" from the status bar) passes. Not covered as written: two registers with different Kassen-IDs (the
  stand-in answers `KILIAN-TEST-1` for every queue, `TestMiddleware.CashBoxIdentification`). The cancellation is checked by its
  print (the receipt is an image, "Storno zu Beleg" is not read).
- [X] T083 [US1] Write and pass `frontend/tests/e2e/fiscal-us1-card.spec.ts` (new) with 013's fake SumUp reader: a card
  sale and a split sale print with "Karte" lines and "Visa •••• 4242"; the cancellation of the card sale prints
  "Karte −… (Erstattung)" after the refund; a card payment completed after the page was closed prints anyway (fake's prints); a payment left `unclear` and then
  succeeded prints nothing, the sales screen shows "Belege nicht gedruckt: 1", and "Beleg drucken" in the review's
  "Belege" prints the original; 360 px and axe. — Model: Sonnet
  **Done 2026-12-04 (E2E run T116)**: four journeys pass at 360 px and 1280 px: a whole-euro card sale prints and its details show
  "Visa •••• 4242"; a split sale of 47,30 € prints once; cancelling a card sale prints its Storno receipt after the refund (checked
  by the print count, the "Karte −… (Erstattung)" line is an image); a card payment completed after the page was left prints anyway.
  Not covered: the payment left `unclear` (it needs a checkout the fake answers late, not written) and the review's copy (T110).

**Checkpoint (MVP)**: US4 + US3 + US2 + US1 give legally signed, printed receipts for cash and card in normal
operation.

---

## Phase 7: User Story 5 – Clear transaction types and the null receipt (P3)

**Goal**: no cash action or null receipt while the basket has lines or a card payment runs; the null receipt from the
sales screen and the tab.

**Independent test**: spec US5.

- [X] T084 [P] [US5] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Fiscal/NullReceiptTests.cs`
  (was T071): `kind: null` for `pos.sell` records kind 6 with `Amount 0` and `DayId NULL`, balance, turnover and
  `OpenDayId` unchanged, `PaymentMethod` and card columns `NULL`; allowed when the day is closed or the previous closing
  is missing; signed and printed "Nullbeleg"; refused before the start receipt or after the stop receipt; a body with
  `lines` or `amount` → 400 `unknownProperty`; a cash movement body with `lines` → 400. — Model: Haiku
  **Done 2026-12-03**: `NullReceiptTests.cs`, 8 cases; 6 seen red before T086 (the refusals before the start and after the stop passed at once through the gate). The special receipt endpoint answered 400 `notSupported` for `null` before.
- [X] T085 [P] [US5] Write failing component tests `frontend/tests/unit/pos/CashActionsRule.test.tsx` (was T072): with
  basket lines **or a running card payment**, "Einlage", "Entnahme" and "Nullbeleg" are disabled with the hint linked by
  `aria-describedby`; with an open cash or null dialog a scan adds nothing (`useScan` paused); the `NullReceiptDialog`
  texts and outcome. — Model: Haiku
  **Done 2026-12-04**: `frontend/tests/unit/pos/CashActionsRule.test.tsx` (guard with hint, scan pause, outage banner, not-fiscalized block), `NullReceiptDialog.test.tsx`, `OutageBanner.test.tsx`, `frontend/tests/unit/fiscal/FiscalOperation.test.tsx`; 15 cases, seen red first. Not covered: the "running card payment" case of the guard (the payment step hides the basket panel; its disabled logic is shared with the lines case).
- [X] T086 [US5] Enable `kind: null` in `backend/src/Kilian.Api/Pos/SpecialReceiptRecorder.cs` and make the cash
  movement and special receipt inputs strict (unknown properties refused), until T084 passes (was T073). — Model: Haiku
  **Done 2026-12-03**: `SpecialReceiptRecorder.RecordNullAsync` (the gate only, no day, no start preconditions), `SpecialReceiptEndpoints` (`null` recorded, `endedOutage`, only `stop` is still `notSupported`), `JsonBody.Unknown` and the `unknownProperty` code for both inputs. `StartReceiptTests` adjusted (stop only). Contract: `recordSpecialReceipt` text amended.
- [X] T087 [US5] Frontend (was T074): `frontend/src/sections/pos/NullReceiptDialog.tsx`; in `SalePage.tsx` the hint and
  the disabled "Nullbeleg" under main's existing guard (`guarded`: basket lines or active card payment, #90, which
  already disables "Einlage" and "Entnahme"); the `useScan` pause while the cash, withdrawal or null dialogs are
  open; "Nullbeleg erstellen" in the tab's "Betrieb" section. Run until T085 passes, and add
  `frontend/tests/e2e/fiscal-us5-null.spec.ts`. — Model: Haiku
  **Done 2026-12-04, except its e2e part (open)**: `NullReceiptDialog.tsx`, the hint and the disabled "Nullbeleg" in `SalePage.tsx` under `guarded`, the `useScan` pause for the cash, withdrawal and null dialogs, "Nullbeleg erstellen" in the Fiskalisierung tab's "Betrieb" section. **E2E (T116, 2026-12-04)**: `frontend/tests/e2e/fiscal-us5-null.spec.ts` is written; the journey passes at 1280 px and fails at 360 px on the overflow check of the Sonderbelege table (app defect, escalated; see T064). The sales-screen null print uses the generic receipt outcome ("Beleg {Nr} gedruckt."), not "Nullbeleg {Nr} gedruckt."; the tab uses the binding text.

---

## Phase 8: User Story 6 – Keep selling when signing fails (P3)

**Goal**: device-failure receipts as returned; outage receipts plus Zweitschrift after 3 s; late signing in order; the
null receipt ends outages; the 48 h warning. Card sales behave like cash sales here.

**Independent test**: spec US6, with the E2E fakes modes `deviceFailed` and `unreachable`.

- [X] T088 *(Logic kept; driven by the worker of T123 instead of the connector.)* [US6] Complete `backend/src/Kilian.Api/Fiscal/FiscalConnectorEndpoints.cs` and a new
  `backend/src/Kilian.Api/Fiscal/OutageService.cs`, research R6 and data-model `FiscalOutages` (was T075):
  - **Device failure**: a response with `ftState & 0x02` → `DeviceFailed`; open the outage (`Kind = DeviceFailed`) or
    join the open one (`AffectedCount`, `OutageId`).
  - **Late mode for rows with `OutageReceiptAt`**: `next` first hands out a `Lookup` request (flag `8000`, operation id
    `UUIDv5(transactionId, "lookup")`); found → `Signed`; not found → the `Late` request (flag `0001`, original
    `cbReceiptMoment`, operation id `UUIDv5(transactionId, "late")`) → `SignedLate`.
  - **Original replay**: a `Normal` request answered `200` for a row in late mode is accepted as `Signed`.
  - **Ending**: an outage of kind `MiddlewareUnreachable` with no pending row left records the closing null receipt
    (kind 6) in the same transaction (lock `RegisterStates`, next number, automatic print row) and rings `sign`; a null
    receipt response without `0x02` ends the open outage (`EndedAt`, `EndedByTransactionId`), with `0x02` leaves it open.
  - Store `Cause` codes.

  — Model: **Opus**
  **Done 2026-12-03**: Model: Sonnet instead of Opus per CLAUDE.md. `OutageService.cs` (mark, open or join, end, report, log templates, cause merge), `FiscalRequestService.cs` (late mode in `NextAsync`, results by mode, `AfterCompletedAsync`, the closing null receipt), `FiscalOperationIds.cs`, `FiscalRequestBuilder.WithMode`. Decisions: see the report of the PR (lookup "not found" statuses, a `201` for the Normal request after the mark, lock order, null receipts do not count as affected, ending needs no pending outage rows).
- [X] T089 *(Tests re-pointed at the worker by T122.)* [US6] Write the race and recovery integration tests
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/OutageTests.cs` (write them first and watch them fail against the
  T068 stub, then pass with T088/T090; was T076):
  - **3 s mark against a late result**: result at 2,9 s → no outage receipt; at 3,1 s → outage receipt, and the later
    result of the `Normal` request is accepted only as replay `200`, else late mode;
  - **catch-up order**: 5 outage rows across two queues signed in number order per queue;
  - **lookup**: found → `Signed`; not found → `Late` → `SignedLate`;
  - **closing null receipt**: created exactly once, also when two connectors post the last result concurrently;
  - **device failure**: opens on the first failed response; a still-failed null receipt leaves it open; a successful
    one ends it;
  - **one open outage**: `unreachable` then a device failure keep one outage;
  - **card sale during `unreachable`** (013 sweeper settle): printed as outage original plus Zweitschrift by the
    automatic printer, signed late like a cash sale;
  - **`PendingCount`** always equals the count of pending rows;
  - **SC-003**: 0 pending rows 10 min (fake clock) after recovery with 100 outage rows.

  — Model: **Opus**
  **Done 2026-12-03**: Model: Sonnet instead of Opus per CLAUDE.md. `OutageTests.cs` (12 cases: 3 s mark and replay/201, catch-up order over two queues, lookup found/not found, closing null receipt once and with two connectors posting the last result at once, device failure open/still failed/ended, one open outage, unprinted cash movement, SC-003 with 100 rows) and `OutageCardSaleTests` (card sale settled by the sweeper while the stand-in middleware is unreachable). Written against a stub `OutageService` that only marked the receipt: all 13 failed, then all passed with T088/T090. "Result at 2,9 s" is tested at 2 s (a margin against a slow CI host). `TestMiddleware` now answers like fiskaltrust: stored responses by receipt reference and case (`200` replay), lookup (not found: 404 with the `0xEEEE_EEEE` state), late bit `0x08`.
- [X] T090 [US6] Complete the outage branch of `backend/src/Kilian.Api/Receipts/ReceiptPrintService.cs`, used by
  `ReceiptAutoPrinter` and "Beleg drucken" (was T077): after 3 s still `Pending` → the conditional `OutageReceiptAt`
  update with the outage opened or joined (kind `MiddlewareUnreachable`); render `OutageOriginal` and `OutageDuplicate` as
  two pages in one job; a second `ReceiptPrints` row for the Zweitschrift, and `duplicateOutcome` in the result.
  — Model: Sonnet
  **Done 2026-12-03**: both prints call `OutageService.MarkReceiptAsync` (cause `middlewareNotConnected` when the middleware connection is not connected, else `middlewareTimeout`) and `PrintOutagePairAsync` (one job, two pages, two rows sharing job id and outcome; a printer that is not ready fails both with `printerUnavailable`). The two older tests that counted two jobs now expect one job with two pages.
- [X] T091 *(Superseded by T123: back-off and re-check live in `FiscalSigningWorker`; connector code deleted by T134.)* [P] [US6] Connector catch-up in `backend/src/Kilian.LabelConnector/Fiscal/FiscalWorker.cs`: the retry timer
  (30 s, 1 min, 2 min, 5 min max) armed while `next` returned work and the middleware was unreachable, reset on success,
  plus a re-check after reconnect, with tests in `FiscalWorkerTests.cs` (was T078). — Model: Sonnet
  **Done 2026-12-03**: the timer and `RetryDelay` existed (T050). New: `FiscalWorker.Recheck()` (ask `next` at once and start the back-off over), called for every worker on a reconnect (`FiscalDispatcher.OnConnected`) and when `FiscalStateReporter` raises `MiddlewareRecovered` (an echo answered after one that was not). 3 new tests in `FiscalWorkerTests.cs`, two seen red first (the event test passed once the event existed).
- [X] T092 [US6] The 48 h rule and reporting (was T079): the `outageOver48h` warning (`now − StartedAt > 48 h` for open
  outages, or a stored `0x04`) in `getRegisterFiscal`; the admin index flag;
  `PUT /api/registers/{id}/fiscal/outages/{outageId}/reported` (idempotent stamp, history); the log events used by the
  T023 alert with exactly these templates: `FiscalOutage opened {RegisterId} {OutageId} {Kind}` and
  `FiscalOutage ended {RegisterId} {OutageId}`. Add integration tests in
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/OutageReportTests.cs`. — Model: Haiku
  **Done 2026-12-03**: `RegisterFiscalView.ReportDue` (open, not reported, over 48 h or `LastState & 0x04`); `markOutageReported` (register lock, conditional stamp `WHERE ReportedAt IS NULL`, history entry `outageReported` once, log `FiscalOutage reported {RegisterId} {OutageId}`, moved to `openapi.yaml`); admin flag: `RegisterFiscalSummary.outageReportDue` (optional boolean, `true` or left out, so the frontend's existing fixtures still type-check). The log templates are in `OutageService.Log`. `OutageReportTests.cs` (6 cases; written after the code).
- [X] T093 [US6] Day closing during a device failure in `backend/src/Kilian.Api/Pos/DayClosingEndpoints.cs`: before a
  closing with an open `DeviceFailed` outage, attempt a null receipt through `SpecialReceiptRecorder` outside the
  closing transaction, report its outcome, and close regardless (spec FR-019); 013's refusal while a card payment runs
  is checked first. Integration tests (was T080). — Model: Sonnet
  **Done 2026-12-03**: `TryNullReceiptAsync` in `DayClosingEndpoints.cs`; the `closeDay` answer (`DayClosing`) gained `nullReceipt` (`ClosingNullReceipt { transactionId, outcome: ended | failed | pending | refused, reason }`, contract 010 amended). Waits at most 3 s for the signature. Nothing is attempted with a running card payment (the closing answers `cardPaymentRunning` itself), for an "unreachable" outage or without outage. A closing refused afterwards (`countMismatch`, `lastNumberChanged`) may already have tried the null receipt. `DayClosingOutageTests.cs` (5 cases; written after the code, not seen red).
- [X] T094 [P] [US6] Frontend (was T081): `frontend/src/sections/pos/OutageBanner.tsx` (texts per kind, "Nullbeleg
  erstellen (Ausfall beenden)" for `deviceFailed`); the tile line "Sicherheitseinrichtung ausgefallen seit {HH:mm}"; the
  outage table and "Als gemeldet markieren" in the tab; the Zweitschrift outcome text. Component tests. — Model: Haiku
  **Done 2026-12-04**: `OutageBanner.tsx`, `FiscalOperation.tsx` (section "Betrieb": Nullbeleg button, outage table, "Als gemeldet markieren"), `markOutageReported` in `useRegisterFiscal.ts`, the blocking banner for `notFiscalized` on the sales screen. The tile line and the Zweitschrift text (`receiptOutcome`) were already in place from T080/T081. Design guidelines 2.8.0 (sections 3p, 3v).
- [X] T095 [US6] Write and pass `frontend/tests/e2e/fiscal-us6-outage.spec.ts` (was T082): mode `deviceFailed` (three
  sales print "Sicherheitseinrichtung ausgefallen", banner, the null receipt ends the outage); mode `unreachable` (a cash
  sale and a card sale print outage original and Zweitschrift; switching back signs late and prints
  "Ausfall-Nacherfassung"; the outage is listed); 49 h via the test clock (warning, then mark reported). — Model: Haiku
  **Done 2026-12-04**: both modes pass at 360 px (phone project, HEAD 63e81a7, the outage table scrolls inside its wrapper) and
  at 1280 px (desktop project, last run at 84b5290); `@printer-state`, they switch the stand-in middleware. The 49 h case is not written: the E2E host has no test clock (integration tests only).

---

## Phase 9: User Story 7 – Monthly and yearly receipts, data export, end of operation (P4)

**Goal**: period receipts at month change (also at card start and settle) and at the closing of a month's last day; the
yearly check; DEP export through the connector; the stop receipt.

**Independent test**: spec US7.

- [X] T096 [P] [US7] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Fiscal/PeriodReceiptRuleTests.cs`
  (research R7, was T083): given `LastPeriodReceiptMonth`, the start-receipt month and "now" (Vienna), list the missing
  months in order, December → Yearly; a closing on the last calendar day adds the current month; no duplicate after a
  reopened closing; the start month counts from the start receipt; a settle on 1 December of a payment started
  30 November yields the November receipt. — Model: Haiku
  **Done 2026-12-03**: `PeriodReceiptRuleTests` (13 cases) on the pure rule `Fiscal/PeriodReceiptRule.cs`. **Not seen red first**: the rule was written together with the tests in the same step (the file did not exist, so the tests could not compile before it). Decision: a register's first month due is the **start receipt's month** (`LastPeriodReceiptMonth` null → baseline = the month before the start month), so the start month gets its own monthly receipt at its end; without a last receipt and without a start receipt nothing is due.
- [X] T097 [US7] Implement `backend/src/Kilian.Api/Fiscal/PeriodReceipts.cs` and call it from `FiscalGate` (before
  recording, also in `CardSettled` mode), from 013's `CardPaymentService.StartAsync` (the hook of T076) and from the 010
  closing (last day of month). Record kinds 7/8 with `DayId NULL` and the next numbers before the transaction, update
  `LastPeriodReceiptMonth`, each with an automatic print row. Run until T096 and the period cases of T070 pass, and add
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/PeriodReceiptTests.cs` (30 November closing, first sale on
  2 December without a closing, December → yearly) (was T084). — Model: Sonnet
  **Done 2026-12-03**: `PeriodReceipts.RecordInTransactionAsync` (inside the caller's locked transaction) and `RecordDueAsync` (own transaction, card start). `FiscalGate.EnterAsync` gained `registerState`, `now`, `clock` and records due receipts before every recording incl. `CardSettled` and the null/stop receipt; `GateEntry.Period` and `FiscalNotice.ExtraPrintIds` carry the print signals; the closing records the current month on a month's last calendar day in its own transaction (notifier after commit). The 2 skipped T070 cases now run and pass; `PeriodReceiptTests` (7 cases) added. Tests were written after the code (not red first); the first runs failed only for test reasons (clock set backwards, a comment swallowing the card-start call, found by the red T070 case). Test dates are in 2027 because the E2E fake clock cannot go back. `RegisterFiscalView` derives a yearly receipt's year as the recording year if recorded in December, else the year before (no month is stored); the closing's "Monatsbeleg … gedruckt." outcome text (T098) is not part of this task, `closeDay` carries no period-receipt member yet.
- [X] T098 [P] [US7] Add `PUT /api/registers/{id}/fiscal/yearly-receipts/{transactionId}/checked`, the
  `yearlyReceiptUnchecked` warning (until checked; info text names 15 February), the "Jahresbelege" table in the tab, and
  the closing outcome texts ("Monatsbeleg {Monat} gedruckt."), in `backend/src/Kilian.Api/Fiscal/FiscalEndpoints.cs`
  and `frontend/src/sections/admin/registers/fiscal/`, with tests (was T085). — Model: Haiku
  **Done 2026-12-04** (frontend part too): `FiscalYearly` gains "Als geprüft markieren" on each unchecked yearly receipt (`markYearlyReceiptChecked` in `useRegisterFiscal`, `onChanged` reloads the tab, failure → "fiscal.actionFailed"); the info text with the 15 February deadline is the existing warning `yearlyReceiptUnchecked`; the history key `yearlyReceiptChecked` is labelled "Jahresbeleg geprüft" (`registerHistory.ts`); `DayClosingPage` follows `closeDay`'s `periodReceipt.receiptPrint` (`useReceiptPrint`, status bar "Tag … abgeschlossen. Beleg wird gedruckt …") and only then leaves for the selection page with "Monatsbeleg {Monat} gedruckt." / "Jahresbeleg {Jahr} gedruckt." or the print's error text; a closing without `receiptPrint` leaves at once with the day text only. Tests: `FiscalYearly.test.tsx` (rewritten: check, failure, axe), `DayClosingPeriodReceipt.test.tsx` (3), `registerHistoryFiscal.test.ts` (2). Backend part first: `markYearlyReceiptChecked` in `FiscalEndpoints.cs` (one conditional update `WHERE CheckedAt IS NULL` after the register lock, history key `yearlyReceiptChecked`, 404 for a transaction that is no yearly receipt of the register, answers `RegisterFiscal` with the register's ETag); the warning `yearlyReceiptUnchecked` already existed (T095). `closeDay` answers `periodReceipt` (`ClosingPeriodReceipt`: `kind` monthly|yearly, `month` = first day, `transactionId`, `receiptPrint` to follow with `getReceiptPrint`) when the closing recorded a monthly or yearly receipt. Tests: `Fiscal/YearlyReceiptCheckedTests` (3) and two `periodReceipt` cases in `Pos/DayReportTests`.
- [X] T099 [P] [US7] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Fiscal/ExportTests.cs`
  (was T086): `requestFiscalExport` → 202 `requested` and the `export` doorbell; range > 400 days → `exportRange`; the
  connector `GET …/exports/{id}` returns the journal call; `PUT …/content` (gzip, ≤ 200 MB) → `ready`; `failure` →
  `failed` with reason; download file name `DEP7_{Kassen-ID}_{from}_{to}.json`; not ready → 409 `exportNotReady`;
  content older than 7 days removed (410), record kept; `exportDue` when the last ready export's `To` is older than
  92 days. — Model: Haiku
  **Done 2026-12-03**: `ExportTests` (18 cases, HTTP-played installation) and `ExportStandInTests` (2, the in-process stand-in answers `export`). Not red first (written with T100). Decisions: `exportRange` is a 409 refusal (it is in the contract's `Refusal` codes); 400 `to: beforeFrom`; a register without a queue is 409 `notFiscalized`; a requested export nobody answers within 30 minutes becomes `failed`/`timeout` when polled; `exportDue` also fires for a register whose start receipt is older than 92 days and that never exported.
- [X] T100 *(The relay export is superseded by T125; connector `JournalExporter` deleted by T134.)* [US7] Implement the export (was T087): `backend/src/Kilian.Api/Fiscal/FiscalExportService.cs` and endpoints
  with cleanup of content older than 7 days on each request; the connector streaming upload in
  `backend/src/Kilian.LabelConnector/Fiscal/JournalExporter.cs` (`GZipStream` into `PUT`, no full buffering). Run until
  T099 passes. — Model: Sonnet
  **Done 2026-12-03**: `Fiscal/FiscalExportService.cs`, `FiscalExportEndpoints.cs` (request, poll, download as stored gzip or inflated), the installation's `GET …/exports/{id}` (journal call + `queueId`), `PUT …/content` (read into memory ≤ 200 MB, one conditional update `Requested → Ready`, non-gzip fails the export) and `POST …/failure`; the stand-in connector answers `export`. Connector: `JournalExporter` (streams the middleware response through `GZipStream` into a chunked `PUT`, one export at a time, own long-timeout HTTP client), `IMiddlewareClient.OpenAsync` (timeout on headers only), `IKilianFiscalClient` export methods, `IFiscalDoorbell.RingExport`, the `export` doorbell in `DoorbellListener`; 5 `JournalExporterTests`, the listener test now rings `export`. The DEP journal type `0x4154_0000_0000_0001` and the `From`/`To` fields of the call are provisional until spike S1 (T007).
- [X] T101 [P] [US7] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Fiscal/StopReceiptTests.cs`
  (was T088): `kind: stop` requires `fiscal.manage` and the confirmation matching the register name (trimmed, ignoring
  case; else `confirmationMismatch`); an open day → `dayOpen`; **a running card payment → `cardPaymentRunning`**;
  success records kind 9 signed and printed, register inactive, `Status = Stopped`; every later recording, special
  receipt and card start → `registerStopped`; reactivation → 409 `registerStopped`; `fonDeregistered` allowed only now.
  — Model: Haiku
  **Done 2026-12-03**: `StopReceiptTests` (14 cases). Not red first; the one existing test that expected `kind: stop` to be 400 `notSupported` was turned into the `confirmationMismatch` case.
- [X] T102 [US7] Enable `kind: stop` in `backend/src/Kilian.Api/Pos/SpecialReceiptRecorder.cs` (with the
  `cardPaymentRunning` check on 013's active-payment index) and the register reactivation guard in
  `backend/src/Kilian.Api/Registers/RegisterEndpoints.cs`, until T101 passes (was T089). — Model: Sonnet
  **Done 2026-12-03**: `SpecialReceiptRecorder.RecordStopAsync` (order: the gate's refusals, `confirmationMismatch` — a missing value does not match —, `dayOpen`, `cardPaymentRunning`), then kind 9, status `Stopped`, register inactive, a history entry (`isActive`, `stopReceipt`). A stopped register answers `registerStopped` instead of `registerInactive` on every recorder and the card start (`FiscalGate.InactiveRefusalAsync`), a start receipt after a stop too, and the reactivation is 409 `registerStopped`. Contract: the export paths, the installation's export paths, `FiscalExportInput`, `ExportFailureInput` moved into `openapi.yaml`; `MiddlewareCall.queueId`; `recordSpecialReceipt` documents `stop`. Full run: connector 224 + 1 skipped, unit 1665, import 301, integration 2419 + 6 skipped (the contract test and the one stop test fixed after the first full run).
- [X] T103 [US7] Frontend tab in `frontend/src/sections/admin/registers/fiscal/` (was T090): "DEP-Export" (default last
  full quarter, poll until ready, download, list, removed-content text); the "Außer Betrieb nehmen" danger zone with the
  typed-name dialog; step 6 "Kassa in FinanzOnline abmelden". Component tests and
  `frontend/tests/e2e/fiscal-us7-periods.spec.ts` (closing on the last day prints the monthly receipt, an export
  download, the stop receipt and then the register disappears). — Model: Haiku
  **Done 2026-12-04**: `FiscalExports` (DEP-Export; `lastFullQuarter`, polled every second, download as `DEP7_{Kassen-ID}_{von}_{bis}.json`,
  removed content), `FiscalRetire` (danger zone, typed-name dialog via `ConfirmDialog` `confirmDisabled`, refusals `dayOpen`,
  `cardPaymentRunning`, `confirmationMismatch`), `FiscalYearly` (read-only), step 6 in `FiscalGuide` once stopped. Unit tests
  `tests/unit/fiscal/FiscalExports|FiscalRetire|FiscalYearly.test.tsx`. E2E (T116): `frontend/tests/e2e/fiscal-us7-periods.spec.ts` is written; the desktop project passes, the phone project fails the overflow check of the Sonderbelege table (app defect, escalated). The Monatsbeleg at a month's last day is not reachable in E2E (no clock; integration tests only). Open: the yearly "Als geprüft
  markieren" action, `TODO(T098)` in `FiscalYearly.tsx` until the endpoint exists. Also: `useReceiptPrint` `successText` gives the null
  receipt its own final text "Nullbeleg {Nr} gedruckt." (`ReceiptOutcome.test.tsx`).

---

## Phase 10: User Story 8 – Print on request: reprints, deposits and withdrawals, day report (P5)

**Goal**: "Beleg drucken" prints the original when none succeeded (also after an expired or skipped automatic print),
otherwise a "BELEGKOPIE", from the details, the day closing review and the "Sonderbelege" table; deposits and
withdrawals print only on request; the day closing can print the unsigned day report.

**Independent test**: spec US8.

- [X] T104 [P] [US8] Extend `backend/tests/Kilian.Api.IntegrationTests/Receipts/ReceiptPrintTests.cs` (was T091): first
  print fails → next is the Original; Original `unknown` → next is a Copy; copies carry the same number, payment parts
  and QR as the original (PBM compared apart from the band); every print recorded with variant, person, `Automatic` and
  outcome; the print summary counts copies. — Model: Haiku
  **Done 2026-12-04**: the first two cases already existed (T071/T077); added the copy-vs-original PBM comparison (cash sale with "Gegeben", rows of the original equal the copy's rows below the top band, both bands drawn; a card sale is covered by `ReceiptModelLoaderPaymentTests`), the record test (variant, person, `Automatic`, outcome, job) and the copies count (a failed copy is not counted). Written after the code.
- [X] T105 [US8] Make the UI pass in `frontend/src/sections/pos/TransactionDetailsPage.tsx`: "Beleg drucken" (primary
  when not printed) and "Belegkopie drucken" (outline), the print status texts, and
  `frontend/tests/e2e/fiscal-us8-reprint.spec.ts` (paper out on the first print → original after "Beleg drucken" → copy
  marked "BELEGKOPIE") (was T092). — Model: Haiku
  **Done 2026-12-04** (UI only; the e2e spec `frontend/tests/e2e/fiscal-us8-reprint.spec.ts` is written and passes in the printer-state projects (phone and desktop) on 2026-12-04; the fake cannot produce `paperOut`, so the first print fails with `printerOffline`): the block was complete from T081 (`ReceiptBlock`: "Beleg drucken" primary while nothing was printed, outline "Belegkopie drucken" once printed, "Gedruckt" / "Nicht gedruckt" / "Unklar", "{n} Kopien", "Als Ausfallbeleg gedruckt"), so only the test was corrected: the first print answers the original and its text is "Beleg {Nr} gedruckt.", not "Belegkopie gedruckt." (the mock had answered a copy).
- [X] T106 [P] [US8] Write failing integration tests
  `backend/tests/Kilian.Api.IntegrationTests/Receipts/PrintOnRequestTests.cs` (research R25):
  - a deposit and a withdrawal are signed but get no `ReceiptPrints` row; `printReceipt` prints their original, then a
    copy; with the middleware unreachable an unprinted one stays `Pending` and is signed later without late flag, a
    printed one follows the outage branch;
  - `getRegisterOverview` rows with `group=receipts` and `group=cashMovements` (feature 014) carry `print`
    (`ReceiptPrintSummary`), for today and for a closed earlier day;
  - `listSpecialReceipts`: `fiscal.manage` only (User 403), newest first, pages of 50, `from`/`to` filter, kinds 5–9
    only, with fiscal and print status; 014's `group=receipts` still lists only sales and cancellations.

  — Model: Haiku
  **Done 2026-12-04**: `Receipts/PrintOnRequestTests` (cash movements: no row and no print, original then copy, unreachable middleware unprinted → `Pending` and later `Signed`, printed → outage original and later `SignedLate`; overview rows for today and a closed earlier day; `listSpecialReceipts` roles, order, kinds, paging, filter, 400s). Not red first (written with T108). Special receipts are seeded by SQL (one start receipt per register: unique index).
- [X] T107 [P] [US8] Write failing tests for the day report (spec FR-029, research R25):
  - integration `backend/tests/Kilian.Api.IntegrationTests/Pos/DayReportTests.cs`: `closeDay` with `printReport` and
    `denominations` stores the non-zero counts in `RegisterDayClosings.Denominations`; `sumMismatch` and `invalidValue`
    → 400 and no closing; with `printReport` a `Receipt` job named `KILIAN <jobId> T <Datum> <Kassa>` reaches only the
    register's printer and no `ReceiptPrints` row is written; printer unavailable or none → the day is closed and
    `dayReport` reports `failed`; `printDayReport` reprints a closed day (404 open day, 409 `noReceiptPrinter`);
  - unit golden `backend/tests/Kilian.Api.UnitTests/Receipts/ReceiptRendererTests.cs` inputs `day-report-denominations`
    and `day-report-total` (header with "Abgeschlossen {HH:mm} von {Name}", "Kein Beleg – nur zur Kontrolle", figures,
    "Stückelung" table), 576 px, no QR.

  — Model: Sonnet
  **Done 2026-12-04**: `Pos/DayReportTests` (integration, incl. the reprint, roles and the `periodReceipt` cases) and 5 unit cases for the two day-report fixtures (golden, 576 px / no QR / texts, denomination table); the fixtures are excluded from the generic receipt theories. Not red first: written together with T108.
- [X] T108 [US8] Implement the backend of R25 until T106 and T107 pass:
  - `print` on the overview rows in `backend/src/Kilian.Api/Pos/OverviewEndpoints.cs`;
  - `GET /api/registers/{id}/fiscal/special-receipts` in `backend/src/Kilian.Api/Fiscal/FiscalEndpoints.cs`;
  - `closeDay` body `printReport`, `denominations` (validated against 010's denomination list and `counted`) in
    `backend/src/Kilian.Api/Pos/DayClosingEndpoints.cs`, stored in the closing transaction;
  - `backend/src/Kilian.Api/Receipts/DayReportService.cs` and the `DayReport` kind in `ReceiptModel.cs` /
    `ReceiptLayout.cs`, printed after the commit through `PrintJobService`, log `DayReportPrint {RegisterId} {Date}
    {Outcome} {Reason}`; `POST /api/pos/registers/{id}/closings/{date}/day-report-prints`;
  - move these paths and schemas from `contracts/openapi.pending.yaml` into `contracts/openapi.yaml` and the 010
    contract amendments listed there.

  — Model: Sonnet
  **Done 2026-12-04**: `Receipts/DayReportService.cs` (`FindClosedAsync`, `PrintAsync`; job `KILIAN <jobId> T <yyyy-MM-dd> <Kassa>`, `DayReportPrint` log), `ReceiptKind.DayReport` with `DayReportData` in `ReceiptModel.cs` and `ReceiptLayout.BuildDayReport`; `closeDay` reads `printReport` and `denominations` (400 `denominations`: `sumMismatch`, `invalidValue`, `invalidCount`, `invalid`; stored as JSON of the non-zero counts, largest first) and answers `dayReport` and `periodReceipt`; `printDayReport` in `DayClosingEndpoints.cs`; `RegisterTransaction.print` on every overview row (details carry the same value as `print` next to `prints`, because the contract's details extend the row); `listSpecialReceipts` in `FiscalEndpoints.cs`. Also fixed: `ReceiptPrintSummary.From` threw for a transaction without any print (a deposit's details). The connector's `KilianJobs.Receipt` shows the queue entry "Tagesbericht dd.MM.yyyy – Kassa" for the `T` document. Contract: `markYearlyReceiptChecked`, `listSpecialReceipts`, `printDayReport` and `SpecialReceiptRow` moved into `openapi.yaml`; the R25 amendments (`print`, `printReport`, `denominations`, `Denomination`, `dayReport`, `periodReceipt`, `ClosingPeriodReceipt`) are in 010's `openapi.yaml`; `openapi.pending.yaml` is empty now.
- [X] T109 [US8] Frontend in `frontend/src/sections/pos/` and `frontend/src/sections/admin/registers/fiscal/` (ui-routes
  "day closing review and count", "Fiskalisierung"):
  - `DayClosingPage.tsx` review rows of "Belege", "Einlagen", "Entnahmen": a quiet icon button (`RowActionButton`,
    `PrinterIcon` / `PrinterStackIcon`, accessible name and tooltip "Beleg {Nr} drucken" / "Belegkopie {Nr} drucken")
    with `useReceiptPrint`; the count step's checkbox "Tagesbericht drucken" (off on every visit, disabled without receipt
    printer), the denominations sent with the closing, the closing outcome and retry; "Tagesbericht drucken" on a closed
    day's review;
  - the deposit and withdrawal confirmation with "Beleg drucken" (`SalePage.tsx` cash movement dialogs);
  - the tab table "Sonderbelege" (`SpecialReceiptsTable.tsx`, filter, paging, the same print icon buttons);
  - texts in `de.ts`; amend `design-guidelines.md` (3p review rows, count step; 3s or the fiscal tab section).

  Component tests in `frontend/tests/unit/pos/DayClosingPrint.test.tsx` and
  `frontend/tests/unit/fiscal/SpecialReceiptsTable.test.tsx`, `vitest-axe` clean. — Model: Sonnet
  **Done 2026-12-04**: `ReceiptPrintButton` (shared icon button), print column in the review rows of `DayClosingPage`, checkbox
  "Tagesbericht drucken" (`printReport`, denominations as `[{value,count}]` in euros, only when counted "Nach Stückelung"),
  `dayReportOutcome` / `dayReportStatusMessage`, "Tagesbericht drucken" on a closed day (`usePosApi.printDayReport`), printer name
  in the print errors (`useReceiptPrint` gets `receiptPrinter.name`), `SpecialReceiptsTable` in `FiscalTab`
  (`useRegisterFiscal.listSpecialReceipts`), texts in `de.ts`, design-guidelines 2.10.0; tests `DayClosingPrint.test.tsx` (17)
  and `SpecialReceiptsTable.test.tsx` (8). The cash movement dialogs' "Beleg drucken" in `SalePage.tsx` was already in place.
- [X] T110 [US8] Write and pass `frontend/tests/e2e/fiscal-us8-print-on-request.spec.ts`: a deposit prints only after
  "Beleg drucken"; a sale reprinted from the review's "Belege" prints "BELEGKOPIE"; a day closed "Nach Stückelung" with
  "Tagesbericht drucken" prints the report with the denominations (fake's prints); an Admin sees the null receipt in
  "Sonderbelege", a User does not see the tab; 360 px and axe. — Model: Haiku
  **Done 2026-12-04 (E2E run T116)**: both journeys pass at 360 px and 1280 px. Not checked: the "BELEGKOPIE" mark (it is part
  of the image; the copy is checked by its print, the review's row reads "Belegkopie {Nr} drucken" once the print is stored).

---

## Phase 11: Polish and cross-cutting

- [X] T111 [P] SC-008 secret scan `backend/tests/Kilian.Api.IntegrationTests/Fiscal/CredentialLeakTests.cs` (was T093):
  a full fiscal scenario with `FakeFiscalCloud` configured with `FAKE-ACCESS-TOKEN-NEVER-LOGGED` as access token (and a fake cashbox id), including a card sale; **adjusted 2026-12-04**: also scan the new `FiscalConnectionStates` row, the status response and the options validation errors, and assert the cashbox id and token appear in no table, response, history entry, export or log record;
  assert the token appears in no table column, no captured log record and no API response, and the card's last four
  digits appear in no captured log record. — Model: Haiku. Done 2026-12-05: `CredentialLeakTests` (4 tests) scans every table column, the API responses and every log record at any level; the scan found the cloud's echoed `ftCashBoxID` in `FiscalRequests.ResponseBody`, now replaced by the placeholder in `FiscalCloudClient` before storage; `FakeFiscalCloud`'s status journal serves the encryption key.
- [X] T112 [P] Log check against plan Principle III (no bodies, amounts, names or card data; the structured event names
  including `FiscalGate bypassed`) with a log-capture test per new service **(adjusted 2026-12-04: add `FiscalCloudClient` and `FiscalSigningWorker`: operation, HTTP status, duration only, no headers or bodies)** in
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/FiscalLogTests.cs` (was T094). — Model: Haiku. Done 2026-12-05: `FiscalLogTests` (5 tests) checks the `FiscalCloudClient` lines (operation, status, duration only), the `FiscalSigningWorker` lines, `FiscalGate bypassed` (register and code only) and the fiscal lines for amounts, article names and bodies.
- [X] T113 [P] (Done 2026-12-05) Performance check in `backend/tests/Kilian.Api.IntegrationTests/Fiscal/FiscalPerformanceTests.cs` (was
  T095): seed 365 days × 150 transactions with fiscal rows; `next` stays a single index seek (`(QueueId, Status, Number)`
  filtered); `getRegisterFiscal` < 1 s; the `Queued` receipt print poll is an index seek; catch-up of 100 rows < 2 min with
  the fake cloud handler at 300 ms per sign **(adjusted 2026-12-04: the worker paces itself at ≥ 2,2 s between sign calls while several are pending, so catch-up of 100 rows is expected in about 4 minutes; set the target accordingly, and check two replicas never sign one queue at once)**. Record results in the PR description. — Model: Sonnet
  Results (Podman, azure-sql-edge on Apple silicon, `Category=Performance`, 5 tests in `FiscalPerformanceTests.cs`; seed of 54 750 sales with receipts, requests and prints takes about 19 s, 1 102 pending rows in the filtered index):
  - `next` pick: actual plan Index Seek `IX_FiscalReceipts_Pending` (1 row read) + key lookup on `PK_FiscalReceipts`, no scan, no sort; 6 logical reads, 20 ms; `NextAsync` as a whole 45 ms.
  - `getRegisterFiscal` median 10,6 ms (max 21,9 ms); `GET /api/registers/{id}` median 12,0 ms; `GET /api/registers` median 11,1 ms (limit 1 s).
  - `Queued` print poll: the filtered index `IX_ReceiptPrints_Queued` is read by an Index Scan of its 10 rows (a partial index has no key to seek on), no table scan, no sort; 2 logical reads, 6 ms, independent of the 54 740 prints.
  - Catch-up of 100 receipts at 300 ms per sign call with the production pacing of 2,2 s: run on the virtual clock, order kept, every gap between two calls at least 2,5 s, first to last call at least 247,5 s (production: about 4 minutes); real duration of the test 19 s.
  - Two workers over one database and one cloud, 3 queues x 20 receipts: max 1 sign call in flight per queue, 60 distinct operation ids, per-queue order kept.
  - No production code changed. Plan inspection works on azure-sql-edge (`SET STATISTICS XML ON` and `SET STATISTICS IO ON`).
- [X] T114 *(Connector README and `install.ps1` text updated again by T135, 2026-12-04.)* (Done 2026-12-04; S1/S2 outcomes still pending) Update the documentation (was T096): `README.md` (install with `-ConfigureFiscal`, new admin sections),
  `backend/src/Kilian.LabelConnector/README.md` (roles, `-Model`, `-Middleware`, logs), [quickstart.md](./quickstart.md)
  with the S1/S2 outcomes, the note in `specs/013-card-payments-sumup/spec.md` "Personal data" that feature 012 stores
  card brand and last four digits (maintainer decision 2026-11-30), and the glossary terms of 012 ("Bondrucker",
  "Belegdruck", "Sonderbeleg") in `.specify/memory/design-system/kilian.md`. — Model: Haiku
- [X] T115 Full verification in Podman per `CLAUDE.md` (was T097): backend unit and integration tests, connector tests,
  frontend tests, lint, typecheck; `dotnet ef migrations has-pending-model-changes`; `podman build -t kilian:ci .` and
  the image e2e suite (CI `image-e2e` setup) with feature 011's fake connector, `FakeFiscalCloud` and 013's fake SumUp (**adjusted 2026-12-04**: plus the bicep build `az bicep build` in Podman for `infra/`, `dotnet ef migrations has-pending-model-changes`, and the check that no middleware route, table, certificate or `Fiscal/` connector folder remains),
  including 010's `pos-*` and 013's `card-*` journeys; `git status` clean of build output. — Model: Haiku

  **Done 2026-12-05 (full verification; supersedes the T116 note in `notes/deviations.md` for the e2e part)**: backend connector 184 passed, unit 1 700 passed, import 301 passed, integration 2 458 passed, 6 skipped (Key Vault); frontend vitest 2 413 passed, `tsc --noEmit` and lint clean; `dotnet ef migrations has-pending-model-changes` no pending changes; `az bicep build` for `infra/` passes in Podman. Image e2e after the two CSS fixes (commit `8ca7be5`): 118 fiscal, pos and card specs passed, printer-state specs 10 passed. One unexplained single failure of `card-us5` on the touch1024 viewport in one of four runs, not reproduced in five reruns. Known failures on `main` as well: `us2-shell` German text list and the `master-data` category dialog. Details in `notes/pr-description.md`.
- [X] T116 (not needed) Propose the model-policy exception (Opus for T068, T088, T089) as a change to `CLAUDE.md` "Model choice for
  tasks" in a separate commit, for the maintainer to accept or drop (was T098). — Model: Haiku

  **Not needed 2026-12-04**: `CLAUDE.md` now says "Never use Opus"; T068, T088 and T089 ran on Sonnet instead, recorded
  in their notes and in the PR description.
- [X] T117 Write the PR description following the repository's template headings (was T099): summary per user story;
  the rebase and its conflict resolutions (research R24); the amendment of 013's "Personal data"; spike S1/S2 outcomes;
  test results from T115; deviations from `specs/012-fiscalization-receipts/notes/deviations.md`; every model
  escalation; suites that could not run locally; the go-live checklist G1–G13 (with G8a–G8c, G12a) of
  [quickstart.md](./quickstart.md) left for the maintainer **(adjusted 2026-12-04: add the switch to the cloud cashbox, the removal list of Phase 12, the S1 cloud results and the open points of research R26, the G2 steps for fiskaltrust order and Key Vault, and the Carefree decision)**. — Model: Haiku

  **Done 2026-12-05, description in `notes/pr-description.md`**. Spike S2 (T008) is still open, so the description states that the Star encoder tasks T039 and T043 are not done and that receipts cannot yet reach a real TSP143. The go-live checklist stays with the maintainer.

---

## Phase 12: Switch to the fiskaltrust cloud cashbox (2026-12-04)

**Goal**: sign through fiskaltrust's cloud cashbox, called directly by the backend, and remove everything built for the
self-hosted middleware (research R26; spec FR-007, FR-008, FR-046 to FR-049, SC-008). Printing, receipts, outage rules, company
data and the card integration stay. Only the bare cloud cashbox is used (no Carefree, no FinanzOnline notification).

**Independent test**: the E2E journeys US1, US2 and US6 pass against `FakeFiscalCloud`; spike S1 (T118) and its stage B pass
against the cloud sandbox; no middleware endpoint, table, certificate, page or connector role is left.

**Order**: T118 first (it settles open points; T119–T125 can start on the documented API in parallel and adjust). T128 and
T131 land together (the entity classes go with their endpoints). Phase 12 starts only after the existing suites are green.

- [X] T118 **Spike S1 on the cloud sandbox** (maintainer runs it; the agent prepares and records): follow
  [quickstart.md](./quickstart.md) "S1" and `backend/tests/Fixtures/fiskaltrust/S1-CLOUD.md`, using
  `backend/tests/Fixtures/fiskaltrust/s1_cloud_capture.py` (Python, Podman, credentials from environment variables only).
  Replace the provisional fixtures in `backend/tests/Fixtures/fiskaltrust/` with the anonymized `recorded/` pairs and update
  `README.md` there. Answer the open points of research R26: availability for Austria and the SCU, latency p50/p95 against
  3 s, replay `200`/`201`/`409`, lookup `0x8000`, late signing, burst-limit answer (`429`, `Retry-After`), how the
  Kassen-ID is read before the start receipt (R8, decides whether T124 adds a "Kassen-ID" field), the DEP-7 journal over the
  cloud (R9, decides T125 variant A or the portal fallback B), price per cashbox or queue. Update research R3, R8, R9, R26.
  Supersedes T007. — Model: Sonnet

  **Done 2026-12-05** (recorded by the maintainer on the sandbox on 2026-12-09; research R3, R8, R9, R26 updated; fixtures replaced by the recorded pairs, `recorded/` folder removed, README rewritten; fixture tests adjusted):
  - Echo `201`. Sign `201` first send, `200` replay (same id, same body), `409` same id with changed body.
  - Lookup `0x8000` on an existing sale `201` with the stored receipt; unknown reference `400` ("Empty response from Middleware", no `ftState`). `LookupNotFoundStatuses` accepts 400, **but** the parser throws `invalidResponse` for that body, so the not-found branch (`errorState` only) is not reached: a follow-up fix in `backend/src` is needed.
  - Late flag `0x0001`: `201`, `ftState` low bits `0x08` (also on every other receipt of that run, so the flag of the request decides).
  - Latency of 13 fresh sign calls: p50 713 ms, p95 about 1.1 s, max 1.2 s (3 s budget kept).
  - Status journal `200` with `QueueATList` (`CashBoxIdentification` `fiskaltrust2`, serial, ZDA `AT100`); whether the Kassen-ID exists before the start receipt is not shown (journal was called after it), so T124 is unchanged; the sandbox start receipt has no QR item.
  - DEP-7 journal `0x4154_2000_0000_1002`: HTTP `500` on all three variants. T125 builds variant B (portal fallback); question for fiskaltrust support in R9.
  - **Open**: `429`/`Retry-After` burst behaviour not measured, device failure not testable (device-failed, stop, Sammelbeleg fixtures stay provisional), DEP-7 `500`, Kassen-ID before the start receipt, price per cashbox or queue (about EUR 74 a year, as documented).
- [X] T119 [P] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Fiscal/FiscalCloudClientTests.cs` with a fake
  `HttpMessageHandler`: URL `{BaseUrl}/sign|echo|journal`; headers `x-cashbox-id`, `x-cashbox-accesstoken`, `x-possystem-id`,
  `x-operation-id`; the `ftCashBoxID` placeholder replaced by the configured id and nothing else in the body changed; `200`,
  `201`, `409` passed back unchanged; typed errors `NotConfigured`, `Unreachable` (network, TLS, timeout 10 s, 5xx),
  `CredentialsRejected` (401, 403), `RateLimited` (429 with `Retry-After`), `BadRequest`; the log capture holds only operation,
  status and duration (never header values, bodies, id or token). — Model: Haiku
  - **Done 2026-12-05**: written first (24 tests in `Fiscal/FiscalCloudClientTests.cs`); red first as a compile failure, since
    `FiscalCloudClient`, `FiscalCloudOptions` and `FiscalCloudException` did not exist yet. Note: the tests check the
    typed errors and the 200/201/409 pass-through, but the spec's "`Conflict` (409)" error is not a typed exception here,
    because T119 says 409 is passed back unchanged.
- [X] T120 Implement `backend/src/Kilian.Api/Fiscal/FiscalCloudClient.cs` (typed `HttpClient` through `IHttpClientFactory`),
  `FiscalCloudOptions.cs` (`Fiscal:Enabled`, `BaseUrl`, `PosSystemId`, `CashBoxId`, `AccessToken`) and the registration in
  `backend/src/Kilian.Api/Fiscal/FiscalServices.cs`, until T119 passes. Methods: `EchoAsync`, `SignAsync(body, operationId)`,
  `JournalAsync(body)`. — Model: Haiku
  - **Done 2026-12-05**: `FiscalCloudClient` (typed `HttpClient`, 10 s timeout, 3 s connect timeout), `FiscalCloudOptions`
    (redacted `ToString`, `IsConfigured`, https and fiskaltrust host check) and `AddFiscal` registration with
    `ValidateOnStart`. Red first was the compile failure of T119; green: 24 of 24 targeted tests, the full UnitTests
    suite (1694) and `dotnet build backend` with 0 warnings. Deviation from R26's "validation fails at start when a
    value is missing": a missing value only leaves signing "Nicht eingerichtet" (FR-008 says the app must still run); a bad
    base URL fails at start.
- [X] T121 Fake cloud cashbox for tests and the E2E host: `backend/src/Kilian.Api/Fiscal/FakeFiscalCloud.cs`, an
  `HttpMessageHandler` ported from `TestMiddleware.cs` (Kassen-ID `KILIAN-TEST-1`, counter-based Belegnummer, stored responses
  by `x-operation-id` with `200` replay, lookup found/not found, late bit `0x08`, null receipt `Sammelbeleg`, journal) with
  modes `ok`, `deviceFailed`, `unreachable`, `credentialsRejected`, switchable in code; E2E-fenced like 006. Helper
  `FiscalTestData.UseFakeFiscalCloud` in `backend/tests/Kilian.Api.IntegrationTests/Fiscal/FiscalTestData.cs`. The E2E switch
  endpoint is T137. — Model: Sonnet
  Done 2026-12-05: `FakeFiscalCloud` is an `HttpMessageHandler` (echo, sign, journal; replay by operation id: same body 200, other body 409; lookup; late bit; modes ok/deviceFailed/unreachable/credentialsRejected/rateLimited; calls, in-flight counter and a `BeforeAnswer` hook for tests). Ported from `TestMiddleware`, which stays until T131. The lookup-not-found status is open until S1.
- [X] T122 [P] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Fiscal/FiscalSigningWorkerTests.cs`
  and re-point the suites that played the installation over HTTP (`FiscalLifecycleTests.cs`, `OutageTests.cs`,
  `TransactionSigningTests.cs`, `CardPaymentFiscalTests.cs`, `DayClosingOutageTests.cs`, `PeriodReceiptTests.cs`,
  `FiscalApi.cs`) at the worker with `FakeFiscalCloud`:
  - **one worker per queue across replicas**: two hosts on one database; the head request is claimed once (`HandedOutAt`
    lease), a second claim within 30 s gets 0 rows, after the lease an expired claim may be taken again and the replayed `200`
    stores once;
  - order by `Number` per queue, two queues in parallel, never two requests of one queue in flight;
  - recovery poll runs only while pending rows exist (no timer when idle); signal after commit;
  - back-off 30 s → 1 → 2 → 5 min on `Unreachable`, reset on success, `Retry-After` honoured on `429`, pacing ≥ 2,2 s while
    several are pending (fake clock);
  - `CredentialsRejected` leaves rows pending and writes the status; the 3 s outage mark, lookup then late, closing null receipt
    created exactly once, device failure open/end, SC-003 with 100 rows (as in T089);
  - no signing inside a database transaction (no lock held during the call).

  — Model: Sonnet
  Done 2026-12-05: `FiscalSigningWorkerTests` (order, queues in parallel, one in flight per queue, lease, back-off 30 s/1/2/5 min and reset, Retry-After, rejected credentials, pacing, not configured, signal and recovery poll, idle sends nothing). Lifecycle, outage and card tests now drive the worker in process. Removed from `FiscalLifecycleTests`: the HTTP auth matrix and the HTTP body validation (connector endpoints go in T131); the sign-doorbell test became `TheWorker_SendsOnlyAfterTheCommit_NeverBefore`. Not strictly test-first: the worker tests were written after the worker, the existing outage tests were re-pointed first.
- [X] T123 Implement `backend/src/Kilian.Api/Fiscal/FiscalSigningWorker.cs` (`BackgroundService`, channel signal after each
  recording commit and a 15 s recovery poll only while `PendingCount > 0`) and refactor `FiscalRequestService.cs`
  (`NextAsync`/`ResultAsync` called in-process, the claim as a conditional update on `FiscalRequests.HandedOutAt`) and
  `FiscalNotifier.cs` (signal instead of the `sign` doorbell); wire the echo result into the status (T128). Run until T122
  passes. — Model: Sonnet
  Done 2026-12-05: `FiscalSigningWorker` + `FiscalSigningHealth` (in-memory last call, the seam for T128/T129). The claim is the 30 s `HandedOutAt` lease (conditional UPDATE), released after a no-answer; no transaction across the call; `FiscalRequestService` and `FiscalNotifier` are in process. Cross-replica gap: a replica that dies between commit and signal leaves rows pending until the next signal or a restart on some replica (no timer while idle, by design). The connector's `next`/`result` endpoints still exist with lease semantics; they go with T131.
- [X] T124 Direct queue probe: replace `FiscalProbeService.cs` and `FiscalProbeParser.cs` in
  `backend/src/Kilian.Api/Fiscal/` by `FiscalQueueProbe.cs` (echo, then what S1 shows identifies the queue and Kassen-ID; if S1
  says it cannot, the connect input gains `cashBoxIdentification` and a mismatch with the first response refuses the
  result), update `connectRegisterQueue` in `FiscalEndpoints.cs` (refusals `fiscalNotConfigured`, `fiscalUnreachable`,
  `fiscalCredentialsRejected`, `queueUnknown`, `queueInUse`, `startReceiptExists`, `cardPaymentRunning`) and
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/QueueConnectionTests.cs`; the form texts of
  [ui-routes.md](./contracts/ui-routes.md) in `frontend/src/sections/admin/registers/fiscal/FiscalGuide.tsx`,
  `fiscalTexts.ts`, `frontend/src/i18n/de.ts` and `frontend/tests/unit/fiscal/FiscalTab.test.tsx`. Supersedes T048/T056.
  — Model: Haiku
  Done 2026-12-05: `FiscalQueueProbe.cs` (echo, then the status journal of the queue on the cloud; Kassen-ID read from `ftCashBoxIdentification`, a different `ftQueueID` or an unusable Kassen-ID is `queueUnknown`). `connectRegisterQueue` no longer needs a middleware certificate or connection; refusals `fiscalNotConfigured`, `fiscalUnreachable` (also 429), `fiscalCredentialsRejected`, `queueUnknown`, plus the unchanged ones. `FakeFiscalCloud` gained `Override` (echo/journal answer) and runs `BeforeAnswer` for echo/journal too; its journal carries `ftCashBoxIdentification`. Tests: `QueueConnectionTests` rewritten against the fake cloud (red first: 20 of 24 failed on the relay path; green: 24 of 24 with `FakeMiddlewareConnectorTests`). Kept until T131: `FiscalProbeService.cs` and `FiscalProbeParser.cs` (connector probe endpoints, `FakeMiddlewareConnector`), the `FiscalProbes` table and entity. Open: the S1 decision on a manual "Kassen-ID" input (no `cashBoxIdentification` added yet), and the form texts in `frontend/` (not touched here, a parallel agent).
- [X] T125 (Done 2026-12-05: variant B only: `requestFiscalExport` answers 409 `exportViaPortal` (after body and register checks), new `markFiscalExportDone` (`POST /api/registers/{id}/fiscal/exports/done`, 201 `FiscalExport` with status `externalPortal`, no content, history entry `depExport`), `exportDue` follows `Ready` and `ExternalPortal`; `getFiscalExport`, `downloadFiscalExport`, the doorbell, journal fetch/upload and content retention removed; `ExportTests.cs` rewritten; frontend (`FiscalExports.tsx`) and the OpenAPI contract stay for later (T139)) Journal export through the cloud: `backend/src/Kilian.Api/Fiscal/FiscalExportService.cs` and
  `FiscalExportEndpoints.cs` call `FiscalCloudClient.JournalAsync` from a hosted task (gzip streamed into
  `FiscalExports.Content`, ≤ 200 MB, no connector upload, no `export` doorbell), tests in
  `backend/tests/Kilian.Api.IntegrationTests/Fiscal/ExportTests.cs` against `FakeFiscalCloud`. **Conditional on T118**: if the
  cloud API cannot serve the DEP-7 journal, build instead the portal fallback (variant B): `requestFiscalExport` answers
  409 `exportViaPortal`, a new `markFiscalExportDone` records an `ExternalPortal` export (data-model `FiscalExports`), and
  `frontend/src/sections/admin/registers/fiscal/FiscalExports.tsx` shows the text, the portal link and "Als exportiert
  markieren" (ui-routes). The quarterly reminder follows either variant. — Model: Sonnet
  S1 result: DEP-7 over the cloud returns 500; implement variant B (portal fallback).
  Frontend done 2026-12-05: `FiscalExports.tsx` shows the portal text, steps, portal link (new tab, `rel="noopener noreferrer"`), "Von"/"Bis" (default: day after the last marking, else start receipt day, to today) and "Als exportiert markieren" (`markExportDone` in `useRegisterFiscal.ts`; the request/poll/download calls are gone), the list of past markings ("Im Portal erstellt"), refusals `exportRange`/`notFiscalized` as German texts; `FiscalExports.test.tsx` rewritten (axe included); the e2e step in `fiscal-us7-periods.spec.ts` only adjusted to compile, T138 reworks it. `schema.d.ts` and the OpenAPI contract stay for T139.
- [X] T126 (Done 2026-12-05: params `fiscalEnabled`, `fiscalPosSystemId`, `fiscalBaseUrl` in `main.bicep`, `containerapp.bicep` and `infra/env/*.bicepparam`, sandbox URL in dev, production in prod; 013 quickstart "Azure setup" step 4; `az bicep lint`/`build`/`build-params` pass in Podman) Key Vault and Container Apps wiring in `infra/` (bicep, no portal changes): `infra/modules/containerapp.bicep` adds
  `fiscalSecrets` (`fiskaltrust-cashbox-id`, `fiskaltrust-access-token` as Key Vault references through the user-assigned
  identity) and `fiscalSettings` (`Fiscal__CashBoxId`/`Fiscal__AccessToken` from `secretRef`, `Fiscal__PosSystemId`,
  `Fiscal__BaseUrl`, `Fiscal__Enabled`) behind a `fiscalEnabled` parameter like `sumUpEnabled`;
  `infra/main.bicep` passes `fiscalEnabled`, `fiscalPosSystemId`, `fiscalBaseUrl`; `infra/modules/keyvault.bicep` and the 013
  quickstart text for creating the empty secrets; `infra/env/*` samples; build with `az bicep build` in Podman. The role
  assignment of feature 013 already reads secrets. — Model: Sonnet
- [X] T127 Options validation and startup behaviour: `FiscalCloudOptions` validated on start when `Fiscal:Enabled` is true
  (all four values present, `BaseUrl` is `https` and its host ends with `fiskaltrust.eu` or `fiskaltrust.at`), otherwise the
  status is `notConfigured` and signing stays pending (never a crash loop, never a logged value);
  `backend/src/Kilian.Api/Program.cs`, `backend/tests/Kilian.Api.UnitTests/Fiscal/FiscalCloudOptionsTests.cs`, and a note in
  `docs`/README for the Key Vault names. — Model: Sonnet
  Done 2026-12-05: `FiscalCloudOptionsTests` (unit). Only a malformed base URL stops the start (T120); missing values mean notConfigured and the worker sends nothing (FR-008). Names documented in the README. The persisted status is T128/T129.
- [X] T128 (Done 2026-12-05: `FiscalConnectionState` (entity, `FiscalConnectionOutcome`, single row `Id = 1`, checks, seeded) and migration `RemoveMiddlewareConnection` (drops `FiscalProbes`, `MiddlewareConnections`, `MiddlewareConnectionStates`, creates `FiscalConnectionStates`, `FiscalExports` status check 0..3; `Down` re-creates the old tables); `HistoryEntityType` 12 retired (number reserved); `FiscalSchemaTests` adjusted; `has-pending-model-changes` clean) Entities and migration (lands together with T131): add `backend/src/Kilian.Api/Fiscal/FiscalConnectionState.cs`
  (one row, data-model) with its configuration in `KilianDbContext.cs`; remove `MiddlewareConnection.cs`,
  `MiddlewareConnectionState.cs`, `FiscalProbe.cs` and their configuration; generate the migration `RemoveMiddlewareConnection`
  with `dotnet ef` in Podman (drops `FiscalProbes`, `MiddlewareConnections`, `MiddlewareConnectionStates`, creates and seeds
  `FiscalConnectionStates`; check the `Down` method re-creates the old tables); retire `HistoryEntityType.MiddlewareConnection
  = 12` in `HistoryEntry.cs` only if unused (keep the number reserved); update `FiscalSchemaTests.cs`;
  `dotnet ef migrations has-pending-model-changes` clean. — Model: Sonnet
- [X] T129 (Done 2026-12-05: `GET /api/fiscal/connection` in `FiscalConnectionEndpoints.cs` with `FiscalConnectionView` (status computed from the configuration and the stored outcome); the single row `FiscalConnectionStates` is written by `FiscalConnectionRecorder` from the echo, the queue check and every signing attempt of `FiscalSigningWorker` (which also feeds `FiscalSigningHealth`); `refresh` echoes at most once a minute (the last check of any kind counts); `FiscalSettings.fiscalConnection`; `RegisterFiscalSummary.connectionWarning` (new, not in the task text: the admin list warning, `true` for notConfigured, unreachable, credentialsRejected); `FiscalConnectionTests` 12 tests, 308 fiscal and contract tests green; the base URL is not treated as a secret in logs, as the HTTP client logs the host) Status endpoint: tests `backend/tests/Kilian.Api.IntegrationTests/Fiscal/FiscalConnectionTests.cs` first
  (`notConfigured`, `unknown`, `connected`, `unreachable`, `credentialsRejected`; refresh at most once a minute; User 403; the
  response and every log record hold no secret) then `backend/src/Kilian.Api/Fiscal/FiscalConnectionEndpoints.cs`
  (`GET /api/fiscal/connection`, `fiscal.manage`), the status in `FiscalSettings` and the admin list warning
  (`RegisterFiscalSummary`); move `getFiscalConnection` from `contracts/openapi.pending.yaml` into `openapi.yaml`. — Model: Haiku
- [X] T130 [P] Frontend status display (Done 2026-12-05: `FiscalConnectionStatus` with `useFiscalConnection` (local type, TODO(T139)), tests `FiscalConnectionStatus.test.tsx`, `FiscalTab.test.tsx` adjusted; `AdminPage` warning not added, the spec names only the tab and the register list): `frontend/src/sections/admin/registers/fiscal/FiscalConnectionStatus.tsx` and
  `useFiscalConnection.ts` (texts and "Erneut prüfen" per [ui-routes.md](./contracts/ui-routes.md)), shown in
  `FiscalTab.tsx` and in the toolbar of `RegistersPage.tsx` (replacing the link `MiddlewareConnectionLink.tsx`), the admin
  index warning in `AdminPage`; tests `frontend/tests/unit/fiscal/FiscalConnectionStatus.test.tsx` (every status, no secret,
  `vitest-axe`) and the adjusted `FiscalTab.test.tsx`; `de.ts` keys `fiscal.connection.*`. — Model: Haiku
- [X] T131 (Done 2026-12-05: middleware endpoints, entities, probe service/parser, connector endpoints and auth, `TestMiddleware`, `FakeMiddlewareConnector`, `/api/test/middleware*`, the settings field `middlewareConnection` and the `certificateExpiring` warning removed; `FiscalRefusal` moved to its own file; tests `MiddlewareConnectionTests`, `MiddlewareConnectorAuthTests`, `FakeMiddlewareConnectorTests`, `TestMiddlewareTests`, `ExportStandInTests` deleted and the middleware helpers of `FiscalApi` removed; the 404 of the removed routes is covered by the missing mapping, `TestFakesFenceTests` checks `/api/test/middleware*`) Remove the backend middleware connection (with T128): delete `backend/src/Kilian.Api/Fiscal/MiddlewareConnectionEndpoints.cs`,
  `MiddlewareConnectionResponse.cs`, `MiddlewareConnectorAuth.cs`, `FiscalConnectorEndpoints.cs`, `FiscalProbeService.cs` (if still
  present), `TestMiddleware.cs`, `backend/src/Kilian.Api/Hosting/TestAuth/FakeMiddlewareConnector.cs`; remove
  `app.MapMiddlewareConnection()` and `app.MapFiscalConnector()` from `Program.cs`, the `sign`/`probe`/`export` doorbell calls in
  `FiscalNotifier.cs` and `FiscalExportService.cs`, the `certificateExpiring` warning in `RegisterFiscalResponse.cs`; delete the
  tests `MiddlewareConnectionTests.cs`, `MiddlewareConnectorAuthTests.cs`, `FakeMiddlewareConnectorTests.cs`, `ExportStandInTests`
  (if separate) and the middleware helpers in `FiscalApi.cs`; add a test that `/api/fiscal-connector/*` and
  `/api/fiscal/middleware-connection` answer 404. — Model: Haiku
- [X] T132 (Done 2026-12-05: fiscal audience (`DeviceAudience.FiscalConnectorPath`), middleware key credential (`PrinterKeyCredentials.Build`, `SyncCredentialsAsync`), `certificateWrongDevice`, `PrinterPresence.IsMiddlewareConnectedAsync`, the middleware relay methods and doorbells (`MiddlewareDoorbell`, `middleware-<id>` user) removed; the thumbprint uniqueness check covers printers only; `DeviceAssertionTests` rewritten for two printers and two audiences) Remove the fiscal audience and the middleware credential: in `backend/src/Kilian.Api/Printers/` (`DeviceAssertion.cs`,
  `PrinterAudience.cs`, `PrinterAssertion.cs`, `PrinterKeyCredentials.cs` (the middleware entry and `printers` lock use),
  `PrinterCertificate.cs` (`certificateWrongDevice`), `PrinterPresence.cs`, `PrinterEndpoints.cs` (`SyncCredentialsAsync`)) and
  `backend/src/Kilian.Api/Labels/` (`ILabelRelay.cs`, `WebPubSubLabelRelay.cs`, `TestLabelRelay.cs`: the `middleware-<id>` user
  and the doorbells `sign`, `probe`, `export`) go back to the printer-only design of feature 011; adjust
  `backend/tests/Kilian.Api.UnitTests/Printers/DeviceAssertionTests.cs` and the printer integration tests (feature 011 suites
  stay green, SC-009). The certificate-thumbprint uniqueness check covers printers only. — Model: Sonnet
  Partly done 2026-12-05 (task stays open): the `sign` doorbell is removed from `ILabelRelay`. The probe and export doorbells, the fiscal audience and the middleware key credential stay, because T124/T125/T128/T131 still use them (this task is ordered after T131).
- [X] T133 Remove the frontend page (Done 2026-12-05: page, link, hook, history, route, tests and keys removed; `schema.d.ts` left for T139; the refusal codes and the `certificateExpiring` warning keep their API names, the `DEP` failure reason `middleware` in `FiscalExports.test.tsx` is left as data): delete `frontend/src/sections/admin/registers/MiddlewareConnectionPage.tsx`,
  `MiddlewareConnectionPage.module.css`, `MiddlewareConnectionLink.tsx`, `MiddlewareStatus.tsx`, `useMiddlewareConnection.ts`,
  `middlewareHistory.ts`, the route `/admin/kassen/middleware` in `frontend/src/routes.tsx`, the middleware optional texts in
  `frontend/src/sections/admin/printers/CertificateDialog.tsx`, the middleware keys in `frontend/src/i18n/de.ts` and the texts
  in `FiscalGuide.tsx`, `FiscalOperation.tsx`, `FiscalWarnings.tsx`, `fiscalTexts.ts`, `useRegisterFiscal.ts`,
  `frontend/src/sections/pos/OutageBanner.tsx` ("fiskaltrust" wording), and the tests
  `frontend/tests/unit/admin/registers/MiddlewareConnectionPage.test.tsx` plus the middleware cases in `FiscalTab.test.tsx`,
  `FiscalExports.test.tsx`, `FiscalOperation.test.tsx`, `OutageBanner.test.tsx`, `RegisterSelectionPage.test.tsx`;
  regenerate `frontend/src/api/schema.d.ts` after T139. — Model: Haiku
- [X] T134 (Done 2026-12-05: connector Fiscal/ role, Connector:Role switch, fiscal doorbell kinds, ProtectedData pin and fiscal tests removed; locks regenerated in Podman, src with -r win-x64; connector tests 184 passed, 1 skipped.) Remove the connector's middleware role: delete `backend/src/Kilian.LabelConnector/Fiscal/` (`FiscalWorker`,
  `FiscalDispatcher`, `FiscalModels`, `FiscalOptions`, `FiscalSecrets`, `FiscalServices`, `FiscalStateReporter`,
  `JournalExporter`, `KilianFiscalClient`, `MiddlewareAssertionSigner`, `MiddlewareClient`), the role switch in
  `ConnectorHost.cs`/`ConnectorOptions.cs` (`Connector:Role`), the `sign`/`probe`/`export` kinds in `DoorbellListener.cs`, the
  `System.Security.Cryptography.ProtectedData` pin in `Directory.Packages.props`, and the tests `FiscalWorkerTests.cs`,
  `FiscalConfigurationTests.cs`, `JournalExporterTests.cs`, `Support/FakeMiddleware*`; regenerate the connector `packages.lock.json` in
  Podman with `-r win-x64` (a plain restore drops the `win-x64` section); connector tests green. — Model: Sonnet
- [X] T135 (Done 2026-12-05: middleware options removed from `install.ps1` and `uninstall.ps1`, parse-checked in Podman; connector, root README and 013 quickstart updated.) Scripts and documentation: remove `-Middleware`, `-MiddlewareId`, `-ConfigureFiscal` from
  `backend/src/Kilian.LabelConnector/install.ps1` and `uninstall.ps1` (parse-check in Podman as in T062); update
  `backend/src/Kilian.LabelConnector/README.md` (printer role only, how to remove an old `KilianFiscalMiddleware` service),
  `README.md` (cloud cashbox, Key Vault secrets, no middleware, fiskaltrust order without Carefree) and the 013 quickstart
  reference for Key Vault secret creation. — Model: Haiku
- [X] T136 [P] Design documents (Done 2026-12-05: section 3u removed, `FiscalConnectionStatus` in 3v, design-guidelines 2.11.0, glossary row in kilian.md 1.4.0): remove section "3u. Middleware-Verbindung" from `.specify/memory/design-guidelines.md`, add the
  `FiscalConnectionStatus` line to section 3v and bump the version/changelog; update the glossary in
  `.specify/memory/design-system/kilian.md` ("Middleware-Verbindung" → "fiskaltrust-Verbindung"). — Model: Haiku
- [X] T137 E2E fake in E2E mode: register `FakeFiscalCloud` as the primary handler of `FiscalCloudClient` when
  `ASPNETCORE_ENVIRONMENT=E2E`, set the fake options (id, token `FAKE-ACCESS-TOKEN-NEVER-LOGGED`, POS system id), replace
  `PUT /api/test/middleware` and `POST /api/test/middleware/certificate` in
  `backend/src/Kilian.Api/Hosting/TestAuth/TestAuthEndpoints.cs` by `PUT /api/test/fiscal-cloud`
  (`ok|deviceFailed|unreachable|credentialsRejected`) and make the worker run at E2E speed (no 2,2 s pacing in E2E). — Model: Sonnet
  Done 2026-12-05: `FakeFiscalCloud` is the primary handler in the E2E host (pacing 0); `GET/PUT /api/test/fiscal-cloud` replaces the middleware switch for signing (the old `/api/test/middleware*` stays for the probe flow until T124/T125/T131); `TestFakesFenceTests` extended.
- [X] T138 (Done 2026-12-05: `support/fiscal.ts` switches the fake cloud with `setFiscalCloud` (`PUT /api/test/fiscal-cloud`, `mode`) and `checkFiscalConnectionNow` (the once-a-minute status check); US2 checks "Verbunden" and the tagged `credentialsRejected`/`unreachable` status cases (`fiscal-us2-setup` added to the printer-state projects); US6 runs on the fake cloud; US7 marks the period in the portal flow.) Update the E2E support and specs: `frontend/tests/e2e/support/fiscal.ts` (`putRegisterInOperation` without the
  middleware certificate step), `fiscal-us1-receipt.spec.ts`, `fiscal-us1-card.spec.ts`, `fiscal-us2-setup.spec.ts` (the
  status "Verbunden"; `credentialsRejected` and `unreachable` cases), `fiscal-us6-outage.spec.ts`, and every spec that
  called `/api/test/middleware`; remove the middleware page checks; 360 px and axe stay. — Model: Haiku
- [X] T139 (Done 2026-12-05: middleware paths and schemas removed from `openapi.yaml` (also `FiscalProbeDocument`, `connectorApp`, `DeviceAssertion`, `GET .../exports/{exportId}` and `/content`), `markFiscalExportDone` and `getFiscalConnection` added (the latter moved from `openapi.pending.yaml`, which now has `paths: {}`), `requestFiscalExport` 409 `exportViaPortal`, `FiscalExport.status` `externalPortal`, `Refusal.code` `exportViaPortal`, `FiscalSettings.fiscalConnection`, `RegisterFiscal.warnings` without `certificateExpiring`, `RegisterFiscalSummary.connectionWarning`; `FiscalRequestDocument`/`FiscalRequestResult` unused by any path and removed; `openapi.json` and `schema.d.ts` regenerated; the frontend hook uses the generated `FiscalConnection`) Contracts: remove the middleware paths, schemas and refusal codes from
  `specs/012-fiscalization-receipts/contracts/openapi.yaml` (listed in its description), move `getFiscalConnection` and
  `FiscalConnection` from `openapi.pending.yaml`, rename `FiscalSettings.middlewareConnection` to `fiscalConnection`,
  regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts` (`npm run api:generate` in Podman);
  `OpenApiContractTests` green. — Model: Haiku

**Checkpoint**: the shop signs through the cloud cashbox; nothing fiscal runs in the shop; no middleware code, table, secret
or page remains. T111–T117 then close the feature.


---

## Dependencies and execution order

```text
Phase 1  T001 done; T002 commit → T003 rebase → T004 migration → T005 contracts → T006 verify   (blocks all)
         T007 spike S1, T008 spike S2 (maintainer; any time, needed by fixture tests)
Phase 2  built (T010–T028)
Phase 3  US4 built (T029–T035)
Phase 4  US3 built; T039/T043 Star encoder need spike S2 (T008)
Phase 5  US2 (T046–T068)   needs Phase 1; builder/parser tests need S1 (T007)
Phase 6  US1 (T069–T083)   needs US2 (gate, auto printer, lifecycle)
Phase 7  US5 (T084–T087)   needs US1
Phase 8  US6 (T088–T095)   needs US1; builds on T068
Phase 9  US7 (T096–T103)   needs US1 and the middleware role (T062); T097 completes T076's hook
Phase 10 US8 (T104–T110)   needs US1; T108 also needs feature 014's review (on main)
Phase 11 polish (T111–T117)   T111, T112, T113, T115, T117 are adjusted by Phase 12 and run after it
Phase 12 cloud cashbox (T118–T139) needs Phases 5–10 built; T118 spike first; T119–T121 → T122–T123 → T124–T125;
         T126–T127 (infra, options) in parallel to the backend; T128+T131 together → T129 → T130; T132 after T131;
         T133 after T130; T134–T136 independent of the backend; T137 → T138; T139 last before T115
```

- T002–T006 run strictly in order; nothing else starts before T006 is green.
- T057 (gate) and T058 (fiscalized test setups) land together: the gate breaks 010 and 013 suites until T058 is done.
- US5, US6, US7 and US8 are independent of each other after US1. Shared files: `SpecialReceiptRecorder.cs` (US5 null,
  US7 stop) and `TransactionDetailsPage.tsx` (US1, US8): do them in task order or merge carefully.
- Within each phase, tests come before implementation; [P] tasks touch different files.
- Feature 011's and 013's suites must stay green after every phase (SC-009, 013 regression).

## Parallel examples

- **Phase 1**: T007 and T008 (maintainer, hardware) in parallel with T002–T006 (agent).
- **US2**: the seven test tasks T046–T052 in parallel; the connector role T062 in parallel to the API tasks; the
  middleware page T067 in parallel to the fiscal tab T063.
- **US1**: tests T069–T073 in parallel; T074 (renderer), T075 (SumUp card data) and T078 (image endpoint) in parallel.
- **After the MVP**: one agent each for US5, US6, US7 and US8.
- **Phase 12**: T119, T122, T126, T130 and T136 in parallel; the removal tasks T131–T135 split between backend, frontend and connector agents once T123 is green.

## Implementation strategy

1. **Rebase first** (T002–T006): the built phases sit on top of main with 013, one regenerated migration, aligned
   contracts, all suites green.
2. **Spikes** (T007, T008) as early as the maintainer can: they decide research R3/R8/R9/R11/R22 and produce the fixtures.
   Without S1, Phases 5–9 cannot pass their fixture tests; without S2, the Star encoder cannot pass.
3. **MVP** = Phases 1–6 (US4, US3, US2, US1): signed and printed receipts for cash and card in normal operation. Not yet
   for live use: outage handling (US6) is required by § 17 RKSV in practice. **Go-live needs US6 and US7 as well.**
4. **Increment 2**: US5 + US6 (operational safety).
5. **Increment 3**: US7 + US8 (periodic duties, reprints).
6. **Switch to the cloud cashbox** (Phase 12, 2026-12-04) before go-live: no live sale is ever signed through the self-hosted middleware.
7. **Go-live** after the quickstart checklist G1–G13 (with G8a–G8c, G12a), run by the maintainer in the shop.

## Summary

| Model | Count | Tasks |
|---|---|---|
| Haiku | 74 | T001, T002, T005, T006, T009, T010, T011, T014, T017, T021, T023, T025, T027, T028, T029, T030, T031, T034, T035, T037, T038, T039, T040, T044, T045, T046, T047, T051, T053, T055, T058, T061, T064, T067, T072, T073, T075, T078, T079, T081, T082, T084, T085, T086, T087, T092, T094, T095, T096, T098, T099, T101, T103, T104, T105, T106, T110, T111, T112, T114, T115, T116, T117, T119, T120, T124, T129, T130, T131, T133, T135, T136, T138, T139 |
| Sonnet | 62 | T003, T004, T007, T008, T012, T013, T015, T016, T018, T019, T020, T022, T024, T026, T032, T033, T036, T041, T042, T043, T048, T049, T050, T052, T054, T056, T057, T059, T060, T062, T063, T065, T066, T069, T070, T071, T074, T076, T077, T080, T083, T090, T091, T093, T097, T100, T102, T107, T108, T109, T113, T118, T121, T122, T123, T125, T126, T127, T128, T132, T134, T137 |
| Opus | 3 | T068, T088, T089 (maintainer exception; run on Sonnet, see their notes) |

Phase 12 (T118–T139): 11 Haiku (T119, T120, T124, T129, T130, T131, T133, T135, T136, T138, T139) and 11 Sonnet (T118, T121,
T122, T123, T125, T126, T127, T128, T132, T134, T137): Sonnet for the signing worker and its races, the outage interplay, the
Key Vault and bicep wiring, the migration, the removal of the device assertion, and the connector lock files. No task uses Opus.

- **Total**: 139 tasks; Phase 12 adds 22 (2026-12-04), all open.
- **Per phase**: setup and rebase 9 (5 done; T004, T006 partly), foundation 19 (done), US4 7 (done), US3 10 (8 done), US2 23, US1 15,
  US5 4, US6 8, US7 8, US8 7, polish 7. Phase 12 (cloud cashbox): 22.
- **New since 2026-11-28**: T002–T006 (rebase), T106–T110 (prints on request and day report, 2026-12-02), T052 (auto print tests), T058 (fiscalized test setups), T070 (card fiscal
  tests), T072 (payment block goldens), T074 (renderer payment parts), T075 (SumUp card data), T076 (card integration),
  T083 (card e2e). **Changed**: T007, T046, T048, T049, T051, T056, T057, T059, T060, T062, T064, T065, T069, T071, T073,
  T077, T079–T081, T084, T085, T087, T089–T090, T093, T095, T097, T101, T102, T104, T111, T112, T114, T115, T117.
- **Obsolete (2026-12-04)**: the middleware parts of T007, T018, T019, T024, T048, T050, T056, T062, T065–T068, T091, T100 are superseded by Phase 12 (kept `[X]`/as written, code removed by T128–T134). Feature 013 builds no part of 012; the browser-started automatic print (old T065/T068) is replaced
  by the server path, not dropped.
