# UI Contract: Point of Sale and Checkout (Kassa)

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

Follows [design-guidelines.md](../../../.specify/memory/design-guidelines.md) sections 1–8 and the new section 3p "Kassa"
(added in the implementing PR, version 1.14.0, research R11). All texts live in `de.ts`; the German wording below is
binding, keys are indicative (`pos.*`, `registers.*`, `accounts.*`). Amounts use the German format "1.234,50 €"; counts
"1,5".

## Routes

| Route | Permission | Renders | Title |
|---|---|---|---|
| `/kassa` | `sections.pos.view` | register selection | "Kassa – KILIAN" |
| `/kassa/:id` | `pos.sell` | sales screen (basket, then payment step) | "{Kassa} – KILIAN" |
| `/kassa/:id/uebersicht` | `pos.sell` | **redirect (feature 014)** to `/kassa/:id/tagesabschluss`, query kept | |
| `/kassa/:id/buchungen/:transactionId` | `pos.sell` | transaction details | "Buchung {Nr} – KILIAN" |
| `/kassa/:id/tagesabschluesse` | `pos.sell` | closings list | "Tagesabschlüsse {Kassa} – KILIAN" |
| `/kassa/:id/tagesabschluss` | `pos.sell` | closing screen of the open day | "Tagesabschluss {Kassa} – KILIAN" |
| `/admin/kassen`, `/admin/kassen/:id` | `registers.manage` | register list, details | "Kassen – KILIAN", "{name} – KILIAN" |
| `/admin/konten`, `/admin/konten/:id` | `proceedsAccounts.manage` | accounts (formerly "Erlöskonten") | "Konten – KILIAN" |
| `/admin/erloeskonten[/:id]` | – | redirect (replace) to `/admin/konten[/:id]` | |

Shell: new section "Kassa" (icon cash register) after "Start" for both roles; sidebar inside a register: **Verkauf**,
**Tagesabschlüsse**, **Tagesabschluss**, **Kasse wechseln**. Start page tile "Kassa" ("Verkaufen und Kassa
abschließen"). Admin sidebar and tiles: "Erlöskonten" → **Konten**; new **Kassen** ("{n} aktiv").

## Register selection (`/kassa`)

- Grid of tiles (min 160 px high, full width on phones): name (heading), location, "Kassastand {Betrag}", status line:
  - `none` → "Bereit"; `open` → "Tag offen seit {HH:mm}"; `closed` → "Tag abgeschlossen";
  - `closingMissing` → warning icon + "Tagesabschluss für {dd.MM.yyyy} fehlt" (warning colour plus text).
- Preselection (R10): the tile of `localStorage` `kilian.pos.lastRegister` (or the only active register) has the selected
  style and receives focus; "Kassa öffnen" (primary, 56 px) opens it. Tapping a tile selects it; double tap / Enter opens.
- `closingMissing` opens `/kassa/:id/tagesabschluss` directly; `closed` opens the sales screen with the closed banner.
- No active register: "Es gibt noch keine aktive Kassa." (+ for Admins a link "Kassen verwalten").

## Sales screen (`/kassa/:id`)

Layout ≥ 1024 px: basket (left, 2/3) and side panel (right: total, "Bezahlen", "Rabatt auf Verkauf", "Einlage", "Entnahme",
"Verkauf verwerfen"). In the side panel "Bezahlen" and "Verkauf verwerfen" are stacked full width, "Rabatt auf Verkauf" full width below them, "Einlage" and "Entnahme" side by side (issue #118). Below 1024 px: stacked, total and "Bezahlen" in a sticky bottom bar.

- **Scan field** (top, label "Barcode scannen oder Artikel suchen", 56 px, `inputmode="none"` on coarse pointers with a
  keyboard toggle button "Tastatur"); "Erweiterte Suche" button (56 px) next to it. Focus returns here after every action.
- **Messages** in the status bar: "{Artikel} ist deaktiviert und kann nicht verkauft werden." (error); "Kein Artikel mit
  der EAN {ean}." + action "Erweiterte Suche" (error); add success is silent (the line highlights briefly and is announced
  via `aria-live`: "{Artikel} hinzugefügt, Anzahl {n}").
- **Basket line**: name; "{Anzahl} × {Einzelpreis}"; "Rücknahme" tag for negative counts; line discount as "−{Betrag}" with
  the undiscounted amount struck through; line total right-aligned; buttons "−" and "+" (56 px), count button opening the
  number pad (decimal comma, "−"), "Rabatt" (opens amount pad), "Entfernen" (trash, 44 px, no confirmation).
- **Totals**: "Zwischensumme", "Rabatt {10 %} / {Betrag}" (when set, with "Entfernen"), "Summe" (2.5 rem).
- **Transaction discount dialog**: segmented "Betrag" | "Prozent", number pad; disabled with the hint "Bei Rücknahmen ist
  kein Rabatt auf den Verkauf möglich." when returns exist.
- **Closed / blocked**: banner instead of the scan field: "Der Kassentag ist abgeschlossen." (+ "Tag wieder öffnen" when
  allowed) or "Tagesabschluss für {Datum} fehlt." (+ "Zum Tagesabschluss").
- **Leave guard**: confirmation "Verkauf verwerfen?" / "Der aktuelle Verkauf mit {n} Positionen wird verworfen." (one line: "mit 1 Position") with
  "Verwerfen" (danger) and "Abbrechen"; browser `beforeunload` while lines exist.

**Feature 015 additions** (section 3s "Kunde in der Kassa" of `design-guidelines.md`; full text in the
[015 ui-routes](../../015-customer-management/contracts/ui-routes.md), section "Kassa"):

- **Customer bar** above the basket while a customer is linked: "{Name}" · "{Rabattstufe} · {p} %" · "Kunde wechseln" ·
  "Entfernen". Linking the customer is optional; a sale without one stores no customer data.
- **"Kunde suchen"** (56 px) next to the scan field, dialog with one term over the till fields; a scan of a 2147391 number goes
  through the card lookup and never adds an article.
- **Line discount** in € or % (`SegmentedControl` "€ | %", value, "Übernehmen", "Rabatt entfernen"); entering a value replaces
  the customer default; "Rabatt entfernen" keeps the line without discount for the rest of the sale. A line with the
  customer default shows "{p} % Kundenrabatt"; an excluded line shows the muted "kein Kundenrabatt".
- **Totals**: "davon Kundenrabatt {€}" under the line discounts.
- **Refusal** at finalize: "Kunde „{Name}“ ist nicht mehr aktiv. Bitte den Kunden entfernen." with "Kunde entfernen"
  (`customerInactive`).
- **Receipt details** (`TransactionDetailsPage`): "Kunde: {Name}" (link with `customers.view`), per line "Kundenrabatt" or
  "Rabatt" with "{p} %" when a percentage.

## Payment step

- Heading "Bezahlen", "Zu zahlen {Summe}" (2.5 rem); payment method segmented control with the single option "Bar"
  (selected).
- Total > 0: field "Gegeben" (number pad) and quick-select buttons ("Passend", "50 €", …; 56 px); "Rückgeld {Betrag}"
  (2.5 rem, `aria-live`); error "Der gegebene Betrag ist kleiner als die Summe." disables the finalize button.
- Total < 0: "Auszahlung {Betrag}". Total = 0: no money fields.
- Buttons: "Zurück" (outline) and "Verkauf abschließen" (primary, 56 px). Success: status bar "Verkauf {Nr} über {Summe}
  abgeschlossen." and the empty basket; the change stays visible as "Rückgeld {Betrag}" until the next scan.
- Refusals (409) shown as dialogs with the German text per code (`dayClosed`, `dayNotClosed`, `articleInactive`,
  `insufficientCash` "In der Kassa sind nur {Betrag}.", `registerInactive`); the basket is kept.

## Deposit / withdrawal dialog

Title "Einlage" / "Entnahme"; "Betrag" (number pad), "Grund" (text, 200, suggestions "Wechselgeld", "Bankeinzahlung");
"Speichern"; success "Einlage {Nr} über {Betrag} gespeichert."

## Overview (`/kassa/:id/uebersicht`)

> Amended by [014](../../014-day-closing-review/contracts/ui-routes.md): this content is the review step of the day screen; the route redirects.

"Kassastand {Betrag}" (largest), day status, then a definition list: Anfangsbestand, Verkäufe (Anzahl), Umsatz brutto,
Rücknahmen, Stornos ({n}) with the amount as value, Rabatte, Einlagen, Entnahmen, Soll-Bestand; table "Umsatz nach Steuersatz" (Satz, Brutto,
Netto, Steuer). Transaction table: Nr, Zeit, Art (Verkauf/Storno/Einlage/Entnahme), Betrag, Person; rows link to details;
"Storniert" tag on cancelled sales. Paged 50.

## Transaction details (`/kassa/:id/buchungen/:transactionId`)

Title "Verkauf {Nr}" / "Storno {Nr}" / "Einlage {Nr}" / "Entnahme {Nr}", status tag "Storniert" with link "Storno {Nr}", or
"Storno zu Verkauf {Nr}" with link. Lines table (Artikel, Anzahl, Einzelpreis, Rabatt, Anteil Verkaufsrabatt, Betrag,
Steuersatz, Konto), totals, tax table, "Gegeben", "Rückgeld", time, person, link to the stock movement. Action "Stornieren"
(danger outline) on sales not cancelled: confirmation "Verkauf {Nr} stornieren?" / "{Betrag} werden ausgezahlt. Der Bestand
wird zurückgebucht." → "Stornieren".

## Day closing (`/kassa/:id/tagesabschluss`)

- Heading "Tagesabschluss {dd.MM.yyyy}", figures summary, "Soll-Bestand {Betrag}".
- Segmented "Gesamtbetrag" | "Nach Stückelung". Stückelung: one row per denomination ("500 €" … "1 Cent"), count field
  (56 px, number pad, integers) and subtotal; running "Gezählt {Betrag}".
- Difference line: "Fehlbetrag −{Betrag}" / "Überschuss +{Betrag}" (error colour + sign + text) or "Stimmt" (success).
  Hint when different: "Bitte nachzählen. Der Tag kann erst abgeschlossen werden, wenn der gezählte Betrag stimmt."
- "Tag abschließen" (primary, 56 px), disabled unless equal; confirmation not needed (the count is the confirmation).
  `lastNumberChanged` → dialog "Inzwischen wurde gebucht. Die Zahlen wurden aktualisiert." and the screen refreshes.
- After closing: "Tag {Datum} abgeschlossen." and navigation to the selection page.

## Closings list (`/kassa/:id/tagesabschluesse`)

Table: Datum, Soll, Gezählt, Umsatz, Abgeschlossen von/um, tag "Wieder geöffnet" for reopened closings. Row → overview of
that day. Today's latest closing offers "Tag wieder öffnen" (confirmation "Kassentag wieder öffnen?" / "Danach muss der Tag
erneut gezählt und abgeschlossen werden.").

## Admin: Kassen

List (section 3): columns Name, Lagerort, Konto, Kassastand; the status is an inline badge next to the name (no separate
status column); toolbar search, "Deaktivierte anzeigen", add. Form dialog:
"Name", "Lagerort" (active locations), "Konto" (active asset accounts; disabled with hint "Nach der ersten Buchung nicht mehr
änderbar." once used). Details page with history. Refusals: "Die Kassa hat einen offenen Kassentag. Bitte zuerst den Tag
abschließen." (`dayOpen`); "Die Kassa hat Buchungen und kann nur deaktiviert werden." (`hasRegisterTransactions`).

## Admin: Konten (formerly Erlöskonten)

Column "Typ" ("Aktivkonto" / "Erlöskonto"), segmented filter "Alle" | "Aktivkonten" | "Erlöskonten"; the form shows the type
as soon as four digits are typed; "Steuersatz" only for 4xxx. Out-of-range message: "Die Kontonummer muss zwischen 2000 und
2999 (Aktivkonto) oder 4000 und 4999 (Erlöskonto) liegen."

## Changes in other screens

- Lagerbewegungen: type filter gains "Verkauf"; type label "Verkauf"; details of a sale movement show "Aus Verkauf {Nr}
  ({Kassa})" / "Aus Storno {Nr}" as a link and no "Stornieren".
- Lagerorte: deactivation refusal "Der Lagerort wird von den Kassen {Namen} verwendet."
- Article search dialog: prefilled text search from the scan field; deactivated rows show "Deaktiviert" and a disabled
  "Auswählen".
