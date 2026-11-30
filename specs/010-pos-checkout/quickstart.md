# Quickstart & Validation: Point of Sale and Checkout (Kassa)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

How to check that the feature works. Setup (Podman network, local SQL Server container, test auth) is as in
[002's quickstart](../002-vendor-management/quickstart.md#local-sql-server); per `CLAUDE.md` every tool runs in a container.
No Azure change is needed: the migration `AddPointOfSale` runs at startup.

Prerequisite data (as Admin): tax rates 20 % and 10 %; proceeds accounts 4020 "Erlöse 20 %" (20 %) and 4010 "Erlöse 10 %"
(10 %); categories "Kerzen" (4020) and "Bücher" (4010); location "Laden" (active) and "Lager" (active); articles
"Stumpenkerze rot" (Kerzen, VK 9,90 €, EAN 4006381333931, stock 1 in "Laden"), "Duftkerze" (Kerzen, VK 20,00 €, no EAN), "Kochbuch" (Bücher, VK 10,00 €, EAN 9783161484100), and one deactivated article "Altware" with EAN
4012345678901.

## Automated checks

| Command (full invocations in `CLAUDE.md`) | Covers |
|---|---|
| `dotnet test backend` in the SDK container with `KILIAN_TEST_SQL` | Unit: `PosMath` against [pos-math.json](./contracts/pos-math.json), `DayRules`, `SaleDocument`. Integration: permission matrix; account ranges and kinds; register CRUD, `dayOpen`, `accountLocked`, `hasRegisterTransactions`; location `usedByRegisters`; sale (numbers, balance, turnover, tax totals, stock movement and ledger, negative stock); every refusal code; repeat finalize returns 200 with the same number; 10 parallel sales → numbers 1–10 without gaps and exact balance; close vs. sale race → `lastNumberChanged`; parallel double cancel → one 201, one 409; day rules across midnight with a fake `TimeProvider`; reopen only today; overview figures; movement list `type=sale`; `notRevertable` |
| `npm ci && npm test && npm run lint && npm run api:check` in the Node container | `posMath.ts` against the same fixture; basket reducer (scan increments, ± skipping 0, decimals, discounts, recalculation); scan classification (EAN vs. text); payment step (quick selects, change, below total); leave guard; closing screen (denomination sums, difference text); selection page states and preselection; admin registers and accounts; axe on every screen and dialog |
| `dotnet ef migrations has-pending-model-changes` in the SDK container | Migration matches the model |
| E2E: `podman build -t kilian:ci .`, image + SQL Server on `kilian-net`, Playwright container | `pos-us1…us7` at 360, 1024 (touch emulation) and 1280 px with axe, overflow and 44/56 px target-size checks; the earlier suites still pass |

## Manual validation scenarios

As User unless stated. The clock is the shop's (Europe/Vienna). Each maps to the spec.

1. **Accounts (US4)** as Admin: "Admin" shows tile "Konten"; `/admin/erloeskonten` redirects to `/admin/konten`. Add 2700
   "Kassa" → type "Aktivkonto", no tax-rate field. Add 3000 → range message naming both ranges. Filter "Aktivkonten" shows
   only 2700. A category's account selection does not offer 2700.
2. **Registers (US4)** as Admin: add "Kassa 1" (Laden, 2700) and "Kassa 2" (Laden, 2700) → both "Kassastand 0,00 €". Add
   "kassa 1 " → duplicate message. Try to deactivate location "Laden" → refused naming both registers.
3. **Selection (US1)**: open "Kassa" → two tiles "Bereit"; nothing preselected on a fresh browser; open "Kassa 1"; go back →
   "Kassa 1" is preselected.
4. **Deposit (US5)**: "Einlage" 100,00 € "Wechselgeld" → "Kassastand 100,00 €", transaction 1. "Entnahme" 150,00 € → "In der
   Kassa sind nur 100,00 €."
5. **Sale (US1)**: scan `4006381333931` twice → one line, count 2; scan `9783161484100`; set Kochbuch count to 1,5 → 15,00 €;
   tap "−" on Stumpenkerze twice → 1, then −1 marked "Rücknahme" (0 skipped); tap "+" twice → 1, then 2; line discount 1,00 € on
   Stumpenkerze → 18,80 €. Scan `4012345678901` → "Altware ist deaktiviert …", nothing added. Type "Duft" + Enter → search
   dialog prefilled with "Duft" listing Duftkerze, nothing added yet; choose it. Total 53,80 €. "Bezahlen" → quick selects "Passend", "100 €"; tap "100 €" → "Rückgeld
   46,20 €"; enter 50 → "kleiner als die Summe", button disabled; tap "Passend"; "Verkauf abschließen" → "Verkauf 2 über
   53,80 € abgeschlossen.", basket empty. Stock of Stumpenkerze rot at "Laden" is −1. "Lagerbewegungen" lists a "Verkauf"
   movement linking to "Verkauf 2 (Kassa 1)"; it offers no "Stornieren".
6. **Transaction discount (US6)**: Duftkerze + Kochbuch (30,00 €), "Rabatt auf Verkauf" 10 % → "−3,00 €", total 27,00 €;
   finalize; details show distributed 2,00 / 1,00 and tax totals 20 % (18,00 / 15,00 / 3,00) and 10 % (9,00 / 8,18 / 0,82).
   With a return line in the basket, the discount button shows the returns hint.
7. **Leave guard (US1)**: add a line, click "Übersicht" → "Verkauf verwerfen?"; cancel; reload → browser warning; reload anyway
   → empty basket.
8. **Cancellation (US7)**: open sale 2 in "Übersicht" → "Stornieren" → confirmation "53,80 € werden ausgezahlt" → Storno 4;
   balance and stock back; sale 2 shows "Storniert"; Storno 4 shows "Storno zu Verkauf 2"; neither offers "Stornieren".
9. **Overview (US3)**: figures match: opening balance 0,00, sales, returns, cancellations, discounts, deposits, tax table,
   "Soll-Bestand" = "Kassastand".
10. **Closing (US2)**: "Tagesabschluss" → enter total 0,10 € below → "Fehlbetrag −0,10 €", button disabled, no booking offered;
    "Nach Stückelung" with counts that add up → "Stimmt" → "Tag abschließen" → selection page shows "Tag abgeschlossen".
    Try a sale → closed banner. "Tagesabschlüsse" → today's closing offers "Tag wieder öffnen" → reopen → sell → close again
    (the list shows the first closing as "Wieder geöffnet").
11. **Missing closing (US2)**: with an open day on "Kassa 2", move the test clock past midnight (integration test) or wait
    for the next day: selection tile "Tagesabschluss für {gestern} fehlt"; opening it leads to the closing; sales refused
    until closed; the closing is recorded for yesterday.
12. **Two devices**: open "Kassa 1" in two browsers; open "Tagesabschluss" in A; sell in B; confirm the closing in A →
    "Inzwischen wurde gebucht…" and refreshed figures.
13. **Touch** (1024 px, touch emulation): every control on the sales, payment and closing screens is at least 44 px, primary
    ones 56 px; number pad works without a hardware keyboard; the soft keyboard does not open for the scan field.

## Performance check (R15a)

Seed 5.000 articles, 2 registers, 365 days × 150 transactions with the seeding script of the implementing PR, then measure
in the E2E container: scan → line < 1 s (p95), finalize < 500 ms (p95), overview and closings list < 1 s.
