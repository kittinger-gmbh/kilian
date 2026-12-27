# Feature Specification: Point of Sale and Checkout (Kassa)

**Feature Branch**: `claude/elastic-swartz-091f8f`

**Created**: 2026-11-11

**Status**: Draft

**Input**: User description: "Checkout process. Now we add the sales of articles in the shop. Consider that we are in Austria so the solution needs to comply with local regulations. For fiscalization, we will add an external library / integration down the line so this does not need to be considered straight away but keep it in mind. Features I want to have in v1: The admin should be able to create a new POS. Each POS has a name and is linked with a stockkeeping location and an assets account in the 2xxx range (extend the current accounts functionality and identify the type by range rather than adding this a second time). Multiple POS can exist for the same location and account number. The user can start the POS and select one from the active ones. The selection from the last session is the default. Consider that the user might be using a touch screen even on the desktop so buttons need to be sized accordingly. In the POS, the user can scan barcodes to add active articles to the transaction. Deactivated articles show an error message. The user can also open the advanced search dialog from here to add an article. By default, the item count is one, the user can adjust it and also remove the article again. Amounts can be negative (counts as return). The user can discount an article (by amount) and also discount the overall transaction (by amount or percent). When closing the transaction, the total is shown and the user can select the payment method (currently cash only). When selecting cash, the user can (but does not have to) enter the amount handed over by the customer (include quick selects), and is then shown the return amount. From this page they can finalize the sale. Once the sale is finalized, the stocks are updated (they can become negative). The POS records the cash balance in the register and adjusts it with each transaction. The initial balance when creating a POS is 0. A feature exists for cash withdrawals and deposits that also affects the cash balance. There is an overview of the current balance, income during the day, transactions, etc. A day can be closed. To do that, the user has to count the money in the register and enter the amount - either as a total or as counts of euro denominations. If the balance does not match, the day cannot be closed. Once the day is closed, no further transactions can be recorded unless the day is unlocked again. If a day is not closed (after midnight), no more sales are possible until that day is closed retroactively. This state is also clearly shown on the POS selection page. Receipts will come later, for now just record everything digitally."

## Overview

This feature lets the shop sell articles. An Admin sets up one or more registers ("Kassen"), each tied to a stock location (feature 005) and a cash account. Staff open a register, scan or search articles into a sale, take cash and finalize it; stock and the register's cash balance follow automatically. Cash put into or taken out of the register is recorded as a deposit ("Einlage") or withdrawal ("Entnahme"). Each register's business day ends with a cash count and a day closing ("Tagesabschluss").

**Austrian context.** In Austria, a business that must use a cash register (Registrierkassenpflicht, § 131b BAO) has to record every cash sale individually, completely, in order and without later alteration, and must issue a receipt (Belegerteilungspflicht, § 132a BAO) signed by a registered security device (RKSV). Receipts and signing are out of scope for this version (see Assumptions), but every sale is recorded so that both can be added later without changing what was recorded: each register has a fixed identifier, each sale a gap-free sequential number per register, a timestamp, its lines, totals per tax rate and a running turnover total. **Until receipts and fiscalization exist, this version is not sufficient for live operation in a business that falls under the Registrierkassenpflicht.**

**Terms used in this spec**

| Term | German (UI) | Meaning |
|---|---|---|
| Register | Kassa | A point of sale with a name, a stock location and a cash account |
| Transaction | Buchung | Anything that changes a register's cash balance: a sale, a deposit or a withdrawal |
| Sale | Verkauf | A finalized basket of article lines paid in cash; may contain returns |
| Return line | Rücknahme | A sale line with a negative count |
| Deposit / withdrawal | Einlage / Entnahme | Cash put into / taken out of the register without a sale |
| Business day | Kassentag | One calendar day (Europe/Vienna) of one register on which at least one transaction was recorded |
| Day closing | Tagesabschluss | Counting the cash and closing a business day |
| Expected balance | Soll-Bestand | The cash balance the register should hold according to its transactions |

## Clarifications

### Session 2026-11-11

- Q: Who may unlock a closed day, and which days? → A: Both roles, Admin and User, and only the register's closing of the current calendar day. Closings of earlier days are final.
- Q: Can a finalized sale be cancelled ("Storno") as a whole? → A: Yes. "Stornieren" records a linked counter-sale with every line negated, as a new transaction on the current business day. A sale can be cancelled once; a cancellation cannot be cancelled.
- Q: Can a cash difference be booked to allow closing? → A: No. There is no difference booking; a day can only be closed when the counted cash equals the expected balance.
- Q: Are fractional counts allowed at the register? → A: Yes, with at most one decimal place (for example 1,5).
- Q: Is an unfinished basket kept? → A: No. A basket exists only on the open screen until it is finalized; reloading or leaving discards it.
- Q: How do sale stock movements appear in "Lagerbewegungen"? → A: One movement per sale (and per cancellation), listed like other movements and filterable by type.
- Q: What happens when an Admin deactivates a location that an active register uses? → A: It is refused, naming the registers; they must first get another location or be deactivated.
- Q: What happens when text that is not a barcode is typed into the scan field? → A: The advanced search dialog opens with the text prefilled and searched; nothing is added automatically. Only a valid EAN is a direct hit.
- Q: Are the denomination counts of a closing stored? → A: No. Counting by denomination is a helper on the closing screen only; just the counted total is sent and stored.
- Q: Which price does a return line use when the price changed since the purchase? → A: The current selling price; the User lowers the refund with a line discount. Unit prices are never editable at the register.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Sell articles at a register (Priority: P1)

A User at the shop counter opens "Kassa", picks the register (the one used last on this device is preselected) and gets the sales screen. They scan the barcodes of the articles the customer brings; each scan adds the article with count 1, or raises the count by 1 when it is already in the basket. An article without a readable barcode is found through the advanced search dialog. They adjust counts with large plus/minus buttons or by typing, remove a line, give a discount on a line, and finally choose "Bezahlen". The payment screen shows the total and the payment method "Bar". The User may enter the amount the customer handed over, or tap a quick-select amount; the change to give back is shown in large figures. "Verkauf abschließen" finalizes the sale: the stock at the register's location goes down, the register's cash balance goes up, and an empty basket is ready for the next customer.

**Why this priority**: Selling is the purpose of the feature; all other stories support or control it. With registers created by an Admin (Story 4 provides the setup), this alone lets the shop sell and keeps stock right.

**Independent Test**: With one register on location "Geschäft" and articles with stock, scan two different articles, scan the first again, set the second article's count to 3, give 1,00 € discount on it, pay with "50 €" quick select, check the change shown, finalize; check stock decreased by 2 and 3, the register's balance increased by the total, and the sale appears in the register overview with number 1.

**Acceptance Scenarios**:

1. **Given** a signed-in User and two active registers, **When** they open "Kassa", **Then** they see a selection page listing the active registers as large tiles with name, location and day status, and the register they used last on this device is preselected.
2. **Given** the sales screen with an empty basket, **When** the User scans the EAN of an active article, **Then** a line with the article's name, unit price (its "VK brutto"), count 1 and line total is added, and the basket total updates.
3. **Given** the article is already in the basket, **When** its EAN is scanned again, **Then** the existing line's count goes up by 1 instead of adding a second line.
4. **Given** the sales screen, **When** a scanned EAN belongs to a deactivated article, **Then** nothing is added and a German error message names the article and says it is deactivated.
5. **Given** the sales screen, **When** a valid EAN is scanned that no article carries, **Then** nothing is added and a German error message shows the scanned value and offers to open the advanced search.
5a. **Given** the sales screen, **When** the User types "Duftkerze" into the scan field and presses Enter, **Then** the advanced search dialog opens with "Duftkerze" prefilled and its results shown; nothing is added until the User chooses an article.
6. **Given** the sales screen, **When** the User opens the advanced search dialog, searches and chooses an active article, **Then** it is added as in scenario 2 or 3; deactivated articles are shown in the results but cannot be chosen.
7. **Given** a line with count 1, **When** the User taps "minus" once, **Then** the count skips 0 and becomes −1 and the line is shown as a return ("Rücknahme") with a negative line total; a count of 0 is skipped.
8. **Given** a line, **When** the User removes it, **Then** it disappears from the basket and the total updates.
9. **Given** a line of 3 × 9,90 €, **When** the User gives a line discount of 2,00 €, **Then** the line shows 29,70 € crossed through, −2,00 € and 27,70 €.
10. **Given** a basket total of 47,30 €, **When** the User chooses "Bezahlen", **Then** the payment screen shows 47,30 €, the payment method "Bar" (selected, the only option), an optional field "Gegeben" and quick selects "Passend", "50 €", "100 €".
11. **Given** the payment screen for 47,30 €, **When** the User taps "50 €", **Then** "Rückgeld 2,70 €" is shown prominently; when they enter "40", a German message says the amount handed over is less than the total and finalizing is not possible until it is changed or cleared.
12. **Given** the payment screen, **When** the User chooses "Verkauf abschließen" without entering an amount handed over, **Then** the sale is finalized, a German confirmation with the sale number and total is shown, and the basket is empty.
13. **Given** a finalized sale of 2 × article A at location "Geschäft" where A had stock 1, **When** stock is viewed, **Then** A's stock at "Geschäft" is −1.
14. **Given** a basket with one sold line and one return line, **When** the total is negative, **Then** the payment screen shows "Auszahlung" with the amount to pay out instead of "Gegeben" and quick selects.

---

### User Story 2 - Close the business day (Priority: P2)

At the end of the day a User chooses "Tagesabschluss" on the register. They count the cash in the drawer and enter it either as one total or as the number of each euro note and coin, from which the total is calculated. If the counted amount equals the expected balance, they confirm and the day is closed; the register then refuses further transactions for that day. If the amounts differ, the difference is shown and the day cannot be closed; the User recounts and looks for the cause (for example a sale that was not recorded) until the count matches. A difference cannot be booked away. If the User notices a mistake after closing on the same day, they can reopen today's closing. If nobody closed a day before midnight, the register refuses every new transaction the next morning until that earlier day has been closed; the selection page shows this before the register is opened.

**Why this priority**: Day closing is how the shop proves its cash is complete and how Austrian cash-book rules (daily cash count, "Kassasturz") are met; it must exist before the register is used in production.

**Independent Test**: After two sales, open "Tagesabschluss", enter a total 0,10 € below the expected balance and check closing is refused showing −0,10 €; enter the counts per denomination that add up to the expected balance and close; try a new sale and check it is refused; set the clock past midnight with an unclosed day and check sales are refused and the selection page marks the register.

**Acceptance Scenarios**:

1. **Given** a register with an open business day and expected balance 312,40 €, **When** the User opens "Tagesabschluss", **Then** they see the day's figures (Story 3 overview) and can count either as "Gesamtbetrag" or "Nach Stückelung".
2. **Given** counting "Nach Stückelung", **When** the User enters counts for 500, 200, 100, 50, 20, 10 and 5 € notes and 2 €, 1 €, 50, 20, 10, 5, 2 and 1 cent coins, **Then** the subtotal of each denomination and the total are shown and updated as they type.
3. **Given** the counted total equals the expected balance, **When** the User confirms "Tag abschließen", **Then** the day is closed, the closing is recorded with counted amount, expected balance, time and person, and a German confirmation is shown.
4. **Given** the counted total differs from the expected balance, **When** the User looks at the closing screen, **Then** the difference is shown with sign ("Fehlbetrag −0,10 €" or "Überschuss +0,10 €"), "Tag abschließen" is disabled, and a German hint explains that the cash must be recounted and the difference found; no action to book the difference is offered.
5. **Given** a closed day, **When** anyone tries to record a sale, deposit or withdrawal on that register for the same day, **Then** it is refused with a German message that the day is closed.
6. **Given** a register whose business day of 10 November was not closed, **When** a User opens "Kassa" on 11 November, **Then** the register's tile shows "Tagesabschluss für 10.11.2026 fehlt" as text with a warning icon, and opening it leads to that day's closing; sales, deposits and withdrawals are refused until it is closed.
7. **Given** the missing day closing of 10 November, **When** the User counts and closes it, **Then** the closing is recorded for 10 November (with the actual time of closing also recorded) and the register accepts transactions for 11 November.
8. **Given** today's business day is closed, **When** a User or Admin chooses "Tag wieder öffnen" and confirms, **Then** the closing is kept in the history marked as reopened (with time and person), transactions can be recorded again, and the day must be closed again with a new count.
9. **Given** the closing of an earlier day (for example yesterday), **When** anyone looks at it, **Then** no "Tag wieder öffnen" action is offered, and the data interface refuses a reopening with a German message that only today's closing can be reopened.

---

### User Story 3 - Register overview (Priority: P3)

> **Amended by [014-day-closing-review](../014-day-closing-review/spec.md):** the separate "Übersicht" screen is gone. Its figures, tax table and transactions are the review step of "Tagesabschluss"; the former address redirects. Day closing (Story 2) now starts with that review and counts on "Tag abschließen"; the denomination count is a dialog.

From the sales screen the User opens "Übersicht" for the register. It shows the current cash balance, the state of the business day, and the day's figures: sales count, gross turnover, returns, discounts given, turnover per tax rate (gross, net, tax), deposits and withdrawals, opening balance and current balance. Below is the list of the day's transactions, newest first; each opens its details (lines, discounts, totals per tax rate, cash given and change, time, person). A list of past day closings lets the User look at earlier days.

**Why this priority**: Gives staff and the owner insight during the day and is the basis for the closing; selling works without it.

**Independent Test**: After one sale with a 20 % and a 10 % article, one return and one withdrawal, open the overview and check every figure against hand calculation; open each transaction's details; after closing, find the day in the closings list with the same figures.

**Acceptance Scenarios**:

1. **Given** a register with transactions today, **When** the User opens "Übersicht", **Then** the current balance is shown as the most prominent figure, followed by the day's figures listed in this story.
2. **Given** a sale with a 20 % and a 10 % article, **When** its details are opened, **Then** it shows sale number, date and time, person, register, lines (article, count, unit price, line discount, line total, tax rate), transaction discount, total, totals per tax rate (gross, net, tax), cash given and change.
3. **Given** past closings exist, **When** the User opens "Tagesabschlüsse", **Then** they see one row per closed day, newest first, with date, expected balance, counted amount, turnover and who closed it, and can open each day's figures and transactions.

---

### User Story 4 - Set up registers and cash accounts (Priority: P4)

An Admin opens "Admin", chooses "Konten" (formerly "Erlöskonten") and adds account 2700 "Kassa" — numbers from 2000 to 2999 are asset accounts ("Aktivkonto") and need no tax rate, numbers from 4000 to 4999 remain proceeds accounts ("Erlöskonto"). Then they choose "Kassen" and add a register with name "Kassa 1", location "Geschäft" and account 2700. A second register "Kassa 2" may use the same location and account. A new register starts with a cash balance of 0,00 €.

**Why this priority**: Required before Story 1 can be used, but a one-time setup task with little interaction, following existing master-data patterns.

**Independent Test**: Add account 2700 without tax rate, check that 2700 is not offered for categories and 4020 not for registers; add two registers on the same location and account; check both start at 0,00 €; deactivate one and check it disappears from the selection page.

**Acceptance Scenarios**:

1. **Given** the Admin adds an account, **When** they enter a number from 2000 to 2999, **Then** the type "Aktivkonto" is shown, no tax rate is asked for, and the account is saved; a number from 4000 to 4999 shows "Erlöskonto" and requires a tax rate as before; any other number is refused with a German message naming both ranges.
2. **Given** accounts of both types, **When** the Admin views "Konten", **Then** the list shows a column "Typ" and can be filtered by type; categories offer only active proceeds accounts, registers only active asset accounts.
3. **Given** an active location and an active asset account, **When** the Admin adds a register "Kassa 1", **Then** it is listed active with balance 0,00 € and a German confirmation is shown.
4. **Given** "Kassa 1" exists, **When** the Admin adds "kassa 1 ", **Then** it is refused with a German message that the name already exists.
5. **Given** a register with an open (unclosed) business day, **When** the Admin tries to deactivate it, **Then** it is refused with a German message that the day must be closed first.
6. **Given** a register with at least one transaction, **When** the Admin tries to delete it, **Then** it is refused with a German message pointing to deactivation; a register without transactions can be deleted after confirmation.
7. **Given** an asset account used by a register, **When** the Admin tries to delete it, **Then** it is refused with a German message stating how many registers use it.

---

### User Story 5 - Deposits and withdrawals (Priority: P5)

A User puts change money into the register in the morning ("Einlage") or takes cash to the bank ("Entnahme"). They choose the action on the sales screen, enter the amount and a reason, and confirm. The cash balance changes accordingly, and the transaction appears in the overview.

**Why this priority**: Needed to start with change money (a new register has 0,00 €) and to empty the drawer, but simple and independent of selling.

**Independent Test**: On a register with 0,00 €, record an "Einlage" of 100,00 € with reason "Wechselgeld", check balance 100,00 €; record an "Entnahme" of 150,00 € and check it is refused; record 60,00 € and check balance 40,00 €.

**Acceptance Scenarios**:

1. **Given** an open register, **When** the User records an "Einlage" of 100,00 € with reason "Wechselgeld", **Then** the balance rises by 100,00 € and the transaction is listed with its number, type, amount, reason, time and person.
2. **Given** a balance of 100,00 €, **When** the User records an "Entnahme" of 150,00 €, **Then** it is refused with a German message that the register holds only 100,00 €.
3. **Given** the deposit or withdrawal dialog, **When** the User leaves the reason empty or enters an amount of 0, a negative amount or more than two decimal places, **Then** nothing is recorded and a German message explains the problem.

---

### User Story 6 - Discount the whole sale (Priority: P6)

Before paying, the User gives a discount on the whole basket, either as an amount ("5,00 €") or as a percentage ("10 %"). The basket shows subtotal, the discount and the new total.

**Why this priority**: Common in a small shop, but sales work without it and line discounts cover single cases.

**Independent Test**: Basket of 20,00 € (20 % article) and 10,00 € (10 % article); give 10 % discount; check total 27,00 € and that the details split the discount 2,00 € / 1,00 € across the tax rates.

**Acceptance Scenarios**:

1. **Given** a basket with subtotal 30,00 €, **When** the User gives a transaction discount of 10 %, **Then** the basket shows "Rabatt 10 % −3,00 €" and total 27,00 €.
2. **Given** a basket with subtotal 30,00 €, **When** the User gives 5,00 €, **Then** the total is 25,00 €; an amount above 30,00 € or a percentage above 100 is refused with a German message.
3. **Given** a basket with a return line, **When** the User tries to give a transaction discount, **Then** it is refused with a German message that a transaction discount is not possible when the sale contains returns.
4. **Given** a transaction discount was given, **When** a line is added, changed or removed, **Then** a percentage discount is recalculated; an amount discount is kept, or removed with a German message if it now exceeds the subtotal.

---

### User Story 7 - Cancel a finalized sale (Priority: P7)

A sale was finalized by mistake (wrong articles, customer changed their mind at the counter). The User opens the sale in the register overview and chooses "Stornieren". A confirmation shows the amount to pay back. After confirming, a cancellation ("Storno") is recorded as a new transaction on today's business day: every line of the original sale with the opposite count, at the original prices, discounts and tax rates. Cash and stock return to where they were before the sale. Both transactions link to each other, and the original is marked "Storniert".

**Why this priority**: Corrects mistakes faster and with a clearer audit trail than a manual return sale; return lines (Story 1) already cover the need in a slower way.

**Independent Test**: Finalize a sale of 2 × A (20 %) and 1 × B (10 %) with a line and a transaction discount; cancel it; check the cancellation has the next number, negated lines and totals per tax rate, the balance and the stock of A and B are back to their values before the sale, and that "Stornieren" is no longer offered on either transaction.

**Acceptance Scenarios**:

1. **Given** a finalized, not cancelled sale of 47,30 €, **When** the User chooses "Stornieren", **Then** a confirmation names the sale number and says that 47,30 € will be paid out; cancelling the confirmation changes nothing.
2. **Given** the confirmation, **When** the User confirms, **Then** a cancellation with the next number is recorded on today's business day with every line negated (count, distributed transaction discount, line total; the line discount stays positive and follows the negated count; same unit price, tax rate and proceeds account as the original), the balance falls by 47,30 €, and the stock at the original sale's location rises by the sold counts.
3. **Given** a cancelled sale, **When** its details are opened, **Then** it shows "Storniert" with a link to the cancellation, and the cancellation shows "Storno zu Verkauf {Nummer}" with a link back; neither offers "Stornieren".
4. **Given** a sale from a day that is already closed, **When** the User cancels it, **Then** the cancellation is recorded on today's business day; the closed day is not changed.
5. **Given** the balance is lower than the amount to pay back, **When** the User confirms, **Then** the cancellation is refused with a German message stating the available cash.

---

### Edge Cases

- The same article is scanned at two registers at the same time: both sales are finalized; stock may become negative.
- Two devices use the same register at the same time: both may sell; every sale gets its own number and the balance stays correct; a closing started on one device is refused if a transaction was recorded on the other after the closing screen was opened (the expected balance changed), and the closing screen shows the new figures.
- A sale is finalized at 23:59:58 and the server records it at 00:00:01: the sale belongs to the day on which it was recorded by the system; if that day's predecessor is not closed, it is refused.
- The connection drops while finalizing: the basket stays on the screen; retrying must not record the sale twice.
- An article bought at 9,90 € now costs 10,90 € and is returned: the return line shows −10,90 €; the User gives a line discount of 1,00 € so that 9,90 € is refunded (FR-019).
- A count of 0,25 is entered: it is refused with a German message that at most one decimal place is allowed.
- A count of 1,5 at 3,33 € gives 4,995 €: the line amount is 5,00 € (FR-017a).
- A reconciliation never matches because cash is really missing: the day stays open and the register blocked until the count matches (there is no difference booking); this is a deliberate control.
- The article's price or category changes while it is in a basket: the line keeps the price shown when it was added until the basket is finalized; tax rate and proceeds account are taken at finalizing and stored with the sale.
- An article is deactivated while it is in a basket: finalizing is refused naming the article; the User removes the line.
- A basket total of 0,00 € (exact exchange): the sale can be finalized; the payment screen shows 0,00 € without "Gegeben".
- A sale with a negative total would bring the cash balance below 0: finalizing is refused with a German message stating the available cash.
- The browser is reloaded with items in the basket: the browser's own leave warning appears; after reloading, the basket is empty.
- A register has no transaction on a day: no business day exists for that date, and nothing has to be closed.
- A register is deactivated while it is open on another device: the next transaction there is refused with a German message.
- The asset account of a register is deactivated: the register keeps working; a deactivated account cannot be chosen for new or changed registers.
- An Admin deactivates a location that an active register uses: refused (FR-009a).
- A sale is cancelled after its register moved to another location and the old location was deactivated: the cancellation is refused with a German message naming the deactivated location.
- An article has no EAN: it can only be added through the advanced search.
- Barcode scanners send Enter after the code: the scan is processed immediately; the scan field keeps focus after every action so that the next scan works without tapping.

## Requirements *(mandatory)*

### Functional Requirements

**Accounts (extends feature 003)**

- **FR-001** *(amended by 017: numbers 3000 to 3999 are Verrechnungskonten, FR-037 of 017)*: The account master data of feature 003 MUST accept account numbers from 2000 to 2999 (asset accounts, "Aktivkonto") in addition to 4000 to 4999 (proceeds accounts, "Erlöskonto"). The type MUST follow from the number range alone and is not stored or chosen separately; all other numbers are refused with a German message naming both ranges.
- **FR-002** *(amended by 017: a Verrechnungskonto has no tax rate either, FR-038 of 017)*: An asset account MUST have a number and a name, and MUST NOT have a tax rate; a proceeds account keeps every rule of feature 003. Uniqueness of number and name applies across both types.
- **FR-003** *(amended by 017: the type filter and the "Typ" column include "Verrechnungskonto", FR-037 of 017)*: The sidebar entry, list and details page "Erlöskonten" MUST become "Konten", with a "Typ" column and a type filter. Categories MUST offer and accept only proceeds accounts; registers MUST offer and accept only asset accounts.
- **FR-004**: An asset account MUST be deletable only while no register refers to it; deactivating it MUST leave registers using it unchanged and prevent choosing it for new or changed registers.

**Registers (Admin)**

- **FR-005**: Admins MUST be able to create, edit, deactivate, reactivate and delete registers in the "Admin" section under "Kassen", following the master-data list pattern of the design guidelines (list, search, "Deaktivierte anzeigen", details page with history).
- **FR-006**: A register MUST have a name (1 to 100 characters after trimming, unique ignoring capitalisation), one stock location (feature 005), one asset account, a status, and a system-assigned register identifier that never changes and is never reused. Several registers MAY share the same location and account.
- **FR-007**: A new register MUST start with a cash balance of 0,00 € and no business day.
- **FR-008**: Name and location MUST be editable; a changed location applies to sales finalized afterwards. The asset account MUST be editable only while the register has no transactions.
- **FR-009**: A register MUST be deactivatable only while it has no open business day; it MUST be deletable only while it has no transactions. Deactivated registers MUST NOT be offered on the selection page or accept transactions.
- **FR-009a**: Deactivating a location (feature 005, FR-005) MUST additionally be refused while an active register uses it, with a German message naming those registers. Only active locations MUST be offered and accepted for new or changed registers.

**Register selection**

- **FR-010**: "Kassa" MUST be available to both roles, Admin and User, as an entry of the main navigation and a tile on the start page.
- **FR-011**: The selection page MUST list all active registers as large tiles showing name, location, current balance and day status: "Bereit", "Tag offen seit {Zeit}", "Tag abgeschlossen", or "Tagesabschluss für {Datum} fehlt" (warning, with text and icon, not colour alone).
- **FR-012**: The register last opened on the same device MUST be preselected; if it is no longer active, none is preselected. With exactly one active register, it MUST be preselected.

**Selling**

- **FR-013**: The sales screen MUST have a scan field that has focus when the screen opens and after every action that does not need another field. Entering a value followed by Enter MUST look it up immediately.
- **FR-014** *(amended by 017: a commission article without a stored price asks for its price first, FR-025 and FR-027 of 017)*: A scanned value (spaces and hyphens removed) MUST be matched against article EANs (feature 004, FR-015). An active article MUST be added with count 1, or its existing line raised by 1. A deactivated article MUST NOT be added and MUST produce a German error naming it. A valid EAN without matching article MUST produce a German error with the scanned value and an action to open the advanced search. Input that is not a valid EAN (after removing spaces and hyphens) MUST open the advanced search dialog with the input prefilled and searched with the dialog's existing text search; nothing is added automatically, even for a single result. Only a valid EAN is ever a direct hit.
- **FR-015** *(amended by 017: commission articles can be chosen here too, with the price dialog where needed, FR-025 and FR-027 of 017)*: The sales screen MUST open the advanced search dialog of feature 004; choosing an active article adds it as in FR-014. Deactivated articles MUST NOT be choosable.
- **FR-016**: Each line MUST show article name, unit price, count, line discount, line total and tax rate. The unit price MUST be the article's "VK brutto" at the moment the line is added; it MUST NOT be editable. *(amended by 017: a line with an entered price of a commission article can be corrected in the basket until payment starts, FR-030 of 017; a line on a Verrechnungskonto has no tax rate, FR-041 of 017)*
- **FR-017**: The count MUST be a number other than 0 with at most one decimal place, from −999,9 to 999,9 (for example 1,5 or −0,5). It MUST be changeable by direct entry (decimal comma; a decimal point is accepted too) and with plus and minus buttons that change it by 1; a result of 0 is skipped (1 − 1 becomes −1, −1 + 1 becomes 1). A negative count makes the line a return line, marked "Rücknahme" in text. Scanning an article already in the basket adds 1 to its count.
- **FR-017a**: The line amount MUST be count × unit price, rounded to whole cents (halves rounded away from zero).
- **FR-018**: A line MUST be removable with one action, without confirmation. Emptying the whole basket ("Verkauf verwerfen") MUST ask for confirmation.
- **FR-019**: A line discount MUST be an amount in euros with at most two decimal places, greater than 0 and not greater than the absolute line amount (count × unit price). It reduces the absolute value of the line total (a return line refunds less).
- **FR-020**: A transaction discount MUST be either an amount (greater than 0, at most the subtotal after line discounts) or a percentage (greater than 0 to 100, at most two decimal places). It MUST be allowed only when the basket has no return lines. A percentage discount MUST be rounded to whole cents.
- **FR-021**: For tax and turnover, the transaction discount MUST be distributed over the lines in proportion to their totals after line discounts, using the largest-remainder method: each line first gets its proportional share rounded down to the cent, then the cents still missing are given one at a time to the lines with the largest cut-off fractions (ties: first in basket order). No share is negative or more than one cent from its exact proportional value, and the distributed parts add up exactly to the discount.
- **FR-022**: The basket MUST show subtotal, line discounts total, transaction discount and total at all times. The total MUST be the sum of line totals minus the transaction discount, with no cash rounding.
- **FR-023**: A basket MUST exist only on the open sales screen and MUST NOT be stored anywhere until it is finalized. Reloading, closing or leaving the screen discards it; while it has lines, leaving the screen or switching the register MUST ask for confirmation first ("Der Verkauf wird verworfen").

**Payment and finalizing**

- **FR-024**: "Bezahlen" MUST be enabled when the basket has at least one line. The payment screen MUST show the total and the payment methods; in this version only "Bar" exists and is preselected. The method MUST be stored with each sale so that further methods can be added later.
- **FR-025**: For a total greater than 0, the payment screen MUST offer an optional field "Gegeben" and quick selects: "Passend" (exactly the total) and the next amounts of 5 €, 10 €, 20 €, 50 € and 100 € that are greater than the total, without duplicates, at most five. When "Gegeben" is set, the change ("Rückgeld" = given − total) MUST be shown prominently; a given amount below the total MUST block finalizing with a German message.
- **FR-026**: For a total below 0, the payment screen MUST show "Auszahlung {Betrag}" instead of "Gegeben" and quick selects.
- **FR-027**: "Verkauf abschließen" MUST finalize the sale in one step, all or nothing: record the sale (FR-031), change the register's cash balance by the total, and record a stock movement of type sale with the fixed reason "Verkauf" (feature 005, FR-008) at the register's location, decreasing stock for positive and increasing it for negative counts. Stock MAY become negative (this decides the open point of feature 005, FR-016).
- **FR-028**: Finalizing MUST be refused, with a German message and nothing recorded, when: the register is deactivated; the register's current business day is closed; an earlier business day of the register is not closed; an article in the basket is deactivated; the given amount is below the total; or the cash balance would fall below 0.
- **FR-029**: Repeating a finalize request (for example after a dropped connection) MUST NOT record the sale twice.
- **FR-030**: Finalized sales, cancellations, deposits and withdrawals MUST NOT be changeable or deletable, neither through the screens nor the data interface.

**Cancellation (Storno)**

- **FR-030a**: Both roles MUST be able to cancel ("Stornieren") a finalized sale of a register from its details, after a confirmation naming the sale number and the amount to pay out or take in. Only whole sales can be cancelled; partial corrections use return lines.
- **FR-030b**: A cancellation MUST be recorded as a new transaction of type cancellation on the register's current business day, with the next sequential number, linked to the original sale. Its lines MUST be the original's lines with count, distributed transaction discount and line total negated (the line discount is stored unchanged and, as for returns, applies with the sign of the count), and the same article, unit price, tax rate and proceeds account; its totals per tax rate MUST be the original's negated. No payment screen is shown; the cash balance changes by the negated total.
- **FR-030c** *(amended by 017: commission lines change no stock, FR-015 of 017)*: A cancellation MUST record a stock movement of type sale with the reason "Storno" at the original sale's location, reversing the original's stock changes.
- **FR-030f** *(amended by 017: sales of commission articles appear here too, marked as having no stock effect, FR-015 of 017)*: Every sale and every cancellation MUST appear as its own finalized movement in the "Lagerbewegungen" list (feature 005, FR-035) with the type "Verkauf", the register's location as source, the reason ("Verkauf" or "Storno") and a link to the sale or cancellation. The list MUST offer a filter by type so sales can be shown or hidden. These movements MUST NOT offer "Stornieren" in "Lagerbewegungen"; they are corrected only through the register (FR-030a).
- **FR-030d**: A sale MUST be cancellable at most once; a cancellation MUST NOT be cancellable. Cancelling MUST follow the refusals of FR-028 apart from the article checks (deactivated articles do not block a cancellation); the original's business day may be closed.
- **FR-030e**: The original MUST be shown as "Storniert" (text, not colour alone) with a link to the cancellation, and the cancellation as "Storno zu Verkauf {Nummer}" with a link back.

**Recording (Austrian requirements, prepared for later fiscalization)**

- **FR-031**: Each sale MUST record: register identifier, a sequential number per register (starting at 1, without gaps, in the order of finalizing, shared by all transaction types of the register), date and time of finalizing, the business day, the person, the lines (article, article name, EAN used if scanned, count, unit price, line discount, distributed transaction discount, line total, tax rate, proceeds account), the transaction discount (type and value), the total, totals per tax rate (gross, net, tax), payment method, amount given and change.
- **FR-032**: Net and tax per tax rate MUST be calculated from the gross total of that tax rate (tax = gross × rate ÷ (100 + rate), rounded to cents; net = gross − tax). The tax rate and proceeds account of a line MUST be those of the article's category at the moment of finalizing and MUST be stored, not looked up later.
- **FR-033** *(amended by 017: the amounts on a Verrechnungskonto stay included, FR-044 of 017)*: Each register MUST keep a running turnover total: the sum of the totals of all its sales and cancellations (negative) since creation, excluding deposits and withdrawals, stored with each sale and cancellation after it is added.
- **FR-034**: Recorded transactions and day closings MUST be kept for at least seven years and MUST NOT be removed by any function of the application. Deleting an article, account, tax rate, location or register that a recorded transaction refers to MUST be refused with a German message pointing to deactivation (for articles this already follows from feature 005, FR-034).

**Deposits and withdrawals**

- **FR-035**: Users and Admins MUST be able to record a deposit ("Einlage") or withdrawal ("Entnahme") on an open register with an amount (greater than 0, at most 99.999,99, two decimals) and a reason (1 to 200 characters). They MUST follow the same refusals as sales (FR-028, apart from article checks) and a withdrawal MUST NOT exceed the cash balance.

**Overview**

- **FR-036** *(amended by 014: shown on the review step of "Tagesabschluss", not on a separate screen; amended by 017: a separate figure "Verrechnung (ohne USt)" on days with such lines, not turnover, FR-042 of 017)*: Each register MUST offer "Übersicht" with the current cash balance and, for the current business day (or the selected closed day): opening balance, number of sales, gross turnover (sales minus cancellations), returns total, cancellations (count and total), discounts total, turnover per tax rate (gross, net, tax), deposits, withdrawals, expected balance, and the list of transactions, newest first, each opening its details.
- **FR-037**: Each register MUST offer "Tagesabschlüsse", a list of its closed days, newest first, with date, expected balance, counted amount, turnover and who closed it, each opening the day's overview.

**Business day and day closing**

- **FR-038**: A business day of a register MUST begin with its first transaction on a calendar day (Europe/Vienna) and stay open until it is closed. A day without transactions needs no closing.
- **FR-039**: "Tagesabschluss" MUST let the person enter the counted cash either as one total or as counts for each euro denomination (500, 200, 100, 50, 20, 10, 5 € notes; 2, 1 € and 50, 20, 10, 5, 2, 1 cent coins), whole numbers from 0, showing subtotals and the total as they type. Switching between the two modes MUST keep the calculated total. The denomination counts are an input aid only and are not stored; only the counted total is recorded.
- **FR-040**: Closing MUST be possible only when the counted total equals the expected balance to the cent; otherwise the difference MUST be shown as "Fehlbetrag" or "Überschuss" with sign and the action MUST be disabled. The data interface MUST refuse a closing whose counted total differs, or that is based on an outdated expected balance.
- **FR-041**: There MUST be no way to book a cash difference: no difference transaction, no closing with a difference, and no closing that records an adjusted expected balance.
- **FR-042**: A closing MUST record business day, counted total, expected balance, the day's figures (FR-036), time of closing and person. Both roles MUST be able to close a day.
- **FR-043**: After closing, the register MUST refuse every transaction for that business day. After midnight following an unclosed business day, it MUST refuse every transaction until that day is closed; the closing is recorded for the earlier day with the actual time of closing.
- **FR-044**: Both roles MUST be able to reopen ("Tag wieder öffnen") the register's closing of the current calendar day, after a German confirmation. Closings of earlier days MUST NOT be reopenable, neither through the screens nor the data interface. The previous closing MUST be kept and marked as reopened (time and person); transactions recorded afterwards belong to the same business day, which must be closed again with a new count.

**Screens, touch use and rules**

- **FR-045**: All "Kassa" screens (selection, sales, payment, deposit/withdrawal, closing) MUST be usable with touch only: primary actions ("Bezahlen", "Verkauf abschließen", quick selects, plus/minus, denomination fields) at least 56 × 56 px, every other control at least 44 × 44 px, with at least 8 px between neighbouring targets; amounts the customer must see (total, change) in large type. Entering numbers MUST work with an on-screen number pad as well as a keyboard.
- **FR-046**: All screens MUST follow `.specify/memory/design-guidelines.md` (colours, status bar, dialogs, German texts, accessibility, keyboard-only use, layout from 360 px without horizontal scrolling); a deviation needed for the touch layout MUST be added to the guidelines.
- **FR-047**: Every register change MUST be recorded in the register's history (when, by whom, old and new values) and use the constitution's optimistic concurrency rule.
- **FR-048**: Every rule above MUST be enforced by the data interface as well, including at simultaneous requests: numbering stays gap-free, the balance never falls below 0, and no transaction is accepted on a closed day.
- **FR-049**: The start page MUST show the "Kassa" tile for both roles; the admin index MUST show a "Kassen" tile with "{n} aktiv".

### Key Entities

- **Account (Konto)**: Extends the proceeds account of feature 003. Number (2000–2999 asset, 4000–4999 proceeds; type derived from the range), name, tax rate (proceeds only), status.
- **Register (Kassa)**: Name, fixed identifier, stock location, asset account, status, current cash balance, running turnover total, history.
- **Business day (Kassentag)**: Register and calendar date; open or closed; opening balance; its transactions and closings.
- **Transaction (Buchung)**: Register, sequential number, type (sale, cancellation, deposit, withdrawal), business day, time, person, amount (signed effect on the balance). Immutable.
- **Sale (Verkauf)**: A transaction with lines, transaction discount, total, totals per tax rate, payment method, amount given, change, running turnover total, and the linked stock movement.
- **Sale line (Verkaufsposition)**: Article (with copied name), count (± number with at most one decimal place), unit price, line discount, distributed transaction discount, line total, tax rate, proceeds account, scanned EAN.
- **Cancellation (Storno)**: A transaction linked to exactly one sale, with that sale's lines and totals negated and its own stock movement.
- **Deposit / withdrawal (Einlage / Entnahme)**: A transaction with amount and reason.
- **Day closing (Tagesabschluss)**: Business day, counted total, expected balance, day figures, time, person, reopened flag (with time and person of reopening).

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A scanned article appears in the basket within 1 second in 95 % of scans.
- **SC-002**: A trained User completes a cash sale of three scanned articles, including entering the amount given, in under 30 seconds.
- **SC-003**: Every action of a sale, from selecting the register to finalizing, can be done by touch alone, with no target smaller than the sizes in FR-045.
- **SC-004**: After any sequence of sales, returns, deposits and withdrawals, the register's balance equals the sum of its transactions in 100 % of cases, including simultaneous use from two devices.
- **SC-005**: Sale numbers per register have no gaps and no duplicates in 100 % of cases, also after dropped connections and repeated requests.
- **SC-006**: A User counts and closes a day by denomination in under 3 minutes.
- **SC-007**: Stock at the register's location after a day of sales equals the stock before minus sold plus returned and cancelled counts for every article, in 100 % of cases.
- **SC-008**: A register with a missing day closing is recognisable on the selection page without opening it, in 100 % of cases.

## Assumptions

- **Receipts and fiscalization out of scope**: No receipt is printed or shown, no RKSV signature, security device, start/month/year/closing receipts, DEP export or FinanzOnline registration exist in this version. The recorded data (FR-031–FR-034) is designed so these can be added (checked against the fiskaltrust.Middleware for Austria, research R15). The RKSV receipt number and turnover counter will then be kept by the security mechanism; the per-register number and turnover total of this version stay internal. This version must not be used as the only register in a business subject to the Registrierkassenpflicht until they exist.
- **Payment**: Cash only; no card, voucher or split payment. No cash rounding (Austria has none).
- **Prices**: Article selling prices ("VK brutto") are gross prices including the tax rate of the article's category's proceeds account (feature 003); a sale may link an optional customer (feature 015: card scan or "Kunde suchen"); without one, no customer data is recorded.
- **Counts**: Fractional counts with one decimal place are allowed for every article (no per-article unit setting); unlike feature 005, no extra confirmation is asked for decimals.
- **Returns**: Returns are lines with negative counts in a sale, priced at the current selling price unless discounted; no link to the original sale is required.
- **Roles**: Both roles sell, cancel sales, record deposits and withdrawals, view overviews, close days and reopen today's closing. Only Admins manage registers and accounts.
- **Business day**: A calendar day in Europe/Vienna, as in feature 007; the system's time is decisive, not the device's.
- **Remembered register**: The last opened register is stored per device (browser), not per person and not on the server. Baskets are never stored.
- **Cancellation**: Only the original's register can cancel it; there is no time limit, since the cancellation is recorded on the current day.
- **Stock movement**: Each sale and each cancellation creates one finalized stock movement (FR-030f).
- **Accounting export**: Bookings to the accounts (cash vs. proceeds per tax rate) are recorded implicitly by the stored data; no export to bookkeeping software is part of this version.
- **Dependencies**: Features 003 (accounts, tax rates), 004 (articles, EANs, advanced search dialog), 005 (locations, stock movements, reason "Verkauf") and the design guidelines.
