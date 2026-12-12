# UI Contract: Card Payments with SumUp Solo (Kartenzahlung)

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

Follows the design system (`kittinger.md`, `kilian.md`, `design-guidelines.md`) and feature 010's UI contract; new pattern
section "3r Kartenzahlung" in `design-guidelines.md` and glossary terms (Kartenterminal, Kartenzahlung, Menüsperre, Menü-PIN,
Kartenerstattung) in `kilian.md` are added in the implementing PR. All texts live in `de.ts`; the German wording below is
binding, keys are indicative (`cardTerminals.*`, `pos.card.*`). Touch sizes as 010 FR-045.

## Routes

| Route | Permission | Renders | Title |
|---|---|---|---|
| `/admin/kartenterminals` | `cardTerminals.manage` | terminal list | "Kartenterminals – KILIAN" |
| `/admin/kartenterminals/:id` | `cardTerminals.manage` | terminal details, PIN, history | "{name} – KILIAN" |

Admin index: new tile **Kartenterminals** ("{n} aktiv"), after "Kassen". No new route for Users: card payment lives in the
existing payment step of `/kassa/:id`.

## Admin: terminal list

Vendor-page list pattern: search, "Deaktivierte anzeigen", columns **Name**, **Status**, **Menüsperre**, **Kassen**. Primary
action "Kartenterminal hinzufügen". Status in text + icon:

| Status | Text |
|---|---|
| `online` | "Online" |
| `offline` | "Nicht erreichbar" |
| `busy` | "Beschäftigt" |
| `busyUnclear` | "Beschäftigt (Ergebnis unklar)" (warning) |
| `lockInactive` | "Menüsperre nicht aktiv" (warning) |
| `inactive` | "Deaktiviert" |

Menüsperre column (`menuLock.state`): "Aktiv" / "Nicht aktiv" (warning) / "Nicht verfügbar" / "Unterstützung unbekannt". Kassen: comma list or "–". List refreshes every 15 s while visible.

## Admin: "Kartenterminal hinzufügen" dialog

Steps text (ordered list, before the fields):

1. "Das Terminal einschalten und mit dem WLAN verbinden (Verbindungen → WLAN)."
2. "Falls angemeldet: abmelden (Einstellungen → Über → Abmelden)."
3. "Verbindungen → API → Verbinden wählen. Das Terminal zeigt einen Kopplungscode, der 5 Minuten gültig ist."

Fields: **Name** (required), **Kopplungscode** (required, uppercase, monospace, `autocomplete="off"`). Buttons "Abbrechen",
"Koppeln" (primary; busy text "Wird gekoppelt …"). Errors: `pairingCodeInvalid` → "Der Kopplungscode ist ungültig oder
abgelaufen. Bitte am Terminal einen neuen Code erzeugen." at the field; `duplicate` → "Dieser Name ist bereits vergeben.";
`terminalOffline`/`serviceUnavailable`/`configuration` → message in the dialog. Success: navigate to details, status bar
"Kartenterminal {name} gekoppelt." plus nothing about the lock when it is active or "nicht verfügbar"; when the lock attempt failed without proof ("Unterstützung unbekannt"), a short note "Menüsperre konnte nicht geprüft werden, siehe Details." (not an error; the Menüsperre card explains and offers the retry).

## Admin: terminal details

- Header: name, status (as list), actions "Umbenennen", "Deaktivieren"/"Aktivieren", "Entfernen" (danger).
- Card **Gerät**: Modell ("SumUp Solo" / "Virtual Solo"), Seriennummer, Software, Akku "{n} %", Verbindung ("WLAN", "Mobilfunk",
  …), "Zuletzt aktiv {dd.MM.yyyy HH:mm}". When `unpairedAtSumUp`: warning "Das Terminal ist bei SumUp nicht mehr gekoppelt.
  Bitte entfernen und neu hinzufügen."
- Card **Menüsperre**:
  - active: "Aktiv" + button "PIN anzeigen" (outline). Revealed: the PIN in 2 rem monospace with letter spacing, `aria-live`,
    button "PIN verbergen"; hidden again on leaving the page. Button "PIN neu erzeugen" → confirm dialog "Eine neue PIN wird
    am Terminal gesetzt. Die bisherige PIN gilt danach nicht mehr." ("Neue PIN erzeugen" / "Abbrechen"); success shows the new
    PIN revealed and status bar "Neue PIN gesetzt."; `pinUnavailable` → "Das Kartenterminal ist nicht erreichbar. Die bisherige
    PIN bleibt gültig."
  - `unavailable`: "Menüsperre nicht verfügbar" + "Die Software des Terminals unterstützt die Menüsperre noch nicht. Kartenzahlungen sind
    trotzdem möglich." No PIN buttons ("PIN anzeigen" and "PIN neu erzeugen" only exist while the lock is active). Action "Menüsperre
    erneut versuchen" (outline; busy text "Wird versucht …"): result "Menüsperre aktiv" + PIN, or unchanged with the same text. Not a
    warning, no error colour.
  - `unknown`: "Menüsperre: Unterstützung unbekannt" + "Ob die Software des Terminals die Menüsperre unterstützt, ist nicht bekannt.
    Kartenzahlungen sind trotzdem möglich." + reason per `error` (texts below) when one exists; action "Menüsperre erneut versuchen".
  - `inactive` (an earlier request proved support, the lock is not active): warning "Menüsperre nicht aktiv" + reason text per `error`:
    `readerOffline` "Das Terminal war nicht erreichbar.", `actionFailed`/`timeout` "Das Terminal hat die Einstellung nicht übernommen.",
    `serviceUnavailable` "SumUp ist gerade nicht erreichbar."; button "Menüsperre aktivieren" (primary). Text: "Ohne aktive Menüsperre
    kann das Terminal nicht für Zahlungen verwendet werden." (only in this state). No hint banners, list hints or other prompts exist
    for "support might be available now": the Admin retries by hand after a firmware update.
- Card **Kassen**: assigned registers as links to `/admin/kassen/:id`, or "Keiner Kassa zugeordnet."
- History (standard): events "Gekoppelt", "Umbenannt", "Deaktiviert", "Aktiviert", "Menüsperre aktiviert", "Menüsperre
  fehlgeschlagen", "PIN angezeigt", "PIN neu erzeugt".
- Remove: confirm "Das Kartenterminal wird bei SumUp entkoppelt. Danach am Terminal Verbindungen → API → Trennen wählen.";
  `terminalAssigned` → "Das Kartenterminal ist noch folgenden Kassen zugeordnet: {Kassen}."

## Admin: register form (010 `/admin/kassen/:id`)

New field **Kartenterminal** (`SearchableSelect`, optional): active terminals by name with status in the option text, first
option "Kein Kartenterminal". Details page shows "Kartenterminal: {name} ({Status})" or "Kein Kartenterminal". History field
label "Kartenterminal".

## Register selection (`/kassa`)

Tile gains a line "Karte: {Terminalname} – {Status}" when a terminal is assigned (status text as above; `offline` with warning
icon). No line without a terminal.

## Payment step (extends 010)

**Method control** (segmented, 56 px): "Bar" | "Karte" | "Bar + Karte".
- "Karte" and "Bar + Karte" are hidden without a terminal; disabled with the reason as visible text below the control when the
  terminal is not usable: `offline` "Kartenterminal nicht erreichbar", `lockInactive` (proven support, lock not active) "Menüsperre des Kartenterminals nicht
  aktiv"; `unavailable`/`unknown` lock states never disable or hint anything, `inactive` "Kartenterminal deaktiviert". `busy` stays enabled with the hint "Kartenterminal ist gerade beschäftigt"; `busyUnclear` (another register's payment on the shared terminal is unclear) is disabled with "Kartenterminal blockiert: Ergebnis einer Kartenzahlung unklar".
  Re-evaluated every 10 s.
- Hidden for totals ≤ 0 (payouts and 0,00 € stay cash, FR-036).

**Bar** (unchanged from 010).

**Customer bar** (feature 015): once a card payment has started (also for "Bar + Karte" with a cash part), the customer bar
above the basket is locked: "Kunde wechseln" and "Entfernen" are disabled until the payment is finished or aborted, so the
sale the terminal charges keeps the customer it started with. A refusal `customerInactive` at start shows the 010 text
"Kunde „{Name}“ ist nicht mehr aktiv. Bitte den Kunden entfernen." with "Kunde entfernen"; the card payment does not start.

**Karte**: "Zu zahlen {Summe}", "Mit Karte: {Summe}". Button "Kartenzahlung starten" (primary, 56 px).

**Bar + Karte**: field **Bar-Anteil** (number pad, required, 0 < x < Summe), then "Gegeben" + quick selects relative to the cash
part and "Rückgeld {Betrag}"; line "Offen für Karte: {Summe − Bar-Anteil}" (1.5 rem). Errors: "Der Bar-Anteil muss kleiner als
die Summe sein. Für eine reine Barzahlung „Bar“ wählen." / "Der gegebene Betrag ist kleiner als der Bar-Anteil." Button
"Rest mit Karte zahlen" (primary, 56 px).

**Card payment panel** (replaces the step's content while `active`; basket and navigation locked, leave guard on):

| State | Shown |
|---|---|
| `starting` | spinner, "Betrag wird an das Terminal gesendet …" |
| `running` + `waitingForCard` | "Bitte Karte an das Terminal halten oder einstecken." |
| `running` + `waitingForPin` | "Bitte PIN am Terminal eingeben." |
| `running` + `waitingForSignature` | "Bitte am Terminal unterschreiben." |
| `running` + `processing` / null | "Zahlung wird verarbeitet …" |
| `timingOut` | "Die Zahlung dauert zu lange und wird abgebrochen …" |
| `unclear` | warning: "Das Ergebnis der Kartenzahlung ist noch unklar. Bitte die Anzeige am Terminal prüfen." + "Es wird weiter bei SumUp nachgefragt." For Admins after 5 min: button "Als fehlgeschlagen markieren" (confirm: "Nur wählen, wenn die Zahlung im SumUp-Konto nicht als erfolgreich aufscheint.") |

Always visible: amount in 3 rem ("{Betrag}"), "Terminal: {Name}", for split payments "davon bar {Bar-Anteil} (Rückgeld
{Betrag})". Progress text in a polite `aria-live` region. Button "Zahlung abbrechen" (danger outline, 56 px) in `starting`/`running`;
after tapping: "Abbruch wird angefordert …" (disabled).

**Outcomes**:

| Outcome | Behaviour | Text |
|---|---|---|
| `succeeded` | confirmation as 010, then empty basket | status bar "Verkauf {Nr} über {Summe} abgeschlossen (Karte)." / "(Bar + Karte)." |
| `failed` (`declined`) | back to the step before starting, cash part kept | error banner "Die Kartenzahlung wurde nicht durchgeführt. Bitte erneut versuchen oder eine andere Zahlungsart wählen." |
| `aborted` | same | info banner "Die Kartenzahlung wurde abgebrochen." |
| `timedOut` | same | error banner "Die Kartenzahlung hat zu lange gedauert und wurde abgebrochen. Bitte erneut versuchen." |
| `resolvedFailed` | same | info banner "Die Kartenzahlung wurde als fehlgeschlagen markiert." |
| start refused `terminalOffline` | stays on step | "Das Kartenterminal ist nicht erreichbar. Bitte prüfen, ob es eingeschaltet und mit dem WLAN verbunden ist, oder bar kassieren." |
| start refused `terminalBusy` | stays on step | "Das Kartenterminal ist gerade mit einer anderen Zahlung beschäftigt. Bitte kurz warten und erneut versuchen." |
| start refused `serviceUnavailable` | stays on step | "Die Kartenzahlung ist gerade nicht möglich. Bitte bar kassieren oder später erneut versuchen." |
| start refused `configuration` | stays on step | "Die Kartenzahlung ist nicht richtig eingerichtet. Bitte einen Admin verständigen." |
| abort `abortNotPossible` | panel keeps following | "Die Zahlung wird bereits verarbeitet und kann nicht mehr abgebrochen werden. Bitte das Ergebnis abwarten." |
| 010 refusals at start | dialogs as 010 | as 010 |

**Resume** (FR-026): opening `/kassa/:id` calls `getCurrentCardPayment` first. Active → the basket is restored from `sale`, the
step opens with the panel. Ended in the last 10 min and not yet seen on this device → show its outcome once (succeeded:
confirmation; failed: banner with the restored basket).

## Overview, closing, transaction details (extend 010)

- Figures block gains rows "davon bar {cashTurnover}", "davon Karte {cardTurnover} ({cardCount} Zahlungen)" under "Umsatz".
  "Soll-Bestand (bar)" label replaces "Soll-Bestand" when the day has card payments.
- Closing screen: section **Kartenzahlungen** (heading + table: Zeit, Nr., Art, Betrag, Terminal, Beleg-Nr. SumUp; total row
  "Summe Karte"), with the hint "Kartenzahlungen sind nicht in der Kassa und werden nicht gezählt." Empty: "Keine
  Kartenzahlungen an diesem Tag."
- Transaction list: column **Zahlart** "Bar", "Karte", "Bar + Karte".
- Transaction details: block **Zahlung**: "Bar {Amount}" (with "Gegeben", "Rückgeld"), "Karte {cardAmount}" with "Terminal
  {name}", "SumUp-Beleg {transactionCode}". Cancellation of a card sale: "Karte −{Betrag} (Erstattung)".
- Storno confirmation for a card sale: "{Karte} werden auf die Karte zurückerstattet." plus, when there is a cash part, "{Bar}
  werden bar ausbezahlt." Refund failure: "Die Erstattung auf die Karte ist fehlgeschlagen. Bitte später erneut stornieren."
  (`refundNotAllowed` adds "Im SumUp-Konto sind Erstattungen nicht freigeschaltet.").

## Accessibility

- Status, outcomes and progress always in text; colour supplements. Panel progress `aria-live="polite"`, outcome banners
  `role="alert"` for errors.
- Focus: after an outcome, focus moves to the banner, then the scan field after a success (010 R10).
- PIN reveal is a button with `aria-pressed`; the PIN is not in the DOM while hidden.
