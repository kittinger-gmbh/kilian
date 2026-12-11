# Feature Specification: Customer management

**Feature Branch**: `015-customer-management`

**Created**: 2026-12-10

**Status**: Draft

**Input**: User description: "Customer management. It adds a new top level section. The customers are managed similar to articles in a list view. A customer has: first name, last name, address, plz, city, email, phone. Look into the possibility of using an address database for data quality. Customers can also be assigned a discount level (available levels are maintained in the admin section, a discount level has a name and a discount between 0 and 100%. One of them can be set as default for new customers). Every customer also gets a barcode from a private Ean number range. The barcode can be optionally supplied during creation (pre-printed loyalty card) or is generated when saving. During checkout, if the customer card is scanned, the transaction is linked with the customer and the discount is applied in addition to any discounts in the checkout. There is also a customer search button that enables search by any attribute. The customer details page shows all sales that the customer is linked with and also a total revenue."

## Overview

Adds the top-level section **Kunden** (customers), the admin page **Rabattstufen** (discount levels) and the link between a sale and a customer at the till.

Builds on [004-article-management](../004-article-management/spec.md) (list, search and detail page patterns; internal EAN rules), [010-pos-checkout](../010-pos-checkout/spec.md) (scanning, discounts, sale records, cancellations) and [014-day-closing-review](../014-day-closing-review/spec.md) (day figures). It amends 010 in two points: 010 states that "the customer is not identified (no customer data is recorded)"; after this feature, a sale MAY be linked to one customer. And 010 FR-019 allows line discounts in euros only; after this feature, a line discount is either an amount in euros or a percentage (FR-027b). It also amends 004 (FR-016: article EANs refuse the customer prefix) and 003 (FR-027a: category setting "kein Kundenrabatt").

### Decisions taken with the maintainer (2026-12-10)

- **Barcode range**: customer cards use their own range: a fixed 7-digit prefix starting with `21`, different from the article prefix `2100000` and not mostly zeros (confirmed 2026-12-11: `2147391`), then 5 digits, then the GS1 check digit. The 5 digits come from a counter that goes through a fixed scramble, so consecutive cards do not look consecutive; numbers are never repeated or reused.
- **Discount stacking**: the customer percentage is the **default line discount** of every eligible line. A line discount entered by the cashier **replaces** that default (it is not added). The manual whole-sale discount (€ or %) then applies to the line totals as in 010. Line discounts can be entered in € or %. (Revised in the clarification session; it replaces the first decision "percentages added".)
- **Address data** (2026-12-11; replaces the earlier BEV and RTR decisions): no address lookup or validation for now. PLZ, Ort, street and house number are plain text fields with format checks only (PLZ: four digits, not starting with 0 (1000–9999)). Address lookup may follow in a later feature.
- **Deactivate vs delete**: a customer with sales can only be deactivated. An Admin can **anonymise** a customer after confirmation: all personal data is wiped, including from the change history; the record stays, deactivated, so its sales remain linked together. A customer without sales can be deleted outright by any User.
- **Pre-printed cards** must carry a number from the customer range.
- **List filtering**: the customer list has column filters in the table header (filter row as on the article list) and no global search box. The checkout's "Kunde suchen" keeps one search field over all attributes.
- **Duplicates**: saving warns (without blocking) about a customer with the same name and place and about a customer with the same address.
- **Card printing** reuses the label printing of [006-label-printing](../006-label-printing/spec.md).

## Clarifications

### Session 2026-12-10

- Q: Should the customer discount apply to every article, or can some be excluded? → A: A category can exclude its articles ("kein Kundenrabatt"); the setting also covers its subcategories.
- Q: Given per-category exclusion, how is the customer discount applied? → A: On line level, as each eligible line's default line discount. Editing the line discount replaces the default instead of adding to it. The whole-sale discount (€ or %) follows sequentially as in 010. Line discounts can be entered in € or %.
- Q: Should KILIAN batch-print labels with unassigned card numbers to stock blank cards? → A: No; labels are printed per existing customer only.
- Q: How are the customer numbers shared between generated and externally pre-printed cards? → A: One shared range, no split; a pre-printed card whose number was already issued is refused and the customer gets a new number.
- Q: How long may customer personal data be kept? → A: A customer (active or deactivated) without a sale for 3 years — counted from the last linked sale, or from creation if there is none — is anonymised automatically, or deleted if it has no sales; Admins see the upcoming candidates.
- Q: Can customers have addresses outside Austria? → A: No, Austria only; a foreign customer is entered without an address.

### Session 2026-12-11

- Q: Which address data source is used? → A: Only the RTR postcode table for PLZ and Ort dropdowns; street and house number free text; BEV address register dropped (unavailable), full validation may follow later. (superseded by the next answer)
- Q: Should addresses be checked against any directory for now? → A: No; address validation is dropped entirely; all address fields are plain text with format checks only.
- Q: How are free-text addresses compared for the duplicate warning? → A: Ignoring case and spaces, with ß read as ss and "str."/"strasse" read as "straße"; house numbers compared as typed (case and spaces ignored).
- Q: Does the server check the customer snapshot and discount sources sent by the till? → A: No; cashiers are trusted, the server recomputes euro amounts only (FR-028).
- Q: How long does removing a line's discount last? → A: For the rest of that sale, also if the customer is replaced or linked again (FR-027).
- Q: Where are the customer list filters kept? → A: In memory only, never in the address (FR-003).
- Q: How are GDPR access requests handled? → A: Manually by an Admin; no export function.
- Q: Is there a time limit for entering a customer? → A: No (SC-003 removed). PLZ never starts with 0.

- Q: Can a deactivated customer be edited or get a replacement card? → A: No; a deactivated customer cannot be edited at all (no data change, no card replacement); reactivate first. Card prefix 2147391 confirmed.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Maintain customers in a list (Priority: P1)

A User opens **Kunden** from the main navigation. A list shows the customers with name, PLZ and Ort, email, phone, discount level and card number. The User filters and pages through it like the article list, opens a customer, creates a new one or edits an existing one. A new customer gets the default discount level pre-selected. If the User leaves the card number empty, a number is generated on saving; if the customer brought a pre-printed loyalty card, the User scans or types its number.

**Why this priority**: Without customers there is nothing to link at the till; this is the base of every other story.

**Independent Test**: Create a customer without a card number, one with a pre-printed card number and one with an invalid number; check the list and its column filters, the generated number, the refused number and the default discount level.

**Acceptance Scenarios**:

1. **Given** the section Kunden, **When** the User opens it, **Then** a list shows active customers sorted by last name then first name, 50 per page, with the count ("38 von 120 Kunden"), a filter row in the table header, the switch "Deaktivierte anzeigen" and a "Neuer Kunde" action; there is no global search box.
2. **Given** the filter row, **When** the User types into the filter of a column (Name, Adresse, E-Mail, Telefon, Kartennummer) or picks a discount level, **Then** only customers matching every set filter are listed (text filters case-insensitive, substring; the Name filter matches first or last name, the Adresse filter matches street, house number, PLZ or Ort).
3. **Given** the new-customer form, **When** it opens, **Then** the discount level is pre-set to the level marked as default (none if no default exists), and the card number is empty with the hint that it is generated on saving.
4. **Given** a valid new customer without card number, **When** the User saves, **Then** a card number from the customer range is assigned, shown on the detail page, and it differs from every number issued before.
5. **Given** a scanned or typed card number, **When** the User saves, **Then** the number is accepted only if it is a valid EAN-13 inside the customer range and not used by another customer; otherwise a German error names the problem (wrong check digit or outside the customer range), or shows "Diese Kartennummer wurde bereits vergeben." for any number already issued (see edge cases).
6. **Given** an existing customer, **When** the User changes data and saves, **Then** the change is stored and recorded in the customer's history; if someone else changed the customer in the meantime, the User is told in German and sees the current state.
7. **Given** the first name, last name, PLZ and Ort of a customer being saved match another customer, **When** the User saves, **Then** a warning names the possible duplicate and the User can open it or save anyway.
8. **Given** the street, house number, PLZ and Ort of a customer being saved match another customer, **When** the User saves, **Then** a warning names the customer(s) at that address and the User can open them or save anyway.

---

### User Story 2 - Link a customer at the till and apply their discount (Priority: P1)

At the till, the cashier scans the customer's card at any point before payment. The sale shows the customer's name and discount level, and every eligible line gets the customer percentage as its default line discount ("10 % Kundenrabatt"). The cashier can overwrite it on a line with another discount in € or %, which replaces the default. A whole-sale discount applies on top, as before. A customer without a card is found with the **Kunde suchen** button, which searches all customer attributes. The cashier can remove or replace the customer before payment. The completed sale records the customer and the discount applied.

**Why this priority**: This is the business value of the feature: regular customers get their discount and their sales are recorded.

**Independent Test**: Put articles worth € 100.00 in the basket, scan a card of a customer with 10 %, overwrite one line's discount, add a 5 % whole-sale discount, and check the total, the recorded sale and the customer's sales list.

**Acceptance Scenarios**:

1. **Given** an open sale, **When** the cashier scans a valid card number from the customer range, **Then** the sale is linked to that customer, the customer's name and discount level are shown in the sale, and no article is added.
2. **Given** a sale with a linked customer, **When** another customer card is scanned, **Then** the cashier is asked whether to replace the linked customer; only one customer is linked at a time.
3. **Given** a scanned number from the customer range that belongs to no customer, or to a deactivated or anonymised customer, **When** it is scanned, **Then** a German error says so and the sale is unchanged.
4. **Given** the button "Kunde suchen", **When** the cashier types a term, **Then** active customers whose first name, last name, street, house number, PLZ, Ort, email, phone or card number contain the term are listed (case-insensitive; with several words every word must match some attribute) with name, PLZ, Ort and card number, and picking one links them to the sale.
5. **Given** a basket with one line of € 100.00 and a customer with 10 %, **When** the customer is linked, **Then** the line shows the line discount "10 % Kundenrabatt" (€ 10.00) and the line total € 90.00; lines added later get the same default.
6. **Given** that line, **When** the cashier changes its line discount to 15 %, or to € 12.00, **Then** the new discount replaces the customer default (line total € 85.00, or € 88.00) and the line no longer shows "Kundenrabatt"; setting it to 0 removes the discount from that line, and the line stays without discount for the rest of this sale (also if the customer is replaced or linked again).
7. **Given** the line with the customer default (line total € 90.00) and a whole-sale discount of 5 %, **When** the total is computed, **Then** the 5 % applies to € 90.00: total € 85.50; with a whole-sale discount of € 5.00 instead: total € 85.00.
8. **Given** a linked customer, **When** the cashier removes the customer before payment, **Then** the customer defaults are removed from all lines, line discounts the cashier entered stay, and the total is recomputed; replacing the customer replaces the defaults with the new customer's percentage.
9. **Given** a completed sale with a linked customer, **When** it is stored, **Then** the sale records the customer, the discount level's name and percentage at that moment, and the customer discount amount; later changes to the level or the customer do not change the stored sale.
10. **Given** a basket with a € 50.00 line in a category marked "kein Kundenrabatt" and a € 50.00 line in another category, a customer with 10 % and a whole-sale discount of 5 %, **When** the total is computed, **Then** the excluded line has no default line discount (€ 50.00), the other has "10 % Kundenrabatt" (€ 45.00), and the 5 % applies to € 95.00: total € 90.25. The cashier may still give the excluded line a manual line discount.
11. **Given** a linked customer's sale is cancelled (Storno), **When** the cancellation is recorded, **Then** it is linked to the same customer.
12. **Given** a day with sales that carry customer default discounts, **When** the day closing is shown, **Then** the figure "Rabatte" includes those customer default discounts of the day's sales (FR-032).

---

### User Story 3 - Maintain discount levels in Admin (Priority: P1)

An Admin opens **Admin › Rabattstufen**, creates levels with a name and a percentage, edits them, marks one as the default for new customers and deletes levels that are not in use.

**Why this priority**: Customers and checkout depend on levels; the page is small but required before Story 2 shows its value.

**Independent Test**: Create "Stammkunde 5 %", "Mitarbeiter 20 %", mark one as default, try invalid percentages, try to delete a level in use.

**Acceptance Scenarios**:

1. **Given** the page Rabattstufen, **When** the Admin creates a level, **Then** a name (unique, case-insensitive) and a percentage from 0 to 100 with up to two decimals are required.
2. **Given** several levels, **When** the Admin marks one as default, **Then** it becomes the only default; the default can also be cleared so that new customers get no level.
3. **Given** a level used by customers, **When** the Admin tries to delete it, **Then** deletion is refused with the number of customers using it; a level used only by past sales can be deleted because the sales keep their own copy.
4. **Given** a level's percentage is changed, **When** customers of that level are linked to later sales, **Then** the new percentage applies; completed sales keep the old one.
5. **Given** a User without the Admin role, **When** they look for the page, **Then** it is not offered, and any attempt to change levels is refused.
6. **Given** the category dialog, **When** an Admin marks a category "kein Kundenrabatt", **Then** its articles and those of its subcategories get no customer default when they are added to a basket; a User cannot change this setting (FR-027a, FR-049).

---

### User Story 4 - See a customer's sales and revenue (Priority: P2)

On a customer's detail page, the User sees the customer data and a section **Verkäufe** listing every sale and cancellation linked to the customer, newest first, with the total revenue.

**Why this priority**: Valuable for service and for judging discount levels, but checkout works without it.

**Independent Test**: Link three sales and one cancellation to a customer; check the list, the links and the total.

**Acceptance Scenarios**:

1. **Given** a customer with linked sales, **When** the User opens the detail page, **Then** the section Verkäufe lists each sale and cancellation with date and time, register, number, kind, total and customer discount, newest first, 50 per page, each opening the sale's details.
2. **Given** the same page, **When** it is shown, **Then** "Gesamtumsatz" states the sum of the totals (gross, including tax) of all linked sales minus their cancellations, together with the number of sales that were not cancelled.
3. **Given** a customer without sales, **When** the page is shown, **Then** the section says that no sales are linked and the revenue is € 0.00.

---

### User Story 5 - Deactivate, anonymise or delete a customer (Priority: P2)

A customer who no longer comes is deactivated: they disappear from the list and from checkout search, and their card is refused at the till. When a customer asks for erasure, an Admin anonymises them: after a confirmation, all personal data and their history entries are wiped; the record remains, deactivated, so the linked sales still belong together. A customer without any sales can be deleted outright by any User.

**Why this priority**: Needed for GDPR compliance and housekeeping; not needed on the first day of use.

**Independent Test**: Deactivate and reactivate a customer; anonymise a customer with sales and check list, history, sales and card; delete a customer without sales; try to delete one with sales.

**Acceptance Scenarios**:

1. **Given** an active customer, **When** a User deactivates them, **Then** they are hidden from the list unless "Deaktivierte anzeigen" is on, shown with the badge "Deaktiviert", not offered in checkout search, and their card is refused at the till; reactivating reverses this. A deactivated customer cannot be edited and its card cannot be replaced until it is reactivated.
2. **Given** a customer with linked sales, **When** an Admin chooses "Löschen", **Then** the action offered is "Anonymisieren" with a confirmation that states what is wiped and that it cannot be undone.
3. **Given** the Admin confirms anonymisation, **When** it is done, **Then** first name, last name, address, PLZ, Ort, email and phone are wiped from the customer and from every history entry; the record is shown as "Anonymisierter Kunde" with an internal number, is deactivated, cannot be reactivated or edited, its card number stays blocked for ever, and its linked sales and revenue remain visible on its detail page.
4. **Given** a customer without linked sales, **When** a User or Admin deletes them after confirmation, **Then** the customer and their history are removed; the card number is never issued again.
5. **Given** a User without the Admin role, **When** they view a customer with linked sales, **Then** anonymise is not offered, and any attempt is refused.
6. **Given** a deactivated customer whose last linked sale is 3 years old, and another customer without sales created 3 years ago, **When** the daily scheduled job runs on their Aufbewahrungsfrist dates, **Then** the first is anonymised and the second is deleted, each recorded with the person "automatisch" and no personal data (FR-046a).
7. **Given** customers whose Aufbewahrungsfrist ends within the next 30 days, **When** an Admin views them, **Then** each is shown with its due date and the action due (anonymise or delete) (FR-046b).
8. **Given** an Admin replacing a lost card, **When** the new number is saved (supplied or generated), **Then** the new number is shown on the detail page, the old number is refused at the till, and it is never issued again (FR-015).

---

### User Story 6 - Print a customer card label (Priority: P3)

From a customer's detail page, the User prints the card number as a label on the shop's label printer, using the label printing of feature 006, to stick on a blank loyalty card.

**Why this priority**: Convenient for issuing cards without pre-printed stock; customers can be linked by search without a card.

**Independent Test**: Print one label for a customer and scan it at the till: the customer is linked.

**Acceptance Scenarios**:

1. **Given** an active customer, **When** the User chooses "Kundenkarte drucken" on the detail page, **Then** the quantity dialog of 006 opens (default 1, at most 50) and the labels are printed on the label printer with the feedback of 006.
2. **Given** a printed label, **When** it is scanned at the till, **Then** it decodes to the customer's card number and links the customer on the first scan.
3. **Given** a deactivated or anonymised customer, **When** the detail page is shown, **Then** "Kundenkarte drucken" is not offered.

### Edge Cases

- A scanned value that is a valid EAN in the customer range is always treated as a customer card, never as an article; article EANs in the customer range are refused when articles are created or edited (existing article EANs are checked once when the feature is introduced, and any conflict is reported before the range is used).
- A scanned value with the customer prefix but an invalid check digit is not a valid EAN; it is handled like any invalid scan in 010 (FR-014/FR-015 of 010: it opens the advanced search prefilled; nothing is linked or added).
- An article's category is marked "kein Kundenrabatt" while it is in an open basket: the line keeps the eligibility it had when added.
- A line that already has a cashier-entered line discount when the customer is linked keeps it; the customer default is applied only to lines without a line discount.
- A line whose discount the cashier removed (set to 0) keeps no discount for the rest of the sale: no customer default is applied to it again on count changes, on recomputation, or when the customer is replaced or linked again.
- A line with the customer default whose count changes keeps the percentage, so its discount amount follows the new line amount; a line discount in euros stays the entered amount and is refused if it would exceed the line amount (as in 010).
- A discount level of 0 % still links the customer; no discount line is shown.
- A sale with return lines and a linked customer: eligible return lines get the customer default too, so a return is refunded at the customer's discounted price (the whole-sale discount stays refused with return lines, as in 010).
- Rounding: a percentage line discount (customer default or entered) is computed from the line amount and rounded to whole cents half away from zero, sign-aware for return lines. A percentage line discount that rounds to € 0.00 (e.g. 1 % of € 0.10) is kept as a discount of € 0.00 with its percentage and source; it is valid and shown as such.
- The customer's discount level is changed or the customer is deactivated while a sale with them is open: the sale keeps the state from when the customer was linked; at payment, a deactivated customer is refused with a German message and the cashier can remove them.
- Once a card payment has started (feature 013), the linked customer cannot be changed or removed until the payment is finished or aborted.
- The customer counter range (100,000 numbers) is exhausted: generating a number fails with a German error; pre-printed card numbers in the range can still be entered if free.
- Two people save new customers at the same time: each gets a different card number.
- A pre-printed card number that was already issued (to any customer, including deleted or anonymised ones, or generated for someone else) is refused with the German message "Diese Kartennummer wurde bereits vergeben." for every such case; the User can save without a number to have one generated and hand out a printed label instead (Story 6).
- Email given in an invalid format is refused; phone accepts digits, spaces, "+", "/", "-" and "()" only.
- A customer is anonymised while one of their sales is shown on another screen: the sale stays linked; only the name now reads "Anonymisierter Kunde".

## Requirements *(mandatory)*

### Functional Requirements

**Section and list**

- **FR-001**: The system MUST offer a top-level section "Kunden" in the main navigation, after "Artikel".
- **FR-002**: The customer list MUST follow the article list pattern: table with the columns Name (last and first name, link to the details, "Deaktiviert" or "Anonymisiert" badge), Adresse (street and house number, PLZ and Ort), E-Mail, Telefon, Rabattstufe and Kartennummer; row actions; 50 per page with the page in the address; count "X von Y Kunden"; sortable columns as in 008; deactivated customers hidden unless "Deaktivierte anzeigen" is on.
- **FR-003**: The list MUST offer a filter in the table header for every column, and no global search box: text filters for Name (matches first or last name), Adresse (matches street, house number, PLZ or Ort), E-Mail, Telefon and Kartennummer (case-insensitive, substring; spaces ignored in the card number), and a dropdown for Rabattstufe (including "ohne Rabattstufe"). A customer is listed when it matches every set filter. Filters and sort are kept in memory only while KILIAN is open (restored when returning from a customer's details), never in the address, because they can contain personal data; only the page number is in the address.
- **FR-004**: The list MUST offer a reset of all filters; on phones the filters follow the article list's phone layout.

**Customer data**

- **FR-005**: A customer MUST have first name, last name, street, house number, PLZ, Ort, email, phone, discount level (optional), card number and status (active, deactivated, anonymised).
- **FR-006**: First name and last name MUST be required; all other personal fields MUST be optional. Text fields MUST be trimmed and limited to these lengths: names 100, street 150, house number 30, Ort 100, email 254, phone 40 characters.
- **FR-007**: Email MUST be validated for format; phone MUST contain only digits, spaces and "+ / - ( )"; PLZ MUST be four digits, not starting with 0 (1000–9999), for Austrian addresses.
- **FR-008**: On saving, the system MUST warn about possible duplicates when another customer has the same first name, last name, PLZ and Ort, or the same street, house number, PLZ and Ort (case-insensitive, ignoring spaces; in names and streets ß counts as ss, and in streets "str." and "strasse" count as "straße"), and MUST let the User open them or save anyway.
- **FR-009**: Every change to a customer MUST be recorded in a history with time, person and changed fields, viewable on the detail page.
- **FR-010**: Changes MUST be protected against concurrent edits as in the rest of the application: a stale edit is refused, and the User is told in German and shown the current state.

**Card number (barcode)**

- **FR-011**: Every customer MUST have exactly one card number: a 13-digit EAN made of a fixed 7-digit customer prefix (beginning with `21`, different from the article prefix `2100000`), a 5-digit body and the GS1 check digit.
- **FR-012**: When no card number is supplied, the system MUST generate one on saving from a counter that is never reset; the counter value MUST pass through a fixed, reversible scramble so that consecutively issued numbers do not look consecutive; no number may be issued twice.
- **FR-013**: A supplied card number (scanned or typed, e.g. from a pre-printed card) MUST be accepted only when it is a valid EAN-13 within the customer prefix and has never been assigned to another customer (including deleted and anonymised ones). Spaces and hyphens MUST be ignored.
- **FR-014**: Generated numbers MUST skip any number already taken by a supplied card.
- **FR-015**: The card number MUST NOT be changeable after saving, except by replacing a lost card with a new supplied or generated number (permissions: FR-049; active customers only); the old number then stays blocked.
- **FR-016**: Article EANs MUST NOT be accepted within the customer prefix.

**Discount levels**

- **FR-017**: Admins MUST be able to create, edit and delete discount levels on "Admin › Rabattstufen"; a level has a unique name (case-insensitive) and a percentage from 0 to 100 with at most two decimals.
- **FR-018**: At most one level MUST be marked as default; marking another level moves the mark; the mark can be cleared.
- **FR-019**: The new-customer form MUST pre-select the default level, if any; the User MAY change or clear it.
- **FR-020**: A level assigned to any customer MUST NOT be deletable; the refusal states the number of customers.
- **FR-021**: Discount levels are visible to every signed-in User (needed to choose a level for a customer) and changeable by Admins only (permissions: FR-049).

**Checkout**

- **FR-022**: The scan input MUST recognise a valid EAN-13 within the customer prefix as a customer card and link the customer to the open sale; it MUST NOT look it up as an article. The till receives and shows only name, PLZ, Ort, card number and discount level of the linked customer, never email, phone or street.
- **FR-023**: Scanning a number in the customer range that belongs to no active customer MUST show a German error naming the case (unknown card, deactivated customer) and leave the sale unchanged.
- **FR-024**: The checkout MUST offer a "Kunde suchen" button that searches active customers with one search field over first name, last name, street, house number, PLZ, Ort, email, phone and card number (case-insensitive, substring; with several words every word MUST match some attribute) and links the chosen one. The till receives and shows only name, PLZ, Ort, card number and discount level of a customer, never email, phone or street.
- **FR-025**: A sale MUST be linked to at most one customer; scanning or choosing another customer MUST ask before replacing; the cashier MUST be able to remove the customer before payment (not once a card payment has started, see edge cases).
- **FR-026**: While a customer is linked, the sale MUST show the customer's name, discount level and the sum of the customer default discounts; each line with the default MUST show it as "{p} % Kundenrabatt".
- **FR-027**: While a customer is linked, every eligible line (FR-027a) without a cashier-entered line discount MUST get the customer percentage as its default line discount, including lines added later and eligible return lines. A line discount entered by the cashier MUST replace the default (not add to it); entering 0 removes the line's discount, and the line keeps none for the rest of the sale: no customer default is applied to it again, also not when the customer is replaced or linked again. Removing the customer MUST remove the defaults and keep entered line discounts; replacing the customer MUST replace the defaults. The whole-sale discount (€ or %) MUST then apply to the line totals as in 010 FR-020 to FR-022.
- **FR-027a**: Marking a category as "kein Kundenrabatt" (feature 003) is Admin-only (permissions: FR-049). A line is not eligible for the customer discount when its article's category, or its parent category (categories have two levels), is so marked; articles without a category are eligible. The eligibility is decided when the line is added and recorded with the sale.
- **FR-027b**: A line discount MUST be either an amount in euros (as in 010 FR-019) or a percentage greater than 0 and at most 100 with up to two decimals, for every sale, with or without a customer. A percentage is applied to the line amount and rounded to whole cents half away from zero (sign-aware). A percentage that rounds to € 0.00 is kept as a discount of € 0.00 with its percentage and source; it is valid and shown as such.
- **FR-028**: The server MUST recompute every euro amount from the lines, the percentages and the entered discounts. The customer snapshot (level name and percentage from link time), each line's discount source and its eligibility are taken as sent by the till, because cashiers are trusted and may give any line discount anyway. The server still refuses a customer that does not exist or is not active at payment (FR-031).
- **FR-029**: A completed sale MUST record the linked customer, the discount level's name and percentage at the time, and per line whether its discount is the customer default or entered by the cashier, its kind (€ or %) and its amount; the customer discount of the sale is the sum of the default line discounts. These MUST NOT change afterwards.
- **FR-030**: A cancellation of a sale linked to a customer MUST be linked to the same customer.
- **FR-031**: At payment, a linked customer who has been deactivated or anonymised in the meantime MUST be refused with a German message; the cashier can remove the customer and continue.
- **FR-032**: The day's figure "Rabatte" in the day closing MUST include customer discounts, and the receipt details MUST show the customer discount and the linked customer.

**Customer details and revenue**

- **FR-033**: The customer detail page MUST show the customer data, the card number (as digits and as a barcode image), the discount level, status, the history and the section "Verkäufe", and the actions edit, deactivate/reactivate, "Kundenkarte drucken", delete (without sales) and, for Admins, anonymise (with sales) and "Karte ersetzen" (FR-015). For a deactivated customer the actions offered are reactivate, delete (without sales) and, for Admins, anonymise (with sales); edit, print and "Karte ersetzen" are not offered.
- **FR-034**: "Verkäufe" MUST list all sales and cancellations linked to the customer, newest first, 50 per page, with date and time, register, number, kind, total and customer discount, each opening the sale's details.
- **FR-035**: "Gesamtumsatz" MUST be the sum of the totals (gross) of all linked sales minus the totals of their cancellations, shown with the number of sales that were not cancelled.

**Address**

- **FR-036**: Address fields (street, house number, PLZ, Ort) are plain text; only the checks of FR-006 and FR-007 apply; nothing is looked up in a directory or sent to an external service.
- **FR-037** to **FR-041**: *Removed 2026-12-11 (address directory dropped).*

**Deactivation, anonymisation, deletion**

- **FR-042**: Users MUST be able to deactivate and reactivate customers. A deactivated customer MUST NOT be edited (data or card number) until reactivated.
- **FR-043**: Users and Admins MUST be able to delete a customer without linked sales after confirmation; the customer and their history are removed; the card number stays blocked. A customer with linked sales MUST NOT be deletable.
- **FR-044**: For a customer with linked sales, anonymisation after confirmation (permissions: FR-049) wipes all personal fields (first name, last name, street, house number, PLZ, Ort, email, phone) from the customer and from all their history entries; the record stays, deactivated and read-only, shown as "Anonymisierter Kunde" with an internal number; sales stay linked to it; its card number stays blocked.
- **FR-045**: Anonymisation MUST be irreversible and MUST itself be recorded (time and person, no personal data).
- **FR-046**: Personal data of customers MUST NOT appear in logs or telemetry.
- **FR-046a**: Each customer's Aufbewahrungsfrist ends 3 years after their last linked sale or, without linked sales, 3 years after creation. A scheduled job MUST, at least daily, act on the Aufbewahrungsfrist itself: it anonymises (as in FR-044) every customer with sales whose Aufbewahrungsfrist has come, and deletes (as in FR-043) every customer without sales whose Aufbewahrungsfrist has come; it MUST record each action without personal data, with "automatisch" as the person.
- **FR-046b**: Customers whose Aufbewahrungsfrist ends within the next 30 days MUST be visible to Admins (permissions: FR-049), with the due date and the action due (anonymise or delete); a new sale linked to such a customer restarts the Aufbewahrungsfrist.

**Card printing**

- **FR-047**: The customer detail page MUST offer "Kundenkarte drucken" for active customers; it MUST reuse the label printing of 006 (label printer, quantity dialog 1–50, one confirmed action, German feedback, no duplicate prints on repeated clicks, logging without personal data).
- **FR-048**: The customer label MUST show the card number as an EAN-13 barcode with its digits in human-readable form, readable by the shop's scanners on the first scan; it MUST NOT show a price.

**Permissions**

- **FR-049**: Viewing discount levels, viewing, creating, editing, deleting (without linked sales), deactivating and reactivating customers, printing their card labels and linking them at the till MUST be allowed for the roles User and Admin; anonymising, replacing a card number, managing discount levels, marking categories "kein Kundenrabatt" and viewing the customers due for automatic anonymisation or deletion (FR-046b) MUST be Admin-only. All checks MUST be enforced on the server.

### Key Entities

- **Customer (Kunde)**: a person who buys regularly. First name, last name, street, house number, PLZ, Ort, email, phone, optional discount level, card number, status (active, deactivated, anonymised), history. Linked to zero or more sales.
- **Category (existing, feature 003)**: gains the setting "kein Kundenrabatt", inherited by its subcategories.
- **Discount level (Rabattstufe)**: name, percentage 0–100 %, default mark (at most one). Assigned to zero or more customers.
- **Card number (Kundenkarte)**: EAN-13 in the customer range; issued once, never reused; either supplied (pre-printed) or generated.
- **Sale link**: on a sale or cancellation: the customer, the level name and percentage at the time, the sum of the customer default discounts.
- **Line discount (existing, feature 010)**: gains a kind (€ or %) and a source (customer default or entered by the cashier).
- **Customer history entry**: time, person, changed fields; personal values wiped on anonymisation.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: Linking a customer by scanning the card takes under 2 seconds from the scan until the customer is shown; finding one with "Kunde suchen" shows results within 1 second of the last keystroke.
- **SC-002**: In 100 % of tested baskets (including returns, excluded categories, overwritten defaults, € and % line discounts, € and % whole-sale discounts), the total matches a hand calculation by FR-027 to the cent.
- **SC-003**: *Removed 2026-12-11 (no time limit specified).*
- **SC-004**: No two customers ever receive the same card number, and no card number in the customer range is ever taken for an article.
- **SC-005**: After anonymisation, a search for any of the customer's former personal data (name, address, email, phone) finds nothing anywhere in the application, including the history, while their sales total is unchanged.
- **SC-006**: *Removed 2026-12-11 (address directory dropped).*
- **SC-007**: In a customer list of 10,000 customers, filtered results are shown within 1 second of the last keystroke.
- **SC-008**: No customer's personal data is kept more than 3 years and 1 day after their last linked sale (or creation without sales).

## Assumptions

- Customers are private persons with Austrian addresses; foreign addresses (enter such customers without an address), companies and VAT numbers are out of scope.
- First and last name are required; all other fields are optional so a card can be issued with minimal data (data minimisation).
- The customer prefix is `2147391` (confirmed); it gives 100,000 card numbers.
- The customer default also applies to eligible return lines; whole-sale discounts with returns remain refused as in 010.
- Linking a customer to a sale after payment, loyalty points, vouchers, customer-specific prices, designing or ordering printed plastic cards, batch-printing labels with unassigned card numbers, sending emails to customers and a GDPR data export are out of scope. Requests for access or portability are answered manually by an Admin from the customer's details page; this feature has no export function.
- Receipts are not printed (as in 010), so nothing customer-related appears on a printed receipt.
- Addresses are not validated beyond format checks; address lookup or validation (e.g. against an official postcode list or address register) is out of scope and may follow in a later feature.
- Sales are retained as required in 010 (at least 7 years); anonymisation therefore wipes the person, not the sales.
- Retention of customer personal data: until erasure is requested, or until the Aufbewahrungsfrist ends (3 years after the last linked sale, or after creation without sales), whichever comes first (FR-046a).
