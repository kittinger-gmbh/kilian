# Quickstart & Validation: Article Management

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

How to check that the feature works. Setup (Podman network, local SQL Server container, test auth) is as
in [002's quickstart](../002-vendor-management/quickstart.md#local-sql-server); per `CLAUDE.md` every tool
runs in a container. No Azure change is needed: the additive migration `AddArticles` runs at startup.

**Amended by 005 (2026-11-01)**: articles have no number (scenarios below no longer check one) and an optional
"Herstellerartikelnummer"; the details page is grouped; an article with stock cannot be deactivated. The added checks are
scenarios 13 and 14.

Prerequisite data for the manual scenarios (as Admin, through the admin pages from 002/003): vendor
"Dekowelt" (factor 2,50), vendor "Papierhaus" (factor 2,00); tax rate 20 %, account 4020; categories
"Weihnachten" with subcategories "Kerzen" and "Kugeln", and the top-level leaf "Geschenkpapier".

## Automated checks

| Command (see 002's quickstart for the full invocations) | Covers |
|---|---|
| `dotnet test backend` in the SDK container with `KILIAN_TEST_SQL` | Unit: EAN normalisation and check digit, input validation, query parsing, history diffs. Integration: authorization matrix (User may edit, not delete), CRUD, list filters/counts/paging, `?` patterns, EAN uniqueness and races, custom EAN sequence (never repeats), vendor/category rules under races, ETag on EAN-only updates, `hasArticles` for vendors and categories, active counts; OpenAPI contract (001–004 merged) |
| `npm ci && npm test && npm run lint && npm run api:check` in the Node container | `ean.ts` (same vectors as the backend), `priceSuggestion.ts`, `articleQuery.ts`, list, form, EAN field, pagination, details, search, vendor/category count columns, axe |
| `dotnet ef migrations has-pending-model-changes` in the SDK container | Migration matches the model |
| E2E: `podman build -t kilian:ci .`, image + SQL Server on `kilian-net`, Playwright container | `articles-us1…us6` at 360 and 1280 px with axe and overflow check; the earlier suites still pass |

## Manual validation scenarios

As User unless stated. Each maps to the spec.

1. **Access (FR-001, FR-002)**: as User, the header shows "Artikelverwaltung"; it opens "Artikelliste"; the
   sidebar shows "Artikelliste", "Neuer Artikel", "Erweiterte Suche". The "Admin" tab stays hidden.
2. **Create with suggestion (US1)**: "Neuer Artikel": price fields disabled until "Dekowelt" is chosen.
   Category list shows "Weihnachten | Kerzen", "Weihnachten | Kugeln", "Geschenkpapier", not "Weihnachten".
   Name "Stumpenkerze rot", EK "3,96" → VK 9,90; EK "3,98" → 10,00; EK "1,23" → 3,10. Type VK "9,95",
   change EK → VK stays, hint shows the suggestion and "Vorschlag übernehmen". Save → status bar message;
   form cleared except vendor and category.
3. **Validation (US1-6, US1-7)**: save empty → messages at vendor, category, name, prices. As Admin in a
   second tab deactivate "Papierhaus" while the form has it selected → save refused with the vendor message.
4. **EANs (US2)**: add "4006381333931" (accepted, shown "4 006381 333931"), "96385074" (EAN-8), a valid
   UPC-A (12 digits; stored with a leading 0); "4006381333932" → check-digit message; "12345" → length
   message; "4006381333931" on a second article → message with a link to the first. "Eigene EAN erzeugen"
   → placeholder; after saving, the details page shows `2100000…` with "Eigene EAN"; the button is disabled
   now. Remove the custom EAN and generate again → a different number.
5. **List (US3)**: create or seed 120 articles (scenario 10's seed script with `--count 120`). Count line
   "… von 120 Artikeln"; 50 rows, "Seite 1 von 3"; page forward; filter by vendor, by category
   "Weihnachten" (includes "Kerzen" and "Kugeln"), by name, by VK range; search "kerze" and a full EAN;
   "Deaktivierte anzeigen"; "Filter zurücksetzen". Open an article and press "Zurück" → same filters and
   page; reload → same.
6. **Edit, status, delete (US4)**: on the details page check the groups "Artikel", "Preise" and "EANs" (no article
   number), stamps with names, and the collapsed "Verlauf" (unfold it). Edit name and VK, remove an EAN → one history entry with three lines, including "EAN entfernt:
   …". Deactivate and reactivate with confirmations. As User: no delete action. As Admin: delete → back to
   the list with the message; the deleted article's EAN can be added to another article.
7. **Conflict (US4-7, constitution)**: open the same article's edit page in two browsers; save in the first,
   then in the second → "Der Artikel wurde inzwischen geändert …" and the current values.
8. **Advanced search (US5)**: "rot kerze" finds "Stumpenkerze rot"; "Herstellerartikelnummer" "ab-1" finds the article with
   "AB-100"; vendor "Dekowelt" + EK 2–5; category
   "Weihnachten" + status "Deaktiviert"; EAN "400638?33393?" finds "4006381333931"; "von" > "bis" → message;
   no criteria → all articles with count. Back from a result → the search with its results again.
9. **Vendors and categories (US6)** as Admin: "Lieferanten" shows "Aktive Artikel" per vendor; "Kategorien"
   per category, "Weihnachten" = Kerzen + Kugeln; deactivating an article lowers the count. Deleting
   "Dekowelt" or "Weihnachten | Kerzen", or adding a subcategory beneath "Geschenkpapier" once it has
   articles → refused with the number of articles.
10. **Performance (SC-002, SC-003, SC-006)**, before opening the PR: against the local SQL Server
    container, seed 50.000 articles over 20 vendors and 100 leaf categories with 100.000 EANs (a one-off
    SQL script run in the SQL container, generated by a Python container; not committed as test data).
    With the app running locally, time (browser network panel or `curl -w '%{time_total}'` in a container):
    `GET /api/articles` first and last page, with `q=kerze`, `vendorId`, `categoryId` of a parent, a price
    range, `q=<13-digit EAN>`, and advanced searches combining name words, vendor, price ranges and
    `ean=400?…`. Expect list/search < 1 s, complete EAN < 200 ms, advanced search < 2 s; record the numbers
    in the PR description. Drop the seeded rows afterwards.
11. **Phone (FR-038)**: at 360 px the list (cards, "Filter" disclosure, pagination), the form with EAN list,
    the details page and the search have no horizontal scrolling; all actions reachable.
12. **API directly (FR-039)**: with a User token: `DELETE /api/articles/{id}` → 403; `POST /api/articles`
    with a deactivated vendor → 409 `vendorId: inactive`; with two custom EANs → 400 `customLimit`;
    `GET /api/articles?sellingPriceFrom=10&sellingPriceTo=5` → 400 `rangeReversed`; `PUT` without
    `If-Match` → 428. Without a token → 401.
13. **Manufacturer number (FR-004)**: "Neuer Artikel": field "Herstellerartikelnummer" after "Name". Save "AB-100" for
    "Dekowelt"; a second "Dekowelt" article with "ab-100" → "Die Herstellerartikelnummer ist beim Artikel „…“ bereits
    vergeben." at the field; the same number for "Papierhaus" is accepted; changing that article's vendor to "Dekowelt"
    → the same refusal; an empty field is saved as none ("—" in list and details); the list shows the column
    "Hersteller-Nr."; the history lists "Herstellerartikelnummer".
14. **Deactivate with stock (005, C10)**: once an article has stock (feature 005, quickstart scenario 5), "Deaktivieren"
    in list or details → error "„…“ hat noch Bestand (15) und kann nicht deaktiviert werden."; after the stock is
    cleared by a correction, deactivating works.
