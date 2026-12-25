# Quickstart: Commission goods (validation guide)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Texts**: [ui-routes.md](./contracts/ui-routes.md)

Run everything in Podman as described in the repository's `CLAUDE.md`, including the SQL Server container and `KILIAN_TEST_SQL`.

## Automated suites

| Suite | Command (inside the containers) | Proves |
|---|---|---|
| Backend | `dotnet test backend` | Rules of [data-model.md](./data-model.md#rules), day figures, receipts, signature request, import |
| Migration | `dotnet ef migrations has-pending-model-changes --project backend/src/Kilian.Api` | Model and migration match |
| Frontend | `npm test && npm run lint && npm run typecheck && npm run api:check` | Basket, dialogs, forms, generated types |
| E2E | Playwright against `kilian:ci`, `--trace off` | Journeys 1 to 5 at 360, 1024 (touch) and 1280 px |

## Journeys

1. **Set up** (US1): create account 3600 "Verrechnung Karten" (type "Verrechnungskonto", no tax rate). "Kommissionsware" shows "Fest" and cannot be renamed, deactivated or deleted. Add "Karten" with 3600 and "Keramik" with a 20 % account. Try 3600 on a normal category: not offered, refused by the API. Create "Karten 3,50 €", "Karten, freier Preis" and "Schale" (Keramik, € 12,00).
2. **Button** (US2): "Kommissionsware" → "Karten" → plus at "Karten 3,50 €": dialog closed, count 1, focus in the scan field. Again: count 2.
3. **Entered price** (US3): add "Karten, freier Preis" with 4,20, again with 4,20 → count 2; with 5,00 → second line. Correct 5,00 to 6,00. Cancel once → basket unchanged. Pay: the sale has separate lines, no `duplicateArticle`.
4. **Stock** (US4): after journey 3, "Lagerbewegungen" lists the sale with one line "Karten, freier Preis", count 3, "ohne Bestand". No `StockEntries` row exists. The article's page lists the sale. Its EAN is refused in a delivery and in an Inventur. Cancel the sale: listed too. Deleting the article is refused.
5. **Verrechnungskonto** (US5): cash sale of € 12,00 (20 %) and € 5,00 on 3600 → total € 17,00, day turnover + € 12,00, "Verrechnung (ohne USt)" + € 5,00, balance + € 17,00. The receipt's rows add up to € 17,00. Repeat with a 10 % transaction discount, split cash and card, and a cancellation; receipt, details and Tagesabschluss agree to the cent.

## Regression checks

- "Kein Kundenrabatt" on a normal category: an article added through the advanced search gets no customer discount (research R11).
- A day without commission goods: Tagesabschluss and day report are unchanged.
- The import accepts a freshly migrated database (research R14).

## Manual checks before go-live

- fiskaltrust sandbox: one mixed sale with a line on a Verrechnungskonto is accepted, and the amount is in the 0 % group (research R13).
- Tax advisor: Verrechnung amounts may be signed in the 0 % group and left out of turnover.
