# UI Contract: Inventory Count (Inventur)

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

**Run name** ("{Inventur}" below): "Inventur {Lagerort} zum {dd.MM.yyyy}", for example "Inventur Laden zum
31.12.2026". Used for page titles, the browser title, messages and the `aria-label`s of row actions.

Extends [005's UI contract](../../005-stockkeeping/contracts/ui-routes.md) and follows
[design-guidelines.md](../../../.specify/memory/design-guidelines.md) sections 1–8; the additions of research R14
are written into the guidelines (1.9.0) in the implementing PR. All texts live in `de.ts`; the German wording below
is binding, the keys are indicative (`inventory.*`). Quantities use the 005 format ("15", "2,5"), money the euro
format ("4,20 €").

## Routes

| Route | Permission | Renders | Title |
|---|---|---|---|
| `/inventur` | `inventory.view` | run list | "Inventur – KILIAN" |
| `/inventur/:id` | `inventory.view` | capture page ("Erfassung") | "{Inventur} – KILIAN" |
| `/inventur/:id/auswertung` | `inventory.view` | evaluation page ("Auswertung") | "Auswertung {Inventur} – KILIAN" |

- Header section "Inventur" (`sections.inventory.view`) after "Artikelverwaltung" (no icon, like every section); its sidebar
  has one entry **Inventuren** (the list). On phones as menu entry with sub-entry (guidelines 3c).
- A User opening a closed or booked run (404): "Diese Inventur ist nicht geöffnet." with the link "Zur Inventur-Übersicht".
- Query string of the evaluation: `view`, `article`, `vendorId`, `calculationFactor`, `valueBasis`, `stockFrom`,
  `stockTo`, `countedFrom`, `countedTo`, `differenceFrom`, `differenceTo`, `page`; of the capture page: `page`.

## Run list (`/inventur`)

- List page layout (guidelines 3). Toolbar: for Admins only the add button "Neue Inventur" (opens the run dialog);
  no search and no "Deaktivierte anzeigen" switch.
- Columns: **Stichtag** (`dd.MM.yyyy`), **Lagerort**, **Artikel** (right), **Inventurwert** (right, euro), **Status**
  (text: "Offen", "Geschlossen", "Ausgebucht"), actions.
- Actions per row: open runs a pencil link "{Inventur} öffnen" → `/inventur/{id}`; closed and booked runs an eye link
  "{Inventur} ansehen" → `/inventur/{id}/auswertung`; Admin on an open run: deactivate icon "{Inventur} schließen" (disabled before
  `closableFrom`, `title`/hint "Schließen ist ab dem {closableFrom} möglich."); on a closed run: reactivate icon
  "{Inventur} wieder öffnen". Both open the dialogs below.
- Empty: Admin "Noch keine Inventur angelegt."; User "Zurzeit ist keine Inventur geöffnet."

### Run dialog ("Neue Inventur" / "Inventur bearbeiten")

Form dialog (guidelines 5): **Lagerort** (searchable select of active locations, required), **Stichtag** (date input,
required; in add mode it defaults to today). When the run has entries both are shown read-only with the note "Ort
und Stichtag sind festgelegt, sobald gezählt wurde." Buttons "Anlegen"/"Speichern", "Abbrechen". After create the capture page opens.

## Run header (both run pages)

- `BackLink` "Zurück zur Inventur-Übersicht"; title "{Inventur}" with status badge "Offen" / "Geschlossen" /
  "Ausgebucht" (style of 3h).
- Tabs (links with `aria-current="page"`): **Erfassung** · **Auswertung**.
- Admin actions (header action row): "Bearbeiten" (pencil, opens the run dialog; not when booked), "Schließen" /
  "Wieder öffnen" (as in the list), "Löschen" (only without entries and not booked, delete confirmation).
- Below the title: "Stichtag 31.12.2026 · Bestand zum 31.12.2026, 23:59:59" (or "Aktueller Bestand – wird am
  31.12.2026 um 23:59:59 festgeschrieben") and, when booked, "Ausgebucht am {Datum} von {Name} · {Korrektur-Link}".

## Capture page (`/inventur/:id`, "Erfassung")

Open run:

- **EAN** field (`ScanField`, label "EAN scannen oder eingeben", focused on load; hint "Enter übernimmt."). Focus
  returns to it after every save, delete, dialog close, message, and after a click outside an interactive element
  (research R10).
- Checkbox **Automatikmodus** right of the field; hint "Jeder Scan zählt 1 Stück. Umschalten mit Alt+A." State per
  device.
- **Auto mode** on Enter: field cleared at once; success: status bar (success) "„{Artikel}“ +1" (deactivated:
  "„{Artikel}“ +1 (deaktiviert)"), success tone, new row on top. Failure: status bar (error) "Kein Artikel mit der EAN
  {ean} gefunden." or "{input} ist keine gültige EAN.", error tone.
- **Manual mode** on Enter: found → count dialog; not found or not an EAN → error tone and no-match dialog.
- Scans are processed in order; while requests are pending the field stays usable and a muted text "{n} Scans
  werden gespeichert …" is shown (`aria-live="polite"`).

Entries table below ("Erfasste Artikel", count line "{n} Einträge"), newest first ("1 Eintrag" for one), 25 per page with the 3d pagination:

| Column | Content |
|---|---|
| Artikel | name as link to the article ("Deaktiviert" badge where it applies); new rows: text badge "Neu" for 2 s |
| EAN | the first EAN, tabular; more EANs as a muted "+{n}" with all of them in the `title`; none: "–" |
| Lieferant | vendor name |
| EK netto | right, euro |
| Bewertung | right, euro; when adjusted: the pill "angepasst" at the left of the cell, the amount right-aligned (amount cell) |
| Anzahl | right, quantity |
| Aktionen | pencil "Eintrag {Artikel} bearbeiten" (count dialog with values), bin "Eintrag {Artikel} löschen" (confirmation "Eintrag „{Artikel}“ ({Anzahl}) löschen?") |

Closed or booked run: no field, checkbox and actions; note "Die Inventur ist geschlossen." / "Die Inventur ist
ausgebucht."

### Count dialog

Title "{Artikel}" (with "Deaktiviert" badge). Compact data list: Lieferant, Herstellerartikelnummer, Kategorie,
EK netto, VK brutto, **Kalkulation** ("2,50"). Fields:

- **Anzahl** (focused; on edit prefilled and selected; decimal input as 005; decimal confirmation as 005 FR-019).
- **Bewertung** (euro input, prefilled with the default), hint below: "Aus der gespeicherten Bewertung" or "Aus EK
  netto"; on edit of an adjusted entry: "Für diesen Eintrag angepasst".
- Checkbox **Bewertung merken** next to the valuation (unticked; disabled without `articles.edit`), hint "Speichert
  die Bewertung am Artikel und übernimmt sie in offene Inventuren."
- Enter in any field saves ("Speichern"); Escape / "Abbrechen" closes without saving. Field errors at the field
  ("Bitte eine Anzahl größer als 0 eingeben.", "Bitte eine Bewertung von 0,00 bis 99.999,99 € eingeben.") with error
  tone.
- Success message: "„{Artikel}“: {Anzahl} erfasst." plus, when remembered, " Bewertung gespeichert, {n} weitere
  Einträge angepasst." (singular "1 weiterer Eintrag angepasst"; without the second part when n = 0).

### No-match dialog

"Kein Artikel mit der EAN {ean} gefunden." (non-EAN input: "Kein Artikel zu „{input}“ gefunden."). Buttons
**Erweiterte Suche** (default, focused) and **Abbrechen**.

### Advanced search dialog

Wide dialog "Artikel suchen" with the criteria and result table of "Erweiterte Suche" (004/005, research R12); each
result row has the button "Auswählen" (Enter on the row picks it); picking opens the count dialog.

## Evaluation page (`/inventur/:id/auswertung`, "Auswertung")

- Summary block (labelled group): "Artikel {n}", "Gezählter Wert {€}", "Bestandswert {€}", "Wert der Differenzen
  {±€}", each "angezeigt / gesamt".
- `SegmentedControl` (radio group, label "Anzeige"): **Alle anzeigen** · **Nur Differenzen anzeigen** · **Nur Fehlende
  anzeigen**.
- Filter row (guidelines 3d toolbar, phone disclosure "Filter"): Artikel (text), Lieferant (select),
  Wert (select "Alle", "Bewertung", "EK netto"), Bestand, Gezählt, Differenz (each a von/bis range, one field with a popover, amended by 008);
  "Filter zurücksetzen". Count line "{n} von {total} Artikeln".
- Table, 50 per page:

| Column | Content |
|---|---|
| Artikel | name (link) and manufacturer number muted |
| EAN | as in the entries table |
| Lieferant | |
| Wert | right, euro (unit value); the basis "Bewertung" or "EK netto" is a pill at the left of the cell, the amount right-aligned |
| Bestand / **Bestand alt** (booked) | right, quantity, negative with "−" |
| Gezählt / **Bestand neu** (booked) | right |
| Differenz / **Korrektur** (booked) | right, signed ("+2", "−5", "0") |

An article counted at two or more valuations (`valuations` with 2+ groups) is a group of rows: the article row with
Artikel, EAN, Lieferant, Bestand and Differenz (Wert empty; Gezählt is the sum of the counts of all
valuations in bold) and one sub-row per valuation (Wert with the pill "angepasst" or the basis pill and the amount; Gezählt).
There is no sum row (amended by 008).
A single adjusted valuation shows "angepasst" and that value in the article row.

- Admin actions at the top: open run → "Inventur schließen" (deactivate icon/colour; disabled with hint before
  `closableFrom`); closed run → "Wieder öffnen" and the button **Differenzen ausbuchen** (outline rust like the other two); booked → link "Zur
  Korrektur vom 31.12.2026, 23:59".

### Dialogs

- **Schließen**: "{Inventur} schließen? Danach kann nicht mehr gezählt werden, bis die Inventur wieder geöffnet wird."
  Confirm "Schließen" (rust).
- **Wieder öffnen**: "{Inventur} wieder öffnen?" Confirm "Wieder öffnen" (green). When the revaluation preview is not
  empty, additionally (amber warning block): "Beim Wiederöffnen werden die Bewertungen folgender Artikel
  aktualisiert:" and a list "{Artikel}: {alt} → {neu} ({n} Einträge, "1 Eintrag" for one)".
- **Ausbuchen** (title "{Inventur} ausbuchen?"; the button stays "Differenzen ausbuchen"): "{n} Artikel werden korrigiert. Der Bestandswert ändert sich um {±€}." ("1 Artikel wird korrigiert." for one) Then "Danach
  kann die Inventur nicht mehr geöffnet werden." When `negativeStock` is not empty (amber warning block): "Bei
  folgenden Artikeln wird der Bestand in „{Lagerort}“ durch spätere Bewegungen negativ:" and "{Artikel}: niedrigster
  Bestand {Menge}". Confirm "Differenzen ausbuchen" (filled, red as an irreversible action), "Abbrechen".
  `bookingChanged`: the dialog content is replaced by the new numbers with the note "Die Zahlen haben sich
  geändert. Bitte erneut bestätigen."

## Camera scanner (every EAN field)

- `CameraScanButton` right of the field: icon button "Mit Kamera scannen" (camera icon), shown only when the page is
  secure, `getUserMedia` exists and a video input is present.
- `CameraScanDialog`: full-screen dialog "Kamera-Scanner" with the live rear-camera image, a centred frame and the
  hint "Barcode in den Rahmen halten."; buttons "Licht" (toggle, only with torch support) and "Kamera schließen"
  (also Escape). A recognised code shows "Erkannt: {digits}" (`aria-live="polite"`) and flashes the frame green when the
  article was found or counted, red when the code is unknown or refused; a queued Automatikmodus scan keeps it neutral
  until its answer arrives.
- Inventory with Automatikmodus: the dialog stays open; the status bar message and tone of each scan are shown
  above the camera image ("„{Artikel}“ +1" / error text). Same code again only after it left the view or 1,5 s.
  The `StatusBar` is rendered above the camera dialog (raised stacking order, same position and auto-dismiss), so
  each message stays visible while the camera remains open.
- Inventory without Automatikmodus: the dialog closes on the first code (camera off) and the count or no-match dialog
  follows; after "Speichern" the camera dialog opens again automatically ("camera session" remembered by the capture
  page until the camera is closed by hand or a dialog is cancelled).
- Movement editors: the dialog closes on the first code and the field's Enter flow continues (new movement line with
  focus on its count, lookup preview, the editor's messages).
- Article form, EAN list field: the dialog closes on the first code, which is added like typing it and "Hinzufügen"
  (same checks and messages); focus returns to the EAN input.
- Extended search (page and inventory search dialog), EAN field, and the article list search "Name oder EAN": the
  dialog closes on the first code, which fills the field; the search is not started.
- Messages: "Kein Kamerazugriff. Bitte den Zugriff in den Browsereinstellungen erlauben." (permission refused);
  "Die Kamera konnte nicht gestartet werden." (no device, in use by another app); "Der Kamera-Scanner wird geladen …"
  while the recogniser loads.
- On close, page hide or navigation the camera is switched off; focus returns to the field.

## Articles (changed)

- Article list (3d): the quick filter "Bestand" offers "Alle", "Mit Bestand", "Ohne Bestand", **"Negativer Bestand"**
  (`stock=negative` in the address).
- Article form (3e): field **Bewertung** (optional, euro) after VK brutto, hint "Wird bei der Inventur statt EK netto
  verwendet."
- Details page "Preise" group: "Bewertung" ("2,00 €" or "–").
- History label: "Bewertung".

## Stock (changed)

- A movement with `inventoryRun` is named "Korrektur vom {effectiveAt dd.MM.yyyy}, {HH:mm}" (`effectiveAt` of `StockMovement` and `MovementRef`; other movements by creation time); its details page shows
  "Aus {Inventur}" as link to the evaluation (Admins) or as text (Users).
- "Lagerbewegungen" (finalized section) and the article's "Lagerbewegungen" show and order by the effective time.

## Messages

| Code | German text |
|---|---|
| `hasInventoryEntries` (article delete, 409) | "„{Artikel}“ wurde in {n} Inventurzählungen erfasst und kann nicht gelöscht werden. Bitte deaktivieren." (singular for 1: "„{Artikel}“ wurde in einer Inventurzählung erfasst und kann nicht gelöscht werden. Bitte deaktivieren.") |
| `runExists` | "Für „{Lagerort}“ gibt es bereits die Inventur zum {Datum}." |
| `dateNotAfterBooked` | "Der Stichtag muss nach dem {Datum} liegen, dem Stichtag der letzten ausgebuchten Inventur für „{Lagerort}“." |
| `locked` | "Ort und Stichtag sind festgelegt, sobald gezählt wurde." |
| `hasEntries` | "Die Inventur enthält {n} Einträge und kann nicht gelöscht werden." |
| `notOpen` | "Die Inventur ist geschlossen. Es kann nicht mehr gezählt werden." (+ error tone, page switches to read-only) |
| `notClosed` | "Die Inventur ist nicht geschlossen." |
| `booked` | "Die Inventur ist bereits ausgebucht." |
| `tooEarly` | "Schließen ist ab dem {Datum} möglich." |
| `bookingChanged` | "Die Zahlen haben sich geändert. Bitte erneut bestätigen." |
| `noArticle` | "Kein Artikel mit der EAN {ean} gefunden." |
| `invalidEan` | "{input} ist keine gültige EAN." |
| `articleChanged` (412) | "Der Artikel wurde inzwischen geändert. Die aktuelle Bewertung wird angezeigt." |
| 412 entry / run | the existing "changed in the meantime" message; current state reloaded |
| network failure after 3 retries | "Scan konnte nicht gespeichert werden: {input}. Bitte erneut scannen." (+ error tone) |
| close / reopen / book done | "{Inventur} geschlossen." / "{Inventur} wieder geöffnet." / "Differenzen ausgebucht: {n} Artikel korrigiert." |

## Accessibility and tests

- Scan field: `<label>`; status bar announces every result (`role="status"` success, `role="alert"` error); tones
  never carry information alone.
- `SegmentedControl`: `role="radiogroup"`, arrow keys move and select, Tab enters/leaves the group.
- Keyboard-only journey per story (E2E): list → open run (Enter) → scan (type + Enter) → Tab to checkbox (Space) →
  table actions → dialogs (Enter/Escape) → evaluation toggle (arrows) → filters → booking dialog.
- axe checks for every page and dialog at 360 and 1280 px; no horizontal page scrolling (tables scroll inside their
  container as in 3d).
