# Quickstart: Customer management (validation guide)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Contracts**: [openapi.yaml](./contracts/openapi.yaml),
[ui-routes.md](./contracts/ui-routes.md)

How to prove the feature works. Run everything in Podman as described in the repository's `CLAUDE.md` (SQL Server container
`kilian-sql` on `kilian-net`, .NET SDK 10 and Node 24 containers, Playwright image matching `frontend/package.json`).

## Prerequisites

- Local SQL Server per [002 quickstart](../002-vendor-management/quickstart.md#local-sql-server) and `KILIAN_TEST_SQL` set.
- Test auth users "User" and "Admin" (`Hosting/TestAuth`), a label printer fake (`FakeLabelConnector`), a register with an open day.

## Automated suites

| Suite | Command (inside the containers) | Proves |
|---|---|---|
| Backend unit | `dotnet test backend --filter Category!=Integration` | card number scramble (bijection over 0…99 999, pinned vectors), `PosMath` percent line discounts against `pos-math.json`, duplicate key folding (`Hauptstraße 5` = `Hauptstrasse 5` = `Hauptstr. 5` = `HAUPTSTR.5`), history scrubbing, retention due dates |
| Backend integration | `dotnet test backend` | every endpoint and refusal code; ETag 412/428; two parallel creates get different numbers; anonymise vs finalize race; retention job with fake clock |
| Frontend | `npm test && npm run lint && npm run typecheck` | basket math (`posMath.ts` on the shared fixture), customer bar, line discount dialog €/%, list filter row, form with plain address fields, axe |
| E2E | Playwright against `kilian:ci` (CI job `image-e2e`) | journeys US1–US6 below at 1280 px, 1024 px touch and 360 px |
| Performance | seeded run with 10 000 customers | list filter under 1 s (SC-007), card lookup under 2 s end to end (SC-001); no check for the removed SC-003 |

## Journeys (expected outcomes)

1. **Customers in a list** (US1): create "Anna Muster" without card number → details show a number `2147391…`, valid check digit; create a
   second one → its number is not the next integer; enter a pre-printed `2147391` number with a wrong check digit → "Ungültige Prüfziffer.";
   enter an article EAN `2100000…` → "Die Nummer liegt nicht im Kundenkartenbereich (2147391…)."; save a third "Anna Muster" in the same PLZ and Ort →
   duplicate dialog, "Trotzdem speichern" works; a customer in the same PLZ and Ort at "Hauptstr. 5" next to one at "HAUPTSTRASSE 5" also triggers it. Enter PLZ "602" or "0123" → "Die PLZ besteht aus vier Ziffern und beginnt nicht mit 0." Filter "Name: mus" and "Rabattstufe: Ohne Rabattstufe" → matching rows only; open a customer and go back → the filters are still set, and the address holds no filter (only `page`).
2. **Till** (US2): basket € 100,00 → scan Anna's card → line "10 % Kundenrabatt", total € 90,00; set the line to 15 % → € 85,00, the
   default is gone; remove the discount (0) → the line stays without discount after a count change, replacing the customer and re-linking; a 1 % line discount on € 0.10 is stored as € 0.00 with its percent; add 5 % whole-sale → € 85,50; € 5,00 instead → € 85,00; excluded
   category line € 50,00 + eligible € 50,00 with 5 % → € 90,25. Finalize → receipt shows the customer and "Kundenrabatt"; the day's
   "Rabatte" include it; cancel the sale → the cancellation is linked to Anna.
3. **Discount levels** (US3): create "Stammkunde 10 %", "Mitarbeiter 20 %"; set the default; a new customer form pre-selects it; delete
   a used level → refusal with the count; a User sees no "Rabattstufen".
4. **Sales and revenue** (US4): Anna's details list both transactions; "Gesamtumsatz" = sale − cancellation; a customer without sales
   shows € 0,00.
4a. **Category flag** (US3 scenario 6): as Admin mark a category "Kein Kundenrabatt"; an article of it (and of a subcategory) added with a linked customer gets no default ("kein Kundenrabatt"); a User cannot change the checkbox.
4b. **Day's "Rabatte"** (US2 scenario 12): after a sale with customer defaults the day closing's "Rabatte" includes them.
5. **Deactivate, anonymise, delete** (US5): deactivate → card refused at the till, hidden from search; reactivate. Anonymise Anna (Admin)
   → no field of hers appears in the list, the details, the history or a database search for her name/email/phone (SC-005); her sales and
   revenue unchanged. Delete a customer without sales as User → gone, number not issued again. A User cannot anonymise. **Card replacement** (Admin): "Karte ersetzen" → new number shown, the old one refused at the till and never issued again.
6. **Card label** (US6): "Kundenkarte drucken" → one label via the fake connector; the rendered image decodes to the card number; no price.
7. **Retention** (US5 scenarios 6 and 7): with the fake clock exactly 3 years after the last sale (the due date itself), run
   `--job maintenance` → the customer is anonymised (with sales) or deleted (without), recorded as "automatisch"; the Admin list
   ("Aufbewahrungsfrist bis …") showed both within the 30 days before; a new sale restarts the period.

## Manual check of the job container

```bash
podman run --rm --network kilian-net -e ConnectionStrings__Kilian="$KILIAN_TEST_SQL" \
  -v "$PWD":/work kilian:local --job maintenance; echo "exit $?"
```

Expected: exit 0, one structured log line `Retention` with counts and no personal data.
