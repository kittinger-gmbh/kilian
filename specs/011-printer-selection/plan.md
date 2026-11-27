# Implementation Plan: Selectable Printers (Druckerverwaltung)

**Branch**: `feat/011-printer-selection` | **Date**: 2026-11-27 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/011-printer-selection/spec.md`

## Summary

KILIAN gets any number of printers (today only model LW450, type "Etikettendrucker"), managed by Admins in "Admin →
Drucker", with exactly one default label printer. Every print dialog gets a "Drucker" field (default pre-selected), quick
print goes to the default, and print actions follow printer availability. Each printer's connector installation reports
status and queue; Users see them on a printer page and a start page card and can clear the queue.

Technical approach (research):

- **One shared connector app registration in Entra, one certificate per printer** named `kilian-printer-<id>` (R1). The
  installation creates the certificate; the Admin uploads the `.cer`; KILIAN writes the registration's `keyCredentials`
  through Microsoft Graph with its managed identity (`Application.ReadWrite.OwnedBy`, owner of that one registration) (R3).
- **Printer assertion** (R2): because the Entra token cannot tell certificates apart, each connector call also carries a
  short JWS signed with the same key, naming the printer; KILIAN verifies it against the stored public certificate. This
  binds every call to one printer and makes withdrawal immediate.
- **Per-printer routing** over the existing Web PubSub hub: user `printer-<id>` (R5); presence from Web PubSub; connections
  closed on withdrawal.
- **Status and queue** reported by the connector only on change (R4), stored in `PrinterStates`; queue clearing as a
  doorbell command handled in the connector's single worker loop (R6).
- **Browser** polls `GET /api/printers` with a shared, visibility-aware hook (R8).
- No migration of the 006 setup (FR-023): the old connector endpoints are replaced and the old certificate is dropped from
  Entra with the first write.

## Technical Context

**Language/Version**: C# / .NET 10 (backend, connector); TypeScript 5 strict, React 19 (frontend)

**Primary Dependencies**: ASP.NET Core minimal APIs, EF Core (SQL Server), `Azure.Identity`, `Azure.Messaging.WebPubSub`,
`Microsoft.IdentityModel.JsonWebTokens` (via JwtBearer), Microsoft Graph REST (plain `HttpClient`, no SDK); connector:
`Microsoft.Extensions.Hosting.WindowsServices`, winspool P/Invoke. **No new package.**

**Storage**: Azure SQL: new tables `Printers`, `PrinterStates`, `PrinterCommands`; `LabelPrintJobs.PrinterId`; history type
`Printer`. Entra `keyCredentials` of the connector registration as a projection of `Printers`.

**Testing**: xUnit unit + integration (SQL Server container, fake `TimeProvider`), connector tests on Linux with fakes,
Vitest + Testing Library + axe, Playwright E2E against the built image with the per-printer fake connector.

**Target Platform**: Azure Container Apps (Linux, scale to zero), Windows 10/11 or Server 2016+ for the connector, browsers
from 360 px.

**Project Type**: web application (backend + frontend) plus the Windows connector service.

**Performance Goals**: status change visible ≤ 30 s, lost connection ≤ 60 s, queue ≤ 10 s, withdrawal effective ≤ 10 s
(SC-006, SC-007a); clear queue answers ≤ 10 s; `GET /api/printers` p95 < 300 ms with presence cache.

**Constraints**: no secret anywhere (Constitution IV); Container App stays scale-to-zero capable (no connector heartbeat);
Web PubSub Free_F1 (20 connections, 20.000 messages/day); one Graph call per Admin write, serialized by an application lock.

**Scale/Scope**: 1–5 printers, 1–3 connector computers, a handful of concurrent Users; 3 new pages, 1 card, 3 changed dialogs.

## Constitution Check

*GATE: passed before Phase 0, re-checked after Phase 1.*

| Principle | Evidence | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Each story starts with failing tests: unit (assertion, certificate checks, status/queue mapping, desired `keyCredentials`, default rules), integration (every endpoint with auth matrix, ETags, lock race for the default, Graph failure rollback, routing, clear-queue timer), connector tests (two printers in one process, serialized commands), component + axe tests, one E2E journey per story at 360 and 1280 px.</li><li>Race tests: two parallel creates (one default), set-default vs delete, clear vs job in the connector loop, expiry vs late command result.</li><li>Manual: printer status spike and rollout ([quickstart](./quickstart.md)).</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>No new project, package, Azure service or datastore.</li><li>One shared app registration instead of one per printer; plain `HttpClient` PATCH instead of the Graph SDK; polling instead of browser push.</li><li>Model list is a code constant; type derived; no printer settings in KILIAN beyond name/model/default.</li><li>Clear whole queue only (no single-job removal).</li></ul> | ✅ |
| **III. Observability** | <ul><li>Logs: `PrinterChanged {PrinterId} {Action} UserOid`, `PrinterCertificateSync {Count} {DurationMs} {Outcome}`, `PrinterQueueCleared {PrinterId} {Outcome} {RemovedJobs} {RemovedLabels} UserOid`, `PrinterAssertionRefused {PrinterId?} {Reason}`, `LabelPrint` gains `PrinterId`.</li><li>Graph calls appear as dependencies in Application Insights.</li><li>Connector Event Log entries name the printer id.</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>Deny by default: `printers.view`, `printers.queue.clear` (User, Admin), `printers.manage` (Admin); connector endpoints need role `LabelConnector` **and** a valid assertion; user tokens 403 there and connector tokens 403 elsewhere, tested both ways.</li><li>No secret: private keys non-exportable on the shop computer; KILIAN stores only public certificates; Graph via managed identity.</li><li>Least privilege: `Application.ReadWrite.OwnedBy` limited to the one registration KILIAN owns (no `AppRoleAssignment.ReadWrite.All`).</li><li>Immediate revocation by assertion check + closing connections (Entra tokens cannot be revoked).</li><li>Server-side validation of all inputs (certificate size, type, subject, validity; report sizes ≤ 16 KB; enums).</li><li>Personal data: actor `oid` in `PrinterCommands` ≤ 24 h, as `LabelPrintJobs`.</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>No new resource; Web PubSub stays Free_F1 (one connection per printer, messages only for jobs/commands).</li><li>No heartbeat: reports only on change, so the app still scales to zero at night.</li><li>Polling keeps the app awake while a page is visible; in shop hours it is mostly awake through sales. Added idle time at idle rates: estimate **< €3/month** (≈ 10 h/day idle at 0.5 vCPU/1 GiB idle pricing). Cost driver: hours with an open page.</li><li>Graph: free.</li></ul> | ✅ |
| **Platform constraints** | <ul><li>.NET 10 / TS strict; nullable, warnings as errors.</li><li>OpenAPI: [contracts/openapi.yaml](./contracts/openapi.yaml), merged with 001–010; the 006 connector paths are removed from the 006 contract file in the implementing PR; TS types regenerated.</li><li>ETags on every printer change (`PUT`, `DELETE`, `…/default`, `…/certificate`); reports and commands live in separate tables.</li><li>Bicep: `identity.bicep` (owner, Graph permission, no `keyCredentials`), `main.bicep` (new app setting).</li></ul> | ✅ |
| **UI Design Guidelines** | <ul><li>List and details follow the vendor page; dialogs, status bar, history, `SearchableSelect`, section index tiles.</li><li>New: printer page, start page card, status badges, queue table: documented as design-guidelines section 3q in the PR; `SearchableSelect` gains per-option `disabled` (documented in 3i).</li><li>German texts in [ui-routes.md](./contracts/ui-routes.md); status in text, never colour only; WCAG 2.2 AA; 360 px.</li></ul> | ✅ |
| **Workflow gates** | <ul><li>Short-lived branch and PR; all suites incl. E2E against the locally built image green before the PR (`CLAUDE.md`).</li><li>Migration additive; rollback by image works (006 image ignores new tables/column; it would not find its endpoints' connector, which no longer exists after FR-023).</li><li>Bicep `what-if` for identity and main.</li></ul> | ✅ |

Post-design re-check: no violations; Complexity Tracking empty.

## Project Structure

### Documentation (this feature)

```text
specs/011-printer-selection/
├── plan.md              # this file
├── research.md          # R1–R12
├── data-model.md        # tables, effective status, codes
├── quickstart.md        # automated checks, manual scenarios, Entra steps, rollout, status spike
├── contracts/
│   ├── openapi.yaml     # printer endpoints, changed label print, connector endpoints (merged with 001–010)
│   ├── connector.md     # identity, assertion, frames, worker, state reporting, config, install
│   └── ui-routes.md     # routes, texts, pages, dialogs
├── checklists/requirements.md
└── tasks.md             # /speckit-tasks
```

### Source Code (repository root)

```text
infra/
├── identity.bicep                   # connector app: owners += app identity; no keyCredentials; Graph OwnedBy assignment; output objectId
├── identity-fallback.sh             # same changes
├── main.bicep, modules/containerapp.bicep  # + Printers__ConnectorApplicationObjectId
backend/src/Kilian.Api/
├── Program.cs                       # + AddPrinters(), MapPrinters(), MapPrinterConnector(); − MapLabelConnector()
├── Auth/Permissions.cs              # + printers.view, printers.queue.clear (User), printers.manage
├── Auth/AuthExtensions.cs           # connector policy unchanged; + assertion filter for /api/printer-connector
├── Data/KilianDbContext.cs, Migrations/<ts>_AddPrinters.cs
├── History/HistoryEntry.cs          # + HistoryEntityType.Printer
├── Printers/                        # new
│   ├── Printer.cs, PrinterState.cs, PrinterCommand.cs, PrinterModels.cs
│   ├── PrinterEndpoints.cs          # /api/printers CRUD, default, certificate, queue/clear
│   ├── PrinterResponse.cs, PrinterInput.cs, PrinterHistory.cs
│   ├── PrinterStatusService.cs      # effective status, presence cache
│   ├── PrinterCertificate.cs        # upload checks (R10)
│   ├── PrinterAssertion.cs          # JWS validation (R2)
│   ├── IPrinterCredentialStore.cs, GraphPrinterCredentials.cs, TestPrinterCredentials.cs  # R3
│   ├── PrinterConnectorEndpoints.cs # negotiate, state, jobs, results, commands (replaces Labels/LabelConnectorEndpoints.cs)
│   └── PrintersOptions.cs           # ConnectorApplicationObjectId, CredentialStore, tenant/client ids for setup data
├── Labels/
│   ├── ILabelRelay.cs, WebPubSubLabelRelay.cs, TestLabelRelay.cs  # per-printer user, command frames, close connections, presence
│   ├── LabelPrintInput.cs           # + printerId
│   ├── LabelPrintJob.cs, LabelPrintService.cs  # + PrinterId, printer checks, fetch/result bound to printer
│   └── LabelConnectorEndpoints.cs   # removed
└── Hosting/TestAuth/FakeLabelConnector.cs, TestAuthEndpoints.cs  # per-printer fake, /api/test/printers/{id}/fake
backend/src/Kilian.LabelConnector/
├── ConnectorOptions.cs              # + PrinterId; subject check
├── PrinterAssertionSigner.cs        # new (R2)
├── KilianClient.cs                  # new paths, assertion header, state report, command result
├── DoorbellListener.cs              # command frames
├── JobWorker.cs                     # commands in the same loop; document name with label count
├── StateReporter.cs                 # new: 2 s poll, report on change (R4)
├── IRawPrinter.cs, WinspoolRawPrinter.cs  # + EnumJobs, DeleteJob, attributes
├── WindowsHost.cs, Program.cs       # service name per printer, --config
└── install.ps1, uninstall.ps1       # -PrinterId, per-printer service, -Legacy
backend/tests/
├── Kilian.Api.UnitTests/Printers/   # assertion, certificate, status, desired keyCredentials, default rules
├── Kilian.Api.IntegrationTests/Printers/  # endpoints, auth matrix, races, routing, clear queue
└── Kilian.LabelConnector.Tests/     # signer, state reporter, worker commands, two printers
frontend/src/
├── routes.tsx                       # + /admin/drucker, /admin/drucker/:id, /drucker/:id
├── sections/admin/AdminPage.tsx     # + tile "Drucker"
├── sections/admin/printers/         # PrintersPage, PrinterList, PrinterDetailsPage, PrinterFormDialog, CertificateDialog, printerHistory.ts
├── sections/printers/               # usePrinters (shared poll), PrinterStatusBadge, PrinterQueue, ClearQueueDialog, PrinterPage, PrinterField
├── sections/start/StartPage.tsx     # + PrinterCard
├── sections/labels/                 # LabelPrintDialog, BulkLabelPrintDialog: + PrinterField; useLabelPrint: + printerId; texts
├── sections/articles/ArticleDetailsPage.tsx, sections/stock/MovementEditorPage.tsx, MovementDetailsPage.tsx  # availability, quick print default
├── components/SearchableSelect.tsx  # + per-option disabled
├── i18n/de.ts, api/schema.d.ts
frontend/tests/
├── unit/…                           # components, hook, dialogs, axe
└── e2e/printers-us{1..5}-*.spec.ts  # + updated labels-us{1..3}
.specify/memory/design-guidelines.md # + 3q Drucker, 3i disabled options
```

**Structure Decision**: the existing web application layout (`backend/`, `frontend/`, `infra/`) and the existing connector
project. Printer management is a new `Printers` folder in `Kilian.Api` (as `Registers`); label printing stays in `Labels`
and only gains the printer. The connector project keeps its name; it now serves one printer per installation.

## Complexity Tracking

No violations.
