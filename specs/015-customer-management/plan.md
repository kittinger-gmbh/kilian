# Implementation Plan: Customer management (Kunden)

**Branch**: `015-customer-management` | **Date**: 2026-12-10 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/015-customer-management/spec.md`

## Summary

The shop keeps a register of regular customers. A new section "Kunden" lists them with column filters, shows details with their linked
sales and revenue, and creates, edits, deactivates, deletes (without sales) and anonymises (with sales, Admin) them. Every customer holds
one card number from the private range `2147391` + 5 scrambled digits + check digit, generated on save or taken from a pre-printed card,
and can be printed as a label (006). Admins maintain discount levels (one default). At the till, scanning a card or "Kunde suchen" links
the customer; every eligible line gets the customer percentage as its **default line discount**, which a cashier-entered line discount
(now € or %) replaces; the whole-sale discount follows as in 010. Categories can exclude their articles from the customer discount.
PLZ, Ort and street come from searchable dropdowns over a reduced copy of the official Austrian address register, refreshed by a
scheduled job; the same job anonymises or deletes customers three years after their last sale.

How:

- **Storage**: new tables `Customers`, `CustomerCardNumbers`, `DiscountLevels`, `AddressDirectoryVersions`, `AddressPlaces`,
  `AddressStreets`, `AddressDirectoryState`, `MaintenanceRuns`; sequences `CustomerCardNumbers`, `CustomerNumbers`; new columns on
  `Categories`, `RegisterTransactions`, `RegisterSaleLines`; history kinds. One additive migration ([data-model.md](./data-model.md)).
- **API**: `/api/customers…`, `/api/discount-levels…`, `/api/address-directory…`; amended sale input/records, category and lookup shapes
  ([contracts/openapi.yaml](./contracts/openapi.yaml)). Personal data only in bodies, never in URLs (R8).
- **Checkout**: `PosMath` + `posMath.ts` gain the percent line discount (shared fixture); `SaleRecorder` takes the customer lock between
  state and articles and records the snapshot (R5, R6).
- **Scheduled work**: one Azure Container Apps Job running the same image with `--job maintenance` daily: retention sweep, then address
  directory check/import (R1–R3).
- **UI**: section "Kunden" (list, form, details), admin "Rabattstufen", "Adressregister", "Aufbewahrungsfristen", the customer bar and
  search dialog in the Kassa, €/% in the line discount dialog, category checkbox ([contracts/ui-routes.md](./contracts/ui-routes.md)).
- **Cost**: one new Container Apps Job inside the free grant; estimated €0/month (Constitution Check V).

Decisions and rejected alternatives are in [research.md](./research.md).

## Technical Context

- **Language/Version**: C# on .NET 10 (LTS); TypeScript 5.9 (strict), Node.js 24. Unchanged.
- **Primary Dependencies**: none new. Backend: ASP.NET Core 10 minimal APIs, EF Core 10 (SqlServer, `SqlBulkCopy` from
  Microsoft.Data.SqlClient already referenced), `System.IO.Compression` for the ZIP, OpenTelemetry. Frontend: React 19, React Router, the
  existing API client and components (`SearchableSelect`, `SegmentedControl`, `ConfirmDialog`, `Collapsible`, `HistoryList`, camera scanner).
- **Storage**: Azure SQL Database (existing, Basic 5 DTU / 2 GB). Eight new tables, three changed, two sequences.
- **Testing**: xUnit unit tests (card scramble, `PosMath`, BEV parser on a fixture ZIP, history scrubber, retention dates) and integration
  tests against SQL Server (`KILIAN_TEST_SQL`) per endpoint and refusal code, incl. races (parallel creates, anonymise vs finalize, import
  swap vs reads); Vitest + Testing Library + `vitest-axe`; Playwright + axe E2E against the container image (US1–US7) at 360, 1024 (touch)
  and 1280 px; seeded performance run with 10 000 customers.
- **Target Platform**: unchanged web app (Linux container on Azure Container Apps) plus one Container Apps Job from the same image.
- **Project Type**: Web application (one ASP.NET Core host serving SPA and API, with database); the job is a second entry mode of the same
  assembly.
- **Performance Goals**: SC-001 card scan → customer linked < 2 s (p95; one PK/unique-index seek); "Kunde suchen" results < 1 s; list
  filters < 1 s at 10 000 customers (SC-007); address dropdowns < 300 ms (index seeks on the active version); finalize p95 stays < 500 ms
  (one extra row lock and update).
- **Constraints**:
  - No personal data in URLs, logs or telemetry (Principle III/IV, FR-046); anonymisation scrubs history (FR-044).
  - Card numbers never reused (sequence `NO CYCLE` + `CustomerCardNumbers` table); article EANs refuse the customer prefix (FR-016) and the
    migration aborts with a clear message if an existing article EAN uses it.
  - Lock order register → state → customer → articles → location (R6).
  - ETags on customers and discount levels; sales stay creations with client ids (010).
  - The address importer must never leave a half-imported directory (R3).
  - Austrian addresses only; German UI, English API and data names; WCAG 2.2 AA; touch sizes of 3p in the Kassa.
- **Scale/Scope**: ~1 000–10 000 customers, 1–3 registers, ~150 transactions per register and day; directory ≈ 150 000–300 000 street rows.
  New routes: 4 under `/kunden`, 4 admin; ~22 new API operations; changed operations: `recordSale`, the card payment start (013),
  `getRegisterTransaction`, `lookupArticle` / till article search, category create/update/read, article EAN validation.

Unverified external facts about the BEV download are listed in [research.md R2](./research.md#r2-bev-address-register-as-the-source-of-plz-ort-and-street);
they do not block planning: the importer is configuration-driven and task T001 verifies them first. No "NEEDS CLARIFICATION" remains.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.* Checked against constitution 1.4.0 and the design system
(`kittinger.md`, `kilian.md`, `design-guidelines.md` 2.5.0). Result before research: pass with one justified item (new Azure resource);
re-checked after Phase 1: unchanged.

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Card scramble: a failing test pins bijection over 0…99 999 and ten vectors before `CustomerCards` exists.</li><li>New vectors in `backend/tests/Fixtures/pos-math.json` (percent line discounts, returns, customer default + transaction discount) fail on both sides first.</li><li>BEV parser written against a fixture ZIP built from the verified headers (T001).</li><li>Integration test per endpoint and refusal code; races: parallel creates, anonymise vs finalize, delete vs finalize, directory swap vs reads.</li><li>Component + axe tests for every new screen and dialog; one E2E journey per user story (US1–US7) and the retention run.</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>No new project or dependency; the job is a second entry mode of `Kilian.Api`.</li><li>Reuse: EAN module, sequence pattern of `CustomEans`, history, label printing (006), list/filter components, `DiscountDialog` pattern.</li><li>Directory reduced to PLZ/place/street (no house numbers, no geometry).</li><li>No customer copy in sales (nothing to scrub), no batch card printing, no loyalty points.</li><li>One justified addition: the Container Apps Job (Complexity Tracking).</li></ul> | ✅ |
| **III. Observability** | <ul><li>Structured logs: `Customer {Action} {CustomerId}`, `SaleRecorded … CustomerLinked={bool}`, `Retention {Anonymised} {Deleted}`, `AddressDirectory {Outcome} {ReferenceDate} {Places} {Streets} {DurationMs}` – ids and counts only.</li><li>Job executions visible in Azure Monitor; alert on a failed execution or none successful in 36 h (`alerts.bicep`).</li><li>Frontend strips the query string of `/kunden` routes from error reports.</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>Six permissions, deny by default; anonymise, card replacement, retention list, directory status and level management Admin-only.</li><li>Server-side validation of every field (lengths, formats, check digit, range, directory membership).</li><li>Personal data minimised (only name required), purpose (discounts, sales history) and retention (3 years after last sale) documented in the spec; deletion and anonymisation incl. history; no personal data in URLs, logs, telemetry or label job logs.</li><li>Job uses the app's managed identity; the BEV download is public data over HTTPS.</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>New resource: Container Apps Job (consumption). ~31 runs × ~3 min × 0.5 vCPU/1 GiB ≈ 2 800 vCPU-s, 5 600 GiB-s per month, inside the monthly free grant (180 000 vCPU-s, 360 000 GiB-s) → **€0/month**; cost driver: run duration (import days ~15 min, twice a year).</li><li>Database +30–80 MB (directory, two versions briefly during import) + a few MB customers, inside 2 GB.</li><li>Bounded queries: list paged by 50, dropdowns ≤ 30, till search ≤ 20; `LastSaleAt` avoids aggregate scans in the sweep; revenue is one indexed aggregate per details read.</li></ul> | ✅ |
| **UI Design Guidelines** | <ul><li>List, form, details, admin pages per 3, 3a, 3c, 3d, 3e, 3o, 5; vendor page and article list as references.</li><li>Sanctioned additions written into `design-guidelines.md` in the implementing PR: async options for `SearchableSelect` (3i), new section 3s "Kunde in der Kassa" (customer bar, search dialog, "Kundenrabatt" line text, €/% in the line dialog).</li><li>Glossary in `kilian.md` section 7: Kunde, Kundenkarte, Kartennummer, Rabattstufe, Kundenrabatt, Adressregister, Anonymisieren, Aufbewahrungsfrist.</li><li>No deviation from the company layer.</li></ul> | ✅ |
| **Platform constraints** | <ul><li>React + TS strict; .NET 10, nullable, warnings as errors.</li><li>OpenAPI generated and checked against [contracts/openapi.yaml](./contracts/openapi.yaml) by the merged contract test; amended schemas updated in 003/004/005/006/010/013 contract files.</li><li>Concurrency: `If-Match` on every customer and level change (412/428, German message, current state shown).</li><li>IaC: the job in Bicep (`modules/maintenancejob.bicep`), validated by `bicep build` and `what-if`.</li><li>Migration additive; existing sale lines get `LineDiscountSource` from `LineDiscount`.</li></ul> | ✅ |

## Project Structure

### Documentation (this feature)

```text
specs/015-customer-management/
├── plan.md              # This file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/
│   ├── openapi.yaml     # API additions and amendments
│   └── ui-routes.md     # Routes, screens, German texts
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
backend/src/Kilian.Api/
├── Customers/                      # new
│   ├── Customer.cs                 # entity, CustomerStatus
│   ├── CustomerCardNumber.cs       # issued-numbers table
│   ├── CustomerCards.cs            # prefix, Feistel scramble, NextAsync, Validate (R4)
│   ├── CustomerEndpoints.cs        # CRUD, active, anonymise, card, query, search, card-lookup, duplicates, sales, history, card-labels
│   ├── CustomerInput.cs            # validation codes
│   ├── CustomerQuery.cs            # filters/sort/paging (R8)
│   ├── CustomerResponse.cs
│   ├── CustomerHistory.cs          # field list, personal-field scrubber (R7)
│   ├── CustomerEraser.cs           # anonymise/delete under the customer lock (R6, R7)
│   └── CustomerRetention.cs        # due-date rule + sweep (FR-046a/b)
├── DiscountLevels/                 # new: entity, endpoints, input, history
├── AddressDirectory/               # new
│   ├── AddressDirectoryEntities.cs # versions, places, streets, state
│   ├── AddressDirectoryEndpoints.cs
│   ├── AddressDirectoryOptions.cs  # SourceUrl, LinkPattern, encoding, table/column names
│   ├── BevArchiveReader.cs         # streams the ZIP, yields (plz, place, street)
│   └── AddressDirectoryImporter.cs # conditional GET, bulk insert, swap, cleanup (R3)
├── Maintenance/                    # new: MaintenanceJob.cs (entry for --job maintenance), MaintenanceRun.cs
├── Pos/                            # changed: PosMath, SaleDocument, SaleRecorder, RegisterSaleLine, RegisterTransaction,
│                                   #          RegisterTransactionResponse, cancellation, card payment sale input
├── Categories/                     # changed: NoCustomerDiscount, history field
├── Articles/                       # changed: Ean validation (customerRange), ArticleLookup (customerDiscountEligible)
├── Labels/                         # changed: snapshot item with CustomerId, nullable price; LabelRenderer without price line
├── Auth/Permissions.cs             # + six permissions
├── History/HistoryEntry.cs         # + entity types, events
├── Data/KilianDbContext.cs, Data/Migrations/*AddCustomers*
└── Program.cs                      # --job maintenance branch (R1)

backend/tests/
├── Kilian.Api.UnitTests/Customers, …/AddressDirectory, …/Pos (PosMath vectors)
├── Kilian.Api.IntegrationTests/Customers, …/DiscountLevels, …/AddressDirectory, …/Pos (customer sales), …/Maintenance
└── Fixtures/pos-math.json (+ vectors), Fixtures/address-register/ (fixture ZIP + its source CSVs)

frontend/src/
├── sections/customers/             # new: CustomerListPage, CustomerTable, CustomerFilters, CustomerFormPage, CustomerDetailsPage,
│                                   #      CustomerSales, AddressFields, DuplicateDialog, CardLabelDialog (wraps 006 dialog), types, de texts
├── sections/admin/                 # + DiscountLevel pages, AddressDirectoryPage, RetentionPage, category checkbox
├── sections/pos/                   # changed: basketReducer (customer, line discount kind/source, eligibility), posMath.ts,
│                                   #          useScan (customer prefix), CustomerBar, CustomerSearchDialog, line discount dialog €/%,
│                                   #          PaymentStep (sale input), TransactionDetailsPage
├── components/SearchableSelect.tsx # async options mode (R13)
├── shell/sections.ts               # Kunden section, admin links
└── e2e/customers.*.spec.ts         # US1–US7

infra/
├── modules/maintenancejob.bicep    # new Container Apps Job (schedule trigger, managed identity, env from app)
├── modules/alerts.bicep            # + job failure alert
└── main.bicep                      # wires the job

.specify/memory/design-guidelines.md, .specify/memory/design-system/kilian.md   # 3i, 3s, glossary
```

**Structure Decision**: the existing web application layout (one backend project, one frontend, shared tests and infra). Each new domain
gets its own folder like `Articles/` and `Registers/`; the maintenance job lives in the same assembly so it shares `KilianDbContext`,
options and telemetry.

## Implementation phases (input for /speckit-tasks)

1. **Verify & foundations**: T001 BEV download facts (URL, tables, encoding, reference date, Ort source) → fixture ZIP; migration; permissions;
   history kinds; `CustomerCards` (scramble) with tests.
2. **US3 discount levels** (needed by US1/US2) and the category flag.
3. **US1 customers**: CRUD, query, duplicates, list/form/details.
4. **US2 checkout**: `PosMath`/fixture, sale input/records, `SaleRecorder` lock and snapshot, card payment input, Kassa UI, receipt details.
5. **US4 sales & revenue** on the details page.
6. **US5 address directory**: importer, endpoints, async dropdowns, status page, job entry mode, Bicep job + alert.
7. **US6 deactivate/anonymise/delete** + retention sweep and Admin list.
8. **US7 card label** via 006.
9. **Polish**: guidelines/glossary amendments, contract files of earlier features, performance seed, e2e at three widths.

## Open questions for the maintainer

None blocking. To confirm during T001/implementation (defaults in brackets):

1. The card prefix (`2147391`).
2. "Ort" from the register's Ortschaft, or a postal place name if the files carry one (prefer the postal name).
3. If the BEV file URL changes per release, following the download page link is acceptable (yes).

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|---|---|---|
| New Azure resource: Container Apps Job `kilian-maintenance` | Daily retention sweep (FR-046a) and directory refresh (FR-037, SC-006) must run although the web app scales to zero | Hosted service in the app does not run while scaled to zero; `minReplicas = 1` costs ~€15–30/month; Functions/Logic Apps add a service category and a deployable |
| New UI pattern: async options in `SearchableSelect`, Kassa section 3s | Dropdowns over ~300 000 streets cannot be loaded whole; the customer bar has no existing pattern | Static options would load MBs per form; a separate autocomplete component would duplicate `SearchableSelect` |
