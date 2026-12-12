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
Street, house number, PLZ and Ort are plain text with format checks (no address lookup for now); a scheduled job anonymises or deletes
customers three years after their last sale.

How:

- **Storage**: new tables `Customers`, `CustomerCardNumbers`, `DiscountLevels`; sequences `CustomerCardCounter`, `CustomerNumbers`; new columns on
  `Categories`, `RegisterTransactions`, `RegisterSaleLines`; history kinds. One additive migration ([data-model.md](./data-model.md)).
- **API**: `/api/customers…`, `/api/discount-levels…`; amended sale input/records, category and lookup shapes
  ([contracts/openapi.yaml](./contracts/openapi.yaml)). Personal data only in bodies, never in URLs (R8); the till gets the slim `TillCustomer`, the duplicate check the slim `DuplicateMatch`.
- **Checkout**: `PosMath` + `posMath.ts` gain the percent line discount (shared fixture); `SaleRecorder` takes the customer lock between
  state and articles and records the snapshot (R5, R6); cashiers are trusted (FR-028), the server recomputes euro amounts only; a removed
  line discount sticks (`discountRemoved` per line, R5).
- **Scheduled work**: one Azure Container Apps Job running the same image with `--job maintenance` daily: the retention sweep (R1).
- **Duplicates**: one C# function `DuplicateKeys` folds case, spaces, ß and "str."/"strasse"; the endpoint loads the customers with the same
  PLZ (index on `Plz`) and compares in memory; no stored keys (R10).
- **UI**: section "Kunden" (list with filters and sort in memory only, form, details), admin "Rabattstufen", "Aufbewahrungsfristen", the customer bar and
  search dialog in the Kassa, €/% in the line discount dialog, category checkbox ([contracts/ui-routes.md](./contracts/ui-routes.md)).
- **Cost**: one new Container Apps Job inside the free grant; estimated €0/month (Constitution Check V).

Decisions and rejected alternatives are in [research.md](./research.md).

## Technical Context

- **Language/Version**: C# on .NET 10 (LTS); TypeScript 5.9 (strict), Node.js 24. Unchanged.
- **Primary Dependencies**: none new. Backend: ASP.NET Core 10 minimal APIs, EF Core 10 (SqlServer), OpenTelemetry. Frontend: React 19,
  React Router, the existing API client and components (`SearchableSelect`, `SegmentedControl`, `ConfirmDialog`, `Collapsible`,
  `HistoryList`, camera scanner).
- **Storage**: Azure SQL Database (existing, Basic 5 DTU / 2 GB). Three new tables (`Customers`, `CustomerCardNumbers`, `DiscountLevels`), three changed, two sequences.
- **Testing**: xUnit unit tests (card scramble, `PosMath`, duplicate key folding, history scrubber, retention dates) and integration
  tests against SQL Server (`KILIAN_TEST_SQL`) per endpoint and refusal code, incl. races (parallel creates, anonymise vs finalize); Vitest + Testing Library + `vitest-axe`; Playwright + axe E2E against the container image (US1–US6) at 360, 1024 (touch)
  and 1280 px; seeded performance run with 10 000 customers.
- **Target Platform**: unchanged web app (Linux container on Azure Container Apps) plus one Container Apps Job from the same image.
- **Project Type**: Web application (one ASP.NET Core host serving SPA and API, with database); the job is a second entry mode of the same
  assembly.
- **Performance Goals**: SC-001 card scan → customer linked < 2 s (p95; one PK/unique-index seek); "Kunde suchen" results < 1 s; list
  filters < 1 s at 10 000 customers (SC-007); the duplicate check < 300 ms (index seek on `Plz`, comparison in memory); finalize p95 stays < 500 ms
  (one extra row lock and update).
- **Constraints**:
  - No personal data in URLs, logs or telemetry (Principle III/IV, FR-046); list filters and sort live in memory only, only `page` is in
    the URL (FR-003); the till receives only `TillCustomer` data (FR-022); anonymisation scrubs history (FR-044).
  - Card numbers never reused (sequence `NO CYCLE` + `CustomerCardNumbers` table); article EANs refuse the customer prefix (FR-016) and the
    migration aborts with a clear message if an existing article EAN uses it.
  - Lock order register → state → customer → articles → location (R6).
  - ETags on customers and discount levels; sales stay creations with client ids (010).
  - Austrian addresses only, as plain text; German UI, English API and data names; WCAG 2.2 AA; touch sizes of 3p in the Kassa.
- **Scale/Scope**: ~1 000–10 000 customers, 1–3 registers, ~150 transactions per register and day.
  New routes: 4 under `/kunden`, 3 admin; 22 new API operations (as in `contracts/openapi.yaml`); changed operations: `recordSale`, the card payment start (013),
  `getRegisterTransaction`, `lookupArticle` / till article search, category create/update/read, article EAN validation.

No "NEEDS CLARIFICATION" remains.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.* Checked against constitution 1.4.0 and the design system
(`kittinger.md`, `kilian.md`, `design-guidelines.md` 2.5.0). Result before research: pass with one justified item (new Azure resource);
re-checked after Phase 1, after the spec change of 2026-12-11 (address validation dropped) and after the corrected spec (trusted cashiers,
slim till data, memory-only filters, no `MaintenanceRuns`, no stored duplicate keys): unchanged result.

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Card scramble: a failing test pins bijection over 0…99 999 and ten vectors before `CustomerCards` exists.</li><li>New vectors in `backend/tests/Fixtures/pos-math.json` (percent line discounts, returns, customer default + transaction discount) fail on both sides first.</li><li>`DuplicateKeys` vectors first (Hauptstraße 5 = Hauptstrasse 5 = Hauptstr. 5 = HAUPTSTR.5; ß/ss; house number as typed).</li><li>Integration test per endpoint and refusal code; races: parallel creates, anonymise vs finalize, delete vs finalize.</li><li>New `pos-math.json` vectors: 1 % of € 0.10 → € 0.00; removed discount stays removed (count change, customer replacement, re-link); `basketReducer` tests for `discountRemoved`.</li><li>Component + axe tests for every new screen and dialog; one E2E journey per user story (US1–US6), including the category flag, the day's "Rabatte", card replacement and the retention run with the Admin list.</li><li>No test for the removed SC-003.</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>No new project or dependency; the job is a second entry mode of `Kilian.Api`.</li><li>No `MaintenanceRuns` table (logs, Azure Monitor and the alert suffice) and no stored `NameKey`/`AddressKey` columns (compare in memory per PLZ).</li><li>Reuse: EAN module, sequence pattern of `CustomEans`, history, label printing (006), list/filter components, `DiscountDialog` pattern.</li><li>Address fields stay plain text; no directory, importer or new UI pattern for them.</li><li>No customer copy in sales (nothing to scrub), no batch card printing, no loyalty points.</li><li>One justified addition: the Container Apps Job (Complexity Tracking).</li></ul> | ✅ |
| **III. Observability** | <ul><li>Structured logs: `Customer {Action} {CustomerId}`, `SaleRecorded … CustomerLinked={bool}`, `Retention {Anonymised} {Deleted}` – ids and counts only.</li><li>Job executions visible in Azure Monitor; alert on a failed execution or none successful in 36 h (`alerts.bicep`).</li><li>Job outcomes in logs and Azure Monitor only.</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>Six permissions, deny by default; anonymise, card replacement, retention list and level management Admin-only.</li><li>Data minimisation at the till: only the slim `TillCustomer` (name, PLZ, Ort, card number, level) is sent; duplicate matches carry no email or phone; list filters and sort stay in memory, never in a URL.</li><li>GDPR access and portability requests are answered manually by an Admin from the details page (spec Assumptions); no export function.</li><li>Server-side validation of every field (lengths, formats, check digit, range).</li><li>Personal data minimised (only name required), purpose (discounts, sales history) and retention (3 years after last sale) documented in the spec; deletion and anonymisation incl. history; no personal data in URLs, logs, telemetry or label job logs.</li><li>Job uses the app's managed identity; no outbound calls with personal data (FR-036).</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>New resource: Container Apps Job (consumption). ~31 runs × ~1 min × 0.5 vCPU/1 GiB ≈ 950 vCPU-s, 1 900 GiB-s per month, inside the monthly free grant (180 000 vCPU-s, 360 000 GiB-s) → **€0/month**; cost driver: run duration (one sweep, seconds to a minute).</li><li>Database + a few MB for customers, inside 2 GB.</li><li>Bounded queries: list paged by 50, duplicates ≤ 5 per kind, till search ≤ 20; `LastSaleAt` avoids aggregate scans in the sweep; revenue is one indexed aggregate per details read.</li></ul> | ✅ |
| **UI Design Guidelines** | <ul><li>List, form, details, admin pages per 3, 3a, 3c, 3d, 3e, 3o, 5; vendor page and article list as references.</li><li>Sanctioned additions written into `design-guidelines.md` in the implementing PR: new section 3s "Kunde in der Kassa" (customer bar, search dialog, "Kundenrabatt" line text, €/% in the line dialog).</li><li>Glossary in `kilian.md` section 7: Kunde, Kundenkarte, Kartennummer, Rabattstufe, Kundenrabatt, Anonymisieren, Aufbewahrungsfrist.</li><li>No deviation from the company layer.</li></ul> | ✅ |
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
│   ├── DuplicateKeys.cs            # normalisation for the in-memory duplicate comparison (R10)
│   ├── CustomerQuery.cs            # filters/sort/paging (R8)
│   ├── CustomerResponse.cs
│   ├── CustomerHistory.cs          # field list, personal-field scrubber (R7)
│   ├── CustomerEraser.cs           # anonymise/delete under the customer lock (R6, R7)
│   └── CustomerRetention.cs        # due-date rule + sweep (FR-046a/b)
├── DiscountLevels/                 # new: entity, endpoints, input, history
├── Maintenance/                    # new: MaintenanceJob.cs (entry for --job maintenance)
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
├── Kilian.Api.UnitTests/Customers (incl. DuplicateKeys vectors), …/Pos (PosMath vectors)
├── Kilian.Api.IntegrationTests/Customers, …/DiscountLevels, …/Pos (customer sales), …/Maintenance
└── Fixtures/pos-math.json (+ vectors)

frontend/src/
├── sections/customers/             # new: CustomerListPage, CustomerTable, CustomerFilters, customerListStore (filters/sort in memory), CustomerFormPage, CustomerDetailsPage,
│                                   #      CustomerSales, DuplicateDialog, CardLabelDialog (wraps 006 dialog), types, de texts
├── sections/admin/                 # + DiscountLevel pages, RetentionPage, category checkbox
├── sections/pos/                   # changed: basketReducer (customer, line discount kind/source, eligibility, discountRemoved), posMath.ts,
│                                   #          useScan (customer prefix), CustomerBar, CustomerSearchDialog, line discount dialog €/%,
│                                   #          PaymentStep (sale input), TransactionDetailsPage
├── shell/sections.ts               # Kunden section, admin links
└── e2e/customers.*.spec.ts         # US1–US6

infra/
├── modules/maintenancejob.bicep    # new Container Apps Job (schedule trigger, managed identity, env from app)
├── modules/alerts.bicep            # + job failure alert
└── main.bicep                      # wires the job

.specify/memory/design-guidelines.md, .specify/memory/design-system/kilian.md   # 3s, glossary
```

**Structure Decision**: the existing web application layout (one backend project, one frontend, shared tests and infra). Each new domain
gets its own folder like `Articles/` and `Registers/`; the maintenance job lives in the same assembly so it shares `KilianDbContext`,
options and telemetry.

## Implementation phases (input for /speckit-tasks)

1. **Foundations**: migration; permissions; history kinds; `CustomerCards` (scramble) and `DuplicateKeys` with tests.
2. **US3 discount levels** (needed by US1/US2) and the category flag (US3 scenario 6: Admin-only setting, subcategories, no default for excluded lines; test and E2E).
3. **US1 customers**: CRUD, query, duplicates, list/form/details.
4. **US2 checkout**: `PosMath`/fixture (incl. 1 % of € 0.10 and removal vectors), sale input/records, `SaleRecorder` lock and snapshot, card
   payment input, Kassa UI (customer bar locked during card payment), receipt details, the day's "Rabatte" (US2 scenario 12).
5. **US4 sales & revenue** on the details page.
6. **US5 deactivate/anonymise/delete** + retention sweep (acts on the due date itself), job entry mode, Bicep job + alert, Admin list,
   card replacement (scenario 8).
7. **US6 card label** via 006.
8. **Polish**: guidelines/glossary amendments, contract files of earlier features, performance seed, e2e at three widths.

## Open questions for the maintainer

None.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|---|---|---|
| New Azure resource: Container Apps Job `kilian-maintenance` | Daily retention sweep (FR-046a) must run although the web app scales to zero | Hosted service in the app does not run while scaled to zero; `minReplicas = 1` costs ~€15–30/month; Functions/Logic Apps add a service category and a deployable |
| Addition, not an exception: Kassa section 3s (`design-system/kilian.md` section 8 stays unchanged; section 5 gains the row "Till customer bar") | The customer bar has no existing pattern | Reusing the basket header would hide the linked customer and the discount level |
