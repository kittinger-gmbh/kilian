# UI Contract: Article Management (Artikelverwaltung)

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

Extends [003's UI contract](../../003-tax-accounts-categories/contracts/ui-routes.md) and follows
[design-guidelines.md](../../../.specify/memory/design-guidelines.md) sections 1–8; the additions of
research R11 (server-paged list, form page, EAN list field, euro format) are written into the guidelines
in the implementing PR. All texts live in `de.ts`; the German wording below is binding, the keys are
indicative (`articles.*`).

## Routes

| Route | Permission | Renders | Title |
|---|---|---|---|
| `/artikelverwaltung` | `sections.articles.view` | redirect (replace) to `/artikelverwaltung/artikel` | |
| `/artikelverwaltung/artikel` | `articles.view` | article list | "Artikelliste – KILIAN" |
| `/artikelverwaltung/artikel/neu` | `articles.edit` | article form (create) | "Neuer Artikel – KILIAN" |
| `/artikelverwaltung/artikel/:id` | `articles.view` | article details | "{name} – KILIAN" (fallback "Artikel – KILIAN") |
| `/artikelverwaltung/artikel/:id/bearbeiten` | `articles.edit` | article form (edit) | "{name} bearbeiten – KILIAN" |
| `/artikelverwaltung/suche` | `articles.view` | advanced search | "Erweiterte Suche – KILIAN" |

Sidebar ("Aktionen") of the section, in this order: **Artikelliste**, **Neuer Artikel**, **Erweiterte
Suche**; `aria-current="page"` on the current link (details and edit pages mark "Artikelliste"). On phones
the three appear as sub-entries under "Artikelverwaltung" in the menu (guidelines 3c). The header tab
"Artikelverwaltung" is now visible to Users.

Query string of the list: `q`, `name`, `vendorId`, `categoryId`, `sellingPriceFrom`, `sellingPriceTo`,
`inactive=1` (switch on), `page`. Of the search: the API parameter names of `listArticles` plus `page`;
`run=1` marks that a search was submitted. Unknown or invalid values are dropped silently.

## Prices

Shown as `Intl.NumberFormat("de-DE", { style: "currency", currency: "EUR" })`: "9,90 €", right-aligned,
`tabular-nums`. Entered with comma or point ("3,98", "3.98"), `inputmode="decimal"`, at most two decimals.

## Artikelliste (`/artikelverwaltung/artikel`)

- `h1` "Artikelliste".
- **Toolbar** (wrapping row above the table):
  1. Search field, label (visually hidden) "Artikel suchen", placeholder "Name oder EAN", debounced 300 ms.
  2. Quick filters (each with a visible label, compact): "Name" (text), "Lieferant" (`<select>` "Alle
     Lieferanten" + all vendors by name, deactivated as "{name} (deaktiviert)"), "Kategorie" (`<select>`
     "Alle Kategorien" + every category by display name, parents included, deactivated marked the same
     way), "VK von" / "VK bis" (decimal).
  3. Switch "Deaktivierte anzeigen" (off by default; state in the address).
  4. Text button "Filter zurücksetzen" (outline rust), shown when any criterion is set.
  5. Add button (green plus, 44 × 44, `aria-label` = `title` "Neuer Artikel"), a link to the form; only
     with `articles.edit`.
  - Phone (< 768 px): search on the first line; a button "Filter" (`aria-expanded`, text "Filter (2)"
    with the number of set quick filters) toggles the quick filters below it; switch and add button share
    the next line.
- **Count line** above the table, `role="status"` polite: "{match} von {total} Artikeln" (match = total →
  "{total} Artikel"; singular "1 Artikel").
- **Table** (`table-layout: fixed`): **Name** (flexible; link to details, bold rust; "Deaktiviert" badge),
  **Lieferant** (12 rem), **Kategorie** (14 rem, display name), **VK brutto** (8 rem, right), **Aktionen**
  (13 rem: edit, deactivate/reactivate, delete for Admins; 9.5 rem without delete). A deactivated vendor or
  category is followed by the muted text "(deaktiviert)". Phones: cards as in guidelines 3 with
  `data-label`s.
- **Pagination** below the table (`nav`, `aria-label` "Seitennavigation"): "Zurück", page numbers (first,
  last, current ± 1, gaps as "…"), "Weiter"; 44 × 44 targets; current page `aria-current="page"`; the text
  "Seite {page} von {pageCount}" (announced through the count line's region on change). Hidden when there
  is one page. Changing page scrolls to the table top and moves focus to the count line.
- **Row actions**: "{name} bearbeiten" (blue, link to the edit page), "{name} deaktivieren" /
  "{name} reaktivieren" (rust / green, confirmation), "{name} löschen" (red, Admin, confirmation).
- **States**: loading "Wird geladen …"; error with "Erneut versuchen"; no articles at all "Es gibt noch
  keine Artikel." + link "Neuen Artikel anlegen" (Users with `articles.edit`); no matches "Keine Artikel
  entsprechen den Filtern." + button "Filter zurücksetzen"; only deactivated matches with the switch off:
  "Nur deaktivierte Artikel entsprechen den Filtern." + "Deaktivierte anzeigen".

## Article form (`…/neu`, `…/:id/bearbeiten`)

- `h1` "Neuer Artikel" / "{name} bearbeiten"; edit pages start with the back link "Zurück".
- Form max width 40 rem; fields in this order, each with a visible bold label and errors below the input
  (`aria-invalid`, `aria-describedby`); first invalid field focused on submit:
  1. **Lieferant** (`<select>`, "Bitte wählen", active vendors by name; on edit a current deactivated
     vendor is listed selected as "{name} (deaktiviert)").
  2. **Kategorie** (`<select>`, "Bitte wählen", active leaf categories by display name; same rule).
  3. **Name** (text, max 200).
  4. **EK netto** (decimal; disabled with the hint "Bitte zuerst einen Lieferanten wählen." until a vendor
     is chosen).
  5. **VK brutto** (decimal; same). Hint line below: "Vorschlag: {price} (EK × Kalkulation {factor})" and,
     when the field differs from the suggestion, a text button "Vorschlag übernehmen". Above the maximum:
     "Der Vorschlag liegt über dem Höchstpreis von 99.999,99 €." Selling below buying: warning hint "Der
     VK liegt unter dem EK." (muted amber text with icon, not an error).
  6. **EANs** (`EanListField`, below).
- Buttons: "Speichern" (filled rust; "Wird gespeichert …" while saving), "Abbrechen" (outline rust; back
  to where the person came from, like "Zurück").
- After create: status bar success "Artikel „{name}“ wurde angelegt.", form cleared except vendor and
  category, focus on "Name". After edit: navigate to the details page, success "Artikel „{name}“ wurde
  gespeichert."
- 412: warning "Der Artikel wurde inzwischen geändert. Die aktuellen Werte werden angezeigt." and the
  form reloads; 404: back to the list with error "Der Artikel existiert nicht mehr."

### EAN list field

- Label "EANs"; input (`inputmode="numeric"`, placeholder "EAN eingeben oder scannen") + button
  "Hinzufügen"; Enter in the input adds (never submits the form).
- The list (`ul`) shows each EAN in groups as printed ("4 006381 333931"; EAN-8 "9638 5074") with the
  badge "Eigene EAN" for the custom one and a remove icon button "EAN {ean} entfernen" (red, 44 × 44).
  Empty: "Keine EANs."
- Button "Eigene EAN erzeugen" (outline); disabled with the hint "Der Artikel hat bereits eine eigene
  EAN." when one is in the list. After clicking, the list shows a placeholder item "Eigene EAN wird beim
  Speichern vergeben" with its own remove button.
- Messages (at the field, `role="alert"` inside the field's error area):
  - format "Eine EAN besteht nur aus Ziffern." · length "Eine EAN hat 8, 12 oder 13 Ziffern." · check digit
    "Die Prüfziffer stimmt nicht. Bitte die EAN prüfen." · duplicate in list "Diese EAN ist bereits
    eingetragen." · custom limit "Ein Artikel kann nur eine eigene EAN haben." · too many "Höchstens 20 EANs
    pro Artikel." · assigned (server) "Die EAN {ean} gehört bereits zum Artikel „{name}“ (Nr. {number})."
    with the name as link · exhausted "Es sind keine eigenen EANs mehr frei."

Other messages: name required "Bitte geben Sie einen Namen ein."; too long "Der Name darf höchstens 200
Zeichen lang sein."; vendor/category required "Bitte wählen Sie einen Lieferanten." / "Bitte wählen Sie
eine Kategorie."; inactive (server) "Dieser Lieferant ist deaktiviert und kann nicht mehr gewählt werden."
/ "Diese Kategorie ist deaktiviert und kann nicht mehr gewählt werden."; notLeaf "Diese Kategorie hat
Unterkategorien und kann nicht gewählt werden."; prices required "Bitte geben Sie einen Preis ein.",
format "Bitte einen Betrag eingeben, z. B. 3,98.", outOfRange "Der Preis muss zwischen 0,01 € und
99.999,99 € liegen.", tooManyDecimals "Höchstens zwei Nachkommastellen."

## Article details (`/artikelverwaltung/artikel/:id`)

Per guidelines 3a:

1. "Zurück".
2. `h1` name (+ "Deaktiviert" badge); actions "Bearbeiten" (link to the edit page), "Deaktivieren" /
   "Reaktivieren", "Löschen" (Admin).
3. Data block: **Artikelnummer**, **Lieferant** (link for `vendors.manage`, else text; "(deaktiviert)"
   when so), **Kategorie** (same with `categories.manage`), **EK netto**, **VK brutto**, **Status**,
   **EANs** (list as in the form; "Keine.").
4. Created / last changed block (with names for everyone).
5. `h2` "Verlauf", `HistoryList`. Field labels: Name, Lieferant, Kategorie, EK netto, VK brutto, Status,
   and for `ean` the lines "EAN hinzugefügt: {ean}" / "EAN entfernt: {ean}" (+ " (eigene EAN)").

## Confirmations

- Deactivate: title "Artikel deaktivieren?", body "„{name}“ wird deaktiviert und in der Artikelliste nur
  noch mit „Deaktivierte anzeigen“ angezeigt. Sie können den Artikel jederzeit wieder aktivieren." Confirm
  "Deaktivieren" (rust). Success "Artikel „{name}“ wurde deaktiviert."
- Reactivate: "Artikel reaktivieren?" / "„{name}“ wird wieder aktiviert." / "Reaktivieren" (green).
  Success "Artikel „{name}“ wurde reaktiviert."
- Delete (Admin): "Artikel löschen?" / "„{name}“ wird endgültig gelöscht. Seine EANs werden frei. Das kann
  nicht rückgängig gemacht werden." / "Endgültig löschen" (red). Success "Artikel „{name}“ wurde
  gelöscht." From the details page, back to the list with that message.

## Erweiterte Suche (`/artikelverwaltung/suche`)

- `h1` "Erweiterte Suche". Form (grid, two columns from 768 px), all optional:
  "Name enthält" (hint "Alle Wörter müssen vorkommen, in beliebiger Reihenfolge."), "Lieferant", "Kategorie"
  (selects as in the list filters), "VK von" / "VK bis", "EK von" / "EK bis", "EAN" (hint "Ganz oder
  teilweise; ? steht für eine unbekannte Ziffer, z. B. 400638?33393?"), "Status" (radio group "Alle",
  "Aktiv", "Deaktiviert"; default "Alle").
- Buttons "Suchen" (filled rust) and "Zurücksetzen" (outline). Enter in any field submits.
- Messages: "„von“ darf nicht größer als „bis“ sein."; EAN pattern "Nur Ziffern und ? erlaubt, höchstens 13
  Zeichen."; more than 10 words "Höchstens 10 Wörter."
- Results below the form under `h2` "Ergebnis" with the count `role="status"`: "{n} Artikel gefunden"
  ("Kein Artikel gefunden." for 0); table columns **Name**, **Lieferant**, **Kategorie**, **EK netto**,
  **VK brutto**, **Status** (text "Aktiv" / "Deaktiviert"); no row actions; pagination as the list. After a
  search, focus moves to the result heading.

## Vendors and categories (changed)

- "Lieferanten": new column **Aktive Artikel** (8 rem, right-aligned, `tabular-nums`) between
  "Kalkulation" and "Aktionen"; details page data item "Aktive Artikel".
- "Kategorien": same column between "Erlöskonto" and "Aktionen"; parent rows show the sum; details page
  data item "Aktive Artikel".
- `hasArticles` messages (error, status bar): vendor delete "Der Lieferant „{name}“ hat noch {n} Artikel
  und kann nicht gelöscht werden. Sie können ihn stattdessen deaktivieren oder zuerst seine Artikel
  löschen."; category delete "Die Kategorie „{name}“ hat noch {n} Artikel und kann nicht gelöscht werden.";
  add subcategory "Unter „{name}“ kann keine Unterkategorie angelegt werden, weil die Kategorie {n} Artikel
  hat." (singular forms for n = 1).

## Accessibility and tests

Guidelines section 8 for every page. Additionally: the count line and "Seite x von y" are announced; the
pagination is keyboard-operable and has no traps; the EAN field's add and remove actions return focus to
the input; the form's disabled price fields explain why (hint referenced by `aria-describedby`); the
"Filter" disclosure has `aria-expanded` / `aria-controls`. Playwright `articles-us1…us6` run in the
`phone` and `desktop` projects with axe and the horizontal-overflow check.
