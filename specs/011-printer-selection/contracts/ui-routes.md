# UI Contract: Selectable Printers (Druckerverwaltung)

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

Follows the design system (`kittinger.md`, `kilian.md`) and [design-guidelines.md](../../../.specify/memory/design-guidelines.md):
admin list (section 3) and details page (3a) like the vendor page, dialogs (5), status bar (4), history (5a), searchable
dropdown (3i), section index tiles (3c). Section 3q "Drucker" is added to the guidelines in the implementing PR. All texts in
`de.ts` (`printers.*`, `labels.*`); the German wording below is binding, keys are indicative. Status is always text, colour
only in addition (badge meanings of `kilian.md` section 4).

## Routes

| Route | Permission | Renders | Title |
|---|---|---|---|
| `/admin/drucker` | `printers.manage` | printer list | "Drucker – KILIAN" |
| `/admin/drucker/:id` | `printers.manage` | admin details page | "{name} – KILIAN" |
| `/drucker/:id` | `printers.view` | printer page (read-only status and queue) | "{name} – KILIAN" |

Admin sidebar and index: new tile **Drucker** (icon printer, line "{n} eingerichtet"). `/drucker/:id` belongs to no section
tab; its back link goes to the page the User came from (history back), else to `/start`.

## Status texts and badges

| `status` | Text | Badge meaning |
|---|---|---|
| `ready` | Bereit | success |
| `paused` | Pausiert | warning |
| `noLabels` | Keine Etiketten | warning |
| `error` | Fehler – {statusMessage} | danger |
| `switchedOff` | Ausgeschaltet | danger |
| `notConnected` | Nicht verbunden | neutral |
| `notSetUp` | Noch nicht eingerichtet | neutral |

Default mark: badge "Standarddrucker" (text). Expiry (Admins, ≤ 30 days): warning line "Zertifikat läuft am {dd.MM.yyyy} ab."
(expired: danger "Zertifikat ist abgelaufen.").

## Printer list (`/admin/drucker`)

- Columns: Name (link), Modell ("LW450"), Typ ("Etikettendrucker"), Status (badge + text), Standard ("Standarddrucker" or
  empty). Sorted by name. Phone: cards with the same fields.
- Toolbar: "Drucker anlegen" (primary). Empty: "Noch keine Drucker eingerichtet." + the same button.
- Polls every 15 s while visible (research R8).

## Create / rename dialog

- Fields: "Name" (text, max 60), "Modell" (`SearchableSelect`, one option "LW450 (Dymo LabelWriter 450)"; disabled when
  renaming, hint "Das Modell kann nicht geändert werden."), read-only line "Typ: Etikettendrucker".
- "Speichern" / "Abbrechen". Duplicate: "Dieser Name wird bereits verwendet." at the field.
- After create: navigate to the details page; status bar "Drucker „{name}“ angelegt."

## Admin details page (`/admin/drucker/:id`)

Header: name, badges (status, Standarddrucker). Actions: "Umbenennen", "Als Standard festlegen" (only when not default;
confirm "„{name}“ wird Standarddrucker. Schnelldrucke gehen ab sofort an diesen Drucker."), "Löschen" (danger; for the
default with other label printers present the action is disabled with the hint "Zuerst einen anderen Drucker als Standard
festlegen."; for the last label printer the confirm says "Danach können keine Etiketten gedruckt werden.").

Groups (`DetailsParts`):

1. **Status**: status text, "Zuletzt gemeldet: {dd.MM.yyyy HH:mm:ss}", refused-attempt warning
   "Am {dd.MM.yyyy} um {HH:mm} hat sich eine Installation mit einem nicht hinterlegten Zertifikat angemeldet."
2. **Warteschlange**: see "Queue" below.
3. **Einrichtung** (setup):
   - Steps: "1. Auf dem Computer mit dem Drucker PowerShell als Administrator öffnen. 2. Im Ordner des Connectors diesen
     Befehl ausführen und den Namen der Druckerwarteschlange einsetzen. 3. Die erzeugte Datei kilian-printer-….cer hier
     hochladen."
   - The install command in a monospace, read-only box with "Kopieren" (copies; status bar "Befehl kopiert.").
   - Certificate line: "Kein Zertifikat hinterlegt." or "Zertifikat {thumbprint, first 8} … gültig bis {dd.MM.yyyy},
     hochgeladen am {dd.MM.yyyy}".
   - Actions: "Zertifikat hochladen" (no certificate) or "Zugang erneuern" + "Zugang entziehen" (danger). Upload dialog:
     file input "Zertifikatsdatei (.cer)", for renewal the warning "Die bisherige Installation kann danach nicht mehr
     drucken." Errors per code: `certificateInvalid` "Die Datei ist kein gültiges Zertifikat.", `certificateExpired` "Das
     Zertifikat ist abgelaufen oder noch nicht gültig.", `certificateWrongPrinter` "Dieses Zertifikat gehört zu einem anderen
     Drucker.", `certificateTooLong` "Das Zertifikat ist länger als 3 Jahre gültig.", `certificateInUse` "Dieses Zertifikat ist
     bereits bei einem anderen Drucker hinterlegt.", 503 "Der Zugang konnte nicht in Entra eingetragen werden. Bitte später
     erneut versuchen."
4. **Verlauf** (history, 5a): "Angelegt", "Umbenannt: {alt} → {neu}", "Als Standarddrucker festgelegt" / "Nicht mehr
   Standarddrucker", "Zugang erneuert (gültig bis …)", "Zugang entzogen".

Polls every 5 s while visible.

## Printer page (`/drucker/:id`, Users and Admins)

Header with name and badges, group **Status** (without refused attempts) and group **Warteschlange**. No setup, history or
setup actions. Admins see a link "Verwalten" to `/admin/drucker/:id`. Polls every 5 s while visible.

## Queue (both pages)

- Table: "Übergeben um" (HH:mm:ss, date when not today), "Etiketten", "Zustand" ("Wartet", "Druckt", "Fehler" in text).
  `queueMore > 0`: line "und {n} weitere Aufträge".
- Empty: "Keine Aufträge in der Warteschlange." Not connected / not set up: "Warteschlange nicht verfügbar – Drucker nicht
  verbunden." and the clear action disabled.
- "Warteschlange leeren" (secondary, danger tone; disabled when empty or unavailable). Confirm dialog: "{n} Aufträge mit
  {m} Etiketten aus der Warteschlange von „{name}“ entfernen? Bereits gedruckte Etiketten bleiben gedruckt." Buttons
  "Leeren" / "Abbrechen". Results in the status bar: `done` "{n} Aufträge entfernt."; `failed` "Die Warteschlange konnte
  nicht geleert werden."; `unknown` "Keine Antwort vom Drucker. Bitte die Warteschlange prüfen."; 409 "Der Drucker ist nicht
  verbunden."

## Start page card

At the bottom of `/start`, after the tiles: a small card "Drucker" (sunken surface, `--radius-lg`), one row per printer:
name, "Standarddrucker" badge, status badge; each row links to `/drucker/:id`. None: "Kein Drucker eingerichtet." (Admins:
link "Drucker einrichten" to `/admin/drucker`). Polls every 15 s while visible. Hidden for roles without `printers.view`.

## Print dialogs (changed, feature 006)

Quantity dialog (details page, delivery line) and "Alle Etiketten drucken":

- New first field **"Drucker"** (`SearchableSelect`, required) listing all label printers: "{name}" plus, when not ready,
  " – {status text}" ("Lager Keller – Keine Etiketten"). Unavailable printers are listed as disabled options
  (`SearchableSelect` gains per-option `disabled`, read and skipped by the keyboard). Pre-selected: the default printer when
  available, else none ("Drucker wählen"; "Drucken" then shows "Bitte einen Drucker wählen." at the field).
- Next to the field a link **"Druckerstatus"** to `/drucker/{selected id}` (opens in the same tab; the dialog's entries are
  kept in session storage for 10 minutes and restored when the User returns to the page).
- Confirmation (status bar): "{n} Etiketten für „{article}“ auf „{printer}“ gedruckt." / bulk "{n} Etiketten für {m} Artikel
  auf „{printer}“ gedruckt." Errors name the printer and offer "Druckerstatus": "„{printer}“ ist ausgeschaltet.",
  "„{printer}“ ist pausiert.", "In „{printer}“ sind keine Etiketten.", "„{printer}“ meldet einen Fehler.", "„{printer}“ ist
  nicht verbunden.", "„{printer}“ gibt es nicht mehr." (field reloaded), `unknown` as 006 plus the printer name.
- The field is polled every 15 s while the dialog is open; a pre-selection made by the User is never changed by a poll.

## Print actions (changed)

- No label printer: every print action disabled, hint "Kein Etikettendrucker eingerichtet."; none available: "Kein
  Etikettendrucker verbunden." (details page actions, delivery lines, "Alle Etiketten drucken").
- **Quick print** ("Etiketten für Liefermenge drucken"): tooltip and accessible name "{n} Etiketten auf „{default}“ drucken
  für „{article}“"; disabled when the default printer is unavailable, tooltip "Standarddrucker „{name}“ {status text klein}."
  ("Standarddrucker „Laden“ nicht verbunden."). It sends the default printer's id from the last poll.
- Article details page and delivery editor poll printers every 30 s while visible.
