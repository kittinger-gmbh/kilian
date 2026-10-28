# Feature Specification: Vendor Management (Lieferanten)

**Feature Branch**: `feat/vendor-management`

**Created**: 2026-10-28

**Status**: Draft

**Input**: User description: "I want you to build the first business feature of this application. It's going to be the vendor management. The German word you need to use is Lieferant. For that, you're going to need to add a database. For now, I want the admin interface to be able to edit the vendors, add new ones, remove old ones, and so on. Some requirements about the vendors. So each vendor has to have, obviously, some ID in the background. Then they have a name. They should also have a calculation, which is a factor between the net buying price of an item of that vendor and the suggested gross sales price. So this needs to be a decimal number that has to be at least 1.0. Vendors, there should also be some check that the names are not duplicates. And a vendor can have one of two states. They can be active, which means that new items can be added later on, or they can be disabled, which means that we might still have stock from that vendor, but you're not able to pick that vendor for new articles in the database. So for now, that's just a state. A vendor can be deactivated and reactivated. And for deletion, for now, a vendor can be deleted as well. In the future, no, actually, vendors cannot be deleted. That would be too complex. In the admin interface, there should be some kind of toggle of show or hide disabled, which should hide the disabled vendors by default. And yeah, I think that's it for now. Yeah."

**Amendment (2026-10-28)**: "I want the vendors to be deletable in case, for example, someone creates a vendor by accident. The main condition is a vendor can only be deleted when it does not have any articles associated with it. So the only way to delete an existing vendor that has articles would then in the future, once we have articles, be to delete all of the articles and then the vendor."

## Clarifications

### Session 2026-10-28

- Q: Can vendors be deleted? → A: Yes, so that vendors created by mistake can be removed, but only while no articles are associated with the vendor. A vendor with articles can only be deleted after all of its articles have been deleted. Until articles exist (a later feature), every vendor can be deleted.
- Q: What range and precision should the calculation factor ("Kalkulation") allow? → A: 1,00 to 9,99, with at most two decimal places.
- Q: When two Admins change the same vendor at the same time, what happens to the second save? → A: It is refused with a German message that the vendor was changed in the meantime, and the current values are shown. This is now a project-wide rule for every change to existing data (constitution 1.1.0, "Concurrency").
- Q: Should each vendor record when it was created and last changed, and by whom? → A: Record the full history of every vendor (each creation, change, deactivation, reactivation and deletion, with when, by whom and the old and new values), and show who created and last changed the vendor, and when, while editing it.
- Q: How is the status stored and exchanged? → A: As a yes/no value ("active"); the words "Aktiv" and "Deaktiviert" exist only in the interface.
- Q: Can Users see vendor data? → A: Yes, Users can read vendors (list and single vendor) through the data interface, but not change them and not read their history. There is no vendor screen for Users in this feature.
- Q: Can the full history of a vendor be viewed? → A: Yes. The data interface provides a vendor's history to Admins only, and the edit view shows it in a collapsed section; only "created" and "last changed" are visible by default.
- Q: What does reading a single vendor return about its creation and last change? → A: Always the date and time of both; the name of the Admin only when an Admin makes the request.
- Q: How are several fields changed in one save shown in the history? → A: As one entry (one row) listing all changed fields, not one row per field.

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
6. **Given** two Admins have opened the same vendor for editing, **When** the first saves a change and then the second saves theirs, **Then** the second save is refused with a German message that the vendor was changed in the meantime, the current values are shown, and the first Admin's change is kept.
7. **Given** the vendor "Papierhaus" was created by Anna on 03.11.2026 and last changed by Max on 05.11.2026 at 14:20, **When** an Admin opens it for editing, **Then** they see "Erstellt am 03.11.2026 von Anna" and "Zuletzt geändert am 05.11.2026, 14:20 von Max" (wording may vary; date, time and name must be shown), and the full history is collapsed.
8. **Given** the Admin is editing a vendor that was created, changed twice and deactivated, **When** they expand "Verlauf", **Then** they see all four events, newest first, each with date, time, Admin and the old and new values in German (for example "Kalkulation: 2,50 → 2,80", "Status: Aktiv → Deaktiviert").
9. **Given** an Admin changed both the name and the factor of a vendor in one save, **When** the history is shown, **Then** that save appears as a single row containing both changes (for example "Name: Papierhaus → PapierHaus, Kalkulation: 2,50 → 2,80").

---

### User Story 3 - Deactivate and reactivate vendors, and hide deactivated ones (Priority: P3)

The business stops ordering from a vendor but may still have that vendor's goods in stock. The Admin deactivates the vendor rather than deleting it. Deactivated vendors stay recorded but are hidden from the list by default; a toggle "Deaktivierte anzeigen" shows them again, clearly marked as deactivated. A deactivated vendor can be reactivated at any time.

**Why this priority**: The active/deactivated status matters most once articles exist (only active vendors may be chosen for new articles). Today it keeps the list tidy and records the status in advance.

**Independent Test**: Deactivate a vendor, check that it disappears from the default list, switch on "Deaktivierte anzeigen", check that it is listed and marked as deactivated, reactivate it, and check that it is back in the default list.

**Acceptance Scenarios**:

1. **Given** an active vendor, **When** the Admin deactivates it, **Then** its status becomes "Deaktiviert", it disappears from the list (while deactivated vendors are hidden), and a German confirmation is shown.
2. **Given** the Admin opens "Lieferanten", **When** the list is first shown, **Then** deactivated vendors are hidden and the toggle "Deaktivierte anzeigen" is off.
3. **Given** at least one deactivated vendor, **When** the Admin switches "Deaktivierte anzeigen" on, **Then** deactivated vendors are listed together with active ones and are visibly marked as "Deaktiviert" (not by colour alone).
4. **Given** a deactivated vendor is shown, **When** the Admin reactivates it, **Then** its status becomes "Aktiv" and it remains visible after "Deaktivierte anzeigen" is switched off.
5. **Given** a deactivated vendor, **When** the Admin edits its name or factor, **Then** the change is saved under the same rules as for active vendors, and the vendor stays deactivated.
6. **Given** all vendors are deactivated and deactivated vendors are hidden, **When** the Admin views the list, **Then** they see a German message that only deactivated vendors exist, with a hint to the toggle.

---

### User Story 4 - Delete a vendor created by mistake (Priority: P4)

An Admin created a vendor by accident, for example with a typo or twice under slightly different names. They delete it. Because articles will later refer to vendors, a vendor can only be deleted while no articles are associated with it; a vendor that still has articles must keep existing (it can be deactivated instead). To delete such a vendor, all of its articles have to be deleted first.

**Why this priority**: Mistakes in the vendor list should be correctable, but this is a clean-up action that is needed far less often than adding, editing or deactivating.

**Independent Test**: Add a vendor, delete it after confirming, and check that it is gone from the list (also with "Deaktivierte anzeigen" on) and that its name can be used again. Check that cancelling the confirmation keeps the vendor. Once articles exist, check that a vendor with articles cannot be deleted.

**Acceptance Scenarios**:

1. **Given** a vendor without associated articles (active or deactivated), **When** the Admin chooses "Löschen", **Then** they are asked in German to confirm, naming the vendor and stating that deleting cannot be undone.
2. **Given** the confirmation is shown, **When** the Admin confirms, **Then** the vendor is permanently removed, no longer appears in the list (with or without "Deaktivierte anzeigen"), and a German confirmation is shown.
3. **Given** the confirmation is shown, **When** the Admin cancels, **Then** the vendor stays unchanged.
4. **Given** the vendor "Dekowelt GmbH" was deleted, **When** the Admin adds a new vendor named "Dekowelt GmbH", **Then** it is saved, as the name is free again.
5. **Given** a vendor with at least one associated article (possible once articles exist), **When** the Admin tries to delete it, **Then** it is not deleted and a German message explains that the vendor still has articles, how many, and that it can be deactivated instead, or deleted after all of its articles have been deleted.
6. **Given** a vendor with associated articles, **When** its deletion is requested directly through the data interface, **Then** the request is refused and nothing is deleted.

---

### Edge Cases

- Two vendor names differ only in capitalisation or leading/trailing spaces: they count as the same name and the second is refused. Spaces at the start and end of a name are removed before saving.
- A deactivated vendor has the name that a new vendor should get: the new vendor is refused; the Admin can reactivate the existing vendor instead.
- The factor is entered with a comma ("2,5") or a point ("2.5"): both are accepted as 2,50. The factor is displayed with a decimal comma and two decimal places.
- The factor has more than two decimal places ("2,555"), is exactly 1,0 or 9,99, is 10 or more (for example "25" typed instead of "2,5"), or is not a number ("abc"): exactly 1,0 and 9,99 are accepted; the others are refused with a German message.
- Two Admins edit the same vendor at the same time: the first save succeeds; the second is refused with a German message that the vendor was changed in the meantime, and the current values are shown so the Admin can re-apply their change. The duplicate-name and factor rules are still enforced for every save, so two vendors can never end up with the same name, even when added at the same moment.
- An Admin deactivates, reactivates or deletes a vendor from a list that is out of date because someone else changed that vendor since: the action is refused with the same "changed in the meantime" message, and the list is refreshed.
- A vendor is deleted while another Admin is editing it: the other Admin's save is refused with a German message that the vendor no longer exists, and the list is refreshed.
- A vendor is deleted at the moment an article is being assigned to it (once articles exist): either the article is assigned and the deletion is refused, or the vendor is deleted and the article cannot be assigned to it; an article never ends up referring to a deleted vendor.
- A vendor that was already deleted is deleted again (for example, from an outdated list on a second device): the Admin sees a German message that the vendor no longer exists, and the list is refreshed.
- A User (not Admin) opens the address of "Lieferanten" directly: they see "Kein Zugriff". Through the data interface they can read vendors, but every change, deactivation, reactivation, deletion or history request is refused as forbidden and nothing is returned or changed.
- The history of a deleted vendor is requested through the data interface by an Admin: it is returned, because history entries outlive the vendor.
- The connection is lost while saving: the Admin sees a German, non-technical error message, the entered values stay in the form, and they can try again.
- A very long vendor name: names longer than 100 characters are refused with a German message; long names in the list do not break the layout on phones.
- The vendor list is used on a phone (360 px wide): name, factor, status and actions remain usable without horizontal page scrolling.

## Requirements *(mandatory)*

### Functional Requirements

**Access**

- **FR-001**: The "Admin" section's sidebar MUST offer "Lieferanten", which opens vendor management with its own address (bookmarkable, reloadable, reachable with back/forward).
- **FR-002**: Vendor management (the "Lieferanten" screen and every change) MUST be available to Admins only. Users MUST be able to read vendors (all vendors and a single vendor) through the data interface, but there is no vendor screen for Users in this feature; the data interface MUST refuse every other vendor request from a User, including reading the history.

**Vendor data**

- **FR-003**: The system MUST store vendors permanently, so they survive reloads, sign-outs, restarts and updates of the application.
- **FR-004**: Every vendor MUST have a unique, system-assigned identifier that never changes and is never reused. The identifier is not shown to or entered by people.
- **FR-005**: Every vendor MUST have a name: required, 1 to 100 characters after removing leading and trailing spaces.
- **FR-006**: Vendor names MUST be unique across all vendors, active and deactivated. Names that differ only in capitalisation or leading/trailing spaces MUST count as the same name. The system MUST enforce this on every save, including simultaneous saves.
- **FR-007**: Every vendor MUST have a calculation factor ("Kalkulation"): the factor by which the net purchase price of an item from this vendor is multiplied to give the suggested gross sales price. It MUST be a decimal number from 1,00 to 9,99 with at most two decimal places.
- **FR-008**: Every vendor MUST be either active or deactivated, stored and exchanged as a yes/no value; the interface shows it as "Aktiv" or "Deaktiviert". New vendors MUST be active.
- **FR-009**: A vendor MUST be deletable only while no articles are associated with it. The system MUST check this at the moment of deletion, in the data interface, and MUST refuse the deletion otherwise; there is no way to delete a vendor together with its articles.

**Managing vendors**

- **FR-010**: Admins MUST be able to add a vendor by entering its name and calculation factor.
- **FR-011**: Admins MUST be able to change the name and calculation factor of any vendor, active or deactivated, under the same rules as when adding.
- **FR-012**: Admins MUST be able to deactivate an active vendor and reactivate a deactivated one; this changes only the status, not the name or factor.
- **FR-012a**: Admins MUST be able to delete a vendor, active or deactivated, that has no associated articles. The interface MUST ask for confirmation first, naming the vendor and stating that deleting cannot be undone. Deletion is permanent; afterwards the vendor's name is free to be used again, while its identifier is never reused (FR-004).
- **FR-012b**: When a deletion is refused because the vendor has articles, the interface MUST show a German message stating the number of associated articles and pointing to deactivation as the alternative.
- **FR-012c**: Every change, deactivation, reactivation or deletion MUST apply only to the vendor as the Admin last saw it. If the vendor was changed by someone else in the meantime, the system MUST refuse the action without changing anything, and the interface MUST show a German message that the vendor was changed in the meantime together with its current values.
- **FR-012d**: The system MUST record exactly one history entry for every successful creation, change, deactivation, reactivation and deletion of a vendor, stating what happened, when (date and time), by whom (the signed-in Admin), and the old and new values of every changed attribute. History entries MUST NOT be changeable or deletable by anyone through the application, and MUST be kept when the vendor itself is deleted. Refused actions do not create entries.
- **FR-012e**: While editing a vendor, the interface MUST show when and by whom the vendor was created and when and by whom it was last changed. It MUST also offer the vendor's full history in a section that is collapsed by default, listing every entry newest first with date, time, Admin, the kind of event and the old and new values in German. All attributes changed by one action MUST be shown together in that action's single row.
- **FR-012g**: Reading a single vendor through the data interface MUST always return the date and time it was created and last changed; the name of the Admin who did so MUST be included only when the request is made by an Admin.
- **FR-012f**: The data interface MUST provide the history of a vendor, including a deleted one, to Admins only.
- **FR-013**: The system MUST validate all vendor input in the data interface, independently of the checks in the interface, and MUST refuse invalid input without saving any part of it.
- **FR-014**: When input is refused, the interface MUST show a German message that names the problem (for example missing name, duplicate name, factor below 1,00) at the affected field, and MUST keep the values the Admin entered.
- **FR-015**: After a successful add, change, deactivation, reactivation or deletion, the interface MUST show a brief German confirmation and the list MUST reflect the change without a manual reload.
- **FR-016**: The interface MUST accept the factor with either a decimal comma or a decimal point and MUST display it with a decimal comma and two decimal places (for example "2,50").

**Vendor list**

- **FR-017**: The vendor list MUST show each vendor's name, calculation factor and, where deactivated vendors are shown, its status, and offer the edit, deactivate/reactivate and delete actions per vendor.
- **FR-018**: The list MUST be sorted alphabetically by name, ignoring capitalisation.
- **FR-019**: The list MUST provide a toggle "Deaktivierte anzeigen" that is off whenever vendor management is opened. While it is off, only active vendors are listed; while it is on, all vendors are listed, with deactivated ones visibly marked by text or icon, not by colour alone.
- **FR-020**: The list MUST show a German message when no vendors exist, and a different one when vendors exist but all are hidden because they are deactivated.

**General**

- **FR-021**: All text shown to people MUST be in German; names in the data interface and in stored data MUST be in English (for example `Vendor`, `name`, `calculationFactor`, `isActive`).
- **FR-022**: All vendor screens MUST follow the layout, responsiveness (from 360 px wide) and WCAG 2.1 AA requirements established by the application foundation.

### Key Entities

- **Vendor (Lieferant)**: A business that the shop buys goods from. Attributes: system-assigned identifier, name (unique, ignoring capitalisation), calculation factor (decimal, 1,00–9,99, two decimal places), active (yes/no). A vendor can be deleted only while no articles are associated with it. In a later feature, articles will refer to a vendor, and only active vendors may be chosen for new articles; existing articles and stock of a deactivated vendor are unaffected by its status.
- **Vendor history entry**: One recorded event in a vendor's life: the vendor it belongs to, the kind of event (created, changed, deactivated, reactivated, deleted), date and time, the Admin who did it (stable identifier and display name at that time), and the old and new values of each changed attribute. Entries are only ever added, never changed, and outlive the vendor's deletion. A vendor's "created" and "last changed" information is derived from its entries.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: An Admin can add a new vendor, from opening "Lieferanten" to seeing it in the list, in under 30 seconds.
- **SC-002**: 100% of tested attempts to save a duplicate name (including differences only in capitalisation or surrounding spaces), an empty name, or a factor below 1,00 are refused, both through the interface and directly through the data interface.
- **SC-002a**: An Admin can delete a vendor created by mistake, including confirmation, in under 15 seconds; 100% of tested deletions of a vendor with associated articles are refused (verifiable once articles exist).
- **SC-002b**: 100% of tested successful vendor actions (create, change, deactivate, reactivate, delete) produce exactly one history entry with correct time, Admin and old/new values, and 100% of refused actions produce none.
- **SC-003**: 100% of tested vendor requests by someone not signed in, and 100% of tested change and history requests by a User, are refused without returning or changing data; 100% of tested vendor read requests by a User succeed.
- **SC-004**: Vendor data entered is still present and unchanged after a reload, a sign-in on another device and a restart of the application, in 100% of tested cases.
- **SC-005**: With 500 vendors recorded, the list opens and the "Deaktivierte anzeigen" toggle takes effect in under 1 second as perceived by the Admin on a typical office or mobile connection.
- **SC-006**: A first-time Admin can find vendor management, deactivate a vendor and bring it back via "Deaktivierte anzeigen" without instruction on their first attempt.
- **SC-007**: An accessibility check of the vendor screens finds zero WCAG 2.1 AA violations, and a review finds zero English user-facing text.

## Assumptions

- This feature introduces the application's first permanent business data storage; the choice of storage is a planning decision.
- Deletion is meant for correcting mistakes; vendors the business has stopped working with are deactivated, not deleted. The amendment of 2026-10-28 replaces the original "vendors cannot be deleted".
- Articles do not exist yet, so in this feature every vendor counts as having no associated articles and can be deleted. The rule that vendors with articles cannot be deleted MUST be built into the article feature; this spec only defines the behaviour.
- A deleted vendor is removed from the vendor list and cannot be restored; only its history entries remain. No recycle bin or undo is provided, which is why deleting needs a confirmation.
- "Kalkulation" is the German label for the calculation factor. The factor is applied to the net purchase price and the result is the suggested gross sales price, so it already covers VAT and margin; calculating prices is a later feature.
- Name uniqueness covers deactivated vendors as well, so a deactivated vendor is reactivated rather than recreated under the same name.
- The number of vendors stays small (well under 500), so the list needs no search, filter (other than the status toggle) or paging in this feature.
- The "Deaktivierte anzeigen" setting is not remembered between visits; it starts off each time vendor management is opened.
- A vendor's history is short (a few dozen entries at most), so it is shown in full without paging. A separate history screen across all vendors is out of scope.
- A screen for Users to look up vendors is a later feature; for now Users read vendors only through the data interface (for later features such as articles).
- Recording the Admin in the history stores an employee identifier and display name, which is personal data. Its purpose is traceability of business data; it is kept as long as the business keeps its vendor records. Handling of history entries when an employee leaves (for example, anonymisation) is left for a later feature.
- Further vendor details (address, contact person, customer number, payment terms) are out of scope and may be added in later features.
- Choosing vendors for articles, and blocking deactivated vendors there, belongs to the later article feature; this feature only records the status.
- Vendors themselves hold no personal data: they are businesses, and no contact persons are recorded. The only personal data in this feature is the Admin recorded in the history (see above).
