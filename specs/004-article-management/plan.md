# Implementation Plan: Article Management (Artikelverwaltung)

**Branch**: `claude/article-specification-db4bfc` | **Date**: 2026-10-31 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/004-article-management/spec.md`

## Summary

Users and Admins maintain articles in the "Artikelverwaltung" section, which opens to Users with this
feature. An article has a system-assigned article number, a name, a vendor, an active leaf category, a net
buying and a gross selling price, a status and zero or more EANs (at most one custom EAN from the
`2100000` range). Only Admins delete articles. The section's sidebar offers "Artikelliste" (a large,
server-paged table with search, quick filters and counts), "Neuer Artikel" (a form page with a price
suggestion from the vendor's factor) and "Erweiterte Suche". Vendor and category lists gain an "Aktive
Artikel" column, and the article rules that 002 and 003 deferred are enforced.

How:

- **Storage**: two new tables in the existing Azure SQL database, `Articles` and `ArticleEans`, plus the
  sequence `CustomEanNumbers`. The **EAN is the primary key** of `ArticleEans`, so global uniqueness and the
  fast complete-EAN lookup come from one index; a filtered unique index allows one custom EAN per article;
  FKs to vendors and categories without cascade. One additive migration (R2).
- **API**: `/api/articles` with the shape of 002/003 (read, create, update, `…/active`, delete, history),
  where the list is **filtered, counted and paged on the server** and also serves the advanced search
  (R4). Custom EANs are generated at save time from the sequence (R5). Permissions `articles.view`,
  `articles.edit` (User and Admin) and `articles.delete` (Admin) (R1).
- **Rules under races**: vendor and category read with `UPDLOCK` in the save transaction; EAN uniqueness by
  the PK; `hasArticles` refusals for vendor delete, category delete and adding a subcategory to a leaf with
  articles (R7, R9).
- **UI**: routes under `/artikelverwaltung/…`; list and search keep their criteria in the address; a form
  page for create and edit with live price suggestion (integer cents, R6) and an EAN list field; details
  page per guidelines 3a. New patterns (server-paged list, form page, EAN field) are added to the design
  guidelines (R10, R11). No new dependency.
- **Cost**: no new Azure resources, €0.

Decisions and rejected alternatives are in [research.md](./research.md).

## Technical Context

- **Language/Version**: C# on .NET 10 (LTS); TypeScript 5.9 (strict), Node.js 24. Unchanged.
- **Primary Dependencies**: none new. Backend: ASP.NET Core 10 minimal APIs, EF Core 10 (SqlServer),
  OpenTelemetry. Frontend: React 19, React Router 8, the existing API client.
- **Storage**: Azure SQL Database (existing). New tables `Articles`, `ArticleEans`, sequence
  `CustomEanNumbers`; `HistoryEntries` gains entity type `Article` ([data-model.md](./data-model.md)).
- **Testing**: as in 003. xUnit unit and integration tests against a real SQL Server (`KILIAN_TEST_SQL`),
  including parallel-request race tests; Vitest + Testing Library + `vitest-axe`; Playwright + axe E2E
  against the container image. Plus a seeded performance check run before merge (R13).
- **Target Platform**: unchanged (Linux container on Azure Container Apps; browsers from 360 px wide).
- **Project Type**: Web application (one deployable: ASP.NET Core host serving SPA and API, with database).
- **Performance Goals**: SC-002 list/filter/search/page < 1 s (p95) at 50.000 articles; SC-003 complete-EAN
  lookup < 200 ms (p95) at 100.000 EANs; SC-006 advanced search < 2 s (p95). One request per list page
  (page + two counts in one round trip of three queries); details page one `GET` plus the history.
- **Constraints**:
  - Constitution "Concurrency": `If-Match` on every change, status change and delete; 412/428; the ETag
    also changes when only EANs change (R7).
  - EAN uniqueness and the one-custom-EAN rule hold under simultaneous saves (SC-004).
  - Vendor and category rules checked inside the save transaction (FR-006, FR-039).
  - WCAG 2.1 AA, German UI, English API and data names, 360 px, design guidelines (FR-038).
  - The dev database is Azure SQL Basic (5 DTU); the query shapes must stay index-friendly or narrow
    scans (R4), checked with the seeded run.
- **Scale/Scope**: up to ~50.000 articles, ~100.000 EANs, a few simultaneous users. 5 new routes, 1 form
  page, 1 details page, 2 table views; 7 API operations; 2 tables, 1 sequence; 4 changed API responses
  (vendor and category list/read) and 3 changed refusals.

No open "NEEDS CLARIFICATION" items remain; all were resolved in [research.md](./research.md).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.* Checked against constitution
1.2.0 and [design-guidelines.md](../../.specify/memory/design-guidelines.md) 1.4.0.

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Every story starts with failing tests: unit (EAN normalisation and check digit with shared vectors, price suggestion, query parsing, history diffs), integration per endpoint against real SQL Server, component + axe per screen, one E2E journey per user story at 360 and 1280 px.</li><li>Explicit race tests: same EAN on two articles, create vs. vendor/category deactivation, add subcategory vs. article assignment (R13).</li><li>Timing goals are checked by a seeded run, not by flaky CI timing tests (R13).</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>No new project, layer or dependency; `DbContext` used from endpoint handlers as for the other kinds.</li><li>One list endpoint for list and advanced search (R4); custom EANs from a database sequence, no reservation state (R5); price suggestion as a pure client function (R6).</li><li>No dedicated EAN-lookup endpoint yet (the selling feature adds it); the PK already makes the lookup fast and the list's 13-digit search uses it.</li><li>`Pagination`, `ArticleTable`, `EanListField` stay in `sections/articles/` until a second section needs them (guidelines 9).</li></ul> | ✅ |
| **III. Observability** | <ul><li>Structured log per action (`Article {Id} {Event}`, `EanCount`, `Code`); no names or EANs in logs.</li><li>SQL traces through the existing Azure Monitor distro show slow list queries.</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>Three new permissions, deny by default; Users may edit but not delete, enforced per endpoint (R1).</li><li>All input validated server-side (names, prices, EANs, query parameters), 16 KB body limit, at most 20 EANs and 10 search words, control characters refused.</li><li>Personal data unchanged in kind: actor `oid` + display name in history; the display name is now shown to Users for articles (spec assumption, documented purpose: who maintained the article).</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>No new Azure resource; estimated added cost €0/month (two tables of a few MB at the expected volume).</li><li>Server-side paging instead of loading the table; counts in the list query instead of per-row requests; no N+1 (vendor and category names joined).</li></ul> | ✅ |
| **UI Design Guidelines** (1.4.0) | <ul><li>Toolbar, table, badges, row actions, status bar, confirmations, details page, history, texts and accessibility per sections 1–8.</li><li>Additions, amended in the implementing PR (R11): server-paged list (count line, pagination, address state, filter toolbar with phone disclosure), form page, EAN list field, euro format. The guidelines' "revisit search for large data sets" (section 3) is answered by R4.</li><li>Deviation recorded below: create/edit is a page, not the form dialog of section 5.</li></ul> | ✅ (1 deviation justified) |
| **Platform constraints** | <ul><li>React + TS strict; .NET 10, nullable, warnings as errors.</li><li>OpenAPI generated and checked against [contracts/openapi.yaml](./contracts/openapi.yaml), merged with 001–003 by the contract test (later feature wins for `Vendor`, `VendorDetails`, `Category`, `CategoryDetails`, `MasterDataRefusal`, `HistoryChange`, `HistoryEntry`, `Permission`); TS types regenerated.</li><li>Concurrency per constitution: rowversion ETags, `If-Match`, 412/428, German conflict message with current state.</li><li>No new datastore, language or Azure service category.</li></ul> | ✅ |
| **Workflow gates** | <ul><li>Work on a short-lived branch via PR; all suites (incl. E2E against the locally built image) green locally before the PR (CLAUDE.md).</li><li>CI unchanged; Bicep unchanged.</li><li>Migration is additive: rollback by image alone remains possible.</li></ul> | ✅ |

**Post-design re-check (after Phase 1)**: [data-model.md](./data-model.md), [contracts/](./contracts/)
and [quickstart.md](./quickstart.md) add nothing beyond the above. Every changing operation requires
`If-Match`; delete requires `articles.delete`; the list endpoint validates every query parameter and never
returns more than 50 items; EAN uniqueness, the custom limit and references rest on the PK, a filtered
unique index, FKs and locked reads, all covered by integration tests. **All gates pass.**

## Project Structure

### Documentation (this feature)

```text
specs/004-article-management/
├── spec.md
├── plan.md              # this file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/
│   ├── openapi.yaml     # article endpoints; extended vendor/category schemas (merged with 001–003)
│   └── ui-routes.md     # routes, list, form, details, search, German texts
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

New and changed paths only; everything else is as in [003's plan](../003-tax-accounts-categories/plan.md#project-structure).

```text
.specify/memory/design-guidelines.md   # 1.5.0: server-paged list, form page, EAN field, euro format (R11)
backend/src/Kilian.Api/
├── Program.cs                         # + MapArticles()
├── Auth/Permissions.cs                # + ArticlesView, ArticlesEdit (UserGrants), ArticlesDelete; ArticlesView section → UserGrants
├── Data/
│   ├── KilianDbContext.cs             # + Articles, ArticleEans, sequence CustomEanNumbers, indexes, CHECKs
│   └── Migrations/                    # + AddArticles (generated, additive)
├── History/HistoryEntry.cs            # + HistoryEntityType.Article = 4
├── Articles/
│   ├── Article.cs, ArticleEan.cs      # entities
│   ├── Ean.cs                         # normalise, check digit, IsCustom, Build(custom number)
│   ├── ArticleInput.cs                # create/update body + validation
│   ├── ArticleQuery.cs                # query-parameter parsing and the filter builder (R4)
│   ├── ArticleResponse.cs, ArticleDetails.cs, ArticlePage.cs
│   ├── ArticleHistory.cs              # tracked fields, EAN diff
│   ├── CustomEans.cs                  # NEXT VALUE FOR, skip taken numbers, exhaustion
│   └── ArticleEndpoints.cs
├── Vendors/                           # + activeArticleCount in list/read; delete → 409 hasArticles
└── Categories/                        # + activeArticleCount (parents: sum); delete and add-subcategory → 409 hasArticles
backend/tests/
├── Kilian.Api.UnitTests/Articles/                 # Ean, ArticleInput, ArticleQuery, ArticleHistory
└── Kilian.Api.IntegrationTests/Articles/          # auth matrix, CRUD, list/filter/paging, EAN rules and races, custom EANs, history
    (+ Vendors/, Categories/ tests for counts and hasArticles)
frontend/src/
├── api/schema.d.ts                    # regenerated
├── api/client.ts                      # ConflictError: + eanAssigned details
├── i18n/de.ts                         # + articles.*, vendors/categories "Aktive Artikel", hasArticles texts
├── routes.tsx                         # + 5 article routes, /artikelverwaltung redirect
├── shell/sections.ts                  # + 3 sidebar links of "Artikelverwaltung"
└── sections/
    ├── admin/vendors/                 # VendorList + column "Aktive Artikel"; details item; hasArticles message
    ├── admin/categories/              # CategoryTree + column; details item; hasArticles messages
    └── articles/
        ├── ArticleListPage.tsx (+ .module.css)     # toolbar, quick filters, count line, table, pagination
        ├── ArticleSearchPage.tsx (+ .module.css)   # advanced search form + results
        ├── ArticleFormPage.tsx (+ .module.css)     # create and edit
        ├── ArticleDetailsPage.tsx
        ├── ArticleTable.tsx, Pagination.tsx, EanListField.tsx, ArticleFilters.tsx
        ├── useArticleList.ts          # query string ⇄ criteria, debounced fetch with abort
        ├── articleQuery.ts            # criteria ⇄ URLSearchParams, validation
        ├── ean.ts                     # same rules and vectors as Ean.cs
        ├── priceSuggestion.ts         # integer-cents rounding (R6)
        ├── formatEuro.ts              # Intl de-DE EUR; moves to components/ when a second section needs it
        └── articleHistory.ts          # field labels for HistoryList
frontend/tests/
├── unit/articles/                     # ean, priceSuggestion, articleQuery, pages, form, EAN field, pagination, axe
├── unit/{vendors,categories}/         # count column, hasArticles messages
└── e2e/articles-us{1..6}-*.spec.ts    # one journey per user story, 360 and 1280 px
```

**Structure Decision**: Same two source roots, one image. Articles are a feature folder in the API project
(`Articles/`) and a section folder in the frontend (`sections/articles/`), mirroring the admin kinds. No
infrastructure change.

## Complexity Tracking

| Choice | Why needed | Simpler alternative rejected because |
|---|---|---|
| **Deviation from guidelines section 5**: create/edit on a form page instead of the form dialog (R10) | "Neuer Artikel" is a sidebar entry with its own address (FR-002, FR-026); the form has six fields plus a variable EAN list and a price hint, which does not fit a 28 rem dialog on phones | A dialog opened from the sidebar has no address of its own; a dialog for edit and a page for create would be two forms for the same data |
| Server-side filtering, counting and paging (R4) | Thousands of articles (spec, SC-002); guidelines section 3 asks for server-side search for large data sets | Loading the whole table like the admin lists costs time and egress on every visit (Principle V) |
| Database sequence for custom EANs (R5) | FR-018: never hand out a number twice, also after removal or deletion, under concurrency | `MAX + 1` reuses numbers of deleted EANs and races; a counter row needs its own locking |
| Locked reads of vendor and category in the article save (R7) | FR-006/FR-039: an article must never get a just-deactivated vendor or a category that just became a parent | A plain read lets a concurrent deactivation or subcategory insert slip in between |
