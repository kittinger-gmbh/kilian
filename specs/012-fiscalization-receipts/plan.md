# Implementation Plan: Fiscalization and Receipts (RKSV, Belege, Drucker)

**Branch**: `worktree-011-fiscalization` | **Date**: 2026-11-21, revised 2026-11-27, 2026-11-30, 2026-12-02 and 2026-12-04 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/012-fiscalization-receipts/spec.md`

**Revision 2026-11-27**: the feature was renumbered 011 → 012. It now builds on feature 011 "Selectable Printers"
([specs/011-printer-selection](../011-printer-selection/plan.md), merged in main). The print stations, the printer admin
of this feature and the connector rename of the first plan are dropped. Instead it adds the printer model TSP143 /
type "Bondrucker", the register field "Bondrucker", and the middleware connection as a device of its own (research
R12–R14; the middleware connection was removed again on 2026-12-04, R26).

**Revision 2026-11-30**: feature 013 "Card payments with SumUp Solo"
([specs/013-card-payments-sumup](../013-card-payments-sumup/plan.md)) is on main, together with printer and connector
fixes, automatic connector releases and constitution 1.4.0 (.NET LTS only). **Decisions of other features win** over
this plan (maintainer instruction). Changes:

- card and split sales and card refunds are signed and printed through 013's own recorder path (research R22);
- the automatic receipt print is started by the server, no longer by the browser, because 013 finalizes card sales
  without a screen (R23);
- the card part stores brand and last four digits for the receipt (spec clarification; amends 013's "Personal data");
- the implemented phases 1–4 are rebased onto main first; the migration is regenerated after 013's, and the contract
  redefinitions that 013 would override move into 010's and 013's contract files (R24).

**Revision 2026-12-02**: rebased onto main with feature 014 (day closing review: overview and closing are one screen)
and the 013 change #91 (a finished card payment is announced only in the tab that followed it). Maintainer decisions
(spec Session 2026-12-02, research R25):

- special receipts are listed only in the "Fiskalisierung" tab;
- every receipt can be printed again from the review's "Belege", "Einlagen" and "Entnahmen";
- deposits and withdrawals are signed but printed only on request;
- the day closing can print an unsigned day report ("Tagesbericht drucken"), with the denominations sent along and
  stored with the closing;
- unprinted receipts are surfaced on the tile and the sales screen ("Belege nicht gedruckt"), not via 013's view.

**Revision 2026-12-04**: switch from the self-hosted fiskaltrust Middleware 1.x on the print server to fiskaltrust's
**cloud cashbox** (maintainer: "Please adapt to use the cloud cashbox instead of the local install"; only the bare
cashbox, "not the full package that also includes automatic interaction with the fiscal authority for special receipts").
Research R26 supersedes R1, R2, R3 and the middleware parts of R13 and R14; R6 and R9 are adjusted. Decisions:

- KILIAN's backend calls the cloud cashbox directly over HTTPS (PosSystem API v2). A new in-process **`FiscalSigningWorker`**
  replaces the connector's middleware role (per queue strictly sequential, claims work in the database so replicas never
  sign one queue at the same time, runs only while pending rows exist).
- Credentials (cashbox id, access token) are Key Vault secrets read through Container Apps secret references; POS system
  id and base URL are app settings. Never in the database, logs, UI, history or exports.
- **Removed**: the "Middleware-Verbindung" page and device, the middleware certificate and its Entra key credential, the
  fiscal audience of the device assertion, the relay doorbells `sign`/`probe`/`export`, `FiscalProbes`, the connector's
  `Fiscal/` folder with `install.ps1 -Middleware`/`-ConfigureFiscal` and the DPAPI `fiscal.secrets`. **Added**: a read-only
  "fiskaltrust-Verbindung" status (tab header, admin register list).
- Printing, receipts, outage rules, the company data and the card integration are unchanged.
- The built middleware parts are removed by Phase 12 of [tasks.md](./tasks.md) (T118 onwards).

## Summary

Every register becomes its own RKSV cash register, and every transaction is signed and printed on a receipt.

**Fiscal backend: the fiskaltrust cloud cashbox** (revised 2026-12-04):

- fiskaltrust hosts the middleware ("fiskaltrust.CloudCashBox"). The shop has one cashbox with one queue per register and
  a shared A-Trust cloud SCU. The maintainer orders the **bare cashbox** (no Carefree bundle, no FinanzOnline
  notification): KILIAN never talks to FinanzOnline (R26).
- KILIAN's backend calls the PosSystem API v2 directly: `POST {base}/echo`, `/sign`, `/journal`, headers `x-cashbox-id`,
  `x-cashbox-accesstoken`, `x-possystem-id`, `x-operation-id`; the queue is chosen by `ftQueueID` in the body. There is no
  relay, no fiscal device and nothing fiscal in the shop (the old R1–R3, R13 and R14 are superseded).

**Signing**:

- Each transaction gets a pending fiscal row in its recording transaction, with a frozen request body (unchanged).
- A new hosted service **`FiscalSigningWorker`** signs pending rows (R26, replaces R2):
  - it is signalled after each recording commit and works one queue strictly sequentially, in `Number` order, using the
    existing `FiscalRequestService` next/result logic in-process (no HTTP hop to KILIAN itself);
  - work is claimed in the database with the existing `FiscalRequests.HandedOutAt` hand-out as a lease, so two replicas
    never sign the same queue at once; the `x-operation-id` replay makes a rare double send harmless;
  - a recovery poll runs only while pending rows exist, so scale to zero holds; while fiskaltrust is not reachable it
    retries with back-off 30 s → 5 min.
- If no signature arrives within 3 s, the receipt is printed as an outage receipt plus Zweitschrift, and the transaction
  is signed late. Device failures are printed as returned. Null receipts end outages, and the 48-hour reporting is
  tracked (R6, "middleware unreachable" now reads "fiskaltrust not reachable").
- Start, null, monthly, yearly and stop receipts are new transaction kinds outside business days. Monthly and yearly
  receipts are recorded automatically at period change and at the closing of the month's last day (R7).
- Cash actions and null receipts are impossible while the basket has lines (R7).
- **Card payments (013)**: 013's read-only check before the amount is sent gains the fiscal refusals, and due period
  receipts are recorded then. 013's settle (`RecordMode.CardSettled`) signs the sale without refusing (FR-037). A refund
  cancellation is signed only after SumUp confirmed the refund. Card parts are sent as non-cash pay items (R22).
- **Queue connection and status**: the queue connection probes the queue directly (echo, plus what spike S1 shows
  identifies the Kassen-ID). A small read-only **fiskaltrust-Verbindung** status (configured or not, last echo result)
  replaces the middleware page (R26).

**Receipts and printers**:

- KILIAN renders receipts itself as 1-bit images, 576 px wide: a bundled bitmap font, a QR encoder, and the logo
  pre-converted in the browser, with a company-data snapshot (R10, R15). The payment block lists cash and card parts,
  the SumUp code and "{Marke} •••• {letzte 4}" (R10, R22).
- **The server starts every automatic print** (R23): the recording inserts a queued receipt print, and the in-process
  `ReceiptAutoPrinter` prints it after the commit, with a 5 s recovery poll and a 2-minute expiry. The browser only
  follows the outcome. A card sale settled after "Ergebnis unklar" is not printed automatically (spec FR-038), nor are
  deposits and withdrawals (FR-027).
- **Prints on request** (R25): "Beleg drucken" in the details, in the review rows of feature 014 and in the tab's
  "Sonderbelege"; the day report, rendered by the same renderer as an unsigned `Receipt` job after the closing.
- **Receipt printers are feature 011 printers.**
  - The model `TSP143` is added, with the type "Bondrucker".
  - A receipt printer is never the default printer; its status reads "Kein Papier" instead of "Keine Etiketten", and its
    queue entries name receipts.
  - Each TSP143 has its own printer installation on its counter computer, which encodes the receipt as Star raster
    commands (R11, R12).
  - Feature 011's `LabelPrintJobs` becomes `PrintJobs` with a `Kind`.
- Each register's master data gains the optional field **"Bondrucker"**, chosen from the receipt printers. Several
  registers may share one. A printer in use cannot be deleted (R12).

**Admin**:

- New page "Firmendaten" (R15).
- A "Fiskalisierung" tab on each register: queue connection, FinanzOnline guide, start and stop receipts, outages, yearly
  checks, DEP export (R8, R9).
- The read-only "fiskaltrust-Verbindung" status in the tab header and on the admin register list (R26; the page
  "Middleware-Verbindung" of R13 is removed).
- Tax rates gain an RKSV category (R16).

**Cost** (revised 2026-12-04): no new Azure resource. One log alert rule adds ≈ €1/month. The fiskaltrust CloudCashBox
subscription is ≈ €74/year (≈ €6/month, maintainer-borne, outside Azure; whether each extra queue costs more is to be
confirmed with the order). The print server no longer runs a middleware.

**Spikes**: two must run before the dependent tasks: S1 fiskaltrust **cloud sandbox** (rewritten 2026-12-04: no Windows
machine; a Python capture script, now with a card and a split fixture), S2 TSP143 raster (R19).

## Technical Context

- **Language/Version**: C# on .NET 10 (LTS) for API and connector; TypeScript 5.9 strict, Node.js 24. Constitution 1.4.0:
  every `Microsoft.*` package stays on 10.0.x (main pins 10.0.15); no 11.x package is added.
- **Primary Dependencies**:
  - Backend: ASP.NET Core 10, EF Core 10, `Azure.Messaging.WebPubSub`, `Microsoft.IdentityModel.JsonWebTokens`
    (existing, used by feature 011's assertion).
  - New, backend: **`Net.Codecrete.QrCodeGenerator`** 3.2.1 (MIT, QR encoding). Already pinned on the branch.
  - New, embedded asset: **Spleen bitmap font** 12×24 (BSD-2). Spleen has no bold cut, so bold is drawn by
    double-striking (one pixel offset).
  - New, tests only: **`ZXing.Net`** 0.16.11 (QR decoding in unit tests). Already pinned.
  - Connector: feature 011's packages only. The `System.Security.Cryptography.ProtectedData` pin (DPAPI for
    `fiscal.secrets`) is removed with the middleware role (T134).
  - Fiscal client: `HttpClient` through `IHttpClientFactory` (no new package).
  - Frontend: no new dependency (canvas for logo conversion).
  - External: the **fiskaltrust CloudCashBox** (PosSystem API v2, outbound HTTPS 443 only, no fixed IPs; production
    `https://possystem-api.fiskaltrust.eu/v2`, sandbox `https://possystem-api-sandbox.fiskaltrust.eu/v2`, R26) with the
    A-Trust cloud SCU behind it. In the shop only the Star TSP100 driver (printing).
- **Storage**: Azure SQL (existing).
  - New tables: `RegisterFiscalStates`, `FiscalReceipts`, `FiscalRequests`, `FiscalOutages`,
    `FiscalSettings`, `FiscalExports`, `CompanyProfile`, `CompanyProfileVersions`, `ReceiptPrints`, and (2026-12-04)
    `FiscalConnectionStates` (one row: last echo result). **Removed** by a new migration: `FiscalProbes`,
    `MiddlewareConnections`, `MiddlewareConnectionStates` (data-model).
  - Renamed: feature 011's `LabelPrintJobs` → `PrintJobs` (+ `Kind`, `Document`).
  - Changed: `RegisterTransactions` (two `CHECK`s rebuilt on 013's text), `Registers` (+ `ReceiptPrinterId`, fiscal
    columns, next to 013's `CardTerminalId`), `Printers` (model `TSP143`, default `CHECK`), `TaxRates`, 013's
    `CardPayments` (+ `CardType`, `CardLast4`), `ReceiptPrints` (+ `Automatic`, outcome `Queued`),
    `RegisterDayClosings` (+ `Denominations`).
  - The `Fiscalization` migration, generated after 013's `AddCardPayments` and `CardPaymentDayOptional`, plus (2026-12-04)
    a second migration `RemoveMiddlewareConnection` that drops the three tables and adds `FiscalConnectionStates`
    ([data-model.md](./data-model.md)). The system is not in production, so the first migration is not edited.
- **Testing**:
  - xUnit unit tests: mapping fixtures, golden receipt PBMs, outage and period rules, `FiscalCloudClient` against a fake
    `HttpMessageHandler` (headers, timeouts, typed errors);
  - integration tests on real SQL Server: ordering, idempotency, races (two replicas on one queue), receipt routing per
    printer, receipt printer rules, permissions, the fake cloud handler;
  - connector tests: Star encoder golden stream, model check (no fiscal tests any more);
  - Vitest + Testing Library + `vitest-axe`;
  - Playwright E2E against the image with feature 011's per-printer fake, an in-process fake cloud HTTP handler
    (`FakeFiscalCloud`, replaces `TestMiddleware`/`FakeMiddlewareConnector`) and 013's `FakeSumUpClient`; 013's card journeys stay green on fiscalized registers;
  - manual spikes and go-live checklist ([quickstart.md](./quickstart.md)).
- **Target Platform**:
  - KILIAN unchanged: Linux container on Azure Container Apps, scale to zero.
  - Connector installations: Windows 10/11 and Windows Server (print server: label printer; counter computers: TSP143),
    one service per installation (011 R9). No fiscal role (2026-12-04).
  - fiskaltrust cloud cashbox: hosted by fiskaltrust; the Container App needs outbound HTTPS only.
  - Printers: Star TSP143 (USB, 80 mm) and Dymo LW450.
- **Project Type**: web application (one deployable) plus the existing on-premises connector program (printer role only;
  the middleware role of the earlier revisions is removed, 2026-12-04).
- **Performance Goals**:
  - SC-001 receipt starts printing ≤ 5 s after finalize (p95). Budget: signature p95 ≤ 1,5 s (a direct cloud call; the
    latency is **unconfirmed** and measured in spike S1), render ≤ 150 ms, print relay ≤ 1 s.
  - Outage fallback after exactly 3 s.
  - Catch-up of 100 late receipts ≤ 2 min (one request per ~1 s), within fiskaltrust's burst limit of ≈ 30 receipts a
    minute (R26): the worker paces itself below it, so a catch-up of 100 may take about 4 minutes; the test and the
    target are adjusted in T113.
- **Constraints**:
  - Signing strictly in recording order per queue.
  - No signing inside a database transaction (010 R15).
  - The same request body on every retry (`x-operation-id`).
  - 013's rules stay intact: a successful card payment is always recorded (013 FR-025), checks before the amount is
    sent, no SumUp call and no print inside a database transaction, 013's lock order with `RegisterFiscalStates` after
    the register state.
  - Cashbox id and access token only as Key Vault secrets via Container Apps secret references, never in KILIAN's data,
    logs, UI, history or exports (FR-008, SC-008).
  - One signing worker per queue across replicas (database claim); no signing inside a database transaction (010 R15).
  - Receipts reproducible from stored data (FR-024).
  - Records kept 7 years (FR-052).
  - Constitution concurrency on all master data.
  - Feature 011's rules stay intact: one installation per device, default only for label printers, no secret anywhere.
  - WCAG 2.2 AA, German UI, 360 px.
- **Scale/Scope**:
  - 1–3 registers, 1 print server (label printer), 1–3 counter computers with a TSP143, ~150 transactions per register
    and day (≈ 55.000 receipts a year, well below the cloud cashbox's burst limit).
  - Routes: 2 new admin routes (`/admin/firmendaten`, `/admin/kassen/:id/fiskalisierung`); `/admin/kassen/middleware` is
    removed (2026-12-04).
  - Changed: the register form, feature 011 printer pages (model list, texts), Kassa screens (selection, sale, details,
    and feature 014's "Tagesabschluss" review and count step), tax rate form.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.* Checked against constitution 1.4.0, the
design system (`design-system/kittinger.md`, `design-system/kilian.md`) and
[design-guidelines.md](../../.specify/memory/design-guidelines.md).

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Fixtures first: v2 request fixtures per receipt case, and response fixtures recorded in S1 against the fiskaltrust cloud sandbox (2026-12-04: `s1_cloud_capture.py`). The builder, parser and `FiscalCloudClient` tests fail before the code exists.</li><li>Golden receipt PBMs and the Star golden stream (S2) are committed before renderer and encoder.</li><li>Integration tests per endpoint and refusal code, with races: two replicas claiming one queue, a result stored twice, outage mark against a late result, two registers on one printer, deleting a printer while a register chooses it.</li><li>One E2E journey per user story (US1–US8) with the deterministic fakes.</li><li>2026-12-04: tests for the removals (no middleware endpoint, table or secret left). Card integration (R22, R23): failing integration tests first for card and split pay items, refusals at card start, no-refusal settle, refund ordering, month boundary, automatic print claimed once, settle from `unclear` not printed, expiry.</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>Feature 011's printer management, credential store, assertion, presence, status, queue and job routing are reused. There are no print stations and no second printer admin.</li><li>The connector program is printer-only again (the middleware role is removed, 2026-12-04).</li><li>No rendering library: a bitmap font, and logo conversion in the browser.</li><li>Two background workers in total (`ReceiptAutoPrinter` and, 2026-12-04, `FiscalSigningWorker`), both idle when nothing is pending. The relay, device kind, probe table and connector role are **removed**, which is a net simplification.</li><li>Card payments reuse 013's recorder path; no second signing path and no payment-parts table (013 R6).</li><li>One background worker (`ReceiptAutoPrinter`) replaces the browser-started print, so there is one print path for cash and card (R23).</li><li>Three new dependencies, justified in Complexity Tracking.</li><li>No v0 fallback: the cloud cashbox is v2 only (the v0 AT hosts are deprecated, R26).</li></ul> | ✅ (see Complexity Tracking) |
| **III. Observability** | <ul><li>Structured logs: `FiscalRequest {RegisterId} {Number} {Mode} {HttpStatus} {DurationMs}`, `FiscalOutage opened {RegisterId} {OutageId} {Kind}` and `FiscalOutage ended {RegisterId} {OutageId}` (the alert in `alerts.bicep` matches the leading words and `OutageId`), `ReceiptPrint {TransactionId} {Variant} {PrinterId} {Outcome} {Reason}`, `FiscalCloud {Operation} {HttpStatus} {DurationMs}` and `FiscalCloud unreachable {Reason}` (no headers, no bodies, no credentials). `MiddlewareAssertion rejected` is removed with the middleware connection.</li><li>No receipt contents, amounts per customer or credentials in logs.</li><li>New alert rule (existing `alerts.bicep` pattern, log-based, ≈ €1/month accepted under the budget): any `FiscalOutage opened` older than 4 h without an end, so a forgotten outage surfaces before 48 h.</li><li>Connector logs to the Windows Event Log, naming the printer id (printing only).</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>Deny by default: three new permissions (`fiscal.manage`, `companyProfile.manage`, `pos.sell` reused for receipts); printer permissions stay those of feature 011.</li><li>**Removed 2026-12-04**: the middleware certificate, its audience `/api/fiscal-connector` and the cross-audience rules. Nothing fiscal is reachable from the shop any more: the connector endpoints serve printing only (FR-049), a user token still gets 403 on them.</li><li>**Credentials in Key Vault** (2026-12-04): `fiskaltrust-cashbox-id` and `fiskaltrust-access-token` are Key Vault secrets (the vault exists since feature 013), read by the Container App's user-assigned identity through secret references; never in the database, logs, UI, history or exports (FR-008, SC-008). The POS system id and base URL are app settings. No new Graph permission is needed: the extra `keyCredentials` entry of the middleware disappears.</li><li>All input validated server-side: the PBM header and size, the certificate (011 R10 checks), cloud responses (Kassen-ID consistency, JSON size ≤ 64 KB, export ≤ 200 MB), TLS to the configured base URL only (the host is not user-controlled), request timeouts.</li><li>No customer data; the seller's name is not printed.</li><li>Card data: only brand and last four digits, stored on 013's card payment and printed, never logged (maintainer decision 2026-11-30, amends 013's "Personal data"; PCI DSS allows displaying them).</li><li>Key Vault is now used (see above): 012 holds secrets, but only there. A leak scan test covers the token (T111).</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>No new Azure resource. Web PubSub Free stays within 20 connections (1–3 label, 1–3 receipt printers; the middleware connection is gone) and 20.000 messages a day (R20); **no Web PubSub use for fiscal signing** any more, which halves the messages per sale.</li><li>Database growth ≈ 165 MB a year at 3 registers, inside 2 GB for several years; S0 planned in about year 5.</li><li>KILIAN still scales to zero. `FiscalSigningWorker` and `ReceiptAutoPrinter` poll only while pending rows or queued prints exist, like 013's sweeper; there is no idle echo timer, the echo runs when the status is requested or after a failed signing.</li><li>The alert rule adds ≈ €1/month.</li><li>Added Azure cost: **≈ €1/month** (alert). Driver: log query frequency.</li><li>**Added subscription cost (outside Azure): the fiskaltrust CloudCashBox ≈ €74/year (≈ €6/month)**, maintainer-borne (R26). Unconfirmed: whether it is priced per cashbox or per queue; the shop has one cashbox with one queue per register, so the plan assumes one subscription. Not ordered: Carefree or the FinanzOnline notification entitlement, which would cost more. The self-hosted middleware needed no fee but a Windows service and the maintainer's upkeep.</li></ul> | ✅ |
| **UI Design Guidelines** | <ul><li>Admin pages follow sections 3, 3a, 3c, 3e, 3i, 3k, and 5 for dialogs (danger confirmation with typed name); tabs as 3l.</li><li>The "fiskaltrust-Verbindung" status is a small status line (section 3v) in the tab header and the register list; the middleware page (section 3u) is removed.</li><li>The Kassa banners and disabled actions extend section 3p in the implementing PR, as a sanctioned addition, not a deviation.</li><li>The receipt preview is an image with alt text, and its content is also shown as text.</li></ul> | ✅ |
| **Platform constraints** | <ul><li>OpenAPI generated and checked against [contracts/openapi.yaml](./contracts/openapi.yaml), merged with 001–013 in folder order; the unbuilt paths stay in `openapi.pending.yaml`. Because 013 is merged after 012, 012's additions to `Permission`, `PosRefusal`, `Register*` and `CardPart` go into the 010 and 013 contract files instead of redefinitions here (R24).</li><li>ETag concurrency for company profile, the register's queue and receipt printer (`If-Match`; `If-None-Match: *` for the first company save).</li><li>Bicep: `alerts.bicep` gets one rule (existing). **New 2026-12-04**: `infra/main.bicep` and `infra/modules/containerapp.bicep` add the Key Vault secret references `fiskaltrust-cashbox-id` and `fiskaltrust-access-token` and the settings `Fiscal__BaseUrl`, `Fiscal__PosSystemId`, behind a `fiscalEnabled` flag like 013's `sumUpEnabled` (Container Apps fails to start a revision that references a missing secret). Identity is unchanged (feature 013's "Key Vault Secrets Officer" role already reads secrets). All changes are IaC; no portal changes.</li><li>Migration: the first one is additive apart from the `LabelPrintJobs` → `PrintJobs` rename (operational table, 24 h data), the nullable `DayId` and the two rebuilt `RegisterTransactions` checks (013's text plus one branch). Generated after 013's migrations.</li></ul> | ✅ |
| **Workflow gates** | <ul><li>Short-lived branch, PR, all suites incl. E2E against the locally built image (CLAUDE.md).</li><li>The connector artifact stays feature 011's (`package-label-connector` action), now printer-only. Main's `connector-auto-release` releases it on merge; the PR title `feat(fiscal): …` gives a minor version.</li><li>The branch is rebased onto main before any further task (R24).</li><li>Spikes S1 (cloud sandbox, scripted) and S2 (TSP143) are documented in the PR; S1 needs no Windows machine. Their fixtures make the automated suites independent of fiskaltrust and the printer.</li></ul> | ✅ |

**Post-design re-check (after Phase 1, revised 2026-11-30 and 2026-12-04)**:

- [data-model.md](./data-model.md), [contracts/](./contracts/) and [quickstart.md](./quickstart.md) keep to the table above.
- Feature 011's tables are only extended: a model value, a `CHECK`, a queue entry field, and the job `Kind`. The middleware entry in its credential store and assertion is removed again (T132).
- Every changing master-data operation uses `If-Match`.
- Fiscal and print records are creations or conditional single-transition updates.
- Every endpoint names its permission or its connector audience.
- 013's tables are only extended by two nullable columns; its state machine, refusal codes and locks are reused as they
  are.
- Lists are bounded (outages 50, exports 20, overview pages 50).
- Recorded fiscal data has no delete path; `ReceiptPrints` keeps no FK to printers, so feature 011 can still delete
  printers.

**All gates pass.**

## Project Structure

### Documentation (this feature)

```text
specs/012-fiscalization-receipts/
├── spec.md
├── plan.md              # this file
├── research.md          # R1–R26, spikes S1/S2 (R26 = fiskaltrust cloud cashbox, supersedes R1–R3 and the middleware parts of R13/R14)
├── data-model.md
├── quickstart.md        # automated suites, spikes, go-live checklist
├── contracts/
│   ├── openapi.yaml     # implemented endpoints, checked by the contract test; openapi.pending.yaml holds the rest
│   ├── connector.md     # printer installations (TSP143); the middleware installation section is removed (2026-12-04)
│   └── ui-routes.md     # routes, German texts, screen changes
├── checklists/requirements.md
└── tasks.md             # /speckit-tasks (must be regenerated after this revision)
```

### Source Code (repository root)

```text
backend/src/Kilian.Api/
├── Company/                 # CompanyProfile, versions, endpoints, PBM validation
├── Fiscal/                  # FiscalReceipt, FiscalRequest, outages, settings, exports,
│                            # FiscalRequestBuilder (v2), FiscalResponseParser, PeriodReceipts, FiscalEndpoints (admin tab),
│                            # NEW 2026-12-04: FiscalCloudClient (+ FiscalCloudOptions, typed errors), FiscalSigningWorker,
│                            # FiscalConnectionState (+ status endpoint), FakeFiscalCloud (E2E only)
│                            # REMOVED 2026-12-04: MiddlewareConnection*, MiddlewareConnectorAuth, FiscalConnectorEndpoints,
│                            # FiscalProbe*, TestMiddleware
├── Printers/                # feature 011: + TSP143 model / Receipt type, default CHECK, delete guard;
│                            # the generalized assertion (audience + device lookup) and the middleware key credential are removed
├── Receipts/                # ReceiptRenderer, ReceiptLayout (+ payment parts), BitmapFont (+ Spleen assets), QrImage,
│                            # ReceiptPrintService, ReceiptAutoPrinter (BackgroundService), ReceiptEndpoints,
│                            # DayReportService (unsigned day report, R25)
├── Labels/                  # LabelPrintJob → PrintJob (+ Kind, Document); label printing unchanged; ILabelRelay loses the
│                            # fiscal doorbells
├── Pos/                     # recorders insert fiscal rows and the automatic receipt print; SpecialReceiptRecorder;
│                            # DayClosing triggers period receipts; 013's SaleRecorder.CheckAsync / CardSettled and
│                            # CardPaymentService.StartAsync call FiscalGate (R22)
├── SumUp/                   # 013: SumUpTransaction + card type and last four digits
├── Registers/               # + ReceiptPrinterId (Bondrucker), FiscalQueueId, steps (next to 013's CardTerminalId)
├── TaxRates/                # + RksvCategory
└── Data/Migrations/         # Fiscalization migration + RemoveMiddlewareConnection (2026-12-04)

backend/src/Kilian.LabelConnector/     # feature 011's program, not renamed; printer role only
└── (printer role)           # + Printer:Model, StarRasterEncoder, receipt job kind, receipt queue entries
                             # REMOVED 2026-12-04: Fiscal/ (FiscalWorker, MiddlewareClient, FiscalSecrets DPAPI, ...),
                             # install.ps1 -Middleware/-ConfigureFiscal, uninstall.ps1 -Middleware

backend/tests/
├── Kilian.Api.UnitTests/{Fiscal,Receipts,Company,Printers}/
├── Kilian.Api.IntegrationTests/{Fiscal,Printers,Company,Registers}/
├── Kilian.LabelConnector.Tests/       # Golden/*.star, model check (the fake middleware tests are removed)
└── Fixtures/fiskaltrust/              # recorded S1 request/response pairs (anonymized) and s1_cloud_capture.py (Python, run in Podman)

frontend/src/
├── sections/admin/company/            # CompanyProfilePage, LogoDialog, logoToPbm.ts, ReceiptPreview
├── sections/admin/printers/           # feature 011 pages: model "TSP143", type texts, "Verwendet von", "Kein Papier"
├── sections/admin/registers/          # tabs, "Bondrucker" field, FiscalTab (+ FiscalConnectionStatus; MiddlewareConnectionPage removed)
├── sections/admin/taxRates/           # + RKSV category
└── sections/pos/                      # disabled cash actions, NullReceiptDialog, OutageBanner, receipt outcome, ReceiptBlock

frontend/tests/{unit,e2e}/             # fiscal-us1…us8.spec.ts, company

infra/
├── modules/alerts.bicep               # open-outage alert
├── main.bicep, modules/containerapp.bicep   # 2026-12-04: Key Vault secret refs + settings for fiskaltrust (fiscalEnabled)
└── modules/keyvault.bicep             # (013) holds the two fiskaltrust secrets
```

**Structure decision**: the existing web application layout is kept, with one domain folder per concern (Company,
Fiscal, Receipts) as in earlier features. Printer changes go into feature 011's `Printers/` folder. The connector
program stays printer-only (2026-12-04): fiscal signing moved into the backend, so the shop computers run one role, one
installer and one identity model.

## Delivery order (input for `/speckit-tasks`)

0. **Rebase onto main** (R24): resolve the conflicts listed there, regenerate the `Fiscalization` migration after 013's,
   renumber `HistoryEntityType`, merge `Permission`, registers, contracts and design-guidelines; all suites green
   (including 013's) before new work.
1. **Spikes S1 and S2** (manual, maintainer with agent support). They yield the fixtures and the golden stream.
2. **Foundation**:
   - migration and permissions;
   - company profile (US4);
   - TSP143 model and receipt type in feature 011's printers, the register field "Bondrucker" and the delete guard (US3;
     SC-009 must stay green).
3. **Receipts**: renderer, Star encoder and model check, and receipt prints for existing transactions without
   signature. This internal milestone is not shippable on its own.
4. **Fiscal core** (built with the middleware relay of the earlier revisions; replaced in step 8):
   - request builder and parser, pending rows, `next`/`result` logic;
   - the "Fiskalisierung" tab with queue connection and start receipt (US2, US1).
   - Automatic receipt print started by the server (R23) and the card integration (R22): pay items, refusals at card
     start, no-refusal settle, refund ordering, card brand and last four, no automatic print after `unclear` (US1).
5. **Transaction-type rule and null receipt** (US5); **outages** (US6).
   - Deposits and withdrawals without automatic print (FR-027) land with US1's auto printer; their on-request print,
     the review print actions, the "Sonderbelege" table and the day report land with US8 (R25).
6. **Period receipts, DEP export, stop receipt** (US7); **reprint** (US8).
7. **Go-live checklist** (quickstart stage 3) before the first live sale.
8. **Switch to the cloud cashbox (Phase 12, 2026-12-04)**:
   1. spike S1 on the cloud sandbox (T118) decides the open points of R26 and replaces the provisional fixtures;
   2. cloud client and fake handler (T119–T121), signing worker with its race tests (T122–T123), direct probe (T124),
      journal export with portal fallback (T125);
   3. infrastructure: Key Vault secrets, secret references, app settings, options validation (T126–T127);
   4. state, status endpoint and UI (T128–T130);
   5. removals: backend middleware connection and tables (T128, T131), device assertion audience, key credential and
      doorbells (T132), frontend page (T133), connector role (T134–T135), design guidelines (T136);
   6. E2E fake and specs (T137–T138), contracts (T139); the polish tasks T111–T117 are adjusted (notes in tasks.md).

## Complexity Tracking

| Violation / addition | Why needed | Simpler alternative rejected because |
|---|---|---|
| New dependency `Net.Codecrete.QrCodeGenerator` | The RKSV QR code must be printed (§ 11 RKSV); the printer gets raster images | Writing a QR encoder (Reed–Solomon, masking) by hand is error-prone. Printer-native QR commands depend on the TSP143 generation and cannot be golden-tested in KILIAN. |
| New embedded asset Spleen bitmap font | Receipts need legible text with umlauts and `€` in a 1-bit image | A rendering library (SkiaSharp with native assets, or ImageSharp with its licence) is far larger. Printer text mode depends on code page and generation (R10). |
| New test-only dependency `ZXing.Net` | Proves that rendered QR codes decode to the RKSV string (SC-002 automated part) | Visual checks only, which would be manual and not repeatable. |
| ~~A second role (middleware relay) in the on-premises connector~~ | **Removed 2026-12-04** (cloud cashbox, R26): nothing fiscal runs in the shop | — |
| ~~A second device kind (middleware connection) next to printers~~ | **Removed 2026-12-04**: replaced by a read-only status | — |
| A hosted `FiscalSigningWorker` | The cloud cashbox is called from KILIAN, which scales to zero and may run several replicas; signing must stay ordered per queue and run after the commit (R26) | Signing inside the request would block the sale and break the 3 s rule. A separate worker app would cost an always-on container. |
| Ten new tables (eleven with `FiscalConnectionStates`, minus three removed) | Fiscal records must be kept immutable and separate from the 010 journal (R5), the company snapshot must be reproducible, and the middleware device needs master data apart from its reports | Columns on `RegisterTransactions` would break its immutability and ETag-free design. A JSON blob per register would make ordering and conditional transitions impossible in SQL. |
| A background worker for automatic receipt prints (`ReceiptAutoPrinter`) | 013 finalizes card sales without a screen (013 FR-026), so the browser cannot start the print (spec FR-038) | A browser-started print plus a server fallback for card sales is two paths with a race on reload |
| ~~v0 fallback of the middleware API (conditional)~~ | **Dropped 2026-12-04**: the cloud cashbox is v2 only | — |
