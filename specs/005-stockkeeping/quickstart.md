# Quickstart & Validation: Stockkeeping

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

How to check that the feature works. Setup (Podman network, local SQL Server container, test auth) is as
in [002's quickstart](../002-vendor-management/quickstart.md#local-sql-server); per `CLAUDE.md` every tool
runs in a container. No Azure change is needed: the additive migration `AddStockkeeping` runs at startup
and seeds the four fixed reasons.

Prerequisite data for the manual scenarios (as Admin): vendors "Dekowelt" and "Papierhaus"; the category
tree from 004's quickstart; articles of "Dekowelt": "Stumpenkerze rot" (EAN 4006381333931) and
"Stumpenkerze weiß"; one article of "Papierhaus" with EAN 96385074. Locations and reasons are created in
scenario 1.

**Amended 2026-11-01** (change plan C1–C10): scenarios 1, 3, 5, 9, 11 and 14 changed; 16–19 are new. Articles have no
number and an optional "Herstellerartikelnummer" (give "Stumpenkerze weiß" the number "KW-200" and the Papierhaus
article "PH-77" in the prerequisite data); movements have no number and are named like "Lieferung vom 01.11.2026, 14:32".

## Automated checks

| Command (see 002's quickstart for the full invocations) | Covers |
|---|---|
| `dotnet test backend` in the SDK container with `KILIAN_TEST_SQL` | Unit: quantities, document validation per type, ledger deltas, revert lines, history coalescing, lookup classification. Integration: permission matrix of all new endpoints; locations/reasons (unique names, fixed reasons, `hasStock`, `inUse`); create/save/412/discard; finalize per type with the resulting stock sums; races (parallel transfers from one source, finalize vs. deactivation, double finalize, parallel reverts); article and vendor delete refusals; list sections and filters; lookup; OpenAPI contract (001–005 merged) |
| `npm ci && npm test && npm run lint && npm run api:check` in the Node container | `useAutosave` (fake timers: debounce, maximum wait, serial queue, 412), decimal confirmation, lookup flows, editors, list, details, admin pages, article stock column/filters/block, form presets, axe |
| `dotnet ef migrations has-pending-model-changes` in the SDK container | Migration matches the model |
| E2E: `podman build -t kilian:ci .`, image + SQL Server on `kilian-net`, Playwright container | `stock-us1…us7` at 360 and 1280 px with axe and overflow check; the earlier suites still pass |

## Manual validation scenarios

As User unless stated. Each maps to the spec.

1. **Master data (US1)** as Admin: "Admin" shows tiles "Lagerorte" and "Bewegungsgründe"; every admin tile's count line
   reads "{n} aktiv" ("0 aktiv" for an empty list, "1 aktiv" for one item). Add locations
   "Laden" and "Lager Keller"; "laden " → duplicate message. Rename "Lager Keller" to "Keller" and back.
   "Bewegungsgründe" lists Einkauf, Verkauf, Umlagerung, Storno with "Fest" and no actions; add "Bruch",
   "Inventur", "Retoure"; the dialog offers "Erlaubt bei Korrekturen" (default "Erhöhen und verringern (+/−)"): set "Bruch" to "Nur verringern (−)". The fixed reasons read "Wird vom System verwaltet.". As User: no "Admin" tab; `PUT /api/movement-reasons/{Einkauf}` → 403, as Admin →
   409 `fixedReason`.
2. **Start page**: tiles "Lieferung erfassen", "Umlagern", "Korrektur", "Lagerbewegungen" ("Keine
   offenen"); sidebar shows the same four.
3. **Delivery by scan (US2)**: "Lieferung erfassen", choose "Dekowelt", "Laden" and "Lager Keller" → the
   address becomes `/start/lagerbewegungen/{id}`. Type `4006381333931` + Enter quickly → line added,
   focus in "Laden". Enter 10 and 5. Type "weiß" + Enter → preview (columns Hersteller-Nr., Name, …); choose it; enter
   2,5 → decimal confirmation; confirm. Type "kw-200" + Enter → the same article as the only hit. Scan `96385074` →
   "gehört zum Artikel … von Papierhaus", no create offer. Scan a new valid EAN (e.g. 4012345678901) → dialog "Keine
   Artikel mit der EAN 4012345678901 bei Dekowelt." with "Nach Name oder Herstellerartikelnummer suchen", "Neuen Artikel
   mit dieser EAN anlegen" and "Abbrechen"; "Nach Name … suchen" → no hit → the two create buttons; "Neuen Artikel mit
   dieser EAN anlegen" → form with vendor and EAN preset (name empty) → save → back in the delivery with the article
   added (the vendor field is now disabled, hint "Der Lieferant kann nicht geändert werden, solange Artikel erfasst sind."; the locations stay changeable; remove the line and the vendor is enabled again). Type "Neuheit" + Enter → the buttons "Neuer Artikel mit Name „Neuheit“" and "Neuer Artikel mit
   Herstellerartikelnummer „Neuheit“"; the second opens the form with the manufacturer number preset. Scan
   `4006381333932` (wrong check digit) → "4006381333932 ist keine gültige EAN.", no create offer, the input stays. Type
   "ph-77" (a Papierhaus number) → no hit at Dekowelt: the two create buttons, no message about the other vendor. No article number appears in the editor, the lines or the preview. The title is "Lieferung vom
   {Datum}, {Uhrzeit}" with the badge "Offen".
4. **Reload safety (US3)**: during scenario 3, reload after each step and close/reopen the browser: all
   lines and counts are there; "Gespeichert" shows within 2 s of a change. Open the draft in a second
   browser, change a count in both → the second gets "… inzwischen von … geändert".
5. **Finalize and stock (US2, US4)**: "Abschließen" → summary → confirm (success "Lieferung vom … wurde abgeschlossen."; the
   page title carries the badge "Abgeschlossen"). The article page shows "Laden 10",
   "Keller 5", "Gesamt 15"; "Artikelliste" shows "Bestand" 15; filter "Ohne Bestand" hides it; the
   advanced search with "Lagerort: Keller" shows it with "Bestand Keller 5". A second, open delivery does
   not change these numbers.
6. **Discard (US3)**: start another delivery, add a line, "Verwerfen" → gone from the list; stock
   unchanged; `GET /api/stock-movements/{id}/history` still lists it with "Verworfen".
7. **Transfer (US5)**: "Umlagern" from "Keller" to "Laden": the line shows "Bestand Keller 5"; enter 7 →
   "Nur 5 vorhanden."; enter 3, finalize → Keller 2, Laden 13, total 15. With the line listed "Von" and "Nach" are disabled with the hint "Kann nicht geändert werden, solange Artikel erfasst sind."; removing the line enables them again; `PUT` with another source while the draft has lines → 409 `headerLocked`. Race: prepare two transfers of 2
   each from Keller, finalize both in two browsers at the same moment → one succeeds, the other shows
   "Bestand hat sich geändert … vorhanden 0".
8. **Correction (US6)**: "Korrektur", reason "Bruch", location "Laden", article by EAN: "Bestand 13";
   "Grund" and "Lagerort" are disabled with the same hint once the line is listed (enabled again after removing it; a reload shows the line's location); `PUT` with another reason or a line at another location → 409 `headerLocked`. Enter new count 11 → change "−2"; type change "+3" → new count 16. Change to new count 11 again; in a
   second browser finalize a transfer touching "Laden" for that article; finalize the correction →
   "Bestand war 13, ist jetzt …; Änderung neu berechnet" → confirm. New count below 0 → message, finalize
   refused. The dropdown shows "Bruch (−)": a change of +3 with it → message "Mit dem Grund „Bruch“ kann der Bestand nur verringert werden.", "Abschließen" disabled; as Admin switch "Bruch" to "Nur erhöhen (+)" after the draft was saved with −2 → finalize refused with `directionNotAllowed`. As Admin, deactivating "Laden" → refused with `hasStock`.
9. **List and revert (US7)**: "Lagerbewegungen": section "Offen" (column "Erstellt", newest created first) above
   "Abgeschlossen" (column "Abgeschlossen") with identical, aligned columns, no number column and no status filter;
   the date is a link; pencil link ("… bearbeiten") on drafts, eye link ("… ansehen") on finalized rows; filters by type,
   reason, Von (locations, vendors) and Nach (locations), applied to both sections; start tile shows the open
   count. Open the delivery of scenario 5 → "Stornieren" → draft "Storno zu Lieferung vom …" with reason
   "Storno" and the opposite changes; finalize → if part of the stock was moved, refused with "vorhanden …"
   until the lines are adjusted; afterwards the original shows the badge "Storniert", "Storniert durch Korrektur vom …"
   (link) and offers no "Stornieren"; while the revert is still a draft the original shows "Abgeschlossen" and "Storno in
   Vorbereitung"; a second `POST …/revert` → 409 `alreadyReverted`.
10. **History coalescing (FR-026)**: in a draft, change counts five times within a minute → one "Geändert"
    entry listing every changed line with its first and last value; wait more than a minute, change again
    → a second entry; another person's change → a separate entry.
11. **Deletes with references**: as Admin, delete an article that only appears in an open draft → the
    line shows "Artikel gelöscht – bitte entfernen." and finalizing is refused until removed; delete an
    article with finalized movements → refused with `hasStockMovements`; deactivate an article with stock → refused with
    `hasStock` (scenario 18); delete "Keller" or "Bruch" →
    `inUse`; delete "Dekowelt" → refused.
12. **No negative stock (SC-004, FR-016)** after the scenarios, in the SQL container:
    `SELECT ArticleId, LocationId FROM StockEntries GROUP BY ArticleId, LocationId HAVING SUM(Delta) < 0;`
    returns no rows, and the article pages show exactly these sums (the integration tests assert the same).
13. **Performance (SC-001, SC-007)**, before opening the PR: seed 5.000 articles with 10.000 EANs, 5
    locations and 10.000 finalized movements (~150.000 ledger rows) with a one-off script generated in a Python container and run in the SQL container
    (not committed as test data). Time `GET /api/articles/lookup?input=<EAN>&vendorId=…` (< 1 s end to end
    incl. adding the line in the browser, server part ≪ 200 ms), `GET /api/articles` with `stock=inStock`,
    `stock=noStock`, `stockLocationId`, `GET /api/stock-movements` first and last page with each filter
    (< 1 s), and a delivery with 300 lines autosaving (each save < 2 s). Record the numbers in the PR
    description; drop the seeded rows afterwards.
14. **Phone and shell (FR-039)**: at 360 px the editors (cards, one input per location, sticky action bar not
    covering the focused input), the dialogs, the list sections, the article details and the admin pages have no
    horizontal scrolling; all actions are reachable by keyboard and touch. At 1280 px scroll a long page (article list,
    a delivery with many lines): header and sidebar stay in view, only the main content scrolls, and the editor's action
    bar and the status bar stay at the bottom; on a phone the header stays at the top.
15. **API directly (FR-040)**: with a User token: `POST /api/stock-locations` → 403;
    `PUT /api/stock-movements/{id}` without `If-Match` → 428; a correction with `reasonId` of "Einkauf" →
    `reasonId: notAllowed`; a line quantity `1.2345` → `tooManyDecimals`; finalize a finalized movement →
    `notDraft`; `GET /api/articles?stock=foo` → 400. Without a token → 401.
16. **Article details (C8)**: open an article with stock: the data stands in the groups "Artikel" (with the
    manufacturer number), "Preise" and "EANs" (one column at 360 px, two at 768 px, three at 1280 px); below "Bestand"
    the sections "Lagerbewegungen" and "Verlauf" are collapsed (button with chevron, `aria-expanded="false"`). Unfold
    "Lagerbewegungen" (first request only now): the delivery of scenario 5 appears with Datum, Art "Lieferung", Grund
    "Einkauf", Lagerort, Änderung "+10" / "+5" (one row per location) and an eye link; a transfer shows two rows ("−3" and
    "+3"); the open drafts do not appear. Seed 60 movements for the article → 50 rows and "Weitere laden". As a user without
    `stockMovements.view` (API test) the section is absent and `GET /api/articles/{id}/stock-movements` → 403.
17. **Status badge (C9)**: a draft's editor shows "Offen" next to the title, a finalized movement "Abgeschlossen", the
    original of a finalized revert "Storniert" (scenario 9).
18. **Deactivate with stock (C10)**: an article with stock → "Deaktivieren" (list and details) → confirm → error "„…“ hat
    noch Bestand (15) und kann nicht deaktiviert werden." and the article stays active; `PUT /api/articles/{id}/active`
    with `isActive: false` → 409 `hasStock`; a delivery finalized in parallel with the deactivation either wins (refusal)
    or the article is deactivated first and the finalize is refused with 409 `articleInactive` (C13); after a correction to 0, deactivating
    works; reactivating and editing an article with stock work.
19. **Manufacturer number in movements (C2, C5)**: scenario 13 of [004's quickstart](../004-article-management/quickstart.md);
    in a delivery "ab-100" finds the article by manufacturer number (exact number first), in a transfer the same input
    finds articles of all vendors.
20. **Deactivated articles and lookup limits (C13, C14)**: deactivate an article without stock; in a delivery of its vendor
    search for its name: the preview lists it with "Deaktiviert" and it can be chosen → dialog "Artikel deaktiviert" ("„…“ ist
    deaktiviert. Wieder aktivieren und hinzufügen?") → "Aktivieren und hinzufügen" → the article is active again and a line;
    "Abbrechen" adds nothing and keeps the text. The same for an EAN of the deactivated article. As a user without
    `articles.edit` only "„…“ ist deaktiviert und kann nicht erfasst werden." appears. Type "ab" → "Bitte mindestens 3 Zeichen
    eingeben." without a request (`GET /api/articles/lookup?input=ab` → 400 `input: tooShort`; an EAN is exempt). 21 matching
    articles → the preview shows 20 and "21 Treffer, die ersten 20 werden angezeigt. Bitte die Suche genauer fassen.".
    Deactivate an article that is already a line of a draft: the line says "Artikel deaktiviert – bitte entfernen.",
    "Abschließen" is disabled, saving keeps working; `PUT` of a draft with a new line of a deactivated article → 409
    `articleInactive` (`lineIds`); `POST .../finalize` → 409 `articleInactive` (revert drafts included).
