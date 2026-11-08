# Implementation Plan: Label Printing (Etikettendruck)

**Branch**: `feat/006-label-printing` | **Date**: 2026-11-02 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/006-label-printing/spec.md`

## Summary

Every article with EANs gets exactly one main EAN, chosen in the article form. Users print square price labels
(barcode of the main EAN, its digits, "€ 9,90") on the shop's Dymo LabelWriter 450 from three places:

- the article details page;
- each line of a delivery draft: a quantity dialog, or the delivered quantity at once;
- a finalized delivery, as one bulk job.

There is no browser print dialog, and any signed-in device can print.

How:

- **Main EAN**: `ArticleEans` gains `IsMain` (filtered unique index) and `AddedOrder` (sequence).
  - One rule function decides the main EAN on every save.
  - The migration derives the order of existing EANs from the history and marks the earliest as main.
  - The history records "Haupt-EAN: alt → neu" (R3).
- **Print path**: maintainer decision 2026-11-02, Windows print server and cloud relay.
  1. KILIAN validates the request, snapshots EAN and price into a short-lived job row, and rings a doorbell through
     **Azure Web PubSub (Free)**.
  2. A small **Windows service in the shop** (`Kilian.LabelConnector`) holds an outbound WebSocket. It fetches the
     job's label images from KILIAN with its own **certificate-based Entra identity**, encodes them into LW450
     commands, and writes them RAW to the Dymo queue.
  3. It reports the result back.

  Nothing in the shop accepts inbound connections, and KILIAN keeps scaling to zero (R1, R2, R6, R7).
- **Label**, split between format and printer (maintainer decision 2026-11-02):
  - **KILIAN** renders a 1-bit image bound only to the label format: 25,4 × 25,4 mm at 300 dpi = 300 × 300 px, binary
    PBM. It uses whole-pixel EAN-13/EAN-8 modules and bitmap glyphs generated from DejaVu Sans, with no imaging
    dependency (R4).
  - **The connector** holds the printer profile (model LW450, placement offsets) and encodes the images 1:1 into LW450
    raster commands, with no scaling (R5).

  A printer spike fixes the offsets first. A layout change ships with KILIAN; a printer change touches only the
  connector.
- **Outcomes and exactly once**: the client sends a `jobId` as idempotency key, and jobs move through conditional
  status transitions:
  - not fetched within 5 s → expired → "failed";
  - fetched but no result within 20 s → "unknown".

  This works across replicas (R9).
- **UI**:
  - a quantity dialog and a bulk dialog;
  - an action on the article details page;
  - two icon buttons per delivery line, and "Alle Etiketten drucken" on finalized deliveries;
  - the main EAN radio group in the EAN list field.

  Design guidelines go to 1.9.0 (R11).
- **Cost**: Web PubSub Free_F1, €0/month; no change to the Container App or the database tier (Constitution Check V).

Decisions and rejected alternatives are in [research.md](./research.md).

## Technical Context

- **Language/Version**: C# on .NET 10 (LTS); TypeScript 5.9 (strict), Node.js 24. Unchanged. New: a second .NET 10
  project (the connector), deployed as a Windows service (win-x64, self-contained).
- **Primary Dependencies**:
  - Existing: ASP.NET Core 10 minimal APIs, EF Core 10 (SqlServer), OpenTelemetry; React 19, React Router 8, the
    existing API client.
  - **New packages**:
    - `Azure.Identity`: KILIAN's managed identity for Web PubSub, and the connector's certificate credential.
    - `Azure.Messaging.WebPubSub`: KILIAN, for token and send.
    - `Microsoft.Extensions.Hosting.WindowsServices`: connector only.

    Each is justified in Complexity Tracking.
  - There is no barcode, imaging or font package.
- **Storage**: Azure SQL Database (existing).
  - `ArticleEans` gains `IsMain` and `AddedOrder`, plus the sequence `ArticleEanOrder`.
  - One new operational table: `LabelPrintJobs` (rows live at most 24 h).
  - `HistoryChange` gains the field `mainEan` ([data-model.md](./data-model.md)).
- **Testing**:
  - As in 005: xUnit unit and integration tests against real SQL Server (`KILIAN_TEST_SQL`); Vitest, Testing Library
    and `vitest-axe`; Playwright and axe E2E against the container image.
  - New:
    - **Golden image tests**: rendered labels compared with committed PBM files, plus a test decoder that reads the
      bars back to the EAN.
    - Connector tests on Linux with fake socket, KILIAN and spooler, including byte-exact `Lw450Encoder` output for the
      golden PBM files.
    - Integration tests that play the connector, using `FakeTimeProvider` for the 5 s and 20 s limits.
    - The E2E fake connector (R12).
    - A manual printer spike and scanner run (SC-004) with the real LW450.
- **Target Platform**:
  - KILIAN: unchanged (Linux container on Azure Container Apps; browsers from 360 px).
  - Connector: Windows 10/11 or Windows Server 2016+ (the shop's print server), with the Dymo LW450 on a local queue.
- **Project Type**: Web application (one deployable image), plus one on-premises Windows service in the same
  repository.
- **Performance Goals**:
  - SC-003: first label within 10 s of confirming. The expected path is about 1 s: doorbell under 100 ms, fetch and
    render under 300 ms, spooling under 500 ms. Hard limits are 5 s to fetch and 20 s to the result (R9).
  - SC-001: under 15 s and 3 actions from the details page.
- **Constraints**:
  - FR-015 / SC-006: exactly one print per confirmed action, also under duplicate doorbells, retries and two replicas.
  - FR-016a: any signed-in device, no per-device setup.
  - Constitution IV: no secret in the shop or in config. The connector uses a non-exportable certificate, and KILIAN
    uses its managed identity.
  - The doorbell carries no data.
  - Changing article saves use `If-Match` as before. Print requests change no existing resource.
  - WCAG 2.1 AA, German UI, English API and data names, 360 px, design guidelines (FR-022).
  - Label: KILIAN renders 25,4 × 25,4 mm at 300 dpi (300 × 300 px); the connector prints one pixel per dot, never
    scaled. Barcode modules are whole pixels (EAN-13 at 2 px ≈ 0,17 mm, EAN-8 at 3 px), checked in the spike against
    the shop's scanners.
- **Scale/Scope**:
  - Typically 1–60 labels per job; at most 500 articles × 50 labels.
  - A few prints per hour at peak.
  - One printer and one connector.
  - Changes:
    - 0 new routes; 3 changed pages (article details, delivery editor, movement details) and one changed form field
      (EAN list).
    - 1 new user API operation and 3 connector operations.
    - Changed schemas: `ArticleEan`, `ArticleInput`, `LineArticle`, `LookupArticle`, `HistoryChange` and
      `Permission`.

No open "NEEDS CLARIFICATION" items remain. The print server type and the print path were settled with the maintainer.
Everything else was resolved in [research.md](./research.md). Research marks two items to verify while implementing:
the printer's offsets (R5 spike), and the Web PubSub Free tier per region and subscription (R2).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.* Checked against constitution 1.2.0 and
[design-guidelines.md](../../.specify/memory/design-guidelines.md) 1.8.0.

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Each story starts with failing tests:<ul><li>unit: `MainEan.Resolve`, `LabelPrice`, `EanBarcode` (GS1 vectors), `LabelRenderer` (golden PBM), `LabelJobDocument`, print input validation;</li><li>integration: article create/update main-EAN rules and index, migration on seeded legacy rows, every label endpoint including the auth matrix both ways, the job state machine with fake time;</li><li>connector unit tests, including byte-exact `Lw450Encoder` output and the format-mismatch refusal;</li><li>component and axe tests for dialogs, buttons and the EAN field;</li><li>one E2E journey per story at 360 and 1280 px.</li></ul></li><li>Race tests: two parallel POSTs, duplicate `jobId`, a duplicate doorbell (second fetch → 410), expiry racing a late fetch.</li><li>The real-printer spike and SC-004 scanner run are manual, scripted in [quickstart.md](./quickstart.md).</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>One user endpoint for single and bulk prints, and one connector protocol of three calls.</li><li>A clean split: KILIAN knows only the label format and layout, the connector only the printer. Neither holds business data beyond the job.</li><li>Rendering is about 300 lines of our own code instead of an imaging stack.</li><li>No print history screen, no printer selection, no label templates (spec assumptions).</li><li>New: one project (connector), one Azure service category (Web PubSub) and three packages, all justified below.</li></ul> | ✅ (justified) |
| **III. Observability** | <ul><li>A structured log per job: `LabelPrint {JobId} {Outcome} {Reason} {ArticleCount} {LabelCount} {DurationMs}`, with `UserOid` from the existing request scope (FR-017: who, article count, labels, outcome). Article ids are logged as `ArticleIds`; no names.</li><li>Connector calls appear as requests in Application Insights; Web PubSub calls as dependencies.</li><li>Connector-side errors go to the Windows Event Log.</li><li>`/health/ready` is unchanged. A missing relay makes prints fail with `printerOffline`; it is not ill health.</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>New permission `labels.print` (User and Admin); deny by default.</li><li>The connector has its own app role `LabelConnector` on app-only tokens. User tokens are refused on connector endpoints and connector tokens on user endpoints, and both are tested.</li><li>No secret anywhere: KILIAN → Web PubSub by managed identity (`disableLocalAuth`); connector → Entra by a non-exportable certificate in the machine store.</li><li>All input validated server-side: items 1–500, count 1–50, unique articles, UUIDs, body ≤ 64 KB; result body enum.</li><li>The doorbell carries only a job id; fetch is single-use (410 afterwards).</li><li>Personal data: the actor `oid` in `LabelPrintJobs`, purged after 24 h (purpose: logging the outcome), and in logs as for every request. The connector never receives user data.</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>Web PubSub `Free_F1`: €0/month (20 connections, 20.000 messages/day; the expected load is under 100 messages a day). Cost driver: messages; the Standard tier (~€45/month) is never needed for one printer.</li><li>The Container App keeps `minReplicas: 0`: the long connection ends at Web PubSub. Connector calls happen at negotiate (rare) and during jobs, when the app is awake anyway.</li><li>Database: job rows purged after 24 h, a few KB each; PK-seek polling at 4 Hz for at most 20 s per print.</li><li>Egress: about 150 KB per typical job, within the free 100 GB.</li><li>Estimated added cost: **€0/month**. The Bicep module has an explicit SKU and is switched per environment.</li></ul> | ✅ |
| **UI Design Guidelines** (1.8.0) | <ul><li>Dialogs per section 5 (native `<dialog>`, focus, Enter and Esc, errors at the field, `role="alert"`); status bar confirmations (4); `RowActionButton` 44 × 44 px with full-sentence names (3h, 6); German texts in `de.ts` (7); the a11y checklist (8).</li><li>Additions amended to 1.9.0 in the implementing PR (R11): EAN field main radio and badge (3f), print action and hint on details pages (3a), delivery line print buttons and bulk action (3h), quantity and bulk dialogs (5), two icons (6).</li><li>No deviation.</li></ul> | ✅ |
| **Platform constraints** | <ul><li>React + TS strict; .NET 10, nullable, warnings as errors, also for the connector project.</li><li>OpenAPI: [contracts/openapi.yaml](./contracts/openapi.yaml), merged with 001–005 by the contract test (later feature wins for `ArticleEan`, `ArticleInput`, `ArticleRefusal`, `LineArticle`, `LookupArticle`, `HistoryChange`, `Permission`); TS types regenerated.</li><li>Concurrency: the article save keeps `If-Match`. Label prints create rather than change, so there is no ETag; idempotent by `jobId`.</li><li>New Azure service category: Web PubSub (justified). No new datastore or language.</li><li>Bicep for Web PubSub, its role assignment and the identity changes.</li></ul> | ✅ (justified) |
| **Workflow gates** | <ul><li>Short-lived branch via PR; all suites (including E2E against the locally built image) green locally before the PR (CLAUDE.md).</li><li>CI gains the connector build and tests (in `dotnet test backend`), the win-x64 publish artifact, and the test-switch guard extended to `LabelPrinting__Relay`.</li><li>Bicep `what-if` covers the new module.</li><li>The migration is additive (new columns with defaults, new tables, an index), so rollback by image works. The 005 image ignores the new columns, and the `IsMain` default 0 keeps the filtered index valid.</li></ul> | ✅ |

**Post-design re-check (after Phase 1)**: [data-model.md](./data-model.md), [contracts/](./contracts/) and
[quickstart.md](./quickstart.md) add nothing beyond the above.

- Every endpoint names its permission or policy.
- Article save keeps `If-Match`. Print creation is idempotent by `jobId`, and connector transitions are conditional
  updates.
- Bodies and lists are bounded: 500 items, 50 labels, 64 KB, purge after 24 h.
- The connector has no inbound port and no secret.
- The only stored personal data is the actor `oid`, for 24 h.

**All gates pass.**

## Project Structure

### Documentation (this feature)

```text
specs/006-label-printing/
├── spec.md
├── plan.md              # this file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1: automated checks, printer spike, shop setup, manual scenarios
├── contracts/
│   ├── openapi.yaml     # label endpoints, connector endpoints, changed article/stock schemas (merged with 001–005)
│   ├── connector.md     # doorbell message, job document, printer encoding, result, config and install
│   └── ui-routes.md     # changed pages, dialogs, buttons, German texts
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

New and changed paths only; everything else is as in [005's plan](../005-stockkeeping/plan.md#project-structure).

```text
.specify/memory/design-guidelines.md       # 1.9.0: EAN main radio/badge, print action, line buttons, dialogs, icons (R11)
.github/workflows/ci.yml                   # + connector win-x64 publish artifact; test-switch guard + LabelPrinting__Relay
infra/
├── main.bicep                             # + deployLabelRelay param, webpubsub module, LabelPrinting__* app settings
├── modules/webpubsub.bicep                # Free_F1, disableLocalAuth, hub "labels", Service Owner role for the app identity
├── modules/containerapp.bicep             # + LabelPrinting__WebPubSubEndpoint, LabelPrinting__Hub env
├── identity.bicep                         # + app role LabelConnector; connector app registration (cert), role assignment
└── identity-fallback.sh                   # same steps
tools/labels/make_glyphs.py                # one-off: DejaVu Sans → LabelGlyphs.cs (run in python:3 container)
backend/
├── Directory.Packages.props               # + Azure.Identity, Azure.Messaging.WebPubSub, Microsoft.Extensions.Hosting.WindowsServices
├── Kilian.slnx                            # + connector and its tests
├── src/Kilian.Api/
│   ├── Program.cs                         # + AddLabelPrinting(), MapLabelPrinting(), MapLabelConnector()
│   ├── Auth/Permissions.cs                # + LabelsPrint (User and Admin)
│   ├── Auth/AuthExtensions.cs             # app tokens with role LabelConnector accepted; policy "LabelConnector"
│   ├── Data/KilianDbContext.cs            # ArticleEans columns, index, sequence; LabelPrintJobs
│   ├── Data/Migrations/                   # + AddLabelPrinting (generated + SQL backfill of AddedOrder/IsMain)
│   ├── Articles/
│   │   ├── ArticleEan.cs                  # + IsMain, AddedOrder
│   │   ├── MainEan.cs                     # Resolve(current, kept, added, requested) (R3)
│   │   ├── ArticleInput.cs                # + mainEan, validation notInList
│   │   ├── ArticleEndpoints.cs            # ReplaceEansAsync applies MainEan; ordering main first, then AddedOrder
│   │   ├── ArticleHistory.cs              # + mainEan change
│   │   └── ArticleDetails.cs              # ArticleEanResponse + isMain
│   ├── Stock/MovementResponse.cs          # LineArticle + mainEan
│   ├── Stock/ArticleLookup.cs             # match + mainEan
│   ├── Labels/
│   │   ├── LabelPrice.cs                  # "€ 1.234,50"
│   │   ├── EanBarcode.cs                  # module patterns EAN-13/EAN-8
│   │   ├── LabelGlyphs.cs                 # generated bitmap glyphs (licence notice)
│   │   ├── LabelFormat.cs                 # S0929120: 25,4 × 25,4 mm, 300 dpi, safe area
│   │   ├── LabelImage.cs, LabelRenderer.cs   # 1-bit image, layout, PBM writer (R4)
│   │   ├── LabelJobDocument.cs            # job document for the connector, gzip (R5)
│   │   ├── LabelPrintingOptions.cs        # Relay, Hub, WebPubSubEndpoint, timeouts
│   │   ├── LabelPrintJob.cs
│   │   ├── LabelPrintInput.cs             # body parse + validation codes
│   │   ├── LabelPrintService.cs           # validate → snapshot → insert/purge → ring → wait (R9)
│   │   ├── ILabelRelay.cs, WebPubSubLabelRelay.cs, TestLabelRelay.cs
│   │   ├── LabelPrintingEndpoints.cs      # /api/label-prints
│   │   └── LabelConnectorEndpoints.cs     # /api/label-connector/negotiate, /jobs/{id}, /jobs/{id}/result
│   └── Hosting/TestAuth/                  # + connector test token, /api/test/label-jobs, /api/test/label-printer, fake connector, EanImageDecoder
├── src/Kilian.LabelConnector/             # Windows service (R6)
│   ├── Program.cs                         # host, UseWindowsService, EventLog
│   ├── ConnectorOptions.cs, PrinterProfile.cs, appsettings.json   # printer profile: model, dpi, placement (R5)
│   ├── KilianClient.cs                    # token (cert), negotiate, fetch job document, result
│   ├── Pbm.cs                             # PBM reader
│   ├── Lw450Encoder.cs                    # images → LW450 raster commands, no scaling (R5)
│   ├── DoorbellListener.cs                # ClientWebSocket, reconnect/back-off
│   ├── JobWorker.cs                       # single consumer, de-duplication, status → outcome
│   ├── IRawPrinter.cs, WinspoolRawPrinter.cs   # P/Invoke winspool.drv, [SupportedOSPlatform("windows")]
│   └── install.ps1, uninstall.ps1
└── tests/
    ├── Kilian.Api.UnitTests/Labels/       # price, barcode, renderer (golden PBM + decoder), job document, input
    ├── Kilian.Api.UnitTests/Articles/     # MainEan.Resolve, history mainEan
    ├── Kilian.Api.IntegrationTests/Labels/    # endpoints, auth matrix, state machine, races, purge
    ├── Kilian.Api.IntegrationTests/Articles/  # main EAN create/update/remove, index, migration backfill
    └── Kilian.LabelConnector.Tests/       # worker loop, de-duplication, back-off, status mapping, result reporting,
                                           # Lw450Encoder (byte-exact for golden PBM), format mismatch, --file mode
frontend/src/
├── api/schema.d.ts                        # regenerated
├── i18n/de.ts                             # + labels.*, articles.ean.main.*
├── components/Icons.tsx                   # + printer, printerStack
└── sections/
    ├── labels/
    │   ├── useLabelPrint.ts               # print(items) with jobId and guard
    │   ├── LabelPrintDialog.tsx (+ .module.css)
    │   ├── BulkLabelPrintDialog.tsx (+ .module.css)
    │   ├── formatLabelPrice.ts, labelTexts.ts, types.ts
    ├── articles/EanListField.tsx          # main radio group / badge, order, auto-move on remove
    ├── articles/ArticleActionButtons.tsx  # + "Etiketten drucken" / hint
    ├── articles/ArticleDetailsPage.tsx    # EAN group main first with "Haupt-EAN"
    ├── articles/articleHistory.ts         # + "Haupt-EAN" label
    └── stock/
        ├── MovementLines.tsx              # deliveries: two print buttons per line, no-EAN hint
        └── MovementDetailsPage.tsx        # finalized delivery: "Alle Etiketten drucken"
frontend/tests/
├── unit/labels/                           # dialogs, hook, price format vectors, axe
├── unit/articles/                         # EAN field main rules, details EAN group, action/hint
├── unit/stock/                            # line buttons (names, disabled states, prefill), bulk action
└── e2e/labels-us{1..3}-*.spec.ts          # one journey per story, 360 and 1280 px, via the fake connector
```

**Structure Decision**: The same two source roots and one image for KILIAN. Label logic is one feature folder
(`Labels/`) in the API and one section folder (`sections/labels/`) in the frontend, used by the articles and stock
sections. The connector is a second, independently deployed .NET project inside `backend/`, so the existing restore,
format, build and test steps cover it. It is published as a workflow artifact, not as part of the image.

## Complexity Tracking

| Choice | Why needed | Simpler alternative rejected because |
|---|---|---|
| New project `Kilian.LabelConnector` (on-premises Windows service) | The printer is reachable only from the shop network, and printing must work from any device without a dialog (FR-011, FR-016a) | Browser-side automation needs per-device setup and fails on phones and tablets. A connector reached by the browser over the LAN needs certificates and DNS on a private IP, plus permission prompts (R1) |
| New Azure service category: Web PubSub (Free_F1) | The connector needs a push channel to the shop without inbound ports, while KILIAN scales to zero | The connector long-polling KILIAN keeps a replica awake (~€13/month, over the €10 budget). Azure Relay costs ~€9/month. Service Bus needs a second channel and a key in the shop (R1, R2) |
| `Azure.Identity` + `Azure.Messaging.WebPubSub` | Managed-identity token generation and send for Web PubSub. Certificate-based client credentials for the connector | Hand-written REST calls with hand-signed JWTs would re-implement token acquisition and caching, and would need a key instead of the managed identity |
| `Microsoft.Extensions.Hosting.WindowsServices` | The connector must run unattended, start with the machine and log to the Event Log | A hand-written `ServiceBase` with its own lifetime and logging glue is more code. A tray app stops without a logged-on user (R6) |
| Second Entra app registration with a certificate credential | The connector must authenticate to KILIAN without a user and without a stored secret (Principle IV) | A client secret is a plain-text secret on disk. Azure Arc managed identity needs agent onboarding on a shop machine (R7) |
| Operational table `LabelPrintJobs` (24 h) | Exactly-once printing and a correct sent/failed/unknown across two replicas (FR-014, FR-015, SC-006) | An in-memory registry breaks with `maxReplicas: 2`. Without state, a duplicated doorbell could print twice (R9) |
| Own label renderer and bitmap glyphs, own LW450 encoder | Whole-pixel barcode modules printed 1:1 for reliable scanning (SC-004). RAW printing needs a bitmap and the printer's raster commands. Both are testable on Linux | `System.Drawing` printing is unsupported in services. Imaging and barcode packages (SkiaSharp, ZXing.Net) are large for 14 glyphs and two symbologies (R4) |
