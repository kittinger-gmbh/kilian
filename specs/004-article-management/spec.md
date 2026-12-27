# Feature Specification: Article Management (Artikelverwaltung)

**Feature Branch**: `claude/article-specification-db4bfc`

**Created**: 2026-10-31

**Status**: Draft

**Amended by 005 (2026-11-01)**: The system-assigned article number is removed from the interface and the data interface (the database column stays for one release); articles gain the optional "Herstellerartikelnummer" (manufacturer number, unique per vendor); the article list gets the column "Hersteller-Nr."; the advanced search gets the criterion "Herstellerartikelnummer"; the details page is arranged in labelled groups with a collapsible "Verlauf" (and, from feature 005, "Lagerbewegungen"); an article with stock cannot be deactivated. See [005's change plan](../005-stockkeeping/change-plan.md), C2, C3, C8 and C10. Statements below are replaced in place.

**Input**: User description: "I now want to specify articles. An article has several properties: internal ID, name, vendor, category, net buying price, gross selling price, status, EANs. Additionally, the usual history stuff. Articles are managed in the "Artikelverwaltung" view of KILIAN and can be created and updated by regular users. Articles can be active or inactive - for now, that is only display logic. It will matter once more features are added down the line. For the UI, keep the design paradigms from the admin section. The "Artikelverwaltung" view should be one big table that displays the name, vendor, category, gross selling price and has quick filters for each column (up top). Additionally, a search box should be provided that can search in name and EAN. A total count of articles and the numbers of articles shown after filtering needs to be present. Since there might be thousands of articles, there needs to be some sort of pagination. When adding articles, EANs need to be checked for proper formatting and correct checksums. An article can have zero, one, or multiple EANs. An EAN can only be assigned to one article at a time. There must be the option to add a custom EAN, those are in the 2199999... range. An article can only carry one custom EAN (but might have additional vendor EANs). EANs will become important down the line when selling goods comes into play so lookup by EAN is a key function that needs to be quick to do. When an article is created, the vendor and category need to be selected upfront. Then, the user should provide the net buying price from which a suggested gross sales price is calculated, based on the vendor's calculation factor. The calculated price is then rounded to the nearest 10 cents to avoid weird prices. In the category and vendor views, the tables need to be updated to display the total number of active articles associated. In the left sidebar on the article management pane, there should be the article list, the "new article" form and the advanced search function selectable. The advanced search is a search form that allows lookups by any combination of name (or words contained in the name), vendor, category, selling price (range), buying price (range), ean (or partial ean with support for missing digits), active/inactive state. The result should be displayed as a table with a result count."

## Clarifications

### Session 2026-10-31

- Q: Can articles be deleted, and by whom? → A: Admins only. Users can deactivate articles but not delete them; an Admin deletes articles (for example to clear a vendor or category before deleting it), after a confirmation, and the history is kept.
- Q: Which range do custom EANs use? → A: 2100000 (13 digits: 2100000, five further digits, check digit), replacing the 2199999 range named in the input.

### Amended by 005 (2026-11-01)

- Q: Does an article keep the system-assigned article number ("internal ID" of the input)? → A: No. It is removed from every screen and the data interface; lists sort by name, then by id. The optional manufacturer number ("Herstellerartikelnummer", any characters, at most 50) replaces it as a human-readable identifier.
- Q: May an article with stock be deactivated? → A: No (feature 005, FR-044).

### Amended by 007 (2026-11-07)

- Q: Does an article carry a valuation? → A: Yes, optionally: "Bewertung" (euro, 0,00 to 99.999,99; empty = none) in the article form after "VK brutto" (hint "Wird bei der Inventur statt EK netto verwendet."), shown in the "Preise" group ("–" when none) and in the history as "Bewertung". An inventory count uses it instead of EK netto as the default value of its entries (`Valuation`, data-model).
- Q: How is the valuation changed from a count? → A: "Bewertung merken" in the inventory count stores the adjusted valuation on the article (requires `articles.edit`) and revalues the article's entries in open inventory runs; the article form and the reopening of a run revalue the same way.
- Q: May an article with count entries be deleted? → A: No. An article that an inventory run counts (an entry in any run, open, closed or booked) is refused with `hasInventoryEntries {count}` (409, the count of entries), like `hasStockMovements` for finalized movements (feature 007, T083). The UI message for this refusal is still to be added.

## User Scenarios & Testing _(mandatory)_

Articles are the goods the business buys from a vendor and sells. Each article belongs to exactly one vendor and one leaf category (feature 003) and is maintained in the "Artikelverwaltung" section, which this feature opens to both roles (Admin and User). The screens follow the admin section's paradigms (design guidelines): a toolbar above a banded table, icon row actions, a details page per record with created/last-changed and history, confirmations before status changes, and messages in the status bar at the bottom of the screen. The sidebar of "Artikelverwaltung" offers three entries: "Artikelliste", "Neuer Artikel" and "Erweiterte Suche".

### User Story 1 - Create an article with a suggested selling price (Priority: P1)

A User receives new goods from a vendor and records them. In "Artikelverwaltung" they choose "Neuer Artikel". The form first asks for the vendor and the category, then for the name and the net buying price. As soon as a buying price is entered, the system suggests a gross selling price: buying price × the vendor's calculation factor, rounded to the nearest 10 cents. The User accepts the suggestion or overrides it, optionally adds EANs, and saves. The new article is active.

**Why this priority**: Without articles there is nothing to list, search or sell later. Creating an article, including the price suggestion, is the smallest slice that delivers value on its own.

**Independent Test**: With an active vendor "Dekowelt" (factor 2,50) and an active leaf category "Kerzen", sign in as a User, open "Neuer Artikel", choose both, enter the name "Stumpenkerze rot" and the buying price "3,98", check the suggested selling price is 10,00 (3,98 × 2,50 = 9,95, rounded to the nearest 10 cents), save, and check the article's details page shows all values.

**Acceptance Scenarios**:

1. **Given** a signed-in User, **When** they open "Artikelverwaltung", **Then** the sidebar offers "Artikelliste", "Neuer Artikel" and "Erweiterte Suche", and "Neuer Artikel" opens the article form.
2. **Given** the article form, **When** it opens, **Then** vendor and category are the first fields; the vendor list offers only active vendors and the category list offers only active leaf categories (shown with their display name, for example "Weihnachten | Kerzen"), and the price fields stay unavailable until a vendor is chosen.
3. **Given** the vendor "Dekowelt" with factor 2,50 is chosen, **When** the User enters the buying price "3,96", **Then** the selling price is pre-filled with the suggestion 9,90 (3,96 × 2,50 = 9,90); for "3,98" it is 10,00 (9,95 rounded to the nearest 10 cents, halves rounded up); for "1,23" it is 3,10 (3,075 → 3,10).
4. **Given** the selling price was pre-filled with a suggestion, **When** the User changes the buying price again before editing the selling price themselves, **Then** the suggestion follows the new buying price; **When** the User has typed their own selling price (for example "9,95"), **Then** later changes of the buying price no longer overwrite it, and the current suggestion stays visible next to the field with an action to take it over.
5. **Given** a completed form, **When** the User saves, **Then** the article is stored as active, a German confirmation naming the article is shown, and the form is cleared for the next article with vendor and category kept.
6. **Given** the form, **When** the User leaves the name empty, enters no vendor or category, enters a buying or selling price that is not a positive amount with at most two decimal places, **Then** nothing is saved and a German message at each affected field explains the problem; the entered values are kept.
7. **Given** the vendor was deactivated (or the category deactivated or given subcategories) by an Admin while the User filled in the form, **When** the User saves, **Then** the article is not saved and a German message says that the vendor (category) can no longer be chosen.
8. **Given** the vendor's factor is changed by an Admin after an article was created, **When** anyone looks at the article, **Then** its selling price is unchanged; the factor only affects suggestions.
9. **Given** the article form, **When** it is opened, **Then** the optional field "Herstellerartikelnummer" follows the name (any characters, leading and trailing spaces removed, at most 50; empty means none). **Given** the same manufacturer number (ignoring capitalisation) is already carried by another article of the same vendor, **When** the User saves, **Then** nothing is saved and the German message "Die Herstellerartikelnummer ist beim Artikel „{name}“ bereits vergeben." is shown at the field; the same number at another vendor is accepted, and changing the vendor re-checks the number at the new vendor.

---

### User Story 2 - Assign EANs to an article (Priority: P2)

Most goods carry a vendor barcode (EAN). While creating or editing an article, the User enters or scans one or more EANs. Each is checked for format and check digit, and for whether another article already carries it. For goods without a barcode, the User asks the system for a custom EAN from the business's own range (beginning with 2100000), which can later be printed on a label. An article can have at most one custom EAN in addition to any number of vendor EANs.

**Why this priority**: EANs are the key for selling later (lookup by scanning). They are useful as soon as articles exist, but an article without EANs is still valid, so this comes after Story 1.

**Independent Test**: Create an article and add the valid EAN "4006381333931"; try "4006381333932" (wrong check digit), "12345" (wrong length) and the first EAN again on a second article, and check each is refused; generate a custom EAN, check it starts with 2100000 and has a valid check digit, and check a second custom EAN is refused.

**Acceptance Scenarios**:

1. **Given** the article form, **When** the User enters a 13-digit EAN with a correct check digit (for example "4006381333931") or an 8-digit EAN-8 with a correct check digit (for example "96385074"), **Then** it is added to the article's EAN list.
2. **Given** the article form, **When** the User enters a 12-digit UPC-A code with a correct check digit, **Then** it is accepted and stored as the equivalent EAN-13 with a leading zero.
3. **Given** the article form, **When** the User enters an EAN with a wrong check digit, a length other than 8, 12 or 13 digits, or characters other than digits (spaces and hyphens around groups of digits are removed first), **Then** it is not added and a German message explains whether the format or the check digit is wrong.
4. **Given** the EAN "4006381333931" belongs to the article "Stumpenkerze rot", **When** the User adds the same EAN to another article (or the same article twice), **Then** it is refused with a German message naming the article that already carries it (as a link).
5. **Given** an article without a custom EAN, **When** the User chooses "Eigene EAN erzeugen", **Then** the system assigns the next free number of the custom range: 13 digits, beginning with 2100000, followed by five digits and a valid check digit; it is marked as custom ("Eigene EAN") wherever EANs are shown.
6. **Given** an article that already has a custom EAN, **When** the User tries to add another one (generated or typed in the custom range), **Then** it is refused with a German message that an article can carry only one custom EAN; vendor EANs can still be added.
7. **Given** an article with EANs, **When** the User removes one and saves, **Then** the EAN is no longer assigned and can be assigned to another article; a removed custom EAN is not handed out again by "Eigene EAN erzeugen".
8. **Given** two Users save different articles with the same new EAN at the same moment, **When** both saves arrive, **Then** exactly one succeeds and the other is refused with the "already assigned" message.

---

### User Story 3 - Browse, filter and search the article list (Priority: P3)

A User opens "Artikelliste" to find articles. The list is one large table with the columns name, manufacturer number, vendor, category and selling price. Above the table, a toolbar holds a search field (searching name and EAN), a quick filter for each column, and the "Deaktivierte anzeigen" switch. The User always sees how many articles exist in total and how many match the current filters. Because there may be thousands of articles, the table is split into pages.

**Why this priority**: Once more than a handful of articles exist, finding one is the most frequent task. It depends on Story 1 for data.

**Independent Test**: With 120 articles from two vendors and three categories (some deactivated), open "Artikelliste", check the total count and the first page of 50, page forward, filter by vendor, category, name and price range, search by part of the name and by an EAN, switch on "Deaktivierte anzeigen", and check counts and rows after each step.

**Acceptance Scenarios**:

1. **Given** articles exist, **When** the User opens "Artikelliste", **Then** they see a table with the columns "Name", "Hersteller-Nr.", "Lieferant", "Kategorie", "VK brutto" and "Aktionen", sorted by name (ignoring capitalisation), 50 rows per page, deactivated articles hidden, and a count line such as "38 von 120 Artikeln" (matching articles of all pages, out of all articles).
2. **Given** the list, **When** the User types into the search field, **Then** the list shows articles whose name contains the text (ignoring capitalisation) or one of whose EANs contains the entered digits; the count line and the page count update and the list returns to page 1.
3. **Given** the list, **When** the User sets the quick filters (name text, vendor, category, selling price from/to), **Then** only articles matching all set filters and the search are shown; choosing a parent category in the category filter includes all of its subcategories; the vendor and category filters also offer deactivated vendors and categories (marked as such) so existing articles can be found.
4. **Given** filters are set, **When** the User chooses "Filter zurücksetzen", **Then** all filters and the search are cleared and the full list (deactivated hidden) is shown.
5. **Given** the switch "Deaktivierte anzeigen" is off, **When** the User switches it on, **Then** deactivated articles are included, each with the text badge "Deaktiviert" next to the name.
6. **Given** more than 50 matching articles, **When** the User uses the page navigation (previous, next, page number), **Then** the next rows are shown and the position ("Seite 2 von 3") is visible and announced.
7. **Given** a page with filters set, **When** the User opens an article and returns with "Zurück" or the browser's back button, or reloads, **Then** the same filters, search and page are shown again.
8. **Given** no article matches, **When** the filters are applied, **Then** a German message says that no articles match and offers to reset the filters; if no articles exist at all, a German message says so and links to "Neuer Artikel".
9. **Given** the list on a phone (360 px wide), **When** it is used, **Then** rows become cards, the filters are reachable without horizontal scrolling, and the count line and page navigation stay visible.

---

### User Story 4 - View, edit, deactivate, reactivate and delete an article (Priority: P4)

Prices change and mistakes happen. From the list (name link or edit action) the User opens an article's details page, which shows all its values, its EANs, when and by whom it was created and last changed, and its full history. From there, or from the list row, they edit the article with the same form as for creation, or deactivate it when it is no longer carried (and reactivate it later).

**Why this priority**: Correcting and retiring articles is needed soon after creation, but less often than creating and finding them.

**Independent Test**: Open an article from the list, check its details and history, change name, buying price and selling price in one save, remove an EAN, deactivate and reactivate it, and check that the history shows one entry per action with the changed fields.

**Acceptance Scenarios**:

1. **Given** the list, **When** the User clicks an article's name, **Then** its details page opens with the name as title (with "Deaktiviert" as text badge when deactivated) and its data in labelled groups in a responsive grid (one column on phones, two from 768 px, three from 1200 px): "Artikel" (Lieferant, Herstellerartikelnummer, Kategorie, Status; vendor and category as links where the User may open them, otherwise as text), "Preise" (buying price "EK netto", selling price "VK brutto") and "EANs" (custom one marked); then created and last changed (date, time, by whom) and the history ("Verlauf"), newest first, in a collapsible section that is collapsed when the page opens (feature 005 adds "Bestand" and the collapsible "Lagerbewegungen" below the groups).
2. **Given** an article, **When** the User chooses "Bearbeiten" (list row or details page), **Then** the article form opens with the current values; saving applies the same rules as creating and shows a German confirmation.
3. **Given** the User changes the buying price while editing, **When** the vendor's factor gives a different suggestion, **Then** the selling price is not changed automatically; the suggestion is shown next to the field with an action to take it over.
4. **Given** an article whose vendor or category has since been deactivated, **When** the User edits other fields and saves, **Then** the save succeeds and the vendor/category stay; **When** the User picks a different vendor or category, **Then** only active vendors and active leaf categories are offered.
5. **Given** an active article, **When** the User chooses "Deaktivieren" and confirms, **Then** it is deactivated, hidden from the list while the switch is off, and a German confirmation is shown; "Reaktivieren" works the same way in reverse; cancelling changes nothing. **Given** the article's total stock (feature 005) is not 0, **When** the User tries to deactivate it, **Then** it is refused with "„{name}“ hat noch Bestand ({n}) und kann nicht deaktiviert werden."; reactivating and editing are unaffected.
6. **Given** an article changed in three fields in one save, **When** the history is viewed, **Then** it shows one entry with one line per changed field (for example "VK brutto: 9,90 → 10,50"); EANs added or removed appear as their own lines ("EAN hinzugefügt: 4006381333931").
7. **Given** two Users edit the same article at the same time, **When** the second saves, **Then** the save is refused with a German message that the article was changed in the meantime, and the current values are shown.
8. **Given** a signed-in Admin, **When** they choose "Löschen" for an article (list row or details page), **Then** they are asked to confirm, naming the article and stating that deleting cannot be undone; after confirming, the article is gone from list and search, its EANs can be assigned to other articles, and a German confirmation is shown; cancelling changes nothing.
9. **Given** a signed-in User, **When** they view the list or a details page, **Then** no delete action is offered, and a deletion requested directly through the data interface is refused as forbidden.

---

### User Story 5 - Advanced search (Priority: P5)

Sometimes the quick filters are not enough, for example to find "all candles from Dekowelt with a buying price between 2 and 5 euros", or an article from a partly unreadable barcode. In "Erweiterte Suche" the User fills in any combination of criteria and gets a result table with a result count.

**Why this priority**: It refines finding articles beyond Story 3 and is needed less often.

**Independent Test**: With varied articles, search by two words of a name in reverse order, by vendor and buying price range, by category and status "Deaktiviert", and by the EAN pattern "400638?33393?", and check the results and the count each time.

**Acceptance Scenarios**:

1. **Given** "Erweiterte Suche", **When** it opens, **Then** it shows a form with: name words, manufacturer number, vendor, category, selling price from/to, buying price from/to, EAN (complete or partial), and status ("Alle", "Aktiv", "Deaktiviert"; default "Alle"); every field is optional.
2. **Given** the name words "rot kerze", **When** the User searches, **Then** articles whose name contains both words in any order and position, ignoring capitalisation, are found (for example "Stumpenkerze rot").
3. **Given** price ranges, **When** the User enters only "von", only "bis" or both, **Then** the range is open on the other side and both ends are included; a "von" greater than "bis" is refused with a German message.
3a. **Given** the field "Herstellerartikelnummer", **When** the User enters text, **Then** articles whose manufacturer number contains it (ignoring capitalisation) are found, combined with the other criteria.
4. **Given** the EAN field, **When** the User enters digits with "?" for each unknown digit (for example "400638?33393?"), **Then** articles with an EAN that contains this pattern are found, each "?" standing for exactly one digit; a partial EAN without "?" ("333931") finds every EAN containing those digits.
5. **Given** criteria are entered, **When** the User searches, **Then** a result table (columns name, manufacturer number, vendor, category, buying price, selling price, status) with a count ("17 Artikel gefunden") is shown below the form, paged like the list; the criteria stay in the form and in the address, so the search can be refined, repeated after going back, or bookmarked.
6. **Given** no criteria are entered, **When** the User searches, **Then** all articles are shown (with the count).

---

### User Story 6 - Active article counts for vendors and categories (Priority: P6)

An Admin looking after vendors and categories wants to see how many active articles each one has, for example before deactivating a vendor.

**Why this priority**: It is a small extension of existing admin screens and only meaningful once articles exist.

**Independent Test**: With articles assigned (some deactivated), open "Lieferanten" and "Kategorien" and check the "Aktive Artikel" column for each row; deactivate an article and check the count drops.

**Acceptance Scenarios**:

1. **Given** the vendor "Dekowelt" has 12 active and 3 deactivated articles, **When** an Admin opens "Lieferanten", **Then** the row shows "12" in the column "Aktive Artikel" (and the vendor's details page shows the same number).
2. **Given** the leaf category "Weihnachten | Kerzen" has 5 active articles and "Weihnachten | Kugeln" has 7, **When** an Admin opens "Kategorien", **Then** "Kerzen" shows 5, "Kugeln" 7, and the parent "Weihnachten" shows 12 (the sum of its subcategories).
3. **Given** a vendor or category with articles (active or deactivated), **When** an Admin tries to delete it, **Then** the deletion is refused with the existing German message stating how many articles it still has (rules of features 002 and 003, now enforced).

### Edge Cases

- A price is entered with a comma ("3,98") or a point ("3.98"): both are accepted; amounts are displayed in German format with two decimals and the euro sign ("9,90 €").
- The buying price times the factor is exactly on a 5-cent boundary (for example 9,95): it is rounded up to 10,00. A very small buying price gives a suggestion of at least 0,10.
- The suggestion would exceed the highest allowed selling price: the suggestion is capped and the User is told, and must enter a valid price.
- The selling price is lower than the buying price: allowed (for example clearance), but a German hint at the field points it out before saving.
- An EAN is scanned into the search field or the EAN field: the scanner's trailing Enter does not submit an incomplete form; in the EAN field it adds the EAN.
- An EAN in the custom range (2100000…) is typed in by hand: it is treated as a custom EAN (counted against the limit of one) and accepted if valid and free.
- The custom range is exhausted (all 100.000 numbers handed out): "Eigene EAN erzeugen" is refused with a German message.
- A vendor or category is deactivated: existing articles keep it and remain listed; the article form shows the deactivated vendor/category with a "Deaktiviert" note while editing.
- A category gains subcategories while articles are assigned to it: impossible, since feature 003 refuses adding subcategories beneath a leaf category with articles.
- Two articles may have the same name (for example from different vendors): allowed; vendor and category tell them apart in the list.
- The article was deactivated or changed by someone else while it is open: saving or changing the status is refused with the "changed in the meantime" message and the current state is shown.
- An article address is opened for an article that does not exist: a German "not found" message with the back link.
- Filters or search in the address are invalid (for example letters as a price, a deleted vendor): invalid parts are ignored and the list is shown without them.
- A person without a role opens "Artikelverwaltung": they see the existing "not enabled" message (feature 001).

## Requirements _(mandatory)_

### Functional Requirements

**Access**

- **FR-001**: "Artikelverwaltung" MUST be available to both roles, Admin and User. Both MUST be able to list, search, view (including created/last changed with names and the history), create, edit, deactivate and reactivate articles (deleting is for Admins only, FR-003); this supersedes feature 001's rule that the section is for Admins only.
- **FR-002**: The sidebar of "Artikelverwaltung" MUST offer the entries "Artikelliste", "Neuer Artikel" and "Erweiterte Suche", each with its own address; opening the section without a sub-address shows "Artikelliste". On phones they appear as sub-entries in the menu (design guidelines 3c).
- **FR-003**: Only Admins MUST be able to delete an article (active or deactivated); Users MUST NOT be offered the delete action, and the data interface MUST refuse a deletion requested by a User. The interface MUST ask for confirmation first, naming the article and stating that deleting cannot be undone. Deletion is permanent: the article's EANs become free for other articles (a deleted custom EAN is still never handed out again, FR-018), and its history is kept. This is the way to clear a vendor or category of articles before deleting it (features 002 and 003).

**Article data**

- **FR-004**: An article MUST NOT show a system-assigned article number anywhere (amended by 005; the database keeps the column for one release, never read or written). An article MAY have a manufacturer number ("Herstellerartikelnummer"): any characters, leading and trailing spaces removed, at most 50 characters; empty means none. When set it MUST be unique per vendor, ignoring capitalisation, enforced at the moment of saving even for simultaneous saves; a refusal names the article that holds it. Changing the vendor re-checks it at the new vendor. It is shown and edited in the form (after the name), on the details page, in the list ("Hersteller-Nr."), in the advanced search (criterion and result column) and in the history ("Herstellerartikelnummer").
- **FR-005**: Every article MUST have a name of 1 to 200 characters (leading and trailing spaces removed). Names need not be unique.
- **FR-006** *(amended by 017: a commission article's category is an active subcategory of "Kommissionsware", and the category cannot be changed between commission and normal goods, FR-008)*: Every article MUST be assigned to exactly one vendor and exactly one category. When creating, and when changing either, only active vendors and active leaf categories (feature 003, FR-019) MUST be offered and accepted; an unchanged assignment to a since-deactivated vendor or category MUST be kept on save.
- **FR-007** *(amended by 017: both prices are optional for a commission article, FR-007 of 017; they stay required for all other articles)*: Every article MUST have a net buying price ("EK netto") and a gross selling price ("VK brutto") in euros, each greater than 0 and at most 99.999,99, with at most two decimal places.
- **FR-008**: Every article MUST have a status, active or deactivated. A new article is active. In this feature the status only affects display (list default, badges, counts), with one exception from feature 005: an article whose total stock is not 0 MUST NOT be deactivated (refused with the stock named, checked in the same transaction).
- **FR-009**: The system MUST record when and by whom each article was created and last changed, and exactly one history entry for every successful creation, change, deactivation, reactivation and deletion, stating what happened, when, by whom, and the old and new values of every changed attribute (including EANs added and removed). History entries MUST NOT be changeable through the application and MUST be kept when the article is deleted. Refused actions create no entries.
- **FR-010**: Every change of an existing article MUST use the optimistic concurrency rule of the constitution; a stale change is refused with the German "changed in the meantime" message and the current state is shown.

**Price suggestion**

- **FR-011**: When a vendor is chosen and a buying price entered, the form MUST show a suggested selling price: buying price × the vendor's calculation factor, rounded to the nearest 0,10 € (amounts exactly halfway rounded up), at least 0,10 €.
- **FR-012** *(amended by 017: no suggestion is filled in for a commission article, FR-009 of 017)*: While creating, the selling price MUST be pre-filled with the suggestion and follow changes of the buying price or vendor until the User edits the selling price themselves. While editing an existing article, the selling price MUST NOT change automatically. In both cases the current suggestion MUST be visible next to the selling price with an action to take it over.
- **FR-013**: The selling price MUST be freely editable within FR-007 (not limited to multiples of 0,10 €). A selling price below the buying price MUST be accepted, with a German hint shown before saving.
- **FR-014**: Changing a vendor's calculation factor MUST NOT change the prices of existing articles.

**EANs**

- **FR-015**: An article MUST be able to carry zero, one or more EANs. Accepted input: EAN-13 (13 digits), EAN-8 (8 digits) and UPC-A (12 digits, stored as EAN-13 with a leading 0), each with a correct check digit (GS1 modulo-10). Spaces and hyphens are removed before checking; anything else is refused with a German message that distinguishes wrong format from wrong check digit.
- **FR-016**: An EAN MUST be assigned to at most one article at any time, enforced at the moment of saving, even for simultaneous saves. A refusal MUST name the article that carries the EAN.
- **FR-017**: EANs from 2100000000000 to 2100000999999 (13 digits beginning with 2100000) are custom EANs. An article MUST carry at most one custom EAN, in addition to any number of other EANs.
- **FR-018**: The User MUST be able to request a custom EAN for an article ("Eigene EAN erzeugen"). The system MUST assign a valid, unused number of the custom range (beginning with 2100000, five further digits, check digit) and MUST NOT hand out a number that it has handed out before, even if that EAN was later removed.
- **FR-019**: A custom-range EAN entered by hand MUST be accepted if it is valid, free and the article has no other custom EAN.
- **FR-020**: Finding the article for a complete EAN MUST be fast at the expected data volume (SC-003), since it will be the main lookup when selling.

**Article list ("Artikelliste")**

- **FR-021** *(amended by 017: a missing selling price of a commission article reads "freier Preis", FR-011 of 017)*: The list MUST be a table with the columns name (link to the details page, "Deaktiviert" badge when deactivated), vendor, category (display name), selling price (right-aligned, German format) and row actions (edit, deactivate/reactivate, and delete for Admins), sorted by name ignoring capitalisation, then by id, and the manufacturer number as a column after the name ("Hersteller-Nr.").
- **FR-022**: Above the table there MUST be: a search field matching the name (substring, ignoring capitalisation) or any EAN (digit substring); quick filters for name (substring), vendor, category (a parent category includes its subcategories) and selling price (from/to, inclusive); the "Deaktivierte anzeigen" switch (off by default); and an action to reset all filters. All set criteria combine with AND.
- **FR-023**: The list MUST show the total number of articles and the number matching the current search, filters and switch, over all pages (for example "38 von 120 Artikeln"); changes of the count MUST be announced to screen readers.
- **FR-024**: The list MUST be paged with 50 articles per page, with previous/next and page-number navigation and the current position ("Seite 2 von 3"). Filtering, searching or toggling the switch MUST return to page 1. Only the current page's articles are loaded.
- **FR-025**: Search, filters, switch and page MUST be part of the page address, so that reload, bookmarks and back/forward restore them.

**Article form and details page**

- **FR-026**: "Neuer Artikel" MUST be a page with the article form. Field order: vendor, category, name, manufacturer number (optional), buying price, selling price (with suggestion), EANs. After a successful save the form MUST be cleared for the next article, keeping vendor and category, and a German confirmation naming the article MUST be shown in the status bar.
- **FR-027**: Editing MUST use the same form, pre-filled with the current values, reached from the list row and the details page.
- **FR-028**: Every article MUST have a details page following the design guidelines' details page pattern (section 3a): title, row actions, data block in labelled groups ("Artikel": name, vendor, manufacturer number, category, status; "Preise": buying price, selling price; "EANs", the custom one marked) in a responsive grid, created/last-changed block and the history in a collapsible section, collapsed on opening.
- **FR-029**: Deactivating and reactivating MUST each ask for confirmation, naming the article and its effect, and are sent only after confirming.
- **FR-030**: When input is refused, the interface MUST show a German message at the affected field and keep the entered values.

**Advanced search ("Erweiterte Suche")**

- **FR-031**: The advanced search MUST offer, all optional and combined with AND: name words (each word must occur in the name, any order, ignoring capitalisation), manufacturer number (contains, ignoring capitalisation), vendor, category (a parent includes its subcategories), selling price from/to, buying price from/to (inclusive, open-ended when one side is empty), EAN pattern, and status (all / active / deactivated, default all).
- **FR-032**: The EAN pattern MUST match every article that has an EAN containing the pattern, where each "?" stands for exactly one digit and all other characters must be digits.
- **FR-033** *(amended by 017: "freier Preis" for a missing selling price and "–" for a missing buying price, FR-011 of 017)*: Results MUST be shown as a table (name, manufacturer number, vendor, category, buying price, selling price, status) with the result count, sorted and paged like the list; the criteria MUST stay in the form and in the page address.
- **FR-034**: Invalid criteria (a "von" above its "bis", letters in a price or EAN pattern) MUST be refused with a German message at the field, without searching.

**Vendors and categories**

- **FR-035**: The vendor list ("Lieferanten") and the vendor details page MUST show the number of active articles of each vendor in a column "Aktive Artikel".
- **FR-036**: The category list ("Kategorien") and the category details page MUST show the number of active articles of each category in a column "Aktive Artikel"; for a parent category it is the sum of its subcategories.
- **FR-037**: The article rules defined by features 002 and 003 MUST now be enforced: a vendor or category with articles (any status) cannot be deleted, and a leaf category with articles cannot get subcategories, each refusal stating the number of articles.

**General**

- **FR-038**: All screens MUST follow `.specify/memory/design-guidelines.md` (layout, colours, status bar, dialogs, accessibility, phone layout from 360 px without horizontal scrolling) and use German texts; names in the data interface and stored data are English.
- **FR-039** *(amended by 017: the required prices of FR-007 apply to other articles only)*: Every rule above (required fields, price ranges, EAN validity and uniqueness, custom EAN limit, selectable vendors and categories, permissions) MUST be enforced by the data interface as well, not only by the screens.

### Key Entities _(include if feature involves data)_

- **Article (Artikel)**: A good the business buys and sells. Attributes: name, manufacturer number (optional, unique per vendor), vendor, leaf category, net buying price, gross selling price, status (active/deactivated), EANs, created and last changed (when, by whom), history.
- **EAN**: A barcode number assigned to one article. Attributes: the 13- or 8-digit number (normalised), whether it is a custom EAN (2100000 range). Unique across all articles; an article has at most one custom EAN.
- **Custom EAN range**: The business's own numbers 2100000xxxxxC; the system keeps track of which numbers it has handed out so none is handed out twice.
- **Article history entry**: One entry per action (created, changed, deactivated, reactivated, deleted); kept after deletion: when, by whom, old and new values per changed attribute, including EANs added and removed.
- **Vendor (Lieferant)** (feature 002): provides the calculation factor for the price suggestion; gains a derived count of active articles.
- **Category (Kategorie)** (feature 003): articles are assigned to active leaf categories only; gains a derived count of active articles (sum over subcategories for parents).

## Success Criteria _(mandatory)_

### Measurable Outcomes

- **SC-001**: A User can create an article with vendor, category, name, buying price, accepted price suggestion and one scanned EAN in under 1 minute.
- **SC-002**: With 50.000 articles, the article list, a filter change, a search or a page change shows its result within 1 second for 95 % of requests.
- **SC-003**: With 50.000 articles and 100.000 EANs, finding the article for a complete EAN takes under 200 milliseconds for 95 % of lookups.
- **SC-004**: 100 % of EANs with a wrong check digit or format are refused, and no EAN is ever assigned to two articles, including under simultaneous saves.
- **SC-005**: The suggested selling price matches buying price × factor rounded to the nearest 0,10 € in 100 % of test cases, including halfway values.
- **SC-006**: The advanced search with any combination of criteria, including an EAN pattern with unknown digits, returns its result within 2 seconds for 95 % of searches at 50.000 articles.
- **SC-007**: Every article screen passes the accessibility checks of the design guidelines (no automated violations, keyboard-only use, 360 px without horizontal scroll).
- **SC-008**: For every article, the history shows every creation, change and status change with who and when, and nothing is lost or altered.

## Assumptions

- Roles: Users (not only Admins) maintain articles, as stated; they also see who created and changed an article and its history, because they are the ones maintaining it (unlike vendors, whose history is Admin-only). Vendor and category data needed for the form and filters are already readable by Users (features 002 and 003).
- Amended by 005: there is no system-assigned article number any more; the "internal ID" of the input is the technical id, not shown. The manufacturer number is the human-readable identifier, entered by hand.
- Prices are in euros with two decimals; the buying price is net, the selling price gross. Tax rates (via category → proceeds account) are not used by this feature.
- Rounding to "the nearest 10 cents" means commercial rounding: x,x5 rounds up.
- 50 rows per page is a fixed value; there is no choice of page size and no column sorting other than by name in this feature (amended by 008: the filter columns of the list are sortable, see [008](../008-list-sorting/spec.md)).
- Vendor and category can be changed after creation (the "upfront" selection is about the form order); changing them does not recalculate the selling price.
- The quick filters and the search on the list combine with each other; the advanced search is a separate page and does not share its criteria with the list.
- The status (active/deactivated) has no effect beyond display in this feature; later features (for example selling) will decide what deactivated articles may do.
- Labels for custom EANs are printed in a later feature; this feature only assigns the number.
- Expected volume: up to about 50.000 articles and 100.000 EANs; the business is small, with a few simultaneous users.
- The address of the "Artikelverwaltung" pages and the sidebar entry names are German; exact addresses are fixed in the plan's UI contract.
