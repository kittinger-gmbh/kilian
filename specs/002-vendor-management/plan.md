# Implementation Plan: Vendor Management (Lieferanten)

**Branch**: `feat/vendor-management` | **Date**: 2026-10-28 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/002-vendor-management/spec.md`

## Summary

Admins manage vendors ("Lieferanten") on a new page in the Admin section: add, edit, deactivate,
reactivate and delete, with a "Deaktivierte anzeigen" toggle. Every successful action is recorded in an
append-only history; the edit dialog shows who created and last changed the vendor, with the full
history in a collapsed section, one row per action. Users can read vendors through the API (no screen
yet); they see when a vendor was created and last changed, but not by whom.

- **Storage**: kilian's first database. **Azure SQL Database** (prod: Basic 5 DTU ≈ €4.50/month; dev:
  serverless free offer, €0), reached from the existing container with its **managed identity**, so
  there are still no secrets. SQL Server in a container locally, in CI and for self-hosting.
- **Data access**: **EF Core 10** in the existing `Kilian.Api` project; migrations committed and applied
  at startup.
- **Rules where races cannot slip through**: case-insensitive **unique index** on the name; `rowversion`
  as **ETag** for the constitution's `If-Match` / 412 / 428 rule; history written in the **same
  transaction** as each change.
- **API**: `/api/vendors` (list, read, create, update, activate/deactivate, delete, history). Reads need
  the new permission `vendors.view` (User and Admin); changes and the history need `vendors.manage`
  (Admin). The active state is the boolean `isActive` everywhere except the UI. Errors are **codes** that
  the frontend maps to German.
- **UI**: `/admin/lieferanten` with a responsive table, native `<dialog>` forms and confirmations, and a
  live region for confirmations; a native `<details>` "Verlauf" in the edit dialog. No new frontend
  dependency.

Decisions and rejected alternatives are in [research.md](./research.md).

## Technical Context

- **Language/Version**: C# on .NET 10 (LTS); TypeScript 5.9 (strict), Node.js 24 for the frontend build.
  Unchanged from feature 001.
- **Primary Dependencies**:
  - Backend (new): `Microsoft.EntityFrameworkCore.SqlServer` 10.x; `Microsoft.EntityFrameworkCore.Design`
    10.x (build-time only, for migrations); `dotnet-ef` 10.x as a local tool. Managed-identity
    authentication comes with `Microsoft.Data.SqlClient` (pulled in by the provider).
  - Backend (existing): ASP.NET Core 10 minimal APIs, JWT bearer, `Microsoft.AspNetCore.OpenApi`,
    OpenTelemetry.
  - Frontend: no new dependencies (React 19, React Router, existing API wrapper).
- **Storage**: Azure SQL Database; tables `Vendors` and `VendorHistoryEntries` (research R1–R3, R5, R7;
  [data-model.md](./data-model.md)).
- **Testing**:
  - Backend: xUnit unit tests; integration tests with `WebApplicationFactory`, real JWTs and a **real SQL
    Server** (container, connection string from `KILIAN_TEST_SQL`; research R12).
  - Frontend: Vitest, Testing Library, `vitest-axe`.
  - E2E: Playwright + axe against the container image, with a SQL Server container beside it.
- **Target Platform**: unchanged (Linux container on Azure Container Apps; browsers from 360 px wide).
- **Project Type**: Web application (one deployable: ASP.NET Core host serving SPA and API), now with a
  database.
- **Performance Goals**: list and toggle under 1 s with 500 vendors (SC-005): one `GET` of all vendors,
  toggle filters client-side. Adding a vendor end to end under 30 s (SC-001) is dominated by typing.
- **Constraints**:
  - Concurrency: `If-Match` on every change and delete; 412/428 (constitution 1.1.0).
  - Uniqueness of names under simultaneous saves (FR-006).
  - History append-only and in the same transaction (FR-012d).
  - WCAG 2.1 AA, German UI, English API and data names (FR-021, FR-022).
  - No secrets; no Azure-only APIs in application code (SQL Server is portable).
  - Cost: ≈ €4.50/month more (prod only).
- **Scale/Scope**: well under 500 vendors, fewer than 50 users, a handful of Admins. 1 new page with 2
  dialogs, 7 API operations, 2 tables.

No open "NEEDS CLARIFICATION" items remain; all were resolved in [research.md](./research.md).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Each user story maps to failing tests first: unit (validation, history diff, ETag parsing), integration per endpoint against real SQL Server, component tests, one E2E journey per story.</li><li>Integration tests fail rather than skip without a database (R12).</li><li>Race conditions (duplicate insert, stale ETag) have explicit tests.</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>No new project or layer: `DbContext` used directly from endpoint handlers in `Kilian.Api`.</li><li>No repository, no generic audit framework, no data-fetching or form library.</li><li>Article checks are not built until articles exist (R8).</li><li>New datastore and packages justified in Complexity Tracking.</li></ul> | ✅ |
| **III. Observability** | <ul><li>Structured log per vendor action (vendor id + event; user `oid` from the request scope).</li><li>SQL dependency traces via the Azure Monitor distro.</li><li>Database deliberately not in the readiness probe (would keep dev from pausing); failures covered by the existing 5xx and restart alerts (R11).</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>New permissions: `vendors.view` (User and Admin) for reads only, `vendors.manage` (Admin) for every change and the history; deny by default.</li><li>All input validated server-side; size-limited JSON bodies.</li><li>Entra-only DB auth via managed identity, TLS 1.2+, no secrets (R3).</li><li>Personal data: only the Admin's `oid` + display name in history; purpose and retention documented (R7); the API exposes the name only, and only to Admins (on vendor reads, Users get the times but no names).</li><li>Accepted trade-offs: public SQL endpoint with "Allow Azure services" and the app identity as DB admin (R3).</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>Smallest fitting tiers: Basic 5 DTU in prod (≈ €4.50), free serverless offer in dev (€0, pauses instead of billing).</li><li>Cost driver: flat DTU price; estimate in R1. Budgets stay at €10 per environment.</li><li>Provisioned in Bicep with SKU and free-limit settings explicit.</li><li>One list request, no N+1; the full history is loaded only when "Verlauf" is opened, bounded per vendor by an index.</li></ul> | ✅ |
| **UI Design Guidelines** (constitution 1.2.0) | <ul><li>Vendor page is the reference implementation of [.specify/memory/design-guidelines.md](../../.specify/memory/design-guidelines.md): palette tokens, list layout, status bar, dialogs, icons, German texts, accessibility.</li><li>No deviations.</li></ul> | ✅ |
| **Platform constraints** | <ul><li>React + TS strict; .NET 10 with nullable and warnings-as-errors (migrations marked generated).</li><li>OpenAPI generated and checked against [contracts/openapi.yaml](./contracts/openapi.yaml); TS types regenerated.</li><li>**Concurrency**: rowversion ETags, `If-Match` required, 412/428, German conflict message with current values (R4).</li><li>Packages pinned via central package management and lock files; Dependabot already covers NuGet.</li><li>New datastore (Azure SQL) justified per Principle II below.</li></ul> | ✅ |
| **Workflow gates** | <ul><li>Work on `feat/vendor-management`, via PR.</li><li>CI gains a SQL Server service container for backend tests and one beside the E2E container; all gates unchanged.</li><li>Bicep what-if covers the new SQL resources.</li><li>Migrations backward compatible with the previous release, so rollback by previous image still works (R2).</li></ul> | ✅ |

**Post-design re-check (after Phase 1)**: [data-model.md](./data-model.md),
[contracts/](./contracts/) and [quickstart.md](./quickstart.md) add nothing beyond the components above.
The contract makes `If-Match` required on all three changing operations and documents 412/428; the
history has no write or delete endpoint and is readable by Admins only; the only personal data exposed
by the API is `by` (display name), in history entries and on `getVendor`, and only to Admins. **All gates pass.**

## Project Structure

### Documentation (this feature)

```text
specs/002-vendor-management/
├── spec.md
├── plan.md              # this file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/
│   ├── openapi.yaml     # vendor endpoints (merged with 001's contract by the contract test)
│   └── ui-routes.md     # route, layout, dialogs, German texts
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

New and changed paths only; everything else is as in [001's plan](../001-app-foundation/plan.md#project-structure).

```text
.config/dotnet-tools.json            # NEW: dotnet-ef pinned as local tool
.editorconfig                        # generated_code = true for Data/Migrations
CLAUDE.md                            # backend test command now starts a SQL Server container
.github/workflows/ci.yml             # SQL Server service container (backend tests) and beside the E2E container
backend/
├── Directory.Packages.props         # + EF Core SqlServer, Design
├── src/Kilian.Api/
│   ├── Program.cs                   # + AddKilianData(), migrate on startup, MapVendors()
│   ├── Auth/Permissions.cs          # + VendorsView (in UserGrants), VendorsManage (Admin only)
│   ├── Data/
│   │   ├── KilianDbContext.cs       # Vendors, VendorHistoryEntries; collation, rowversion, indexes
│   │   ├── DataExtensions.cs        # AddKilianData (connection string, retry), MigrateAsync at startup
│   │   └── Migrations/              # generated, committed
│   ├── Hosting/ETags.cs             # format rowversion as ETag, parse/require If-Match
│   └── Vendors/
│       ├── Vendor.cs                # entity (IsActive bool)
│       ├── VendorInput.cs           # request body, trimming, validation → error codes
│       ├── VendorHistoryEntry.cs    # entity, event enum (tinyint), typed change list
│       ├── VendorHistory.cs         # builds entries (diff old/new) for each action
│       └── VendorEndpoints.cs       # /api/vendors routes incl. /{id}/active and /{id}/history
└── tests/
    ├── Kilian.Api.UnitTests/Vendors/               # validation, history diff
    ├── Kilian.Api.UnitTests/Hosting/ETagsTests.cs
    └── Kilian.Api.IntegrationTests/
        ├── Support/KilianFactory.cs                # + per-class test database from KILIAN_TEST_SQL
        ├── Contract/OpenApiContractTests.cs        # merges specs/*/contracts/openapi.yaml
        └── Vendors/                                # authorization, CRUD, validation, concurrency, history, persistence
frontend/
├── src/
│   ├── api/client.ts                # + send() with If-Match/ETag, typed 400/409/412/404 errors
│   ├── api/schema.d.ts              # regenerated
│   ├── i18n/de.ts                   # + vendor texts (contracts/ui-routes.md)
│   ├── routes.tsx                   # + /admin/lieferanten, /admin/lieferanten/:id (details)
│   ├── shell/sections.ts            # + per-section sidebar links (Admin → Lieferanten)
│   ├── shell/AppShell.tsx           # passes the section's sidebar links to Sidebar
│   └── sections/admin/vendors/
│       ├── VendorsPage.tsx          # list, toggle, empty states, live region
│       ├── VendorList.tsx (+ .module.css)   # table / stacked cards on phones
│       ├── VendorFormDialog.tsx     # add + edit (edit shows fields only, no created/last changed lines, no history)
│       ├── VendorDetailsPage.tsx (+ .module.css)  # NEW: details page (/admin/lieferanten/:id): header with row actions, data, created/last changed, expanded history
│       ├── VendorHistory.tsx        # shared HistoryList (one <li> per entry, one line per field) and VendorHistorySection (h2 + list) for the details page
│       ├── formatStamp.ts           # NEW: dd.MM.yyyy / HH:mm formatting
│       ├── DeleteVendorDialog.tsx   # confirmation
│       ├── useVendors.ts            # load list, actions, refresh; useVendorApi (single vendor, actions, history; no list) for the details page
│       └── calculationFactor.ts     # parse "2,5"/"2.5", format "2,50"
└── tests/
    ├── unit/vendors/                # component + parsing tests, axe (incl. VendorDetailsPage.test.tsx)
    └── e2e/vendors-us{1..5}-*.spec.ts  # one journey per user story of this feature
infra/
├── main.bicep                       # + sql module; passes connection string to the app
├── modules/sql.bicep                # NEW: logical server (Entra-only, MI admin, TLS 1.2, Azure-services rule) + database
├── modules/containerapp.bicep       # + ConnectionStrings__Kilian env var
└── env/{dev,prod}.bicepparam        # + SQL SKU / free-offer settings, explicit
```

**Structure Decision**: Same two source roots building into one image (001). Vendor code is a feature
folder `Vendors/` in the existing API project, with a shared `Data/` folder for the `DbContext` and
migrations; the frontend adds a feature folder under the Admin section. Infrastructure adds one Bicep
module per environment.

## Complexity Tracking

No constitution violations. New datastore and dependencies (Principle II, constitution "Introducing a
new … datastore … requires justification"):

| Addition | Why needed | Simpler alternative rejected because |
|---|---|---|
| Azure SQL Database (new datastore / Azure service category) | Permanent vendor data (FR-003) with uniqueness under races, transactions for history, rowversion for ETags (R1) | SQLite on Azure Files is unsafe with 2 replicas; Cosmos DB lacks cross-container transactions and self-hosting; PostgreSQL costs ≈ 3× |
| `Microsoft.EntityFrameworkCore.SqlServer` | First-party data access, migrations, concurrency tokens (R2) | Dapper + hand-written SQL and migration scripts means re-implementing all of that |
| `Microsoft.EntityFrameworkCore.Design` + `dotnet-ef` local tool (build-time only) | Generating migrations | Hand-written migrations drift from the model |
| SQL Server container in CI and local tests | Integration tests against the real engine (R12) | InMemory/SQLite providers have no collation, rowversion or identical SQL |
