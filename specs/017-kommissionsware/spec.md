# Feature Specification: Commission goods (Kommissionsware)

**Feature Branch**: `017-kommissionsware`

**Created**: 2026-12-25

**Status**: Draft

**Input**: User description: "We have some articles that we do not buy but take as commission-based sale. These articles have a few specialties: Stock is not tracked for them. They are not inventoried. We do not track them individually but by price group. Additionally, we also need the option to not have a sales price stored for such articles. If such a "Kommissionsware" without a stored price is added to the cart, a modal asks the user to enter the price. All of these articles should go into a special built-in category "Kommissionsware" that can also have one level of subcategories. In the checkout, a button "Kommissionsware" is added that opens a modal with the subcategories as tiles. When a subcategory is selected the list of articles in that subcategory shows for selection. The list shows name, price and the usual plus icon. The subcategory is shown on top."

## Overview

Adds commission goods: articles the shop sells for a vendor without buying them first. They live in the built-in category **Kommissionsware**, have no stock count, are not counted in an Inventur, and may have no stored selling price.

A **commission article** is an article whose category is a subcategory of "Kommissionsware". There is no separate marker; the category alone decides. One commission article stands for a whole price group (for example "Karten 3,50 €" or "Karten, freier Preis"), not for an individual item.

Builds on and amends:

- [003-tax-accounts-categories](../003-tax-accounts-categories/spec.md) and the accounts of [010-pos-checkout](../010-pos-checkout/spec.md): a built-in category without a proceeds account, and the new account type "Verrechnungskonto" (FR-001 to FR-006, FR-037 to FR-040).
- [004-article-management](../004-article-management/spec.md): "EK netto" and "VK brutto" are optional for commission articles; the category choice is restricted (FR-007 to FR-013).
- [005-stockkeeping](../005-stockkeeping/spec.md) and [007-inventur](../007-inventur/spec.md): sales of commission articles are listed in "Lagerbewegungen" without a stock effect; everything else there excludes them (FR-014 to FR-019).
- [006-label-printing](../006-label-printing/spec.md): labels without a price (FR-020).
- [010-pos-checkout](../010-pos-checkout/spec.md): a new way to add articles, and an entered unit price (FR-021 to FR-034).
- [010-pos-checkout](../010-pos-checkout/spec.md), [012-fiscalization-receipts](../012-fiscalization-receipts/spec.md) and [014-day-closing-review](../014-day-closing-review/spec.md): amounts on a Verrechnungskonto in day figures, receipts and signatures (FR-041 to FR-044).

### Decisions taken with the maintainer (2026-12-25)

- **Price group**: one article is one price group. There is no separate price group entity.
- **Vendor and buying price**: the vendor (the consignor) is required; "EK netto" is optional.
- **Settlement**: not part of this feature, neither a settlement with consignors nor a sales report for it.
- **Accounts**: "Kommissionsware" itself has no account. Each subcategory has its own: a proceeds account (4xxx) or a "Verrechnungskonto" (3xxx, no tax rate, only for commission goods). Which one, and at which tax rate, depends on the agreement with the consignor.
- **Verrechnungskonto amounts**: shown separately as "Verrechnung (ohne USt)", not as the shop's turnover; part of the amount paid and the cash balance; signed in the 0 % group.
- **Sales record**: sales of commission articles appear in "Lagerbewegungen" like other sales, marked as having no stock effect.
- **No migration**: there is no production data yet, so nothing handles existing categories or articles.
- **Where articles go**: only in subcategories, never directly in "Kommissionsware".
- **Ways to add at the till**: the new button, barcode scan and advanced search.
- **Discounts**: the existing setting "kein Kundenrabatt" decides per category, as for all other articles.
- **Moving**: an article can never change between normal goods and commission goods.
- **Entered price**: correctable in the basket. Adding the article again asks again; the same price raises the count, a different price gets its own line.
- **After adding**: the dialog closes.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Set up the category and its articles (Priority: P1)

An Admin opens "Kategorien", finds "Kommissionsware" and adds subcategories such as "Karten" and "Keramik", each with a proceeds account or a Verrechnungskonto. A User then creates commission articles in them, with or without a selling price.

**Why this priority**: Nothing can be sold as commission goods until the category and articles exist.

**Independent Test**: Create a Verrechnungskonto, add one subcategory with it and one with a proceeds account, and create one article with and one without a selling price; check both in the article list and on their details pages.

**Acceptance Scenarios**:

1. **Given** a new system, **When** an Admin opens "Kategorien", **Then** "Kommissionsware" is listed, marked "Fest", without an account.
2. **Given** the page "Konten", **When** an Admin creates the account 3600 "Verrechnung Karten", **Then** its type is shown as "Verrechnungskonto" and no tax rate is asked for or shown.
3. **Given** "Kommissionsware", **When** an Admin adds the subcategory "Karten", **Then** no account is pre-filled, one is required, and active proceeds accounts and Verrechnungskonten are offered.
4. **Given** any state, **When** an Admin tries to rename, deactivate or delete "Kommissionsware", **Then** the actions are not offered and the data interface refuses them.
5. **Given** the subcategory "Karten", **When** a User creates an article in it with name and vendor but without "EK netto" and "VK brutto", **Then** it is saved and shows "freier Preis" as its selling price.
6. **Given** an article in a normal category, **When** a User saves it without "VK brutto" or "EK netto", **Then** this is refused as before.
7. **Given** an existing normal article, **When** a User edits it, **Then** no commission subcategory is offered; for a commission article only the subcategories of "Kommissionsware" are offered.
8. **Given** a category outside "Kommissionsware", **When** an Admin chooses its account, **Then** no Verrechnungskonto is offered, and the data interface refuses one.

---

### User Story 2 - Sell commission goods with the button (Priority: P1)

A customer brings a card to the till. The cashier taps "Kommissionsware", then the tile "Karten", then the plus icon next to "Karten 3,50 €". The dialog closes and the article is in the basket.

**Why this priority**: This is the main way to sell goods that usually carry no barcode.

**Independent Test**: With two subcategories and priced articles, add an article with the button, finalize the sale, and check the recorded line.

**Acceptance Scenarios**:

1. **Given** the sales screen, **When** the cashier taps "Kommissionsware", **Then** a dialog shows one tile per selectable subcategory, sorted by name.
2. **Given** the tiles, **When** the cashier taps "Karten", **Then** the dialog shows "Karten" at the top, a way back to the tiles, and the active articles of that subcategory with name, price and plus icon.
3. **Given** the article list, **When** the cashier taps the plus icon of an article with a stored price, **Then** the article is added with count 1, the dialog closes and the scan field has focus.
4. **Given** the basket already holds that article at the same price, **When** it is added again, **Then** the count of its line rises by 1.
5. **Given** there is nothing to select, **When** the cashier opens the dialog, **Then** it explains in German that no Kommissionsware has been set up.

---

### User Story 3 - Enter the price while selling (Priority: P1)

The cashier adds "Karten, freier Preis". A dialog asks for the price; the cashier types 4,20 and confirms. The basket shows the article at 4,20 €.

**Why this priority**: Articles without a stored price cannot be sold otherwise.

**Independent Test**: Add an article without a stored price by button, scan and search; enter, cancel and correct prices; finalize and check the recorded unit prices.

**Acceptance Scenarios**:

1. **Given** a commission article without a stored price, **When** it is added by button, scan or advanced search, **Then** a dialog names the article and asks for its price, with the price field focused and empty.
2. **Given** the price dialog, **When** the cashier confirms 4,20, **Then** the article is added with count 1 and unit price 4,20 €, and all dialogs close.
3. **Given** the price dialog, **When** the cashier cancels, **Then** nothing is added; if it was opened from the article list, that list is shown again.
4. **Given** the price dialog, **When** the value is empty, 0, negative, above 99.999,99 or has more than two decimal places, **Then** it is refused with a German message at the field.
5. **Given** a line at 4,20 €, **When** the article is added again with 4,20, **Then** the count of that line rises by 1; **When** it is added with 5,00, **Then** a second line is created.
6. **Given** a line with an entered price, **When** the cashier taps its unit price, **Then** the price dialog opens with the current price, and confirming a new price updates the line and all totals.
7. **Given** a line with a stored price, **When** the cashier looks at its unit price, **Then** it cannot be changed.

---

### User Story 4 - Sales recorded, but no stock and no Inventur (Priority: P2)

Sales of commission articles can be looked up in "Lagerbewegungen" and on the article's page. The articles have no stock figure, cannot be delivered, transferred or corrected, and cannot be counted in an Inventur.

**Why this priority**: Without it, every sale would drive stock further negative and distort the Inventur, but selling itself works without this story.

**Independent Test**: Sell a mixed basket, then check stock movements; try to use a commission article in a delivery, transfer, correction and Inventur.

**Acceptance Scenarios**:

1. **Given** a basket with one normal and one commission article, **When** the sale is finalized, **Then** its movement of type "Verkauf" lists both; only the normal article's stock changes, and the commission line is marked "ohne Bestand".
2. **Given** a basket with commission articles only, **When** the sale is finalized and later cancelled, **Then** "Lagerbewegungen" lists both the sale and the cancellation, no stock changes, and the article's page shows both in its section "Lagerbewegungen".
3. **Given** an open Inventur, **When** a commission article's EAN is scanned in either mode, **Then** nothing is saved, and the error feedback says that Kommissionsware is not counted.
4. **Given** a delivery, transfer or correction draft, **When** a commission article is scanned or searched, **Then** it cannot be added, and a scan explains why.
5. **Given** the article list, **When** it shows a commission article, **Then** its "Bestand" is "–", and none of the stock filters other than "Alle" include it.

### User Story 5 - Verrechnungskonto on receipts and in the day closing (Priority: P2)

A customer buys a candle (20 %) and a card sold on a Verrechnungskonto. The receipt shows the card's amount apart from the taxed amounts. In "Tagesabschluss" the User sees it apart from the shop's own turnover, and the counted cash still matches.

**Why this priority**: Money collected for a consignor must not appear as the shop's own turnover.

**Independent Test**: Sell and cancel a mixed basket with a transaction discount; compare receipt, day figures and cash balance with a hand calculation.

**Acceptance Scenarios**:

1. **Given** a cash sale of 12,00 € at 20 % and 5,00 € on a Verrechnungskonto, **When** it is finalized, **Then** the total and the change of the cash balance are 17,00 €, the day's turnover rises by 12,00 €, and "Verrechnung (ohne USt)" rises by 5,00 €.
2. **Given** that sale, **When** its receipt is printed, **Then** the tax table has the row for 20 % and a separate row "Verrechnung (ohne USt)" with 5,00 €, and the rows add up to 17,00 €.
3. **Given** a day with a 0 % sale and a sale on a Verrechnungskonto, **When** "Tagesabschluss" is opened, **Then** the two amounts are shown in different rows, and only the 0 % sale counts as turnover.
4. **Given** that sale is cancelled, **When** the day is reviewed, **Then** both amounts are reversed in their own rows.

### Edge Cases

- **Deactivated subcategory**: it has no tile. Its active articles can still be added by scan and search, as for other categories.
- **Subcategory without active articles**: it has no tile.
- **Deactivated commission article**: it is not in the list; a scan gives the error of 010 FR-014.
- **Line discount and price correction**: a percentage discount is recalculated. If a discount in euros would exceed the new line amount, the new price is refused with a German message, and the line is unchanged.
- **Corrected price equals another line's price**: both lines stay separate.
- **Several lines at the same price**: adding the article again raises the first of them in basket order.
- **Return**: the cashier adds the article, enters the price to refund if none is stored, and makes the count negative as for other articles.
- **Stored price is added or removed during an open sale**: lines already in the basket keep their price.
- **Card payment running or payment screen open**: "Kommissionsware" is as unavailable as the other ways to add an article.
- **Scan while one of the new dialogs is open**: it does not add an article. Digits a scanner types into the price field are not a valid price (above the maximum) and are refused as in Story 3, scenario 4.
- **Deleting a commission article that was sold**: refused, as for every article with a finalized movement (FR-013).
- **Subcategory changes its account**: later sales use the new account; recorded sales keep the old one. Changing between a proceeds account and a Verrechnungskonto is allowed.
- **Return on a Verrechnungskonto**: the amount is negative in the row "Verrechnung (ohne USt)".
- **Transaction discount on a mixed basket**: it is distributed over all lines as in 010 FR-021, including lines on a Verrechnungskonto.
- **Two people edit at the same time**: the constitution's concurrency rule applies unchanged.

## Requirements *(mandatory)*

### Functional Requirements

#### Built-in category

- **FR-001**: The top-level category "Kommissionsware" MUST always exist exactly once, be active and be marked "Fest". It MUST NOT be renamed, deactivated, deleted or created by a person, neither through the interface nor through the data interface.
- **FR-002**: "Kommissionsware" MUST NOT have an account, as the only such category; the interface MUST NOT offer one and the data interface MUST refuse one.
- **FR-003**: Each subcategory of "Kommissionsware" MUST have exactly one account: an active proceeds account or an active Verrechnungskonto when chosen. No account MUST be pre-filled when creating one.
- **FR-004**: Subcategories of "Kommissionsware" MUST otherwise follow every rule of 003 for subcategories (rename, change account, deactivate, reactivate, delete, history).
- **FR-005**: "Kommissionsware" itself MUST NOT be assignable to articles, also while it has no subcategories (amends 003 FR-019).
- **FR-006**: The setting "kein Kundenrabatt" MUST be available on "Kommissionsware" and its subcategories and work as in 015 FR-027a. It MUST be off initially.

#### Commission articles

- **FR-007**: A commission article MUST have a name, an active vendor and an active subcategory of "Kommissionsware" when created. "EK netto" and "VK brutto" MUST each be optional; when entered, the ranges of 004 FR-007 apply. Both MUST stay required for all other articles.
- **FR-008**: The category of an article MUST NOT be changeable from a commission subcategory to any other category or the reverse, neither through the interface nor through the data interface. Changing between subcategories of "Kommissionsware" MUST be possible.
- **FR-009**: The article form MUST show which prices are optional as soon as a commission subcategory is chosen, and MUST NOT offer "Bewertung" for commission articles. The suggested selling price MUST be shown only while a buying price is entered and MUST NOT be filled in automatically for commission articles.
- **FR-010**: A stored selling price MUST be removable from a commission article. The change MUST appear in the history like every other price change.
- **FR-011**: Wherever the selling price of a commission article without one is shown, it MUST read "freier Preis". A missing buying price MUST be shown as "–".
- **FR-012**: When sorting by a price, articles without that price MUST come last in both directions. A price filter with a value MUST exclude articles without that price.
- **FR-013**: A commission article MUST NOT be deletable once a recorded sale contains it; the refusal MUST point to deactivation. EANs, manufacturer number, deactivation and history MUST work as for other articles.

#### Stock and Inventur

- **FR-014**: Commission articles MUST NOT have a stock count. No function MUST change or calculate stock for them.
- **FR-015**: Finalizing or cancelling a sale MUST record its movement (010 FR-027, FR-030c) with all its articles, including commission articles and also when there are only commission lines. Several lines of one commission article MUST appear there as one line with the summed count. Commission lines MUST NOT change stock and MUST be marked "ohne Bestand" in text wherever the movement's lines are shown.
- **FR-016**: Deliveries, transfers and corrections MUST NOT offer or accept commission articles. Scanning one MUST give a German message naming the article and the reason.
- **FR-017**: Inventory runs MUST NOT accept entries for commission articles in either mode or through the advanced search. A scan MUST give the error feedback of 007 FR-012 with the reason. Evaluation, value summary and booking MUST NOT contain them.
- **FR-018**: The column "Bestand" MUST show "–" for commission articles, and the filters "Mit Bestand", "Ohne Bestand" and "Negativer Bestand" MUST exclude them.
- **FR-019**: The details page of a commission article MUST NOT show the "Bestand" block and MUST identify the article as "Kommissionsware" in text. Its section "Lagerbewegungen" MUST list the article's sales and cancellations with their count and no resulting stock.

#### Labels

- **FR-020**: Labels MUST be printable for commission articles with an EAN. Without a stored selling price, the label MUST show the barcode and its digits but no price, and the quantity dialog MUST say so.

#### Selection dialog at the till

- **FR-021**: The sales screen MUST offer a button "Kommissionsware" for both roles, available whenever articles can be added. It MUST open a dialog with the subcategories as tiles.
- **FR-022**: The dialog MUST show a tile for each active subcategory with at least one active article, sorted by name ignoring capitalisation. Without any such subcategory it MUST show a German explanation.
- **FR-023**: Choosing a tile MUST show the subcategory's name at the top, an action back to the tiles, and its active articles sorted by name, each with name, price ("freier Preis" when none) and a plus icon button.
- **FR-024**: The plus icon MUST add the article with count 1. After the article is added, the dialog MUST close and the scan field MUST have focus.
- **FR-025**: Commission articles MUST also be addable by scan (010 FR-014) and advanced search (010 FR-015).
- **FR-026**: The dialogs MUST meet the touch sizes of 010 FR-045 and be fully operable by keyboard.

#### Entered price

- **FR-027**: Adding a commission article without a stored selling price MUST always open a price dialog first, regardless of how it is added. The dialog MUST name the article and accept a price greater than 0 and at most 99.999,99 with at most two decimal places, with decimal comma or point.
- **FR-028**: Cancelling the price dialog MUST leave the basket unchanged.
- **FR-029**: Adding an article MUST raise an existing line by 1 only when article and unit price are both equal; otherwise it MUST create a new line. A sale MAY therefore contain several lines of the same commission article; for all other articles it MUST still contain at most one. This amends 010 FR-014 for commission articles only.
- **FR-030**: The unit price of a line with an entered price MUST be correctable in the basket through the same dialog until payment starts. Unit prices of all other lines stay unchangeable (amends 010 FR-016).
- **FR-031**: Correcting a price MUST recalculate the line, its percentage discount and all totals. It MUST be refused when a discount in euros would exceed the new line amount.
- **FR-032**: An entered price MUST apply only to that line. It MUST NOT be stored on the article or suggested for later sales.
- **FR-033**: Line, transaction and customer discounts, returns, cancellations, receipts and fiscalization MUST treat a commission line like any other line, with the account of its subcategory and that account's tax rate, if any; the exceptions for a Verrechnungskonto are FR-041 to FR-044.
- **FR-034**: The data interface MUST refuse a sale line without a valid unit price and MUST record the unit price of each line with the sale.

#### Verrechnungskonto

- **FR-037**: "Konten" MUST accept account numbers from 3000 to 3999 as type "Verrechnungskonto", in addition to the ranges of 010 FR-001. The type MUST follow from the number range alone and MUST be shown and filterable in the list.
- **FR-038**: A Verrechnungskonto MUST have a number and a name and MUST NOT have a tax rate. All other rules for proceeds accounts (uniqueness, editing, deactivating, reactivating, deleting, history) apply unchanged.
- **FR-039**: A Verrechnungskonto MUST be offered and accepted only for subcategories of "Kommissionsware", never for other categories or registers.
- **FR-040**: A Verrechnungskonto MUST be deletable only while no category and no recorded sale refers to it.
- **FR-041**: A sale line on a Verrechnungskonto MUST be recorded with that account and without a tax rate, not with a rate of 0 %.
- **FR-042**: Amounts on a Verrechnungskonto MUST count in the sale's total, the payment and the cash balance. In the day figures they MUST NOT count as turnover, in total or per tax rate, but MUST be shown as their own figure "Verrechnung (ohne USt)", shown only when the day has such lines.
- **FR-043**: Receipts MUST show these amounts in their own row "Verrechnung (ohne USt)" of the tax table, without net and tax. The table's gross amounts MUST still add up to the total.
- **FR-044**: For the signature of the receipt, these amounts MUST be reported in the RKSV category for 0 %. The register's running total of all sales (010 FR-033) MUST keep including them, so it stays comparable with the signed turnover counter.

#### General

- **FR-035**: Every rule above MUST be enforced by the data interface as well, not only by the screens, with one exception: as today, the data interface takes the unit price of a sale line as sent and does not check whether it was stored or entered (cashiers are trusted, 015 FR-028).
- **FR-045**: The legacy import (009) MUST treat a target that holds only the category "Kommissionsware" as empty, and clearing test data MUST keep that category.
- **FR-036**: All screens MUST follow the design system and use German texts. The terms "Kommissionsware", "freier Preis" and "Verrechnungskonto" MUST be added to its glossary, and the two new dialogs to its pattern reference.

### Key Entities

- **Category "Kommissionsware"**: the one built-in category; top level, fixed name, always active, no account.
- **Commission subcategory**: an ordinary subcategory with a proceeds account or a Verrechnungskonto.
- **Verrechnungskonto**: an account from 3000 to 3999 with number, name and status, without a tax rate; only for commission subcategories.
- **Commission article**: an article in a subcategory of "Kommissionsware"; stands for a price group; has a vendor (the consignor), an optional buying and selling price, and no stock count or valuation.
- **Sale line**: may have no tax rate (Verrechnungskonto); its unit price is the stored selling price or the price entered by the cashier.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A cashier adds a commission article with a stored price in at most 3 taps from the sales screen.
- **SC-002**: A cashier adds a commission article without a stored price, including typing the price, in under 10 seconds.
- **SC-003**: After any mix of sales, returns and cancellations, no commission article has a stock change, and 100 % of its sales and cancellations are listed in "Lagerbewegungen".
- **SC-004**: No commission article appears in any Inventur entry, evaluation or booking.
- **SC-005**: In 100 % of tested baskets with stored and entered prices, discounts, returns and Verrechnungskonto lines, the total, tax table and day figures match a hand calculation to the cent.
- **SC-006**: Articles outside "Kommissionsware" behave exactly as before in article management, stock, Inventur and checkout.

## Assumptions

- The Admin chooses the account of each subcategory according to the agreement with its consignor; KILIAN does not check whether the tax treatment is right. Differential taxation (Differenzbesteuerung) is not covered.
- Subcategories hold few enough articles to scroll through; the selection dialog has no search field, because the advanced search exists.
- Today's permissions apply: Admins manage categories, both roles manage articles and sell.
- There is no production data yet, so no existing category or article needs converting. The legacy import (009) creates no commission articles; its only change is that "Kommissionsware" does not count as existing data (FR-045).

## Out of Scope

- Settling with consignors, commission rates, and sales reports per consignor, subcategory or price group.
- Price groups as separate master data.
- Prices entered at the till for normal articles.
- Tracking which individual items a consignor has delivered or taken back.
