# Implementation Plan: Tax Rates, Proceeds Accounts and Categories (Steuersätze, Erlöskonten, Kategorien)

**Branch**: `feat/tax-accounts-categories` | **Date**: 2026-10-28 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/003-tax-accounts-categories/spec.md`

## Summary

Admins maintain three kinds of master data that build on each other, on three new pages in the Admin
section that follow vendor management ([002](../002-vendor-management/plan.md)) in layout and behaviour:

- **Steuersätze** (`TaxRate`): only a percentage (0–100, two decimals) and a status. Add, deactivate,
  reactivate, delete; no edit.
- **Erlöskonten** (`ProceedsAccount`): account number 4000–4999 (fixed), name (editable), tax rate (fixed),
  status.
- **Kategorien** (`Category`): name and proceeds account (both editable), parent fixed at creation, at
  most two levels, shown as a collapsible tree. Deactivating a parent deactivates its subcategories;
  reactivating a subcategory reactivates its parent. A derived `displayName` ("Weihnachten | Kerzen").
- Every item has a details page with links to related items and a "Zurück" button that returns to where
  the Admin came from.

How:

- **Storage**: three new tables in the existing Azure SQL database, plus one history table shared by
  vendors and the three new kinds, replacing `VendorHistoryEntries`. References are **foreign keys without
  cascade**, so "never delete what is still used" holds under races; uniqueness by **unique indexes**
  (percentage, account number, account name, category name per parent); value ranges also as **CHECK
  constraints**. One EF Core migration; it drops `VendorHistoryEntries`, which is fine because the
  database holds no data yet (maintainer decision).
- **Status rules under races**: every action that depends on another item's status reads that item with
  an **update lock** in the same transaction (lock order: tax rate → account → parent category →
  subcategory). Every write to a category also bumps the **rowversion of its whole family** (parent and
  subcategories), so a confirmation that names subcategories or a parent is always based on the current
  family state, or the action is refused with 412 (SC-003).
- **API**: `/api/tax-rates`, `/api/proceeds-accounts`, `/api/categories` with the vendor shape (list,
  read, create, update where allowed, `…/active`, delete, history). Fixed attributes are not part of the
  update body; sending them is refused. Permissions `taxRates.*`, `proceedsAccounts.*`, `categories.*`
  (`view` for User and Admin, `manage` for Admin).
- **UI**: `/admin/steuersaetze`, `/admin/erloeskonten`, `/admin/kategorien` and their details pages. This
  is the second table page, so the vendor page's generic parts move to `frontend/src/components/` as the
  design guidelines require. No new dependency.
- **Cost**: no new Azure resources, €0.

Decisions and rejected alternatives are in [research.md](./research.md).

## Technical Context

- **Language/Version**: C# on .NET 10 (LTS); TypeScript 5.9 (strict), Node.js 24. Unchanged.
- **Primary Dependencies**: none new. Backend: ASP.NET Core 10 minimal APIs, EF Core 10 (SqlServer),
  OpenTelemetry. Frontend: React 19, React Router, the existing API wrapper.
- **Storage**: Azure SQL Database (existing, from 002). New tables `TaxRates`, `ProceedsAccounts`,
  `Categories`, `HistoryEntries` (replaces `VendorHistoryEntries`) ([data-model.md](./data-model.md),
  research R2–R7).
- **Testing**: as in 002. Backend xUnit unit tests and integration tests against a real SQL Server
  (`KILIAN_TEST_SQL`), including parallel-request race tests; frontend Vitest + Testing Library +
  `vitest-axe`; Playwright + axe E2E against the container image with SQL Server beside it.
- **Target Platform**: unchanged (Linux container on Azure Container Apps; browsers from 360 px wide).
- **Project Type**: Web application (one deployable: ASP.NET Core host serving SPA and API, with database).
- **Performance Goals**: SC-007: 50 rates, 200 accounts, 500 categories; each list is one `GET` with usage
  counts computed in the same query; search, switch and collapse/expand are client-side. Details pages are
  one `GET` (related items included) plus the history.
- **Constraints**:
  - Constitution "Concurrency": `If-Match` on every change, status change and delete; 412/428.
  - Reference and status rules checked in the database transaction (FR-034), uniqueness under races
    (FR-004, FR-009, FR-010, FR-017).
  - Exactly one history entry per affected item, same transaction, cascades marked (FR-036).
  - WCAG 2.1 AA, German UI, English API and data names, 360 px (FR-041, FR-042), design guidelines.
  - The migration is not backward-compatible (vendor history table replaced): rollback restores database
    and image together. Accepted by the maintainer because the database is empty (R2, R7).
- **Scale/Scope**: small (spec assumption). 3 list pages, 3 details pages, 3 form dialogs, 1 shared
  confirmation dialog; 20 API operations; 4 tables.

No open "NEEDS CLARIFICATION" items remain; all were resolved in [research.md](./research.md).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.* Checked against constitution
1.2.0 and [design-guidelines.md](../../.specify/memory/design-guidelines.md).

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Every story starts with failing tests: unit (percentage/number/name validation, history builders, display name, cascade planning), integration per endpoint against real SQL Server, component + axe tests per page, one E2E journey per user story.</li><li>Explicit race tests: create account vs. delete/deactivate tax rate, add subcategory vs. deactivate/delete parent, parallel duplicate inserts, stale family ETag (R5, R6).</li><li>Rules that only apply once articles exist get no code and no tests now (R12).</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>No new project, layer or dependency; `DbContext` used directly from endpoint handlers, as for vendors.</li><li>Three feature folders with plain code; shared helpers only where the third copy would appear (ETag precondition, lenient JSON body, SQL error mapping, history writing) (R10).</li><li>One history table for vendors and the three new kinds, so there is one history implementation instead of four (R7).</li><li>Display name and leaf status are derived, not stored (R4).</li><li>Frontend shared components extracted now, as the guidelines prescribe for the second table page (R11).</li></ul> | ✅ |
| **III. Observability** | <ul><li>Structured log per action: kind, id, event, number of cascaded items; no names (personal or business text) in logs.</li><li>SQL traces via the existing Azure Monitor distro; lock waits and deadlock retries visible as dependency calls.</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>Six new permissions, deny by default: `*.view` (User and Admin) for list/read only, `*.manage` (Admin) for every change and history (R1).</li><li>All input validated server-side, 16 KB body limit, control characters refused, fixed attributes refused rather than ignored (R9).</li><li>Personal data unchanged in kind: Admin `oid` + display name in history, display name to Admins only.</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>No new Azure resource; estimated added cost €0/month (4 small tables in the existing database, one dropped).</li><li>One request per list, counts by grouped subqueries, no N+1; history loaded only on details pages, bounded by an index.</li></ul> | ✅ |
| **UI Design Guidelines** (1.2.0) | <ul><li>List pages, details pages, status bar, dialogs, icons and texts per sections 3–8.</li><li>Section 9 "second table page": generic parts move to `frontend/src/components/` (R11).</li><li>Additions to the guidelines, amended in this PR: tree list (indentation, row collapse control, collapse/expand-all icons), "Zurück" returning to the previous page (also adopted by the vendor details page), and links to related items on details pages (R11, [contracts/ui-routes.md](./contracts/ui-routes.md)). These extend, not relax, the guidelines.</li></ul> | ✅ |
| **Platform constraints** | <ul><li>React + TS strict; .NET 10, nullable, warnings as errors.</li><li>OpenAPI generated and checked against [contracts/openapi.yaml](./contracts/openapi.yaml) (merged with 001 and 002 by the contract test); TS types regenerated.</li><li>Concurrency per constitution: rowversion ETags, `If-Match` required, 412/428, German conflict message with current state.</li><li>No new datastore, language or Azure service category.</li></ul> | ✅ |
| **Workflow gates** | <ul><li>Work on `feat/tax-accounts-categories` (merged with `main`, which contains 002), via PR.</li><li>CI unchanged: SQL Server containers from 002 already cover integration and E2E tests; Bicep unchanged.</li><li>Migration drops `VendorHistoryEntries` (R2, R7): the previous image no longer runs against the new schema; acceptable while the database is empty, per maintainer decision.</li></ul> | ✅ |

**Post-design re-check (after Phase 1)**: [data-model.md](./data-model.md), [contracts/](./contracts/)
and [quickstart.md](./quickstart.md) add no component beyond the above. The contract has no update
operation for tax rates and no writable fixed attribute; `If-Match` is required on every changing
operation; history is Admin-only and has no write endpoint; the only personal data in responses is `by`
(Admins only). Race guarantees rest on FKs, unique indexes and locked reads inside one transaction, all
covered by integration tests. **All gates pass.**

## Project Structure

### Documentation (this feature)

```text
specs/003-tax-accounts-categories/
├── spec.md
├── plan.md              # this file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/
│   ├── openapi.yaml     # tax rate, proceeds account and category endpoints (merged with 001 + 002)
│   └── ui-routes.md     # routes, lists, tree, dialogs, details pages, German texts
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

New and changed paths only; everything else is as in [002's plan](../002-vendor-management/plan.md#project-structure).

```text
.specify/memory/design-guidelines.md   # + tree list, back button, related-item links; shared component paths
backend/src/Kilian.Api/
├── Program.cs                         # + MapTaxRates(), MapProceedsAccounts(), MapCategories()
├── Auth/Permissions.cs                # + TaxRates/ProceedsAccounts/Categories View (UserGrants) and Manage
├── Data/
│   ├── KilianDbContext.cs             # + 4 entity sets, FKs (NoAction), unique indexes, CHECK constraints
│   ├── SqlErrors.cs                   # NEW: unique (2601/2627) and FK (547) violation detection, moved from VendorEndpoints
│   ├── RowLocks.cs                    # NEW: read a row WITH (UPDLOCK, ROWLOCK) inside the current transaction
│   └── Migrations/                    # + AddTaxRatesAccountsCategories (generated; drops VendorHistoryEntries)
├── Hosting/
│   ├── Preconditions.cs               # NEW: existence/If-Match/rowversion check → 404/428/412, moved from VendorEndpoints
│   ├── JsonBody.cs                    # NEW: lenient JSON object reading (415/invalidBody), moved from VendorEndpoints
│   └── OpenApiExtensions.cs           # schema names: shared HistoryEntry/HistoryEvent/HistoryChange instead of VendorHistory*
├── History/
│   ├── HistoryEntry.cs                # NEW: entity for all kinds (EntityType, EntityId, Event, CausedBy…); replaces VendorHistoryEntry
│   ├── HistoryChange.cs               # NEW: {field, old, new} + Diff helper (generalised VendorChange/Diff)
│   └── HistoryEndpoints.cs            # NEW: shared GET …/{id}/history handler and created/lastChanged stamps
├── TaxRates/                          # TaxRate.cs, TaxRateInput.cs, TaxRateResponse.cs, TaxRateHistory.cs, TaxRateEndpoints.cs
├── ProceedsAccounts/                  # ProceedsAccount.cs, …Input.cs, …UpdateInput.cs, …Response.cs, …History.cs, …Endpoints.cs
├── Categories/                        # Category.cs, …Input.cs, …UpdateInput.cs, …Response.cs, …History.cs,
│                                      #   CategoryFamily.cs (cascade planning, family rowversion bump), …Endpoints.cs
└── Vendors/                           # VendorEndpoints uses the moved helpers; VendorHistory writes HistoryEntry;
                                       #   VendorHistoryEntry.cs removed; API behaviour unchanged
backend/tests/
├── Kilian.Api.UnitTests/{TaxRates,ProceedsAccounts,Categories,History}/
└── Kilian.Api.IntegrationTests/{TaxRates,ProceedsAccounts,Categories}/   # auth matrix, CRUD, validation, references, status rules, races, history
frontend/src/
├── components/                        # NEW (moved from sections/admin/vendors): RowActionButton, StatusBar, Icons (+ collapse/expand icons),
│                                      #   ConfirmDialog (generalised DeleteVendorDialog), HistoryList, BackLink, ListToolbar,
│                                      #   list/table CSS modules, formatStamp.ts, decimal.ts (generalised calculationFactor parsing)
├── api/schema.d.ts                    # regenerated
├── i18n/de.ts                         # + taxRates.*, proceedsAccounts.*, categories.*, common back/link texts
├── routes.tsx                         # + 6 routes
├── shell/sections.ts                  # + 3 Admin sidebar links (order: Lieferanten, Steuersätze, Erlöskonten, Kategorien)
└── sections/admin/
    ├── vendors/                       # imports from components/; details back button via BackLink
    ├── taxRates/                      # TaxRatesPage, TaxRateList, TaxRateFormDialog, TaxRateDetailsPage, useTaxRates, formatPercentage.ts
    ├── proceedsAccounts/              # ProceedsAccountsPage, …List, …FormDialog, …DetailsPage, useProceedsAccounts, accountNumber.ts
    └── categories/                    # CategoriesPage, CategoryTree (+ .module.css), CategoryFormDialog, CategoryStatusDialog,
                                       #   CategoryDetailsPage, useCategories, buildTree.ts, cascade.ts (confirmation texts)
frontend/tests/
├── unit/{components,taxRates,proceedsAccounts,categories}/   # component, parsing, tree, cascade text, axe
└── e2e/master-data-us{1..5}-*.spec.ts                        # one journey per user story, 360 and 1280 px
```

**Structure Decision**: Same two source roots, one image. Each kind is a feature folder in the API project
and under the Admin section in the frontend, mirroring `Vendors/`. Helpers that would otherwise exist four
times move to `Data/`, `Hosting/`, `History/` (backend) and `components/` (frontend). No infrastructure
change.

## Complexity Tracking

No constitution violations and no new dependencies, projects or Azure resources. Design choices that add
moving parts, for the record:

| Choice | Why needed | Simpler alternative rejected because |
|---|---|---|
| Locked reads (`UPDLOCK`) of referenced rows inside the write transaction (R5) | FR-034 / edge case: a new account must never get a just-deactivated tax rate, a subcategory never a just-deactivated parent | Plain read then insert lets a concurrent deactivation slip between them; `SERIALIZABLE` for the whole transaction locks ranges and deadlocks more |
| Family rowversion bump for categories (R6) | SC-003: the confirmation must name exactly the categories that change; a subcategory added or reactivated after the confirmation was shown must cause 412 | Sending the confirmed list of ids in the request duplicates server logic in the client and adds a second, non-standard precondition |
| One history table `HistoryEntries` for all kinds, replacing `VendorHistoryEntries` (R7) | One entity, writer, reader and index for vendors and the three new kinds | A table per kind repeats the entity, mapping and reader four times; keeping vendors separate leaves two history implementations. Dropping the vendor table breaks rollback by image alone, accepted while the database is empty |
| Moving vendor helpers and UI parts to shared folders (R10, R11) | Required by design guidelines section 9 for the second table page; avoids four copies | Copying keeps vendors untouched but quadruples maintenance |
