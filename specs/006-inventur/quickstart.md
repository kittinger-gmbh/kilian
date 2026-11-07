# Quickstart & Validation: Inventory Count (Inventur)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

How to check that the feature works. Setup (Podman network, local SQL Server container, test auth) is as in
[002's quickstart](../002-vendor-management/quickstart.md#local-sql-server); per `CLAUDE.md` every tool runs in a
container. No Azure change is needed: the additive migration `AddInventory` runs at startup, back-fills the
effective time of existing movements and seeds the fixed reason "Inventur". `Shop__TimeZone` defaults to
`Europe/Vienna`.

Prerequisite data (as Admin, through the screens of 004/005): locations "Laden" and "Keller"; vendor "Dekowelt"
(Kalkulation 2,50); articles of "Dekowelt": A "Stumpenkerze rot" (EAN 4006381333931, EK netto 4,20 €), B
"Stumpenkerze weiß" (EAN 4012345678901, EK netto 3,00 €), C "Teelicht" (EAN 96385074, EK netto 0,50 €), D "Kerzenhalter"
(no EAN), E "Duftkerze" (EK netto 2,00 €). Deliveries finalized **before yesterday**: "Laden" A 10, B 5, D 3, E 4.
Transfers "Laden" → "Keller" finalized **today**: 2 × A and 3 × D (so D's current stock at "Laden" is 0). The scenarios use a run dated **the day before yesterday** (written "{T}") so it can be closed
and booked, and one dated **today** for the time rules.

## Automated checks

| Command (see 002's quickstart for the full invocations) | Covers |
|---|---|
| `dotnet test backend` in the SDK container with `KILIAN_TEST_SQL` | Unit: `ShopClock` (CET/CEST, year end), default valuation and adjusted flag, revaluation selection, evaluation view/filters/totals, booking deltas, lowest stock. Integration: logging and privacy (`InventoryPrivacyAndLoggingTests`: no actor ids, one line per action and refusal, no names, EANs or quantities); references (`InventoryReferenceTests`: article with entries refused with `hasInventoryEntries`, run of a later deactivated location closed and booked, `inactive`); permission matrix (User: open runs only, 404 otherwise); runs (one unbooked per location, date after last booked, lock after first entry, close before `closableFrom`); scans and entries (idempotent ids, unknown/invalid EAN, deactivated article, closed run, ETags, stale `articleEtag`); revaluation on remember, on article update and on reopen; evaluation with movements after the cutoff; booking (exactly once in parallel, `bookingChanged`, negative warning, frozen lines, ledger at the cutoff, movement list order); migration back-fill; OpenAPI contract (001–006 merged) |
| `npm ci && npm test && npm run lint && npm run api:check` in the Node container | Scan queue (order, retry with same id), sticky focus, tones (mocked `AudioContext`), Automatikmodus persistence, count/no-match/search dialogs, entries table, evaluation toggle and filters, reopen and booking dialogs, article valuation field, axe |
| `dotnet ef migrations has-pending-model-changes` in the SDK container | Migration matches the model |
| E2E: `podman build -t kilian:ci .`, image + SQL Server on `kilian-net`, Playwright container | `inventory-us1…us6` at 360 and 1280 px with axe and overflow check; the earlier suites still pass |
| Performance run (seed script of 005 extended: 5.000 articles, 2.000 with stock at "Laden", 5.000 entries) | Scan p95 < 0,5 s (SC-001), evaluation p95 < 2 s (SC-007) |

## Manual validation scenarios

As stated per scenario. Each maps to the spec.

1. **Runs (US1)** as Admin: header shows "Inventur"; the list is empty ("Noch keine Inventur angelegt."). "Neue
   Inventur" → "Laden", {T} → capture page "Inventur Laden zum {T}" with badge "Offen". Back to the list: one row,
   Artikel 0, Inventurwert 0,00 €, "Offen". "Neue Inventur" for "Laden" again → "Für „Laden“ gibt es bereits die
   Inventur zum {T}." Create "Keller" for today and close it from the list → disabled, hint "Schließen ist ab dem
   {morgen} möglich."; delete it (no entries) → gone. As User: only open runs, no "Neue Inventur", no close or reopen
   icon; `POST /api/inventory-runs` → 403.
2. **Auto mode (US2)** as User in "Inventur Laden zum {T}": the EAN field has focus. Tick "Automatikmodus"
   (Alt+A works too). Type `4006381333931` + Enter three times as fast as possible → three rows "Stumpenkerze rot",
   Anzahl 1, Bewertung 4,20 €, newest on top, three success tones and messages "„Stumpenkerze rot“ +1". Type
   `4006381333932` + Enter → "4006381333932 ist keine gültige EAN.", error tone; `4099999999990`-style unknown valid
   EAN → "Kein Artikel mit der EAN … gefunden."; the field is empty and focused each time. Click on empty page space →
   focus back in the field. Reload → Automatikmodus still ticked. Mute the device → messages alone tell the result.
3. **Manual mode (US3)**: untick Automatikmodus. Scan `4012345678901` → count dialog for B: Lieferant, Kalkulation
   "2,50", EK netto 3,00 €, Anzahl focused, Bewertung 3,00 € "Aus EK netto". Type 24, Tab, 2,00, tick "Bewertung
   merken", Enter → row B 24 × 2,00 €; message mentions "Bewertung gespeichert". Open B's article page → "Bewertung
   2,00 €" in "Preise", history "Bewertung: – → 2,00". Scan B again, Anzahl 1, change Bewertung to 1,00 € without
   remembering → row shows "1,00 € angepasst". Type "halter" + Enter → no-match dialog, "Erweiterte Suche" (Enter) →
   search "Kerzenhalter" → "Auswählen" → count dialog for D → 2 + Enter. Do all of it without the mouse.
4. **Revaluation (US3)**: in the article form set A's "Bewertung" to 3,50 € → the three A rows of scenario 2 now show
   3,50 €; B's adjusted row keeps 1,00 €. Remember 1,80 € for B through the count dialog → the non-adjusted B row
   becomes 1,80 €, message " Bewertung gespeichert, 1 weiterer Eintrag angepasst." (singular and plural per the contract, `inventory.count.saved.revalued`).
5. **Fix entries (US4)**: edit one A row via the pencil, Anzahl 2 + Enter → updated; delete another A row after the
   confirmation → gone, focus back in the field. Open the same row in two browsers and change both → the second gets
   the "changed in the meantime" message. The list shows the new Artikel count and Inventurwert.
6. **Evaluation (US5)**: in auto mode scan C once. "Auswertung" → "Bestand zum {T}, 23:59:59". Rows (after scenarios
   2–5: A counted 3, B 26, C 1, D 2): A Bestand 10 (today's transfer is not counted), Gezählt 3, Differenz −7, "3,50 €
   Bewertung"; B 5 / 26 / +21, "Bewertung"; C 0 / 1 / +1, "EK netto"; D 3 / 2 / −1, "EK netto"; E 4 / 0 / −4. "Nur
   Fehlende anzeigen" → only E; "Nur Differenzen anzeigen" → all five (none matches). Filter "Differenz von −10 bis −1"
   → A, D, E; the address carries the filters; "Filter zurücksetzen" clears them. The summary shows shown and total
   values. As User the page shows no close or book buttons.
7. **Close and reopen (US6)** as Admin: "Inventur schließen" → "Geschlossen"; the User list no longer shows it. Set
   C's Bewertung to 0,40 € in the article form → "Wieder öffnen" shows the warning "… folgender Artikel aktualisiert:
   Teelicht: 0,50 € → 0,40 € (1 Eintrag)"; confirm → open again, C's row 0,40 €. Close again → "Wieder öffnen" now
   shows no warning; cancel.
8. **Book (US6)**: "Differenzen ausbuchen" → dialog "Inventur Laden zum {T} ausbuchen?" with "5 Artikel werden korrigiert. Der Bestandswert ändert sich um …", the
   sentence "Danach kann die Inventur nicht mehr geöffnet werden." and the warning listing "Kerzenhalter: niedrigster
   Bestand −1" (D: 3 at {T}, −1 by the booking, −3 by today's transfer). Confirm → badge "Ausgebucht"; the columns read
   "Bestand alt", "Bestand neu", "Korrektur"; "Lagerbewegungen" lists "Korrektur vom {T}, 23:59" with reason
   "Inventur" and lines A −7, B +21, C +1, D −1, E −4 at "Laden"; current stock at "Laden": A 1, D −1. No reopen action
   exists anywhere; `POST …/reopen` → 409 `booked`.
8a. **Negative stock filter**: after scenario 8, D has −1 at "Laden" and 3 at "Keller". Book a correction of D at
    "Keller" to the new count 0 (any decreasing reason) → D's total is −1. "Artikelliste", "Bestand: Negativer Bestand"
    → only "Kerzenhalter"; "Mit Bestand" and "Ohne Bestand" do not list it. The filter is in the address and cleared
    by "Filter zurücksetzen".
8b. **Camera (US7)** on a phone (iPhone Safari and Android Chrome) against the dev deployment, as User: open the run
    of scenario 1 for "Keller" (create one), tap "Mit Kamera scannen" next to the EAN field → access prompt → live
    image. Automatikmodus on: hold "Stumpenkerze rot" in the frame → "„Stumpenkerze rot“ +1" visible above the camera
    image and tone, camera stays open; keep holding → no second entry; take it away and back after 2 s → second
    entry; an unknown EAN shows its error message above the camera image. Automatikmodus off: the camera closes and
    the count dialog opens; "Speichern" → the camera opens again by itself; scan again and cancel the count dialog →
    the camera stays closed, focus in the EAN field. In "Lieferung erfassen" (Dekowelt, Laden) the camera adds the line and
    focuses its count. Deny access in the browser settings → "Kein Kamerazugriff …", typing still works. On a desktop
    without camera the button is missing.
9. **Order of runs**: create "Laden" for a date before {T} → "Der Stichtag muss nach dem {T} liegen …".
10. **Frozen result**: rename A and change its Bewertung → the booked evaluation still shows the old name and value.
11. **Booking races**: send `POST …/book` twice in parallel with the same `If-Match` (integration test) → one 200, one
    412; exactly one movement with `inventoryRunId`.
