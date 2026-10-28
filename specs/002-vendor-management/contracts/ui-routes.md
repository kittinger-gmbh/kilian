# UI Contract: Vendor Management (Lieferanten)

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

Extends [001's UI contract](../../001-app-foundation/contracts/ui-routes.md); shell layout, phone menu
and error pages are unchanged.

## Routes

| Route | Permission | Renders |
|---|---|---|
| `/admin` | `sections.admin.view` | unchanged Admin landing page; the sidebar now lists "Lieferanten" |
| `/admin/lieferanten` | `vendors.manage` | vendor management (title "Lieferanten – kilian") |
| `/admin/lieferanten/:id` | `vendors.manage` | vendor details page (title "{vendor name} – KILIAN", fallback "Lieferant – KILIAN") |
| `/admin/lieferanten` and `/admin/lieferanten/:id` as User | — | "Kein Zugriff" page (FR-002), no vendor request is sent. Users can read vendors only through the API (`vendors.view`). |

The routes are bookmarkable, reloadable and work with back/forward (FR-001). The "Admin" tab and the
"Lieferanten" sidebar link stay marked as current on `/admin/lieferanten` and on the details page.
Links use client-side navigation; the test-auth persona (`?as=`) is kept in `sessionStorage`, so links need no query.

## Admin sidebar

- Desktop: `<aside aria-label="Aktionen">` contains a list with one link "Lieferanten" →
  `/admin/lieferanten`, with `aria-current="page"` when active.
- Phone: the same link inside the existing sidebar dialog ("Aktionen anzeigen"); choosing it navigates
  and closes the dialog.

## Vendor management page

Top to bottom:

1. `<h1>` "Lieferanten".
2. List toolbar directly above the table (one row): search field (left, `<input type="search">`, visually hidden
   label "Lieferanten suchen", placeholder "Name suchen") and, right-aligned, the switch "Deaktivierte
   anzeigen" (`<input type="checkbox" role="switch">` drawn as a switch: keyboard operable with Space,
   state announced as on/off; off on every visit, FR-019; component state only, nothing persisted).
   A visually hidden polite region announces the result count while a search term is set
   (`vendors.resultCount.*`). At the right end, after the switch, the add button: icon button (plus,
   44 × 44 px, filled green (`--color-success`, hover `--color-success-hover`) with white icon (6.39 : 1), `aria-label` and `title` `vendors.add`), its right
   edge level with the row action buttons. On phones the search takes the full first line; switch and
   add button share the second line (add right-aligned). Focus returns to it after the add dialog
   closes.
3. One of:
   - **Loading**: "Wird geladen …".
   - **Load error**: the existing `error.network.*` / `error.unexpected.*` texts with "Erneut versuchen".
   - **No vendors at all** (FR-020): `vendors.empty` (message only; the add button in the toolbar is always visible).
   - **Only deactivated vendors, switch off, empty search** (US3-6): `vendors.onlyInactive`.
   - **Search term not empty and nothing matches** (with either switch position): `vendors.noResults`.
     The search and switch stay available.
   - **The list**.
4. Status bar (fixed to the bottom of the viewport, see below).

The page has bottom padding so the status bar never hides the last rows.

### Search

- Client-side filter on the loaded list: `name.toLocaleLowerCase("de").includes(term)` with the term
  trimmed and lower-cased. Only the name is searched, never the calculation factor.
- Combined with the switch: a vendor is listed if the switch allows its status **and** its name matches.
- The term is component state only (not persisted, not in the URL); it is empty on every visit. The
  native clear button of `type="search"` clears it.

### Status bar

- Reusable `StatusBar` component (`sections/admin/vendors/StatusBar.tsx`), `position: fixed` at the
  bottom of the viewport, full width with side padding and `env(safe-area-inset-bottom)` padding; the
  message box is at most 48 rem wide and centred. Empty regions are always in the DOM.
- Two live regions: `role="status"` (polite) for successes and `role="alert"` for warnings and errors.
- Tones, each with an icon and text (never colour alone): success (green, check icon) for
  created/saved/deactivated/reactivated/deleted; warning (amber, triangle icon) for `vendors.conflict`;
  error (red, alert icon) for `vendors.gone` and `vendors.saveFailed`.
- Successes disappear after 6 s; warnings and errors stay until the close button (accessible name
  `vendors.statusBar.close`, "Meldung schließen") is used or a newer message replaces them. A new
  message restarts the timer. Slide-in animation is disabled under `prefers-reduced-motion`.

### List

- Desktop (≥ 768 px): `<table>` with caption "Lieferanten" (visually hidden) and columns **Name**,
  **Kalkulation** (right-aligned, "2,50"), **Aktionen** (header and cells right-aligned). There is no
  Status column: a deactivated vendor shows the "Deaktiviert" badge (`vendors.status.inactive`, text)
  inline after its name in the Name cell (gap 0.5 rem, wraps for long names). The columns and their
  widths are the same with the switch on or off (fixed table layout). Rows are banded: every second row uses `--color-row-alt`.
- Phone (< 768 px): each row is a stacked card (CSS only, same markup): name on its own line (wraps,
  never overflows), the badge right after the name (wrapping below if needed), then "Kalkulation 2,50", and the action buttons in a right-aligned
  row at the bottom of the card. Cards keep the banding (alternating background) and a border. No
  horizontal page scrolling at 360 px (FR-022).
- The vendor name is a link (`<Link>`/`<a href="/admin/lieferanten/{id}">`, FR-028): bold like before,
  rust (`--color-brand`) and underlined (thicker on hover), standard focus ring; its accessible name is the
  vendor name and the badge stays beside it; long names wrap.
- Sorted by name, ignoring capitalisation (server order, FR-018).
- Deactivated vendors carry a badge with the text "Deaktiviert" (not colour alone, FR-019).
- Actions per row are icon-only buttons, 44 × 44 px with ~24 px inline SVG icons (`aria-hidden`), a
  1 px border and the standard focus ring. The accessible name (`aria-label`) includes the vendor and
  is also the tooltip (`title`), e.g. "Dekowelt GmbH bearbeiten". Colour supports, but never carries,
  the meaning (the icon shape and the name do):

  | Action | Icon | Colour token |
  |---|---|---|
  | Bearbeiten | pencil | `--color-info` (blue) |
  | Deaktivieren | pause in a circle | `--color-brand` (accent rust, exactly the app accent) |
  | Reaktivieren | counter-clockwise arrow | `--color-success` (green) |
  | Löschen | trash can | `--color-danger` (red) |

- After deactivating while the toggle is off, the row disappears and focus moves to the next row's first
  action (or to the add button if none is left).

### Add / edit dialog

- Native modal `<dialog>` with `aria-labelledby` the title "Lieferant hinzufügen" / "Lieferant bearbeiten".
- Fields: "Name" (text, `maxlength` not set so the server message is shown, autocomplete off) and
  "Kalkulation" (text, `inputmode="decimal"`, hint "z. B. 2,5").
- Edit only: the dialog loads `getVendor` (values, ETag). Below the fields, deactivated vendors show
  "Status: Deaktiviert" as text. No created/last-changed lines and no history (FR-012e).
- Buttons: "Speichern" (primary), "Abbrechen". Esc = cancel. Focus starts on "Name"; on close it
  returns to the button that opened the dialog.
- Client-side checks mirror the server (required, ≤ 100 characters, factor format/range/decimals) but
  the server is authoritative. Errors are shown at the field (`aria-invalid`, `aria-describedby`), focus
  moves to the first invalid field, entered values are kept (FR-014).
- While saving: "Speichern" is disabled and reads "Wird gespeichert …".
- **412**: the dialog stays open, shows `vendors.conflict` above the fields, and replaces the fields with
  the current values from `GET /api/vendors/{id}` (new ETag). The Admin can re-apply their change.
- **404**: dialog closes, `vendors.gone` in the status bar, list refreshed.
- **Network failure**: `vendors.saveFailed` in the dialog; values kept; "Speichern" can be pressed again.

### Created / last changed (details page only, FR-012e)

- The edit dialog shows **no** created/last-changed lines and **no history** (no `<details>`, no
  history request). Both are on the details page (see below).

### History list layout (details page, FR-029)

One `<ol>`, newest first, **one `<li>` per entry, i.e. per action** (one shared renderer, `HistoryList`).
Inside each `<li>`, block lines (`<div>`, not nested lists, so a row stays one list item):

1. Header line: "{date}, {time} · {event} von {name}" (`vendors.history.entry.when`, a decorative
   `·` with `aria-hidden`, the event from `vendors.history.event.*` in bold, `vendors.history.entry.by`).
   Example: "28.10.2026, 14:20 · Geändert von Max".
2. One line per changed field, indented: field label in muted semibold ("Name:", "Kalkulation:",
   "Status:"), then the old value (muted, struck through), the text arrow "→" and the new value
   (semibold): "Name: Papierhaus → PapierHaus", next line "Kalkulation: 2,50 → 2,80", next
   "Status: Aktiv → Deaktiviert". Factors as "2,50"; `isActive` as "Aktiv"/"Deaktiviert".
   `Created` lists only the new values, one per line ("Name: Dekowelt GmbH", "Kalkulation: 2,50",
   "Status: Aktiv"). A `Deleted` entry has no field lines.
3. Entries are separated by a 1 px `--color-border` line; text wraps (`overflow-wrap: anywhere`), no
   horizontal scrolling at 360 px. The arrow is text and the old value stays readable (muted 6.2 : 1),
   so colour and strike-through are never the only cue.

## Vendor details page (`/admin/lieferanten/:id`, FR-028, User Story 5)

Layout language of the list page (design guidelines, "Details page"). Top to bottom:

1. Back link "Zurück zu Lieferanten" (`vendors.details.back`, with a decorative "←") to
   `/admin/lieferanten`, 44 px high, rust, underlined.
2. Header row: `<h1>` with the vendor name (the only place the name is shown as text; the document
   title is "{vendor name} – KILIAN") and, when deactivated, the "Deaktiviert" badge (text, separated
   from the name by a space so the accessible name reads "Name Deaktiviert"). At the right, wrapping
   below the title on phones, the same 44 x 44 px `RowActionButton`s as in the list: edit (pencil, opens
   the edit dialog), deactivate (pause) or reactivate (counter-clockwise arrow), delete (trash), each with
   `aria-label` and `title` ("{name} bearbeiten" ...).
3. Data block: `<dl>` grid (term above value, two columns from 768 px, one below) with **Kalkulation**
   ("2,50") and **Status** ("Aktiv"/"Deaktiviert"); no Name row.
4. `<div role="group">` with `aria-label` "Angelegt und zuletzt geändert" (`vendors.details.stamps`) and
   no visible heading, between two 1 px `--color-border` lines (top and bottom), with a `<dl>`:
   **Angelegt** and **Zuletzt geändert**, each "{date}, {time} von {name}". The data block above
   has no border of its own.
5. `<section>` with `<h2>` "Verlauf" and the history list (layout above), expanded, loaded when the
   page loads (no `<details>`); a failure shows `vendors.history.loadFailed` and "Erneut versuchen".
6. `StatusBar` (as on the list page); the page has 6 rem bottom padding.

Actions (reuse of the list's dialogs, `useVendorApi` writes without touching the list):

- **Edit**: `VendorFormDialog` in edit mode; after a save the page re-reads vendor and history and shows
  `vendors.saved`. 404 -> list with `vendors.gone`.
- **Deactivate / reactivate**: the shared confirmation dialog (`kind="deactivate"|"reactivate"`); on
  success `vendors.deactivated` / `vendors.reactivated` in the status bar and the page is re-read.
- **Delete**: the shared confirmation dialog; on success navigate to `/admin/lieferanten` with the
  router state `{ statusMessage }`; the list page shows `vendors.deleted` once and clears the state.
- **412** (all actions): `vendors.conflict` (warning) and the vendor is re-read. **404**: navigate to
  the list with `vendors.gone` (error). Network failure: the dialog stays open with its error.

States: loading ("Wird geladen …", back link and `<h1>` "Lieferant"); 404 on load ->
`vendors.details.gone` (`role="alert"`) with the back link; other errors -> `error.network.body` or
`error.unexpected.body` with "Erneut versuchen". Data: `GET /api/vendors/{id}` and
`GET /api/vendors/{id}/history`; no list request is made on this page. The page sets the document
title itself once the name is known (the route handle supplies the fallback "Lieferant – KILIAN").

### Delete confirmation

- `<dialog role="alertdialog">` titled "Lieferant löschen?", text `vendors.delete.body` naming the vendor.
- Buttons: "Abbrechen" (focused first) and "Endgültig löschen" (danger style).
- After success: `vendors.deleted` in the status bar, list refreshed.
- 412 → `vendors.conflict` (warning), list refreshed; 404 → `vendors.gone` (error), list refreshed.

### Status actions from the list

- The row icon buttons only open the shared confirmation dialog (`DeleteVendorDialog` with
  `kind="deactivate"|"reactivate"`; native `<dialog role="alertdialog">`, focus on "Abbrechen",
  Tab trap, Esc cancels, focus returns to the row button; stays open with `vendors.saveFailed` on a
  network failure; closes after success, 412 or 404). Deactivate: `vendors.deactivate.*` (rust
  confirm button "Deaktivieren", `--color-brand`); reactivate: `vendors.reactivate.*` (green "Reaktivieren"). The pair stays distinguishable without colour by icon
  (pause vs. counter-clockwise arrow) and accessible name.
  Cancel sends nothing.
- On confirm the `PUT .../active` call uses the row's `etag`. Success → `vendors.deactivated` / `vendors.reactivated` in the status bar.
  412 → `vendors.conflict` (warning) and list refreshed; 404 → `vendors.gone` (error) and list
  refreshed; network failure → `vendors.saveFailed` (error).

## German texts (new keys)

| Key | Text |
|---|---|
| nav.admin.vendors | Lieferanten |
| vendors.title | Lieferanten |
| vendors.add | Lieferant hinzufügen |
| vendors.showInactive | Deaktivierte anzeigen |
| vendors.empty | Es sind noch keine Lieferanten angelegt. |
| vendors.onlyInactive | Es gibt nur deaktivierte Lieferanten. Aktivieren Sie „Deaktivierte anzeigen“, um sie zu sehen. |
| vendors.noResults | Keine Lieferanten gefunden. |
| vendors.search.label | Lieferanten suchen |
| vendors.search.placeholder | Name suchen |
| vendors.resultCount.one | 1 Lieferant angezeigt. |
| vendors.resultCount.other | {count} Lieferanten angezeigt. |
| vendors.statusBar.close | Meldung schließen |
| vendors.column.name | Name |
| vendors.column.factor | Kalkulation |
| vendors.column.actions | Aktionen |
| vendors.status.active | Aktiv |
| vendors.status.inactive | Deaktiviert |
| vendors.deactivate.title | Lieferant deaktivieren? |
| vendors.deactivate.body | {name} wird deaktiviert. Bei neuen Artikeln kann dieser Lieferant nicht mehr ausgewählt werden. Vorhandene Artikel und Bestände bleiben unverändert, und der Lieferant kann jederzeit wieder aktiviert werden. |
| vendors.deactivate.confirm | Deaktivieren |
| vendors.reactivate.title | Lieferant reaktivieren? |
| vendors.reactivate.body | {name} wird wieder aktiviert und kann bei neuen Artikeln wieder ausgewählt werden. |
| vendors.reactivate.confirm | Reaktivieren |

`vendors.column.status` ("Status") was removed because the Status column no longer exists.
| vendors.action.edit.label | {name} bearbeiten (accessible name and tooltip of the icon button) |
| vendors.action.deactivate.label | {name} deaktivieren |
| vendors.action.reactivate.label | {name} reaktivieren |
| vendors.action.delete.label | {name} löschen |
| vendors.form.addTitle | Lieferant hinzufügen |
| vendors.form.editTitle | Lieferant bearbeiten |
| vendors.form.name | Name |
| vendors.form.factor | Kalkulation |
| vendors.form.factorHint | z. B. 2,5 |
| vendors.form.save | Speichern |
| vendors.form.saving | Wird gespeichert … |
| vendors.form.cancel | Abbrechen |
| vendors.form.statusInactive | Status: Deaktiviert |
| vendors.error.name.required | Bitte geben Sie einen Namen ein. |
| vendors.error.name.tooLong | Der Name darf höchstens 100 Zeichen lang sein. |
| vendors.error.name.invalidCharacters | Der Name darf keine Zeilenumbrüche oder Steuerzeichen enthalten. |
| vendors.error.name.duplicate | Es gibt bereits einen Lieferanten mit diesem Namen. |
| vendors.error.factor.required | Bitte geben Sie die Kalkulation als Zahl ein, z. B. 2,5. |
| vendors.error.factor.outOfRange | Die Kalkulation muss zwischen 1,00 und 9,99 liegen. |
| vendors.error.factor.tooManyDecimals | Die Kalkulation darf höchstens zwei Nachkommastellen haben. |
| vendors.conflict | Dieser Lieferant wurde inzwischen geändert. Die aktuellen Werte werden angezeigt. |
| vendors.details.title | Lieferant |
| vendors.details.back | Zurück zu Lieferanten |
| vendors.details.status | Status |
| vendors.details.stamps | Angelegt und zuletzt geändert |
| vendors.details.created | Angelegt |
| vendors.details.lastChanged | Zuletzt geändert |
| vendors.details.stamp | {date}, {time} von {name} |
| vendors.details.gone | Diesen Lieferanten gibt es nicht mehr. |
| vendors.gone | Diesen Lieferanten gibt es nicht mehr. Die Liste wurde aktualisiert. |
| vendors.saveFailed | Speichern ist fehlgeschlagen. Bitte prüfen Sie die Verbindung und versuchen Sie es erneut. |
| vendors.created | Lieferant „{name}“ wurde angelegt. |
| vendors.saved | Lieferant „{name}“ wurde gespeichert. |
| vendors.deactivated | Lieferant „{name}“ wurde deaktiviert. |
| vendors.reactivated | Lieferant „{name}“ wurde reaktiviert. |
| vendors.deleted | Lieferant „{name}“ wurde gelöscht. |
| vendors.delete.title | Lieferant löschen? |
| vendors.delete.body | Möchten Sie den Lieferanten „{name}“ wirklich löschen? Das kann nicht rückgängig gemacht werden. |
| vendors.delete.confirm | Endgültig löschen |
| vendors.history.title | Verlauf |
| vendors.history.entry.when | {date}, {time} |
| vendors.history.entry.separator | · |
| vendors.history.entry.by | von {name} |
| vendors.history.field.label | {field}: |
| vendors.history.arrow | → |
| vendors.history.event.Created | Angelegt |
| vendors.history.event.Changed | Geändert |
| vendors.history.event.Deactivated | Deaktiviert |
| vendors.history.event.Reactivated | Reaktiviert |
| vendors.history.event.Deleted | Gelöscht |
| vendors.history.field.name | Name |
| vendors.history.field.calculationFactor | Kalkulation |
| vendors.history.field.isActive | Status |
| vendors.history.loadFailed | Der Verlauf konnte nicht geladen werden. |

Reserved for the article feature (not added now): `vendors.error.hasArticles` — "Der Lieferant hat
noch {count} Artikel und kann nicht gelöscht werden. Sie können ihn deaktivieren oder zuerst alle seine
Artikel löschen." (FR-012b).
