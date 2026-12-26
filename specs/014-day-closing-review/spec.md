# Feature Specification: Day closing review (merged overview and closing)

**Feature Branch**: `claude/day-closing-interface-improvements-53d5d2`

**Created**: 2026-12-02

**Status**: Draft

**Input**: User description: "Merge the register overview page into the day closing page. The day closing page becomes the single place to review the whole day: figures including the overview by tax rate, collapsible sections (collapsed by default) for withdrawals, deposits, card transactions and all receipts that go into the day closing, then a 'Tag abschließen' step that leads to the cash count. The denomination count opens in a modal dialog with the first field focused, and Tab runs from field to field skipping the plus and minus buttons. The separate overview page becomes redundant."

## Overview

Amends [010-pos-checkout](../010-pos-checkout/spec.md) (Story 2 "Day closing", Story 3 "Register overview", FR-036, FR-037, FR-042) and [013-card-payments-sumup](../013-card-payments-sumup/spec.md) (Story 5, FR-033). Where this document differs from them, this document wins; the amended passages in 010 and 013 point here.

Before, the register had two screens for the same data: "Übersicht" (figures, tax table, transactions) and "Tagesabschluss" (figures again, card payments, counting). Now there is one screen, "Tagesabschluss", that is first a **review** of the whole day and then, on a button, the **count**. "Übersicht" no longer exists as a separate screen; its address leads to the new screen.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Review the whole day on one screen (Priority: P1)

The User opens "Tagesabschluss" for a register (from the sales screen, the sidebar, or the register's missing-closing hint). The screen first shows the **review**: the current cash balance, the state of the day, the day's figures, and the table "Umsatz nach Steuersatz". Below are collapsible sections, all collapsed on opening: "Einlagen", "Entnahmen", "Kartenzahlungen" and "Belege". Each section's heading shows its count and total, so the User sees the sizes without opening anything. Opening a section lists its entries; a receipt links to its details.

**Why this priority**: This is the point of the change: everything that goes into the closing is visible in one place and takes little space until needed.

**Independent Test**: After two sales (one with a 20 % and a 10 % article), one card payment, one deposit and one withdrawal, open "Tagesabschluss": all sections are collapsed, headings show the right counts and totals, opening each lists the right entries, and every figure matches a hand calculation.

**Acceptance Scenarios**:

1. **Given** a register with transactions today, **When** the User opens "Tagesabschluss", **Then** the review shows the cash balance as the most prominent figure, the day status, the figures of the former overview (opening balance, sales, turnover, cash and card turnover, returns, cancellations, discounts, deposits, withdrawals, expected balance) and the tax table; the sections "Einlagen", "Entnahmen", "Kartenzahlungen" and "Belege" are collapsed.
2. **Given** the collapsed sections, **When** the User looks at their headings, **Then** each states its count and total ("Einlagen (2) · 150,00 €"); a section with no entries says so in its heading ("Entnahmen (0)") and, when opened, shows an empty text.
3. **Given** the section "Einlagen" or "Entnahmen", **When** the User opens it, **Then** each entry shows number, time, amount, reason and person, and opens the entry's details.
4. **Given** the section "Kartenzahlungen", **When** the User opens it, **Then** it shows what 013 specifies (time, number, kind, amount, terminal, receipt number of the card provider, total "Summe Karte") and the note that card payments are not in the register and are not counted.
5. **Given** the section "Belege", **When** the User opens it, **Then** it lists every sale and cancellation of the day, newest first, with number, time, kind, amount, person and payment method, the tag "Storniert" on cancelled sales, each opening the receipt's details; more than 50 entries are paged.
6. **Given** the review is shown, **When** the User uses the keyboard, **Then** every section heading is a button reachable by Tab and operable with Enter and Space, with its open state announced.

---

### User Story 2 - Go from the review to the count and close (Priority: P1)

After reviewing, the User chooses "Tag abschließen". The screen moves to the **count** step: the target ("Soll-Bestand", cash only when card payments exist), the choice "Gesamtbetrag" or "Nach Stückelung", the difference and the final "Tag abschließen" button, enabled only when the counted amount equals the target (as in 010). A link "Zurück zur Übersicht" returns to the review without losing what was counted. The first button is only the way to the count; the day is closed only by the final button.

**Why this priority**: It replaces the former two-screen flow and keeps the rule that a day closes only with a matching count.

**Independent Test**: Open the review, choose "Tag abschließen", count a wrong total (closing disabled, difference shown), correct it (closing enabled), close; the selection page shows the day closed.

**Acceptance Scenarios**:

1. **Given** an open day in the review, **When** the User chooses "Tag abschließen", **Then** the count step is shown with the target and the count controls, and the review sections are no longer in the way.
2. **Given** the count step, **When** the User chooses "Zurück zur Übersicht", **Then** the review is shown again and the entered count is kept when they return to the count.
3. **Given** the count step, **When** the counted amount differs from the target, **Then** the difference is shown with sign and the final "Tag abschließen" is disabled (010, Story 2, scenario 4); when it is equal the day closes and the User is taken to the register selection with the confirmation of 010.
4. **Given** a booking was made on another device while the User counts, **When** they close, **Then** the refusal "Inzwischen wurde gebucht. Die Zahlen wurden aktualisiert." is shown, the figures refresh and the User stays in the count step (as in 010).
5. **Given** a register whose earlier day was not closed, **When** the User opens its missing-closing hint, **Then** the review of that day is shown first, then the count for that day.

---

### User Story 3 - Count the denominations in a dialog by keyboard (Priority: P1)

Choosing "Nach Stückelung" opens the denomination count in a **modal dialog** instead of a long list on the page, so the page does not scroll while counting. The first count field has the cursor when the dialog opens. Tab moves from one count field to the next; the "−" and "+" buttons are skipped by Tab (they stay usable by touch and mouse). Enter in a count field moves to the next count field; Enter in the last one closes the dialog. The dialog shows the running total and a "Fertig" button; Esc also closes it and keeps the counts. After closing, the page shows the counted total with a button to open the dialog again ("Stückelung ändern").

**Why this priority**: Counting 15 denominations by keyboard was impractical; this is the main usability complaint.

**Independent Test**: Choose "Nach Stückelung": the dialog is open and the 500 € field has focus; type a count, press Tab: the 200 € field has focus (not a "+" button); press Enter in each field to move on; Enter in the 1 Cent field closes the dialog and the counted total is shown on the page.

**Acceptance Scenarios**:

1. **Given** the count step, **When** the User selects "Nach Stückelung", **Then** the dialog opens with focus in the first count field (500 €).
2. **Given** focus in a count field, **When** the User presses Tab, **Then** focus goes to the next count field; Shift+Tab goes to the previous; the "−" and "+" buttons are not part of that order.
3. **Given** focus in a count field that is not the last, **When** the User presses Enter, **Then** focus moves to the next count field and the day is not closed.
4. **Given** focus in the last count field or the "Fertig" button, **When** the User presses Enter, **Then** the dialog closes, focus returns to the control that opened it, and the counted total is shown.
5. **Given** the dialog is open, **When** the User presses Esc, **Then** it closes and the counts entered so far are kept.
6. **Given** a touch device, **When** the User taps a count field in the dialog, **Then** the number pad of 010 opens as before; the "−" and "+" buttons still change the count by one.
7. **Given** the count was entered in the dialog, **When** the User switches to "Gesamtbetrag", **Then** the total is carried over as in 010.

---

### User Story 4 - Look at a closed day on the same screen (Priority: P2)

Opening a day from "Tagesabschlüsse" (or today's closed day) shows the same screen read-only: the review with all sections as at closing, plus the closing's record (counted amount, expected balance, who and when, and the tag "Wieder geöffnet" where it applies). There is no count step. For today's closed day the action "Tag wieder öffnen" (010) is offered here; opening the day again leads to the count step.

**Why this priority**: Replaces the second use of the former overview (past days); the closing flow itself works without it.

**Independent Test**: Close a day, open it from "Tagesabschlüsse": the review shows the same figures and entries, the record of the closing, no count; for today, "Tag wieder öffnen" is offered, for an earlier day it is not.

**Acceptance Scenarios**:

1. **Given** a closed day, **When** a row of "Tagesabschlüsse" is opened, **Then** the review of that day is shown with its figures, tax table and sections as at closing, and the closing's record; no count and no "Tag abschließen" are offered.
2. **Given** today's closed day, **When** the screen is shown, **Then** "Tag wieder öffnen" is offered with the confirmation of 010; after confirming, the day is open and the count step is shown.
3. **Given** an earlier closed day, **When** the screen is shown, **Then** no reopening is offered.
4. **Given** a register that never had a transaction, **When** the screen is opened, **Then** the review shows zero figures and empty sections, and "Tag abschließen" leads to a count against the target (opening balance).

---

### User Story 5 - The old overview address keeps working (Priority: P3)

Bookmarks and links to the former overview ("Übersicht", with or without a chosen day) lead to the same review in "Tagesabschluss". The sidebar entry "Übersicht" is removed; "Tagesabschluss" stays; the sales screen's "Übersicht" button leads to "Tagesabschluss".

**Why this priority**: Housekeeping so nothing links to a missing screen.

**Independent Test**: Open the old overview address with and without a day; the review of that day is shown. The sidebar has no "Übersicht".

**Acceptance Scenarios**:

1. **Given** the old overview address, **When** it is opened, **Then** the User is redirected to "Tagesabschluss" of the same register and day.
2. **Given** a register's sidebar, **When** it is shown, **Then** it lists Verkauf, Tagesabschlüsse, Tagesabschluss and Kasse wechseln, and no "Übersicht".
3. **Given** a receipt's details, **When** the User chooses its back link, **Then** it leads to "Tagesabschluss" of that day.

---

### Edge Cases

- A day with several hundred receipts: only the section "Belege" is long; it is paged, and its heading still states the total count.
- A section is open when a booking arrives from another device: it is not refreshed under the User's hands; the figures refresh on reload or on the `lastNumberChanged` refusal (010).
- A cancelled sale and its cancellation both appear in "Belege"; the sale carries "Storniert".
- Deposits and withdrawals are not receipts and are not repeated in "Belege".
- Card payments are listed in "Kartenzahlungen" and their sales also in "Belege" (with payment method "Karte" or "Bar + Karte").
- The User reloads in the count step: the review is shown first (nothing is lost, as the count is not stored).
- The count dialog is open and the card-payment check (013) refuses the closing: the dialog is already closed, the refusal dialog of 010 is shown.
- A phone width (360 px): sections, tables and the dialog stay usable without horizontal scrolling; the dialog's total and "Fertig" stay visible while the rows scroll.

## Requirements *(mandatory)*

### Functional Requirements

**Review**

- **FR-001** *(amended by 017: "Umsatz nach Steuersatz" gets the row "Verrechnung (ohne USt)" on days with such lines, and the calculation the row of the same name, FR-042 and FR-043 of 017)*: The screen "Tagesabschluss" of a register MUST open on a review of one business day (the open or latest day, or the day chosen from "Tagesabschlüsse"), containing: current cash balance, day status, every figure of the former overview (010 FR-036, 013 FR-033), and "Umsatz nach Steuersatz" (rate, gross, net, tax).
- **FR-002**: The review MUST offer the collapsible sections "Einlagen", "Entnahmen", "Kartenzahlungen" and "Belege". All MUST be collapsed on opening. Each section heading MUST be a button that states its count and total, and expands or collapses its content, with the state announced to assistive technology.
- **FR-003**: "Einlagen" and "Entnahmen" MUST list the day's deposits and withdrawals respectively with number, time, amount, reason and person, each opening the entry's details.
- **FR-004**: "Kartenzahlungen" MUST show the content specified in 013 (FR-033): each successful card part and card refund with time, number, kind, amount, terminal and the card provider's receipt number, the card total, and the note that they are not part of the cash count.
- **FR-005** *(amended by 017: the amounts include those of Verrechnungskonto lines, which are no turnover, FR-042 of 017)*: "Belege" MUST list every sale and cancellation of the day, newest first, with number, time, kind, amount, person and payment method and the tag "Storniert" on cancelled sales, each opening the receipt's details (010 FR-036); the list is paged by 50.
- **FR-006**: The review MUST show the count of each section even while it is collapsed.

**Flow**

- **FR-007**: On an open day the review MUST offer "Tag abschließen", which moves to the count step without closing the day. The day MUST be closed only by the final "Tag abschließen" of the count step, enabled only when the counted amount equals the target (010 FR-038 to FR-042 unchanged).
- **FR-008**: The count step MUST offer "Zurück zur Übersicht"; the entered count MUST be kept for the rest of the visit to the screen.
- **FR-009**: A closed day MUST be shown read-only: the same review as at closing plus the closing's record (counted amount, expected balance, person, time, "Wieder geöffnet" tag), without count step. "Tag wieder öffnen" (010) MUST be offered here for today's latest closing only and, after confirming, lead to the count step.
- **FR-010**: The separate screen "Übersicht" MUST be removed. Its address MUST redirect, keeping the register and the chosen day, to "Tagesabschluss". The sidebar entry "Übersicht" MUST be removed and the sales screen's "Übersicht" button MUST lead to "Tagesabschluss". Back links from receipt details MUST lead to "Tagesabschluss" of the receipt's day.
- **FR-011**: The data shown MUST come from the existing register overview data; no new stored data and no change to how days are booked, numbered or closed is part of this feature.

**Denomination count**

- **FR-012**: Selecting "Nach Stückelung" MUST open the denomination count in a modal dialog with the first count field focused. The dialog MUST show the subtotal of each denomination, the running counted total and a "Fertig" button.
- **FR-012a**: On a wide screen the dialog MUST show the notes (500 € to 5 €) in a left column and the coins (2 € to 1 Cent) in a right column, so all denominations are visible without scrolling at a 1280 × 800 screen; on narrow screens they are one continuous list. The touch sizes of 010 FR-045 stay unchanged.
- **FR-013**: Tab and Shift+Tab MUST move between the count fields only; the "−" and "+" buttons MUST NOT be in the Tab order and MUST stay usable by pointer and touch.
- **FR-014**: Enter in a count field MUST move to the next count field; Enter in the last count field MUST close the dialog. Enter MUST NOT close the day. Esc and "Fertig" MUST close the dialog and keep the counts; focus MUST return to the control that opened it.
- **FR-015**: After closing the dialog, the page MUST show the counted total and a button to reopen the dialog ("Stückelung ändern"; "Stückelung zählen" while nothing is counted). On a touch device a tap on a count field MUST open the number pad as in 010 FR-045.
- **FR-016**: The collapsible sections and the dialog MUST follow the design guidelines (touch sizes of 010 FR-045, keyboard use, layout from 360 px, German texts); the deviations MUST be written into the guidelines.

### Key Entities

- **Day review**: A view of one business day of one register: figures, tax table and the four sections. Reads existing data; stores nothing.
- **Section (Einlagen, Entnahmen, Kartenzahlungen, Belege)**: A collapsed-by-default group of the day's entries with count and total.
- **Count step**: The part of the screen where the cash is counted; its counts live only while the screen is open.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: On opening "Tagesabschluss" of a day with 100 receipts, 5 deposits, 5 withdrawals and 20 card payments, the review needs no scrolling on a 1080 px tall screen to see all figures, the tax table and the four section headings.
- **SC-002**: A User counts all 15 denominations by keyboard alone, without a pointer, in under 90 seconds.
- **SC-003**: From opening the register's day screen to a closed day takes a User with a matching count under 3 minutes (010 SC-006 holds).
- **SC-004**: Every figure and entry of the former overview is reachable on the new screen: 100 % of the former overview's figures, tax rows and receipts are found without leaving the screen.
- **SC-005**: No link, bookmark or button of the former overview leads to a missing screen.

## Assumptions

- **One route**: The screen keeps the address of "Tagesabschluss"; the day is chosen by the same optional date as the former overview. The review/count step is screen state, not part of the address.
- **Sections stay collapsed**: The open state is not remembered between visits.
- **Receipts**: "Belege" means the sales and cancellations of the day (receipts as recorded by 010; printed receipts are still out of scope).
- **Section totals**: Deposit and withdrawal totals are the day's figures already shown; the receipt total is the turnover of the day; the card total is "Summe Karte".
- **Enter moves on**: In the denomination dialog Enter advances instead of closing the day, because the dialog separates counting from closing.
- **Dependencies**: 010 (registers, days, closing, overview data, details, number pad), 013 (card figures), the design guidelines and the existing collapsible-section pattern (guideline 3k).
