# UI Contract: Vendor Management (Lieferanten)

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

Extends [001's UI contract](../../001-app-foundation/contracts/ui-routes.md); shell layout, phone menu
and error pages are unchanged.

## Routes

| Route | Permission | Renders |
|---|---|---|
| `/admin` | `sections.admin.view` | unchanged Admin landing page; the sidebar now lists "Lieferanten" |
| `/admin/lieferanten` | `vendors.manage` | vendor management (title "Lieferanten – kilian") |
| `/admin/lieferanten` as User | — | "Kein Zugriff" page (FR-002), no vendor request is sent. Users can read vendors only through the API (`vendors.view`). |

The route is bookmarkable, reloadable and works with back/forward (FR-001). The "Admin" tab stays
marked as current on `/admin/lieferanten`.

## Admin sidebar

- Desktop: `<aside aria-label="Aktionen">` contains a list with one link "Lieferanten" →
  `/admin/lieferanten`, with `aria-current="page"` when active.
- Phone: the same link inside the existing sidebar dialog ("Aktionen anzeigen"); choosing it navigates
  and closes the dialog.

## Vendor management page

Top to bottom:

1. `<h1>` "Lieferanten".
2. Toolbar: button "Lieferant hinzufügen" (primary) and checkbox "Deaktivierte anzeigen" (off on every
   visit, FR-019).
3. Live region (`role="status"`, polite) for confirmations (FR-015).
4. One of:
   - **Loading**: "Wird geladen …".
   - **Load error**: the existing `error.network.*` / `error.unexpected.*` texts with "Erneut versuchen".
   - **No vendors at all** (FR-020): `vendors.empty` and the add button.
   - **Only deactivated vendors, toggle off** (US3-6): `vendors.onlyInactive`.
   - **The list**.

### List

- Desktop (≥ 768 px): `<table>` with caption "Lieferanten" (visually hidden) and columns **Name**,
  **Kalkulation** (right-aligned, "2,50"), **Status** (only while the toggle is on), **Aktionen**.
- Phone (< 768 px): each row is a stacked card (CSS only, same markup): name on its own line (wraps,
  never overflows), then "Kalkulation 2,50", status badge, and the action buttons. No horizontal page
  scrolling at 360 px (FR-022).
- Sorted by name, ignoring capitalisation (server order, FR-018).
- Deactivated vendors carry a badge with the text "Deaktiviert" (not colour alone, FR-019).
- Actions per row (buttons, each with an accessible name including the vendor, e.g.
  `aria-label="Dekowelt GmbH bearbeiten"`): "Bearbeiten", "Deaktivieren" or "Reaktivieren", "Löschen".
- After deactivating while the toggle is off, the row disappears and focus moves to the next row's first
  action (or to the add button if none is left).

### Add / edit dialog

- Native modal `<dialog>` with `aria-labelledby` the title "Lieferant hinzufügen" / "Lieferant bearbeiten".
- Fields: "Name" (text, `maxlength` not set so the server message is shown, autocomplete off) and
  "Kalkulation" (text, `inputmode="decimal"`, hint "z. B. 2,5").
- Edit only: the dialog loads `getVendor` (values, ETag, created/last changed). Below the fields, the
  history section (see below); the full history is fetched only when "Verlauf" is opened. Deactivated vendors show "Status: Deaktiviert" as text.
- Buttons: "Speichern" (primary), "Abbrechen". Esc = cancel. Focus starts on "Name"; on close it
  returns to the button that opened the dialog.
- Client-side checks mirror the server (required, ≤ 100 characters, factor format/range/decimals) but
  the server is authoritative. Errors are shown at the field (`aria-invalid`, `aria-describedby`), focus
  moves to the first invalid field, entered values are kept (FR-014).
- While saving: "Speichern" is disabled and reads "Wird gespeichert …".
- **412**: the dialog stays open, shows `vendors.conflict` above the fields, and replaces the fields with
  the current values from `GET /api/vendors/{id}` (new ETag). The Admin can re-apply their change.
- **404**: dialog closes, `vendors.gone` in the live region, list refreshed.
- **Network failure**: `vendors.saveFailed` in the dialog; values kept; "Speichern" can be pressed again.

### History section (edit dialog, FR-012e)

- Always visible: "Erstellt am {date} von {name}" and "Zuletzt geändert am {date}, {time} von {name}",
  from `created` / `lastChanged` of `getVendor` (Admins always get `by`). Date `dd.MM.yyyy`, time
  `HH:mm`, browser time zone (US2-7).
- Below: a native `<details>` with `<summary>` "Verlauf", **collapsed** every time the dialog opens. The
  first time it is opened it loads `getVendorHistory` (showing "Wird geladen …" meanwhile).
- Expanded, it shows an `<ol>` of all entries, newest first, **one row (`<li>`) per entry, i.e. per
  action**:
  - "{date}, {time} – {event} von {name}", event from `vendors.history.event.*`;
  - followed, in the same row, by all changes of that action joined with ", ":
    "Name: Papierhaus → PapierHaus, Kalkulation: 2,50 → 2,80". Field labels "Name", "Kalkulation",
    "Status"; factors as "2,50"; `isActive` as "Aktiv"/"Deaktiviert". `Created` shows only the new values
    ("Name: Dekowelt GmbH, Kalkulation: 2,50, Status: Aktiv").
  - The changes text may wrap inside the row on narrow screens; it never becomes separate rows.
  - A `Deleted` entry cannot appear here (deleted vendors cannot be edited).
- Long histories scroll inside the dialog; on phones the dialog body scrolls, the page does not.
- If the history fails to load, the fields are still editable; the section shows
  `vendors.history.loadFailed`. Closing and reopening the section retries.
- After a 412 refresh, "Erstellt/Zuletzt geändert" are updated and an opened history is reloaded.

### Delete confirmation

- `<dialog role="alertdialog">` titled "Lieferant löschen?", text `vendors.delete.body` naming the vendor.
- Buttons: "Abbrechen" (focused first) and "Endgültig löschen" (danger style).
- After success: `vendors.deleted` in the live region, list refreshed.
- 412 → `vendors.conflict`, list refreshed; 404 → `vendors.gone`, list refreshed.

### Status actions from the list

- No confirmation for deactivate/reactivate (reversible).
- Uses the row's `etag`. 412 → `vendors.conflict` in the live region and list refreshed; 404 →
  `vendors.gone` and list refreshed.

## German texts (new keys)

| Key | Text |
|---|---|
| nav.admin.vendors | Lieferanten |
| vendors.title | Lieferanten |
| vendors.add | Lieferant hinzufügen |
| vendors.showInactive | Deaktivierte anzeigen |
| vendors.empty | Es sind noch keine Lieferanten angelegt. |
| vendors.onlyInactive | Es gibt nur deaktivierte Lieferanten. Aktivieren Sie „Deaktivierte anzeigen“, um sie zu sehen. |
| vendors.column.name | Name |
| vendors.column.factor | Kalkulation |
| vendors.column.status | Status |
| vendors.column.actions | Aktionen |
| vendors.status.active | Aktiv |
| vendors.status.inactive | Deaktiviert |
| vendors.action.edit | Bearbeiten |
| vendors.action.edit.label | {name} bearbeiten |
| vendors.action.deactivate | Deaktivieren |
| vendors.action.deactivate.label | {name} deaktivieren |
| vendors.action.reactivate | Reaktivieren |
| vendors.action.reactivate.label | {name} reaktivieren |
| vendors.action.delete | Löschen |
| vendors.action.delete.label | {name} löschen |
| vendors.form.addTitle | Lieferant hinzufügen |
| vendors.form.editTitle | Lieferant bearbeiten |
| vendors.form.name | Name |
| vendors.form.factor | Kalkulation |
| vendors.form.factorHint | z. B. 2,5 |
| vendors.form.save | Speichern |
| vendors.form.saving | Wird gespeichert … |
| vendors.form.cancel | Abbrechen |
| vendors.form.created | Erstellt am {date} von {name} |
| vendors.form.lastChanged | Zuletzt geändert am {date}, {time} von {name} |
| vendors.form.statusInactive | Status: Deaktiviert |
| vendors.error.name.required | Bitte geben Sie einen Namen ein. |
| vendors.error.name.tooLong | Der Name darf höchstens 100 Zeichen lang sein. |
| vendors.error.name.invalidCharacters | Der Name darf keine Zeilenumbrüche oder Steuerzeichen enthalten. |
| vendors.error.name.duplicate | Es gibt bereits einen Lieferanten mit diesem Namen. |
| vendors.error.factor.required | Bitte geben Sie die Kalkulation als Zahl ein, z. B. 2,5. |
| vendors.error.factor.outOfRange | Die Kalkulation muss zwischen 1,00 und 9,99 liegen. |
| vendors.error.factor.tooManyDecimals | Die Kalkulation darf höchstens zwei Nachkommastellen haben. |
| vendors.conflict | Dieser Lieferant wurde inzwischen geändert. Die aktuellen Werte werden angezeigt. |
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
| vendors.history.entry | {date}, {time} – {event} von {name} |
| vendors.history.change | {field}: {old} → {new} |
| vendors.history.value | {field}: {new} |
| vendors.history.separator | ,  (comma and space between the changes of one row) |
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
