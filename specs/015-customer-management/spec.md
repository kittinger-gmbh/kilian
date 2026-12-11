# Feature Specification: Customer management

**Feature Branch**: `015-customer-management`

**Created**: 2026-12-10

**Status**: Draft

**Input**: User description: "Customer management. It adds a new top level section. The customers are managed similar to articles in a list view. A customer has: first name, last name, address, plz, city, email, phone. Look into the possibility of using an address database for data quality. Customers can also be assigned a discount level (available levels are maintained in the admin section, a discount level has a name and a discount between 0 and 100%. One of them can be set as default for new customers). Every customer also gets a barcode from a private Ean number range. The barcode can be optionally supplied during creation (pre-printed loyalty card) or is generated when saving. During checkout, if the customer card is scanned, the transaction is linked with the customer and the discount is applied in addition to any discounts in the checkout. There is also a customer search button that enables search by any attribute. The customer details page shows all sales that the customer is linked with and also a total revenue."

## Overview

Adds the top-level section **Kunden** (customers), the admin page **Rabattstufen** (discount levels), a postcode list (PLZ-Verzeichnis) from the RTR open data for PLZ and Ort dropdowns, and the link between a sale and a customer at the till.

Builds on [004-article-management](../004-article-management/spec.md) (list, search and detail page patterns; internal EAN rules), [010-pos-checkout](../010-pos-checkout/spec.md) (scanning, discounts, sale records, cancellations) and [014-day-closing-review](../014-day-closing-review/spec.md) (day figures). It amends 010 in two points: 010 states that "the customer is not identified (no customer data is recorded)"; after this feature, a sale MAY be linked to one customer. And 010 FR-019 allows line discounts in euros only; after this feature, a line discount is either an amount in euros or a percentage (FR-027b).

### Decisions taken with the maintainer (2026-12-10)

- **Barcode range**: customer cards use their own range: a fixed 7-digit prefix starting with `21`, different from the article prefix `2100000` and not mostly zeros (proposed: `2147391`), then 5 digits, then the GS1 check digit. The 5 digits come from a counter that goes through a fixed scramble, so consecutive cards do not look consecutive; numbers are never repeated or reused.
- **Discount stacking**: the customer percentage is the **default line discount** of every eligible line. A line discount entered by the cashier **replaces** that default (it is not added). The manual whole-sale discount (€ or %) then applies to the line totals as in 010. Line discounts can be entered in € or %. (Revised in the clarification session; it replaces the first decision "percentages added".)
- **Address data** (2026-12-11; replaces the BEV decision of 2026-12-10, because the BEV address register is unavailable): PLZ and Ort are searchable dropdowns fed by the RTR open-data postcode table (`https://data.rtr.at/api/v1/tables/plz.json`), refreshed by a scheduled job without any manual step. Street and house number are free text with no lookup. There is no address validation beyond PLZ and Ort; full validation (e.g. against the BEV register) may follow in a later feature. No external lookup service is queried while typing.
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

- Q: Which address data source is used? → A: Only the RTR postcode table for PLZ and Ort dropdowns; street and house number free text; BEV address register dropped (unavailable), full validation may follow later.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Maintain customers in a list (Priority: P1)

A User opens **Kunden** from the main navigation. A list shows the customers with name, PLZ and Ort, email, phone, discount level and card number. The User searches, filters and pages through it like the article list, opens a customer, creates a new one or edits an existing one. A new customer gets the default discount level pre-selected. If the User leaves the card number empty, a number is generated on saving; if the customer brought a pre-printed loyalty card, the User scans or types its number.

**Why this priority**: Without customers there is nothing to link at the till; this is the base of every other story.

**Independent Test**: Create a customer without a card number, one with a pre-printed card number and one with an invalid number; check the list and its column filters, the generated number, the refused number and the default discount level.

**Acceptance Scenarios**:

1. **Given** the section Kunden, **When** the User opens it, **Then** a list shows active customers sorted by last name then first name, 50 per page, with the count ("38 von 120 Kunden"), a filter row in the table header, the switch "Deaktivierte anzeigen" and a "Neuer Kunde" action; there is no global search box.
2. **Given** the filter row, **When** the User types into the filter of a column (Name, Adresse, E-Mail, Telefon, Kartennummer) or picks a discount level, **Then** only customers matching every set filter are listed (text filters case-insensitive, substring; the Name filter matches first or last name, the Adresse filter matches street, house number, PLZ or Ort).
3. **Given** the new-customer form, **When** it opens, **Then** the discount level is pre-set to the level marked as default (none if no default exists), and the card number is empty with the hint that it is generated on saving.
4. **Given** a valid new customer without card number, **When** the User saves, **Then** a card number from the customer range is assigned, shown on the detail page, and it differs from every number issued before.
5. **Given** a scanned or typed card number, **When** the User saves, **Then** the number is accepted only if it is a valid EAN-13 inside the customer range and not used by another customer; otherwise a German error names the problem (wrong check digit, outside the customer range, already assigned to another customer).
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
4. **Given** the button "Kunde suchen", **When** the cashier types a term, **Then** active customers whose first name, last name, street, house number, PLZ, Ort, email, phone or card number contain the term are listed (case-insensitive; with several words every word must match some attribute) with name, address and card number, and picking one links them to the sale.
5. **Given** a basket with one line of € 100.00 and a customer with 10 %, **When** the customer is linked, **Then** the line shows the line discount "10 % Kundenrabatt" (€ 10.00) and the line total € 90.00; lines added later get the same default.
6. **Given** that line, **When** the cashier changes its line discount to 15 %, or to € 12.00, **Then** the new discount replaces the customer default (line total € 85.00, or € 88.00) and the line no longer shows "Kundenrabatt"; setting it to 0 removes the discount from that line.
7. **Given** the line with the customer default (line total € 90.00) and a whole-sale discount of 5 %, **When** the total is computed, **Then** the 5 % applies to € 90.00: total € 85.50; with a whole-sale discount of € 5.00 instead: total € 85.00.
8. **Given** a linked customer, **When** the cashier removes the customer before payment, **Then** the customer defaults are removed from all lines, line discounts the cashier entered stay, and the total is recomputed; replacing the customer replaces the defaults with the new customer's percentage.
9. **Given** a completed sale with a linked customer, **When** it is stored, **Then** the sale records the customer, the discount level's name and percentage at that moment, and the customer discount amount; later changes to the level or the customer do not change the stored sale.
10. **Given** a basket with a € 50.00 line in a category marked "kein Kundenrabatt" and a € 50.00 line in another category, a customer with 10 % and a whole-sale discount of 5 %, **When** the total is computed, **Then** the excluded line has no default line discount (€ 50.00), the other has "10 % Kundenrabatt" (€ 45.00), and the 5 % applies to € 95.00: total € 90.25. The cashier may still give the excluded line a manual line discount.
11. **Given** a linked customer's sale is cancelled (Storno), **When** the cancellation is recorded, **Then** it is linked to the same customer.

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

---

### User Story 4 - See a customer's sales and revenue (Priority: P2)

On a customer's detail page, the User sees the customer data and a section **Verkäufe** listing every sale and cancellation linked to the customer, newest first, with the total revenue.

**Why this priority**: Valuable for service and for judging discount levels, but checkout works without it.

**Independent Test**: Link three sales and one cancellation to a customer; check the list, the links and the total.

**Acceptance Scenarios**:

1. **Given** a customer with linked sales, **When** the User opens the detail page, **Then** the section Verkäufe lists each sale and cancellation with date and time, register, number, kind, total and customer discount, newest first, 50 per page, each opening the sale's details.
2. **Given** the same page, **When** it is shown, **Then** "Gesamtumsatz" states the sum of the totals (gross, including tax) of all linked sales minus their cancellations, together with the number of sales.
3. **Given** a customer without sales, **When** the page is shown, **Then** the section says that no sales are linked and the revenue is € 0.00.

---

### User Story 5 - Enter PLZ and Ort from the official postcode list (Priority: P2)

When entering an address, the User picks the PLZ and Ort from searchable dropdowns fed by the RTR postcode list. Typing digits into PLZ offers matching PLZ with their Ort (e.g. "6020 Innsbruck"); typing a place name into Ort offers matching places with their PLZ; choosing a PLZ fills in Ort, and choosing a place fills in PLZ and Ort. The street and house number (including staircase and door, e.g. "12/3/5") are typed freely and are not looked up. The list is refreshed automatically when RTR publishes a new version.

**Why this priority**: Improves data quality for PLZ and Ort, but customers can be managed and linked without it.

**Independent Test**: With the list loaded, type "6020" into PLZ and check that "6020 Innsbruck" is offered and fills in Ort; type "Innsbruck" into Ort and check that it offers the PLZ; type a street freely and check that it is saved without any lookup or note.

**Acceptance Scenarios**:

1. **Given** the postcode list is loaded, **When** the User types digits into the PLZ field, **Then** matching PLZ with their Ort are offered (e.g. "6020 Innsbruck"); choosing one fills in Ort.
2. **Given** the postcode list is loaded, **When** the User types a place name into the Ort field, **Then** matching places are offered with their PLZ (a place with several PLZ, e.g. Wien, lists each PLZ); choosing one fills in both PLZ and Ort.
3. **Given** a PLZ and Ort from the list, **When** the User types a street and house number, **Then** they are kept as typed; no lookup is made, no note is shown, and nothing is sent to an external service.
4. **Given** the postcode list has never been loaded, **When** the User enters an address, **Then** PLZ and Ort are plain text fields with format checks only (PLZ four digits), and a note says the PLZ-Verzeichnis is not available.
5. **Given** the scheduled job, **When** RTR publishes a newer version (the version id changes), **Then** the list is replaced without a manual step; while it runs, the previous list stays usable; if it fails, the previous list stays and the failure is visible to Admins and in monitoring.
6. **Given** an Admin, **When** they look at the postcode list status in Admin, **Then** the version id and publication date in use, the time of the last check, the last successful update and the last error (if any) are shown, together with the source credit required by FR-039.
7. **Given** existing customers, **When** a newer list no longer contains a stored PLZ, **Then** the customer is unchanged and their detail page shows the note "PLZ nicht mehr im PLZ-Verzeichnis".

---

### User Story 6 - Deactivate, anonymise or delete a customer (Priority: P2)

A customer who no longer comes is deactivated: they disappear from the list and from checkout search, and their card is refused at the till. When a customer asks for erasure, an Admin anonymises them: after a confirmation, all personal data and their history entries are wiped; the record remains, deactivated, so the linked sales still belong together. A customer without any sales can be deleted outright by any User.

**Why this priority**: Needed for GDPR compliance and housekeeping; not needed on the first day of use.

**Independent Test**: Deactivate and reactivate a customer; anonymise a customer with sales and check list, history, sales and card; delete a customer without sales; try to delete one with sales.

**Acceptance Scenarios**:

1. **Given** an active customer, **When** a User deactivates them, **Then** they are hidden from the list unless "Deaktivierte anzeigen" is on, shown with the badge "Deaktiviert", not offered in checkout search, and their card is refused at the till; reactivating reverses this.
2. **Given** a customer with linked sales, **When** an Admin chooses "Löschen", **Then** the action offered is "Anonymisieren" with a confirmation that states what is wiped and that it cannot be undone.
3. **Given** the Admin confirms anonymisation, **When** it is done, **Then** first name, last name, address, PLZ, Ort, email and phone are wiped from the customer and from every history entry; the record is shown as "Anonymisierter Kunde" with an internal number, is deactivated, cannot be reactivated or edited, its card number stays blocked for ever, and its linked sales and revenue remain visible on its detail page.
4. **Given** a customer without linked sales, **When** a User or Admin deletes them after confirmation, **Then** the customer and their history are removed; the card number is never issued again.
5. **Given** a User without the Admin role, **When** they view a customer with linked sales, **Then** anonymise is not offered, and any attempt is refused.

---

### User Story 7 - Print a customer card label (Priority: P3)

From a customer's detail page, the User prints the card number as a label on the shop's label printer, using the label printing of feature 006, to stick on a blank loyalty card.

**Why this priority**: Convenient for issuing cards without pre-printed stock; customers can be linked by search without a card.

**Independent Test**: Print one label for a customer and scan it at the till: the customer is linked.

**Acceptance Scenarios**:

1. **Given** an active customer, **When** the User chooses "Kundenkarte drucken" on the detail page, **Then** the quantity dialog of 006 opens (default 1, at most 50) and the labels are printed on the label printer with the feedback of 006.
2. **Given** a printed label, **When** it is scanned at the till, **Then** it decodes to the customer's card number and links the customer on the first scan.
3. **Given** a deactivated or anonymised customer, **When** the detail page is shown, **Then** "Kundenkarte drucken" is not offered.

### Edge Cases

- A scanned value that is a valid EAN in the customer range is always treated as a customer card, never as an article; article EANs in the customer range are refused when articles are created or edited (existing article EANs are checked once when the feature is introduced, and any conflict is reported before the range is used).
- An article's category is marked "kein Kundenrabatt" while it is in an open basket: the line keeps the eligibility it had when added.
- A line that already has a cashier-entered line discount when the customer is linked keeps it; the customer default is applied only to lines without a line discount.
- A line with the customer default whose count changes keeps the percentage, so its discount amount follows the new line amount; a line discount in euros stays the entered amount and is refused if it would exceed the line amount (as in 010).
- A discount level of 0 % still links the customer; no discount line is shown.
- A sale with return lines and a linked customer: eligible return lines get the customer default too, so a return is refunded at the customer's discounted price (the whole-sale discount stays refused with return lines, as in 010).
- Rounding: a percentage line discount (customer default or entered) is computed from the line amount and rounded to whole cents half away from zero, sign-aware for return lines.
- The customer's discount level is changed or the customer is deactivated while a sale with them is open: the sale keeps the state from when the customer was linked; at payment, a deactivated customer is refused with a German message and the cashier can remove them.
- The customer counter range (100,000 numbers) is exhausted: generating a number fails with a German error; pre-printed card numbers in the range can still be entered if free.
- Two people save new customers at the same time: each gets a different card number.
- A pre-printed card number that was already issued (to any customer, including deleted or anonymised ones, or generated for someone else) is refused with a German message naming the case; the User can save without a number to have one generated and hand out a printed label instead (Story 7).
- Email given in an invalid format is refused; phone accepts digits, spaces, "+", "/", "-" and "()" only.
- The postcode list refresh fails repeatedly: the previous list stays in use, and the error remains visible until a refresh succeeds.
- A customer is anonymised while one of their sales is shown on another screen: the sale stays linked; only the name now reads "Anonymisierter Kunde".

## Requirements *(mandatory)*

### Functional Requirements

**Section and list**

- **FR-001**: The system MUST offer a top-level section "Kunden" in the main navigation, after "Artikel".
- **FR-002**: The customer list MUST follow the article list pattern: table with the columns Name (last and first name, link to the details, "Deaktiviert" badge), Adresse (street and house number, PLZ and Ort), E-Mail, Telefon, Rabattstufe and Kartennummer; row actions; 50 per page with the page in the address; count "X von Y Kunden"; sortable columns as in 008; deactivated customers hidden unless "Deaktivierte anzeigen" is on.
- **FR-003**: The list MUST offer a filter in the table header for every column, and no global search box: text filters for Name (matches first or last name), Adresse (matches street, house number, PLZ or Ort), E-Mail, Telefon and Kartennummer (case-insensitive, substring; spaces ignored in the card number), and a dropdown for Rabattstufe (including "ohne Rabattstufe"). A customer is listed when it matches every set filter. Filters are kept in the address like the article list.
- **FR-004**: The list MUST offer a reset of all filters; on phones the filters follow the article list's phone layout.

**Customer data**

- **FR-005**: A customer MUST have first name, last name, street, house number, PLZ, Ort, email, phone, discount level (optional), card number and status (active, deactivated, anonymised).
- **FR-006**: First name and last name MUST be required; all other personal fields MUST be optional. Text fields MUST be trimmed and limited to reasonable lengths (names 100, street 150, house number 30, Ort 100, email 254, phone 40 characters).
- **FR-007**: Email MUST be validated for format; phone MUST contain only digits, spaces and "+ / - ( )"; PLZ MUST be four digits (Austrian addresses).
- **FR-008**: On saving, the system MUST warn about possible duplicates when another customer has the same first name, last name, PLZ and Ort, or the same street, house number, PLZ and Ort (case-insensitive, ignoring spaces), and MUST let the User open them or save anyway.
- **FR-009**: Every change to a customer MUST be recorded in a history with time, person and changed fields, viewable on the detail page.
- **FR-010**: Changes MUST be protected against concurrent edits as in the rest of the application: a stale edit is refused, and the User is told in German and shown the current state.

**Card number (barcode)**

- **FR-011**: Every customer MUST have exactly one card number: a 13-digit EAN made of a fixed 7-digit customer prefix (beginning with `21`, different from the article prefix `2100000`), a 5-digit body and the GS1 check digit.
- **FR-012**: When no card number is supplied, the system MUST generate one on saving from a counter that is never reset; the counter value MUST pass through a fixed, reversible scramble so that consecutively issued numbers do not look consecutive; no number may be issued twice.
- **FR-013**: A supplied card number (scanned or typed, e.g. from a pre-printed card) MUST be accepted only when it is a valid EAN-13 within the customer prefix and has never been assigned to another customer (including deleted and anonymised ones). Spaces and hyphens MUST be ignored.
- **FR-014**: Generated numbers MUST skip any number already taken by a supplied card.
- **FR-015**: The card number MUST NOT be changeable after saving, except by an Admin replacing a lost card with a new supplied or generated number; the old number then stays blocked.
- **FR-016**: Article EANs MUST NOT be accepted within the customer prefix.

**Discount levels**

- **FR-017**: Admins MUST be able to create, edit and delete discount levels on "Admin › Rabattstufen"; a level has a unique name (case-insensitive) and a percentage from 0 to 100 with at most two decimals.
- **FR-018**: At most one level MUST be marked as default; marking another level moves the mark; the mark can be cleared.
- **FR-019**: The new-customer form MUST pre-select the default level, if any; the User MAY change or clear it.
- **FR-020**: A level assigned to any customer MUST NOT be deletable; the refusal states the number of customers.
- **FR-021**: Viewing discount levels MUST be allowed for every signed-in User (needed to choose a level for a customer); changing them MUST be Admin-only.

**Checkout**

- **FR-022**: The scan input MUST recognise a valid EAN-13 within the customer prefix as a customer card and link the customer to the open sale; it MUST NOT look it up as an article.
- **FR-023**: Scanning a number in the customer range that belongs to no active customer MUST show a German error naming the case (unknown card, deactivated customer) and leave the sale unchanged.
- **FR-024**: The checkout MUST offer a "Kunde suchen" button that searches active customers with one search field over first name, last name, street, house number, PLZ, Ort, email, phone and card number (case-insensitive, substring; with several words every word MUST match some attribute) and links the chosen one.
- **FR-025**: A sale MUST be linked to at most one customer; scanning or choosing another customer MUST ask before replacing; the cashier MUST be able to remove the customer before payment.
- **FR-026**: While a customer is linked, the sale MUST show the customer's name, discount level and the sum of the customer default discounts; each line with the default MUST show it as "{p} % Kundenrabatt".
- **FR-027**: While a customer is linked, every eligible line (FR-027a) without a cashier-entered line discount MUST get the customer percentage as its default line discount, including lines added later and eligible return lines. A line discount entered by the cashier MUST replace the default (not add to it); entering 0 removes the line's discount. Removing the customer MUST remove the defaults and keep entered line discounts; replacing the customer MUST replace the defaults. The whole-sale discount (€ or %) MUST then apply to the line totals as in 010 FR-020 to FR-022.
- **FR-027a**: Admins MUST be able to mark a category as "kein Kundenrabatt" (feature 003). A line is not eligible for the customer discount when its article's category, or any of that category's parent categories, is so marked; articles without a category are eligible. The eligibility is decided when the line is added and recorded with the sale.
- **FR-027b**: A line discount MUST be either an amount in euros (as in 010 FR-019) or a percentage greater than 0 and at most 100 with up to two decimals, for every sale, with or without a customer. A percentage is applied to the line amount and rounded to whole cents half away from zero (sign-aware).
- **FR-028**: The server MUST recompute all amounts, including the customer defaults, from the lines, the linked customer and the entered discounts.
- **FR-029**: A completed sale MUST record the linked customer, the discount level's name and percentage at the time, and per line whether its discount is the customer default or entered by the cashier, its kind (€ or %) and its amount; the customer discount of the sale is the sum of the default line discounts. These MUST NOT change afterwards.
- **FR-030**: A cancellation of a sale linked to a customer MUST be linked to the same customer.
- **FR-031**: At payment, a linked customer who has been deactivated or anonymised in the meantime MUST be refused with a German message; the cashier can remove the customer and continue.
- **FR-032**: The day's figure "Rabatte" in the day closing MUST include customer discounts, and the receipt details MUST show the customer discount and the linked customer.

**Customer details and revenue**

- **FR-033**: The customer detail page MUST show the customer data, the card number (as digits and as a barcode image), the discount level, status, the history and the section "Verkäufe", and the actions edit, deactivate/reactivate, "Kundenkarte drucken", delete (without sales) and, for Admins, anonymise (with sales).
- **FR-034**: "Verkäufe" MUST list all sales and cancellations linked to the customer, newest first, 50 per page, with date and time, register, number, kind, total and customer discount, each opening the sale's details.
- **FR-035**: "Gesamtumsatz" MUST be the sum of the totals (gross) of all linked sales minus the totals of their cancellations, shown with the number of sales.

**Postcode list (PLZ-Verzeichnis)**

- **FR-036**: The system MUST hold the postcode list from the RTR open-data postcode table (`https://data.rtr.at/api/v1/tables/plz.json`), containing the PLZ and Ort of every row that is valid today (`gueltigbis` empty or in the future). Each PLZ MUST map to exactly one Ort; several PLZ MAY share an Ort. Only PLZ and Ort are held; streets and house numbers are not part of the list.
- **FR-037**: A scheduled job MUST check the list's version (version id and publication date) at least weekly and, when RTR publishes a newer version, import it without any manual step; while importing, the previous list MUST remain in use; a failed import MUST leave the previous list in place.
- **FR-038**: Admins MUST see the postcode list status: version id and publication date in use, last check, last successful update and last error; failures MUST also be reported to monitoring.
- **FR-039**: The source MUST be credited wherever the postcode list is used, as its licence requires. The exact credit wording is to be verified during planning (see Assumptions).
- **FR-040**: In the customer form, PLZ and Ort MUST be searchable dropdowns fed by the postcode list (Story 5). When the list is loaded, PLZ and Ort MUST be a pair from the list; when it has never been loaded, they are plain text with format checks and a note. Street and house number are free text with no lookup and no note.
- **FR-041**: Typed address input MUST NOT be sent to any external service.

**Deactivation, anonymisation, deletion**

- **FR-042**: Users MUST be able to deactivate and reactivate customers.
- **FR-043**: Users and Admins MUST be able to delete a customer without linked sales after confirmation; the customer and their history are removed; the card number stays blocked. A customer with linked sales MUST NOT be deletable.
- **FR-044**: For a customer with linked sales, an Admin MUST be able to anonymise after confirmation: all personal fields (first name, last name, street, house number, PLZ, Ort, email, phone) are wiped from the customer and from all their history entries; the record stays, deactivated and read-only, shown as "Anonymisierter Kunde" with an internal number; sales stay linked to it; its card number stays blocked.
- **FR-045**: Anonymisation MUST be irreversible and MUST itself be recorded (time and person, no personal data).
- **FR-046**: Personal data of customers MUST NOT appear in logs or telemetry.
- **FR-046a**: A scheduled job MUST, at least daily, anonymise (as in FR-044) every customer whose last linked sale is more than 3 years ago, and delete (as in FR-043) every customer without linked sales created more than 3 years ago; it MUST record each action without personal data, with "automatisch" as the person.
- **FR-046b**: Admins MUST see the customers due for automatic anonymisation or deletion within the next 30 days, with the due date; a new sale linked to such a customer restarts the period.

**Permissions**

**Card printing**

- **FR-047**: The customer detail page MUST offer "Kundenkarte drucken" for active customers; it MUST reuse the label printing of 006 (label printer, quantity dialog 1–50, one confirmed action, German feedback, no duplicate prints on repeated clicks, logging without personal data).
- **FR-048**: The customer label MUST show the card number as an EAN-13 barcode with its digits in human-readable form, readable by the shop's scanners on the first scan; it MUST NOT show a price.

**Permissions**

- **FR-049**: Viewing, creating, editing, deleting (without linked sales), deactivating and reactivating customers, printing their card labels and linking them at the till MUST be allowed for the roles User and Admin; anonymising, replacing a card number, managing discount levels, marking categories "kein Kundenrabatt", viewing the postcode list status and viewing the customers due for automatic anonymisation MUST be Admin-only. All checks MUST be enforced on the server.

### Key Entities

- **Customer (Kunde)**: a person who buys regularly. First name, last name, street, house number, PLZ, Ort, email, phone, optional discount level, card number, status (active, deactivated, anonymised), history. Linked to zero or more sales.
- **Category (existing, feature 003)**: gains the setting "kein Kundenrabatt", inherited by its subcategories.
- **Discount level (Rabattstufe)**: name, percentage 0–100 %, default mark (at most one). Assigned to zero or more customers.
- **Card number (Kundenkarte)**: EAN-13 in the customer range; issued once, never reused; either supplied (pre-printed) or generated.
- **Sale link**: on a sale or cancellation: the customer, the level name and percentage at the time, the sum of the customer default discounts.
- **Line discount (existing, feature 010)**: gains a kind (€ or %) and a source (customer default or entered by the cashier).
- **Postcode list (PLZ-Verzeichnis)**: PLZ, Ort; version id and publication date; refresh status (last check, last update, last error).
- **Customer history entry**: time, person, changed fields; personal values wiped on anonymisation.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A cashier links a customer by scanning the card in under 2 seconds, and by "Kunde suchen" in under 15 seconds.
- **SC-002**: In 100 % of tested baskets (including returns, excluded categories, overwritten defaults, € and % line discounts, € and % whole-sale discounts), the total matches a hand calculation by FR-027 to the cent.
- **SC-003**: A new customer with address can be entered in under 60 seconds; with the postcode list loaded, PLZ and Ort need no more than 4 keystrokes and one choice.
- **SC-004**: No two customers ever receive the same card number, and no card number in the customer range is ever taken for an article.
- **SC-005**: After anonymisation, a search for any of the customer's former personal data (name, address, email, phone) finds nothing anywhere in the application, including the history, while their sales total is unchanged.
- **SC-006**: The postcode list is never more than 7 days behind a published RTR version, without anyone doing anything.
- **SC-007**: Column filtering of the customer list over 10,000 customers returns results while typing (under 1 second).

## Assumptions

- Customers are private persons with Austrian addresses; foreign addresses (enter such customers without an address), companies and VAT numbers are out of scope.
- First and last name are required; all other fields are optional so a card can be issued with minimal data (data minimisation).
- The customer prefix is `2147391` unless the maintainer chooses another 7-digit `21…` prefix during planning; it gives 100,000 card numbers.
- The customer default also applies to eligible return lines; whole-sale discounts with returns remain refused as in 010.
- Linking a customer to a sale after payment, loyalty points, vouchers, customer-specific prices, designing or ordering printed plastic cards, batch-printing labels with unassigned card numbers, sending emails to customers and a GDPR data export are out of scope.
- Receipts are not printed (as in 010), so nothing customer-related appears on a printed receipt.
- The postcode list only covers PLZ and Ort. Street and house number are not validated; full address validation (e.g. against an official address register) is out of scope and may follow in a later feature.
- The scheduled job can reach data.rtr.at from the hosting environment.
- The RTR attribution wording is to be verified during planning: the source is believed to be open data of RTR-GmbH under CC BY 4.0, which is not yet verified, so no credit text is fixed in this spec.
- Sales are retained as required in 010 (at least 7 years); anonymisation therefore wipes the person, not the sales.
- Retention of customer personal data: until erasure is requested, or 3 years after the last linked sale (or creation), whichever comes first (FR-046a).
