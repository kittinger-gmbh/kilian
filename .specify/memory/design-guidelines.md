<!--
Design Guidelines for Kilian (UI): the pattern reference of the design system. Binding via the
constitution, section "UI Design Guidelines". Every statement describes the implemented code; the
reference implementation is the vendor management page (feature 002). Change this file in the same
pull request as the code it describes.
-->

# Kilian Design Guidelines

**Version**: 1.15.0 | **Established**: 2026-10-28 | **Last Amended**: 2026-11-16

**Design system**: this file is the third layer of the design system in
[`design-system/`](design-system/). [`kittinger.md`](design-system/kittinger.md) (company layer) and
[`kilian.md`](design-system/kilian.md) (product layer) set the rules and take precedence, in that
order; this file describes how each page and component is built today. Where the code described here
does not yet meet the design system, the gap is listed in `kilian.md`, section 9, and this file is
brought in line together with the code.

**Changelog**: 1.15.0 (2026-11-16) makes this file the pattern reference of the design system (`design-system/kittinger.md`, `design-system/kilian.md`); no pattern changes. 1.14.0 (2026-11-14) adds section 3p "Kassa" for the touch layout of the point-of-sale screens of feature 010 (target sizes, two-column and stacked layout with a sticky action bar, `NumberPad`, scan field, register tiles, basket lines, denomination grid) and reuses `ConfirmDialog` for all its confirmations. 1.13.0 (2026-11-09) uses the range filter for Bestand, Gezählt and Differenz of the evaluation and drops its Kalkulation column (section 3m); a reversed range (von above bis) is swapped, so the filter still works, and put in order when the popover closes (section 3d); makes the price filter of the article list one field with a von/bis popover (`RangeFilter`, section 3d); moves the sum of the counts of a valuation group back into the article row of the evaluation, in semibold, and drops the sum row (section 3m); adds the sort button of feature 008 (section 3o): one button beside every column filter of the article list and the inventory evaluation, three states, `aria-sort` on the header, 32 px in the table's filter row (a named deviation from the 44 px rule) and 44 px in the stacked phone layout; the controls of a table's filter row are 36 px high (section 3d); the filter columns of both tables are wider (section 3d, 3m); the arrows icons `SortOffIcon`, `SortAscIcon`, `SortDescIcon` (section 6). 1.12.0 (2026-11-08) removes the "Gesamtwert" column from both inventory tables and adds the EAN cell as
the second column (section 3l); the evaluation table groups an article counted at several valuations into an article
row, one sub-row per valuation and a bold sum row (section 3m). 1.11.0 (2026-11-07) puts the camera button on every EAN field: the EAN list field of the article form, the EAN field of the extended search (also in the inventory search dialog) and the search field "Name oder EAN" of the article list (section 3n); the camera frame now shows the owner's outcome, green for a found or counted article, red for an unknown or refused code, neutral while a queued scan waits for its answer (section 3n). 1.10.1 (2026-11-07) adds the amount cell with a pill (section 3l, 3m): the basis or "angepasst" label is a pill at the left of a numeric cell, the amount stays right-aligned, and both inventory tables get a "Gesamtwert" column; it removes the clipboard-check icon (header sections carry no icon), gives closed and booked runs an eye link "{Inventur} ansehen" instead of the pencil and makes "Differenzen ausbuchen" an outline rust button like "Inventur schließen" and "Wieder öffnen". 1.10.0 (2026-11-07) adds the inventory parts of feature 007: the capture page with the scan field, Automatikmodus, the feedback of scans and the entries table (section 3l); the evaluation table with its column filter row, the `SegmentedControl` view switch and the value summary (section 3m); the camera scanner with its button, full-screen view and modes (section 3n); the count, no-match, advanced search, reopen and booking dialogs (section 5); the icons clipboard-check, camera and sun (section 6); the status bar stacking order above the camera dialog (section 4); the reuse and reference notes for the inventory and camera folders (section 9). 1.9.0 (2026-11-03) adds the label printing of feature 007 (US1–US3): the print action and the muted hint "Für Etiketten wird eine EAN benötigt." on details pages, with the header action (section 3a); the main EAN of an article (radio group in the form, the badge "Haupt-EAN", main EAN listed first, section 3f); the two print buttons per delivery line with the hint "Keine EAN – keine Etiketten möglich." and the bulk action "Alle Etiketten drucken" on the finalized delivery page (section 3h); the quantity and bulk print dialogs (section 5); the icons `printer` and `printerStack` (section 6). 1.8.0 (2026-11-01) follows the review of feature 005 (change plan C1–C10): the admin tile count line is "{n} aktiv" for every n (section 3c); the shell is fixed from 768 px, header and sidebar stay and only `main` scrolls (section 3j); the details page arranges its data in labelled groups in a responsive grid (section 3a) and offers the collapsible section pattern (`Collapsible`, section 3k), used for "Lagerbewegungen" and "Verlauf" of the article details; a status badge stands next to the title of movement pages (section 3h); articles and movements show no numbers: the manufacturer number replaces the article number in the form, list, search and lookup preview, movements are named "{Typ} vom {Datum}, {Uhrzeit}" (sections 3d, 3e, 3f, 3h, 5); the lookup dialogs of a delivery (EAN miss, two create buttons, section 5). 1.7.0 (2026-11-01) disables "Abschließen" in the movement editor while the draft has a problem and names the first problem in a hint under the button (section 3h). 1.6.0 (2026-11-01) adds the stockkeeping parts of feature 005: the start page tiles built from `IndexTile` (section 3c), the movement editor (section 3h: header row, lookup field, lines table with count inputs, per-line messages, sticky action bar with the autosave status), the dialog variants of section 5 (lookup preview, decimal confirmation, finalize summary, stock refusal, create-article prompt), the stock quantity format (section 2), the seven icons of the stock tiles and fields (section 6), the `--status-bar-offset` custom property of `StatusBar` (section 4), the `cancelLabel` prop of `ConfirmDialog` (section 5) and the `eventLabel` option of `HistoryList` (section 5a). Section 6 now names the file the icons live in (`components/Icons.tsx`, moved in 1.3.0). 1.5.0 (2026-10-31) adds the server-paged list (section 3d: count line, pagination, address state, filter toolbar and its phone disclosure, the second request for deactivated articles), the article form page (section 3e), the EAN list field (section 3f), the active article count column (section 3g), the euro format (section 2), the `filters` slot and `addHref` of `ListToolbar` (section 3), and the amber inline price warning (section 1.2). Section 2 radii now match the code (0.25 rem for dialog and form-page fields and their buttons). 1.4.0 (2026-10-29) adds the admin index tiles (section 3c) and the phone menu with sub-entries under the active section (section 3c). 1.3.0 (2026-10-28) adds the tree list (section 3b, category tree), the "Zurück" back link (`BackLink`, section 3a), related-item links on details pages (`RelatedLinks`, section 3a), and moves the shared components to `frontend/src/components/` (section 9, reference files). 1.2.0 (2026-10-28) removes the created/last-changed lines from the edit dialog (they are shown on the details page only) and the heading of the details page's stamps block: it is a labelled group between two 1 px lines (section 3a, section 5). 1.1.0 (2026-10-28) adds the details page pattern (section 3a: header with actions, section order, no duplicate name), the history entry layout (section 5a), name links in lists, and removes the history from the edit dialog. 1.0.0 (2026-10-28) initial version.

**Reference implementation**: the "Lieferanten" page, `frontend/src/sections/admin/vendors/`.
**Source of truth for colours**: `frontend/src/styles/tokens.css` (the only place hex/rgb values for
the palette are defined; components use `var(--color-...)`).

Keywords MUST, SHOULD, MUST NOT follow the constitution. There is no dark theme yet; do not add
one piecemeal.

## 1. Colour palette

### 1.1 Tokens

Contrast values are measured (WCAG 2.1 relative luminance) against the surface the colour sits on.

| Token                     | Value (hex)                | Role                                                                                                                                         |
| ------------------------- | -------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------- |
| `--color-bg`              | rgb(248,246,245) `#F8F6F5` | Page and header background                                                                                                                   |
| `--color-surface-sidebar` | rgb(238,233,229) `#EEE9E5` | Sidebar background                                                                                                                           |
| `--color-border`          | rgb(215,207,201) `#D7CFC9` | Separators, table lines (decorative only, never the sole cue)                                                                                |
| `--color-text`            | rgb(46,29,20) `#2E1D14`    | Body text; 14.97 : 1 on `--color-bg`                                                                                                         |
| `--color-text-muted`      | rgb(107,88,78) `#6B584E`   | Secondary text, table headers, input borders; 6.23 : 1                                                                                       |
| `--color-brand`           | rgb(150,68,27) `#96441B`   | **Accent rust**: active Admin tab, logo colour family, links, focus ring, switch "on", outline buttons, deactivate; 6.20 : 1 on `--color-bg` |
| `--color-brand-hover`     | rgb(122,55,22) `#7A3716`   | Hover/pressed filled rust buttons; white on it 8.80 : 1                                                                                      |
| `--color-on-brand`        | rgb(255,255,255) `#FFFFFF` | Text/icon on filled rust, green and red buttons; 6.69 : 1 on rust                                                                            |
| `--color-info`            | rgb(30,84,160) `#1E54A0`   | Info, edit actions (blue); 6.89 : 1                                                                                                          |
| `--color-success`         | rgb(46,107,62) `#2E6B3E`   | Success, add, reactivate (green); 5.93 : 1 on the page, white on it 6.39 : 1                                                                 |
| `--color-success-hover`   | rgb(34,84,48) `#225430`    | Hover/pressed filled green button; white on it 8.83 : 1                                                                                      |
| `--color-warning`         | rgb(138,90,0) `#8A5A00`    | Warning, conflict (amber); 5.50 : 1                                                                                                          |
| `--color-danger`          | rgb(178,34,34) `#B22222`   | Errors, delete (red); 6.20 : 1                                                                                                               |

Tints (backgrounds for hover states and message bars; body text on each >= 13.1 : 1, the matching
tone colour >= 5.0 : 1):

| Token                | Value (hex)                | Used for                                                           |
| -------------------- | -------------------------- | ------------------------------------------------------------------ |
| `--color-row-alt`    | rgb(240,236,233) `#F0ECE9` | Zebra rows (every second row); text 13.73 : 1, muted text 5.71 : 1 |
| `--color-brand-bg`   | rgb(250,232,222) `#FAE8DE` | Hover tint of rust (deactivate) buttons; rust on it 5.63 : 1       |
| `--color-info-bg`    | rgb(226,236,250) `#E2ECFA` | Hover tint of edit buttons; info on it 6.22 : 1                    |
| `--color-success-bg` | rgb(228,242,231) `#E4F2E7` | Hover tint of reactivate; success message bar; 5.52 : 1            |
| `--color-warning-bg` | rgb(255,240,208) `#FFF0D0` | Warning/conflict message bar; 5.26 : 1                             |
| `--color-danger-bg`  | rgb(252,232,230) `#FCE8E6` | Hover tint of delete; error message bar; 5.67 : 1                  |

Rules:

- New colours MUST be added to `tokens.css` as a token with its measured contrast in the comment;
  components MUST NOT contain literal colours except neutral overlays (shadow and backdrop use the
  text colour with alpha, `rgb(46 29 20 / x)`).
- The accent rust is exactly `--color-brand`. A near-miss shade (for example the amber
  `--color-warning`) MUST NOT be used where the accent is meant.

### 1.2 Semantic mapping

| Meaning                                             | Colour                          | Where                                                                                        |
| --------------------------------------------------- | ------------------------------- | -------------------------------------------------------------------------------------------- |
| Edit (non-destructive change)                       | blue `--color-info`             | Row edit button                                                                              |
| Deactivate (reversible, takes something out of use) | rust `--color-brand`            | Row deactivate button, its dialog confirm button                                             |
| Reactivate                                          | green `--color-success`         | Row reactivate button, its dialog confirm button                                             |
| Add / create (primary page action)                  | green `--color-success`, filled | Add icon button in the toolbar                                                               |
| Success feedback                                    | green                           | Status bar                                                                                   |
| Delete, errors                                      | red `--color-danger`            | Row delete button, delete confirm button, error messages, invalid fields                     |
| Warning, conflict ("changed in the meantime")       | amber `--color-warning`         | Warning status bar; inline price warning of the article form (3e); never on an action button |
| Navigation state, focus, links, switch on           | rust `--color-brand`            | Active tab/link, focus ring, switch                                                          |
| Dialog primary action "Speichern"                   | filled rust                     | Form dialog                                                                                  |

Amber is kept for the status bar tone: it reads as a warning, and since deactivate is rust, a
second amber control would again sit next to the accent and look like a near miss. The one other amber text is the inline price warning of the article form (3e): it is
information with an icon and text, never an error, and it never sets `aria-invalid`.

### 1.3 Contrast and colour use

- WCAG 2.1 AA: text >= 4.5 : 1, large text and UI components/icons >= 3 : 1; all tokens above
  meet >= 4.5 : 1 on the surface they are used on. A test (`tests/unit/vendors/colourTokens.test.ts`)
  guards the green and rust pairs.
- Colour is never the only cue: every coloured control also has an icon shape and an accessible
  name (`aria-label`), every status has text ("Deaktiviert"), every message has an icon and text.
  Reactivate (counter-clockwise arrow) and deactivate (pause) are told apart by icon and name,
  not by colour.
- Focus ring: `:focus-visible { outline: 2px solid var(--color-brand); outline-offset: 2px }`
  (global.css); MUST NOT be removed. `prefers-reduced-motion` disables animations and transitions
  globally.

## 2. Typography and spacing

- Font: system stack `system-ui, -apple-system, "Segoe UI", sans-serif`; no web fonts.
- Sizes: body 1rem (browser default); page title `h1` browser default; dialog titles `h2` at
  1.25rem; hints, errors, badges and metadata 0.875rem; table header weight 600; vendor name weight
  600; numbers use `font-variant-numeric: tabular-nums`.
- Euro amounts use `formatEuro` (`frontend/src/sections/articles/formatEuro.ts`):
  `Intl.NumberFormat("de-DE", { style: "currency", currency: "EUR" })`, so 9.9 is shown as "9,90 €" with
  a no-break space before the €. In tables the amount is right-aligned with `tabular-nums`; the same
  format is used in hints (the price suggestion), the history (section 5a) and the details page. Price
  inputs take a comma or a point as decimal separator, at most two decimals (`parseDecimal`,
  `components/decimal.ts`); no thousands separator is accepted in input.
- Stock quantities use `formatQuantity` (`frontend/src/sections/stock/formatQuantity.ts`):
  `Intl.NumberFormat("de-DE", { maximumFractionDigits: 3 })`, so 2.5 is shown as "2,5" and 1234.125 as
  "1.234,125". A stock change carries its sign (`formatSignedQuantity`): "+3", and "−2" with a true minus
  (U+2212). Count inputs take a comma or a point with at most three decimals (`parseQuantity`); a count
  with decimals is confirmed first (section 5). Quantities are right-aligned with `tabular-nums`.
- Spacing is in rem on a 0.25 rem grid: page padding 1rem (`.main`), gaps 0.5/0.75/1rem, table
  cells 0.625rem x 0.75rem, dialog padding 1.25rem, form field gap 0.25rem.
- Radii: 0.5rem for icon buttons, list toolbar and filter inputs, pagination buttons, status bar and
  dialogs; 0.25rem for dialog and form-page fields and their buttons, the EAN field and its buttons, and
  text buttons in dialogs; 6px for phone cards; 999px for badges and the switch.
- Touch targets: interactive controls on list pages are at least 44 x 44 px (2.75rem). The one exception is the sort button in the
  filter row of a table (32 x 32 px, section 3o).
- Text wraps rather than overflows (`overflow-wrap: anywhere` in table cells); page and `html`
  never scroll horizontally (360 px minimum width).

## 3. List page layout (reference: "Lieferanten")

Structure of `VendorsPage`:

1. `<h1>` page title (`vendors.title`).
2. Toolbar row (`.listToolbar`, flex, wrapping, `justify-content: space-between`), directly above
   the table: search field on the left (`<input type="search">`, visually hidden label, placeholder,
   `flex: 1 1 14rem`, max 24rem, min-height 2.75rem), then the switch, then the add button.
   The row has `padding-inline-end: 0.75rem` (1px more on phones) so the add button's right edge is
   level with the row action buttons below it.
   `ListToolbar` (1.5.0) has two optional extensions. `filters` is a slot rendered between the search
   field and the switch (the quick filters of section 3d). `addHref` turns the add button into a link to
   a page (same look, `aria-label` = `title`); the article list uses it, because its add opens the form
   page (3e), not a dialog, so no focus has to return to the button. Without `addHref` the add button is
   a button as described above. `extraButtons` (between switch and add) carries the reset button of 3d.
3. Table (`VendorList`), then a visually hidden polite live region announcing the result count while
   a search term is set. A server-paged list (3d) shows its count as a visible status line instead.
4. Status bar fixed at the bottom (section 4); the page has `padding-bottom: 6rem` so the bar never
   hides the last row.

Table:

- Columns: Name (flexible width, left), numeric column (8rem, right-aligned,
  `tabular-nums`, German number format via `Intl.NumberFormat("de-DE")`), "Aktionen" (13rem,
  right-aligned). `table-layout: fixed` so toggling a view filter never shifts the layout.
- The status is an inline badge next to the name (text, 1px muted border, pill, 0.875rem); there is
  NO separate status column, so columns are identical with and without hidden rows.
- The name is a link to the details page (section 3a), bold, rust, underlined.
- Sorted by the server (by name, ignoring case); rows are banded with `--color-row-alt` on every
  second row; 1px `--color-border` between rows.

Row actions:

- Icon-only buttons, 44 x 44 px, 24 px inline SVG icon, 1px current-colour border, 0.5rem radius,
  transparent background, tone colour as text/border, tone tint on hover/active, `aria-label` that
  names the object ("{name} bearbeiten") and the same text as `title` tooltip.
  Component: `RowActionButton` with tones `info`, `accent`, `success`, `danger`.
- Order: edit, deactivate/reactivate, delete; gap 0.5rem, right-aligned, wrap on narrow cards.
- Buttons only open dialogs or forms; the change happens on confirm (section 5).

Add button: 44 x 44 px, filled `--color-success` with white plus icon (6.39 : 1), hover
`--color-success-hover`, `aria-label` and `title` `vendors.add`. Focus returns to it when the add
dialog closes.

Switch for boolean view filters ("Deaktivierte anzeigen"): native `<input type="checkbox"
role="switch">` drawn as track and thumb (3rem x 1.75rem; off: muted border, on: rust fill with
white thumb); keyboard Space; always off on every visit, component state only, nothing persisted.

Search: client-side name filtering (case-insensitive, `toLocaleLowerCase("de")`, substring) while
the data set is small (the full list is loaded once); it works together with the switch and is not
remembered. For large data sets this MUST be revisited (server-side) in the plan; the article list is server-paged
(section 3d).

States (each is a plain paragraph, German text):

- Loading: "Wird geladen …".
- Error: message plus a retry button (network failure vs unexpected error with trace id).
- Empty (no records): `vendors.empty`.
- No search results: `vendors.noResults`.
- Only hidden records, switch off: `vendors.onlyInactive`.

Responsive (breakpoint `max-width: 767.98px`, same as the shell's phone breakpoint; minimum width
360 px, no horizontal scroll): the table becomes cards (`display: block` rows, header visually
hidden, 1px border, 6px radius, 0.75rem gap, banding kept via alternating backgrounds); numeric
cells get an inline label from `data-label`; the actions sit right-aligned at the card's end; the
search takes the whole first line, switch and add button share the second line (add right-aligned).

## 3a. Details page (reference: "Lieferant" details, `VendorDetailsPage`)

Page for one record, reached through the name link in the list (the name is a router link: rust,
underlined, bold, thicker underline on hover, standard focus ring, accessible name = record name).
Section order, top to bottom:

1. Back link (`BackLink`, text "Zurück"): rust, underlined, 44 px high, decorative arrow. It returns to
   the previous page: if the page was reached inside the app (`location.key !== "default"`) it calls
   `navigate(-1)`; otherwise (bookmark, reload, new tab) it navigates to the list of that kind, so browser
   back and forward behave the same. The same component is used on all details pages (vendors included,
   which previously said "Zurück zu Lieferanten").
2. Header: `<h1>` with the record name and the text badge when deactivated (separated by a space); the
   same colour-coded `RowActionButton`s as the list row (edit, deactivate/reactivate, delete) at the
   right, wrapping below the title on phones. The actions reuse the list's dialogs and messages; a
   delete returns to the list, which shows the status message once (router state). 412 -> conflict
   message and re-read; 404 -> back to the list with the "gone" message.
   Print action (feature 006, `labels.print` only): a `RowActionButton` with the printer icon, tone info, label
   "Etiketten drucken für „{name}“", placed before the edit action. It opens the quantity dialog (section 5) with
   the prefill 1. Without a main EAN it is disabled (`disabledReason`), and the muted hint (0.875 rem,
   `--color-text-muted`) "Für Etiketten wird eine EAN benötigt." shows as text under the action row, linked by
   `aria-describedby` from the button.
3. Data block: semantic `<dl>` as a grid, each term above its value (term muted 0.875rem semibold),
   two columns from 768 px, one column below, max width 48 rem, no border of its own. A record with many
   facts (the article) splits the block into labelled groups instead: a responsive grid of `section`s, one
   column below 768 px, two from 768 px, three from 1200 px (max width 72 rem), each with a short group
   title (`h2`, 1 rem semibold) over its own `<dl>`
   (the article: "Artikel", "Preise", "EANs"). The group titles are the only headings of the block.
   The record name is NOT repeated here (the `h1` is the name); the document title and the back link
   must not repeat it visibly either.
4. Meta block: no visible heading; a `role="group"` with `aria-label` "Angelegt und zuletzt geändert"
   (the removed heading text) and a `<dl>` of who/when, between two 1px `--color-border` lines (top
   and bottom). These lines are the only separators between the data block, this block and the
   history, so there is exactly one line on each side.
5. Related data as a `<section>` with an `h2` (for example the history, section 5a). Long or rarely needed related
   data is a collapsible section (section 3k), collapsed on opening: the article details collapse "Verlauf" and
   "Lagerbewegungen"; the vendor and other details pages keep the expanded history. Lists of
   related items use `RelatedLinks`: a list of item links (rust, underlined, standard focus ring), each
   with its status badge as text (section 3, "Deaktiviert"); an empty list shows the text "Keine.".
   Related items are never shown as a separate table.
6. States as plain paragraphs: loading ("Wird geladen …"), gone (`role="alert"`, with the back link),
   error with "Erneut versuchen". `StatusBar` present; 6 rem bottom space.
7. Document title "{record name} – KILIAN" once loaded (fallback from the route handle); the section
   tab and sidebar link stay current.
8. Tests: component tests incl. forbidden/no request, 404, error + retry, every action, axe;
   Playwright at 360 and 1280 px with axe and the overflow check.

## 3b. Tree list (reference: "Kategorien" list)

A two-level list (parents with subcategories) uses the same `<table>`, toolbar, banding, states and
responsive cards as section 3. The tree is a table with disclosure buttons, not an ARIA `treegrid`.

- Each subcategory row follows its parent and is indented by 1.5 rem on desktop; on cards it is indented
  by 1 rem and has a 3 px `--color-border` left border. Subcategory rows carry the parent's id in
  `data-parent`. The subcategory's name shows only its own name; its accessible name includes the
  parent (visually hidden text).
- Top-level rows are sorted by name; each parent is followed by its subcategories, sorted by name.
- Parent rows start with a row toggle: 44 × 44 px icon button (chevron down when expanded, chevron right
  when collapsed), `aria-expanded`, `aria-controls` listing the ids of its child rows, `aria-label` and
  `title` "{name} einklappen" / "{name} ausklappen". Leaf top-level rows reserve the same width so the
  names align.
- Top-level rows have four row actions (edit, add subcategory, deactivate/reactivate, delete), so the
  "Aktionen" column is 14rem instead of 13rem to keep them on one line on desktop.
- A collapsed parent shows the muted text "{n} Unterkategorien ausgeblendet" after its name.
- Parent rows show the text badge "Nicht für Artikel wählbar" (text, never colour alone), because the
  parent cannot be chosen for articles.
- The toolbar, between the switch and the add button, has two icon buttons, 44 × 44 px, neutral tone,
  `aria-label` = `title`: "Alle einklappen" (chevrons pointing together) and "Alle ausklappen" (chevrons
  pointing apart). They act on all parents currently visible.
- The collapsed state is component state only (a set of collapsed ids): all parents are expanded on
  every visit; nothing is persisted.
- While a search term is set, parents of matching subcategories are shown expanded regardless of the
  collapsed state; a matching parent shows all its visible subcategories.
- Deactivated parents hide their whole family when the switch is off (section 3).
- Status confirmations for a family name every affected item (the deactivated parent and its active
  subcategories) in one sentence; the sentence and the success message are German texts from `de.ts`.
- Icons for the toggles and the collapse/expand-all buttons are inline SVG components (section 6).

## 3c. Section index tiles and phone menu (reference: `AdminPage`)

- The index page of a section (`/admin`) shows one tile per maintenance page the user may open, in the
  order of the sidebar links (`sections.ts`). A tile is a `Link` (not a button): 1 rem padding, 1 px
  `--color-border`, 0.5 rem radius, minimum height 7.5 rem; hover uses `--color-brand-bg` with a rust
  border; standard focus ring. Grid: `repeat(auto-fill, minmax(14rem, 1fr))` with 1 rem gap; one column
  on the phone, so the tiles replace opening the menu there.
- Content, top to bottom: a 32 px icon in `--color-brand` (decorative), the page name (1.125 rem, bold),
  and a muted count line "{n} aktiv" for every n ("0 aktiv", "1 aktiv", "12 aktiv"), the same for all tiles
  (Lieferanten, Steuersätze, Erlöskonten, Kategorien, Lagerorte, Bewegungsgründe). The
  count line keeps its height while loading; if the list cannot be read the tile simply has no count.
- Counts come from the existing list endpoints (items with `isActive`); the tile never blocks the page.
- Phone menu (burger): the top level lists the sections; the links of the current section appear
  indented below it as sub-entries (`SectionLinks` with `nested`). The desktop sidebar is unchanged and
  absent on the phone.

The stock entries of the start page (feature 005) use the same tiles (`StartPage.tsx`, `IndexTile`): "Lieferung
erfassen", "Umlagern", "Korrektur" (count line: the text of the tile, muted when no active location exists:
"Noch kein Lagerort angelegt") and "Lagerbewegungen" (count line: "{n} offen", "1 offen" or "Keine offenen", from the
open-count endpoint). The admin tiles "Lagerorte" and "Bewegungsgründe" (`AdminPage.tsx`) are `IndexTile`s as well.
`IndexTile` takes a `muted` flag for a note instead of a count; it reads the same, only the colour differs.

## 3d. Server-paged list (reference: "Artikelliste", `ArticleListPage`)

Used when the data set is too large to load once. The article list (`/artikelverwaltung/artikel`,
feature 004) keeps the structure of section 3 (`h1`, toolbar, table, status bar, banding, fixed columns,
cards below 768 px) and adds the following. Its code is `useArticleList.ts` (state, requests), `articleQuery.ts`
(address and API parameters), `ArticleFilters.tsx`, `Pagination.tsx`, `ArticleTable.tsx` and `ArticleListPage.tsx`.

- **Address state.** The criteria and the page live in the query string: `q`, `name`, `vendorId`,
  `categoryId`, `sellingPriceFrom`, `sellingPriceTo`, `inactive=1` (switch on) and `page` (left out on page 1).
  Unknown or invalid values are dropped when the address is read; a reversed price range is dropped as a
  whole. Every change of the address replaces the current history entry, including typing and paging, so
  Back leaves the list instead of walking through its states. A change of a criterion or of the switch
  returns to page 1. A details page opened from the list comes back to the list with its criteria.
- **Typing.** The text fields (search, Name, VK von, VK bis) are drafts in component state. The address is
  written 300 ms after the last change (debounce). The quick filter selects and the switch apply at once
  and carry the pending text with them. An address change the page did not write (back, forward, a link)
  replaces the drafts. Text that does not parse as a price counts as not set.
- **Requests.** Each new query starts one request. A request that is replaced is aborted
  (`AbortController`), and a late answer for it is ignored. While the next answer is on its way the previous
  rows stay, the table is `aria-busy="true"`, and no spinner is shown.
- **Count line.** A `p role="status"` (polite, visible, `tabIndex="-1"`) above the table, texts
  `articles.count.*`: "38 von 120 Artikeln" when the criteria limit the list, "120 Artikel" when they do
  not, "1 Artikel" for one. With more than one page " · Seite 2 von 5" is appended. The line is absent when
  no article exists (the empty state replaces it). It replaces the hidden live region of section 3.
- **Pagination.** `Pagination` is a `nav` labelled "Seitennavigation" with the buttons "Zurück" and
  "Weiter", disabled on the first and the last page (muted outline at 0.5 opacity). Page numbers show the
  first page, the last page, the current page and its neighbours; a gap is "…" (a plain item, not
  focusable), and a gap that would hide exactly one page shows that page instead. The current page has
  `aria-current="page"` and is filled rust. All buttons are 44 × 44 px; the bar wraps on narrow widths; it is
  hidden when there is one page.
- **Focus on paging.** A page change sets a flag; when the new page has arrived the count line takes focus
  and is scrolled to the top of the viewport (`block: "start"`). The new count and "Seite x von y" are read
  out, and focus is not left on a button that may no longer exist.
- **Column filters (filter row).** From 768 px every column filter stands directly at its column: a
  second `<tr class="filterRow">` in the `<thead>` with one `<td>` per column (empty where a column has no
  filter), so each control has its column's width (cell padding 0.5 rem 0.75 rem, the control fills the
  cell). No visible labels: each control is named "Filter {Spalte}" (`aria-label`; `FilterSelect` and
  `FilterInput` in `components/FilterControls.tsx`). The controls of a filter row are 36 px high (2.25 rem,
  padding 0.25 rem 0.5 rem), tighter than the 44 px stacked controls of phones, to leave room for the sort
  button beside each of them (section 3o). Article list: Name (text), Lieferant (10.5 rem), Kategorie (11.5 rem),
  VK (9.5 rem; one field that shows the range, see "Range filter" below), Bestand (9.5 rem). Every master-data filter and every
  short fixed list uses the searchable dropdown (section 3i), so all selects look alike; vendors and
  categories, deactivated ones included, are read once (`useReferenceLists`) and read "{name}
  (deaktiviert)"; categories are sorted with the `de` collation. If they cannot be read, the dropdowns
  offer only "Alle ...". The table, with the filter row, is shown also when nothing matches (the
  no-match text stands below the header), so the filters never disappear. Filters that belong to no column
  (the movement list's Status) stay in the toolbar above the table.
- **Range filter** (`RangeFilter`, `components/RangeFilter.tsx`, feature 008). A from/to filter in a filter row is one field that looks like
  the text filters (36 px, muted border) and shows the range: "{von} – {bis}", "ab {von}", "bis {bis}", or the column name in muted
  text while no range is set ("VK"). A click opens a small popover under the field (fixed, 224 px, 1 px muted border, 0.5 rem radius,
  shadow like the dropdown popup, kept inside the viewport) with two labelled inputs "VK von" and "VK bis" (`Filter VK von`, `Filter VK
bis` as accessible names); the first input takes the focus. The popover has `role="dialog"` named "Filter VK"; the field has
  `aria-haspopup="dialog"`, `aria-expanded`, and the name "Filter VK, {range}". Escape and Enter close it and return the focus to the
  field; a second click on the field, a click outside and leaving it with Tab close it. Typing changes the field at once and is
  applied to the list after the usual debounce (section 3d, "Address state"). A range typed the wrong way round (von above bis)
  is swapped and filters as von to bis; when the popover closes the two inputs are put in order. On phones the two inputs are shown stacked with
  visible labels, no popover.
- **Reset.** "Filter zurücksetzen" (outline rust, 44 px high) clears the text fields, the selects, the
  prices, the search term and the switch, and goes back to page 1. It has one place whatever the list
  shows (results, no matches, one page or many): in the toolbar (`extraButtons`, between switch and add
  button) on desktop and as the last item of the phone panel; it is shown while a criterion is set. The
  no-match state has no second reset button.
- **Phone (below 768 px).** The filter row is not rendered (the header is hidden in the card layout); the
  search takes the first line. The quick filters sit behind a full-width
  button "Filter" with `aria-expanded` and `aria-controls` for the panel; with n quick filters set it reads
  "Filter (n)". The count covers Name, Lieferant, Kategorie, VK von and VK bis, not the search term or the
  switch. The panel is hidden while closed; its state is component state only, so it is closed on every
  visit.
- **Deactivated matches.** When the switch is off, no active article matches, and articles exist, a second
  request asks for all articles with the same criteria (page 1) and only reports whether any match. If so,
  the state reads "Nur deaktivierte Artikel entsprechen den Filtern." with the button "Deaktivierte anzeigen"
  (it sets the switch). Until that answer arrives the no-match text is replaced by "Wird geladen …"; if the
  request fails, the plain no-match state is shown. With the switch on, the no-match state is "Keine Artikel
  entsprechen den Filtern." with the reset button.
- **States.** Plain paragraphs as in section 3: loading "Wird geladen …"; error with "Erneut versuchen" (the
  network text, or the unexpected-error text with the trace id); no articles "Es gibt noch keine Artikel."
  with the link "Neuen Artikel anlegen" (only with `articles.edit`).
- **Table** (`ArticleTable`, mode `list`). Columns with `table-layout: fixed`: Name (flexible; link to the
  details page, bold rust, inline badge "Deaktiviert"), Lieferant (10.5 rem; when the article has a manufacturer number it is the muted second line
  "Hersteller-Nr. {number}" in smaller text, otherwise nothing; there is no column of its own and no article number
  column: at 1280 px the content is 62 rem wide, and a further column left the name a few rem), Kategorie (11.5 rem from 768 px),
  VK brutto (9.5 rem, right-aligned, `tabular-nums`, `formatEuro`, section 2, the VK filters stacked),
  Bestand (9.5 rem; each filter column is 2.25 rem wider since feature 008 for its sort button), Aktionen (11 rem with the delete action, three 2.75 rem buttons; 7.5 rem for Users without it; the
  header never wraps, `white-space: nowrap`). The name takes the rest (about 10 rem for Users with the print action at 1280 px) and wraps
  (`overflow-wrap: anywhere`, no truncation). In the search result the number columns are 7 rem, Status 7 rem. A deactivated vendor or category is followed by the muted text
  "(deaktiviert)". Below 768 px the rows are cards with `data-label` for Lieferant, Kategorie and VK brutto.
- **Row actions** (`ArticleActionButtons`, section 3 pattern): the cell is a plain table cell and links and
  buttons alike sit on `vertical-align: middle`, so the icons line up within and across rows; edit is a link to the edit page with
  `data-tone="info"`; deactivate and reactivate are accent and success buttons; delete is a danger button for
  Admins. Each opens a `ConfirmDialog` (section 5). The list is read again after a change, so the row leaves
  the list when it was deleted or deactivated.
- **Add button**: `ListToolbar` with `addHref` to `/artikelverwaltung/artikel/neu`, only with `articles.edit`.
- **Advanced search** (`/artikelverwaltung/suche`) uses the same table (mode `search`: adds the EK netto and
  Status columns, no row actions; the form has the field "Herstellerartikelnummer" after "Name enthält"), the same count pattern ("Kein Artikel gefunden." for 0, "1 Artikel
  gefunden", "{n} Artikel gefunden") and `Pagination`. After "Suchen" the result heading takes focus.

## 3i. Searchable dropdown (`SearchableSelect`)

The one dropdown for master-data choices (vendor, category, location, reason, Von/Nach) and for the short
lists next to them in filters. It replaces the native `<select>` there; new forms use it for master data too
(article form, movement headers, category and proceeds account dialogs; `invalid` marks the button `aria-invalid`,
a locked choice is `disabled`, the other side of a transfer is left out of its list).
Code: `frontend/src/components/SearchableSelect.tsx` / `.module.css`; filter wrappers in `FilterControls.tsx`.

- **Look.** A button like a text field (44 px, `0.5 rem` radius, 1 px muted border, chevron right, text cut
  with an ellipsis). The popup opens under the button (above it when there is no room), is at least 16 rem
  wide, never wider than the viewport minus 1 rem, and scrolls inside (max. 24 rem high). It is `position:
fixed` and follows scrolling and resizing, so a scrolling table or a dialog does not clip it. Options are
  44 px high; the active one has the light rust background, the chosen one is bold.
- **Search box.** The popup starts with a text field (focused on open) that filters the options by
  case-insensitive substring of the displayed text ("deaktiviert" included). Nothing found: one disabled
  option "Keine Treffer.". The "Alle ..." entry (`allLabel`, value `allValue`) is first and only shown while
  the search is empty. Groups (`groups`, like `<optgroup>`) have a muted bold header and are hidden when
  none of their options match. A deactivated entry (`isActive: false`) reads "{name} (deaktiviert)".
- **Keyboard (WAI-ARIA APG select-only combobox).** The button is `role="combobox"` with
  `aria-haspopup="listbox"`, `aria-expanded`, `aria-controls`. Arrow down/up, Enter or Space open it; a
  letter typed on the closed button opens it and starts the search. In the popup the search field keeps
  focus and points at the active option with `aria-activedescendant`: Arrow down/up move, Page up/down move
  by 10, Home/End jump to the first/last option while the search is empty, Enter chooses, Escape closes and
  returns focus to the button, Tab closes. Clicking elsewhere or moving focus away closes it.
- **Names.** `label` is required plain text (accessible name; the popup's search field is "{label}
  durchsuchen"). With a visible `<label>` (stacked layouts, forms) pass `labelledBy` and `id`; the button's
  name is then "{label} {current choice}". In a filter row the name is "Filter {Spalte}".

## 3e. Form page (reference: "Neuer Artikel", `ArticleFormPage`)

A form is a page instead of a dialog (section 5) when it needs its own address (`…/neu`, `…/:id/bearbeiten`,
bookmarkable and reloadable) or a variable-length list (the EAN list, 3f). The vendor and category forms stay
dialogs.

- Create and edit share `ArticleFormPage`. The `h1` is "Neuer Artikel" or "{name} bearbeiten". Edit starts
  with the back link "Zurück" (`BackLink`, fallback: the details page). Create has no back link. "Abbrechen"
  goes one step back when the page was reached inside the app, otherwise to the list.
- Layout: the section is a column with 1 rem gaps and 6 rem bottom space for the status bar; the form has
  `max-width: 40rem` and is full width below that.
- Fields: the same rules as the form dialog (section 5): visible bold label above each field, 0.25 rem gap,
  1 rem below each field, `noValidate` with own validation and German messages, errors as red 0.875 rem text
  below the input, `aria-invalid="true"` with a red border, `aria-describedby` pointing at the hint and the
  error, the first invalid field focused after submit. Inputs and selects: 1 px `--color-border`, 0.25 rem
  radius, `0.5rem 0.625rem` padding; disabled fields at 0.7 opacity.
- Field order: Lieferant (select, "Bitte wählen", active vendors; a deactivated vendor is offered only as the
  current value, "(deaktiviert)"), Kategorie (select, active leaf categories sorted by display name, same
  rule), Name (text, 200 characters), Herstellerartikelnummer (text, 50 characters, optional; a duplicate at the vendor
  is said at the field with the holder's name as link), EK netto, VK brutto, EANs (3f).
- EK netto and VK brutto are decimal text. Both are disabled until a vendor is chosen, with the hint "Bitte
  zuerst einen Lieferanten wählen." referenced by `aria-describedby`. The VK brutto field shows the price
  suggestion (EK × calculation factor) until the person types into it; the hint reads "Vorschlag: {price}
  (EK × Kalkulation {factor})" and a text button "Vorschlag übernehmen" appears when the field differs from
  the suggestion. A suggestion above the maximum price (99.999,99 €) is explained in a hint. A selling price
  below the buying price shows the amber warning line with an alert icon "Der VK liegt unter dem EK." (not an
  error, see section 1.2).
- Buttons: "Speichern" (filled rust; "Wird gespeichert …" and disabled while saving, repeated submits are
  ignored) and "Abbrechen" (outline rust). Both are 0.25 rem radius, 0.5 rem by 1 rem padding (dialog buttons,
  not the 44 px list controls).
- Save: create (`POST`) shows the status bar success "Artikel „{name}“ wurde angelegt.", keeps only vendor and
  category, and focuses "Name". Edit (`PUT` with `If-Match`) navigates to the details page with the success
  "Artikel „{name}“ wurde gespeichert." (router state). 412 shows the warning "Der Artikel wurde inzwischen
  geändert …" and reads the article again (the form is keyed by the ETag, so it starts with the new values).
  404 navigates to the list with the error "Der Artikel existiert nicht mehr.". A network or server failure keeps
  the form open with a `role="alert"` text above the buttons. Server field errors are shown at their field;
  EAN errors at the EAN field (3f).
- Reading the article shows the placeholder states of section 3a; a failed list of vendors or categories
  replaces the form with a `role="alert"` network text.
- The document title is "{name} bearbeiten – KILIAN" (edit) or "Neuer Artikel – KILIAN" (create).

## 3f. EAN list field (`EanListField`, in the form page)

- Label "EANs" (bold), then one row: input (`inputmode="numeric"`, placeholder "EAN eingeben oder scannen",
  flexible, at least 12 rem) and the outline button "Hinzufügen". Enter in the input adds the EAN and is
  prevented from submitting the form, so a scanner that ends with Enter works; the button adds the same way.
- Input rules, checked in this order: spaces and hyphens are removed and a 12-digit UPC-A gets a leading
  zero (`normalise`); then digits only, length 8, 12 or 13, GS1 check digit, not already in the list, at most
  20 EANs, at most one custom EAN. The first failure is shown at the field as a red `role="alert"` text, with
  `aria-invalid` and `aria-describedby` on the input. Any change of the list or of the typed text clears it.
- Focus: after a remove, focus returns to the input (also after removing the placeholder). After "Hinzufügen"
  or Enter focus stays where it was (the button or the input).
- Grouping: a `ul`, the main EAN first, then the others in the order they were added; a newly added EAN goes to the
  end. Each EAN is printed grouped as
  shown on the product (`formatForDisplay`): EAN-13 "4 006381 333931", EAN-8 "9638 5074", digits with
  `tabular-nums`. The custom EAN carries the badge "Eigene EAN" (text, 1 px border, muted text on
  `--color-row-alt`, 0.8125 rem, 0.25 rem radius).
- Main EAN (feature 006, the EAN printed on labels): the first EAN added to an empty list is main. With one EAN it
  carries the badge "Haupt-EAN" (same style as "Eigene EAN"; both badges may be shown) and no radio button. With two
  or more, a radio group `fieldset` with the legend "Haupt-EAN (für Etiketten)" (visually hidden, the list is the
  visual group); each row has a native radio before the digits, accessible name "{ean} als Haupt-EAN". The checked row
  also shows the badge, so the state is never only the radio. Arrow keys move within the group. Removing the main EAN
  makes the first remaining EAN (the earliest added) main, and a muted `role="status"` text under the list reads
  "Neue Haupt-EAN: {ean}." until the list changes again. The generated placeholder is never selectable: it is listed
  last without a radio and reads "wird Haupt-EAN" while it is the only EAN.
- Remove: a `RowActionButton` with tone danger (trash icon, 44 × 44 px) labelled "EAN {ean} entfernen" with
  the digits, for every EAN.
- "Eigene EAN erzeugen" (outline, under the list) is disabled while a custom EAN is listed or pending, with the
  hint "Der Artikel hat bereits eine eigene EAN." referenced by `aria-describedby`. A click adds a placeholder
  item "Eigene EAN wird beim Speichern vergeben" (italic, muted) with its own remove button ("Platzhalter für
  die eigene EAN entfernen"). No number is made on the client; the server assigns it on save.
- Empty list (and no placeholder): "Keine EANs." in muted text.
- Server refusals for the EAN field are shown in the same place and stay until the list changes. A 409 for an
  EAN already carried by another article shows the article name as a link to its details, inside the sentence
  "Die EAN {ean} gehört bereits zum Artikel „{name}“.". The details page shows the same list
  (grouped, with the badge), or "Keine.".

## 3g. Active article count (vendor and category lists)

- "Aktive Artikel" is a numeric column, 8 rem, right-aligned, `tabular-nums`, with German grouping
  (`toLocaleString("de-DE")`, for example "12.345"). On the vendor list it sits between "Kalkulation" and
  "Aktionen"; on the category tree between "Erlöskonto" and "Aktionen".
- The count is the number of active articles only; deactivated articles are not counted. A parent category row
  shows the sum of its subcategories. The details pages show the same figure as the data item "Aktive Artikel".
- Below 768 px the cell is a card row with its label from `data-label`, as for every numeric cell (section 3).

## 3h. Movement editor (reference: `MovementEditorPage`, feature 005)

Used by the entry pages of the three movement types (`/start/lieferung`, `/start/umlagern`,
`/start/korrektur`) and by the editor of a draft (`/start/lagerbewegungen/:id`). It is a form page with its own
address (section 3e) and a line table with inputs (section 3f style). From top to bottom:

- **Header row**: one `h1` with the type ("Lieferung erfassen", "Umlagern", "Korrektur"), for a saved draft the
  movement name "{Typ} vom {dd.MM.yyyy}, {HH:mm}" (from the creation time; movements have no number) followed by a
  status badge in the style of the "Deaktiviert" badge (section 3): "Offen" in the editor, "Abgeschlossen" on the
  details page of a finalized movement, "Storniert" once its revert is finalized. A revert reads "Storno zu
  {Typ} vom {Datum}, {Uhrzeit}" and links back to the original movement. Below it the stamp line (created and last changed, as in
  section 3a). The type fields (vendor, locations, source, destination, reason) are the fields of section 3e
  (`DeliveryHeader`, `TransferHeader`, `CorrectionHeader`). The fixed reason of a revert is text, not a select.
  **Locked fields**: while the draft has lines the delivery's vendor, the transfer's Von and Nach and the correction's
  reason and location are disabled (like EK/VK in section 3e, 0.7 opacity) with a muted hint below the field, linked by
  `aria-describedby`: "Der Lieferant kann nicht geändert werden, solange Artikel erfasst sind." for the vendor, "Kann
  nicht geändert werden, solange Artikel erfasst sind." for the others; removing the last line unlocks them.
- **Lookup field** (`ArticleLookupField`): one search input labelled "Artikel suchen (EAN, Herstellerartikelnummer oder
  Name)", the button "Suchen" with the search icon. Enter starts the search. An exact EAN match is added at once;
  several text hits open the lookup preview (section 5); in a delivery a miss offers a new article (EAN-miss dialog or
  two create buttons, section 5), in transfers and corrections it reads "Kein Artikel gefunden.". After a miss the
  field keeps the focus.
- **Print buttons** (feature 006, `MovementLines`, deliveries in status draft only, `labels.print`): two
  `RowActionButton`s per line, tone info, between "Summe" and the remove action. "Etiketten drucken…" (icon `printer`,
  name "Etiketten drucken für „{name}“") opens the quantity dialog prefilled with the line total rounded up, at least 1.
  "Etiketten für Liefermenge drucken" (icon `printerStack`, name "{count} Etiketten für Liefermenge drucken für „{name}“",
  count = total rounded up) prints a whole total of 1 to 50 at once without a dialog; a decimal total or one above 50
  opens the quantity dialog instead. The total is the sum of the counts as currently typed, including unsaved input;
  an invalid count counts as 0. An empty or 0 total disables only the second button. While a direct print runs, both
  buttons of the line are disabled and the second reads "Etiketten werden gedruckt …". Its outcome goes to the status
  bar, errors prefixed "„{name}“: ", and counts and autosave are untouched. Without a main EAN both buttons are
  disabled, and the muted hint (0.875 rem) "Keine EAN – keine Etiketten möglich." shows under the article name
  (table) or in the card, linked by `aria-describedby` from both buttons. Transfers and corrections have no print
  buttons. On a phone the two buttons sit in the card's action row with the remove action.
- **Finalized delivery** (`MovementDetailsPage`, also after revert): the header actions hold "Alle Etiketten drucken"
  (outline rust, printer icon and text). It is disabled when no line has a main EAN, with the hint "Keine Artikel mit
  EAN.". There are no per-line print actions. It opens the bulk dialog (section 5). Transfers, corrections and discarded
  drafts have no print action.
- **Lines table** (`MovementLines`): one row per line. Columns: Artikel (name link, no number; a deleted article
  reads "Artikel gelöscht – bitte entfernen."), one count column per location (a delivery) or the source and
  destination counts (a transfer), Summe (quantity format, section 2), and the remove action (`RowActionButton`).
  A count is a `spinbutton` with `inputMode="decimal"`. Per-line messages sit under the line's cells: errors in red
  (`p` with the error colour), hints muted; the input refers to them with `aria-describedby`. A status line under
  the table reads "{lines} Artikel, Summe {total}".
- **Sticky action bar** (`position: sticky; bottom: 0` inside the scrolling `main`, section 3j): on the left the autosave status in a `role="status"`
  region with `data-status` ("Wird gespeichert …", "Gespeichert", or "Nicht gespeichert" with the button "Erneut
  versuchen"). On the right "Verwerfen" (outline; drafts only) and "Abschließen" (filled, opens the finalize
  summary). On the phone the bar stacks full width. The status bar of section 4 sits above it: the editor sets
  `--status-bar-offset` to `4.5rem`.
- **"Abschließen" waits for a valid draft**: while the draft has a problem (a missing header field, no line, a
  zero or invalid count, an unconfirmed decimal, a transfer above the stock at the source, a correction below 0,
  an open server field error) the button is disabled: filled green at 0.5 opacity, `cursor: not-allowed`, no
  hover. A muted hint (0.875 rem, `--color-text-muted`, not an alert) under the button names the first problem
  (for example "Bitte Lieferant wählen."); a server field error is said at its field, so the hint reads "Bitte die
  markierten Angaben prüfen.". The button refers to the hint with `aria-describedby`. The hint wraps inside the bar
  at 360 px; a focused count is kept above the bar with `scroll-margin-bottom`.

## 3j. Fixed header and sidebar (shell, reference: `AppShell`)

- From 768 px the shell fills the viewport: the header and the sidebar stay in place and only the `main` element
  scrolls (it is the scroll container, `overflow-y: auto`; the page itself does not scroll). The sidebar has its own
  scroll when its links do not fit.
- On phones (below 768 px) the header stays at the top and the burger menu works as before; the content scrolls
  under it.
- Everything that refers to scrolling refers to this container: the sticky action bar of the editors
  (`position: sticky; bottom: 0` inside `main`), the `StatusBar` offset (section 4), focus scrolling
  (`scroll-margin-bottom` on count inputs, the table-top scroll on page changes, section 3d), and dialogs (native
  `<dialog>`, unaffected). No page scrolls horizontally (section 2).
- Tests: a long page keeps the header and the sidebar in view after scrolling at 1280 px; no horizontal scrolling at
  360 px.

## 3k. Collapsible section (`Collapsible`, `frontend/src/components/Collapsible.tsx`)

- A section that can be folded: the heading element keeps its level (`h2` on details pages) and contains one
  button that spans the heading text: a chevron icon (down when expanded, right when collapsed, as the tree
  toggles of 3b), the title, `aria-expanded` and `aria-controls` pointing at the panel's id. Button: 44 px high,
  no border, left-aligned, the standard focus ring; the heading keeps its size and weight.
- The panel (`role="region"` with `aria-labelledby` the heading) is hidden with `hidden` while collapsed, so
  its content is neither focusable nor read. Sections are collapsed on opening unless stated otherwise; the state is
  component state only, nothing is persisted.
- Content that needs a request (the article's "Lagerbewegungen") is loaded on the first expansion, with "Wird geladen …",
  an error with "Erneut versuchen" and the data kept when folded again.
- Used on the article details page for "Lagerbewegungen" (table: Datum, Art, Grund, Lagerort, Änderung with sign,
  link; 50 per request, "Weitere laden" as a text button below the table) and "Verlauf".

## 3l. Inventory capture (reference: `InventoryCapturePage`, feature 007)

Used by an open run at `/inventur/:id` (`frontend/src/sections/inventory/`). From top to bottom:

- **Header**: `InventoryRunHeader` as on the evaluation page (`BackLink`, the run name as `h1` with the status badge of
  section 3h, the tabs "Erfassung" and "Auswertung" as links with `aria-current="page"` on the current one, the admin
  action row).
- **Scan row**: `ScanField`, one text input labelled "EAN scannen oder eingeben" with the hint "Enter übernimmt."
  (`aria-describedby`), focused on load. Enter takes the value and clears the field at once; the field is never
  disabled, not even while scans are being saved. The camera button sits right of the input (section 3n).
- **Focus**: `useStickyFocus` returns the focus to the field after a save, a delete, the close of a dialog and after a
  click on empty space or text. It leaves alone a button, link or form control that the person moved to (Tab or click)
  and anything while a dialog is open.
- **Automatikmodus**: a checkbox "Automatikmodus" right of the field (bold label, 2.75 rem touch height), hint "Jeder
  Scan zählt 1 Stück. Umschalten mit Alt+A.". The state is kept per device (`useAutoMode`); Alt+A toggles it.
- **Queue**: scans are posted one at a time in input order (`useScanQueue`). While requests are pending a muted
  polite line reads "{n} Scan wird gespeichert …" or "{n} Scans werden gespeichert …"; it is empty otherwise and keeps
  its height, so the layout does not jump.
- **Feedback** (section 4): every scan answers with one status bar message and one tone. Automatikmodus: success
  "„{Artikel}“ +1" (for a deactivated article "„{Artikel}“ +1 (deaktiviert)"); errors "Kein Artikel mit der EAN {ean}
  gefunden." or "{input} ist keine gültige EAN."; a stale entry (412) is a warning. The tone (`feedbackTones.ts`) is
  a short high sine for a success and two low square pulses for an error; without Web Audio it is silent and the
  status bar text is the feedback. Sound is never the only cue.
- **Manual mode** (Automatikmodus off): Enter looks the input up. A found article opens the count dialog (section 5);
  anything else plays the error tone and opens the no-match dialog.
- **Entries table** (`EntryTable`, heading "Erfasste Artikel"): the count line "{n} Einträge" (the focus target after a
  page change), newest first, 25 per page with the pagination of section 3d. Columns: **Artikel** (name link to the
  article, the "Deaktiviert" badge where it applies, and the text badge "Neu" for 2 s after a scan: rust outline and
  semibold text, so it is not colour alone), **EAN** (the first EAN, see "EAN cell" below), **Lieferant**, **EK netto** (right, euro), **Bewertung** (right, euro,
  with the pill "angepasst" at the left of the cell when the entry keeps its own valuation, see "Amount cell" below), **Anzahl** (right, quantity) and,
  on an open run only, **Aktionen**: pencil "Eintrag {Artikel} bearbeiten" (`RowActionButton`, blue; the count dialog
  with the values) and bin "Eintrag {Artikel} löschen" (red; a `ConfirmDialog` "Eintrag „{Artikel}“ ({Anzahl})
  löschen?").
- **Amount cell** (`amountCell` in `ListTable.module.css`): a numeric cell that carries a label next to its amount shows the
  label as a pill (the `badge` style of section 3: text, 1 px muted border, 999 px radius, 0.875 rem) at the LEFT edge of the
  cell and the amount right-aligned (`tabular-nums`, no wrapping), so all amounts of the column end on the same right edge,
  with and without a pill. The pill is real text. Below 768 px (cards) the pill and amount follow the card label.
- **EAN cell** (`EanCell`, both inventory tables, 9.5 rem on desktop): the first EAN of the article (`tabular-nums`, no
  wrapping); when the article has more, a muted "+{n}" follows and the cell's `title` lists all of them; without EAN "–".
- **Closed or booked run**: no scan row, no checkbox and no action column. A bold note "Die Inventur ist geschlossen."
  or "Die Inventur ist ausgebucht." sits under the header; the entries table stays.
- **Errors**: a failed load of the entries shows the list error block with "Erneut versuchen" (section 3d); a run that
  no longer exists or is not open shows "Diese Inventur ist nicht geöffnet." with the link "Zur Inventur-Übersicht".

## 3m. Evaluation table (reference: `InventoryEvaluationPage`, feature 007)

The evaluation page `/inventur/:id/auswertung` (`InventoryEvaluationPage`, `EvaluationFilters`, `evaluationQuery.ts`).
From top to bottom:

- **Summary**: a labelled group (`role="group"`, "Zusammenfassung") of four figures, each a label above its value:
  "Artikel", "Gezählter Wert", "Bestandswert" and "Wert der Differenzen". A value reads "angezeigt / gesamt" (one value
  when both are equal). Money uses the euro format; the difference value carries a true minus (U+2212) or a plus sign.
- **View switch** (`SegmentedControl`, `components/SegmentedControl.tsx`): a `radiogroup` with the caption "Anzeige" above
  three segments: **Alle anzeigen**, **Nur Differenzen anzeigen**, **Nur Fehlende anzeigen**. Roving tabindex: Tab enters
  on the checked segment and leaves the group; the arrow keys move and select with wrap-around; Home and End go to the
  ends. The checked segment has a heavier weight, a filled background and an underline, never colour alone. The choice
  is written to the address (`view`).
- **Filters** (the toolbar of section 3d): on tablet and desktop a filter row in the table header with one cell per
  column: Artikel (text), Lieferant (select), Wert (select "Alle", "Bewertung", "EK netto") and one range field each for
  Bestand, Gezählt and Differenz (the range filter of section 3d: the range is shown in the field, a click opens a von/bis popover),
  each with its sort button (section 3o; widths on desktop: Wert 9.5 rem, the three quantity columns 9 rem, EAN 9.5 rem, Artikel and
  Lieferant share the rest). On phones the same controls sit in the disclosure button
  "Filter" (`aria-expanded` and `aria-controls`; the button names the number of active filters). Text and range fields
  are written to the address after a short debounce; unusable text counts as not set. "Filter zurücksetzen" appears
  while a filter, a page after the first or a view other than "Alle anzeigen" is set.
- **Count line** (`role="status"`, the focus target after a page change): "{n} von {total} Artikeln", followed by
  "Seite x von y" when there are several pages.
- **Table**, 50 per page with the pagination of section 3d. Columns: **Artikel** (name link, manufacturer number muted
  below it, the "Deaktiviert" badge), **EAN** (section 3l, "EAN cell"), **Lieferant** (Artikel and Lieferant share the free width;
  the other columns are fixed on desktop; there is no Kalkulation column, the vendor's factor is shown in the count dialog), **Wert** (right, euro, the unit value, with the
  basis pill "Bewertung" or "EK netto" at the left of the cell), **Bestand**, **Gezählt** and **Differenz** (right; negative stock with a
  true minus; the difference signed: "+2", "−5", "0"). Each cell carries its column name as `data-label` for the card
  layout below 768 px; on phones the filter row becomes the disclosure.
- **Valuation groups**: an article counted at two or more valuations (an "angepasst" entry next to the default, or
  different adjusted values) is one group of rows in the same `tbody`. The article row keeps Artikel, EAN, Lieferant,
  Kalkulation, Bestand and Differenz; its Wert cell stays empty and its Gezählt cell is the sum of the counts of all
  valuations in semibold (no sum row). One sub-row per valuation follows (muted
  text, plain background, the first cell indented 1.5 rem with a 3 px border-colour line on the left): the Wert cell
  with the pill "angepasst" or the basis pill and the amount, and Gezählt. The last sub-row carries the bottom line
  of the group. The first cell of each sub-row carries visually hidden text ("{Artikel}, Bewertung {n} von {m}"). An
  article with a single adjusted valuation stays one row with the pill "angepasst" and that value. On phones the group
  is one card; the sub-rows are compact indented lines.
- **Booked runs**: the three quantity columns are named **Bestand alt**, **Bestand neu** and **Korrektur**; the same
  names are the card labels.
- **Admin actions**: in the run header. An open run offers "Inventur schließen" (rust, section 5). A closed run offers
  "Wieder öffnen" (green). "Differenzen ausbuchen" is an outline rust button like the other two; it opens the booking dialog of section 5.
  A booked run shows the link "Zur Korrektur vom {Datum}" instead.

## 3n. Camera scanner (reference: `frontend/src/components/camera/`, feature 007)

Used by every EAN field: the EAN field of the inventory capture page, the lookup field of the movement editors
(`ArticleLookupField`, section 3h), the EAN list field of the article form (section 3f; a code is added like "Hinzufügen"),
the EAN field of the extended search and the search field of the article list (a code fills the field, the search is
not started). Research R17 applies: the camera images stay in the browser and never reach the API.

- **Button** (`CameraScanButton`): an icon button "Mit Kamera scannen" with the camera icon (section 6), right of the
  field, outline rust (border and icon `--color-brand`, hover tint `--color-brand-bg`), 44 x 44 px, with `aria-label`
  and `title`. It renders nothing unless the page is a secure context, `getUserMedia` exists and the device lists a
  video input; the check runs once on mount.
- **Full-screen view** (`CameraScanDialog`): a full-screen layer with `role="dialog"` and `aria-modal="true"`. It is not
  a native `<dialog>`, because the live image fills the whole page (the one exception to section 5); it has the same
  focus wrap and Escape handling. Title "Kamera-Scanner" (`h2`), a bar with the buttons **Licht** (toggle with
  `aria-pressed`, sun icon; only where the camera has a torch) and **Kamera schließen** (close icon). The live image
  (`playsInline`, `muted`, hidden from assistive technology) fills the stage; a centred frame with a 3 px white
  border marks the area, and the page is dimmed around it with the text colour at 0.45 alpha. The footer carries the
  hint "Barcode in den Rahmen halten." and a polite live region "Erkannt: {digits}". The frame shows the owner's outcome for
  1,5 s after each recognition: `--color-success` when the article was found or counted, `--color-danger` when the code
  is unknown or refused, a faint white tint while a queued scan waits for its answer (`onCode` may return a boolean or a
  promise of one; nothing counts as found). Only the newest code's outcome is shown.
- **Messages**: "Kein Kamerazugriff. Bitte den Zugriff in den Browsereinstellungen erlauben." (refused permission) and
  "Die Kamera konnte nicht gestartet werden." (no device or in use by another app) as `role="alert"` in red; while the
  recogniser loads "Der Kamera-Scanner wird geladen …".
- **Recognition**: EAN-13, EAN-8 and UPC-A. The browser's `BarcodeDetector` is used where it supports them; otherwise a
  ponyfill that loads only when the camera opens (`loadDetector.ts`). Frames go through `requestAnimationFrame`, with at
  most one detection per 100 ms.
- **Modes** (`CameraScanMode`): `once` closes at the first code (movement lookup). `session` closes at the first code
  and the owner reopens it after its follow-up dialog saved (capture page with Automatikmodus off; the session lasts
  until the camera is closed by hand or a dialog is cancelled). `continuous` stays open from code to code (capture page
  with Automatikmodus on). In `continuous` mode the same code is accepted again only after it has left the view or
  1,5 s have passed.
- **Status bar above the camera**: the `StatusBar` is raised above the dialog (z-index 40 over 30, section 4), so the
  message and tone of each scan stay visible while the camera is open.
- **Closing**: the camera stream stops on close, on unmount and when the page is hidden (`visibilitychange`). The
  owner moves the focus back: the capture page returns it to the scan field (section 3l), the lookup field returns
  it to its input.
- **Motion**: the frame's colour transition is removed under `prefers-reduced-motion`.

## 3o. Sort button (`SortButton`, `frontend/src/components/SortButton.tsx`, feature 008)

- **Where.** Every column that has a filter control in the article list and in the inventory evaluation has a sort button on the
  same line as its control, directly after it, never above or below. In a table's filter row the control and the button share a
  flex row (`FilterControls`, optional `sort` prop; the control takes the remaining width). A range filter is one field
  (section 3d, "Range filter") and has one button; the evaluation's ranges (Bestand, Gezählt, Differenz) are range filters too. In the stacked phone layout the label stays above and the button sits beside the control. The movement
  list, the admin lists, the run list, the run entries and the advanced search have no sort button.
- **Look.** Icon-only outline button like the other icon buttons (1 px muted border, muted icon); the sorted column is rust (border,
  icon, `--color-brand-bg` fill). Shapes: up-down arrows (not sorted), arrow up (ascending), arrow down (descending); the state is
  never shown by colour alone.
- **Size.** 32 x 32 px (2 rem, 20 px icon, 0.375 rem radius) in the filter row of a table, 44 x 44 px (24 px icon) in the stacked
  layout. The 32 px is a deviation from the 44 px rule of section 2: the table has about 62 rem at 1280 px and every filter column
  also holds its control; 32 px is above the 24 px minimum of WCAG 2.2 (2.5.8). Do not use it outside a table's filter row.
- **Behaviour.** One activation sorts ascending, the next descending, the next removes the sort (the list's default order); another
  column's button starts ascending and replaces the sort (one column at a time). The sort applies to the whole result, goes to page 1
  and is kept by changes of filters, the view and "Filter zurücksetzen". It lives in the address (`sort`, `dir`).
- **Names.** `aria-label` and `title` name the next action: "Nach {Spalte} aufsteigend sortieren" (off), "Nach {Spalte} absteigend
  sortieren" (ascending), "Sortierung nach {Spalte} aufheben" (descending). {Spalte} is the column header ("Bestand alt",
  "Bestand neu", "Korrektur" in a booked evaluation). The `<th>` of the sorted column has `aria-sort="ascending"` or `"descending"`.
  After the list has reloaded a visually hidden `role="status"` says "Sortiert nach {Spalte}, aufsteigend." / "…, absteigend." /
  "Sortierung aufgehoben." (`useSortAnnouncement`).

## 3p. Kassa (reference: `SalePage`, feature 010)

The sales screens (`frontend/src/sections/pos/`) are used on a touch device at the counter, so targets are larger than
the 44 px of section 2. Everything else of this document applies: tokens, 0.25 rem radius for text buttons, focus ring,
the status bar (section 4), `ConfirmDialog` (section 5) and the German texts (section 7). Where a Kassa screen differs, it is
named here.

- **Targets.** Primary targets (scan field, "Bezahlen", "Verkauf abschließen", "Zurück", quantity −/+ and count buttons,
  "Rabatt", quick selects, number pad keys, the "Kassa öffnen" button) are at least 56 x 56 px (3.5 rem). All other
  targets (line remove button, inline text actions) are at least 44 px (2.75 rem). Gaps between targets are 8 px (0.5 rem).
- **Figures.** The total and the change are 2.5 rem (the change in the sticky bar 1.5 rem), semibold, `tabular-nums`. The
  amount due of the payment step is 2.5 rem as well. Amounts use `formatEuro`.
- **Layout.** From 1024 px two columns: the basket on the left (2fr), the actions (totals, "Bezahlen", "Verkauf verwerfen") on
  the right (1fr). Below 1024 px the columns are stacked and the actions form a sticky action bar
  (`position: sticky; bottom: 0` inside the scrolling `main`, section 3j, full width through `margin: 0 -1rem`, safe-area
  padding, top border, `--color-bg`), exactly like the one of the movement editor (section 3h); the page sets
  `--status-bar-offset` so the status bar sits above it. The layout follows a media query, not the user agent.
- **Buttons.** Text buttons are outline rust (1 px border, 0.25 rem radius); the one primary action of a screen ("Bezahlen",
  "Verkauf abschließen", "Kassa öffnen") is filled rust. "Verkauf verwerfen" and the line remove button are red outline (they
  delete data; section 1.2). A disabled button is dimmed with `opacity: 0.5` and `cursor: not-allowed`, as on the other pages;
  there is no separate grey fill. A toggle (quick select, "Tastatur") uses `aria-pressed` and the `--color-brand-bg` fill plus
  semibold text, never colour alone.
- **Dialogs.** Confirmations (discard the basket, leave the page with lines, a refused sale) are `ConfirmDialog`
  (`alertdialog`, section 5): "Verkauf verwerfen?" is danger tone, a refusal ("Verkauf nicht möglich") is neutral with the
  text of the refusal and the confirm button "Schließen". The search is the shared `ArticleSearchDialog`. The only Kassa
  dialog of its own is the number pad, because no existing dialog is a keypad.
- **Number pad** (`NumberPad`, `frontend/src/components/NumberPad.tsx`, research R11): a native `<dialog>` like the others
  (backdrop, focus trap, Esc, focus returns to the opener) but 20 rem wide with the title, the value in 2 rem tabular figures
  (right-aligned `<output>`), a 3 x 4 grid of 56 px keys (7 8 9, 4 5 6, 1 2 3, "," 0 backspace), "−" (only where negative values
  make sense, for example the count of a return) and a full-width "OK" (filled rust, focused on open). A hardware keyboard
  types into the same value (a point becomes the comma). OK and Esc close the pad and apply the value. A validation message
  (`error`, for example "Der Rabatt darf den Betrag der Position nicht übersteigen.") is shown in red in a `role="alert"`
  under the value and `aria-describedby` points at it; the pad stays open, typing clears the message, and a second Esc or OK
  without a change dismisses the pad without applying the value.
- **Scan field.** Always present while the register can sell (a read-only banner replaces it otherwise), labelled "Barcode
  scannen oder Artikel suchen", 56 px high, focused on open and again after every action (adding, removing, closing a pad
  or dialog, returning from the payment step). On a coarse pointer (`(pointer: coarse)`) it has `inputmode="none"` so the
  on-screen keyboard stays away; the toggle "Tastatur" (`aria-pressed`) switches it to `inputmode="text"`. Enter submits;
  "Erweiterte Suche" is a button beside it. Scan results are reported in the status bar, with an announcement in a visually
  hidden `aria-live` region for an added article.
- **Register tiles** (`RegisterSelectionPage`): buttons in a grid of `repeat(auto-fill, minmax(16rem, 1fr))` (one column on
  the phone), 1 px border, 0.5 rem radius, at least 10 rem high (larger than the 7.5 rem of the admin tiles because the tile
  is a touch button holding four lines: name, location, balance, status). The status is text plus icon (open, closed,
  closing missing), never colour alone; "Tagesabschluss für {Datum} fehlt" is amber text. The preselected tile (the last used one)
  has a 2 px rust border and the tint, `aria-pressed="true"` and the focus; a tap selects, a double tap opens, "Kassa öffnen"
  opens the selection.
- **Basket line** (`BasketLines`): zebra rows. Line one holds the name (semibold) with the muted "{Anzahl} × {Preis}" and,
  for a return (negative count), the tag "Rücknahme" (outline pill, 0.875 rem, the same shape as the "Deaktiviert" badge); on
  the right the amounts, right-aligned and tabular: with a line discount the line amount struck through in muted text, the
  discount in red with a true minus ("−1,00 €"), then the line total in semibold. Line two holds the controls: "−", the
  count (opens the number pad), "+", "Rabatt" (opens the pad for euros) and the remove button with the trash icon. A line
  that was just added or raised is tinted `--color-success-bg` for 1.5 s (no motion, so reduced motion needs nothing extra).
- **Payment step.** Heading, amount due (2.5 rem), segmented control "Zahlungsart" (only "Bar"), the button "Gegeben"
  (opens the pad), the quick selects ("Passend" and the next bills, at most five) and the change (2.5 rem, `aria-live`). The
  amount handed over is optional: without it the sale is finalized directly and no change is shown; only an entered amount
  below the total shows the red `role="status"` text and disables "Verkauf abschließen". After the sale the basket is empty,
  the status bar reports the sale and the change stays visible in the action area until the next scan.
- **Denomination grid** (cash count of the closing screens, not implemented yet; described from `contracts/ui-routes.md`): one
  row per note and coin (500 € to 0,02 €), the denomination as label, a 56 px count field (`inputmode="numeric"`, opens no
  pad on a hardware keyboard) with "−" and "+" steps, and the row total right-aligned in tabular figures; the sum of the
  counted cash sits in the sticky bar next to the target amount and the difference.

## 4. Feedback: status bar

Component `StatusBar` (fixed bottom, full width with 1rem side padding, safe-area aware, z-index
40, max 48rem, 1px tone border with 0.375rem left accent, tone tint background, soft shadow,
slide-in animation 0.2s that respects reduced motion).

- Two live regions are always in the DOM (empty when idle): success in `role="status"` (polite),
  warning and error in `role="alert"` (assertive).
- Each message has a tone icon (check circle, triangle, alert circle), text, and a 44 x 44 close
  button (`vendors.statusBar.close`).
- Success auto-dismisses after 6 s (`STATUS_AUTO_DISMISS_MS`); warning and error stay until closed
  or replaced by a newer message. A new message object restarts the timer even with equal text.
- Tones: success (green), warning (amber; stale ETag/conflict), error (red; "gone", save failed).
- Clicks pass through the empty strip around the message.
- The bottom offset is the custom property `--status-bar-offset` (default 0). A page with a sticky action bar
  sets it to clear the bar (the movement editor, section 3h).
- The status bar stays above the full-screen camera dialog (z-index 40 over the dialog's 30), so scan messages
  remain visible while the camera is open (section 3n).

## 5. Dialogs

All dialogs are native `<dialog>` opened with `showModal()` (focus trap with Tab/Shift+Tab wrap,
Esc cancels, focus returns to the element that opened it, backdrop `rgb(46 29 20 / 0.4)`), width
`min(28rem, 100vw - 2rem)`, padding 1.25rem, `--color-bg`, 1px border, 0.5rem radius, title `h2`
referenced by `aria-labelledby`.

A form that needs its own address or a variable-length list is a page, not a dialog (section 3e); the
article form is one. Short forms with fixed fields stay dialogs.

Add/edit form dialog (`VendorFormDialog`):

- Labelled fields (visible `<label>`, bold), optional hint below the field (muted, 0.875rem),
  `noValidate` with own validation and German messages.
- Errors appear at the field, in red, text only below the input; the input gets `aria-invalid="true"`
  and `aria-describedby` pointing at the error; the first invalid field is focused.
- A choice of a few fixed values is a radio group: `<fieldset>` with a bold `<legend>` like the labels, one
  option per line (native radios, 1.25rem, `accent-color` rust, 2.75rem touch height), the current value
  preselected so the choice is always valid (movement reasons: "Erlaubt bei Korrekturen").
- Focus on open: first input (add) or name input (edit). Edit mode loads the current record (fields
  and ETag).
- Saving: the submit button shows "Wird gespeichert …" and is disabled, repeated submits are
  ignored; on network or server failure the dialog stays open with an error.
- Conflict (412): the dialog shows the `role="alert"` conflict text, re-reads the record and shows
  the current values; if the record is gone the dialog closes and the page shows the "gone" error.
- Edit mode shows no created/last-changed lines and no history; both live on the details page
  (section 3a).
- Buttons: "Speichern" filled rust, "Abbrechen" outline rust.

Confirmation dialogs (`DeleteVendorDialog`, `kind` = delete | deactivate | reactivate):

- `role="alertdialog"`, `aria-describedby` on the one-sentence effect description; initial focus on
  "Abbrechen"; Tab trap; Esc cancels and sends nothing.
- Confirm button tone matches the action: delete = danger (red, "Endgültig löschen"), deactivate =
  rust (`--color-brand`), reactivate = green; cancel is an outline button in rust.
- Delete is always a danger action and states that it cannot be undone. Reversible actions are
  confirmed too, with the effect sentence.
- Failure keeps the dialog open with an inline `role="alert"` error; success, conflict and gone close it
  and report in the status bar.

`ConfirmDialog` takes `cancelLabel` when the cancel action has its own name (for example "Korrigieren" or
"Prüfen"); the default is "Abbrechen".

Dialog variants of the movement editor (feature 005):

- **Lookup preview** (`LookupPreviewDialog`, native `<dialog>`, wider than the form dialog): the text hits of a lookup
  as a table (Hersteller-Nr., Name, Kategorie, EANs, Bestand; stock right-aligned, tabular; "—" without a manufacturer
  number; no article number). Rows are `role="row"` with `aria-selected`; the arrow keys move the selection and Enter
  or a click adds the article and closes. Under the table the hint "Pfeiltasten wählen, Enter übernimmt."; in a
  delivery the last actions are the two create buttons of the create prompt. There is no confirm button; Esc cancels.
- **Decimal confirmation** (`useDecimalConfirm`, `ConfirmDialog`, tone accent): a count with decimals asks "Soll für
  „{article}“ die Menge {value} übernommen werden?" with "Übernehmen" as the confirm button and "Korrigieren"
  (`cancelLabel`) returning to the field. A confirmed value is not asked again for the same field.
- **Finalize summary** (`FinalizeDialog`, `ConfirmDialog`, tone success): the title names the type ("Lieferung
  abschließen?", "Umlagerung abschließen?", "Korrektur abschließen?"), the body gives the summary (lines, total,
  locations) and the warning "Danach kann die Lagerbewegung nicht mehr geändert werden."; the confirm button is
  "Abschließen".
- **Stock refusal** (`StockRefusalDialog`, `ConfirmDialog`): title "Bestand hat sich geändert"; a list with one item
  per article and location and its figures. For insufficient stock ("vorhanden {available}") the confirm button
  "Prüfen" closes the dialog and the lines stay as they are. For a changed stock the confirm button "Trotzdem
  abschließen" saves the recalculated lines and finalizes again, and "Prüfen" (`cancelLabel`) returns to the editor.
- **Create-article prompt** (`CreateArticlePrompt`, `ConfirmDialog`, tone accent): offered by a delivery when a text
  input finds no article, with two filled buttons "Neuer Artikel mit Name „{input}“" and "Neuer Artikel mit
  Herstellerartikelnummer „{input}“" and "Abbrechen". A valid EAN without article opens the EAN-miss dialog instead
  ("Keine Artikel mit der EAN {ean} bei {vendor}.") with "Nach Name oder Herstellerartikelnummer suchen" (text search with
  the same input), "Neuen Artikel mit dieser EAN anlegen" and "Abbrechen". The new article is added to the delivery
  after it is saved.

Label print dialogs (feature 006):

- **Quantity dialog** (`LabelPrintDialog`, native `<dialog>`, title "Etiketten drucken"): the article name in bold,
  "Haupt-EAN: {ean}" (tabular digits) and "Preis auf dem Etikett: € 9,90". The field "Anzahl Etiketten"
  (`inputmode="numeric"`) is focused and selected on open; its prefill is 1 on the details page, the line total rounded
  up (at least 1) in a delivery, and with a total with decimals the muted hint "Die Liefermenge {total} wurde auf
  {count} aufgerundet.", or with a total above 50 the limit message "Pro Druck sind höchstens 50 Etiketten möglich.
  Bitte drucken Sie in mehreren Teilen.". Errors at the field: "Bitte geben Sie eine ganze Zahl von 1 bis 50 ein.".
  Buttons "Drucken" (filled rust, Enter submits, "Wird gedruckt …" and disabled while printing) and "Abbrechen"
  (outline). `sent` closes the dialog and reports in the status bar; `failed`, `unknown`, a missing main EAN and network
  errors keep it open with a `role="alert"` text at the buttons. Esc cancels.
- **Bulk dialog** (`BulkLabelPrintDialog`, wide variant, title "Alle Etiketten drucken"): a table with the columns
  "Artikel", "Liefermenge" and "Etiketten", in line order (card rows below 768 px with `data-label`). Each line has a
  `inputmode="numeric"` field labelled "Etiketten für „{name}“", prefilled with the line total rounded up, with the
  muted marker "gerundet" linked by `aria-describedby` when rounded. Lines without a main EAN show "Keine EAN – wird
  übersprungen" instead of a field. Below the table, a live `role="status"`: "Insgesamt {labels} Etiketten für
  {articles} Artikel.". Each field takes a whole number from 0 to 50; the error "Bitte geben Sie eine ganze Zahl von
  0 bis 50 ein." sits at the field, and the first invalid field is focused. All 0 gives "Bitte geben Sie mindestens
  ein Etikett an." at the total. "Drucken" and "Abbrechen" as in the quantity dialog; lines with 0 are left out of the
  request, which keeps line order. Success: "{labels} Etiketten für {articles} Artikel gedruckt."; a failure keeps all
  counts.

Dialog variants of the inventory pages (feature 007, `frontend/src/sections/inventory/`):

- **Count dialog** (`CountDialog`, styled with `FormDialog.module.css`): title "{Artikel}", with the "Deaktiviert" badge
  (muted pill) when inactive. Read-only facts as a `dl` (Lieferant, Herstellerartikelnummer, Kategorie,
  EK netto, VK brutto, Kalkulation "2,50"). Fields **Anzahl** (focused; on edit prefilled and selected) and
  **Bewertung** (euro input, prefilled with the default; hint "Aus der gespeicherten Bewertung", "Aus EK netto" or,
  for an adjusted entry, "Für diesen Eintrag angepasst"). The checkbox **Bewertung merken** sits under the fields and
  is disabled without `articles.edit`; its hint says that it saves the valuation on the article and applies it to
  open runs. Enter in any field saves; Escape and "Abbrechen" close without saving. Field errors follow the form
  dialog ("Bitte eine Anzahl größer als 0 eingeben."). A decimal count asks first (`useDecimalConfirm`, see the
  movement editor variants). A conflict (412) replaces the valuation with the current default, shows the
  `role="alert"` text and waits for a new confirmation; a failed save keeps the dialog open with a `role="alert"`
  message. Success closes the dialog and reports to the status bar ("„{Artikel}“: {Anzahl} erfasst.", with the
  remembered-valuation sentence when it applies).
- **No-match dialog** (`NoMatchDialog`, native `<dialog>`, the width of the form dialog): one message paragraph
  ("Kein Artikel mit der EAN {ean} gefunden." or "Kein Artikel zu „{input}“ gefunden.") and two buttons:
  **Erweiterte Suche** (filled rust, focused on open) and **Abbrechen** (outline). No form, no field. Escape cancels;
  the focus returns to the scan field.
- **Advanced search** (`ArticleSearchDialog`, wide native dialog "Artikel suchen", shared with the advanced search of
  feature 004 and kept in `sections/articles/`): criteria and result table, the name field takes the focus on open,
  each row has the button "Auswählen" (Enter on a row picks it). Picking an article opens the count dialog. The
  criteria start with the input of the scan field (EAN or text).
- **Close** (`ConfirmDialog`, rust tone): "{Inventur} schließen?" with the effect sentence and the confirm button
  "Schließen", as the deactivate pattern above.
- **Reopen revaluation warning** (not implemented yet; described from `contracts/ui-routes.md`): part of the
  "Wieder öffnen" confirmation (`ConfirmDialog`, confirm button green). When the revaluation preview is not empty, an
  amber block (`--color-warning-bg` background, `--color-warning` text) follows: "Beim Wiederöffnen werden die
  Bewertungen folgender Artikel aktualisiert:" and one line per article, "{Artikel}: {alt} → {neu} ({n} Einträge)".
  The arrow is text.
- **Booking confirmation with negative-stock list** (not implemented yet; described from `contracts/ui-routes.md`):
  "{Inventur}" differences are booked with the confirm button "Differenzen ausbuchen" in the danger tone (red; the
  booking cannot be undone, as for delete) and "Abbrechen". The body gives the number of articles and the change of
  the stock value ("{±€}") and states that the run cannot be opened afterwards. When the run would make stock at a
  location negative, an amber block lists one line per article, "{Artikel}: niedrigster Bestand {Menge}". When the
  figures changed in the meantime, the content is replaced by the new numbers with "Die Zahlen haben sich geändert.
  Bitte erneut bestätigen."

### 5a. History entry layout

One `<ol>`, newest first, one `<li>` per action (shared `HistoryList`). Inside the `<li>`, block lines:
a header line "date, time · **event** von name" (event bold, the `·` decorative and `aria-hidden`),
then one indented line per changed field: field label muted and semibold ("Name:"), old value muted
and struck through, the text arrow "→", new value semibold. `Created` lists the new values only.
Entries have 0.625 rem vertical padding and a 1px `--color-border` separator; text wraps
(`overflow-wrap: anywhere`). Colour and strike-through are never the only cue (arrow and field label
are text). Used on the details page (expanded, under an `h2`); the edit dialog shows no history.
`HistoryList` takes `eventLabel` to name the events of its entity; the movement history uses the stock names
for "Deleted" and "Finalized" and the common names for the others.

## 6. Icons

- Inline SVG components in `frontend/src/components/Icons.tsx`; no icon dependency
  (constitution Principle II). Stroke icons on a 24 x 24 viewBox, `stroke="currentColor"`, width 2,
  round caps and joins, `aria-hidden="true"`, `focusable="false"`.
- Default size 24 px (inside 44 x 44 buttons and in the status bar); a `size` prop exists for other
  sizes. Set: pencil (edit), pause circle (deactivate), counter-clockwise arrow (reactivate), trash
  (delete), truck, percent, book, tag (admin tiles), plus (add), check circle, alert triangle, alert circle, close.
  Feature 005 adds seven: package (delivery tile), arrows left-right (transfer tile), sliders (correction tile),
  list (movements tile), map pin (locations tile), bookmark (reasons tile) and search (lookup field).
  Label printing (feature 006) adds two: `printer` (print actions of articles and delivery lines, the bulk action; a printer body with a
  sheet) and `printerStack` (the whole-total print of a delivery line; three stacked labels with a down arrow). The
  shapes differ clearly.
  Inventur (feature 007) adds two: camera (the scanner button, `CameraIcon`) and sun (the camera light "Licht", `SunIcon`). Close and reopen reuse the pause circle and the
  counter-clockwise arrow.
  List sorting (feature 008) adds three: `SortOffIcon` (up and down arrows), `SortAscIcon` (arrow up) and `SortDescIcon` (arrow down),
  used by the sort button (section 3o) at 20 px (filter row) and 24 px.
- Icons are decorative; the accessible name always sits on the button.

## 7. German texts

- All UI text lives in `frontend/src/i18n/de.ts`, read with `t(key, params)`; no literal UI strings
  in components; placeholders `{name}`. A missing placeholder value stays visible.
- Keys: lowercase dotted `area.subject.part` (`vendors.action.edit.label`, `vendors.form.save`,
  `vendors.error.name.required`, `nav.admin.vendors`); shared keys without prefix (`loading`).
  Messages with a record use curly German quotes: `Lieferant „{name}“ wurde angelegt.`
- Tone: formal address ("Sie"), short complete sentences, no exclamation marks except the welcome;
  errors say what is wrong and what to do ("Bitte geben Sie einen Namen ein."); confirmations are
  past tense („… wurde gespeichert.“); button labels are verbs ("Speichern", "Abbrechen",
  "Deaktivieren"); icon-only controls get a full-sentence accessible name with the object.
- Numbers and dates use German formats (decimal comma, `Intl` with `de-DE`). Euro amounts go through
  `formatEuro` (section 2); the count and page texts ("38 von 120 Artikeln", "Seite 2 von 5") are in
  `de.ts` under `articles.count.*`, the pagination labels under `pagination.*`.
- Keep the text of the spec's contract (`contracts/ui-routes.md`) and `de.ts` identical.

## 8. Accessibility checklist and test expectations

Per page, before merge:

1. Exactly one `h1`; landmark structure from the shell; skip link works.
2. Every control reachable and operable by keyboard; visible focus; dialogs trap and restore focus.
3. Every icon-only control has `aria-label` and `title`; every input has a label; errors are linked
   with `aria-invalid` + `aria-describedby`.
4. Colour is never the only cue (section 1.3); all text/icons meet the contrast ratios.
5. Dynamic changes announced: status bar regions, result count, dialog alerts.
6. Works at 360 px without horizontal scroll and at 1280 px; touch targets >= 44 x 44 px.
7. Reduced motion respected.

Tests (constitution Principle I): every component test runs `axe` (`vitest-axe` matchers registered in
`tests/unit/setup.ts`) with no violations; unit tests cover states, filters, dialogs, focus and
messages; each user story has a Playwright spec that runs in the `phone` (360 x 740) and `desktop`
(1280 x 800) projects, includes an axe scan and a horizontal-overflow check. Colour pairs that
carry meaning are covered by a contrast test.

## 9. How to apply to a new list/page

1. Read this file and `specs/002-vendor-management/contracts/ui-routes.md`; write the page's UI
   contract in the feature's `contracts/ui-routes.md` and reference the guideline sections it
   follows.
2. Start with failing tests (component + axe, E2E at 360 and 1280 px).
3. Layout: `h1`, toolbar (search left, view-filter switch, add button right), table with fixed
   widths, banding, inline badge, right-aligned numeric and action columns, card layout < 768px. A list
   with too many rows for one load follows section 3d (count line, pagination, address state); a form that
   needs its own address or a variable-length list is a page (3e), with its list fields as in 3f.
4. Actions: `RowActionButton` with the semantic tone (section 1.2); confirmation dialog for every
   state change and delete; ETag/`If-Match` per the constitution.
5. Feedback via `StatusBar`; German texts only through `de.ts`.
6. Use only tokens; add a token (with measured contrast) rather than a literal colour.
7. Run eslint, prettier, tsc, `api:check`, Vitest and the E2E specs (in Podman, see CLAUDE.md).

Reuse: the generic parts live in `frontend/src/components/` and are imported from there by every list and
details page: `RowActionButton`, `StatusBar`, `Icons`, `ConfirmDialog` (title, body, confirm label and tone
as props; the former `DeleteVendorDialog`), `HistoryList`, `BackLink`, `ListToolbar`, `RelatedLinks`,
`formatStamp`, `decimal`, and the shared styles `ListPage.module.css` (page, hint, error), `ListTable.module.css`, `ListToolbar.module.css` and `FormDialog.module.css` (dialog, fields, selects, read-only facts). The move happened with the second table page
(feature 003, research R11). Vendor-specific pieces (`VendorList`, `VendorsPage`, `VendorFormDialog`, `VendorDetailsPage` and its CSS module) stay under `sections/admin/vendors/`. A new page reuses a component from `components/` before it
writes its own; a component that is needed by one page only stays in that page's folder (YAGNI). A new
generic component is added to `components/` when a second page needs it, and the section above that
describes it is updated in the same change.

Feature 007 (1.9.0) adds `SegmentedControl` to `frontend/src/components/` (a generic single-choice control, section 3m)
and the camera scanner under `frontend/src/components/camera/` (section 3n). The inventory parts stay under
`frontend/src/sections/inventory/`: the scan field, the entries table, the count and no-match dialogs and the
evaluation table serve the inventory pages only. The camera scanner is shared by the inventory EAN field and the
lookup field of the movement editors (`sections/stock/ArticleLookupField.tsx`, section 3h).

Feature 004 (1.5.0) adds article-specific parts under `frontend/src/sections/articles/`: `Pagination`,
`ArticleFilters` (with `useReferenceLists`), `EanListField`, `formatEuro`, `ean.ts`. They stay in that folder
because they serve the article list, the advanced search and the form of this section only; `Pagination` is
shared by the list and the search. A part moves to `components/` when a page outside the section needs it.
`ListToolbar` is shared and gained the `filters` slot and `addHref` (section 3).

## Reference files

- Tokens and base: `frontend/src/styles/tokens.css`, `frontend/src/styles/global.css`
- Page and list: `VendorsPage.tsx` / `.module.css`, `VendorList.tsx` / `.module.css`
- Details page: `VendorDetailsPage.tsx` / `.module.css`
- Shared components (all under `frontend/src/components/`): `RowActionButton.tsx` / `.module.css`, `Icons.tsx`,
  `StatusBar.tsx` / `.module.css`, `ConfirmDialog.tsx`, `HistoryList.tsx`, `BackLink.tsx`, `ListToolbar.tsx`,
  `RelatedLinks.tsx`, `formatStamp.ts`, `decimal.ts`, tree list and table styles
- Vendor-specific: `VendorFormDialog.tsx` (under `frontend/src/sections/admin/vendors/`)
- Texts: `frontend/src/i18n/de.ts`
- Shell and navigation: `frontend/src/shell/` (`AppShell`, `Sidebar`, `SectionLinks`, `sections.ts`)
- Admin index tiles: `frontend/src/sections/admin/AdminPage.tsx` / `.module.css`, `useActiveCount.ts`
- Contract: `specs/002-vendor-management/contracts/ui-routes.md`
- Server-paged list, form page and EAN field (feature 004): `frontend/src/sections/articles/ArticleListPage.tsx` /
  `.module.css`, `useArticleList.ts`, `articleQuery.ts`, `ArticleFilters.tsx` / `.module.css`, `ArticleTable.tsx` /
  `.module.css`, `Pagination.tsx` / `.module.css`, `ArticleFormPage.tsx` / `.module.css`, `EanListField.tsx` /
  `.module.css`, `ean.ts`, `formatEuro.ts`, `ArticleDetailsPage.tsx`, `ArticleSearchPage.tsx`,
  `ArticleActionButtons.tsx`; collapsible section (3k): `components/Collapsible.tsx`; searchable dropdown and filter controls (3d, 3i): `SearchableSelect.tsx` /
  `.module.css`, `FilterControls.tsx` / `.module.css`; active count column: `sections/admin/vendors/VendorList.tsx`,
  `sections/admin/categories/CategoryTree.tsx`
- Contract: `specs/004-article-management/contracts/ui-routes.md`
- Stockkeeping (feature 005): `frontend/src/sections/stock/` (`MovementEditorPage.tsx` / `.module.css`, `MovementLines.tsx`,
  `ArticleLookupField.tsx`, `DeliveryHeader.tsx`, `TransferHeader.tsx`, `CorrectionHeader.tsx`, `LookupPreviewDialog.tsx`,
  `FinalizeDialog.tsx`, `StockRefusalDialog.tsx`, `CreateArticlePrompt.tsx`, `useDecimalConfirm.tsx`, `useAutosave.ts`,
  `MovementListPage.tsx`, `MovementDetailsPage.tsx`, `movementHistory.ts`, `formatQuantity.ts`), start tiles in
  `frontend/src/sections/start/StartPage.tsx` and `frontend/src/components/IndexTile.tsx`; contract
  `specs/005-stockkeeping/contracts/ui-routes.md`; tests `frontend/tests/unit/stock/` and `frontend/tests/e2e/stock-us*.spec.ts`
- Inventory (feature 007): `frontend/src/sections/inventory/` (`InventoryCapturePage.tsx` / `.module.css`, `ScanField.tsx`,
  `EntryTable.tsx`, `CountDialog.tsx` / `.module.css`, `NoMatchDialog.tsx`, `InventoryEvaluationPage.tsx` / `.module.css`,
  `EvaluationFilters.tsx` / `.module.css`, `InventoryRunHeader.tsx`, `feedbackTones.ts`, `useScanQueue.ts`,
  `useStickyFocus.ts`, `useAutoMode.ts`); `frontend/src/components/SegmentedControl.tsx` / `.module.css`; camera scanner
  (3n): `frontend/src/components/camera/` (`CameraScanButton.tsx`, `CameraScanDialog.tsx` / `.module.css`,
  `useCameraStream.ts`, `loadDetector.ts`); contract `specs/007-inventur/contracts/ui-routes.md`; tests
  `frontend/tests/unit/inventory/`, `frontend/tests/unit/camera/`, `frontend/tests/e2e/inventory-us*.spec.ts`
- Kassa (feature 010, section 3p): `frontend/src/sections/pos/` (`SalePage.tsx` / `.module.css`, `BasketLines.tsx` /
  `.module.css`, `PaymentStep.tsx` / `.module.css`, `RegisterSelectionPage.tsx` / `.module.css`, `basketReducer.ts`,
  `posMath.ts`, `useScan.ts`, `usePosApi.ts`), `frontend/src/components/NumberPad.tsx` / `.module.css`; contract
  `specs/010-pos-checkout/contracts/ui-routes.md`; tests `frontend/tests/unit/pos/`
- Tests: `frontend/tests/unit/vendors/`, `frontend/tests/e2e/vendors-us*.spec.ts`; articles:
  `frontend/tests/unit/articles/`, `frontend/tests/e2e/articles-us*.spec.ts`
