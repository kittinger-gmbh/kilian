# UI Contract: Fiscalization and Receipts

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

**Revised 2026-12-04**: the page "Middleware-Verbindung" and its route are removed; a read-only "fiskaltrust-Verbindung" status replaces it (spec FR-047, FR-048, research R26).

## Rules for all screens

- Follows [design-guidelines.md](../../../.specify/memory/design-guidelines.md) and the design system
  (`.specify/memory/design-system/`). Section 3p "Kassa" is extended in the implementing PR (outage and printer banners,
  disabled cash actions).
- The German wording below is binding; all texts live in `de.ts` (keys `fiscal.*`, `printers.*`, `company.*`,
  `receipts.*`).
- Every status is text and icon, never colour alone (spec FR-050).

## Routes

| Route | Permission | Renders | Title |
|---|---|---|---|
| `/admin/firmendaten` | `companyProfile.manage` | company data form with receipt preview | "Firmendaten – KILIAN" |
| ~~`/admin/kassen/middleware`~~ | | **Removed 2026-12-04** (a visit shows the not-found page; no redirect, the route was never released) | |
| `/admin/kassen/:id` | `registers.manage` | tab "Stammdaten" (010 details; + "Bondrucker") | "{Kassa} – KILIAN" |
| `/admin/kassen/:id/fiskalisierung` | `fiscal.manage` | tab "Fiskalisierung" | "Fiskalisierung {Kassa} – KILIAN" |

**Admin index and sidebar**:

- **Firmendaten** tile: "Vollständig" or "Unvollständig" (warning).
- The **Kassen** tile adds a warning line when any register needs attention: "Ausfall seit …", "Meldung an FinanzOnline
  fällig", "DEP-Export fällig", "Jahresbeleg prüfen", or (2026-12-04) "fiskaltrust nicht eingerichtet" / "fiskaltrust-Zugangsdaten abgelehnt".

**Tabs**: links with `aria-current="page"` (guideline 3l), "Stammdaten" | "Fiskalisierung". Users without
`fiscal.manage` see no tab bar.

## Admin: Firmendaten (form page, guideline 3e)

**Layout**: ≥ 1024 px has two columns, the form left and the preview right (sticky). Below that, the preview follows
the form.

**Fields**:

| Field | Required | Notes |
|---|---|---|
| "Firmenname" | ✓ | multi-line, hint "Höchstens 2 Zeilen" |
| "Straße und Hausnummer" | ✓ | |
| "PLZ" | ✓ | |
| "Ort" | ✓ | |
| "Land" | ✓ | default "Österreich" |
| "UID-Nummer" | | hint "z. B. ATU12345678" |
| "Telefon" | | |
| "E-Mail" | | |
| "Website" | | |
| "Kopftext" | | multi-line, counter "{n}/200, max. 4 Zeilen" |
| "Fußtext" | | multi-line, same counter |

**Logo**:

- Block "Logo" with "Logo hochladen …" and "Logo entfernen".
- The upload opens a dialog with:
  - the file picker (PNG, JPEG, SVG, ≤ 2 MB);
  - a slider "Helligkeitsschwelle";
  - a switch "Raster (für Fotos)";
  - the 1-bit result at 1:1;
  - "Übernehmen".
- Error texts: "Bitte eine PNG-, JPEG- oder SVG-Datei wählen."; "Die Datei ist größer als 2 MB."

**Preview** ("Vorschau Beleg"):

- It is rendered by the server (`previewCompanyReceipt`) after 500 ms of no typing. It shows a sample receipt with one
  line and a sample QR, at 50 % on phones and 100 % from 1024 px.
- Its `alt` text is "Vorschau des Belegs".

**Save**:

- "Speichern". The status bar shows "Firmendaten gespeichert."
- `412` → the 010 concurrency text.
- When the data are incomplete, a banner says: "Ohne Firmenname und Adresse kann keine Kassa in Betrieb genommen werden."

## Drucker (feature 011, changed)

Printers are managed on feature 011's pages (`/admin/drucker`, `/admin/drucker/:id`, `/drucker/:id`, start page card);
this feature changes them only as follows:

- **"Drucker anlegen"**: the model list offers "LW450" and "TSP143". "TSP143" shows the type "Bondrucker" read-only.
- **List, details, printer page, start page card**: the type column or line shows "Bondrucker" or "Etikettendrucker". A
  "Bondrucker" never shows "Standarddrucker", and "Als Standard festlegen" is not offered for it.
- **Status text** for a "Bondrucker": "Kein Papier" instead of "Keine Etiketten"; all other statuses as in feature 011.
- **Queue entries** of a "Bondrucker": "Beleg {Belegnummer} – {Kassa}" instead of "{n} Etiketten"; time and state as in
  feature 011.
- **Details of a "Bondrucker"**: a group "Verwendet von" lists the registers that chose it, as links to their master
  data, or "Keiner Kassa zugeordnet.".
- **Install command** on the details page: for a TSP143 it includes `-Model TSP143`.
- **Refusal**: deleting a printer that registers use → `usedByRegisters`: "Der Drucker ist Bondrucker der Kassen
  {Namen}. Bitte zuerst bei diesen Kassen einen anderen Bondrucker wählen."

## Admin: fiskaltrust-Verbindung (read-only status, replaces "Middleware-Verbindung", 2026-12-04)

No page, no form, no secret. A status line component `FiscalConnectionStatus` (icon, text, time) with `role="status"`:

- **Where**: at the top of every register's "Fiskalisierung" tab (above the register's status line) and in the toolbar of the
  register list (Admin › Kassen), where the former link "Middleware-Verbindung" was. Admins only (`fiscal.manage`).
- **Texts**:

  | Status | Text | Icon / tone |
  |---|---|---|
  | `notConfigured` | "fiskaltrust: Nicht eingerichtet" + hint "Die Zugangsdaten werden von der Administration der Anlage hinterlegt (Key Vault)." | warning |
  | `unknown` | "fiskaltrust: Noch nicht geprüft" | neutral |
  | `connected` | "fiskaltrust: Verbunden (zuletzt geprüft {Zeit})" | success |
  | `unreachable` | "fiskaltrust: Nicht erreichbar seit {Zeit}. Belege werden als Ausfallbelege gedruckt und später signiert." | warning |
  | `credentialsRejected` | "fiskaltrust: Zugangsdaten abgelehnt (zuletzt geprüft {Zeit})" | error |

- **Refresh**: a button "Erneut prüfen" (outline) runs an echo (at most once a minute; the endpoint answers the stored result
  when called sooner). The status also refreshes when the tab or list is opened, without a timer.
- **No values**: neither the cashbox id nor the token nor the POS system id or URL is shown, copied or editable.

## Admin: Kassa › Stammdaten (changed)

- **Form**: gains "Bondrucker" (`SearchableSelect` of every printer of type "Bondrucker", each with its status in text;
  optional).
  - Hint: "Mehrere Kassen können denselben Bondrucker verwenden. Bondrucker werden unter Admin › Drucker angelegt."
  - With no receipt printer set up: "Noch kein Bondrucker angelegt." with a link to "Drucker".
- **Details**: show "Bondrucker" with a link to the printer and its status.
- **History**: "Bondrucker: {alt} → {neu}".
- **Refusal**: `notReceiptPrinter`: "Der gewählte Drucker ist kein Bondrucker."

## Admin: Kassa › Fiskalisierung

**Top**:

- Status line, one of: "Nicht fiskalisiert", "Verbunden – Startbeleg fehlt", "In Betrieb – Startbeleg prüfen",
  "In Betrieb", "Ausfall seit {Zeit}", "Außer Betrieb (Schlussbeleg)".
- Kassen-ID with "Kopieren".
- "Offene Signaturen: {n}" when n > 0.

**Warnings** (banner list, one per `warnings` code):

| Code | Text |
|---|---|
| `startReceiptUnchecked` | "Startbeleg mit der BMF-App „Belegcheck“ prüfen." |
| `yearlyReceiptUnchecked` | "Jahresbeleg {Jahr} bis 15.02.{Jahr+1} mit der BMF-App prüfen." |
| `outageOver48h` | "Ausfall seit mehr als 48 Stunden: An FinanzOnline melden (Kassen-ID {id}, Beginn {Zeit})." + "Als gemeldet markieren" |
| `exportDue` | "Letzter DEP-Export ist älter als 3 Monate. Bitte exportieren und extern sichern." |
| ~~`certificateExpiring`~~ | removed 2026-12-04 (no middleware certificate) |
| `fiscalNotConfigured` | "fiskaltrust ist nicht eingerichtet." (shown while the status is `notConfigured`) |
| `fiscalCredentialsRejected` | "fiskaltrust hat die Zugangsdaten abgelehnt." |
| `missingRksvCategory` | "Steuersätze ohne RKSV-Kategorie: {Namen}." + link "Steuersätze" |
| `noReceiptPrinter` | "Kein Bondrucker zugeordnet." + link "Stammdaten" |
| `companyProfileIncomplete` | "Firmendaten unvollständig." + link |
| `scuStepMissing` | "Signaturerstellungseinheit noch nicht als registriert markiert." |

**Section "Einrichtung"**: a numbered guide. Each step shows a check icon and "Erledigt am {Datum} von {Name}", or the
action button.

1. **"fiskaltrust-Queue verbinden"** (checks the cloud cashbox directly):
   - Field "Queue-ID" (UUID) and "Verbinden". If spike S1 shows the Kassen-ID cannot be read from the cloud before the start receipt (research R8), a second field "Kassen-ID (aus dem fiskaltrust-Portal)" is added; a mismatch with the first response refuses the result.
   - While checking: "Verbindung wird geprüft …".
   - Errors:

     | Code | Text |
     |---|---|
     | `fiscalNotConfigured` | "fiskaltrust ist noch nicht eingerichtet." |
     | `fiscalUnreachable` | "fiskaltrust ist nicht erreichbar. Bitte später erneut versuchen." |
     | `fiscalCredentialsRejected` | "fiskaltrust hat die Zugangsdaten abgelehnt." |
     | `queueUnknown` | "fiskaltrust kennt diese Queue nicht." |
     | `queueInUse` | "Diese Queue ist bereits mit der Kassa {Name} verbunden." |

   - Read-only once the start receipt exists.
2. **"Signaturerstellungseinheit in FinanzOnline registrieren"**:
   - Values: "Art: Signaturerstellungseinheit (A-Trust, Cloud)", "Seriennummer des Zertifikats: {serial}" or "erscheint
     nach dem Startbeleg".
   - Note "Gilt für alle Kassen."
   - Button "Als erledigt markieren".
3. **"Kassa in FinanzOnline registrieren"**:
   - Values: "Kassenidentifikationsnummer: {id}".
   - Text: "AES-Schlüssel: im fiskaltrust-Portal unter Konfiguration › Queue › {Queue} (RKSV)".
   - Button "Als erledigt markieren".
4. **"Startbeleg erstellen"**: button "Startbeleg erstellen" (primary), with the confirmation "Startbeleg erstellen? Ab
   dann signiert die Kassa jeden Beleg." Disabled with the reason when a precondition is missing (the warning texts above).
5. **"Startbeleg mit der BMF-App prüfen"**: shows the start receipt image (`getReceiptImage`) and "Geprüft – als erledigt
   markieren".

**Section "Betrieb"**:

- "Nullbeleg erstellen" (outline).
- "Ausfälle":
  - table with Beginn, Ende, Art ("Signatureinheit ausgefallen" / "fiskaltrust nicht erreichbar"), Belege, "Gemeldet";
  - an open outage with the device failed offers "Nullbeleg erstellen (Ausfall beenden)".
- "Jahresbelege": table with Jahr, Belegnummer, Geprüft ("Als geprüft markieren").
- "Sonderbelege" (new 2026-12-02, spec FR-004): table with Nr., Zeit, Art ("Startbeleg", "Nullbeleg", "Monatsbeleg",
  "Jahresbeleg", "Schlussbeleg"), Belegnummer, Signatur, Druck, and the same print icon button as the review rows; filter "Von"/"Bis"
  (default: the current month); pages of 50; empty text "Keine Sonderbelege im Zeitraum."
- "DEP-Export" (if spike S1 shows the cloud cannot serve the DEP, research R9, the section instead shows the text "Der DEP-Export wird im fiskaltrust-Portal erstellt." with a link to the portal, the buttons "Als exportiert markieren" with "Von"/"Bis", and the list of past markings; no download):
  - fields "Von", "Bis" (default: the last full quarter) and "Exportieren";
  - progress text "Export läuft …";
  - when ready: "Herunterladen", file `DEP7_{Kassen-ID}_{von}_{bis}.json`;
  - list of past exports ("Erstellt am, Zeitraum, von, Status");
  - removed content shows "Inhalt nach 7 Tagen entfernt".

**Section "Außer Betrieb nehmen"** (danger zone at the bottom):

- Button "Kassa außer Betrieb nehmen (Schlussbeleg)" opens a dialog:
  - title "Kassa endgültig außer Betrieb nehmen?";
  - text "Der Schlussbeleg kann nicht rückgängig gemacht werden. Danach kann diese Kassa nie wieder Belege signieren.";
  - field "Zur Bestätigung den Namen der Kassa eingeben";
  - button "Schlussbeleg erstellen" (danger), enabled only when the name matches.
- `dayOpen` → "Bitte zuerst den Kassentag abschließen."
- Afterwards, step 6 "Kassa in FinanzOnline abmelden" (mark as done) appears.

## Kassa: selection page (changed)

Tile status lines are added after the day status, the most important first:

| Situation | Text |
|---|---|
| not fiscalized | "Nicht fiskalisiert" (warning). Opening shows a blocking banner: "Diese Kassa ist noch nicht fiskalisiert. Eine Administratorin oder ein Administrator muss sie zuerst einrichten." |
| outage | "Sicherheitseinrichtung ausgefallen seit {HH:mm}" (warning) |
| printer not ready | "Bondrucker nicht bereit" (warning) |
| receipts of today not printed | "Belege nicht gedruckt: {n}" (warning), links to the review's "Belege" |
| stopped | the register is not listed (inactive) |

## Kassa: sales screen (changed)

- **Side panel buttons**: "Einlage", "Entnahme" and the new "Nullbeleg" are disabled while the basket has lines or a
  card payment runs (013 locks the basket then; main's #90 already disables "Einlage" and "Entnahme"). A hint
  under them says: "Zuerst den Verkauf abschließen oder verwerfen." (`aria-describedby`).
- **Einlage / Entnahme** (spec FR-027): nothing is printed. The success message "Einlage {Nr} über {Betrag} gebucht."
  ("Entnahme …") carries the action "Beleg drucken"; its outcome follows in the status bar.
- **Belege nicht gedruckt**: a warning line under the register name, "Belege nicht gedruckt: {n}", linking to the
  review's "Belege", while today's sales or cancellations have no printed original (spec FR-038).
- **Nullbeleg**: the dialog asks "Nullbeleg erstellen?" with the text "Prüft Signatureinheit und Bondrucker. Es wird
  kein Geld gebucht." and the button "Nullbeleg erstellen". Success: "Nullbeleg {Belegnummer} gedruckt."
- **Outage banner** (permanent, warning, above the basket):
  - "Sicherheitseinrichtung ausgefallen seit {HH:mm}. Belege werden als Ausfallbelege gedruckt."
  - For `deviceFailed` it adds the button "Nullbeleg erstellen (Ausfall beenden)".
  - For `middlewareUnreachable` (kind name kept) it adds "Die Belege werden automatisch nachsigniert, sobald fiskaltrust wieder
    erreichbar ist."
- **Payment step, printer not ready** (spec FR-022a): when `fiscal.printerReady` is false, a warning banner shows (icon
  plus text) "Bondrucker nicht bereit – der Beleg kann nicht gedruckt werden." above "Verkauf abschließen" and above
  013's "Karte". Both buttons stay enabled.
- **After "Verkauf abschließen"**: the status bar text becomes "Verkauf {Nr} über {Summe} abgeschlossen. Beleg wird
  gedruckt …", then one of:
  - "Beleg {Belegnummer} gedruckt.";
  - "Ausfallbeleg und Zweitschrift gedruckt. Bitte die Zweitschrift aufbewahren.";
  - an error with the action "Beleg drucken":

    | Reason | Text |
    |---|---|
    | `printerUnavailable` | "Der Beleg wurde nicht gedruckt: Bondrucker „{Name}“ ist {Status}." |
    | `printerOffline` | "… Drucker ist nicht bereit." |
    | `paperOut` | "… kein Papier." |
    | `unknown` | "Unklar, ob der Beleg gedruckt wurde. Bitte am Drucker prüfen." |

  The basket is already empty; the receipt outcome never blocks the next sale. An `expired` automatic print reads
  "Der Beleg wurde nicht gedruckt." with "Beleg drucken".
- **Card payments (013, revised 2026-11-30)**: the status line follows the print in the same way, starting from 013's
  success confirmation ("Kartenzahlung erfolgreich. Verkauf {Nr} über {Summe} abgeschlossen. Beleg wird gedruckt …").
  - When the register is opened again after a card sale settled without a screen, 013's "just-ended card payment" view
    adds the receipt outcome line above.
  - Since main's #91, 013 shows that view only in the tab that followed the payment. Unprinted receipts are therefore
    shown by this feature itself: tile and sales screen line "Belege nicht gedruckt: {n}" (warning icon) linking to the
    review's "Belege".
  - A card sale settled from "Ergebnis unklar" is not printed automatically (spec FR-038). The view says
    "Kartenzahlung nachträglich bestätigt. Verkauf {Nr} über {Summe} abgeschlossen. Beleg nicht gedruckt." with the
    primary action "Beleg drucken".
  - Card cancellations print after SumUp confirmed the refund; the 013 confirmation gains "Storno-Beleg wird gedruckt …".
- **Refusals** (dialogs):

  | Code | Text |
  |---|---|
  | `notFiscalized` / `startReceiptMissing` | "Diese Kassa ist noch nicht in Betrieb (Startbeleg fehlt)." |
  | `registerStopped` | "Diese Kassa ist außer Betrieb." |
  | `noReceiptPrinter` | "Der Kassa ist kein Bondrucker zugeordnet." |

  At card start (013) the same codes appear as 013's refusal message on the payment step, before the amount is sent.

## Kassa: transaction details (changed)

- **Block "Beleg"**:
  - "Belegnummer {ftReceiptIdentification}" and Kassen-ID;
  - signature status ("Signiert", "Nachsigniert am {Zeit}", "Sicherheitseinrichtung ausgefallen", "Signatur ausstehend");
  - "Als Ausfallbeleg gedruckt" when it applies;
  - print status ("Gedruckt", "Nicht gedruckt", "Unklar") and "{n} Kopien".
- **Actions**: "Beleg drucken" (primary when not printed, otherwise outline "Belegkopie drucken").
- **Card part** (013's block, revised 2026-11-30): gains "{Marke} •••• {letzte 4}" when known, next to the terminal and
  SumUp code.
- **Receipt payment lines** (printed, research R10): "Bar 20,00 €", "Gegeben 50,00 €", "Rückgeld 30,00 €",
  "Karte 27,30 €", "SumUp {Code}", "Visa •••• 4242"; on a cancellation "Karte −27,30 € (Erstattung)".
  As printed (48 columns, Spleen font, amounts right-aligned without the euro sign like every other row): `Bar … 20,00`,
  `Gegeben … 50,00`, `Rückgeld … 30,00`, `Karte … 27,30`, `SumUp {Code}`, `Visa •••• 4242`; on a cancellation
  `Karte (Erstattung) … -27,30` (a cash part as `Auszahlung … 20,00`). The brand is capitalised (`VISA` → "Visa"), a missing
  brand or last four digits leaves just the other one, neither leaves the line out. A cash-only sale keeps "Bar gegeben" and "Rückgeld".
- **"Beleg anzeigen"**: a collapsible (guideline 3k) with the receipt image (`getReceiptImage`).
- **Titles for special receipts**: "Startbeleg {Nr}", "Nullbeleg {Nr}", "Monatsbeleg {Monat Jahr}", "Jahresbeleg {Jahr}",
  "Schlussbeleg {Nr}".

## Kassa: day closing review and count (feature 014, changed 2026-12-02)

The separate overview is gone (feature 014); its address redirects to "Tagesabschluss".

- **Review, sections "Belege", "Einlagen", "Entnahmen"**: each row gains, at its end, a quiet icon button
  (`RowActionButton`): `PrinterIcon` with accessible name and tooltip "Beleg {Nr} drucken" while no original was printed,
  otherwise `PrinterStackIcon` with "Belegkopie {Nr} drucken". No text button in the rows. The outcome appears in the status bar ("Beleg {Belegnummer} gedruckt.", "Belegkopie gedruckt.", or the
  error texts of the sales screen). Opening the row's details stays the row's main action.
- **Special receipts are not listed here** (spec FR-004); they are in the "Fiskalisierung" tab.
- **Count step**: a checkbox "Tagesbericht drucken" above the final "Tag abschließen", unchecked on every visit, with the
  hint "Druckt die Zahlen des Tages und die gezählten Scheine und Münzen auf den Bondrucker." Disabled with the hint
  "Der Kassa ist kein Bondrucker zugeordnet." when the register has none.
- **Closing**:
  - on success, "Tag {Datum} abgeschlossen." and, when created, "Monatsbeleg {Monat} gedruckt." / "Jahresbeleg {Jahr}
    gedruckt.";
  - before closing during a device-failed outage, KILIAN creates a null receipt (spec FR-019) and shows its outcome;
  - with "Tagesbericht drucken": "Tagesbericht gedruckt." or "Der Tagesbericht wurde nicht gedruckt: {Grund}." with the
    action "Tagesbericht drucken".
- **Review of a closed day**: the action "Tagesbericht drucken" (outline) next to the closing data.
- **Printed day report** (80 mm, research R25): "Tagesbericht {Datum}", company name, register name, "Abgeschlossen
  {HH:mm} von {Name}", the line "Kein Beleg – nur zur Kontrolle"; then "Anfangsbestand", "Verkäufe", "Umsatz brutto", "davon Bar",
  "davon Karte", "Retouren", "Stornos ({n})", "Rabatte", "Einlagen ({n})", "Entnahmen ({n})", "Umsatz je Steuersatz"
  (rate and gross), "Soll-Bestand", "Gezählt", "Differenz"; with denominations a table "Stückelung" (value, count,
  subtotal) and "Summe gezählt".

## Tax rates (changed, feature 003)

- **Form**: gains "RKSV-Kategorie" with the options "Normal (A)", "Ermäßigt 1 (B)", "Ermäßigt 2 (C)", "Null (D)",
  "Besonders (E)".
- **List**: gains the column "RKSV".

## Accessibility and tests

- Receipt images have alt texts ("Beleg {Belegnummer}") and the receipt data is also shown as text in the details.
- Every new page passes axe and is tested at 360 px in E2E.
