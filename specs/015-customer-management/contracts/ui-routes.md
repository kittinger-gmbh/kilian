# UI Contract: Customer management (Kunden)

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

Follows the design system (`kittinger.md`, `kilian.md`) and [design-guidelines.md](../../../.specify/memory/design-guidelines.md);
the vendor page is the reference, the article list the reference for the filter row. Additions written into the guidelines in the
implementing PR: new section 3s "Kunde in der Kassa" (R14), the customer pages in 3d/3a where they differ from articles. All texts live in `de.ts`; the German wording below is binding, keys are indicative
(`customers.*`, `discountLevels.*`).

## Routes

| Route | Permission | Renders | Title |
|---|---|---|---|
| `/kunden` | `customers.view` | customer list | "Kundenliste – KILIAN" |
| `/kunden/neu` | `customers.edit` | customer form (create) | "Neuer Kunde – KILIAN" |
| `/kunden/:id` | `customers.view` | customer details | "{Nachname} {Vorname} – KILIAN" (anonymised: "Anonymisierter Kunde – KILIAN") |
| `/kunden/:id/bearbeiten` | `customers.edit` | customer form (edit) | "{Nachname} {Vorname} bearbeiten – KILIAN" |
| `/admin/rabattstufen` | `discountLevels.manage` | discount level list | "Rabattstufen – KILIAN" |
| `/admin/rabattstufen/:id` | `discountLevels.manage` | discount level details | "{Name} – KILIAN" |
| `/admin/kunden-aufbewahrung` | `customers.manage` | customers due for automatic anonymisation/deletion | "Aufbewahrungsfristen – KILIAN" |

Main navigation: **Kunden** after **Artikel** (`sections.customers.view`). Sidebar of the section: **Kundenliste**, **Neuer Kunde**.
Admin index tiles: **Rabattstufen** ("{n} Stufen"), **Aufbewahrungsfristen**
("{n} in 30 Tagen fällig").

No personal data is in any route: the list filters and sort live in memory (a module-level store, restored when returning from a customer's
details) and are never written to the address; only `page` is in the URL of `/kunden`.

## Customer list (`/kunden`)

- Toolbar: count "{x} von {y} Kunden", switch "Deaktivierte anzeigen", "Filter zurücksetzen" (while a filter is set), add button
  "Neuer Kunde". **No search box.**
- Table columns and filter row (guidelines 3d, sort button 3o): **Name** (text, "Filter Name"; cell "{Nachname} {Vorname}" as link,
  badge "Deaktiviert" / "Anonymisiert"), **Adresse** (text; cell "{Straße} {Hausnummer}" and second line "{PLZ} {Ort}"), **E-Mail**
  (text), **Telefon** (text), **Rabattstufe** (searchable dropdown: "Alle Rabattstufen", "Ohne Rabattstufe", levels "{Name} ({p} %)"),
  **Kartennummer** (text; cell in groups "2147391 12345 6"). Filters and sort are kept in memory only, never in the URL. Row actions: "Bearbeiten", "Kundenkarte drucken"; both are hidden for deactivated and anonymised rows.
- Phone: card layout, filters behind "Filter (n)" as the article list.
- Empty states: "Noch keine Kunden." with "Neuer Kunde"; no match: "Keine Kunden gefunden." under the filter row.

## Customer form (`/kunden/neu`, `/kunden/:id/bearbeiten`)

Form page as the article form (guidelines 3e). Groups:

- **Person**: "Vorname"*, "Nachname"*.
- **Adresse** (plain text fields, FR-036): "Straße", "Hausnummer" (hint "z. B. 12/3/5"), "PLZ", "Ort". No suggestions, no lookup.
- **Kontakt**: "E-Mail", "Telefon".
- **Kundenkarte**: "Rabattstufe" (dropdown incl. "Keine Rabattstufe"; pre-set to the default level on create), "Kartennummer"
  (create only; camera button as EAN fields; hint "Leer lassen: Die Nummer wird beim Speichern vergeben.").
- Errors (German): "Ungültige Prüfziffer.", "Die Nummer liegt nicht im Kundenkartenbereich (2147391…).", "Diese Kartennummer wurde bereits
  vergeben." (one text for every already-issued case), "Bitte eine gültige E-Mail-Adresse eingeben.", "Nur Ziffern, Leerzeichen und + / - ( ) erlaubt.", "Die PLZ besteht aus vier
  Ziffern und beginnt nicht mit 0."
- Duplicate dialog "Möglicher Doppeleintrag" on save when `findCustomerDuplicates` returns matches: lists "Gleicher Name und Ort" and
  "Gleiche Adresse" (name, street and house number, PLZ and Ort of each match; no email or phone) with links (new tab); actions "Trotzdem speichern" (primary) and "Abbrechen".
- Saved: toast "Kunde „{Name}“ gespeichert." and to the details. A generated number is named: "Kartennummer {Nummer} vergeben."
- Opening `/kunden/:id/bearbeiten` for a deactivated customer shows the note "Deaktivierte Kunden können nicht bearbeitet werden." and a link back to the details; no form fields are offered (FR-042).

## Customer details (`/kunden/:id`)

Details page (3a). Header actions: "Bearbeiten", "Kundenkarte drucken" (opens the 006 quantity dialog with "Anzahl Etiketten", default 1),
"Deaktivieren"/"Reaktivieren", "Löschen" (no sales) or, for Admins, "Anonymisieren" (with sales), and for Admins "Karte ersetzen".
Groups: **Person**, **Adresse**, **Kontakt**,
**Kundenkarte** (number in digits and as a barcode image, Rabattstufe), **Umsatz** ("Gesamtumsatz {€}" and "{n} Verkäufe"; Admins
also "Aufbewahrungsfrist bis {TT.MM.JJJJ}"). Collapsible **Verkäufe** (count in heading; table Datum/Uhrzeit, Kassa, Nr., Art, Summe, Kundenrabatt;
"Storniert" tag; 50 per page; rows open the receipt details) and **Verlauf**.

- Deactivated: the header actions are only "Reaktivieren", "Löschen" (no sales) or, for Admins, "Anonymisieren" (with sales), plus the
  muted note "Deaktivierte Kunden können nicht bearbeitet werden."; "Bearbeiten", "Kundenkarte drucken" and "Karte ersetzen" are not offered.
- Anonymised: title "Anonymisierter Kunde Nr. {n}", badge "Anonymisiert", only the groups Kundenkarte (without number), Umsatz,
  Verkäufe, Verlauf; no actions.
- Confirm "Kunde löschen?": "„{Name}“ und der Verlauf werden endgültig gelöscht. Die Kartennummer wird nicht wieder vergeben."
- Confirm "Kunde anonymisieren?": "Name, Adresse, E-Mail, Telefon und Kartennummer werden endgültig gelöscht – auch im Verlauf. Die
  Verkäufe bleiben als „Anonymisierter Kunde Nr. {n}“ erhalten. Das kann nicht rückgängig gemacht werden." Confirm button
  "Anonymisieren" (danger).

## Discount levels (`/admin/rabattstufen`)

Vendor-page pattern: list (Name, Rabatt "{p} %", "Standard" badge, Kunden count), add dialog "Neue Rabattstufe" (Name, Rabatt in %),
details with "Als Standard festlegen" / "Standard entfernen", "Bearbeiten", "Löschen" (refusal: "Die Rabattstufe wird von {n} Kunden
verwendet."), Verlauf.

## Categories (amended 003 dialog)

Checkbox "Kein Kundenrabatt" with hint "Gilt auch für alle Unterkategorien." (Admins). Subcategory details show
"Kein Kundenrabatt (von {Oberkategorie})" when inherited.

## Retention (`/admin/kunden-aufbewahrung`)

Table: Kunde (link), Letzter Verkauf, Fällig am, Aktion ("wird anonymisiert" / "wird gelöscht"); empty: "In den nächsten 30 Tagen ist
kein Kunde fällig." Intro text: "Kunden ohne Verkauf seit drei Jahren werden am Tag des Fristendes automatisch anonymisiert oder gelöscht." Column "Fällig am" shows the "Aufbewahrungsfrist bis" date.

## Kassa (amended 010 sale screen, new guideline section 3s)

- Next to the scan field: button "Kunde suchen" (icon user-search, touch size). Opens dialog "Kunde suchen": field "Name, Adresse,
  E-Mail, Telefon oder Kartennummer", results from `searchCustomers` (`TillCustomer`: name, "{PLZ} {Ort}", card number, level; never email, phone or street), Enter picks the first, Escape closes.
  A scan goes through `lookupCustomerCard` (same slim shape).
- Scanning a valid number with prefix 2147391 never adds an article. A value with the prefix and a wrong check digit is an invalid EAN,
  handled as in 010 (advanced search prefilled; nothing linked). Errors in the status bar: "Unbekannte Kundenkarte {Nummer}.",
  "Kunde „{Name}“ ist deaktiviert."
- **Customer bar** above the basket while a customer is linked: "{Name}" · "{Rabattstufe} · {p} %" · actions "Kunde wechseln",
  "Entfernen". Replacing asks "Kunde wechseln?" "„{alt}“ durch „{neu}“ ersetzen? Die Kundenrabatte werden neu berechnet." Lines whose discount the cashier
  removed stay without discount. Once a card payment has started, the bar is locked: "Kunde wechseln" and "Entfernen" are disabled until
  the payment is finished or aborted.
- Lines: with the customer default the line shows "{p} % Kundenrabatt" and the amount; an excluded line shows "kein Kundenrabatt"
  (muted) while a customer is linked.
- Line discount dialog: `SegmentedControl` "€ | %" (as `DiscountDialog`), value field, "Übernehmen", "Rabatt entfernen". Entering a
  value replaces the customer default; "Rabatt entfernen" (or 0) removes the discount and keeps the line without discount for the rest of the sale.
- Totals block: "davon Kundenrabatt {€}" under the line discounts.
- Finalize refusal: "Kunde „{Name}“ ist nicht mehr aktiv. Bitte den Kunden entfernen." with action "Kunde entfernen".
- Receipt details (`TransactionDetailsPage`): "Kunde: {Name}" (link when `customers.view`), "{Rabattstufe} · {p} %", per line
  "Kundenrabatt" or "Rabatt" with "{p} %" when a percentage.
