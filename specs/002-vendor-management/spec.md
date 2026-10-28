# Feature Specification: Vendor Management (Lieferanten)

**Feature Branch**: `feat/vendor-management`

**Created**: 2026-10-28

**Status**: Draft

**Input**: User description: "I want you to build the first business feature of this application. It's going to be the vendor management. The German word you need to use is Lieferant. For that, you're going to need to add a database. For now, I want the admin interface to be able to edit the vendors, add new ones, remove old ones, and so on. Some requirements about the vendors. So each vendor has to have, obviously, some ID in the background. Then they have a name. They should also have a calculation, which is a factor between the net buying price of an item of that vendor and the suggested gross sales price. So this needs to be a decimal number that has to be at least 1.0. Vendors, there should also be some check that the names are not duplicates. And a vendor can have one of two states. They can be active, which means that new items can be added later on, or they can be disabled, which means that we might still have stock from that vendor, but you're not able to pick that vendor for new articles in the database. So for now, that's just a state. A vendor can be deactivated and reactivated. And for deletion, for now, a vendor can be deleted as well. In the future, no, actually, vendors cannot be deleted. That would be too complex. In the admin interface, there should be some kind of toggle of show or hide disabled, which should hide the disabled vendors by default. And yeah, I think that's it for now. Yeah."

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Add vendors and see the vendor list (Priority: P1)

An Admin opens the "Admin" section and chooses "Lieferanten" in the sidebar. They see the list of vendors with each vendor's name and calculation factor ("Kalkulation"). They add a new vendor by entering a name and a calculation factor; the new vendor is active and appears in the list straight away. The data is kept permanently, so it is still there after a reload, on another device, or after the application restarts.

**Why this priority**: Without recorded vendors there is nothing to edit or deactivate, and later features (articles, pricing) have nothing to refer to. Adding and listing vendors is the smallest slice that delivers value on its own.

**Independent Test**: Sign in as an Admin, open "Lieferanten", add two vendors, reload the page and sign in on another device, and check that both vendors are listed with the entered values.

**Acceptance Scenarios**:

1. **Given** a signed-in Admin, **When** they open the "Admin" section, **Then** the sidebar offers "Lieferanten", and choosing it shows the vendor list.
2. **Given** no vendors exist yet, **When** the Admin opens "Lieferanten", **Then** they see a German message that no vendors exist yet and the action to add one.
3. **Given** the Admin is adding a vendor, **When** they enter the name "Dekowelt GmbH" and the factor "2,5" and save, **Then** the vendor appears in the list as active with factor 2,50, and a German confirmation is shown.
4. **Given** a vendor was saved, **When** the page is reloaded or opened on another device, **Then** the vendor is still listed with the same values.
5. **Given** the Admin is adding a vendor, **When** they leave the name empty or enter a factor below 1,0 (for example "0,8"), **Then** the vendor is not saved and a German message next to the field explains the problem.
6. **Given** a vendor named "Dekowelt GmbH" already exists (active or deactivated), **When** the Admin tries to add a vendor named "dekowelt gmbh" or " Dekowelt GmbH ", **Then** the vendor is not saved and a German message says that a vendor with this name already exists.
7. **Given** the Admin has started adding a vendor, **When** they cancel, **Then** nothing is saved and the list is unchanged.

---

### User Story 2 - Edit a vendor (Priority: P2)

An Admin corrects a vendor's name or changes its calculation factor, for example because the vendor renamed itself or prices changed. The same rules as for adding apply.

**Why this priority**: Vendor data changes over time and typos happen; without editing, the only fix would be creating a duplicate. It builds directly on Story 1.

**Independent Test**: With an existing vendor, change its name and factor, save, reload, and check the new values; then try to rename it to another vendor's name and check that this is refused.

**Acceptance Scenarios**:

1. **Given** an existing vendor, **When** the Admin changes its factor from 2,50 to 2,80 and saves, **Then** the list shows 2,80 and a German confirmation is shown.
2. **Given** two vendors "Dekowelt GmbH" and "Papierhaus", **When** the Admin renames "Papierhaus" to "DEKOWELT GMBH", **Then** the change is refused with the duplicate-name message and "Papierhaus" keeps its name.
3. **Given** an existing vendor, **When** the Admin changes only the capitalisation of its own name (for example "Papierhaus" to "PapierHaus"), **Then** the change is saved, as it is not a duplicate of another vendor.
4. **Given** the Admin is editing a vendor, **When** they cancel, **Then** the vendor keeps its previous values.
5. **Given** the Admin is editing a vendor, **When** they enter an invalid value (empty name, factor below 1,0, or not a number), **Then** nothing is saved and a German message explains the problem.

---

### User Story 3 - Deactivate and reactivate vendors, and hide deactivated ones (Priority: P3)

The business stops ordering from a vendor but may still have that vendor's goods in stock. The Admin deactivates the vendor instead of deleting it. Deactivated vendors stay recorded but are hidden from the list by default; a toggle "Deaktivierte anzeigen" shows them again, clearly marked as deactivated. A deactivated vendor can be reactivated at any time. Vendors are never deleted.

**Why this priority**: The active/deactivated status matters most once articles exist (only active vendors may be chosen for new articles). Today it keeps the list tidy and records the status in advance.

**Independent Test**: Deactivate a vendor, check that it disappears from the default list, switch on "Deaktivierte anzeigen", check that it is listed and marked as deactivated, reactivate it, and check that it is back in the default list.

**Acceptance Scenarios**:

1. **Given** an active vendor, **When** the Admin deactivates it, **Then** its status becomes "Deaktiviert", it disappears from the list (while deactivated vendors are hidden), and a German confirmation is shown.
2. **Given** the Admin opens "Lieferanten", **When** the list is first shown, **Then** deactivated vendors are hidden and the toggle "Deaktivierte anzeigen" is off.
3. **Given** at least one deactivated vendor, **When** the Admin switches "Deaktivierte anzeigen" on, **Then** deactivated vendors are listed together with active ones and are visibly marked as "Deaktiviert" (not by colour alone).
4. **Given** a deactivated vendor is shown, **When** the Admin reactivates it, **Then** its status becomes "Aktiv" and it remains visible after "Deaktivierte anzeigen" is switched off.
5. **Given** a deactivated vendor, **When** the Admin edits its name or factor, **Then** the change is saved under the same rules as for active vendors, and the vendor stays deactivated.
6. **Given** any vendor, **When** the Admin looks for a way to delete it, **Then** there is none, in the interface or in the data interface.
7. **Given** all vendors are deactivated and deactivated vendors are hidden, **When** the Admin views the list, **Then** they see a German message that only deactivated vendors exist, with a hint to the toggle.

---

### Edge Cases

- Two vendor names differ only in capitalisation or leading/trailing spaces: they count as the same name and the second is refused. Spaces at the start and end of a name are removed before saving.
- A deactivated vendor has the name that a new vendor should get: the new vendor is refused; the Admin can reactivate the existing vendor instead.
- The factor is entered with a comma ("2,5") or a point ("2.5"): both are accepted as 2,50. The factor is displayed with a decimal comma and two decimal places.
- The factor has more than two decimal places ("2,555"), is exactly 1,0, is above the upper limit, or is not a number ("abc"): exactly 1,0 is accepted; the others are refused with a German message.
- Two Admins edit the same vendor at the same time: the later save wins; the duplicate-name and factor rules are still enforced for every save, so two vendors can never end up with the same name, even when added at the same moment.
- A User (not Admin) opens the address of "Lieferanten" directly or calls the vendor functions of the data interface: they are refused ("Kein Zugriff" in the interface, forbidden in the data interface) and no vendor data is returned or changed.
- The connection is lost while saving: the Admin sees a German, non-technical error message, the entered values stay in the form, and they can try again.
- A very long vendor name: names longer than 100 characters are refused with a German message; long names in the list do not break the layout on phones.
- The vendor list is used on a phone (360 px wide): name, factor, status and actions remain usable without horizontal page scrolling.

## Requirements *(mandatory)*

### Functional Requirements

**Access**

- **FR-001**: The "Admin" section's sidebar MUST offer "Lieferanten", which opens vendor management with its own address (bookmarkable, reloadable, reachable with back/forward).
- **FR-002**: Vendor management, including viewing vendors, MUST be available to Admins only. The User role MUST NOT be granted any vendor function in this feature; the data interface MUST refuse every vendor request from a User.

**Vendor data**

- **FR-003**: The system MUST store vendors permanently, so they survive reloads, sign-outs, restarts and updates of the application.
- **FR-004**: Every vendor MUST have a unique, system-assigned identifier that never changes and is never reused. The identifier is not shown to or entered by people.
- **FR-005**: Every vendor MUST have a name: required, 1 to 100 characters after removing leading and trailing spaces.
- **FR-006**: Vendor names MUST be unique across all vendors, active and deactivated. Names that differ only in capitalisation or leading/trailing spaces MUST count as the same name. The system MUST enforce this on every save, including simultaneous saves.
- **FR-007**: Every vendor MUST have a calculation factor ("Kalkulation"): the factor by which the net purchase price of an item from this vendor is multiplied to give the suggested gross sales price. It MUST be a decimal number from 1,00 to 99,99 with at most two decimal places.
- **FR-008**: Every vendor MUST have a status, either "Aktiv" (active) or "Deaktiviert" (deactivated). New vendors MUST be active.
- **FR-009**: Vendors MUST NOT be deletable, neither in the interface nor through the data interface.

**Managing vendors**

- **FR-010**: Admins MUST be able to add a vendor by entering its name and calculation factor.
- **FR-011**: Admins MUST be able to change the name and calculation factor of any vendor, active or deactivated, under the same rules as when adding.
- **FR-012**: Admins MUST be able to deactivate an active vendor and reactivate a deactivated one; this changes only the status, not the name or factor.
- **FR-013**: The system MUST validate all vendor input in the data interface, independently of the checks in the interface, and MUST refuse invalid input without saving any part of it.
- **FR-014**: When input is refused, the interface MUST show a German message that names the problem (for example missing name, duplicate name, factor below 1,00) at the affected field, and MUST keep the values the Admin entered.
- **FR-015**: After a successful add, change, deactivation or reactivation, the interface MUST show a brief German confirmation and the list MUST reflect the change without a manual reload.
- **FR-016**: The interface MUST accept the factor with either a decimal comma or a decimal point and MUST display it with a decimal comma and two decimal places (for example "2,50").

**Vendor list**

- **FR-017**: The vendor list MUST show each vendor's name, calculation factor and, where deactivated vendors are shown, its status, and offer the edit and deactivate/reactivate actions per vendor.
- **FR-018**: The list MUST be sorted alphabetically by name, ignoring capitalisation.
- **FR-019**: The list MUST provide a toggle "Deaktivierte anzeigen" that is off whenever vendor management is opened. While it is off, only active vendors are listed; while it is on, all vendors are listed, with deactivated ones visibly marked by text or icon, not by colour alone.
- **FR-020**: The list MUST show a German message when no vendors exist, and a different one when vendors exist but all are hidden because they are deactivated.

**General**

- **FR-021**: All text shown to people MUST be in German; names in the data interface and in stored data MUST be in English (for example `Vendor`, `name`, `calculationFactor`, `status`, `Active`, `Inactive`).
- **FR-022**: All vendor screens MUST follow the layout, responsiveness (from 360 px wide) and WCAG 2.1 AA requirements established by the application foundation.

### Key Entities

- **Vendor (Lieferant)**: A business that the shop buys goods from. Attributes: system-assigned identifier, name (unique, ignoring capitalisation), calculation factor (decimal, 1,00–99,99, two decimal places), status (Active or Inactive). Vendors are never deleted. In a later feature, articles will refer to a vendor, and only active vendors may be chosen for new articles; existing articles and stock of a deactivated vendor are unaffected by its status.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: An Admin can add a new vendor, from opening "Lieferanten" to seeing it in the list, in under 30 seconds.
- **SC-002**: 100% of tested attempts to save a duplicate name (including differences only in capitalisation or surrounding spaces), an empty name, or a factor below 1,00 are refused, both through the interface and directly through the data interface.
- **SC-003**: 100% of tested vendor requests by a User or by someone not signed in are refused without returning or changing data.
- **SC-004**: Vendor data entered is still present and unchanged after a reload, a sign-in on another device and a restart of the application, in 100% of tested cases.
- **SC-005**: With 500 vendors recorded, the list opens and the "Deaktivierte anzeigen" toggle takes effect in under 1 second as perceived by the Admin on a typical office or mobile connection.
- **SC-006**: A first-time Admin can find vendor management, deactivate a vendor and bring it back via "Deaktivierte anzeigen" without instruction on their first attempt.
- **SC-007**: An accessibility check of the vendor screens finds zero WCAG 2.1 AA violations, and a review finds zero English user-facing text.

## Assumptions

- This feature introduces the application's first permanent business data storage; the choice of storage is a planning decision.
- The user description first allowed deleting vendors and then withdrew it ("vendors cannot be deleted"). This spec follows the final statement: vendors cannot be deleted, and "removing" an old vendor means deactivating it.
- "Kalkulation" is the German label for the calculation factor. The factor is applied to the net purchase price and the result is the suggested gross sales price, so it already covers VAT and margin; calculating prices is a later feature.
- An upper limit of 99,99 and two decimal places for the factor are sensible defaults to catch typing errors; the description only set the lower limit of 1,0.
- Name uniqueness covers deactivated vendors as well, so a deactivated vendor is reactivated rather than recreated under the same name.
- The number of vendors stays small (well under 500), so the list needs no search, filter (other than the status toggle) or paging in this feature.
- The "Deaktivierte anzeigen" setting is not remembered between visits; it starts off each time vendor management is opened.
- With only a few Admins, simultaneous edits of the same vendor are rare; the later save wins, and no conflict warning is shown.
- No change history or audit trail of vendor changes is kept in this feature.
- Further vendor details (address, contact person, customer number, payment terms) are out of scope and may be added in later features.
- Choosing vendors for articles, and blocking deactivated vendors there, belongs to the later article feature; this feature only records the status.
- No personal data is involved: vendors are businesses, and no contact persons are recorded.
