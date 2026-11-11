# Implementation Plan: Point of Sale and Checkout (Kassa)

**Branch**: `claude/elastic-swartz-091f8f` | **Date**: 2026-11-11 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/010-pos-checkout/spec.md`

## Summary

The shop sells articles at registers ("Kassen"). Admins set up registers (name, stock location, asset account 2xxx) and the
account master data accepts asset accounts next to proceeds accounts, typed by number range. Users and Admins open a register,
scan or search articles into a basket held only in the browser, apply line and transaction discounts, pay cash and finalize.
Finalizing records an immutable, gap-free numbered transaction with lines, totals per tax rate and a running turnover total,
changes the register's cash balance and books one finalized stock movement of the new type "Verkauf". Sales can be cancelled
once (Storno). Deposits and withdrawals change the balance. Each register's business day is closed by a cash count that must
match to the cent; an unclosed earlier day blocks the register; today's closing can be reopened.

How:

- **Storage**: extend `ProceedsAccounts` (nullable tax rate, range `CHECK`, R2); new tables `Registers`, `RegisterStates`,
  `RegisterDays`, `RegisterDayClosings`, `RegisterTransactions`, `RegisterSaleLines`, `RegisterSaleTaxTotals`; `MovementType.Sale`.
  One additive migration ([data-model.md](./data-model.md)).
- **API**: `/api/registers` (master data, vendor shape) and register operations: sales, cancellations, cash movements,
  day closing and reopening, overview, transaction and closing reads ([contracts/openapi.yaml](./contracts/openapi.yaml)).
- **Rules under races**: every register transaction locks the register's state row; finalize also locks articles and the
  location in the 005 order; client-generated ids make finalize idempotent (R3, R5, R6).
- **Arithmetic**: one pure money module per side with a shared JSON fixture of test vectors (R7).
- **UI**: new section "Kassa" (`/kassa`) with selection page, touch-sized sales screen with payment step, overview, closings
  list, day-closing screen; admin "Kassen" list and details; "Erlöskonten" becomes "Konten". New guideline section 3p and a
  `NumberPad` component (R10–R12). No new dependency.
- **Cost**: no new Azure resource, €0/month (see Constitution Check V).

Decisions and rejected alternatives are in [research.md](./research.md).

## Technical Context

- **Language/Version**: C# on .NET 10 (LTS); TypeScript 5.9 (strict), Node.js 24. Unchanged.
- **Primary Dependencies**: none new. Backend: ASP.NET Core 10 minimal APIs, EF Core 10 (SqlServer), OpenTelemetry.
  Frontend: React 19, React Router (`useBlocker` for the leave guard), the existing API client.
- **Storage**: Azure SQL Database (existing). Seven new tables, one changed (`ProceedsAccounts`), `MovementType` + `Sale`,
  `HistoryEntityType` + `Register`.
- **Testing**: xUnit unit tests (`PosMath`, day rules, document validation) and integration tests against real SQL Server
  (`KILIAN_TEST_SQL`) incl. parallel finalize, close-vs-sell, double cancel and repeated finalize races; Vitest + Testing
  Library + `vitest-axe`; Playwright + axe E2E against the container image at 360, 1024 (touch) and 1280 px; seeded
  performance run (R15a).
- **Target Platform**: unchanged (Linux container on Azure Container Apps; browsers from 360 px; touch screens on desktop and
  tablet; barcode scanners in keyboard-wedge mode).
- **Project Type**: Web application (one deployable: ASP.NET Core host serving SPA and API, with database).
- **Performance Goals**: SC-001 scan → line < 1 s (p95) at 5.000 articles (lookup PK seek, R9); finalize p95 < 500 ms;
  overview and closings < 1 s at one year of data (~55.000 transactions, R15a).
- **Constraints**:
  - Gap-free numbering per register, balance ≥ 0, no transaction on a closed day, at most one cancellation per sale – all
    enforced in the database transaction (FR-048, SC-004, SC-005).
  - Idempotent finalize (FR-029).
  - Constitution "Concurrency": `If-Match` on register master data changes; register transactions are creations (no ETag)
    guarded by the state lock, closing by `expectedLastNumber` (R5).
  - Austrian recording rules (FR-031–FR-034); fiscalization later, checked against fiskaltrust (R15).
  - WCAG 2.1 AA, German UI, English API and data names, 360 px, touch sizes of FR-045.
  - Azure SQL Basic (5 DTU, 2 GB): writes per sale are ~1 transaction + n lines + ≤ 5 tax totals + movement + n ledger rows.
- **Scale/Scope**: 1–3 registers, ~150 transactions per register and day, ~3 lines per sale, a few simultaneous users. new routes:
  6 Kassa, 4 admin (`/admin/kassen[/:id]`, `/admin/konten[/:id]`) and 1 redirect (`/admin/erloeskonten[/:id]`, see
  [ui-routes.md](./contracts/ui-routes.md)); 15 new API operations; about 10 changed operations of earlier features (accounts,
  categories, movements, location deactivation, deletion refusals; listed in the header of
  [openapi.yaml](./contracts/openapi.yaml)).

No open "NEEDS CLARIFICATION" items remain; all were resolved in [research.md](./research.md).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.* Checked against constitution 1.2.0 and
[design-guidelines.md](../../.specify/memory/design-guidelines.md) 1.13.0.

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Shared money fixture written first; backend and frontend math tests fail before `PosMath`/`posMath.ts` exist.</li><li>Integration test per endpoint and per refusal code, incl. races (two parallel sales → numbers n, n+1, balance exact; close while selling; double cancel; repeated finalize id).</li><li>Component + axe tests for every screen and dialog; one E2E journey per user story (US1–US7).</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>No new project, layer or dependency; handlers use `DbContext` as the other kinds.</li><li>Accounts extended in place (R2); one transaction table for all kinds (R4); reuse of lookup, search dialog, movement ledger (R8, R9).</li><li>No server basket, no receipt, no payment method other than cash; `PaymentMethod` is a one-value enum only because the spec requires storing it (FR-024).</li></ul> | ✅ |
| **III. Observability** | <ul><li>Structured logs: `RegisterTransaction {RegisterId} {Number} {Kind}`, `LineCount`, refusal `Code`; day close/reopen events. No article names or amounts of individual customers beyond what the record holds; no personal data.</li><li>Finalize duration and lock waits visible as request/SQL dependency traces in Azure Monitor.</li><li>Client errors on finalize reported with correlation id; the basket is never sent to telemetry.</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>Four permissions, deny by default (R1); Admin-only register management.</li><li>All input validated server-side: amounts, counts (range, one decimal), discount kinds, ids, ≤ 200 lines, body ≤ 64 KB for sales and ≤ 16 KB otherwise; totals recomputed on the server, client totals ignored.</li><li>No customer data. Person name and id stored as for movements (existing purpose: audit).</li><li>Records immutable through the API (no update/delete endpoints).</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>No new Azure resource; estimated added cost €0/month. Cost driver: database size, ~55.000 transactions and ~165.000 lines and ledger rows per register-year ≈ 40 MB, inside 2 GB.</li><li>Basket math on the client; one request per scan (lookup) and one per finalize; overview one grouped query.</li></ul> | ✅ |
| **UI Design Guidelines** (1.13.0) | <ul><li>Admin "Kassen" and "Konten" per sections 3, 3a, 3c; details with history; confirmations per 5; status bar per 4.</li><li>New touch layout, number pad, large amounts: new section 3p "Kassa", amended in the implementing PR (version 1.14.0) – a sanctioned addition, not a deviation (FR-046).</li></ul> | ✅ |
| **Platform constraints** | <ul><li>React + TS strict; .NET 10, nullable, warnings as errors.</li><li>OpenAPI generated and checked against [contracts/openapi.yaml](./contracts/openapi.yaml), merged with 001–009 by the contract test.</li><li>Migration additive except the `TaxRateId` nullability change, which old code tolerates (it never reads asset accounts because none exist before deployment).</li></ul> | ✅ |
| **Workflow gates** | <ul><li>Short-lived branch via PR; all suites incl. E2E against the locally built image green locally (CLAUDE.md).</li><li>CI and Bicep unchanged.</li></ul> | ✅ |

**Post-design re-check (after Phase 1)**: [data-model.md](./data-model.md), [contracts/](./contracts/) and
[quickstart.md](./quickstart.md) add nothing beyond the above. Every changing operation on register master data requires
`If-Match`; register transactions are creations keyed by client id; closing carries `expectedLastNumber`; every endpoint
names its permission; lists are bounded (50 per page); references use FKs with `NO ACTION`. **All gates pass.**

## Project Structure

### Documentation (this feature)

```text
specs/010-pos-checkout/
├── spec.md
├── plan.md              # this file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/
│   ├── openapi.yaml     # register endpoints; changed account, movement and article schemas
│   ├── pos-math.json    # shared money test vectors (R7)
│   └── ui-routes.md     # routes, screens, German texts
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

New and changed paths only.

```text
.specify/memory/design-guidelines.md   # 1.14.0: section 3p "Kassa" (touch sizes, number pad, amounts)
backend/src/Kilian.Api/
├── Program.cs                         # + MapRegisters(), MapPos()
├── Auth/Permissions.cs                # + 4 permissions (R1)
├── Data/
│   ├── KilianDbContext.cs             # + 7 tables, indexes, CHECKs; ProceedsAccounts range CHECK, TaxRateId nullable
│   ├── RowLocks.cs                    # lock order documented: register → state → articles → locations
│   └── Migrations/                    # + AddPointOfSale (generated)
├── History/HistoryEntry.cs            # + Register = 9
├── ProceedsAccounts/                  # range 2000–2999 / 4000–4999, kind, tax rate only for proceeds, ?kind=, inUse by registers
├── Categories/                        # accept only proceeds accounts (invalid kind → accountKind)
├── StockLocations/                    # deactivate → 409 usedByRegisters
├── Articles/                          # delete guard covers sale lines
├── Stock/
│   ├── StockMovement.cs               # MovementType.Sale = 4
│   ├── MovementQuery.cs, MovementResponse.cs   # type=sale; registerTransaction link
│   └── StockMovementEndpoints.cs      # revert of Sale → 409 notRevertable
├── Registers/                         # master data: entity, input, response, history, endpoints (vendor shape)
└── Pos/
    ├── PosMath.cs                     # R7 (pure)
    ├── SaleDocument.cs                # request body, validation
    ├── RegisterState.cs, RegisterDay.cs, RegisterDayClosing.cs, RegisterTransaction.cs, RegisterSaleLine.cs, RegisterSaleTaxTotal.cs
    ├── DayRules.cs                    # R5 (pure, given state + today)
    ├── RegisterLedger.cs              # locked transaction helper: lock state, day rules, number, balance, turnover
    ├── SaleRecorder.cs                # R6 finalize; cancellation; stock movement (R8)
    ├── CashMovementEndpoints.cs, DayClosingEndpoints.cs, OverviewEndpoints.cs, SaleEndpoints.cs
    └── PosLog.cs
backend/tests/
├── Kilian.Api.UnitTests/Pos/          # PosMath (fixture), DayRules, SaleDocument
└── Kilian.Api.IntegrationTests/
    ├── Registers/                     # auth matrix, CRUD, unique name, account kind, location refusal, delete guard
    ├── Pos/                           # sale, cancel, cash, day rules, closing, reopen, overview, races, idempotency
    └── ProceedsAccounts/, Stock/      # range/kind, sale movements in list, notRevertable
frontend/src/
├── api/schema.d.ts                    # regenerated
├── i18n/de.ts                         # + pos.*, registers.*, accounts renamed
├── routes.tsx                         # + /kassa routes, /admin/kassen, /admin/konten (+ redirect)
├── shell/sections.ts                  # + section "Kassa"; Admin "Konten", "Kassen"
├── components/NumberPad.tsx (+ .module.css)
└── sections/
    ├── start/StartPage.tsx            # + tile "Kassa"
    ├── admin/AdminPage.tsx            # + tile "Kassen"; "Erlöskonten" → "Konten"
    ├── admin/proceedsAccounts/        # type column and filter, tax rate only for 4xxx
    ├── admin/registers/               # list, form dialog, details
    ├── articles/ArticleSearchDialog.tsx   # initial.q, pickActiveOnly
    ├── stock/                         # type "Verkauf" label, filter, link to transaction, no revert
    └── pos/
        ├── RegisterSelectionPage.tsx
        ├── SalePage.tsx (+ .module.css)      # basket, scan field, payment step, leave guard
        ├── basketReducer.ts, posMath.ts       # R7 (fixture-tested)
        ├── BasketLines.tsx, PaymentStep.tsx, DiscountDialog.tsx, CashMovementDialog.tsx
        ├── RegisterOverviewPage.tsx, TransactionDetailsPage.tsx, DayClosingsPage.tsx
        ├── DayClosingPage.tsx, DenominationCount.tsx
        ├── useScan.ts, lastRegister.ts
        └── types.ts
frontend/tests/
├── unit/pos/                          # posMath (fixture), reducer, screens, dialogs, axe
├── unit/admin/{registers,proceedsAccounts}/
└── e2e/pos-us{1..7}-*.spec.ts
```

**Structure Decision**: Same two source roots, one image. Register master data is a feature folder like the other kinds;
everything about transactions and days is one feature folder (`Pos/`) in the API and one section folder (`sections/pos/`) in
the frontend, routed under the new "Kassa" section. No infrastructure change.

## Complexity Tracking

| Choice | Why needed | Simpler alternative rejected because |
|---|---|---|
| `RegisterStates` row separate from `Registers` (R3) | Gap-free numbers, balance ≥ 0 and turnover under concurrent sales, without breaking Admin ETags | Keeping state on `Registers` makes every sale invalidate the Admin's ETag; SQL sequences leave gaps |
| Shared money fixture for backend and frontend (R7) | Screen and record must match to the cent | Server-only math needs a request per basket change (latency on touch, constitution V) |
| Client-generated transaction id (R6) | Exactly-once finalize after dropped connections (FR-029) | A separate idempotency-key table adds a table and cleanup |
| English code name `ProceedsAccount` also for asset accounts (R2) | Avoid a ~60-file rename including the import tool in a feature PR | Full rename deferred to a pure refactoring PR |
