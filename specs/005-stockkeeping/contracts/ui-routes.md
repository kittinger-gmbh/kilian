# UI Contract: Stockkeeping (Lagerhaltung)

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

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
| `/start/lagerbewegungen/:id` | `stockMovements.view` | draft: its editor (read-only without `stockMovements.edit`); finalized: details page | "{Typ} Nr. {number} – KILIAN" |
| `/admin/lagerorte` | `stockLocations.manage` | location list | "Lagerorte – KILIAN" |
| `/admin/lagerorte/:id` | `stockLocations.manage` | location details | "{name} – KILIAN" |
| `/admin/bewegungsgruende` | `movementReasons.manage` | reason list | "Bewegungsgründe – KILIAN" |
| `/admin/bewegungsgruende/:id` | `movementReasons.manage` | reason details | "{name} – KILIAN" |

- After the first save of a new movement, the route is **replaced** with `/start/lagerbewegungen/{id}`
  (no extra history entry), and focus stays where it was.
- Sidebar ("Aktionen") of Start: **Lieferung erfassen**, **Umlagern**, **Korrektur**, **Lagerbewegungen**;
  movement pages mark "Lagerbewegungen", new editors their own entry. Admin sidebar: … **Kategorien**,
  **Lagerorte**, **Bewegungsgründe**. On phones both appear as sub-entries (guidelines 3c).
- Query string of the list: `status`, `type`, `reasonId`, `locationId`, `vendorId`, `page`.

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

1. `h1` "Lieferung erfassen" / "Umlagern" / "Korrektur" (drafts: "{Typ} Nr. {number}"; revert drafts
   "Storno zu {Typ} Nr. {n}" with a link to the original). Below, muted: "Begonnen von {by} am {date},
   zuletzt geändert von {by} am {date}" (drafts only).
2. **Header fields** (one row from 768 px, stacked below):
   - Delivery: **Lieferant** (`<select>`, "Bitte wählen", active vendors; a since-deactivated vendor stays
     shown as "{name} (deaktiviert)"), **Lagerorte** (checkbox group of active locations, at least one;
     unchecking one with counts asks "Lagerort entfernen?" / "Die {n} Mengen für „{name}“ werden
     entfernt." / "Entfernen").
   - Transfer: **Von** and **Nach** (`<select>`, active locations; the other's choice is disabled).
   - Correction: **Grund** (`<select>`, active Admin-created reasons; revert: the fixed text "Storno",
     no select).
   - Text below, while incomplete: "Bitte zuerst Lieferant und Lagerort wählen." / "Bitte zuerst beide
     Lagerorte wählen." The lookup field is disabled until then. Corrections: **Lagerort** (`<select>`)
     sits next to the lookup field and applies to the next line added.
3. **Lookup field**: label "Artikel suchen (EAN, Artikelnummer oder Name)", `inputmode="search"`,
   `enterkeyhint="search"`, autofocus once the header is complete, button "Suchen" (44 × 44, search icon).
   Enter always starts the lookup and never triggers anything else. While searching, the button shows a
   busy state; the field stays editable.
   - EAN hit → line added (or existing line focused: status bar info "„{name}“ ist bereits in der
     Liste."), field cleared, focus to the line's first count input.
   - Text hits → **lookup preview dialog** (below).
   - No hit → delivery: **create prompt**; transfer/correction: inline message "Kein Artikel gefunden."
   - Other vendor (delivery) → inline error "Die EAN {ean} gehört zum Artikel „{name}“ von {vendor}." (name
     as link, opens in a new tab); no create prompt.
4. **Lines table** (`table-layout: fixed`; caption visually hidden "Artikel dieser Lagerbewegung"):
   - Delivery: **Artikel** (number · name, "Deaktiviert" badge, hint "Der Artikel ist deaktiviert."),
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
5. **Action bar** (sticky bottom; on phones full width): autosave status left (`role="status"`):
   "Wird gespeichert …", "Gespeichert", "Nicht gespeichert" + text button "Erneut versuchen" (error
   colour); right: "Verwerfen" (outline red; only once saved) and "Abschließen" (filled green). While the
   movement cannot be finalized, "Abschließen" stays enabled and, when pressed, focuses the first problem
   and shows the status bar error "Bitte die markierten Angaben prüfen."
6. Leaving with unsaved changes: browser prompt / dialog "Änderungen noch nicht gespeichert" /
   "Wenn Sie die Seite jetzt verlassen, gehen die letzten Änderungen verloren." / "Verlassen" / "Bleiben".

### Dialogs

- **Lookup preview**: title "Treffer für „{input}“", table **Nr.**, **Name**, **Kategorie**, **EANs**,
  **Bestand** (transfer: at source; correction: at the chosen location; delivery: total); deactivated rows
  with badge. Arrow keys move the selection, Enter or click adds and closes; above 50: "Weitere Treffer –
  bitte genauer suchen." Buttons "Keiner passt – neuen Artikel anlegen" (delivery only, outline) and
  "Abbrechen".
- **Create prompt** (delivery): "Kein Artikel gefunden" / "Für „{input}“ gibt es bei {vendor} keinen
  Artikel. Möchten Sie einen neuen Artikel anlegen?" / "Neuen Artikel anlegen" (filled rust) /
  "Abbrechen" (keeps the input). Opens `/artikelverwaltung/artikel/neu?vendorId=…&ean=…|name=…&returnTo=…`;
  the form shows the info line "Der Artikel wird nach dem Speichern zur Lieferung Nr. {n} hinzugefügt."
  and, after saving, returns; the editor shows the status bar success "Artikel „{name}“ wurde angelegt
  und hinzugefügt."
- **Decimal confirmation**: "Kommazahl bestätigen" / "Soll für „{article}“ die Menge {value} übernommen
  werden?" / "Übernehmen" (filled rust) / "Korrigieren" (outline; returns to the field with the value
  selected).
- **Finalize**: "Lieferung abschließen?" (Umlagerung / Korrektur / Storno) / summary: delivery "{lines}
  Artikel, insgesamt {total} Stück, in {locations}."; transfer "{lines} Artikel, insgesamt {total} Stück,
  von {from} nach {to}."; correction "{lines} Zeilen, Grund „{reason}“." + "Danach kann die Lagerbewegung
  nicht mehr geändert werden." / "Abschließen" (filled green). Success "{Typ} Nr. {n} wurde
  abgeschlossen." and the page becomes the details page.
- **Stock refusal** (409 `insufficientStock` / `stockChanged`): "Bestand hat sich geändert" with a list per
  line: "„{article}“ in {location}: vorhanden {available}" or "„{article}“ in {location}: Bestand war
  {base}, ist jetzt {current}; Änderung neu berechnet auf {change}." Buttons "Prüfen" (closes, lines
  marked) and, for `stockChanged` only, "Trotzdem abschließen" (saves the recalculated lines and
  finalizes again).
- **Discard**: "Lagerbewegung verwerfen?" / "{Typ} Nr. {n} mit {lines} Artikeln wird gelöscht. Der Bestand
  ändert sich nicht." / "Verwerfen" (red). Success "{Typ} Nr. {n} wurde verworfen." → list.

### Conflicts

- 412 on save: warning "Diese Lagerbewegung wurde inzwischen von {by} geändert. Der aktuelle Stand wird
  angezeigt." and the editor reloads.
- 404: error "Diese Lagerbewegung gibt es nicht mehr." → list. `notDraft`: info "Diese Lagerbewegung wurde
  inzwischen abgeschlossen." → details page.

## Lagerbewegungen (`/start/lagerbewegungen`)

- `h1` "Lagerbewegungen". Toolbar: filters **Status** ("Alle", "Offen", "Abgeschlossen"), **Art**
  ("Alle", "Lieferung", "Umlagerung", "Korrektur"), **Grund**, **Lagerort**, **Lieferant** (selects incl.
  deactivated, marked), "Filter zurücksetzen"; phone disclosure as in 3d.
- Section `h2` **Offen ({n})** (left out when empty), then `h2` **Abgeschlossen**, each a table:
  **Nr.** (link), **Datum** (`dd.MM.yyyy HH:mm`), **Art**, **Von**, **Nach**, **Grund**, **Menge**
  (right); "Offen" adds **Begonnen von** and **Zuletzt geändert von**. Von/Nach: vendor name, location
  names joined with ", ", "—" when none. Reverted rows show the muted text "storniert" after the number.
- "Abgeschlossen" has the count line "{n} Lagerbewegungen" and pagination as in 3d.
- Empty: "Es gibt noch keine Lagerbewegungen." with links to the three entry pages; no matches: "Keine
  Lagerbewegungen entsprechen den Filtern." + "Filter zurücksetzen".

## Movement details (finalized, `/start/lagerbewegungen/:id`)

Per guidelines 3a: "Zurück"; `h1` "{Typ} Nr. {n}"; action "Stornieren" (rust, with
`stockMovements.edit`, hidden when reverted); data block **Art**, **Grund**, **Lieferant** / **Von** /
**Nach** / **Lagerorte**, **Abgeschlossen** (date, by), **Storniert durch** / **Storno in Vorbereitung** /
**Storno zu** (links); lines table read-only (same columns, no inputs); stamps block; `h2` "Verlauf"
(field labels: Lieferant, Lagerorte, Von, Nach, Grund, Storno zu; line entries "Artikel hinzugefügt:
{name} ({quantities})", "Artikel entfernt: {name}", "{name}: {old} → {new}"; events "Angelegt",
"Geändert", "Abgeschlossen", "Verworfen").
- "Stornieren" → confirmation "Lagerbewegung stornieren?" / "Es wird eine Korrektur mit dem Grund
  „Storno“ vorbereitet, die die Wirkung von {Typ} Nr. {n} auf den Bestand aufhebt. Sie können sie prüfen,
  bevor Sie sie abschließen." / "Storno vorbereiten" → navigates to the new draft.
- `alreadyReverted`: info "Für diese Lagerbewegung gibt es bereits ein Storno (Nr. {n})." with link.

## Articles (changed)

- **Artikelliste**: column **Bestand** (7 rem, right, quantity format) before "Aktionen"; quick filter
  **Bestand** (`<select>` "Alle", "Mit Bestand", "Ohne Bestand"), query parameter `stock=inStock|noStock`.
- **Erweiterte Suche**: fields **Bestand** (radio "Alle", "Mit Bestand", "Ohne Bestand") and **Lagerort**
  (`<select>` "Alle Lagerorte" + all locations, deactivated marked; hint "Nur Artikel mit Bestand an
  diesem Lagerort."); result table column **Bestand** and, with a location, **Bestand {Lagerort}**.
- **Article details**: section `h2` "Bestand" after the data block: table **Lagerort**, **Menge** (right),
  footer **Gesamt**; deactivated locations "(deaktiviert)"; empty "Kein Bestand."
- **Article form**: presets from `vendorId` (vendor select disabled with hint "Lieferant der Lieferung"),
  `ean`, `name`; "Abbrechen" and "Speichern" return to `returnTo` when given.
- Delete refusal `hasStockMovements`: for n > 1 "„{name}“ hat {n} abgeschlossene Lagerbewegungen und kann
  nicht gelöscht werden. Sie können den Artikel stattdessen deaktivieren."; for n = 1 "„{name}“ hat 1
  abgeschlossene Lagerbewegung und kann nicht gelöscht werden. Sie können den Artikel stattdessen
  deaktivieren."

## Admin: Lagerorte and Bewegungsgründe

Vendor list pattern (guidelines 3, 3a, 5) with one field:

- List: `h1` "Lagerorte" / "Bewegungsgründe"; toolbar search "Lagerorte suchen" / "Bewegungsgründe
  suchen", switch "Deaktivierte anzeigen", add button "Neuer Lagerort" / "Neuer Bewegungsgrund"; table
  **Name**, **Aktionen** (edit, deactivate/reactivate, delete). Fixed reasons show the badge "Fest" (text)
  and no actions; their row has the muted note "Wird automatisch verwendet." (Einkauf, Umlagerung, Storno)
  or "Für den Verkauf reserviert." (Verkauf).
- Form dialog: "Neuer Lagerort" / "Lagerort bearbeiten" (field **Name**); "Neuer Bewegungsgrund" /
  "Bewegungsgrund bearbeiten".
- Details: name as title, **Status**, stamps, "Verlauf".
- Admin tiles: "Lagerorte" (map pin) "{n} aktiv", "Bewegungsgründe" (bookmark) "{n} aktiv".

## Messages

| Code | Text |
|---|---|
| `name: required` / `tooLong` | "Bitte geben Sie einen Namen ein." / "Der Name darf höchstens 100 Zeichen lang sein." |
| `name: duplicate` | "Es gibt bereits einen Lagerort „{name}“." / "Es gibt bereits einen Bewegungsgrund „{name}“." |
| `hasStock` | "Am Lagerort „{name}“ liegt noch Bestand von {n} Artikeln. Bitte zuerst umlagern oder korrigieren." |
| `inUse` (location / reason) | "„{name}“ wird in {n} Lagerbewegungen verwendet und kann nicht gelöscht werden. Sie können ihn stattdessen deaktivieren." |
| `fixedReason` | "„{name}“ ist ein fester Bewegungsgrund und kann nicht geändert oder gelöscht werden." |
| `hasStockMovements` (vendor) | "Der Lieferant „{name}“ kommt in {n} Lieferungen vor und kann nicht gelöscht werden." |
| quantity `invalidNumber` / `outOfRange` / `tooManyDecimals` / `notPositive` | "Bitte eine Zahl eingeben, z. B. 3 oder 2,5." / "Höchstens 99.999,999." / "Höchstens drei Nachkommastellen." / "Die Menge muss größer als 0 sein." |
| `noLines` | "Bitte mindestens einen Artikel hinzufügen." |
| `incomplete` | "Bitte {Lieferant / Lagerorte / Von / Nach / Grund} wählen." |
| `locationInactive` | "Lagerort „{name}“ ist deaktiviert. Bitte einen anderen wählen." |
| reason `notAllowed` | "Dieser Grund kann für Korrekturen nicht gewählt werden." |
| no reason exists | "Es gibt noch keinen Bewegungsgrund für Korrekturen." + link "Bewegungsgründe" (Admins) |

## Accessibility and tests

Guidelines section 8 for every page and dialog. Additionally: the lookup field keeps focus after a miss
and moves it to the new line's input after a hit; every count input has a full accessible name (location
and article); the autosave status and the line count are polite live regions; the preview table is a
`listbox`-like grid operable with arrow keys and Enter; the sticky action bar never covers the focused
input (scroll margin). Playwright `stock-us1…us7` run in the `phone` and `desktop` projects with axe and
the horizontal-overflow check; the scanner is simulated with `keyboard.type(ean)` + `Enter` within 50 ms.
