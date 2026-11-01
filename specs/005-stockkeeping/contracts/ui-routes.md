# UI Contract: Stockkeeping (Lagerhaltung)

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

**Amended 2026-11-01** (decisions C1–C10 of the [change plan](../change-plan.md)): movements have no number and are named by
type and creation time; manufacturer number instead of article number in the lookup; delivery lookup flow with the EAN-miss
dialog and two create buttons; no status filter in the movement list; status badge on movement pages; article details in
groups with collapsible "Lagerbewegungen" and "Verlauf"; articles with stock cannot be deactivated; fixed header and sidebar;
admin tiles "{n} aktiv".

**Movement name** ("{Titel}" below): "{Typ} vom {dd.MM.yyyy}, {HH:mm}" from the creation time of the movement, in the
time zone of the other dates, for example "Lieferung vom 01.11.2026, 14:32". It is used for the titles of editor and
details page, the browser title, the messages for finalizing and discarding, the revert notes and the `aria-label`s of the
row actions. No number is shown anywhere.

Extends [004's UI contract](../../004-article-management/contracts/ui-routes.md) and follows
[design-guidelines.md](../../../.specify/memory/design-guidelines.md) sections 1–8; the additions of
research R13 (start tiles, movement editor, dialogs, quantity format) are written into the guidelines
(1.6.0) in the implementing PR. All texts live in `de.ts`; the German wording below is binding, the keys
are indicative (`stock.*`, `stockLocations.*`, `movementReasons.*`).

## Routes

| Route | Permission | Renders | Title |
|---|---|---|---|
| `/start` | `sections.start.view` | welcome + tiles | "Start – KILIAN" |
| `/start/lieferung` | `stockMovements.edit` | delivery editor, not yet saved | "Lieferung erfassen – KILIAN" |
| `/start/umlagern` | `stockMovements.edit` | transfer editor, not yet saved | "Umlagern – KILIAN" |
| `/start/korrektur` | `stockMovements.edit` | correction editor, not yet saved | "Korrektur – KILIAN" |
| `/start/lagerbewegungen` | `stockMovements.view` | movement list | "Lagerbewegungen – KILIAN" |
| `/start/lagerbewegungen/:id` | `stockMovements.view` | draft: its editor (read-only without `stockMovements.edit`); finalized: details page | "{Titel} – KILIAN" |
| `/admin/lagerorte` | `stockLocations.manage` | location list | "Lagerorte – KILIAN" |
| `/admin/lagerorte/:id` | `stockLocations.manage` | location details | "{name} – KILIAN" |
| `/admin/bewegungsgruende` | `movementReasons.manage` | reason list | "Bewegungsgründe – KILIAN" |
| `/admin/bewegungsgruende/:id` | `movementReasons.manage` | reason details | "{name} – KILIAN" |

- After the first save of a new movement, the route is **replaced** with `/start/lagerbewegungen/{id}`
  (no extra history entry), and focus stays where it was.
- Sidebar ("Aktionen") of Start: **Lieferung erfassen**, **Umlagern**, **Korrektur**, **Lagerbewegungen**;
  movement pages mark "Lagerbewegungen", new editors their own entry. Admin sidebar: … **Kategorien**,
  **Lagerorte**, **Bewegungsgründe**. On phones both appear as sub-entries (guidelines 3c).
- Query string of the list: `type`, `reasonId`, `from` (`location:<id>` or `vendor:<id>`), `to` (a location id), `page`. The page
  never sends `status` (the API parameter may stay for other clients); an old `status` in an address is dropped silently.
- Shell (C7): from 768 px the header and the sidebar stay in place and only the main element scrolls (it is the scroll
  container, guidelines 3); on phones the header stays at the top and the menu works as before. Sticky action bars, the status
  bar offset and focus scrolling (`scroll-margin-bottom`) refer to this scroll container; no page scrolls horizontally.

## Quantities

`Intl.NumberFormat("de-DE", { maximumFractionDigits: 3 })`: "15", "2,5", "1.234,125"; right-aligned,
`tabular-nums`. Changes with sign and a true minus: "+3", "−2". Entered with comma or point,
`inputmode="decimal"`, at most three decimals.

## Start page (`/start`)

- `h1` "Willkommen, {name}" (unchanged), then a tile grid (`IndexTile`, guidelines 3c), in sidebar order,
  only those the person may open:

  | Tile | Icon | Line below the title |
  |---|---|---|
  | Lieferung erfassen | package | "Ware vom Lieferanten einbuchen" |
  | Umlagern | arrows left-right | "Ware zwischen Lagerorten verschieben" |
  | Korrektur | sliders | "Bestand berichtigen" |
  | Lagerbewegungen | list | "{n} offen" / "1 offen" / "Keine offenen" (from `open-count`; nothing while loading) |

- Without any active location, the three entry tiles keep their place but show "Noch kein Lagerort
  angelegt" in muted text; opening one shows the same message in the editor with the link "Lagerorte
  anlegen" for Admins.

## Movement editor (`/start/lieferung`, `/start/umlagern`, `/start/korrektur`, drafts)

Layout (new guidelines section 3h):

1. `h1` "Lieferung erfassen" / "Umlagern" / "Korrektur" (drafts: "{Titel}"; revert drafts "Storno zu {Titel des
   Originals}" with a link to the original), followed by the badge "Offen" for a saved draft (style of the "Deaktiviert"
   badge, guidelines 3; not shown before the first save). Below, muted: "Begonnen von {by} am {date},
   zuletzt geändert von {by} am {date}" (drafts only).
2. **Header fields** (one row from 768 px, stacked below):
   - Delivery: **Lieferant** (searchable dropdown, "Bitte wählen", active vendors; a since-deactivated vendor stays
     shown as "{name} (deaktiviert)"), **Lagerorte** (checkbox group of active locations, at least one;
     unchecking one with counts asks "Lagerort entfernen?" / "Die {n} Mengen für „{name}“ werden
     entfernt." / "Entfernen").
   - Transfer: **Von** and **Nach** (searchable dropdowns, active locations; the other's choice is left out).
   - Correction: **Grund** (searchable dropdown, active Admin-created reasons, a restricted one with its direction:
     "Bruch (−)", "Fund (+)"; revert: the fixed text "Storno", no select). A line whose change goes against
     the reason's direction shows the `directionNotAllowed` message at the entered field and keeps
     "Abschließen" disabled (the message is the hint).
   - Text below, while incomplete: "Bitte zuerst Lieferant und Lagerort wählen." / "Bitte zuerst beide
     Lagerorte wählen." / "Bitte zuerst Grund und Lagerort wählen." The lookup field is disabled until then
     (a correction needs the reason and the location). Corrections: **Lagerort** (searchable dropdown) applies to
     the next line added; a loaded draft shows the location of its lines.
   - **Locked while lines exist** (change plan C11, C12): the delivery's **Lieferant**, the transfer's **Von** and
     **Nach**, and the correction's **Grund** and **Lagerort** are disabled (0.7 opacity, like EK/VK in the article
     form) with a muted hint below the field, referenced by `aria-describedby`: "Der Lieferant kann nicht geändert
     werden, solange Artikel erfasst sind." (vendor) / "Kann nicht geändert werden, solange Artikel erfasst sind."
     (the others; no hint on the fixed "Storno" reason). Removing the last line saves the draft at once and unlocks them as soon as the server has stored it without lines (the server compares with the stored draft, so a change of the header before that would be refused with `headerLocked`). The delivery's
     Lagerorte stay changeable. Refusals of a save: `vendorMismatch` marks the lines named ("Gehört nicht zum
     Lieferanten {name}."), keeps "Abschließen" disabled and is not a failed save (no "Nicht gespeichert", no retry; the
     marks go away with the next change of the document, e.g. removing the line); `headerLocked` shows the stored
     draft again with the status bar message "Die Angaben oben können nicht mehr geändert werden, weil Artikel erfasst
     sind. Der gespeicherte Stand wird angezeigt." A refused finalize with `vendorMismatch` marks the lines the same
     way.
3. **Lookup field**: label "Artikel suchen (EAN, Herstellerartikelnummer oder Name)", `inputmode="search"`,
   `enterkeyhint="search"`, autofocus once the header is complete, button "Suchen" (44 × 44, search icon).
   Enter always starts the lookup and never triggers anything else. While searching, the button shows a
   busy state; the field stays editable.
   - Fewer than 3 characters of text (EAN-shaped input excepted) → inline "Bitte mindestens 3 Zeichen eingeben.", no
     request, the input stays (C14).
   - EAN hit on a deactivated article → the **reactivation dialog** (below); with `articles.edit` missing the inline
     message "„{name}“ ist deaktiviert und kann nicht erfasst werden." and nothing is added (C13).
   - EAN hit → line added (or existing line focused: status bar info "„{name}“ ist bereits in der
     Liste."), field cleared, focus to the line's first count input.
   - Text hits (name or manufacturer number contains the input) → **lookup preview dialog** (below).
   - No hit → delivery: for a valid EAN the **EAN-miss dialog**, for text the **create prompt** (below);
     transfer/correction keep the inline message "Kein Artikel gefunden." and offer no creation.
   - Other vendor (delivery, EAN only) → inline error "Die EAN {ean} gehört zum Artikel „{name}“ von {vendor}."
     (name as link, opens in a new tab); no create offer.
   - Wrong check digit (8, 12 or 13 digits, spaces and hyphens ignored) → inline error "{input} ist keine
     gültige EAN." (`invalidEan`); nothing is searched, no create prompt, the input stays in the field.
4. **Lines table** (`table-layout: fixed`; caption visually hidden "Artikel dieser Lagerbewegung"):
   - Delivery: **Artikel** (name, "Deaktiviert" badge and the line error "Artikel deaktiviert – bitte entfernen."; no number),
     one column per chosen location (header = location name; input `aria-label` "{location}: Menge
     {article}"), **Summe**, remove.
   - Transfer: **Artikel**, **Bestand {Von}** (current stock at the source), **Menge**, remove.
   - Correction: **Artikel**, **Lagerort**, **Bestand**, **Neuer Bestand**, **Änderung**, remove; the two
     inputs fill each other; the one typed last is marked with the text "eingegeben" (small, muted).
   - Remove: trash icon button "{name} entfernen" (red, 44 × 44), no confirmation (autosaved, undo by
     adding again).
   - Per-line messages below the inputs (`aria-describedby`): transfer over stock "Nur {n} vorhanden.";
     correction below zero "Der Bestand kann nicht unter 0 fallen (aktuell {n})."; zero change "Bitte eine
     Änderung eingeben."; deleted article "Artikel gelöscht – bitte entfernen."; inactive location
     "Lagerort „{name}“ ist deaktiviert."
   - Empty: "Noch keine Artikel. Scannen oder suchen Sie oben einen Artikel."
   - Phone: cards; one labelled input per location.
   - Footer row: "{lines} Artikel, Summe {total}".
5. **Action bar** (sticky at the bottom of the scrolling main area; on phones full width): autosave status left (`role="status"`):
   "Wird gespeichert …", "Gespeichert", "Nicht gespeichert" + text button "Erneut versuchen" (error
   colour); right: "Verwerfen" (outline red; only once saved) and "Abschließen" (filled green). While the
   movement has a problem, "Abschließen" is disabled (greyed out, 0.5 opacity): a missing header field, no
   line, a line with a zero or invalid count, a decimal not yet confirmed, a transfer count above the stock at
   the source, a correction whose new count is below 0, or an open server field error. A muted hint under the
   button names the first problem (`aria-describedby`); a server field error is said at its field, so the
   hint then reads "Bitte die markierten Angaben prüfen.". The hint wraps inside the bar at 360 px. Leaving a
   decimal field opens its confirmation, so the button is released by the confirmation (section 5 "Decimal
   confirmation"). Refusals of the finalize itself (409, 412, 404, `notDraft`) work as before.
6. Leaving with unsaved changes: browser prompt / dialog "Änderungen noch nicht gespeichert" /
   "Wenn Sie die Seite jetzt verlassen, gehen die letzten Änderungen verloren." / "Verlassen" / "Bleiben".
   A sidebar link to another editor (or to "Lagerbewegungen") leaves the same way: each entry route and each
   draft address is a fresh editor, so no header or line carries over (only a pending save or a failed one asks).

### Dialogs

- **Lookup preview**: title "Treffer für „{input}“", table **Hersteller-Nr.**, **Name**, **Kategorie**, **EANs**,
  **Bestand** (transfer: at source; correction: at the chosen location; delivery: total); deactivated rows
  with badge; an article without manufacturer number shows "—". Order: manufacturer number equal to the input first,
  then by name. Arrow keys move the selection, Enter or click adds and closes; at most 20 rows, and above 20:
  "{n} Treffer, die ersten 20 werden angezeigt. Bitte die Suche genauer fassen." (C14). A deactivated row can be
  chosen; the choice opens the reactivation dialog. Delivery only: the two create buttons of the create prompt (outline) instead of "Keiner
  passt – neuen Artikel anlegen"; always "Abbrechen".
- **Reactivation dialog** (a deactivated article chosen in the preview or found by EAN, C13; ConfirmDialog, accent):
  title "Artikel deaktiviert", text "„{name}“ ist deaktiviert. Wieder aktivieren und hinzufügen?", buttons
  "Aktivieren und hinzufügen" and "Abbrechen". Confirming reads the article's current ETag and calls
  `PUT /api/articles/{id}/active` (`isActive: true`), then adds the line as for an active article; a failure keeps the dialog
  (standard failure text) and adds nothing. Only for people with `articles.edit`. Cancel adds nothing, the text stays.
- **EAN-miss dialog** (delivery, valid EAN, no article of the vendor): title "Kein Artikel gefunden", text "Keine
  Artikel mit der EAN {ean} bei {vendor}.", buttons "Nach Name oder Herstellerartikelnummer suchen" (runs the lookup
  with `mode=text` and the same input; the result opens the preview or the create prompt), "Neuen Artikel mit dieser
  EAN anlegen" (filled rust; creates as below with `ean`) and "Abbrechen" (keeps the input).
- **Create prompt** (delivery, text without a hit): title "Kein Artikel gefunden", text "Für „{input}“ gibt es bei
  {vendor} keinen Artikel.", buttons "Neuer Artikel mit Name „{input}“" (filled rust) and "Neuer Artikel mit
  Herstellerartikelnummer „{input}“" (filled rust), "Abbrechen" (keeps the input). A long input is cut with "…" in
  the button text only. They open `/artikelverwaltung/artikel/neu?vendorId=…&ean=…|name=…|manufacturerNumber=…&returnTo=…`
  (exactly one of the three presets); the form shows the info line "Der Artikel wird nach dem Speichern zur
  {Titel} hinzugefügt." (for example "… zur Lieferung vom 01.11.2026, 14:32 hinzugefügt.") and, after saving,
  returns; the editor shows the status bar success "Artikel „{name}“ wurde angelegt und hinzugefügt."
- **Decimal confirmation**: "Kommazahl bestätigen" / "Soll für „{article}“ die Menge {value} übernommen
  werden?" / "Übernehmen" (filled rust) / "Korrigieren" (outline; returns to the field with the value
  selected).
- **Finalize**: "Lieferung abschließen?" (Umlagerung / Korrektur / Storno) / summary: delivery "{lines}
  Artikel, insgesamt {total} Stück, in {locations}."; transfer "{lines} Artikel, insgesamt {total} Stück,
  von {from} nach {to}."; correction "{lines} Zeilen, Grund „{reason}“." ("1 Zeile, …" for one line) + "Danach kann die Lagerbewegung
  nicht mehr geändert werden." / "Abschließen" (filled green). Success "{Titel} wurde
  abgeschlossen." and the page becomes the details page.
- **Stock refusal** (409 `insufficientStock` / `stockChanged`): "Bestand hat sich geändert" with a list per
  line: "„{article}“ in {location}: vorhanden {available}" or "„{article}“ in {location}: Bestand war
  {base}, ist jetzt {current}; Änderung neu berechnet auf {change}." Buttons "Prüfen" (closes, lines
  marked) and, for `stockChanged` only, "Trotzdem abschließen" (saves the recalculated lines and
  finalizes again).
- **Discard**: "Lagerbewegung verwerfen?" / "{Titel} mit {lines} Artikeln wird gelöscht. Der Bestand
  ändert sich nicht." / "Verwerfen" (red). Success "{Titel} wurde verworfen." → list.

### Conflicts

- 412 on save: warning "Diese Lagerbewegung wurde inzwischen von {by} geändert. Der aktuelle Stand wird
  angezeigt." and the editor reloads.
- 404: error "Diese Lagerbewegung gibt es nicht mehr." → list. `notDraft`: info "Diese Lagerbewegung wurde
  inzwischen abgeschlossen." → details page.

## Lagerbewegungen (`/start/lagerbewegungen`)

- `h1` "Lagerbewegungen". Filters **Art** ("Alle", "Lieferung", "Umlagerung", "Korrektur"),
  **Grund**, **Von**, **Nach** (searchable dropdowns, section 3i of the design guidelines, incl.
  deactivated, marked). Art, Von, Nach and Grund stand in a filter row directly over their columns (a
  table of its own with the colgroup of the movement tables, above "Offen"/"Abgeschlossen"; it stays
  aligned whichever sections are shown and when nothing matches). **Von** is one dropdown: "Alle", then the
  group "Lagerorte", then the group "Lieferanten"; **Nach** lists the locations under the group "Lagerorte". They match what the table shows:
  Von = the delivery's vendor, the transfer's source or the correction locations that decrease stock;
  Nach = the delivery's locations, the transfer's destination or the correction locations that increase
  stock. "Filter zurücksetzen" has one place, the toolbar, with or without results; phone: all four
  filters stacked in the disclosure as in 3d (the count includes Von and Nach). There is no status filter; "Offen" and
  "Abgeschlossen" are always separate sections and every filter applies to both.
- Section `h2` **Offen ({n})** (left out when empty), then `h2` **Abgeschlossen**, each a table with
  the same columns and widths (`table-layout: fixed`, so the tables line up), without a number column:
  **Erstellt** ("Offen": creation, newest created first) / **Abgeschlossen** ("Abgeschlossen": finalization,
  newest first; `dd.MM.yyyy HH:mm`), ties by id; the date is a link to the movement, **Art**, **Von**, **Nach**,
  **Grund**, **Menge** (right), **Aktionen** (right, header on one line; 6.5 rem):
  a pencil "{Titel} bearbeiten" for drafts, an eye "{Titel} ansehen" for finalized movements. Von/Nach: vendor
  name, location names joined with ", ", "—" when none. Reverted rows show the muted text "storniert" after the date.
- "Abgeschlossen" has the count line "{n} Lagerbewegungen" and pagination as in 3d.
- Empty: "Es gibt noch keine Lagerbewegungen." with links to the three entry pages; no matches: "Keine
  Lagerbewegungen entsprechen den Filtern." (filters and reset stay in place).

## Movement details (finalized, `/start/lagerbewegungen/:id`)

Per guidelines 3a: "Zurück"; `h1` "{Titel}" followed by the status badge: "Abgeschlossen", or "Storniert" once a
finalized revert exists (a revert draft leaves "Abgeschlossen"); action "Stornieren" (rust, with
`stockMovements.edit`, hidden when reverted); data block **Art**, **Grund**, **Lieferant** / **Von** /
**Nach** / **Lagerorte**, **Abgeschlossen** (date, by), **Storniert durch {Titel}** / **Storno in Vorbereitung** /
**Storno zu {Titel}** (links); lines table read-only (same columns, no inputs); stamps block; `h2` "Verlauf"
(field labels: Lieferant, Lagerorte, Von, Nach, Grund, Storno zu; line entries "Artikel hinzugefügt:
{name} ({quantities})", "Artikel entfernt: {name}", "{name}: {old} → {new}"; events "Angelegt",
"Geändert", "Abgeschlossen", "Verworfen").
- "Stornieren" → confirmation "Lagerbewegung stornieren?" / "Es wird eine Korrektur mit dem Grund
  „Storno“ vorbereitet, die die Wirkung von {Titel} auf den Bestand aufhebt. Sie können sie prüfen,
  bevor Sie sie abschließen." / "Storno vorbereiten" → navigates to the new draft.
- `alreadyReverted`: info "Für diese Lagerbewegung gibt es bereits ein Storno ({Titel})." with link.

## Articles (changed)

- **Artikelliste**: no number column; the manufacturer number is the muted second line "Hersteller-Nr. {number}" of the **Lieferant** cell (nothing when
  none; the sort is by name, then id); widths from 768 px: Lieferant 10 rem, Kategorie 11, VK brutto 9 (filters "von" and "bis"
  stacked), Bestand 8.5, Aktionen 11 (7.5 without delete); column **Bestand** (right, quantity format) before "Aktionen"; column filter
  **Bestand** (searchable dropdown "Alle", "Mit Bestand", "Ohne Bestand" in the filter row), query parameter `stock=inStock|noStock`.
- **Erweiterte Suche**: field **Herstellerartikelnummer** after "Name enthält" (hint "Enthält, Groß-/Kleinschreibung
  egal.", API `manufacturerNumber`; the result table shows it as the second line of the Lieferant cell); fields **Bestand** (radio "Alle", "Mit Bestand", "Ohne Bestand") and **Lagerort**
  (searchable dropdown "Alle Lagerorte" + all locations, deactivated marked; hint "Nur Artikel mit Bestand an
  diesem Lagerort."); result table column **Bestand** and, with a location, **Bestand {Lagerort}**.
- **Article details** (replaces 004's data block): after "Zurück" and the title with actions, the data stands in
  labelled groups (`section` with `h2`-level group titles in the style of the data block's terms, guidelines 3a) in a
  grid: one column on phones, two from 768 px, three from 1200 px. Groups: **Artikel** (Lieferant, Herstellerartikelnummer
  — "—" when none —, Kategorie, Status), **Preise** (EK netto, VK brutto), **EANs** (list as in the form, "Keine.").
  Then the created / last changed block, then:
  - `h2` "Bestand": table **Lagerort**, **Menge** (right), footer **Gesamt**; deactivated locations "(deaktiviert)";
    empty "Kein Bestand."
  - Collapsible section **Lagerbewegungen** (collapsed on opening; only with `stockMovements.view`; loaded on the first
    expansion with "Wird geladen …"; error with "Erneut versuchen"): table **Datum** (finalization,
    `dd.MM.yyyy HH:mm`), **Art**, **Grund**, **Lagerort**, **Änderung** (right, signed, "+3" / "−2"), **Aktionen** (eye
    link "{Titel} ansehen"); newest first; 50 per request, button "Weitere laden" while more exist; empty
    "Noch keine Lagerbewegungen." On phones rows become cards.
  - Collapsible section **Verlauf** (collapsed on opening; the history is read when the page loads as before).
  Collapsible pattern (guidelines 3a): the heading (level kept: `h2`) contains a button with a chevron, the title and
  `aria-expanded` / `aria-controls`; the panel is hidden while collapsed.
- **Article form**: field **Herstellerartikelnummer** (text, max 50, optional, hint "Optional. Pro Lieferant
  eindeutig.") directly after "Name"; presets from `vendorId` (vendor dropdown disabled with hint "Lieferant der
  Lieferung"), `ean`, `name`, `manufacturerNumber`; "Abbrechen" and "Speichern" return to `returnTo` when given.
- Deactivation refusal `hasStock`: list and details actions show the error "„{name}“ hat noch Bestand ({n}) und kann nicht
  deaktiviert werden." ({n} in quantity format); the confirmation dialog is closed.
- Delete refusal `hasStockMovements`: for n > 1 "„{name}“ hat {n} abgeschlossene Lagerbewegungen und kann
  nicht gelöscht werden. Sie können den Artikel stattdessen deaktivieren."; for n = 1 "„{name}“ hat 1
  abgeschlossene Lagerbewegung und kann nicht gelöscht werden. Sie können den Artikel stattdessen
  deaktivieren."

## Admin: Lagerorte and Bewegungsgründe

Vendor list pattern (guidelines 3, 3a, 5) with one field:

- List: `h1` "Lagerorte" / "Bewegungsgründe"; toolbar search "Lagerorte suchen" / "Bewegungsgründe
  suchen", switch "Deaktivierte anzeigen", add button "Neuer Lagerort" / "Neuer Bewegungsgrund"; table
  **Name**, **Aktionen** (edit, deactivate/reactivate, delete); reasons add the column **Erlaubt bei
  Korrekturen** ("Erhöhen und verringern (+/−)", "Nur erhöhen (+)", "Nur verringern (−)"; "—" on fixed
  reasons). Fixed reasons show the badge "Fest" (text) and no actions; their row has the muted note
  "Wird vom System verwaltet." (list and details page alike).
- Form dialog: "Neuer Lagerort" / "Lagerort bearbeiten" (field **Name**); "Neuer Bewegungsgrund" /
  "Bewegungsgrund bearbeiten" (field **Name** and the radio group **Erlaubt bei Korrekturen** with the
  three values above, "Erhöhen und verringern (+/−)" preselected). The details page of a reason shows the
  setting as a field below the status; its history lists changes of it.
- Details: name as title, **Status**, stamps, "Verlauf".
- Admin tiles: "Lagerorte" (map pin) and "Bewegungsgründe" (bookmark), count line "{n} aktiv" for every n ("0 aktiv",
  "1 aktiv"), like every admin tile (Lieferanten, Steuersätze, Erlöskonten, Kategorien, Lagerorte, Bewegungsgründe).

## Messages

| Code | Text |
|---|---|
| `name: required` / `tooLong` | "Bitte geben Sie einen Namen ein." / "Der Name darf höchstens 100 Zeichen lang sein." |
| `name: duplicate` | "Es gibt bereits einen Lagerort „{name}“." / "Es gibt bereits einen Bewegungsgrund „{name}“." |
| `hasStock` | "Am Lagerort „{name}“ liegt noch Bestand von {n} Artikeln. Bitte zuerst umlagern oder korrigieren." |
| `inUse` (location / reason) | "„{name}“ wird in {n} Lagerbewegungen verwendet und kann nicht gelöscht werden. Sie können ihn stattdessen deaktivieren." |
| `fixedReason` | "„{name}“ ist ein fester Bewegungsgrund und kann nicht geändert oder gelöscht werden." |
| `manufacturerNumberAssigned` (article) | "Die Herstellerartikelnummer ist beim Artikel „{name}“ bereits vergeben." (at the field; the name is a link) |
| `hasStock` (article) | "„{name}“ hat noch Bestand ({n}) und kann nicht deaktiviert werden." |
| `hasStockMovements` (vendor) | "Der Lieferant „{name}“ kommt in {n} Lieferungen vor und kann nicht gelöscht werden." |
| quantity `invalidNumber` / `outOfRange` / `tooManyDecimals` / `notPositive` | "Bitte eine Zahl eingeben, z. B. 3 oder 2,5." / "Höchstens 99.999,999." / "Höchstens drei Nachkommastellen." / "Die Menge muss größer als 0 sein." |
| `noLines` | "Bitte mindestens einen Artikel hinzufügen." |
| `incomplete` | "Bitte {Lieferant / Lagerorte / Von / Nach / Grund} wählen." |
| `locationInactive` | "Lagerort „{name}“ ist deaktiviert. Bitte einen anderen wählen." |
| reason `notAllowed` | "Dieser Grund kann für Korrekturen nicht gewählt werden." |
| `articleInactive` | "Artikel deaktiviert – bitte entfernen." (at the line; save and finalize) |
| `vendorMismatch` | "Gehört nicht zum Lieferanten {name}." (at the line) |
| `headerLocked` | "Die Angaben oben können nicht mehr geändert werden, weil Artikel erfasst sind. Der gespeicherte Stand wird angezeigt." (status bar) |
| `directionNotAllowed` | "Mit dem Grund „{name}“ kann der Bestand nur erhöht werden." / "… nur verringert werden." |
| no reason exists | "Es gibt noch keinen Bewegungsgrund für Korrekturen." + link "Bewegungsgründe" (Admins) |

## Accessibility and tests

Guidelines section 8 for every page and dialog. Additionally: the lookup field keeps focus after a miss
and moves it to the new line's input after a hit; the collapsible sections of the article details are operable by
keyboard (button with `aria-expanded`); every count input has a full accessible name (location
and article); the autosave status and the line count are polite live regions; the preview table is a
`listbox`-like grid operable with arrow keys and Enter; the sticky action bar never covers the focused
input (scroll margin). Playwright `stock-us1…us7` run in the `phone` and `desktop` projects with axe and
the horizontal-overflow check; the scanner is simulated with `keyboard.type(ean)` + `Enter` within 50 ms.
