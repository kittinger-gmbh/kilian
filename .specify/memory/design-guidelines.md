<!--
Design Guidelines for Kilian (UI). Binding via the constitution, section "UI Design Guidelines".
Every statement describes the implemented code; the reference implementation is the vendor
management page (feature 002). Change this file in the same pull request as the code it describes.
-->

# Kilian Design Guidelines

**Version**: 1.4.0 | **Established**: 2026-10-28 | **Last Amended**: 2026-10-29

**Changelog**: 1.4.0 (2026-10-29) adds the admin index tiles (section 3c) and the phone menu with sub-entries under the active section (section 3c). 1.3.0 (2026-10-28) adds the tree list (section 3b, category tree), the "Zurück" back link (`BackLink`, section 3a), related-item links on details pages (`RelatedLinks`, section 3a), and moves the shared components to `frontend/src/components/` (section 9, reference files). 1.2.0 (2026-10-28) removes the created/last-changed lines from the edit dialog (they are shown on the details page only) and the heading of the details page's stamps block: it is a labelled group between two 1 px lines (section 3a, section 5). 1.1.0 (2026-10-28) adds the details page pattern (section 3a: header with actions, section order, no duplicate name), the history entry layout (section 5a), name links in lists, and removes the history from the edit dialog. 1.0.0 (2026-10-28) initial version.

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

| Meaning                                             | Colour                          | Where                                                                    |
| --------------------------------------------------- | ------------------------------- | ------------------------------------------------------------------------ |
| Edit (non-destructive change)                       | blue `--color-info`             | Row edit button                                                          |
| Deactivate (reversible, takes something out of use) | rust `--color-brand`            | Row deactivate button, its dialog confirm button                         |
| Reactivate                                          | green `--color-success`         | Row reactivate button, its dialog confirm button                         |
| Add / create (primary page action)                  | green `--color-success`, filled | Add icon button in the toolbar                                           |
| Success feedback                                    | green                           | Status bar                                                               |
| Delete, errors                                      | red `--color-danger`            | Row delete button, delete confirm button, error messages, invalid fields |
| Warning, conflict ("changed in the meantime")       | amber `--color-warning`         | Warning status bar only; never on an action button                       |
| Navigation state, focus, links, switch on           | rust `--color-brand`            | Active tab/link, focus ring, switch                                      |
| Dialog primary action "Speichern"                   | filled rust                     | Form dialog                                                              |

Amber is kept for the status bar tone: it reads as a warning, and since deactivate is rust, a
second amber control would again sit next to the accent and look like a near miss.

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
- Spacing is in rem on a 0.25 rem grid: page padding 1rem (`.main`), gaps 0.5/0.75/1rem, table
  cells 0.625rem x 0.75rem, dialog padding 1.25rem, form field gap 0.25rem.
- Radii: 0.5rem for icon buttons, inputs, status bar and dialogs; 0.25rem for text buttons in
  dialogs; 6px for phone cards; 999px for badges and the switch.
- Touch targets: interactive controls on list pages are at least 44 x 44 px (2.75rem).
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
3. Table (`VendorList`), then a visually hidden polite live region announcing the result count while
   a search term is set.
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
remembered. For large data sets this MUST be revisited (server-side) in the plan.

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
3. Data block: semantic `<dl>` as a grid, each term above its value (term muted 0.875rem semibold),
   two columns from 768 px, one column below, max width 48 rem, no border of its own.
   The record name is NOT repeated here (the `h1` is the name); the document title and the back link
   must not repeat it visibly either.
4. Meta block: no visible heading; a `role="group"` with `aria-label` "Angelegt und zuletzt geändert"
   (the removed heading text) and a `<dl>` of who/when, between two 1px `--color-border` lines (top
   and bottom). These lines are the only separators between the data block, this block and the
   history, so there is exactly one line on each side.
5. Related data as a `<section>` with an `h2` (for example the expanded history, section 5a). Lists of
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
  and a muted count line such as "12 aktive Lieferanten" ("1 aktiver Lieferant" in the singular). The
  count line keeps its height while loading; if the list cannot be read the tile simply has no count.
- Counts come from the existing list endpoints (items with `isActive`); the tile never blocks the page.
- Phone menu (burger): the top level lists the sections; the links of the current section appear
  indented below it as sub-entries (`SectionLinks` with `nested`). The desktop sidebar is unchanged and
  absent on the phone.

## 4. Feedback: status bar

Component `StatusBar` (fixed bottom, full width with 1rem side padding, safe-area aware, z-index
20, max 48rem, 1px tone border with 0.375rem left accent, tone tint background, soft shadow,
slide-in animation 0.2s that respects reduced motion).

- Two live regions are always in the DOM (empty when idle): success in `role="status"` (polite),
  warning and error in `role="alert"` (assertive).
- Each message has a tone icon (check circle, triangle, alert circle), text, and a 44 x 44 close
  button (`vendors.statusBar.close`).
- Success auto-dismisses after 6 s (`STATUS_AUTO_DISMISS_MS`); warning and error stay until closed
  or replaced by a newer message. A new message object restarts the timer even with equal text.
- Tones: success (green), warning (amber; stale ETag/conflict), error (red; "gone", save failed).
- Clicks pass through the empty strip around the message.

## 5. Dialogs

All dialogs are native `<dialog>` opened with `showModal()` (focus trap with Tab/Shift+Tab wrap,
Esc cancels, focus returns to the element that opened it, backdrop `rgb(46 29 20 / 0.4)`), width
`min(28rem, 100vw - 2rem)`, padding 1.25rem, `--color-bg`, 1px border, 0.5rem radius, title `h2`
referenced by `aria-labelledby`.

Add/edit form dialog (`VendorFormDialog`):

- Labelled fields (visible `<label>`, bold), optional hint below the field (muted, 0.875rem),
  `noValidate` with own validation and German messages.
- Errors appear at the field, in red, text only below the input; the input gets `aria-invalid="true"`
  and `aria-describedby` pointing at the error; the first invalid field is focused.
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

### 5a. History entry layout

One `<ol>`, newest first, one `<li>` per action (shared `HistoryList`). Inside the `<li>`, block lines:
a header line "date, time · **event** von name" (event bold, the `·` decorative and `aria-hidden`),
then one indented line per changed field: field label muted and semibold ("Name:"), old value muted
and struck through, the text arrow "→", new value semibold. `Created` lists the new values only.
Entries have 0.625 rem vertical padding and a 1px `--color-border` separator; text wraps
(`overflow-wrap: anywhere`). Colour and strike-through are never the only cue (arrow and field label
are text). Used on the details page (expanded, under an `h2`); the edit dialog shows no history.

## 6. Icons

- Inline SVG components in `frontend/src/sections/admin/vendors/Icons.tsx`; no icon dependency
  (constitution Principle II). Stroke icons on a 24 x 24 viewBox, `stroke="currentColor"`, width 2,
  round caps and joins, `aria-hidden="true"`, `focusable="false"`.
- Default size 24 px (inside 44 x 44 buttons and in the status bar); a `size` prop exists for other
  sizes. Set: pencil (edit), pause circle (deactivate), counter-clockwise arrow (reactivate), trash
  (delete), truck, percent, book, tag (admin tiles), plus (add), check circle, alert triangle, alert circle, close.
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
- Numbers and dates use German formats (decimal comma, `Intl` with `de-DE`).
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
   widths, banding, inline badge, right-aligned numeric and action columns, card layout < 768px.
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
- Tests: `frontend/tests/unit/vendors/`, `frontend/tests/e2e/vendors-us*.spec.ts`
