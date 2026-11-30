# Implementation Plan: List Sorting (Sortierung)

**Branch**: `008-list-sorting` | **Date**: 2026-11-09 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/008-list-sorting/spec.md`

## Summary

The article list and the evaluation ("Auswertung") of an Inventur run get a sort control beside every column filter.
The control cycles ascending → descending → off. The sort is carried in the page address (`sort`, `dir`) and in the
two list endpoints, applied to the whole result before paging, and always ends in the list's default order and the id,
so paging is stable.

How:

- **API** (additive, optional query parameters, no migration): `GET /api/articles` and
  `GET /api/inventory-runs/{id}/evaluation` accept `sort` (a column key of that list) and `dir` (`asc` | `desc`).
  Invalid values are refused with 400 `invalidValue` like every other query parameter (R1).
- **Article list**: the `ORDER BY` is composed in SQL from a small key table (name, vendor, category, selling price,
  stock); stock is the ledger sum as a correlated subquery, as the stock filter already does (R2, R3). The advanced
  search shares the endpoint and sends no sort, so it is unchanged.
- **Evaluation**: rows are computed and filtered in memory (007 R7), so the sort is a comparison on the computed rows
  before paging; text uses German culture rules (R4).
- **UI**: one shared `SortButton` component, placed inside the filter controls (`FilterSelect`/`FilterInput` get an
  optional `sort` slot) so it sits on the same line in the filter row and in the stacked phone layout; sort and
  direction join the criteria objects, the address and the API query of both lists (R5, R6).

## Technical Context

**Language/Version**: C# on .NET 10 (nullable, warnings as errors); TypeScript strict, React 19, React Router 8
**Primary Dependencies**: ASP.NET Core minimal APIs, EF Core (SQL Server); Vitest, Testing Library, Playwright. No new dependency.
**Storage**: SQL Server, unchanged. No migration; the sort uses existing columns and the existing stock ledger.
**Testing**: xUnit unit tests (evaluation ordering), integration tests (article list ordering and refusals, evaluation ordering, OpenAPI contract), Vitest component/unit tests (query parsing, sort button, filter row), Playwright e2e (one scenario per list)
**Target Platform**: Azure App Service container (existing image), desktop, tablet and phone browsers
**Project Type**: Web application (frontend + backend)
**Performance Goals**: SC-003: a re-sorted article list of 10,000 articles shows in under 1 s for 95% of attempts; the evaluation (bounded by one location's articles) sorts in memory in milliseconds
**Constraints**: Only one sort at a time; stable paging; German texts; WCAG 2.1 AA; 44 x 44 px targets (design guidelines), except the 32 px sort button in a table's filter row (R9)
**Scale/Scope**: Thousands of articles (50 per page), one location's articles per evaluation (50 per page); 2 lists, 12 sortable columns

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-checked after Phase 1 design: no change.*

| Principle | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | Each task starts with a failing test: key parsing, SQL ordering and tie-breaks per column, 400 on invalid `sort`/`dir`, evaluation ordering (German letters, signed numbers), sort button states and names, address round-trip, e2e per list. | ✅ |
| **II. Simplicity & YAGNI** | No new project, layer or dependency. One small key table per list, one shared button, no generic sorting framework, no multi-column sort, no per-user storage. The evaluation sorts in memory like it already filters (007 R7). | ✅ |
| **III. Observability** | Request logs already carry the query string path; no new log fields needed. A refused `sort` returns the standard validation problem. No personal data involved. | ✅ |
| **IV. Security & Privacy** | `sort` and `dir` are validated against a closed set on the server (never concatenated into SQL; the order is built from fixed expressions). Same permissions as the existing endpoints (`articles.view`, `inventory.view`), no new role, nothing personal. | ✅ |
| **V. Cost-Effectiveness** | €0/month, no new resource. The cost driver is the stock sort over the ledger: one correlated sum per article within the already-filtered set, served by the existing covering index on `StockEntries` (R3). Measured against SC-003 before merge. | ✅ |
| **UI Design Guidelines** (1.12.0 → 1.13.0) | List page (3), server-paged list (3d), filter row, SearchableSelect (3i), German texts (7), accessibility (8). The sort button is a new pattern and is added to the guidelines in the same PR (R7). No deviation. | ✅ |
| **Platform constraints** | OpenAPI generated and checked against the contracts of 004 and 007 (amended, see [contracts/query-parameters.md](./contracts/query-parameters.md)); TS types regenerated; no concurrency impact (read-only parameters). | ✅ |
| **Workflow gates** | Short-lived branch via PR; all suites incl. Playwright against the locally built image before the PR (CLAUDE.md). CI and Bicep unchanged; rollback by image is trivial (no schema change). | ✅ |

## Project Structure

### Documentation (this feature)

```text
specs/008-list-sorting/
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
├── contracts/
│   ├── query-parameters.md  # the two query parameters; written into the 004 and 007 openapi.yaml
│   └── ui-routes.md     # address, sort button, placement, German texts
├── checklists/requirements.md
└── tasks.md             # /speckit-tasks (not created here)
```

### Source Code (repository root)

```text
backend/src/Kilian.Api/
├── Common (or Articles)/SortDirection.cs        # asc | desc parsing shared by both queries (R1)
├── Articles/ArticleQuery.cs                     # + Sort, Direction in ArticleCriteria and Parse
├── Articles/ArticleEndpoints.cs                 # + ListParameters docs; ordering composed in ListArticles (R2, R3)
├── Inventory/InventoryEvaluation.cs             # + EvaluationSort, ordering in Compute (R4)
├── Inventory/InventoryRunEndpoints.cs           # + reads sort/dir in TryReadEvaluationQuery
└── openapi.json                                 # regenerated

backend/tests/
├── Kilian.Api.UnitTests/Inventory/              # evaluation ordering
└── Kilian.Api.IntegrationTests/{Articles,Inventory,Contract}/

frontend/src/
├── components/SortButton.tsx (+ .module.css)    # the control (R5)
├── components/FilterControls.tsx                # optional `sort` slot beside the field (R5)
├── components/Icons.tsx                         # three sort icons
├── sections/articles/{articleQuery.ts,ArticleFilters.tsx,useArticleList.ts}
├── sections/inventory/{evaluationQuery.ts,EvaluationFilters.tsx,useEvaluation.ts}
├── i18n/de.ts                                   # texts
└── api/ (generated types)

frontend/tests/{unit,e2e}/
.specify/memory/design-guidelines.md             # 1.13.0: sort button pattern (R7)
```

**Structure Decision**: The existing web-application layout; the feature only extends the two list features and one shared component.

## Complexity Tracking

No violations. No new project, dependency, datastore or Azure resource.
