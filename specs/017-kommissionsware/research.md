# Research: Commission goods (Kommissionsware)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-12-25

Based on the code of `main` at `6e91499`. Paths are below `backend/src/Kilian.Api/` or `frontend/src/`.

## R1 – The built-in category is a seeded row with a fixed id

- **Decision**: seed one `Categories` row with `HasData` and a constant `Category.CommissionId`. Its `Created` history entry is inserted by the migration with the actor `system`. `Categories.ProceedsAccountId` becomes nullable; a check constraint allows NULL for exactly this id. Changes that are not allowed are refused with 409 `builtInCategory`.
- **Rationale**: the same pattern as the fixed movement reasons (`MovementReasonConfiguration`, migration `AddStockkeeping`). A fixed id needs no extra column and no lookup.
- **Alternatives considered**: an `IsBuiltIn` column (a second truth for one row); creating the row at startup (races between instances, not visible in the migration); recognising it by name (fragile).

## R2 – "Commission article" is derived, never stored

- **Decision**: an article is a commission article when `Category.ParentId == Category.CommissionId`. One expression in `Categories/CommissionCategory.cs` is used by every query and check. The API returns `isCommission`.
- **Rationale**: the parent of a category never changes (003) and an article cannot cross the border (FR-008). The derived value therefore never changes, also for old records.
- **Alternatives considered**: a flag on `Articles` or `StockMovementLines` (can contradict the category, needs its own checks).

## R3 – Optional prices

- **Decision**: `Articles.BuyingPrice` and `SellingPrice` become nullable. `ArticleInput` validates only the format; `ArticleService` decides `required` after it has locked the category, and answers with the same 400 field codes as today. `valuation` on a commission article is refused with `notAllowed`.
- **Rationale**: only the service knows the category. The existing check constraints accept NULL.
- **Consequences**: sorting puts missing values last in both directions with an explicit "is null" key, because SQL Server sorts NULL first. Valuation code of the Inventur keeps a non-null price, because commission articles never reach it (R7); its queries filter them out. In the frontend, `Number(null)` is 0 and is not caught by TypeScript, so all price output goes through one helper `formatSellingPrice` ("freier Preis").

## R4 – Verrechnungskonto is a third account kind

- **Decision**: `AccountKind` gains `Clearing`, wire value `clearing`, derived from 3000–3999. The check constraint on `ProceedsAccounts` gains the range without tax rate. Categories accept `proceeds`; subcategories of the built-in category accept `proceeds` or `clearing`. The table keeps its name.
- **Rationale**: the kind already follows from the number and is not stored. Registers accept only `asset`, and the delete check already counts sale lines, so FR-039 and FR-040 need tests but no new code there.
- **Risk**: `Kind` currently means "proceeds" for everything outside 2xxx. Every comparison with `AccountKind` is reviewed in the task.

## R5 – Sale lines without a tax rate

- **Decision**: `RegisterSaleLines.TaxRate` and `TaxRateId` become nullable, both or neither (check constraint). No `RegisterSaleTaxTotals` row is written for such lines. The clearing amount of a transaction or day is the sum of `LineTotal` of the lines without a tax rate.
- **Rationale**: a sale line without a rate is exactly what the spec asks for (FR-041), and a 0 % row could not be told apart from it. `RegisterSaleTaxTotals` has the tax rate in its key.
- **Alternatives considered**: a pseudo tax rate "ohne USt" (would appear in "Steuersätze" and in the RKSV mapping); a stored clearing total per transaction (a second truth).

## R6 – Day figures

- **Decision**: `DayFigures` gains `clearingTotal: Money | null`, NULL when the day has no such line. `grossTurnover`, `salesGross` and `cancellationsGross` no longer contain clearing amounts. `cashTurnover`, `cardTurnover` and `paymentMethods` stay payment flows and still contain them. So `grossTurnover + clearingTotal = cashTurnover + cardTurnover`.
- **Display**: on days with clearing amounts, the calculation of the expected balance gets the row "Verrechnung (ohne USt)" after the cancellations. The printed day report gets the same row and "Eingenommen gesamt" before "davon Bar / davon Karte". The footer of "Belege" sums turnover and clearing, because its rows contain both. Without clearing amounts everything looks as before (SC-006).
- **Unchanged**: number of sales, returns, discounts, `cancellationsTotal`, expected balance, and the running total `TurnoverAfter` (FR-044). Closings stored earlier have no `clearingTotal` and are read as NULL.
- **Alternatives considered**: splitting cash and card per line kind. This is not possible: a split payment does not belong to single lines.

## R7 – Stock: movement line yes, ledger row no

- **Decision**: `MovementLedger.ForSale` receives the ids of the commission articles and writes no `StockEntries` row for them. The sale movement still gets its lines. Deliveries, transfers, corrections and Inventur entries refuse commission articles with the code `commissionArticle` when saving, when finalizing and when scanning. Lookups return `isCommission`, so editors can explain the refusal before saving.
- **Rationale**: stock is the sum of the ledger rows only, so no other stock code changes. `StockMovementLines` and `StockEntries` are independent today.
- **Article page**: `GET /api/articles/{id}/stock-movements` reads the ledger. For a commission article it reads the lines of finalized sale movements instead and returns `count` with `change = 0`.
- **Delete check**: it counts ledger rows only. Without a change, deleting a sold commission article would end in a foreign key error (500). It also counts finalized movement lines.
- **Filters**: "Ohne Bestand" is `sum = 0` today and would include commission articles; all three stock filters exclude them. `stockTotal` is NULL for them.

## R8 – The same article twice in one sale

- **Finding**: today a sale with two lines of one article is refused (`duplicateArticle` in `SaleDocument.Validate`), and `StockMovementLines` has a unique index on movement, article and location. Two prices for one commission article would fail at payment.
- **Decision**: the check moves from the static validation to `SaleValidation.CheckAsync` and `SaleRecorder`, which know the category. It keeps the answer 400 `lines: duplicateArticle` for normal articles and allows repeats for commission articles. The movement gets one line per article with the summed count; the sale keeps its separate lines. A sum of 0 (sale and return in one basket) stays as a line with 0.
- **Card payments**: `CheckAsync` runs before the money is taken, so `CardSettled` never needs to refuse.
- **Alternatives considered**: dropping the unique index (it protects the editors); allowing repeats for all articles (changes behaviour outside this feature).

## R9 – Entered price in the basket

- **Decision**: `BasketLine` gains `priceEntered`. The action `add` merges by article and unit price for commission articles, taking the first match; for others by article as today. A new action `setUnitPrice` recalculates percentage discounts and refuses a price below a euro line discount. `SaleLineInput` gains the optional `priceEntered`. The server ignores it when recording; it only survives in the stored request of a card payment, so a restored basket can still be corrected.
- **Transaction discount**: when a lower price makes a euro transaction discount larger than the subtotal, the basket drops it, as it does today when a count changes.
- **Trust**: the server takes unit prices as sent, as today (FR-035).
- **Dialog**: a new `PriceDialog` with a text field on `useDialogShell`. The existing `NumberPad` alone does not fit: OK and Escape do the same, and it blocks invalid input silently, so the messages of Story 3 could not appear. The dialog may embed it for touch input, as `DiscountDialog` does.

## R10 – Data for the selection dialog

- **Decision**: one new endpoint `GET /api/pos/commission-articles` (permission `pos.sell`) returns the active subcategories with their active articles, sorted, without empty ones. The dialog loads it each time it opens.
- **Rationale**: one request, no delay between tile and list, always current prices. A price group is one article, so the expected size is tens of rows.
- **Alternatives considered**: `GET /api/articles?categoryId=` (paged, one request per tile, no discount eligibility).

## R11 – Customer discount for articles picked in the search

- **Finding (existing defect)**: the article search result has no `customerDiscountEligible`. The till casts it and gets `undefined`, which counts as eligible. An article excluded by "kein Kundenrabatt" gets the customer discount when it is added through the advanced search. This affects normal articles today and would break FR-006.
- **Decision**: `Article` gains `customerDiscountEligible`, and the cast is removed. A regression test comes first (constitution I). **Own PR** (A in [plan.md](./plan.md#pull-requests)), because it affects sales today.

## R12 – Receipts

- **Decision**: receipt lines without a tax rate get the marker "V" and their own row "Verrechnung (ohne USt)" with the gross amount only. The tax table sums the stored line totals, which already contain the distributed discount.
- **Rationale**: today the receipt distributes the transaction discount again, per marker with its own rounding. On mixed receipts this can differ by a cent from the stored amounts and the day figures (SC-005). Using the stored totals removes that second calculation. Net and tax use `PosMath.TaxFromGross`, like the stored totals.
- **Own PR**: the calculation from stored totals is an existing defect and goes into PR B ([plan.md](./plan.md#pull-requests)). Marker "V" and the clearing row belong to the feature.

## R13 – Signature

- **Decision**: a line on a Verrechnungskonto is sent with `VATRate` 0 and the charge item type "not own sales" with zero VAT: `0x4154_2000_0000_0067`. It never counts as a "missing RKSV category".
- **Rationale**: fiskaltrust describes service type 6 as "Not own sales / Agency business" and VAT digit 7 as the zero rate ([charge item cases](https://docs.fiskaltrust.eu/docs/poscreators/middleware-doc/austria/reference-tables/ftchargeitemcase)). Its older table has "not own sales" as a type of its own ([v0 tables](https://docs.fiskaltrust.eu/docs/poscreators/middleware-doc/austria/reference-tables-v0)).
- **Confirmed in the sandbox on 2026-12-27** (T014, `clearing_capture.py --start`): no page lists the combined value, so two cash sales were sent to a newly started sandbox queue. 12,00 € at 20 % plus 7,00 € with `0x4154_2000_0000_0067`, and 13,00 € plus 8,00 € with `0x4154_2000_0000_0017`. Both were signed (`ftState` `0x4154_2000_0000_0000`), and the RKSV code has the second amount in the 0 % group both times (`12,00_0,00_0,00_7,00_0,00` and `13,00_0,00_0,00_8,00_0,00`). Requests and answers: `backend/tests/Fixtures/fiskaltrust/clearing-*.json`. `0x…0067` stays, because it names the kind of amount; `0x…0017` (goods, zero rate) would work too.
- **Still open**: the sandbox only shows how fiskaltrust signs the value. Whether these amounts belong in the 0 % group and outside the turnover is a question for the tax advisor before go-live.

## R14 – Legacy import tool

- **Decision**: `TargetPreconditions`, `Verification` and `TestDataCleaner` in `Kilian.Import` leave out `Category.CommissionId` and its history entry.
- **Rationale**: they treat any category as existing data, so the import would refuse every fresh database after this migration.
