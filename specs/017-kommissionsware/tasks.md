# Tasks: Commission goods (Kommissionsware)

**Input**: Design documents from `/specs/017-kommissionsware/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/openapi.yaml](./contracts/openapi.yaml), [contracts/ui-routes.md](./contracts/ui-routes.md), [quickstart.md](./quickstart.md)

**Tests**: INCLUDED (constitution I). Every test task comes before its implementation task and must fail for the right reason first.

**Organization**: three pull requests. PR A and PR B fix existing defects. PR C is the feature, grouped by user story. Paths are relative to the repository root; `Api/` stands for `backend/src/Kilian.Api/`, `Unit/` for `backend/tests/Kilian.Api.UnitTests/`, `Int/` for `backend/tests/Kilian.Api.IntegrationTests/`.

| PR | Branch | Phases | Starts when |
|---|---|---|---|
| **A** – customer discount in the search | `fix/search-customer-discount` | 1 | now |
| **B** – receipt tax table | `fix/receipt-tax-table` | 2 | now, parallel to A |
| **C** – Kommissionsware | `017-kommissionsware` | 3 to 11 | A and B are merged |

## Format: `- [ ] [ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: US1–US5 (user story phases only)
- **Model**: Haiku by default, Sonnet where a retry would cost more. Never Opus. After two failures on Haiku, use Sonnet; after two on Sonnet, stop and ask the maintainer (`CLAUDE.md`, "Model choice for tasks"). Record every escalation in the PR description.

## Rules for every task

- Install nothing on the host; run Node, .NET, SQL Server and Playwright in Podman as described in `CLAUDE.md`, and clean up afterwards.
- PR A and PR B each use their own worktree and branch from `main`. They contain no change of the feature.
- German texts are binding as written in [contracts/ui-routes.md](./contracts/ui-routes.md) and live in `frontend/src/i18n/de/*.ts`. API and data names are English.
- The lock order of sales stays: register → state → customer → articles by id → location.
- Whether an article is commission goods is always derived through `CommissionCategory` (research R2), never stored or compared by name.
- After a backend change of the API: build (refreshes `Api/openapi.json`), then `npm run api:generate`; `npm run api:check` must pass.
- Shared files are edited by one task at a time: `Api/Pos/SaleRecorder.cs`, `Api/Articles/ArticleService.cs`, `Api/Categories/CategoryService.cs`, `frontend/src/sections/pos/SalePage.tsx`, `frontend/src/sections/pos/basketReducer.ts`, `frontend/src/i18n/de/pos.ts`.
- Merging and pushing to `main` is the maintainer's decision.

---

## Phase 1: PR A – "Kein Kundenrabatt" in the advanced search (existing defect, research R11)

**Goal**: an excluded article gets no customer discount, however it is added.

**Independent Test**: link a customer with 10 %, add an article of an excluded category through the advanced search: no discount, and the line shows "kein Kundenrabatt".

- [ ] T001 Create the branch `fix/search-customer-discount` from `origin/main` in its own worktree under `.claude/worktrees/`, and run the backend and frontend suites once; note failures that already exist for the PR description. — Model: Haiku
- [ ] T002 [P] Write a failing test in `Int/Articles/ListArticlesTests.cs`: list and search results contain `customerDiscountEligible`, false when the category or its parent is marked "kein Kundenrabatt", true otherwise. — Model: Haiku
- [ ] T003 [P] Write a failing test in `frontend/tests/unit/pos/SalePage.customer.test.tsx`: with a linked customer, an excluded article picked in the advanced search gets no customer discount; an eligible one does. — Model: Haiku
- [ ] T004 Add `customerDiscountEligible` to `Api/Articles/ArticleResponse.cs`, `ArticleDetails.cs` and their queries in `ArticleQueries.cs`, with the same rule as `Api/Stock/ArticleLookup.cs` (one shared expression). Add it to `Article` and `ArticleDetails` in `specs/004-article-management/contracts/openapi.yaml`. — Model: Haiku
- [ ] T005 Regenerate the API types and use the field in `pickFromSearch` and the scan callback of `frontend/src/sections/pos/SalePage.tsx`; remove both casts, so that a missing field is a type error. — Model: Haiku
- [ ] T006 Extend `frontend/tests/e2e/customers-us2-till.spec.ts` with the excluded article added through the search. — Model: Haiku
- [ ] T007 Run all suites including e2e against `kilian:ci`, clean up, and open PR A `fix(pos): respect customer discount exclusion for searched articles`. — Model: Haiku

**Checkpoint**: PR A is ready for review.

---

## Phase 2: PR B – Receipt tax table from stored amounts (existing defect, research R12)

**Goal**: the amounts per tax rate on the receipt equal the stored sale and the Tagesabschluss to the cent.

**Independent Test**: a sale with 20 % and 10 % lines and a transaction discount whose shares round differently; receipt and transaction details show the same gross, net and tax per rate.

- [ ] T008 Create the branch `fix/receipt-tax-table` from `origin/main` in its own worktree under `.claude/worktrees/`. — Model: Haiku
- [ ] T009 Write failing tests: in `Unit/Receipts/ReceiptRendererTests.cs`, the tax table sums the stored line totals per marker; in `Int/Receipts/ReceiptModelLoaderPaymentTests.cs`, a sale whose current table differs from `RegisterSaleTaxTotals` by a cent, and its cancellation. Search the failing amounts with a small loop over prices and discounts, then pin them. — Model: Sonnet
- [ ] T010 Add the stored line total after the distributed discount to `ReceiptLine` in `Api/Receipts/ReceiptModel.cs` and fill it in `ReceiptModelLoader.cs` and in the preview of `Api/Company/CompanyProfileEndpoints.cs`. — Model: Haiku
- [ ] T011 Replace the second distribution in `TaxTable` of `Api/Receipts/ReceiptLayout.cs`: gross is the sum of the stored totals per marker, net and tax come from `PosMath.TaxFromGross`. Update the golden files in `Unit/Receipts/Golden` only where the amounts were wrong before, and list each changed file in the PR description. — Model: Sonnet
- [ ] T012 Run all suites including e2e against `kilian:ci`, clean up, and open PR B `fix(receipts): build the tax table from stored amounts`. — Model: Haiku

**Checkpoint**: PR B is ready for review. **PR C continues only after the maintainer has merged A and B.**

---

## Phase 3: Setup of PR C

- [x] T013 Rebase `017-kommissionsware` onto `origin/main` with PR A and PR B merged, run all suites once and note failures that already exist. — Model: Haiku
- [ ] T014 Confirm the charge item for Verrechnung amounts in the fiskaltrust sandbox (research R13): send a sale with a line `0x4154_2000_0000_0067` and check that it is accepted and lands in the 0 % group of the signature; otherwise use `0x4154_2000_0000_0017`. Record request, answer and decision in `specs/017-kommissionsware/research.md` and the recorded answer in `backend/tests/Fixtures/fiskaltrust/`. If no sandbox access is available, ask the maintainer; only the signature task of US5 waits for this. — Model: Sonnet

---

## Phase 4: Foundational (blocks all stories)

**Purpose**: data model and shared rules. Afterwards the app behaves as before, apart from the new category in the list.

- [x] T015 Write failing schema tests in `Int/Data/SchemaConstraintsTests.cs`: the seeded category exists with its `Created` history entry; an account is NULL only for it; accounts 3000–3999 only without tax rate; the tax rate columns of a sale line are both NULL or both set. — Model: Haiku
- [x] T016 [P] Extend `Unit/ProceedsAccounts/AccountKindTests.cs` with failing cases: 3000 and 3999 are `Clearing`, 2999 is `Asset`, 4000 is `Proceeds`. — Model: Haiku
- [x] T017 Add `Api/Categories/CommissionCategory.cs` (fixed id, `IsCommission` as entity check and as query expression) with tests in `Unit/Categories/CommissionCategoryTests.cs`. — Model: Haiku
- [x] T018 Change entities and configurations per [data-model.md](./data-model.md) (`Category`, `ProceedsAccount` with `AccountKind.Clearing`, `Article`, `RegisterSaleLine`) and create the migration `AddCommissionGoods` with the seeded row and history entry. — Model: Sonnet
- [x] T019 Adapt all code that relied on the changed columns being set, without new behaviour: category queries, responses, history and `CategoryService`; article responses, history and valuation; sale line responses, receipts and `FiscalGate`. Review every comparison with `AccountKind`. No `!` or `.Value` to silence the compiler without a check of the case. — Model: Sonnet
- [x] T020 Leave out the built-in category and its history entry in `backend/src/Kilian.Import/Target/` (`TargetPreconditions.cs`, `Verification.cs`, `TestDataCleaner.cs`), with failing tests first in `backend/tests/Kilian.Import.Tests/Integration`: a fresh database counts as empty; clearing test data keeps the category (FR-045). — Model: Haiku
- [x] T021 Adapt existing tests that expect an empty category list or exact counts in `Int/Categories/`, `frontend/tests/unit/categories/` and `frontend/tests/e2e/master-data-us3-categories.spec.ts`. — Model: Haiku
- [x] T022 Add helpers for a Verrechnungskonto, a commission subcategory and commission articles to `Int/Pos/PosTestData.cs`, `Int/Articles/ArticleApi.cs`, `frontend/tests/e2e/posHelpers.ts` and `frontend/tests/e2e/freeMasterData.ts` (free numbers from 3000 to 3999). — Model: Haiku

**Checkpoint**: all existing suites pass.

---

## Phase 5: User Story 1 – Set up the category and its articles (P1)

**Goal**: Admins create accounts and subcategories, Users create commission articles with or without prices.

**Independent Test**: spec, User Story 1.

### Tests first

- [x] T023 [P] [US1] Failing tests `Int/ProceedsAccounts/ClearingAccountTests.cs`: create without tax rate, tax rate refused, filter `kind=clearing`, refused for registers and normal categories, delete refused while used (FR-037 to FR-040). — Model: Haiku
- [x] T024 [P] [US1] Failing tests `Int/Categories/CommissionCategoryTests.cs`: rename, account, deactivate and delete refused with `builtInCategory`; "kein Kundenrabatt" can be changed; subcategories accept both account kinds and need one; `isBuiltIn` and `isCommission` in the answers (FR-001 to FR-006). — Model: Haiku
- [x] T025 [P] [US1] Failing tests `Int/Articles/CommissionArticleTests.cs`: optional prices, still required for normal articles; `builtInCategory`, `commissionBoundary` in both directions, change between subcategories allowed; `valuation: notAllowed`; removing a stored price with history (FR-007 to FR-010). — Model: Haiku
- [x] T026 [P] [US1] Failing tests in `Int/Articles/ListArticlesSortTests.cs` and `ListArticlesTests.cs`: articles without price come last in both directions and are excluded by price filters (FR-012). — Model: Haiku

### Backend

- [x] T027 [US1] Accept and list `clearing` accounts in `Api/ProceedsAccounts/` (input, response, endpoint filter). — Model: Haiku
- [x] T028 [US1] Implement the built-in rules and account kinds in `Api/Categories/CategoryService.cs`, `CategoryEndpoints.cs`, `CategoryInput.cs`, `CategoryUpdateInput.cs` and `CategoryResponse.cs`. — Model: Sonnet
- [x] T029 [US1] Move the price requirement from `Api/Articles/ArticleInput.cs` to `ArticleService.cs` under the category lock, and add the category border and valuation rules. — Model: Sonnet
- [x] T030 [US1] Return `isCommission` and nullable prices, and sort missing prices last, in `Api/Articles/ArticleQueries.cs`, `ArticleResponse.cs` and `ArticleDetails.cs`. Regenerate the API types. — Model: Haiku

### Frontend

- [x] T031 [P] [US1] Konten: type "Verrechnungskonto" in `frontend/src/sections/admin/proceedsAccounts/` (`accountNumber.ts`, list, filter, dialog, details without tax rate row), tests in `frontend/tests/unit/proceedsAccounts/`. — Model: Haiku
- [x] T032 [P] [US1] Kategorien: badge "Fest", account "–", reduced actions, edit dialog with "Kein Kundenrabatt" only, and the account choice for subcategories in `frontend/src/sections/admin/categories/`; adding stays possible when only a Verrechnungskonto is active. Tests in `frontend/tests/unit/categories/`. — Model: Sonnet
- [x] T033 [US1] Add `frontend/src/lib/formatSellingPrice.ts` ("freier Preis" for null, tested) and use it in the article list, details, history and search results in `frontend/src/sections/articles/`. No view may show "0,00 €" for a missing price. — Model: Haiku
- [x] T034 [US1] Article form (`frontend/src/sections/articles/ArticleFormPage.tsx`, `articleFormModel.ts`, `SellingPriceField.tsx`): offered categories by side, optional prices, no "Bewertung", suggestion not filled in; forms opened from a delivery offer no commission subcategory. Tests in `frontend/tests/unit/articles/`. — Model: Sonnet
- [x] T035 [US1] E2E `frontend/tests/e2e/commission-us1-setup.spec.ts` (quickstart journey 1) with axe checks. — Model: Haiku

**Checkpoint**: commission articles can be created, but not yet sold.

---

## Phase 6: Sale core (blocks US2, US3, US5)

**Purpose**: sales with commission lines are recorded correctly. No version may write stock for them.

- [x] T036 Write failing tests `Int/Pos/CommissionSaleTests.cs`: same commission article twice at different and at equal prices is accepted, a normal article twice is still refused with `duplicateArticle`; one movement line per article with the summed count, also when the sum is 0; no `StockEntries` for commission articles; a line on a Verrechnungskonto has no tax rate and no tax total; the same for cancellation, card payment and split payment. — Model: Sonnet
- [x] T037 [P] Write failing tests in `Unit/Stock/MovementLedgerTests.cs`: `ForSale` skips the given commission articles. — Model: Haiku
- [x] T038 Move the duplicate check from `Api/Pos/SaleDocument.cs` to `Api/Pos/SaleValidation.cs` (before a card payment starts) and `SaleRecorder.cs`; a settled card payment is never refused. — Model: Sonnet
- [x] T039 Record commission lines in `Api/Pos/SaleRecorder.cs` and `SaleCancellation.cs`: nullable tax rate, no tax total, summed movement lines, `MovementLedger.ForSale` without commission articles. — Model: Sonnet

**Checkpoint**: the data interface records commission sales; existing sale tests pass unchanged.

**Interim until phase 10**: a line without a tax rate is never signed or printed (`FiscalGate.CannotSignWithoutTaxRate`). A cash sale, the start of a card payment and a cancellation fail before anything is stored, charged or paid back. A card payment that is already settled (the account changed meanwhile) is recorded unsigned, with an error in the log. Phase 10 removes the three refusals and the unsigned path (`FiscalGate`, `SaleValidation`, `SaleCancellation`), and replaces the `Interim_` tests in `Int/Pos/CommissionSaleTests.cs` with tests that store and sign such lines, including the cash sale and its cancellation.

---

## Phase 7: User Story 2 – Sell with the button (P1) 🎯

**Goal**: button → tile → plus → in the basket.

**Independent Test**: spec, User Story 2.

- [x] T040 [P] [US2] Failing tests `Int/Pos/CommissionArticlesEndpointTests.cs`: order, only active, no empty groups, null price, discount eligibility including the parent, 401 and 403. — Model: Haiku
- [x] T041 [P] [US2] Failing tests `frontend/tests/unit/pos/CommissionDialog.test.tsx`: tiles, list with heading and way back, empty, loading and error states, plus adds and closes, focus in the scan field, keyboard use, axe. — Model: Haiku
- [x] T042 [US2] Implement `GET /api/pos/commission-articles` in `Api/Pos/CommissionArticleEndpoints.cs` with one query, map it in the endpoint registration, regenerate the API types. — Model: Haiku
- [x] T043 [US2] Build `frontend/src/sections/pos/CommissionDialog.tsx` on `useDialogShell` with touch sizes. — Model: Sonnet
- [x] T044 [US2] Add the button to `frontend/src/sections/pos/ScanRow.tsx`, connect the dialog in `SalePage.tsx`, and pause scans while it is open. — Model: Sonnet
- [x] T045 [US2] E2E `frontend/tests/e2e/commission-us2-button.spec.ts` (journey 2) at 360, 1024 (touch) and 1280 px; the spec selects its own subcategory by tagged name, because other specs create tiles too. — Model: Haiku

**Checkpoint**: commission articles with a stored price can be sold.

---

## Phase 8: User Story 3 – Enter the price while selling (P1)

**Goal**: articles without a stored price can be sold at an entered, correctable price.

**Independent Test**: spec, User Story 3.

- [ ] T046 [P] [US3] Failing tests in `frontend/tests/unit/pos/basketReducer.commission.test.ts`: merging by article and price, first match, normal articles as today; `setUnitPrice` recalculates percentages, refuses a price below a euro line discount, drops a transaction discount that no longer fits; `priceEntered` survives a restored card payment. — Model: Sonnet
- [ ] T047 [P] [US3] Failing tests `frontend/tests/unit/pos/PriceDialog.test.tsx`: focus, comma and point, every message of [ui-routes.md](./contracts/ui-routes.md), a scanned EAN is refused, Enter confirms, Escape cancels, axe. — Model: Haiku
- [ ] T048 [US3] Extend `frontend/src/sections/pos/basketReducer.ts` and `paymentRequest.ts` (`isCommission`, `priceEntered`, `setUnitPrice`). — Model: Sonnet
- [ ] T049 [US3] Add the optional `priceEntered` to `SaleLineInput` in `Api/Pos/SaleDocument.cs` and `isCommission` to `LookupArticle` in `Api/Stock/ArticleLookup.cs`, with tests in `Unit/Pos/SaleDocumentTests.cs` and `Int/Stock/ArticleLookupTests.cs`; regenerate the API types. — Model: Haiku
- [ ] T050 [US3] Build `frontend/src/sections/pos/PriceDialog.tsx` with a text field. — Model: Haiku
- [ ] T051 [US3] Open the price dialog in `SalePage.tsx` for button, scan, camera and search when no price is stored; pause scans; restore the focus. A normal article without price keeps today's message. Tests in `frontend/tests/unit/pos/SalePage.commission.test.tsx`. — Model: Sonnet
- [ ] T052 [US3] Make an entered unit price a button in `frontend/src/sections/pos/BasketLines.tsx`. — Model: Haiku
- [ ] T053 [US3] E2E `frontend/tests/e2e/commission-us3-price.spec.ts` (journey 3), including two prices in one sale. — Model: Haiku

**Checkpoint**: every commission article can be sold.

---

## Phase 9: User Story 4 – Sales recorded, no stock, no Inventur (P2)

**Goal**: sales can be looked up; stock and Inventur stay free of commission articles.

**Independent Test**: spec, User Story 4.

- [ ] T054 [P] [US4] Failing tests `Int/Stock/CommissionStockTests.cs`: refused in deliveries, transfers and corrections when saving and finalizing; `hasStock` false on movement lines; list filters; `stockTotal` null. — Model: Haiku
- [ ] T055 [P] [US4] Failing tests `Int/Inventory/CommissionInventoryTests.cs`: scan, manual entry and advanced search are refused with `commissionArticle`; nothing in evaluation and booking. — Model: Haiku
- [ ] T056 [P] [US4] Failing tests in `Int/Articles/ArticleMovementsTests.cs` and `ArticleActiveAndDeleteTests.cs`: the article's movements list sales and cancellations with `count` and `change` 0; deleting a sold commission article is refused with `hasStockMovements`, not an error 500. — Model: Haiku
- [ ] T057 [US4] Implement the refusals in `Api/Stock/MovementRules.cs`, `MovementFinalizer.cs` and `Api/Inventory/InventoryEntryService.cs`. — Model: Haiku
- [ ] T058 [US4] Implement `hasStock` in `Api/Stock/MovementResponse.cs`, the sales of commission articles in `Api/Articles/ArticleMovements.cs`, the filters and `stockTotal` in `ArticleQueries.cs`, and the delete check in `Api/Stock/MovementReferences.cs`; regenerate the API types. — Model: Sonnet
- [ ] T059 [P] [US4] Show "ohne Bestand" and the refusal messages in `frontend/src/sections/stock/`, tests in `frontend/tests/unit/stock/`. — Model: Haiku
- [ ] T060 [P] [US4] Show the refusal messages in `frontend/src/sections/inventory/` (auto mode with error tone, manual mode, search), tests in `frontend/tests/unit/inventory/`. — Model: Haiku
- [ ] T061 [US4] Article details without "Bestand" block and with the column "Anzahl"; "–" in the list (`frontend/src/sections/articles/`), tests in `frontend/tests/unit/articles/`. — Model: Haiku
- [ ] T062 [P] [US4] Labels without price: query types in `Api/Labels/LabelPrintService.cs`, hint in the dialogs in `frontend/src/sections/labels/`, tests in `Int/Labels/LabelPrintEndpointTests.cs` and `frontend/tests/unit/labels/` (FR-020). — Model: Haiku
- [ ] T063 [US4] E2E `frontend/tests/e2e/commission-us4-stock.spec.ts` (journey 4). — Model: Haiku

**Checkpoint**: stock and Inventur are safe.

---

## Phase 10: User Story 5 – Verrechnungskonto on receipts and in the day closing (P2)

**Goal**: Verrechnung amounts are shown apart from turnover, and everything adds up.

**Independent Test**: spec, User Story 5.

- [ ] T064 [P] [US5] Failing tests in `Unit/Pos/DayFiguresTests.cs`: `clearingTotal` null, positive, negative and 0; turnover without it; `grossTurnover + clearingTotal = cashTurnover + cardTurnover`; split payment and cancellation; expected balance unchanged. Existing cases stay unchanged. — Model: Haiku
- [ ] T065 [P] [US5] Failing tests in `Unit/Receipts/ReceiptRendererTests.cs`: marker "V", row "Verrechnung (ohne USt)" next to a real 0 % row, sum equals the total; day report with and without such amounts. — Model: Haiku
- [ ] T066 [P] [US5] Failing tests in `Unit/Fiscal/FiscalRequestBuilderTests.cs` and `Int/Fiscal/TransactionSigningTests.cs`: charge item and `VATRate` 0 for Verrechnung lines, never `missingRksvCategory`, also for cancellation and return. — Model: Haiku
- [ ] T067 [US5] Implement the day figures in `Api/Pos/DayFigures.cs` and `clearingTotal` in `Api/Pos/RegisterTransactionResponse.cs`; closings stored earlier read as null. Regenerate the API types. — Model: Sonnet
- [ ] T068 [US5] Implement the receipt and day report rows in `Api/Receipts/` (`ReceiptModel.cs`, `ReceiptModelLoader.cs`, `ReceiptLayout.cs`, `DayReportService.cs`). — Model: Sonnet
- [ ] T069 [US5] Implement the charge item in `Api/Fiscal/FiscalRequestBuilder.cs` and `FiscalGate.cs` with the value confirmed in phase 3. — Model: Haiku
- [ ] T070 [US5] Show the amounts in `DayCalculation.tsx`, `DayClosingTables.tsx` (including the footer of "Belege") and `TransactionDetailsPage.tsx` in `frontend/src/sections/pos/`; never "0 %" for a missing rate. Tests in `frontend/tests/unit/pos/`. — Model: Sonnet
- [ ] T071 [US5] E2E `frontend/tests/e2e/commission-us5-clearing.spec.ts` (journey 5): receipt, details and Tagesabschluss agree to the cent. — Model: Haiku

**Checkpoint**: the feature is complete.

---

## Phase 11: Polish and PR C

- [ ] T072 [P] Update `.specify/memory/design-guidelines.md` (section 3p with both dialogs, 3b with "Fest") and the glossary in `.specify/memory/design-system/kilian.md` ("Kommissionsware", "freier Preis", "Verrechnungskonto"). — Model: Haiku
- [ ] T073 Amend the contract files of 003, 004, 005, 007 and 010 as listed in [contracts/openapi.yaml](./contracts/openapi.yaml), delete `specs/017-kommissionsware/contracts/IMPLEMENTATION_PENDING`, and make `Int/Contract/OpenApiContractTests.cs` pass. — Model: Haiku
- [ ] T074 [P] Add notes "amended by 017" to the changed requirements in the specs of 003, 004, 005, 006, 007, 010, 012 and 014. — Model: Haiku
- [ ] T075 Walk through [quickstart.md](./quickstart.md) including the regression checks, and check every requirement FR-001 to FR-045 against a test; list gaps and close them. — Model: Sonnet
- [ ] T076 Run all suites including e2e at the three widths against `kilian:ci`, clean up Podman, and open PR C `feat(commission): sell commission goods` with escalations, the sandbox result and the open question for the tax advisor. — Model: Haiku

---

## Dependencies

```text
PR A (phase 1) ─┐
PR B (phase 2) ─┴─ merged ─ phase 3 ─ phase 4 ─ US1 ─ sale core ─┬─ US2 ─ US3
                                                                ├─ US4
                                                                └─ US5 (signature: sandbox result)
                                                                      all ─ phase 11 ─ PR C
```

- US3 needs the button of US2 for one of its three ways to add; scan and search work without it.
- US4 and US5 can run in parallel to US2 and US3. `Api/Articles/ArticleQueries.cs` is changed in US1 and US4, in this order.

## Parallel examples

- **Now**: phases 1 and 2, in two worktrees.
- **US1**: the four test tasks; later the pages "Konten" and "Kategorien".
- **After the sale core**: US2, US4 and US5 backend work, by different agents in different folders.

## Implementation strategy

1. Ship PR A and PR B on their own; they help today's sales.
2. First usable state of PR C: phases 3 to 7 (setup, sale core, button) with stored prices and proceeds accounts. It is for a demo only, not for `main`.
3. Add US3, then US4 and US5, then open PR C.
