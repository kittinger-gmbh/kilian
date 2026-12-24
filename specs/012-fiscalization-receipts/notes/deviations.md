# Deviations and notes for the PR description (feature 012)

- T015 (Sonnet): implementation was written before its tests (not test-first, Constitution I). The 10 tests in
  `ReceiptJobTests.cs` were added afterwards and pass; they were never observed red. Existing test
  `LabelPrivacyTests.JobDocumentAndDoorbell_CarryNoUserDataNoNamesNoEans` was adjusted to allow the new `kind` property.
- T010/T011 deviations from data-model.md, applied to the data model: `MiddlewareConnection.SingleId`, `LogoPbm`
  `varbinary(max)` + `CHECK (DATALENGTH <= 16000)`, `CK_RegisterTransactions_SaleColumns` third branch, `FiscalExports`
  400-day check `< 400`, `ReceiptPrints` stamp all-or-none (automatic prints need a fixed system id).
- T012: the two new permissions were added to feature 011's contract `Permission` enum (temporary, until T023 removes
  the 012 `IMPLEMENTATION_PENDING` marker).
- T017: Star raster encoding is a placeholder (`UnimplementedReceiptEncoder`) until spike S2 (T003) provides the bytes (T038).
- T021: receipt renderer follows the test-file API; ECC via `QrCode.EncodeText(…, Ecc.Medium)` may boost ECC level.
- T022: German texts written by the agent without contract wording (for maintainer review): `fiscal.refusal.startReceiptExists`,
  `confirmationMismatch`, `exportRange`, `exportNotReady`, `missingRksvCategory`, `middlewareAssertionInvalid`,
  `printers.refusal.notLabelPrinter`, `company.error.vatId`, `company.refusal.invalidPbm`, `company.logo.dithering` label,
  model label "TSP143 (Star)".
- Plan fix: outage log templates `FiscalOutage opened {RegisterId} {OutageId} {Kind}` / `FiscalOutage ended {RegisterId} {OutageId}`
  (to match the T018 alert).
- Model policy: Opus allowed for three tasks (maintainer instruction for this feature) – deviates from CLAUDE.md.
- T039: shared `SearchableSelect` gained an optional `detail` (backwards compatible, design-guidelines 3i). New texts
  `printers.queue.column.receipt`, `printers.queue.clear.bodyReceipt`, `registers.form.noReceiptPrinterOption`.
  Label printers now also show their type on details/printer page/start card.
- T029: "Firmendaten" is the first admin sidebar link (order not fixed by the spec). Shared API client gained
  `ifNoneMatch` and `sendForBlob`. Debounce test rewritten with fireEvent + async fake timers (same assertions).
- T030: the data-changing E2E flow runs in the phone project only (single company record, projects share one DB).
- T037: register PUT is a full replace for `receiptPrinterId` (missing or null clears it). Unknown printer → 404
  `printerNotFound` (feature 011 style, unlike other register references that answer 409 errors.<field>). A non-GUID
  id → 400 `invalidValue`. Register responses carry `receiptPrinter {id, name, status}` (`ReceiptPrinterRef`), richer
  than the planned `PrinterRef` in openapi.pending.yaml.
- T032: the "receipt job only to its printer / 410" part was already covered by T015's ReceiptJobTests; one regression
  guard added.

## Verification 2026-12-02 (T006)

Run on the rebased branch, commit `2a8efcd`, exported with `git archive` (uncommitted edits of other agents excluded).

Backend and frontend (counts measured by the maintainer session):

- Backend connector 182 (+1 skipped), unit 1487, import 301, integration 2126 (+6 skipped).
- Frontend unit 2233, typecheck and lint clean.

Image e2e, first run (`kilian:ci` built with `podman build` from the export, CI environment of `.github/actions/e2e-setup`, Playwright 1.64.1; SQL Server replaced by `azure-sql-edge` on Apple silicon; one SQL database for the whole suite): 325 tests, 293 passed, 27 failed, 5 skipped; 22 stayed red after a rerun. Several of these were artefacts of the single shared database.

### Classification 2026-12-03 (main against branch, fresh database per run)

Images built with `git archive` from `origin/main` (941c4c5) and from `HEAD` (e348cbd); the specs of each tree ran against its own image, desktop and phone projects, fresh SQL container per run. Finding: the branch is one commit behind main. Commit 941c4c5 (#103, "count by denomination by default") also changed the start page grid (`minmax(0, 1fr)`), the header logo touch target, the closing denomination grid and `us2-shell.spec.ts`; the branch has none of it.

| Failure | main (941c4c5) | HEAD (e348cbd) | Class |
| --- | --- | --- | --- |
| `us3-roles` /api/me permissions | not run (spec has no 012 permissions) | red, expected list lacked `companyProfile.manage`, `fiscal.manage` | ours, fixed in the spec (sorted comparison, order does not matter) |
| `fiscal-us4-company` banner | n/a (012) | red once under load, green 3 of 3 on a fresh database after the fix | ours, test race: the tile has no status line while loading, so `incomplete` was read too early and the test expected no banner. Fixed in the spec (waits for the tile status). Code is correct: the banner follows `profile.complete` of the PUT answer |
| `us2-shell` "switching sections makes no shell network request" (phone, desktop) | green | red (`/api/card-terminals?includeInactive=true`) | branch behind main: 941c4c5 added `card-terminals` to the allowed requests. Resolved by the rebase |
| `us2-shell` "all visible text is from the German list" | green once the build version is a hex SHA (red with `RELEASE_VERSION=main`, an artefact of my build argument) | red for the same card box line | branch behind main, same cause |
| `card-us1/2/4/5/6` (8) and `pos-us1/2/3/5/6/7` (6), desktop at phone360, touch target 32 px | green | red | branch behind main: the denomination grid width of 941c4c5 |
| `stock-us7` "start tile counts the drafts" | green | red on a fresh database: 24 px horizontal overflow on the phone start page (the old `1fr` grid with the printer rows) | branch behind main (start grid fix of 941c4c5). The first-run "30 drafts" was the shared database |
| `master-data-us4-category-status` (2 tests) and `master-data-us5-details` (2 tests), desktop | red: 24 of 30 runs with `--repeat-each=3` on desktop and phone | red: 12 of 105 with `--repeat-each=3` | pre-existing on main (dialog "Kategorie hinzufügen" does not close); not 012 |

### Final run on the branch tree with 941c4c5 applied

Image built from `HEAD` plus `git diff 54b1c7a 941c4c5` (applies cleanly; the rebase result), with `RELEASE_VERSION` a 40-digit hex SHA. Six shards of `--project=phone --project=desktop --project=camera --shard=N/6`, each with a fresh azure-sql-edge and a fresh app container, then the printer-state projects (phone, desktop) with `--no-deps --workers=1`:

- Shards: 317 passed, 3 failed, 5 skipped (325). Per shard: 55/0/0, 52/0/2, 54/0/0, 53/0/1, 51/3/0, 52/0/2 (passed/failed/skipped).
- The 3 failures are the `master-data-us4`/`us5` tests above (desktop project), red on main as well.
- Printer-state projects: phone 2 passed, desktop 10 passed, 0 failed.
- `us3-roles`, `fiscal-us4-company`, `us2-shell`, `stock-us7`, `card-us*`, `pos-us*`: all green.

Open: the branch must be rebased onto main (941c4c5) before the suite is green apart from the pre-existing master-data failures. T006 stays open until then.

## Verification 2026-12-04 (T116)

Tree: branch `worktree-011-fiscalization` at 3d6bb27 (contains main, 0 behind) plus the uncommitted e2e changes of Wave 10. Image `kilian:ci` built with `podman build --build-arg RELEASE_VERSION=3d6bb2751c126974f353fdb8ac600f0a51bbfd35` from the working tree. SQL Server replaced by `azure-sql-edge` (Apple silicon, `ACCEPT_EULA=1`). Playwright 1.64.1 (`mcr.microsoft.com/playwright:v1.64.1-noble`). Every run against a fresh database (a new database name per app container), the CI image and environment of `.github/actions/e2e-setup`.

Backend (`dotnet build backend`, then `dotnet test backend --no-build`, SDK 10.0 container, `KILIAN_TEST_SQL` on `kilian-net`): build succeeded; connector 226 passed (+1 skipped), unit 1670, import 301, integration 2456 (+6 skipped); 0 failed. `dotnet ef migrations has-pending-model-changes`: no pending changes.

Frontend (node 24 container): `npm test` 205 files, 2429 tests passed; `npm run lint` (eslint and prettier) clean and `npx tsc --noEmit` clean after the Wave 10 formatting edits (the e2e counts below come from run 11, made before those formatting-only edits; the edits do not change behaviour).

Image e2e, `--project=phone --project=desktop --project=camera`, run 11: 343 passed, 13 failed, 5 skipped (361). Printer-state projects (`--no-deps --workers=1`, one fresh database per device): desktop 14 passed, 0 failed; phone 5 passed, 1 failed (the unreachable outage, see below). First baseline of this suite before any Wave 10 change: 246 passed, 74 failed (fiscal setup and stand-in helpers).

Failures of run 11, classified (the app code was not changed):

| Test | Class |
| --- | --- |
| `fiscal-us2-setup` (phone): overflow check at 360 px | App defect, feature 012: the Sonderbelege table of the Fiskalisierung tab has no horizontal scroll container (the app convention is `.tableWrap { overflow-x: auto }`). Journey passes. |
| `fiscal-us5-null` (phone): same overflow | App defect, same table |
| `fiscal-us7-periods` (phone): same overflow | App defect, same table; desktop passes |
| `fiscal-us6-outage`, unreachable (phone, `@printer-state`): overflow of the "Ausfälle" table | App defect, feature 012: outage table without scroll container; the steps pass |
| `pos-us2-closing` scenario 10 (desktop project, 3 viewports): touch target 24 px | App defect, feature 012: the native checkbox "Tagesbericht drucken" of the count step is 24 px (minimum 44 px, `posTouchRules`); the checkbox is not on main |
| `master-data-us3`, `us4`, `us5` (phone and desktop): "Kategorie hinzufügen / bearbeiten" dialog does not close | Pre-existing, not 012: the phone failures of the same tests were in the baseline run before any Wave 10 change (desktop: the same dialog) |
| `us2-shell` "all visible text is from the German list" (phone, desktop) | Pre-existing: data of other specs (card terminals "Solo …") in the shared database; the desktop failure was in the baseline too |

Flakes seen in other runs and not in run 11: `card-us1-pay` "reload during a payment" (run 9, desktop), `inventory-us3-manual` focus (run 8), `articles-us4` delete timeout (run 7), axe timeout in `master-data-us3` (run 9). Under parallel load the category create (`CategoryEndpoints.CreateCategory`, `UPDATE Categories SET Name = Name`) deadlocked (error 1205) in several runs; this code is not in the 012 diff and predates it.

T116 is therefore not green: the fiscal journeys with overflow and touch-target checks fail for application reasons (escalated, see the table), so T116 stays open.

Test-side changes made in Wave 10 (so that the 010, 013 and 012 setups work on a fresh database):
- `support/fiscal.ts`: `putRegisterInOperation` reads the shared printer's certificate from `certificateNotAfter` (the list DTO has no `certificate`), completes the company profile (a start receipt is refused with `companyProfileIncomplete` otherwise), gives every active tax rate without a category the category `special` (`missingRksvCategory`); `ensureMiddleware`, `ensureReceiptPrinter`, `ensureCompanyProfile`, `ensureRksvCategories`, `chooseRksvCategory` exported.
- `support/accounts.ts` and `seedTaxRate.ts`: tax rates created with `rksvCategory: "special"` (required once a register is in operation); master-data tax-rate dialogs choose "Besonders (E)".
- Card specs (`card-us1`, `us2`, `us3`, `us4`, `us5`, `us6`, `fiscal-us1-card`): `assignTerminal` keeps the register's receipt printer (a PUT without `receiptPrinterId` cleared it, refusals `noReceiptPrinter`).
- `pos-us5-cash`: the deposit and the withdrawal are numbers 2 and 3 (the start receipt is number 1).
- `playwright.config.ts`: `fiscal-us6-outage`, `fiscal-us1-receipt`, `fiscal-us8-reprint` in the printer-state files (they switch the shared stand-ins).
- New specs (all in phone and desktop unless tagged): `fiscal-us2-setup`, `fiscal-us1-receipt` (with an `@printer-state` offline test), `fiscal-us1-card`, `fiscal-us5-null`, `fiscal-us6-outage` (`@printer-state`), `fiscal-us7-periods`, `fiscal-us8-reprint` (`@printer-state`), `fiscal-us8-print-on-request`. Receipt counts ignore the start receipt (the first document of a queue, `B ft1#1`).

Not covered by the journeys (stand-in or clock limits, not app defects):
- `queueUnknown` (T064): the in-process stand-in knows every queue id; the malformed-UUID refusal is checked.
- Two registers with different Kassen-IDs (T082): the stand-in answers `KILIAN-TEST-1` for every queue.
- The payment left `unclear` (T083), and the 49 h warning (T095): not written; the E2E host has no test clock for the 49 h case.
- The Monatsbeleg at a month's last day (T103): no clock in E2E; integration tests only.
- Paper out (T105): the fake cannot produce `paperOut`; the first print fails with `printerOffline` instead.

Task marks after this verification: T082, T083 and T110 `[X]` (their specs pass; gaps above in the task notes); T064, T095 stay `[ ]`; T087, T103, T105 stay `[X]` with their e2e notes updated; T116 stays `[ ]`.

Re-run 2026-12-04 (T064, T095; image `kilian:ci` from 84b5290, CI environment with `azure-sql-edge`, fresh database per stack, Playwright 1.64.1): `fiscal-us2-setup` passes desktop (1280 px) and fails phone (360 px), `fiscal-us5-null` and `fiscal-us7-periods` fail phone at 360 px on the Sonderbelege table, `pos-us2-closing` passes desktop at all three viewports. `fiscal-us6-outage` passes desktop in both `@printer-state` tests and phone in the device-failed test; the unreachable test fails phone at 360 px on the "Belege" table (`horizontal overflow ... th "Belege" right=410`). Phone failures are the overflow check of fiscal tables (app defect, feature 012, escalated). T064 and T095 stay `[ ]`, because neither passes in both projects.

Re-run at 2089a15 (`min-width` and wrapper fix of the fiscal tab), phone project only: `fiscal-us2-setup`, `fiscal-us5-null`, `fiscal-us7-periods` still fail the overflow check at 360 px; `fiscal-us6-outage` (`@printer-state`, unreachable) still fails on the "Belege" table. Diagnosis: the table cells are clipped by `.tableWrap` (`overflow-x: auto`, width 294 px at 360 px) as intended, but the visually hidden header text "Aktionen" (`span.visually-hidden`, `position: absolute`, offset parent `body`) is not contained by the wrapper and sets the document's scroll width to 569 px. The fix belongs in the table's header: give `.tableWrap` `position: relative`, or make the visually hidden class clip without absolute positioning.

Re-run at 63e81a7 (`position: relative` on `.tableWrap`), phone project, same CI-style stacks: `fiscal-us2-setup`, `fiscal-us5-null`, `fiscal-us7-periods` pass at 360 px (3 of 3); `fiscal-us6-outage` (`@printer-state`, `--no-deps --workers=1`) passes both tests (deviceFailed and unreachable) at 360 px. T064 and T095 marked `[X]` with "Done 2026-12-04" notes in tasks.md; their gaps (queueUnknown, the 49 h test clock case) are kept there.
