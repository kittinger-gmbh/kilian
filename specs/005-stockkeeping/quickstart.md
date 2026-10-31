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

## Automated checks

| Command (see 002's quickstart for the full invocations) | Covers |
|---|---|
| `dotnet test backend` in the SDK container with `KILIAN_TEST_SQL` | Unit: quantities, document validation per type, ledger deltas, revert lines, history coalescing, lookup classification. Integration: permission matrix of all new endpoints; locations/reasons (unique names, fixed reasons, `hasStock`, `inUse`); create/save/412/discard; finalize per type with the resulting stock sums; races (parallel transfers from one source, finalize vs. deactivation, double finalize, parallel reverts); article and vendor delete refusals; list sections and filters; lookup; OpenAPI contract (001–005 merged) |
| `npm ci && npm test && npm run lint && npm run api:check` in the Node container | `useAutosave` (fake timers: debounce, maximum wait, serial queue, 412), decimal confirmation, lookup flows, editors, list, details, admin pages, article stock column/filters/block, form presets, axe |
| `dotnet ef migrations has-pending-model-changes` in the SDK container | Migration matches the model |
| E2E: `podman build -t kilian:ci .`, image + SQL Server on `kilian-net`, Playwright container | `stock-us1…us7` at 360 and 1280 px with axe and overflow check; the earlier suites still pass |

## Manual validation scenarios

As User unless stated. Each maps to the spec.

1. **Master data (US1)** as Admin: "Admin" shows tiles "Lagerorte" and "Bewegungsgründe". Add locations
   "Laden" and "Lager Keller"; "laden " → duplicate message. Rename "Lager Keller" to "Keller" and back.
   "Bewegungsgründe" lists Einkauf, Verkauf, Umlagerung, Storno with "Fest" and no actions; add "Bruch",
   "Inventur", "Retoure". As User: no "Admin" tab; `PUT /api/movement-reasons/{Einkauf}` → 403, as Admin →
   409 `fixedReason`.
2. **Start page**: tiles "Lieferung erfassen", "Umlagern", "Korrektur", "Lagerbewegungen" ("Keine
   offenen"); sidebar shows the same four.
3. **Delivery by scan (US2)**: "Lieferung erfassen", choose "Dekowelt", "Laden" and "Lager Keller" → the
   address becomes `/start/lagerbewegungen/{id}`. Type `4006381333931` + Enter quickly → line added,
   focus in "Laden". Enter 10 and 5. Type "weiß" + Enter → preview; choose it; enter 2,5 → decimal
   confirmation; confirm. Scan `96385074` → "gehört zum Artikel … von Papierhaus", no create prompt. Scan
   a new valid EAN (e.g. 4012345678901) → create prompt → form with vendor and EAN preset → save → back
   in the delivery with the article added.
4. **Reload safety (US3)**: during scenario 3, reload after each step and close/reopen the browser: all
   lines and counts are there; "Gespeichert" shows within 2 s of a change. Open the draft in a second
   browser, change a count in both → the second gets "… inzwischen von … geändert".
5. **Finalize and stock (US2, US4)**: "Abschließen" → summary → confirm. The article page shows "Laden 10",
   "Keller 5", "Gesamt 15"; "Artikelliste" shows "Bestand" 15; filter "Ohne Bestand" hides it; the
   advanced search with "Lagerort: Keller" shows it with "Bestand Keller 5". A second, open delivery does
   not change these numbers.
6. **Discard (US3)**: start another delivery, add a line, "Verwerfen" → gone from the list; stock
   unchanged; `GET /api/stock-movements/{id}/history` still lists it with "Verworfen".
7. **Transfer (US5)**: "Umlagern" from "Keller" to "Laden": the line shows "Bestand Keller 5"; enter 7 →
   "Nur 5 vorhanden."; enter 3, finalize → Keller 2, Laden 13, total 15. Race: prepare two transfers of 2
   each from Keller, finalize both in two browsers at the same moment → one succeeds, the other shows
   "Bestand hat sich geändert … vorhanden 0".
8. **Correction (US6)**: "Korrektur", reason "Bruch", location "Laden", article by EAN: "Bestand 13";
   enter new count 11 → change "−2"; type change "+3" → new count 16. Change to new count 11 again; in a
   second browser finalize a transfer touching "Laden" for that article; finalize the correction →
   "Bestand war 13, ist jetzt …; Änderung neu berechnet" → confirm. New count below 0 → message, finalize
   refused. As Admin, deactivating "Laden" → refused with `hasStock`.
9. **List and revert (US7)**: "Lagerbewegungen": section "Offen" (with started/changed by) above
   "Abgeschlossen", newest first; filters by type, reason, location, vendor; start tile shows the open
   count. Open the delivery of scenario 5 → "Stornieren" → draft "Storno zu Lieferung Nr. …" with reason
   "Storno" and the opposite changes; finalize → if part of the stock was moved, refused with "vorhanden …"
   until the lines are adjusted; afterwards the original shows "Storniert durch Nr. …" and offers no
   "Stornieren"; a second `POST …/revert` → 409 `alreadyReverted`.
10. **History coalescing (FR-026)**: in a draft, change counts five times within a minute → one "Geändert"
    entry listing every changed line with its first and last value; wait more than a minute, change again
    → a second entry; another person's change → a separate entry.
11. **Deletes with references**: as Admin, delete an article that only appears in an open draft → the
    line shows "Artikel gelöscht – bitte entfernen." and finalizing is refused until removed; delete an
    article with finalized movements → refused with `hasStockMovements`; delete "Keller" or "Bruch" →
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
14. **Phone (FR-039)**: at 360 px the editors (cards, one input per location, sticky action bar not
    covering the focused input), the dialogs, the list sections and the admin pages have no horizontal
    scrolling; all actions are reachable by keyboard and touch.
15. **API directly (FR-040)**: with a User token: `POST /api/stock-locations` → 403;
    `PUT /api/stock-movements/{id}` without `If-Match` → 428; a correction with `reasonId` of "Einkauf" →
    `reasonId: notAllowed`; a line quantity `1.2345` → `tooManyDecimals`; finalize a finalized movement →
    `notDraft`; `GET /api/articles?stock=foo` → 400. Without a token → 401.
