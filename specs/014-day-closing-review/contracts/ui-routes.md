# UI Contract: Day closing review

Amends [010 ui-routes](../../010-pos-checkout/contracts/ui-routes.md) "Overview" and "Day closing".

| Route | Renders |
|---|---|
| `/kassa/:id/tagesabschluss[?datum=yyyy-MM-dd&page=n]` | day review, then count step (open day) or read-only record (closed day) |
| `/kassa/:id/uebersicht[?…]` | redirect (replace) to the route above, query kept |

Sidebar of a register: Verkauf, Tagesabschlüsse, Tagesabschluss, Kasse wechseln.

## Review

Heading "Tagesabschluss {dd.MM.yyyy}", "Kassastand {Betrag}", day status, figures list of the former overview, table
"Umsatz nach Steuersatz". Sections (Collapsible, level 2, collapsed): "Einlagen (n) · {Betrag}", "Entnahmen (n) · {Betrag}",
"Kartenzahlungen (n) · {Betrag}", "Belege (n)". Open day: primary "Tag abschließen" (56 px). Closed day: closing record
(Gezählt, Soll, Abgeschlossen von/um, tag "Wieder geöffnet") and, for today's latest closing, "Tag wieder öffnen".

## Count step

"Zurück zur Übersicht", "Soll-Bestand {Betrag}", segmented "Gesamtbetrag" | "Nach Stückelung", difference line, final
"Tag abschließen". "Nach Stückelung" opens the dialog "Stückelung zählen": rows (label, −, count, +, subtotal), footer
"Gezählt {Betrag}" and "Fertig". Focus: first count field on open; Tab/Shift+Tab over count fields only; Enter → next field,
Enter in the last → close; Esc → close, counts kept; focus returns to the opener. Page shows the counted total and
"Stückelung ändern" / "Stückelung zählen".

## API

`GET /api/pos/registers/{id}/overview` gains `group` (`receipts` | `cashMovements`, optional, else 400 `group: invalid`).
