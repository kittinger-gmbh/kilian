# Quickstart: Customer management (validation guide)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Contracts**: [openapi.yaml](./contracts/openapi.yaml),
[ui-routes.md](./contracts/ui-routes.md)

How to prove the feature works. Run everything in Podman as described in the repository's `CLAUDE.md` (SQL Server container
`kilian-sql` on `kilian-net`, .NET SDK 10 and Node 24 containers, Playwright image matching `frontend/package.json`).

## Prerequisites

- Local SQL Server per [002 quickstart](../002-vendor-management/quickstart.md#local-sql-server) and `KILIAN_TEST_SQL` set.
- The address register fixture `backend/tests/Fixtures/address-register/` (a few PLZ incl. 6020 Innsbruck with "Maria-Theresien-Straße",
  1010 Wien, a PLZ with two places) built from the real file headers verified in T001.
- Test auth users "User" and "Admin" (`Hosting/TestAuth`), a label printer fake (`FakeLabelConnector`), a register with an open day.

## Automated suites

| Suite | Command (inside the containers) | Proves |
|---|---|---|
| Backend unit | `dotnet test backend --filter Category!=Integration` | card number scramble (bijection over 0…99 999, pinned vectors), `PosMath` percent line discounts against `pos-math.json`, BEV parser on the fixture, history scrubbing, retention due dates |
| Backend integration | `dotnet test backend` | every endpoint and refusal code; ETag 412/428; two parallel creates get different numbers; anonymise vs finalize race; retention job with fake clock; directory swap while reading |
| Frontend | `npm test && npm run lint && npm run typecheck` | basket math (`posMath.ts` on the shared fixture), customer bar, line discount dialog €/%, list filter row, form with async dropdowns, axe |
| E2E | Playwright against `kilian:ci` (CI job `image-e2e`) | journeys US1–US7 below at 1280 px, 1024 px touch and 360 px |
| Performance | seeded run with 10 000 customers | list filter under 1 s (SC-007), card lookup under 2 s end to end (SC-001) |

## Journeys (expected outcomes)

1. **Customers in a list** (US1): create "Anna Muster" without card number → details show a number `2147391…`, valid check digit; create a
   second one → its number is not the next integer; enter a pre-printed `2147391` number with a wrong check digit → "Ungültige Prüfziffer.";
   enter an article EAN `2100000…` → "Die Nummer liegt nicht im Kundenkartenbereich"; save a third "Anna Muster" in the same PLZ and Ort →
   duplicate dialog, "Trotzdem speichern" works. Filter "Name: mus" and "Rabattstufe: Ohne Rabattstufe" → matching rows only.
2. **Till** (US2): basket € 100,00 → scan Anna's card → line "10 % Kundenrabatt", total € 90,00; set the line to 15 % → € 85,00, the
   default is gone; set back by removing the discount and re-linking; add 5 % whole-sale → € 85,50; € 5,00 instead → € 85,00; excluded
   category line € 50,00 + eligible € 50,00 with 5 % → € 90,25. Finalize → receipt shows the customer and "Kundenrabatt"; the day's
   "Rabatte" include it; cancel the sale → the cancellation is linked to Anna.
3. **Discount levels** (US3): create "Stammkunde 10 %", "Mitarbeiter 20 %"; set the default; a new customer form pre-selects it; delete
   a used level → refusal with the count; a User sees no "Rabattstufen".
4. **Sales and revenue** (US4): Anna's details list both transactions; "Gesamtumsatz" = sale − cancellation; a customer without sales
   shows € 0,00.
5. **Address directory** (US5): with the fixture imported, PLZ "602" offers "6020 Innsbruck"; street "Maria" offers
   "Maria-Theresien-Straße"; a free-text street is kept with the note. Run the job with a newer fixture → the reference date changes while
   a dropdown query runs uninterrupted; run it with a broken fixture → previous data stays, "Letzter Fehler" shown, alert query fires.
6. **Deactivate, anonymise, delete** (US6): deactivate → card refused at the till, hidden from search; reactivate. Anonymise Anna (Admin)
   → no field of hers appears in the list, the details, the history or a database search for her name/email/phone (SC-005); her sales and
   revenue unchanged. Delete a customer without sales as User → gone, number not issued again. A User cannot anonymise.
7. **Card label** (US7): "Kundenkarte drucken" → one label via the fake connector; the rendered image decodes to the card number; no price.
8. **Retention**: with the fake clock 3 years + 1 day after the last sale, run `--job maintenance` → the customer is anonymised (with sales)
   or deleted (without); the Admin list showed both 30 days before.

## Manual check of the job container

```bash
podman run --rm --network kilian-net -e ConnectionStrings__Kilian="$KILIAN_TEST_SQL" \
  -e AddressDirectory__SourceUrl=file:///work/backend/tests/Fixtures/address-register/fixture.zip \
  -v "$PWD":/work kilian:local --job maintenance; echo "exit $?"
```

Expected: exit 0, structured log lines `Retention` and `AddressDirectory` with counts and no personal data.
