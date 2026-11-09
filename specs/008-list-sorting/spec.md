# Feature Specification: List Sorting (Sortierung)

**Feature Branch**: `008-list-sorting`

**Created**: 2026-11-09

**Status**: Draft

**Input**: User description: "Draft a new feature. Every table that currently has filters should also get a sorting option (asc/desc). The sorting buttons should be placed next to the current filter fields (not above/below). The sorting should be applied to the article list and the inventory list views. The movement list does not need sorting. The admin lists also do not need sorting."

## Clarifications

### Session 2026-11-09

- Q: Which tables does this feature cover? → A: The article list ("Artikelliste") and the inventory evaluation ("Auswertung" of an Inventur run), the two tables with a column filter row besides the movement list. The movement list ("Lagerbewegungen") and all admin lists get no sorting. The Inventur run list and the run entry table have no filters and are not covered. The advanced article search result table has no filter row and is not covered.
- Q: Does the third activation of a sort control switch the sort off, or do the controls only toggle ascending/descending? → A: Three states: ascending, then descending, then off (back to the default order).
- Q: Feature 005 ruled out sorting by stock in the article list; does this feature lift that? → A: Yes. "Bestand" is sortable in the article list and replaces the earlier "no sorting by stock" decision of feature 005.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Sort the article list next to its column filters (Priority: P1)

A user working in the article list (thousands of articles, 50 per page) wants to see the cheapest articles first, or the vendors in reverse alphabetical order. Each column that has a filter control in the filter row gets a sort control directly beside that filter control (on the same line, not above or below it). One activation sorts ascending, a second descending, a third returns to the default order.

**Why this priority**: The article list is the largest table and the one where ordering by something other than the name is most valuable. It also establishes the sort control pattern that story 2 reuses.

**Independent Test**: Open the article list, activate the sort control next to the "Lieferant" filter, and check that the list is ordered by vendor name ascending across all pages, not just the visible one. Activate it again and check for descending order.

**Acceptance Scenarios**:

1. **Given** the article list is shown with its default order (name, ignoring capitalisation), **When** the User activates the sort control next to the "VK brutto" filter, **Then** the whole result (all pages) is ordered by selling price ascending, the list returns to page 1, and the control shows that ascending order is active.
2. **Given** a column is sorted ascending, **When** the User activates its sort control again, **Then** the order switches to descending and the control shows that.
3. **Given** a column is sorted descending, **When** the User activates its sort control again, **Then** the sort is removed and the default order returns.
4. **Given** a column is sorted, **When** the User activates the sort control of another column, **Then** the first sort is replaced (only one column is sorted at a time) and the new column is sorted ascending.
5. **Given** filters are set, **When** the User changes the sort, **Then** the filters stay unchanged and the count line ("n von m Artikeln") stays the same.
6. **Given** a sorted and filtered list on page 3, **When** the User reloads the page or opens the address in a new tab, **Then** the same filters, sort column, direction and page are shown.
7. **Given** a phone-width screen where the filters are stacked behind the "Filter" button, **When** the User opens them, **Then** each sort control sits beside its filter field in the stacked layout.

---

### User Story 2 - Sort the inventory evaluation (Priority: P2)

An Admin or User reviewing the evaluation ("Auswertung") of an Inventur run wants to find the largest differences or the most valuable articles first. The evaluation's filter row gets the same sort controls beside its filters: article, vendor, "Wert", "Bestand", "Gezählt" and "Differenz" (the column "Kalkulation" is dropped from the table). The three-way toggle ("Alle anzeigen", "Nur Differenzen anzeigen", "Nur Fehlende anzeigen") and all filters keep working together with the sort.

**Why this priority**: The second table with a column filter row; the same pattern with different columns, valuable for finding the biggest differences before booking them.

**Independent Test**: Open the evaluation of a run with several differences, sort "Differenz" ascending, and check that the most negative difference is the first row; switch the toggle to "Nur Fehlende anzeigen" and check that the sort stays and only missing articles remain.

**Acceptance Scenarios**:

1. **Given** the evaluation in its default order (vendor, then article name), **When** the User sorts "Differenz" descending, **Then** the rows are ordered from the largest positive to the largest negative difference.
2. **Given** a sort is active, **When** the User switches the toggle or changes a filter, **Then** the sort stays and applies to the new result.
3. **Given** a sort is active, **When** the User removes it, **Then** the default order (vendor, then article name) returns.
4. **Given** the filters "Bestand von/bis" are a pair of fields, **When** the User looks at the column, **Then** one sort control serves the pair and sorts the stock column.
5. **Given** the column "Wert" shows a marker "Bewertung" or "EK netto", **When** the User sorts it, **Then** the order is by the unit value shown (the marker does not influence the order).
6. **Given** the evaluation is shown on a phone, **When** the stacked filters are opened, **Then** the sort controls sit beside their filter fields.

---

### Edge Cases

- Rows with an empty value in the sorted column (for example no manufacturer number): they come last in ascending and first in descending order, consistently across all pages.
- Rows with equal values: a stable secondary order (the list's default order, then id) applies so that paging never shows a row twice or skips one.
- Names are compared ignoring capitalisation and with German rules (Ä next to A); numbers by value, not as text (10 after 9, −5 before 2).
- The sort is changed while a request for the previous order is still running: only the result of the latest choice is shown.
- A page address names a column that cannot be sorted or a direction that does not exist: the default order is used and no error is shown.
- The sorted column is also filtered: the filter and the sort work independently.
- Deactivated articles (when shown) take part in the sort like active ones.
- The evaluation is displayed for a run whose data changes while it is shown (a booking): the sort choice is kept after the list refreshes.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The article list and the inventory evaluation MUST offer sorting by each column that has a filter control in their filter row. Article list: name, vendor, category, selling price, stock. Evaluation: article, vendor, "Wert", "Bestand", "Gezählt", "Differenz".
- **FR-002**: A sort control MUST be placed beside its filter field on the same line, never above or below it, in the table layout and in the stacked phone layout. A column with a from/to filter pair has one sort control.
- **FR-003**: A sort control MUST cycle through ascending, descending and "no sort" (default order) on repeated activation.
- **FR-004**: At most one column MUST be sorted at a time; activating another column's control replaces the current sort and starts ascending.
- **FR-005**: The sort MUST apply to the entire result including all pages, not only the visible page.
- **FR-006**: Changing the sort MUST return a paged list to page 1 and MUST NOT change the filters, the toggle or the count line.
- **FR-007**: The sort column and direction MUST be part of the page address, so that reloading, sharing and the browser's back button restore it, like the filters and the page.
- **FR-008**: Each sort control MUST show its state (not sorted, ascending, descending) visually and to assistive technology, have a German accessible name that names the column and the next action (for example "Nach Lieferant aufsteigend sortieren"), be operable by keyboard, and meet the touch target rule of the design guidelines.
- **FR-009**: The default order of both lists MUST be unchanged when no sort is chosen (article list: name ignoring capitalisation, then id; evaluation: vendor, then article name).
- **FR-010**: Ordering MUST be deterministic: equal values fall back to the default order, then the id, so paging is stable.
- **FR-011**: Empty values MUST sort last in ascending and first in descending order.
- **FR-012**: The movement list, the admin lists, the Inventur run list, the run entry table and the advanced article search MUST NOT change.
- **FR-013**: A sort MUST NOT change stored data; it needs no permission beyond viewing the list.
- **FR-014**: The new texts MUST be German and follow the design guidelines (section 7) and the accessibility checklist (section 8); the design guidelines MUST be extended with the sort control pattern.

### Key Entities

- **Sort choice**: the column and the direction currently applied to a list; at most one per list; carried in the page address; absent means the default order.
- **Sortable column**: a column of the article list or the evaluation that has a filter control, together with the rule by which its values are compared (text ignoring capitalisation, number, reference name).

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A user can reverse or change the order of the article list or the evaluation in at most 2 interactions from the list's initial view.
- **SC-002**: In 100% of sorted views, the first row of page 1 is the smallest (ascending) or largest (descending) value of the whole result, not only of the visible page.
- **SC-003**: Changing the sort of an article list with 10,000 articles shows the new order in under 1 second for 95% of attempts.
- **SC-004**: Every column with a filter control in the two lists also has a sort control beside it.
- **SC-005**: A reloaded or shared address reproduces the identical order, filters and page in 100% of cases.
- **SC-006**: The sort controls are operable by keyboard alone, announce their state, and lose no function at phone width.

## Assumptions

- **Single-column sort** is sufficient; multi-column sort is out of scope.
- **Sorting applies to the whole result.** The article list is paged (50 per page, thousands of rows), so ordering has to cover all pages; how that is achieved is left to planning. The same holds for the evaluation if it is paged.
- **Persistence**: the sort lives in the page address only; it is not stored per user and not remembered across separate visits.
- **Quick filters tied to a column** (for example the "Bestand" quick filter in the article list) belong to that column and share its sort control.
- **Evaluation "Wert" sorts by the unit value**; the filter "Wert" (valuation or EK netto basis) stays a filter only.
- **Dependencies**: reuses the filter row and phone filter layout of features 004 and 007, the server-paged list pattern (design guidelines section 3d) and the permissions of the existing pages (no new roles).
- **Out of scope**: sorting by clicking the column header text, multi-column sort, user-defined default sorts, sorting of the movement list, the admin lists, the Inventur run list, the run entry table, the advanced search and detail-page sub-tables.
