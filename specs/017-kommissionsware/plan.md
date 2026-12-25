# Implementation Plan: Commission goods (Kommissionsware)

**Branch**: `017-kommissionsware` | **Date**: 2026-12-25 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/017-kommissionsware/spec.md`

## Summary

Commission goods are articles in subcategories of the built-in category "Kommissionsware". They have no stock, are not counted, may have no price, and are sold through a new dialog at the till. Subcategories can use a new account type without a tax rate, the Verrechnungskonto (3xxx), whose amounts are kept apart from turnover.

How:

- **Category**: one seeded row with a fixed id. Whether an article is commission goods follows from its category and is never stored (R1, R2).
- **Prices and tax**: nullable columns; the service enforces the rules that depend on the category (R3, R5).
- **Stock**: sales keep their movement lines but write no ledger rows for these articles (R7).
- **Till**: one new endpoint, two new dialogs, and basket lines per article **and** price. Two checks that allow an article only once per sale are adapted (R8–R10).
- **Money**: day figures, receipts and signatures get a separate clearing amount (R6, R12, R13).

Decisions and rejected alternatives: [research.md](./research.md).

## Technical Context

- **Language/Version**: C# on .NET 10, TypeScript 5.9 (strict), Node.js 24. Unchanged.
- **Primary Dependencies**: none new.
- **Storage**: Azure SQL (existing). Four changed tables, no new one, one migration ([data-model.md](./data-model.md)).
- **Testing**: xUnit unit and integration tests on SQL Server, Vitest + Testing Library + axe, Playwright + axe.
- **Target Platform**: unchanged web app on Azure Container Apps.
- **Project Type**: web application (`backend/`, `frontend/`).
- **Performance Goals**: the selection dialog shows its tiles in under 1 s (p95); finalizing a sale stays under 500 ms (p95).
- **Constraints**: nothing changes for articles outside "Kommissionsware" (SC-006); amounts agree to the cent across sale, receipt and Tagesabschluss (SC-005); lock order of sales unchanged; WCAG 2.2 AA; touch sizes of 010 FR-045.
- **Scale/Scope**: about 5–20 subcategories and 10–200 commission articles; 1 new and about 15 amended operations; no new route.

No "NEEDS CLARIFICATION" remains. One external value is confirmed in the sandbox during implementation and has a fallback (R13).

## Constitution Check

*GATE: checked before Phase 0 and again after Phase 1, against constitution 1.4.0.*

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | Every rule in [data-model.md](./data-model.md#rules) starts as a failing integration test. Basket merging and price correction start as failing reducer tests. The two existing defects (R11, R12) each get a regression test first, in their own PRs. One E2E journey per user story. | ✅ |
| **II. Simplicity & YAGNI** | No new table, dependency, permission, route or price group entity. The commission property is derived, not stored. | ✅ |
| **III. Observability** | Refusals use the existing structured logs with the new codes. No new personal data. | ✅ |
| **IV. Security & Privacy** | The new endpoint needs `pos.sell`; all rules are checked on the server. Unit prices are taken as sent, as today (FR-035). | ✅ |
| **V. Cost-Effectiveness** | No Azure change, € 0 per month. The endpoint is one small query per opened dialog. | ✅ |
| **UI Design Guidelines** | Existing dialog shell, tiles, badges and form patterns. The two dialogs are added to section 3p, the terms to the glossary in `kilian.md`. No deviation. | ✅ |
| **Platform constraints** | ETags unchanged on categories, accounts and articles. OpenAPI contract extended. | ✅ |

## Project Structure

### Documentation (this feature)

```text
specs/017-kommissionsware/
├── spec.md, plan.md, research.md, data-model.md, quickstart.md
├── contracts/openapi.yaml, contracts/ui-routes.md, contracts/IMPLEMENTATION_PENDING
├── checklists/requirements.md
└── tasks.md             # /speckit-tasks
```

### Source Code (repository root)

```text
backend/src/Kilian.Api/
├── Categories/        # nullable account, built-in rules, new CommissionCategory.cs (R1, R2)
├── ProceedsAccounts/  # AccountKind.Clearing (R4)
├── Articles/          # optional prices, category border, list, filters, delete check, article movements
├── Stock/             # refusals, ForSale without ledger rows, hasStock, lookup flag (R7)
├── Inventory/         # refusal at scan and entry
├── Labels/            # nullable price in the print query
├── Pos/               # new CommissionArticleEndpoints.cs; sale lines, duplicates, cancellation, day figures (R5, R6, R8)
├── Receipts/          # tax table from stored totals, clearing row, day report (R12)
├── Fiscal/            # charge item for clearing lines (R13)
└── Data/Migrations/   # AddCommissionGoods
backend/src/Kilian.Import/Target/   # leave out the built-in category (R14)
backend/tests/                      # unit and integration tests per folder above

frontend/src/sections/
├── pos/               # CommissionDialog, PriceDialog, basketReducer, SalePage, BasketLines, day closing views
├── admin/             # categories, proceedsAccounts
├── articles/, stock/, inventory/, labels/
frontend/tests/unit/, frontend/tests/e2e/commission-goods.spec.ts

.specify/memory/design-guidelines.md, .specify/memory/design-system/kilian.md
```

**Structure Decision**: the existing layout. No own backend folder for commission goods, because the feature changes rules of existing modules; only the category helper and the till endpoint are new files.

## Implementation phases (input for /speckit-tasks)

1. **Foundation**: migration, nullable types, `CommissionCategory`, `AccountKind.Clearing`, import tool. All existing tests pass afterwards.
2. **US1**: category, account and article rules with their pages.
3. **Sale core** (before US2 and US3): several lines per commission article, lines without a tax rate, **no ledger rows**. The ledger part belongs here so that no release writes stock for commission articles.
4. **US2**: till endpoint, selection dialog.
5. **US3**: price dialog, basket merging and correction, restored baskets.
6. **US4**: refusals in stock and Inventur, movement displays, filters, delete check, labels.
7. **US5**: day figures, transaction details, receipts, day report, signature with sandbox check.
8. **Polish**: guidelines, glossary, contract files of 003–010, removal of `IMPLEMENTATION_PENDING`, E2E at three widths.

Phases 4 and 6 can run in parallel after phase 3.

### Pull requests

| PR | Branch (from `main`) | Content |
|---|---|---|
| A | `fix/search-customer-discount` | Existing defect: "kein Kundenrabatt" is ignored for articles added through the advanced search (R11) |
| B | `fix/receipt-tax-table` | Existing defect: the receipt's tax table can differ by a cent from the stored sale (R12) |
| C | `017-kommissionsware` | The whole feature, phases 1 to 8. One PR, because a Verrechnungskonto must not be usable before phase 7 is done |

A and B are independent of each other and contain nothing of the feature. Both are merged before the work on C starts; C is then rebased onto `main`.

## Risks

| Risk | Handling |
|---|---|
| Charge item value `…0067` is not accepted or is counted elsewhere | Sandbox check in phase 7; fallback `…0017` (R13) |
| A missed NULL shows as "0,00 €" or "0 %" | One price helper; tests render every changed view with NULL |
| Turnover changes on normal days | Existing day figure and report tests must pass unchanged |
| Tests or E2E data assume an empty category table | Adjusted in phase 1 |

## Complexity Tracking

No violations.
