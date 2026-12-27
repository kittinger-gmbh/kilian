# UI contract: Commission goods (Kommissionsware)

No new routes. German texts are fixed here; patterns follow `.specify/memory/design-guidelines.md`.

## Kassa (`SalePage`)

| Element | Behaviour |
|---|---|
| Button "Kommissionsware" | In the scan row next to the search and customer buttons; hidden together with them in the payment step |
| Dialog "Kommissionsware", tiles | One tile per subcategory (name, "{n} Artikel"). Loading and error states as in the article search. Empty: "Es ist noch keine Kommissionsware eingerichtet." |
| Dialog, article list | Title is the subcategory's name; back button "Zurück zur Auswahl". Row: name, price or "freier Preis", plus button "„{name}“ hinzufügen" |
| Price dialog | Title "Preis eingeben", article name, field "Preis (brutto)", buttons "Übernehmen" and "Abbrechen". Enter confirms, Escape cancels |
| Basket line | Unit price of an entered price is a button "Preis ändern: {price}"; others stay text |

Focus: closing after adding returns to the scan field. Cancelling the price dialog returns to where it was opened. While one of these dialogs is open, scans are paused.

| Case | Text |
|---|---|
| Price empty | "Bitte einen Preis eingeben." |
| Price invalid or out of range | "Der Preis muss zwischen 0,01 € und 99.999,99 € liegen und darf höchstens zwei Nachkommastellen haben." |
| Price below the euro line discount | "Der Preis ist niedriger als der Rabatt dieser Zeile. Bitte zuerst den Rabatt ändern." |

## Tagesabschluss, transaction details, day report

- Row "Verrechnung (ohne USt)", only when `clearingTotal` is not null; net and tax are "–".
- Line without tax rate: "ohne USt" in place of the percentage.
- Day report: "Umsatz brutto", "Verrechnung (ohne USt)", "Eingenommen gesamt", "davon Bar", "davon Karte".

## Admin

| Page | Change |
|---|---|
| Kategorien, tree and details | Badge "Fest" on "Kommissionsware"; account "–"; only "Bearbeiten" (dialog with "Kein Kundenrabatt" alone) and "Unterkategorie hinzufügen" |
| Category dialog below "Kommissionsware" | No account preselected; offers Erlöskonten and Verrechnungskonten |
| Konten | Type "Verrechnungskonto" in column, filter and details; hint "2000–2999 Aktivkonto, 3000–3999 Verrechnungskonto (nur Kommissionsware), 4000–4999 Erlöskonto"; no tax rate field or row |

## Artikelverwaltung

| Page | Change |
|---|---|
| Form, new | "Kommissionsware" itself is not offered; its subcategories are. With one chosen: "EK netto (optional)", "VK brutto (optional)" with the hint "Ohne Preis wird er an der Kassa eingegeben."; no "Bewertung"; suggestion shown but not filled in |
| Form, edit | Only categories of the same side (normal or commission) |
| Form opened from a delivery | Commission subcategories are not offered |
| List and search | "freier Preis", Bestand "–" |
| Details | "Kommissionsware" as text next to the category; no "Bestand" block; "Lagerbewegungen" with the column "Anzahl" instead of the change |

## Lager, Inventur, Etiketten

| Case | Text |
|---|---|
| Commission article in a movement editor | "„{name}“ ist Kommissionsware und hat keinen Bestand." |
| Commission article in an Inventur | "„{name}“ ist Kommissionsware und wird nicht gezählt." |
| Movement line of a commission article | "ohne Bestand" in place of the stock columns |
| Label dialog without price | "Das Etikett wird ohne Preis gedruckt." |
