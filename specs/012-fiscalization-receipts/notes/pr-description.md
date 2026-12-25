# PR description: feature 012, fiscalization and receipts

**Proposed PR title** (Conventional Commits, becomes the squash subject):
`feat(fiscal): fiscalization and receipts with the fiskaltrust cloud cashbox`

**Status of this PR.** The Star raster encoder (spike S2: T008, T039, T043) is **not part of this PR**; the maintainer decided to
merge without it and to do it afterwards (see "Not in this PR"). Until it lands, receipts cannot be printed on a real TSP143. The
go-live checklist (below) is open for the maintainer. The branch is rebased onto `origin/main` at `3a5f072` (#131) and squashed into
one commit (see "Rebase").

The repository has no pull request template file (no `.github/pull_request_template.md` on `main` or in this branch), so the
headings below are the ones this description uses. Align them with the template if one is added.

## Summary

Feature 012 adds fiscal signing (RKSV, Austria) and fiscal receipts to the point of sale:

- every sale, cancellation, deposit, withdrawal and null receipt is signed and printed on a receipt printer next to the register;
- a register is put into fiscal operation by an Admin (queue connection, start receipt, FinanzOnline steps done in KILIAN);
- receipts for card sales show the card brand and the last four digits (see the amendment of feature 013 below);
- signing goes through **fiskaltrust's cloud cashbox**, called directly by the KILIAN backend over HTTPS. Nothing fiscal runs in
  the shop any more: no middleware, no print-server service, no connector role for fiscal purposes (Phase 12, switch decided
  2026-12-04).

Printing, receipt layout, outage handling, company data, the card integration (feature 013) and the day closing (feature 014)
stay as built. The feature is not live: the go-live checklist G1–G13 is for the maintainer in the shop.

## Summary per user story

- **US1, signed receipt for every sale (P1).** A completed sale is signed and its receipt prints without a further action. The
  receipt shows the mandatory content, the company data, the QR code, every tax rate, discounts, payment (cash with change,
  card parts with SumUp reference and "{Marke} •••• {letzte 4}"). Cancellations print "Storno" referring to the original.
  A card payment that succeeds after the screen was closed is signed and printed by the server; a payment left "unklar" is
  signed but not printed automatically, and "Beleg drucken" prints it later.
- **US2, put a register into fiscal operation (P1).** The Admin enters the queue identifier in the "Fiskalisierung" tab; KILIAN
  checks the cloud connection, shows the Kassen-ID and the certificate serial, guides through the FinanzOnline steps, creates
  the start receipt and records the check with the BMF app. Sales are refused until the register is in operation. A queue
  connected to one register cannot be connected to another. Only Admins see the tab.
- **US3, receipt printers (P2).** A receipt printer is a printer of model "TSP143" (type "Bondrucker") in feature 011's printer
  management. Registers choose it in their master data (several registers may share one). Deleting it is refused and names the
  registers. Label print dialogs never offer receipt printers.
- **US4, company data on receipts (P2).** "Firmendaten" holds name, address, UID, contact data, header and footer, and the logo
  (PNG, JPEG or SVG up to 2 MB, shown in black and white at receipt width). A start receipt is refused while name or address are
  missing. Copies of older receipts keep the data stored with them.
- **US5, clear transaction types and null receipt (P3).** "Einlage", "Entnahme" and "Nullbeleg" are disabled while the basket
  holds lines, with a hint. An empty basket can print a null receipt (0,00 €) that changes neither balance nor turnover.
- **US6, keep selling when signing fails (P3).** During a device or connection outage each receipt prints with the caption
  "Sicherheitseinrichtung ausgefallen", the registers show the outage, and sales continue. Receipts that were not signed in time
  are signed late in recording order. A "Sammelbeleg" or "Ausfall-Nacherfassung" ends the outage. An outage longer than 48 hours
  shows a warning, and the Admin records the FinanzOnline report.
- **US7, monthly and yearly receipts, DEP export, end of operation (P4).** The monthly receipt is printed with the day closing of
  the last day of the month (created before the first transaction of a new month if no closing happened); December gives the
  yearly receipt and a reminder to check it. The DEP export is done **through the fiskaltrust portal** (see the spike results);
  KILIAN records the export with "Als exportiert markieren" and reminds after three months. The stop receipt ("Schlussbeleg")
  takes a register out of operation; it is refused while a business day is open.
- **US8, print on request, day report (P5).** "Beleg drucken" in the review, in the transaction details or in the cash movement
  confirmation prints the original if none was printed successfully, otherwise a copy marked "BELEGKOPIE". Deposits and
  withdrawals print only on request. The day closing can print the day report with denominations ("Tagesbericht drucken", off by
  default); a failed report does not undo the closing and can be printed again.

## Switch to the fiskaltrust cloud cashbox (decision 2026-12-04)

- The backend signs through fiskaltrust's **CloudCashBox** for Austria: `FiscalCloudClient` (typed HTTP client, 3 s connect and
  10 s whole-call timeout) and the in-process `FiscalSigningWorker`. One worker per queue across replicas, claimed by a 30 s lease;
  no database transaction is held across a call; no timer while idle.
- Only the **bare cashbox**. The "Carefree" bundle and the `AT_FON_NOTIFICATION` entitlement are not ordered, so KILIAN does not
  talk to FinanzOnline. The FinanzOnline duties stay manual (registration, start and yearly receipt checks, outage report above
  48 hours, DEP storage).
- Price: about EUR 74 a year (as documented by fiskaltrust; the maintainer states the same). Burst limit: about 30 receipts a
  minute. The catch-up paces sign calls at least 2,2 s apart while several receipts are pending.
- Credentials: Key Vault secrets `fiskaltrust-cashbox-id` and `fiskaltrust-access-token`, read through Container Apps secret
  references into `Fiscal__CashBoxId` and `Fiscal__AccessToken`. `Fiscal__PosSystemId` and `Fiscal__BaseUrl` are plain settings;
  everything sits behind the `fiscalEnabled` parameter (`main.bicep`, `containerapp.bicep`, `infra/env/*.bicepparam`; sandbox
  URL in dev, production URL in prod). Nothing in the database, the API, the UI, history, exports or logs holds the values
  (test T111, see "Bugs found late").
- The status is a computed value with the last echo result stored in one row (`FiscalConnectionStates`); `GET /api/fiscal/connection`
  refreshes at most once a minute.

## Removed in Phase 12 (T128 to T139)

- The middleware connection: its endpoints (`/api/fiscal/middleware-connection`, the connector endpoints `/api/fiscal-connector/*`),
  the admin page, its link and its history entries. `HistoryEntityType` value 12 of this branch's earlier history is gone; main now uses 12 and 13 for customers and discount levels.
- The tables `MiddlewareConnections`, `MiddlewareConnectionStates` and `FiscalProbes`: they never reach main's schema, so the squashed
  migration `Fiscalization` neither creates nor drops them; it adds `FiscalConnectionStates`.
- The connector's middleware role: `backend/src/Kilian.LabelConnector/Fiscal/`, the `Connector:Role` switch, the `sign`, `probe`
  and `export` doorbells, the `ProtectedData` pin and the DPAPI fiscal secrets; `install.ps1` and `uninstall.ps1` lose `-Middleware`,
  `-MiddlewareId` and `-ConfigureFiscal`.
- The doorbells `sign`, `probe` and `export` and the middleware user `middleware-<id>`; the fiscal audience of the device assertion
  and the middleware key credential (printers keep feature 011's design).
- The `certificateExpiring` warning of the middleware certificate, and the test fakes `TestMiddleware` and `FakeMiddlewareConnector`.
- The DEP export as a relay: the export is done in the fiskaltrust portal and marked in KILIAN (T125, variant B).

## Rebase onto main (research R24)

The 57 commits of the branch were squashed into one commit and rebased onto `origin/main` at `3a5f072` (#131, code-structure cleanup),
which is past customers (#130, feature 015), #115, #116 and the license commit. Replaying the commits one by one gave 28 conflicts in
the first; the repository squash-merges, so one conflict resolution is enough. A local branch `backup/012-pre-squash` keeps the
57 commits (not pushed). Conflict resolutions (main wins where it was not a 012 change):

- **Migrations**: main's migrations and model snapshot are kept as they are, up to `20261211164436_AddCustomers`. The two migrations of
  this branch (`Fiscalization` and `RemoveMiddlewareConnection`) are replaced by **one** new `Fiscalization` migration generated after
  main's last one. The generator output was edited by hand for data safety: `LabelPrintJobs` is renamed to `PrintJobs` with its rows
  (instead of drop and create), the RKSV categories of existing tax rates are filled, and every existing register gets a fiscal
  state. `has-pending-model-changes` reports no pending changes.
- **#131 moved files**: entity configurations are now `IEntityTypeConfiguration` classes (ours: `Fiscal*Configuration`, `Company*`,
  `ReceiptPrintConfiguration`, `PrintJobConfiguration`, `FiscalModel`); the OpenAPI additions are in the new
  `Hosting/OpenApi/OpenApiFiscalSchemas.cs`; domain code returns `DomainRefusal` (`FiscalGate` was converted); sales go through
  `SaleRecorder`, `SaleCancellation` and `SaleValidation`; the register, tax rate and printer endpoints go through
  `ResourceUpdatePipeline` and `PrinterService`. The frontend routes and admin tiles are entries of `app/appRoutes.tsx`
  (`/admin/firmendaten`, `/admin/kassen/:id/fiskalisierung`); the German texts of this feature are in `i18n/de/fiscal.ts`.
- **History enum**: main took `Customer = 12` and `DiscountLevel = 13`; `CompanyProfile` is now 14.
- **Permissions**: `companyProfile.manage` and `fiscal.manage` come after `discountLevels.*`; they are added to the `Permission` enum of
  feature 015's contract (merged after 013's), which the contract test checks.
- **Design documents**: "Firmendaten" is section 3u (main's 3s is "Kunde in der Kassa"); versions follow main's.
- **Generated files** were regenerated, not merged: `openapi.json`, `schema.d.ts` and the `packages.lock.json` files (the connector's
  lock is main's, with its `win-x64` entries).
- **Tests**: the e2e specs of 012 were adapted to main's UI (line discount dialog, article path `/artikel/:id`, `lib/formatEuro`,
  `components/Pagination`); main's customers journey 2 keeps the register's receipt printer when it assigns the card terminal.
- `alerts.bicep`: both alerts (maintenance job and the open fiscal outage) are kept.

## Not in this PR

Star TSP143 receipt encoder (T008 spike S2, T039, T043). Deferred to a follow-up after merge; the server side, the connector's
placeholder encoder and the rest of the receipt path are in this PR.

- The Star driver routes RAW jobs as text, so the raw raster stream is not confirmed to print as graphics on a TSP143.
- Candidate streams and the RAW sender are in `backend/tests/Fixtures/star` (`s2_star_streams.py`, `send-raw.ps1`).
- Next step: a "Generic / Text Only" queue on the same USB port, or the Star Configuration Utility, then the calibration print of S2.

## Amendment of feature 013, "Personal data"

Feature 013's spec ("Personal data") now says that feature 012 stores the card brand and the last four digits with the receipt
and prints them on it, never in logs (maintainer decision 2026-11-30). The first sentence of the same bullet was reworded to:
KILIAN never sees or stores full card numbers, expiry or security codes; it stores only brand and last four digits.

## Spike S1: fiskaltrust cloud sandbox (T118, recorded 2026-12-09)

Run with `backend/tests/Fixtures/fiskaltrust/s1_cloud_capture.py` against the sandbox (credentials from environment variables;
the script redacts them and the queue's encryption key before saving). Results (research R9 and R26):

- Echo `201`. Sign: first send `201`, same operation id with an identical body `200` (same body), same id with a changed body `409`.
- Lookup `0x8000` on an existing sale: `201` with the stored receipt. Lookup of an unknown reference: `400` with a problem body
  and no `ftState`. The lookup of an unknown receipt is closed as "not found" (see "Bugs found late").
- Late flag `0x0001`: `201`. The `ftState` low bits do not mark late receipts; the request flag decides `SignedLate`.
- Latency of 13 fresh sign calls: p50 713 ms, p95 about 1,1 s, max 1,2 s, against the 3 s budget. Calls came from one machine one
  after another, so this says nothing about concurrent load.
- QR code: present on sale, return, cancellation, card, split and cancellation-card receipts; absent on start, deposit and withdrawal
  receipts.
- Status journal: `200`, with the queue list, the SCU of the sandbox and the cashbox's ZDA. It carries the queue's receipt
  encryption key: that value is never stored or logged in KILIAN (the capture script redacts it, and the secret and log tests
  check it).
- DEP-7 journal (`ftJournalType 0x4154_2000_0000_1002`): **HTTP 500** on all three variants (today, last seven days on queue 1,
  last seven days on queue 2). The status journal (`…1000`) on the same cashbox answers `200`, so credentials and endpoint work.
  **Decision**: the DEP export is done through the fiskaltrust portal, and KILIAN records it ("Als exportiert markieren", variant B).

### Open points of research R26 (not answered by S1)

- Burst limit (`429` and `Retry-After`): not measured; the script did not provoke it. The back-off is built, but not checked against
  the real answer.
- Device failure: cannot be provoked in the sandbox. The device-failure fixtures stay provisional.
- DEP-7 journal `500`: to ask fiskaltrust support (question in R9): whether `POST /v2/journal` serves the DEP-7 export on the CloudCashBox
  for Austria, with which `ftJournalType` and request fields, and whether it needs another product or entitlement.
- Kassen-ID before the start receipt: not answered (the journal was read after the start receipt). The connection step does not
  ask for a Kassen-ID manually; a mismatch is found from the status journal.
- Price per cashbox or per queue: not stated; the documented price (about EUR 74 a year) is used.
- Production cloud (`possystem-api.fiskaltrust.eu`): not called. Signatures in the sandbox are not fiscally valid, so the BMF
  Belegcheck app cannot check them.

## Spike S2: Star TSP143 (T008), NOT DONE

Spike S2 needs the shop's TSP143 and the maintainer (T008 is open). Its tasks depend on it and are open:

- T039 (connector tests `StarRasterEncoderTests.cs`) and T043 (implementation of `StarRasterEncoder.cs` from the recorded bytes).
  Until T043 lands, the receipt encoder is the placeholder `UnimplementedReceiptEncoder`
  (`backend/src/Kilian.LabelConnector/ReceiptEncoder.cs`): receipts cannot be printed on a real TSP143.
- Not verified on hardware: full width, the cut, the QR code read by the BMF app, umlauts and `€`, the spooler status flags
  and the "Generic / Text Only" fallback. The golden `calibration.star` does not exist yet.

**What this means for the PR** (the encoder is a follow-up task, decided by the maintainer): the signing, storage and the rest of the server side are built and tested without a printer, but
receipts on a real receipt printer are not complete. The receipt printers (G3, G6, G8 in the checklist) cannot be checked until S2
and T043 are done.

## Verification

Run on 2026-12-25 in Podman on the rebased branch, as `CLAUDE.md` requires (counts as reported; no log file is committed):

- Backend (`dotnet test backend`, SQL via `azure-sql-edge`): connector 184 passed (1 skipped); unit 1 878 passed; import 301 passed;
  integration 2 817 passed, 6 skipped (Key Vault, which needs Azure). In the full run `OpenApiContractTests.Schemas_MatchTheContract`
  failed (the new permissions were missing in feature 015's contract; fixed, passes) and `CustomerEraseRaceTests` (two tests of feature 015)
  failed under load; both pass when run alone, and are not changed by this branch.
- Migrations: `dotnet ef migrations has-pending-model-changes` reports no pending changes.
- Infrastructure: `az bicep lint`, `build` and `build-params` pass in Podman for `infra/`.
- Frontend: vitest 2 740 passed; `tsc -b`, eslint and prettier clean (one eslint warning in `ProceedsAccountFormDialog.tsx`, which is main's).
  `npm run api:check` is up to date.
- Image e2e (`kilian:ci` built with `podman build`, Playwright 1.64.1, phone, desktop and camera projects): 394 passed and 5 skipped in
  the first full run. The 10 failures were fixed: 9 were 012 specs or main's customers journey that needed the merge adaptations above,
  and one is the known `us2-shell` text test. After the fixes the affected specs pass (repeated twice); the printer-state projects
  pass (22). The retention project's journey 5 passes on a fresh database; journey 7 (the maintenance job) needs the container CLI of CI's
  runner and could not run in this setup. Failing on `main` as well
  and not caused by this branch: `us2-shell` ("all visible text is from the German list": the line "Version local" of a local image
  build, which CI builds with the commit sha).
- `NuGetAudit` was switched off for the local runs (`-p:NuGetAudit=false`): `YamlDotNet` 18.1.0 has a new high severity advisory
  (GHSA-r5w3-c3gf-w53h, NU1903), which fails the restore with warnings as errors, on `main` as well. It is not changed in this PR.
- Local runs used `azure-sql-edge` on Apple silicon, as `CLAUDE.md` prescribes. CI keeps SQL Server 2022; the CI run is for the
  maintainer.

### List and register performance (T113, Podman, `Category=Performance`)

- `next` pick (the signing queue): index seek on `IX_FiscalReceipts_Pending`, 1 row read, 6 logical reads, 20 ms; whole `NextAsync` 45 ms.
- `getRegisterFiscal`: median 10,6 ms (max 21,9 ms). `GET /api/registers/{id}`: median 12,0 ms. `GET /api/registers`: median 11,1 ms
  (limit 1 s). Seed: 54 750 sales with receipts, requests and prints.
- `Queued` print poll: filtered index scan of 10 rows, 2 logical reads, 6 ms, independent of the 54 740 prints.
- Catch-up of 100 receipts at 300 ms per sign call with the production pacing: order kept, every gap at least 2,5 s; first to last
  call at least 247,5 s on the virtual clock (about 4 minutes in production).
- Two workers over one database and one fake cloud, three queues of 20 receipts: at most one sign call in flight per queue, 60
  distinct operation ids, per-queue order kept.

## Bugs found late and fixed

- **Signing worker retry race**: a failing sign call undid a retry that was already queued, and a wake-up could be missed. Fixed in
  `FiscalSigningWorker.cs` (commit `f334d8c`), with a test in `FiscalSigningWorkerTests.cs`.
- **Cashbox id echoed in stored answers**: the cloud echoes `ftCashBoxID` in its response, and the answer was stored with it. Found by
  the secret scan (T111, `CredentialLeakTests`, commit `322fef5`); `FiscalCloudClient` now stores the placeholder instead. The status
  journal's encryption key is never stored or logged.
- **Lookup of an unknown receipt**: the cloud answers HTTP 400 with a problem body and no `ftState` (spike S1). The parser threw
  `invalidResponse`, so the receipt stayed pending. Fixed in `FiscalRequestService.cs`: a lookup answered with 200, 400 or 404 and
  no usable `ftState` is closed as "not found" and the late request is handed out. Test:
  `OutageTests.Lookup_AnsweredWithAProblemBodyWithoutFtState_IsClosedAsNotFound_AndNextHandsOutTheLateRequest`.
- **Two UI regressions at 360 px** (commit `8ca7be5`): the connection status line overflowed at 360 px (it now wraps), and the sale page
  had no room for the print toast above the status bar (it now keeps room). Earlier, the visually hidden table headers of the fiscal tab
  caused a horizontal overflow at 360 px (`63e81a7`, `2089a15`).

## Deviations from the plan

From `specs/012-fiscalization-receipts/notes/deviations.md` and the task notes:

- T015: the implementation was written before its tests (not test-first). Ten tests were added afterwards and pass; they were never
  seen red. `LabelPrivacyTests` was adjusted for the new `kind` property.
- T010/T011: deviations from data-model.md: `MiddlewareConnection.SingleId` (retired later), `LogoPbm` as `varbinary(max)` with a check of
  16 000 bytes, a third branch in `CK_RegisterTransactions_SaleColumns`, the 400-day check of `FiscalExports` as `< 400`, and all-or-none
  stamps on `ReceiptPrints`.
- T012: the two new permissions were added to feature 011's contract `Permission` enum, temporarily.
- T017 and T038: the Star raster encoding is a placeholder until S2 (T008); T039 and T043 are open.
- T021: the ECC level of the QR code comes from `QrCode.EncodeText(…, Ecc.Medium)` and may be boosted.
- T022: German texts written without contract wording, for the maintainer to review (`fiscal.refusal.startReceiptExists`,
  `confirmationMismatch`, `exportRange`, `exportNotReady`, `missingRksvCategory`, `middlewareAssertionInvalid` (retired with the
  middleware), `printers.refusal.notLabelPrinter`, `company.error.vatId`, `company.refusal.invalidPbm`, `company.logo.dithering`, and the
  model label "TSP143 (Star)").
- Outage log templates: `FiscalOutage opened {RegisterId} {OutageId} {Kind}` and `FiscalOutage ended {RegisterId} {OutageId}`, to
  match the T018 alert.
- T029: "Firmendaten" is the first admin sidebar link. The shared API client gained `ifNoneMatch` and `sendForBlob`.
- T030: the data-changing E2E flow runs in the phone project only (one company record; the projects share one database).
- T037: the register `PUT` replaces `receiptPrinterId` (missing or null clears it). An unknown printer answers 404 `printerNotFound`, a
  non-GUID id 400 `invalidValue`. Register responses carry `receiptPrinter {id, name, status}`, richer than the planned `PrinterRef`.
- T039: the shared `SearchableSelect` gained an optional `detail` (backwards compatible). Label printers show their type too.
- T068, T088, T089: these were planned as Opus tasks (maintainer exception of 2026-11-21). They ran on Sonnet, because `CLAUDE.md` now
  says "Never use Opus" (see "Model escalations").
- Phase 12, T119: the typed errors are tested, but a 409 is passed back unchanged, not as a typed exception.
- Phase 12, T120: a missing cloud setting leaves signing "Nicht eingerichtet" and the app runs (FR-008); only a malformed base URL stops
  the start. The plan said validation fails at start for any missing value.
- Phase 12, T124: no manual Kassen-ID input (`cashBoxIdentification`) was added; the Kassen-ID comes from the queue's status journal.
- Phase 12, T125: DEP export through the portal (variant B); the cloud journal call, the export doorbell and content storage were removed.
- Phase 12, T128: `HistoryEntityType` 12 retired; the number stays reserved.
- Phase 12, T129: `RegisterFiscalSummary.connectionWarning` added (not in the task text) for the admin list.
- Phase 12, T138: `fiscal-us2-setup` also runs in the printer-state projects (the status checks of US2).

## Model escalations

- **Haiku to Sonnet escalations**: none recorded in `tasks.md` or the notes. No task failed twice on Haiku.
- **Opus to Sonnet**: T068, T088 and T089 were planned for Opus under the maintainer's 2026-11-21 exception. They were run on Sonnet
  instead, because `CLAUDE.md` now says "Never use Opus" (T116 recorded this and dropped the proposal to change `CLAUDE.md`).
- Tasks marked "Model: Sonnet" in `tasks.md` were planned that way from the start; they are not escalations.

## Not run or not verified

- Spike S2 and everything that needs a TSP143: not run (T008 open; T039 and T043 open).
- Burst limit (`429`, `Retry-After`) against the real cloud: not measured.
- Device failure against the real cloud: not testable in the sandbox; covered by the fake (`FakeFiscalCloud`) only.
- DEP-7 journal through the cloud: returns `500` in the sandbox; the export is through the portal, not automated.
- Stage B of spike S1 (a dev KILIAN against the sandbox: sale, card, cancellation, deposit, day closing, export): not recorded as done.
- BMF Belegcheck app verification of any signature: not done (sandbox signatures are not valid for it).
- Production cloud: not called.
- Real Windows install of the connector: the PowerShell scripts were parse-checked in Podman; not installed on a Windows machine.
- Monthly receipt at a month's last day, the 49-hour outage warning and `queueUnknown` in E2E: integration tests only (no test clock in E2E).
- The CI run with SQL Server 2022: not run locally (`azure-sql-edge` was used).

## Go-live checklist (for the maintainer, not run)

From `specs/012-fiscalization-receipts/quickstart.md`, section 3. Record the outcome of each step in the go-live release.

| # | Step |
|---|---|
| G1 | Clear the test data (`kilian-import --clear-test-data`), check the registers are empty |
| G2 | fiskaltrust and Azure: order the **bare cloud cashbox** (no Carefree, no FinanzOnline notification). Put cashbox id and access token into the Key Vault secrets `fiskaltrust-cashbox-id` and `fiskaltrust-access-token`. Set `fiscalEnabled`, the POS system id (`fiscalPosSystemId`) and the base URL (`fiscalBaseUrl`) in the infrastructure parameters; redeploy. On the print server uninstall any old fiskaltrust Middleware and the `KilianFiscalMiddleware` service. Check: status "fiskaltrust: Verbunden", a label prints, no secret on any screen or in any log |
| G3 | "Drucker": create each TSP143 (model "TSP143"), install its connector installation (`-Model TSP143`), upload the certificates. Status "Bereit" (depends on S2) |
| G4 | "Firmendaten" complete; logo checked in the preview |
| G5 | Tax rates: every active rate has an RKSV category |
| G6 | Per register: assign the receipt printer, connect the queue, mark the FinanzOnline steps (SCU once, register), create the start receipt (depends on S2) |
| G7 | Check each start receipt with the BMF Belegcheck app and mark it checked; status "In Betrieb" |
| G8 | Sale with all tax rates, a discount and a return; then a cancellation, a deposit, a withdrawal and a null receipt; the BMF app verifies each QR |
| G8a | On a real SumUp Solo: a card sale, a split sale and the cancellation of the card sale; each receipt shows the payment parts, the SumUp code and "{Marke} •••• {letzte 4}" |
| G8b | Card sale, then close the browser tab before the terminal reports success: the receipt prints anyway |
| G8c | A deposit (nothing printed), then "Beleg drucken"; reprint a sale from the review's "Belege": "BELEGKOPIE" |
| G9 | Two registers on one shared printer: 10 alternating sales, 10 complete receipts |
| G10 | Cut the shop's internet connection, make one sale, restore it: outage receipt plus copy, late-signed within 10 minutes, "Ausfall-Nacherfassung" printed |
| G11 | Printer out of paper during a sale, then "Beleg drucken": error with action; the original prints after refilling |
| G12 | DEP export of the day through the fiskaltrust portal, marked in KILIAN, stored on the external medium |
| G12a | Close the day "Nach Stückelung" with "Tagesbericht drucken"; next morning compare the report with the drawer |
| G13 | Note the printers' certificate renewal dates, the access token expiry (if any) and the yearly receipt check deadline (15 Feb) in the operations calendar |

The yearly receipt check, the FinanzOnline registration steps and the outage report (above 48 hours) stay manual, because the bare
cashbox has no FinanzOnline notification.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
