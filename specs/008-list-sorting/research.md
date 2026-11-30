# Research: List Sorting

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

## R1 Query parameters and validation

- **Decision**: Both list endpoints take `sort` (closed set of column keys per list) and `dir` (`asc` | `desc`). `sort` without `dir` means `asc`; `dir` without `sort` is ignored. Unknown values are refused by the API with 400 `invalidValue` on the field (the API convention of 004/007). The frontend drops unknown values when reading the address (spec edge case), so the API never sees them from the UI.
- **Keys**: articles `name`, `vendor`, `category`, `sellingPrice`, `stock`; evaluation `article`, `vendor`, `factor`, `value`, `stock`, `counted`, `difference`.
- **Rationale**: Same style as the other criteria (`stock`, `status`); two small parameters read well in the address and are easy to test.
- **Alternatives**: One parameter `sort=-price` (compact, but needs custom parsing and is harder to document in OpenAPI); `orderBy` free text (injection surface, rejected by Principle IV).

## R2 Article list ordering in SQL

- **Decision**: Compose the `OrderBy` from a fixed `switch` on the key, always followed by the default order and the id: `ORDER BY <key> [dir], Name, Id`. Name, vendor name and category parts use the column collation (`Latin1_General_100_CI_AS`, already used by the default order, case-insensitive, ä next to a). Category display "Parent | Child" is ordered as (parent name or own name), then (own name when there is a parent, else empty), which equals the display order. Without a sort the query is byte-for-byte today's `ORDER BY Name, Id` (FR-009).
- **Rationale**: Paging requires the database to order the whole result. Fixed expressions keep it injection-free and index-friendly.
- **Alternatives**: Fetch all matches and sort in memory (breaks SC-003 at thousands of rows); dynamic LINQ library (new dependency, Principle II).

## R3 Sorting by stock

- **Decision**: Order by the same correlated sum the stock filter uses (`db.StockEntries.Where(e => e.ArticleId == a.Id).Sum(e => e.Delta)`, absent entries count as 0). Measure with 10,000 articles and a realistic ledger in an integration test with a generous time budget plus a manual check; if the 1 s target is missed, the fallback is a covering index on `StockEntries(ArticleId) INCLUDE (Delta)` (check first whether 005 already created it; research of 005 R5 says covering indexes exist).
- **Rationale**: Reuses the proven expression; the spec clarification explicitly lifts feature 005's "no sorting by stock".
- **Alternatives**: A stored, trigger-maintained total (a new consistency risk, Principle II); sort only the visible page (violates FR-005).

## R4 Evaluation ordering in memory

- **Decision**: In `InventoryEvaluation.Compute`, after filtering, order by the chosen key and direction, then by the default (vendor, article name, id). Text keys (article, vendor) compare with `StringComparer.Create(de-DE, ignoreCase: true)`; numbers by value (`factor`, `value`, `stock`, `counted`, `difference`; `value` is the row's `UnitValue`, the basis marker does not matter). The unsorted default stays `OrdinalIgnoreCase` as today (FR-009), so no existing test changes. The container image is `aspnet:10.0-noble-chiseled-extra`, which ships ICU, so culture comparison works (an integration test with "Ärmel" guards it).
- **Rationale**: The evaluation is already computed and filtered in memory (007 R7); sorting there is the simplest correct place. German rules satisfy the spec edge case.
- **Alternatives**: Ordinal compare for sorted columns (puts "Ä" after "Z", violating the spec).

## R5 The sort button and its placement

- **Decision**: A `SortButton` (icon button, three states; 44 x 44 px on phones, 32 x 32 px in the table's filter row, see R9) rendered by `FilterSelect` and `FilterInput` through an optional `sort` prop, next to the control in a flex row. This keeps "beside the field" true in the filter row (`stacked=false`) and in the stacked phone layout (`stacked=true`) without touching each page's layout. For a from/to pair (stock, counted, difference) one button stands beside both fields in the table row (the pair is stacked) and after the "bis" field in the phone layout; the "Bestand" quick filter in the article list carries the stock button.
- **State and name**: `aria-pressed` is not used (three states); instead the button has an `aria-label` naming the column and the next action ("Nach Lieferant aufsteigend sortieren", "Nach Lieferant absteigend sortieren", "Sortierung nach Lieferant aufheben") and the column header gets `aria-sort` (`ascending`/`descending`/`none`). The icon (arrow up, arrow down, up-down neutral) is a second cue besides the label; colour is never the only cue.
- **Rationale**: The filter row cell is narrow (table column width), so the button must not wrap below the field; the cell gets `display:flex; gap` and the field `min-width: 0` (verified in unit tests for class presence and visually in e2e screenshots at 360 px and 1280 px).
- **Alternatives**: Clickable column headers (explicitly out of scope: the user wants buttons beside the filters); a separate "Sortieren nach" drop-down (not beside the filters).

## R6 State in the address and in the hooks

- **Decision**: `sort` and `dir` become fields of `ArticleCriteria` and `EvaluationCriteria` (frontend), are read/written by the existing `parse…/toSearchParams/toApiParams`, and `changeCriteria` already resets `page` to 1 (FR-006). A helper `nextSort(current, key)` implements asc → desc → off and "another column starts ascending" (FR-003, FR-004). `resetFilters` of the evaluation keeps the view; it also keeps the sort, because the sort is not a filter. The existing latest-request-wins logic in `useArticleList`/`useEvaluation` covers the "sort changed while loading" edge case; a test confirms it.
- **Rationale**: The address is already the single source of truth for both lists (004 R4, 007 ui-routes).

## R7 Design guidelines

- **Decision**: Amend `.specify/memory/design-guidelines.md` (1.12.0 → 1.13.0) in the implementing PR with a short subsection "Sort button": placement beside the filter control, icon states, accessible names, column header `aria-sort`, the 32 px deviation, phone layout. A new icon trio is added to section 6 and `components/Icons.tsx`.

## R9 Compact filter row (decided during implementation, maintainer's choice)

- **Problem**: at 1280 px a table has about 62 rem. With a 44 px button beside each filter the article list's Lieferant and Bestand selects shrank to "All…" and "A·", and the name column to nothing; the evaluation table has seven filter columns.
- **Decision**: the sort button is 32 x 32 px (20 px icon) in a table's filter row and 44 x 44 px in the stacked phone layout; the controls of a filter row are 36 px high (padding 0.25 rem 0.5 rem); the filter columns are wider: article list Lieferant 10.5, Kategorie 11.5, VK 9.5, Bestand 9.5 rem; evaluation Kalkulation 7, Wert 8.5, Bestand/Gezählt/Differenz 7 rem each. A from/to pair stacked in one cell has one button beside both fields, not one per field.
- **Consequence**: the 44 px target rule has one named exception (design guidelines 3o); 32 px stays above the 24 px minimum of WCAG 2.2 (2.5.8). Selects show their placeholder cut short at 1280 px ("Alle Li…").
- **Alternatives**: keep 44 px and widen the columns (the name column vanishes or the table scrolls sideways, which the guidelines forbid); put the button above or below the field (the maintainer asked for beside).

## R10 Price filter as one field (decided during implementation, maintainer's choice)

- **Decision**: the two stacked price inputs of the article list's filter row are replaced by one field with a von/bis popover (`RangeFilter`); it shows the range ("5 – 20", "ab 5", "bis 20") or "VK" while empty. This frees the second input row of the filter row, so the single sort button has the same height as the other filters. On phones the stacked inputs stay (they have visible labels and the room). The evaluation's range filters keep their stacked pairs.
- **Alternatives**: a native `<dialog>` or `popover` attribute (no placement control under a table header); an inline expand (moves the table).

## R11 Range filters everywhere, reversed ranges, no Kalkulation column (decided during implementation, maintainer's choice)

- **Decision**: the ranges of the evaluation (Bestand, Gezählt, Differenz) use the same `RangeFilter` as the price filter; the evaluation drops its Kalkulation column together with its filter and sort (the API keeps `calculationFactor` and `sort=factor`; nothing in the UI sends them). A range with von above bis is no longer dropped: the address parsers swap it, so the list is filtered from the smaller to the larger value, and the page puts the two draft texts in order when the popover closes (`orderedRange`). The backend keeps refusing a reversed range with 400; the UI never sends one. The advanced search keeps its explicit refusal at the field.
- **Widths** (evaluation at 1280 px): EAN 9.5, Wert 9.5, Bestand/Gezählt/Differenz 9 rem each (a range field is then 84 px and shows "Differenz"); Artikel and Lieferant share about 16 rem.

## R8 Out of scope confirmed by code reading

Movement list, admin lists, run list, run entry table and advanced search are not touched. The advanced search shares `GET /api/articles` and `ArticleTable`; it sends no `sort`, and `ArticleTable` renders sort state only in list mode.
