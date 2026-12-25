# Data model: Commission goods (Kommissionsware)

**Feature**: [spec.md](./spec.md) | **Research**: [research.md](./research.md)

One migration, `AddCommissionGoods`. No new table.

## Changed tables

### Categories

| Column | Change |
|---|---|
| `ProceedsAccountId` | nullable |

- Check `CK_Categories_Account`: NULL exactly for `Category.CommissionId`, set for every other row.
- Seeded row: `CommissionId` = `00000000-0000-7000-8000-000000000101`, name "Kommissionsware", no parent, active, `NoCustomerDiscount` false, no account.
- Seeded history entry `Created`, actor `system`.

### ProceedsAccounts

- Check `CK_ProceedsAccounts_AccountNumber`: 2000–2999 without tax rate, **3000–3999 without tax rate**, 4000–4999 with tax rate.
- Derived kind: `Asset`, `Clearing`, `Proceeds`.

### Articles

| Column | Change |
|---|---|
| `BuyingPrice` | nullable |
| `SellingPrice` | nullable |

- The range checks stay (NULL passes). That normal articles have both prices is checked by `ArticleService`.

### RegisterSaleLines

| Column | Change |
|---|---|
| `TaxRate`, `TaxRateId` | nullable |

- Check `CK_RegisterSaleLines_TaxRate`: both NULL or both set.
- `AccountId` stays required; for these lines it is the Verrechnungskonto.

### Unchanged on purpose

- `RegisterSaleTaxTotals`: no row for lines without a tax rate. For a transaction: `Total = Σ Gross + clearing total`.
- `StockMovementLines`: one line per article, for commission articles with the summed count.
- `StockEntries`: no rows for commission articles.

## Rules

| Rule | Where checked | Answer |
|---|---|---|
| Built-in category: rename, account, deactivate, delete | `CategoryService`, `CategoryEndpoints` | 409 `builtInCategory` |
| Second top-level category "Kommissionsware" | unique index | 409 `name: duplicate` (as today) |
| Account missing on another category | `CategoryInput`, `CategoryUpdateInput` | 400 `proceedsAccountId: required` |
| Verrechnungskonto on a category outside "Kommissionsware" | `CategoryService` | 409 `proceedsAccountId: accountKind` |
| Article directly in the built-in category | `ArticleService` | 409 `categoryId: builtInCategory` |
| Article crosses the border between normal and commission goods | `ArticleService` | 409 `categoryId: commissionBoundary` |
| Price missing on a normal article | `ArticleService` | 400 `buyingPrice` / `sellingPrice`: `required` |
| Valuation on a commission article | `ArticleService` | 400 `valuation: notAllowed` |
| Commission article in a delivery, transfer or correction | `MovementRules`, `MovementFinalizer` | 409 `commissionArticle` with `lineIds` |
| Commission article in an Inventur | `InventoryEntryService` | 409 `commissionArticle` with the article name |
| Deleting a sold commission article | `ArticleServiceSupport` | 409 `hasStockMovements` with count (as today) |
| Same normal article twice in a sale | `SaleValidation`, `SaleRecorder` | 400 `lines: duplicateArticle` (as today) |

## Calculations

- Clearing total of a transaction or day = Σ `LineTotal` of the lines with `TaxRateId` NULL. Cancellations are negative.
- Day: `salesGross` and `cancellationsGross` = totals of their kind minus the clearing lines of their kind; `grossTurnover` is their sum.
- Expected balance = opening + sales + cancellations + clearing − card + deposits + withdrawals (withdrawals are negative). The result is the same as today.

## Basket (frontend only)

`BasketLine` + `isCommission`, `priceEntered`. A line's price can be corrected only while `priceEntered` is true.
