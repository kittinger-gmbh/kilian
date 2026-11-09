# UI Contract: List Sorting

**Feature**: [spec.md](../spec.md) | **API**: [query-parameters.md](./query-parameters.md)

Extends [004](../../004-article-management/contracts/ui-routes.md) and [007](../../007-inventur/contracts/ui-routes.md) and follows
[design-guidelines.md](../../../.specify/memory/design-guidelines.md); the sort button pattern is added to the guidelines
(1.13.0) in the implementing PR. German wording below is binding; keys are indicative (`sort.*`).

## Routes and address

No new route. Two query parameters join the existing ones:

| Page | Route | Sort keys | Existing parameters |
|---|---|---|---|
| Artikelliste | `/artikel` (list) | `name`, `vendor`, `category`, `sellingPrice`, `stock` | `q`, `name`, `vendorId`, `categoryId`, `sellingPriceFrom/To`, `stock`, `inactive`, `page` |
| Auswertung | `/inventur/:id/auswertung` | `article`, `vendor`, `factor`, `value`, `stock`, `counted`, `difference` | `view`, filters, `page` |

- `dir` is `asc` or `desc`; it is written only together with `sort`. The default order writes neither.
- Unknown `sort`/`dir` in the address are dropped silently; the default order shows.
- Changing the sort sets `page` to 1 and keeps all filters, the evaluation's `view` and the "Deaktivierte anzeigen" switch.
- The sort is not cleared by "Filter zurücksetzen" (the sort is not a filter).

## Price filter (article list, `RangeFilter`)

- In the filter row the price range is one text-field-like button: "{von} – {bis}", "ab {von}", "bis {bis}", or "VK" (muted) while empty.
  A click opens a popover under it with the inputs "Filter VK von" and "Filter VK bis" (focus on the first); Escape, Enter, a second
  click, a click outside and leaving with Tab close it. Typing is applied after the usual debounce; the address keys stay
  `sellingPriceFrom` and `sellingPriceTo`.
- A range typed the wrong way round (von above bis) is swapped: the list is filtered from the smaller to the larger value, and the
  two inputs are put in order when the popover closes. The same holds for the ranges of the evaluation.
- On phones the two inputs stay stacked with visible labels "VK von" and "VK bis" (no popover).
- The advanced search form is unchanged (two labelled fields).

## Sort button (`SortButton`)

- Position: in the same row as its filter control, directly after the control (a from/to pair has one button beside both fields in the evaluation's table row, beside the one price field in the article list, and after the "bis" field when stacked on phones), in the
  table filter row and in the stacked phone layout. Never above or below the field.
- Look: icon-only, 1 px muted border like the other icon buttons; 32 x 32 px with a 20 px icon in a table's filter row, 44 x 44 px with a 24 px icon in the stacked phone layout (R9); the active state uses the
  rust accent for icon and border. Icons: up-down (off), arrow up (ascending), arrow down (descending); the state is not shown by
  colour alone.
- Cycle: off → ascending → descending → off. Another column's button starts ascending and the previous one returns to off.
- Keyboard: a button in the tab order after its field; Space/Enter activate; focus stays on the button after the list reloads.
- Busy: while the list loads, the button stays enabled (latest choice wins).

### Accessible names (German)

| State | `aria-label` and `title` |
|---|---|
| off | "Nach {Spalte} aufsteigend sortieren" |
| ascending | "Nach {Spalte} absteigend sortieren" |
| descending | "Sortierung nach {Spalte} aufheben" |

`{Spalte}`: Name, Lieferant, Kategorie, VK brutto, Bestand (articles); Artikel, Lieferant, Wert, Bestand, Gezählt,
Differenz (evaluation; the column Kalkulation is dropped). The `<th>` of the active column carries `aria-sort="ascending"` or `"descending"`; the others none.
On phones, the card layout has no `<th>`; the state is conveyed by the button label alone.

### Status message

After a change the existing count line is not changed. The live region of the count line (already polite) additionally announces
"Sortiert nach {Spalte}, aufsteigend." / "…, absteigend." / "Sortierung aufgehoben." once the list has reloaded.

## Per page

- **Artikelliste**: filter row cells for Name (search field), Lieferant, Kategorie, VK brutto (from/to), Bestand (quick filter)
  each get a button. Not sortable: Hersteller-Nr. and "Aktionen" (no filter). The advanced search table is unchanged.
- **Auswertung**: cells for Artikel, Lieferant, Wert (the basis select), Bestand, Gezählt and Differenz; Bestand, Gezählt and
  Differenz are range filters (one field with a von/bis popover, as the price filter) with one sort button beside the field. The
  column Kalkulation, with its filter and sort, is gone from the table. The three-way toggle stays above the table and keeps the sort.
