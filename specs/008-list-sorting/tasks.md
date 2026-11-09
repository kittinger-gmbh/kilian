---

description: "Task list for list sorting (Sortierung)"
---

# Tasks: List Sorting (Sortierung)

**Input**: Design documents from `/specs/008-list-sorting/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/query-parameters.md](./contracts/query-parameters.md), [contracts/ui-routes.md](./contracts/ui-routes.md), [quickstart.md](./quickstart.md)

**Tests**: INCLUDED. Constitution Principle I (Test-First): every behaviour starts with a failing test (backend unit and integration tests against a real SQL Server, frontend component tests with axe, one E2E journey per story).

**Organization**: Grouped by user story (US1 article list, US2 inventory evaluation). Paths are relative to the repository root.

## Format: `- [ ] [ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: US1, US2 (user story phases only)
- **Model**: the most cost-effective model for each task (rule in `CLAUDE.md`, "Model choice for tasks"). **Haiku is the default. Opus is never used.**
  - **Haiku**: everything fully specified by this file and the design documents with an existing file to copy the pattern from: parsing helpers, unit tests, text keys, query-string plumbing, E2E journeys modelled on an existing spec, docs, running the suites.
  - **Sonnet**: only where Haiku is likely to fail and a retry costs more: the SQL ordering of the article list with the stock subquery (T015), the `SortButton` inside the filter controls with the narrow filter-row layout (T009, T010).
  - **Escalation**: if a Haiku task fails twice (tests stay red, or the result contradicts the design documents), rerun it with Sonnet. If a task fails twice on Sonnet, stop work on it, leave it unchecked and ask the maintainer with a short summary (what was tried, which tests fail, the suspected cause); independent tasks may continue. Never switch to Opus. Record every escalation in the PR description.

## Rules for every task

- Follow `CLAUDE.md`: **install nothing on the host**; run .NET, Node, Playwright and SQL Server in Podman (`--rm`, named volumes). Backend tests need `KILIAN_TEST_SQL` pointing at the `kilian-sql` container (on Apple silicon without Rosetta use `mcr.microsoft.com/azure-sql-edge:latest`). Check `git status` afterwards; never commit `bin/`, `obj/`, `node_modules/` or `dist/`.
- API names and identifiers are English; all UI text is German and lives in `frontend/src/i18n/de.ts`. German wording in [contracts/ui-routes.md](./contracts/ui-routes.md) is binding.
- UI work follows `.specify/memory/design-guidelines.md`; reuse `frontend/src/components/` (`FilterControls`, `Icons`, `SearchableSelect`) and the existing list hooks before writing anything new.
- Backend code follows `backend/src/Kilian.Api/Articles/` and `Inventory/` (minimal API handlers, field errors as in `ArticleQuery.Parse`, no new dependency). `sort`/`dir` are validated against a closed set and never concatenated into SQL.
- Tests are written first and MUST fail for the right reason before the implementation task starts.
- Shared files touched by several stories (`backend/src/Kilian.Api/openapi.json`, `frontend/src/api/schema.d.ts`, `frontend/src/i18n/de.ts`, `frontend/src/components/FilterControls.tsx`, `frontend/src/components/Icons.tsx`): only one task at a time may edit them, even across stories running in parallel.
- After any change to an API shape: regenerate `backend/src/Kilian.Api/openapi.json` by building the API, then `npm run api:generate` and `npm run api:check` in the Node container; the contract test (`backend/tests/Kilian.Api.IntegrationTests/Contract/OpenApiContractTests.cs`) merges `specs/*/contracts/openapi.yaml` (001–007; this feature amends the 004 and 007 files, a repeated path would replace it as a whole) and must stay green.
- The advanced article search shares `GET /api/articles` and `ArticleTable`; it sends no `sort` and must not change (FR-012).

---

## Phase 1: Setup (Shared Infrastructure)

- [X] T001 Run the baseline from `CLAUDE.md`: start `kilian-sql` on `kilian-net`, run `dotnet test backend` with `KILIAN_TEST_SQL`, and `npm ci && npm test && npm run lint && npm run build && npm run api:check` in `frontend/` in the Node 24 container; record any pre-existing failure for the PR description instead of fixing it here. Leave the SQL container running for later tasks. — Model: Haiku

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: The shared pieces both lists use: direction parsing on the server, the sort state helper and the `SortButton` with its place in the filter controls, the icons and the texts.

**⚠️ CRITICAL**: No user story work can begin until T002–T012 are complete.

### Tests first

- [X] T002 [P] Write failing unit tests `backend/tests/Kilian.Api.UnitTests/Common/SortDirectionTests.cs` for `SortDirection.Parse(string? dir)` ([research.md](./research.md) R1): absent or blank → ascending; `asc`, `desc` (case-insensitive) → ascending/descending; anything else → invalid (returns an error flag for the field `dir` / `invalidValue`). — Model: Haiku
- [X] T003 [P] Write failing Vitest tests `frontend/tests/unit/components/sortState.test.ts` for `nextSort(current, key)` and the address helpers in `frontend/src/components/sortState.ts` ([data-model.md](./data-model.md) "Sort choice"): off → `{key, asc}`; same key asc → desc; same key desc → off (`undefined`); another key → `{key, asc}`; `readSort(params, allowedKeys)` returns `undefined` for an unknown `sort` or `dir` (spec edge case) and defaults `dir` to `asc` when only `sort` is given; `dir` without `sort` is ignored; `writeSort(params, sort)` writes `sort` and `dir` only when a sort is active. — Model: Haiku
- [X] T004 [P] Write failing Vitest tests `frontend/tests/unit/components/SortButton.test.tsx` ([contracts/ui-routes.md](./contracts/ui-routes.md) "Sort button"): states off/ascending/descending render the matching icon; `aria-label` and `title` are exactly "Nach {Spalte} aufsteigend sortieren", "Nach {Spalte} absteigend sortieren", "Sortierung nach {Spalte} aufheben"; click calls `onChange` with the next state of `nextSort`; Enter and Space activate; the hit area class is the 44 x 44 px icon-button class; zero axe violations. — Model: Haiku
- [X] T005 [P] Extend `frontend/tests/unit/components/SearchableSelect.test.tsx`-style tests in a new `frontend/tests/unit/components/FilterControls.sort.test.tsx`: `FilterSelect` and `FilterInput` render a `SortButton` after the control when the optional `sort` prop is given, in the same wrapper in both layouts (`stacked={false}` filter row and `stacked={true}` with a visible label), the button never inside the label or below the field (assert DOM order: control, then button, inside one flex container); without the prop the output is unchanged. — Model: Haiku

### Implementation

- [X] T006 [P] Create `backend/src/Kilian.Api/Common/SortDirection.cs` (use the folder where `Preconditions`/`JsonBody` live if `Common` does not exist) with `SortDirection.Parse` making T002 pass: a small enum `SortDirection { Asc, Desc }` and a `TryParse(string? value, out SortDirection direction)` that treats absent/blank as `Asc` and rejects anything but `asc`/`desc` (ignoring case). — Model: Haiku
- [X] T007 [P] Create `frontend/src/components/sortState.ts` making T003 pass: `type SortDirection = "asc" | "desc"`, `interface SortState<K extends string> { key: K; dir: SortDirection }`, `nextSort`, `readSort`, `writeSort` exactly as tested. — Model: Haiku
- [X] T008 [P] Add three icons (up-down for off, arrow up, arrow down; 24 px inline SVG, `currentColor`, like the existing icons) to `frontend/src/components/Icons.tsx` as `SortOffIcon`, `SortAscIcon`, `SortDescIcon`. — Model: Haiku
- [X] T009 Create `frontend/src/components/SortButton.tsx` and `SortButton.module.css` making T004 pass: props `column` (the German column name), `state` (`"off" | "asc" | "desc"`), `onChange`; reuse the icon button look of `RowActionButton` (1 px muted border, 0.5 rem radius, 44 x 44 px), the active state uses the rust accent for icon and border; texts from `sort.*` keys (T011). — Model: Sonnet
- [X] T010 Extend `frontend/src/components/FilterControls.tsx` and `FilterControls.module.css` making T005 pass: `FilterSelect` and `FilterInput` take an optional `sort?: { column: string; state: "off" | "asc" | "desc"; onChange: () => void }`; when given, wrap control and button in a flex row (`display: flex; align-items: center; gap: 0.25rem`) with `min-width: 0` on the field so the narrow filter-row cell does not wrap the button below; in the stacked layout the label stays above the row and the button sits right of the control. For from/to pairs the page places the button once after the "bis" field (a standalone `SortSlot` export of the same markup may be added for that case). — Model: Sonnet
- [X] T011 [P] Add the texts to `frontend/src/i18n/de.ts` under `sort.*` per [contracts/ui-routes.md](./contracts/ui-routes.md): the three button labels with `{column}`, the live announcements "Sortiert nach {column}, aufsteigend.", "Sortiert nach {column}, absteigend." and "Sortierung aufgehoben." — Model: Haiku
- [X] T012 Run T002–T005 and confirm they pass; run `npm run lint` and `npm run typecheck` (as defined in `frontend/package.json`) in the Node container. — Model: Haiku

**Checkpoint**: The shared parts are ready; US1 and US2 can proceed (they touch different files, except `de.ts`, `openapi.json` and `schema.d.ts`).

---

## Phase 3: User Story 1 - Sort the article list next to its column filters (Priority: P1) 🎯 MVP

**Goal**: Every filter column of the article list has a sort button beside its filter; the sort covers all pages and lives in the address.

**Independent Test**: [quickstart.md](./quickstart.md) scenarios 1–4 and 7: sort "VK brutto" ascending/descending/off, replace by another column, filters and count line unchanged, reload restores, phone layout keeps buttons beside fields.

### Tests for User Story 1 (write first, must fail)

- [X] T013 [P] [US1] Extend `backend/tests/Kilian.Api.IntegrationTests/Articles/ListArticlesTests.cs` (or add `ListArticlesSortTests.cs` beside it) with failing tests: for each key `name`, `vendor`, `category`, `sellingPrice`, `stock` and both directions the whole result is ordered across pages (seed 120 articles; first row of page 1 and first row of page 3 are the expected ones); ties fall back to name, then id (two articles with the same price keep name order, paging never repeats or skips a row); category order equals the displayed "Parent | Child" order (parent without child and child under another parent); `stock` orders by the ledger total with articles without entries as 0 and negative stock before 0 ascending; `sort` without `dir` is ascending; `dir` without `sort` leaves the default order; no `sort` returns exactly today's order; filters (`vendorId`, `status`, `stock`) combine with the sort and `matchCount` is unchanged; `sort=nope` and `dir=up` answer 400 with the field errors `sort` / `invalidValue` and `dir` / `invalidValue`. — Model: Haiku
- [X] T014 [P] [US1] Extend `frontend/tests/unit/articles/articleQuery.test.ts` with failing tests: `sort` and `dir` are read from the address (valid keys `name`, `vendor`, `category`, `sellingPrice`, `stock`), unknown values are dropped, `toSearchParams` and `toApiParams` write them only with a sort, `changeCriteria` keeps the sort and resets `page` to 1, a sort change resets the page. Add failing tests to `frontend/tests/unit/articles/ArticleListPage.test.tsx` and `ArticleListPage.stock.test.tsx`: a `SortButton` follows each of the filters Name, Lieferant, Kategorie, VK brutto and Bestand in the filter row; activating it cycles asc → desc → off and the request carries `sort`/`dir`; the `<th>` of the active column has `aria-sort`; the count line is unchanged; the stacked phone filters show the buttons beside their fields; the live region announces the new sort; "Hersteller-Nr." and "Aktionen" have no button. Add to `frontend/tests/unit/articles/ArticleSearchPage.test.tsx` a failing-then-passing guard that the advanced search table shows no sort buttons and sends no `sort`. — Model: Haiku
- [X] T015 [US1] Implement the article ordering: in `backend/src/Kilian.Api/Articles/ArticleQuery.cs` add `Sort` (enum `ArticleSortKey`: Name, Vendor, Category, SellingPrice, Stock, or null) and `Direction` to `ArticleCriteria` and parse `sort`/`dir` in `Parse` with the field errors of T013 (`SortDirection` from T006); in `ArticleEndpoints.cs` add `sort` and `dir` to `ListParameters` (documentation text from [contracts/query-parameters.md](./contracts/query-parameters.md)) and replace the fixed `.OrderBy(a => a.Name).ThenBy(a => a.Id)` of `ListArticles` with an ordering built from a fixed `switch` on the key followed by `Name` and `Id` ([research.md](./research.md) R2, R3): vendor by `a.Vendor.Name`, category by (`a.Category.Parent.Name ?? a.Category.Name`, then `a.Category.Parent == null ? "" : a.Category.Name`), stock by `db.StockEntries.Where(e => e.ArticleId == a.Id).Sum(e => e.Delta)`. Without a sort the generated query stays today's. Make T013 pass. — Model: Sonnet

### Implementation for User Story 1

- [X] T016 [US1] Amend `specs/004-article-management/contracts/openapi.yaml` (`listArticles`: `sort`, `dir`) and, in T025, `specs/007-inventur/contracts/openapi.yaml` (`getInventoryEvaluation`) — never a path of its own in a 008 `openapi.yaml`, because the contract test replaces a repeated path as a whole; regenerate `backend/src/Kilian.Api/openapi.json` (build the API in the .NET container) and `frontend/src/api/schema.d.ts` (`npm run api:generate`), and run `OpenApiContractTests`. — Model: Haiku
- [X] T017 [P] [US1] Extend `frontend/src/sections/articles/articleQuery.ts`: add `sort?: SortState<ArticleSortKey>` to `ArticleCriteria` (keys as in [data-model.md](./data-model.md)), read/write it with `readSort`/`writeSort` in `parseCriteria`, `toSearchParams` and `toApiParams`, keep it in `changeCriteria`. Make the `articleQuery` tests of T014 pass. — Model: Haiku
- [X] T018 [US1] Place the buttons in `frontend/src/sections/articles/ArticleFilters.tsx`: pass `sort` props to the `FilterInput` (Name) and `FilterSelect` (Lieferant, Kategorie, Bestand) controls and add one button after the "bis" field of VK brutto, wired to `onApply({ sort: nextSort(...) })` (T007) in both the filter row and the stacked phone layout. In `ArticleTable.tsx` set `aria-sort` on the `<th>` of the active column in list mode only. Add the live-region announcement to the page (`ArticleListPage.tsx`) using the `sort.*` texts. Make the component tests of T014 pass; the advanced search stays unchanged. — Model: Haiku
- [X] T019 [P] [US1] Add `frontend/tests/e2e/articles-us7-sort.spec.ts` modelled on `articles-us3-list.spec.ts`: seed articles with different prices through the existing helpers; press the button beside "VK brutto": first row is the cheapest of the whole result, again: the most expensive, again: back to the name order and the address has no `sort`/`dir`; sort by Lieferant, then Kategorie (only one active); set a filter and change the sort (filter and count line unchanged, page 1); reload on page 2 keeps filters, sort and page; at 360 px width the stacked filters show every button right of its field. — Model: Haiku
- [X] T020 [US1] Run the US1 backend and frontend tests and `articles-us7-sort.spec.ts`; fix failures. — Model: Haiku

**Checkpoint**: US1 works and is independently demonstrable (MVP).

---

## Phase 4: User Story 2 - Sort the inventory evaluation (Priority: P2)

**Goal**: The evaluation's filter row has a sort button beside every column filter; the sort keeps working with the toggle and filters.

**Independent Test**: [quickstart.md](./quickstart.md) scenario 5: Differenz ascending shows the most negative first, "Nur Fehlende anzeigen" keeps the sort, German letters sort correctly.

### Tests for User Story 2 (write first, must fail)

- [X] T021 [P] [US2] Extend `backend/tests/Kilian.Api.UnitTests/Inventory/InventoryEvaluationTests.cs` with failing tests for `InventoryEvaluation.Compute` with a sort: each key `article`, `vendor`, `factor`, `value`, `stock`, `counted`, `difference` ascending and descending; text compares with German rules ("Anker", "Ärmel", "Zebra" in this order; case-insensitive); numbers by value and signed (−5 before 2; 10 after 9); `value` sorts by `UnitValue` regardless of `ValueBasis`; ties fall back to vendor, article name, article id; the sort is applied before paging (row 1 of page 2 is the 51st in sort order) and combines with the view and every filter; no sort returns today's order (vendor, article name, id). — Model: Haiku
- [X] T022 [P] [US2] Extend `backend/tests/Kilian.Api.IntegrationTests/Inventory/EvaluationTests.cs` with failing tests: `GET /api/inventory-runs/{id}/evaluation?sort=difference&dir=asc` orders the result; the same for a booked (frozen) run; `sort=nope` and `dir=up` answer 400 with `sort` / `invalidValue` and `dir` / `invalidValue`; permissions unchanged (a User may sort an open run's evaluation). — Model: Haiku
- [X] T023 [P] [US2] Extend `frontend/tests/unit/inventory/evaluationQuery.test.ts` with failing tests (keys `article`, `vendor`, `factor`, `value`, `stock`, `counted`, `difference`; read, write, drop unknown, `changeCriteria` keeps the sort and resets the page, `resetFilters` keeps both the view and the sort). Extend `frontend/tests/unit/inventory/InventoryEvaluationPage.test.tsx` with failing tests: a `SortButton` follows each of the filters Artikel, Lieferant, Kalkulation, Wert, and one after the "bis" field of Bestand, Gezählt and Differenz; cycling sends `sort`/`dir`; `aria-sort` on the active `<th>`; switching the view toggle keeps the sort; the stacked phone filters show the buttons beside their fields; the live region announces the sort; zero axe violations. — Model: Haiku

### Implementation for User Story 2

- [X] T024 [US2] Implement the evaluation ordering: in `backend/src/Kilian.Api/Inventory/InventoryEvaluation.cs` add `EvaluationSort` (key enum and direction) to `EvaluationCriteria` (default `null`) and, in `Compute`, order the filtered rows by the chosen key then by the default order ([research.md](./research.md) R4; text keys with `StringComparer.Create(CultureInfo.GetCultureInfo("de-DE"), ignoreCase: true)`, numbers by value); the comparison helper puts empty values last ascending and first descending. In `InventoryRunEndpoints.cs` read `sort`/`dir` in `TryReadEvaluationQuery` (and the doc of the query parameters) with the field errors of T022. Make T021 and T022 pass. — Model: Haiku
- [X] T025 [US2] Regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts`, run `npm run api:check` and `OpenApiContractTests`. — Model: Haiku
- [X] T026 [P] [US2] Extend `frontend/src/sections/inventory/evaluationQuery.ts`: add `sort?: SortState<EvaluationSortKey>` to `EvaluationCriteria`, read/write it in `parseEvaluationCriteria`, `toSearchParams` and `toApiParams`, keep it in `changeCriteria` and `resetFilters`. Make the query tests of T023 pass. — Model: Haiku
- [X] T027 [US2] Place the buttons in `frontend/src/sections/inventory/EvaluationFilters.tsx` (`useFilterControls`, row and disclosure) the same way as T018, wired through `onApply`; set `aria-sort` on the `<th>` of the active column and add the live announcement in `frontend/src/sections/inventory/InventoryEvaluationPage.tsx`. Make the component tests of T023 pass. — Model: Haiku
- [X] T028 [P] [US2] Add `frontend/tests/e2e/inventory-us8-sort.spec.ts` modelled on `inventory-us5-evaluation.spec.ts`: sort Differenz ascending (most negative first), switch to "Nur Fehlende anzeigen" (sort stays), sort Artikel with "Anker", "Ärmel", "Zebra" (that order), reload keeps the sort. — Model: Haiku
- [X] T029 [US2] Run the US2 backend and frontend tests and `inventory-us8-sort.spec.ts`; fix failures. — Model: Haiku

**Checkpoint**: US1 and US2 both work independently.

---

## Phase 5: Polish & Cross-Cutting Concerns

- [X] T030 [P] Amend `.specify/memory/design-guidelines.md` (1.12.0 → 1.13.0, changelog line): new subsection "Sort button" (placement beside the filter control incl. the stacked layout, the three icons and states, accessible names, `aria-sort`, 44 px target, the live announcement) and the three icons in section 6 ([research.md](./research.md) R7). Update `.specify/memory/constitution.md` only if the guidelines version is referenced there. — Model: Haiku
- [X] T031 [P] Update `specs/005-stockkeeping/spec.md` Clarifications with one line that feature 008 lifts "No sorting by stock" for the article list, and `specs/004-article-management/spec.md` assumption "no column sorting other than by name" likewise (reference feature 008). — Model: Haiku
- [X] T032 Measure SC-003: seed 10,000 articles with a stock ledger in the SQL container (script in the scratchpad, not committed), request the article list sorted by `stock` 20 times and by `sellingPrice` 20 times, record p95 in the PR description. If `stock` exceeds 1 s, check the existing covering index on `StockEntries` and apply the fallback of [research.md](./research.md) R3 as a separate task before merge. — Model: Sonnet
- [X] T033 Run the full local gate from `CLAUDE.md`: frontend unit tests, lint, typecheck, build, `api:check`; `dotnet test backend`; `podman build -t kilian:ci .` and the Playwright e2e suite against it as in the CI job `image-e2e`; clean up (`podman rm -f kilian-sql`), check `git status` for stray build output. — Model: Haiku
- [ ] T034 Walk through [quickstart.md](./quickstart.md) manually (scenarios 1–8) and note the result in the PR description, including any suite that could not run locally. — Model: Haiku

---

## Dependencies & Execution Order

- **Phase 1 → Phase 2 → US1 and US2 → Polish.** T002–T005 (tests) run in parallel; T006–T008 and T011 in parallel; T009 needs T008 and T011; T010 needs T009; T012 closes the phase.
- **US1** (T013–T020) and **US2** (T021–T029) are independent after Phase 2; they share only `de.ts` (done in T011), `openapi.json` and `schema.d.ts` (regenerate one after the other: T016, then T025).
- Within a story: tests first (T013/T014 before T015–T018; T021–T023 before T024–T027), backend before the regenerated types, types before the frontend plumbing.
- Polish: T030 and T031 any time after Phase 2; T032 after T015; T033 and T034 last.

### Parallel examples

- Phase 2: `T002 T003 T004 T005` together, then `T006 T007 T008 T011` together.
- US1: `T013 T014` together; then `T017` in parallel with `T015`; `T019` once `T018` is done.
- US2: `T021 T022 T023` together; `T026` in parallel with `T024`.
- With two people or sessions: US1 and US2 after T012 (mind the shared generated files).

## Implementation Strategy

1. **MVP**: Phases 1–2 and US1 (T001–T020): the article list is sortable end to end and demonstrable.
2. **Increment**: US2 (T021–T029) reuses the shared button and helpers.
3. **Finish**: Phase 5; do not open the PR before T033 is green (CLAUDE.md "Before submitting a PR").
