# Feature Specification: Stockkeeping (Lagerhaltung)

**Feature Branch**: `claude/stockkeeping-feature-spec-f34c45`

**Created**: 2026-10-31

**Status**: Draft

**Input**: User description: "the next feature is stockkeeping. For that, the first thing are "Lagerorte" which go in the admin section and follow the rules of other masterdata entities. A location only has a name and can be active or inactive. The name can be changed, no two locations may have the same name. The second masterdata entity is a "movement reason" which follows the same rules. There are three reasons that are always active and cannot be deleted: "Einkauf", "Verkauf" and "Umlagerung". The article page needs to be extended to show the stock available at different locations. The tabular view(s) should show the total number available. Stock counts come to be based on stock movements. A movement can be in (goods coming in from vendors, returns from customers), between different locations or out (sales, broken goods, donations, etc.). Every stock movement has a source and a destination (one of them or both, depending on type), a reason and a list of articles with a count each. Counts can be integers or decimals. When a decimal count is entered, the user is prompted for additional confirmation. On the start page of kilian, there are new sections added (with cards w/ icons) to enter stock movements. **Lieferung erfassen** (select vendor and location(s); single search box for EAN, article number or name filtered by vendor, ENTER starts the search; exact EAN match is added immediately; number/name matches open a tabular preview; if nothing (suitable) is found, offer to create a new article, which is added after saving; finalize; reason "Einkauf"). **Umlagern** (source and destination location; same search; no new articles; moved amount cannot exceed the source stock; finalize; reason "Umlagerung"). **Korrektur** (select article and location; current stock is shown; enter the new count or the correction amount (+/-); select the correction reason; finalize). **Lagerbewegungen** (list of all stock movements, newest on top, showing type, source and destination, reason and total number of articles; the card shows the number of non-finalized transactions, the list is filtered by default to show these first). Transactions need to be safe for page reloads, so there needs to be autosave. A transaction can be canceled / deleted as long as it is not finalized. Once it is finalized, there should be a button to revert it which templates a correction transaction that reverts the effects on the stock count. Each transaction needs to also have a history of creation, edits and commit."

## Clarifications

### Session 2026-10-31

- Q: Which reasons may be chosen for a correction? → A: Only the reasons created by Admins. A fourth fixed, always-active reason "Storno" is added; it is set automatically on reverts and cannot be chosen otherwise.
- Q: May stock at a location become negative? → A: Never through corrections (including reverts) or transfers: finalizing is refused if any count would go below 0. Whether sales may cause negative stock is decided by the later selling feature.
- Q: What does "Lagerbewegungen" show by default? → A: All movements, in two sections: open drafts ("Offen") on top, then finalized movements ("Abgeschlossen"), each newest first.
- Q: Who may continue, finalize or discard an open draft? → A: Everyone who can enter movements (Users and Admins); drafts are shared, and the movement page shows who started and who last changed each draft.
- Q: How detailed should a draft's history be, given autosave? → A: One entry per editing pause: saves by the same person are combined until they stop for 1 minute; the entry lists every changed field or line with old and new values.
- Q: Should the article list and the advanced search filter by stock? → A: Both get a stock filter ("Alle", "Mit Bestand", "Ohne Bestand"; default "Alle"); the advanced search additionally filters by location (stock greater than 0 at the chosen location). No sorting by stock. *(Lifted by feature 008: "Bestand" of the article list is sortable like the other filter columns, see [008](../008-list-sorting/spec.md).)*

### Session 2026-11-01 (review of the running preview, decisions C1–C10 of [change-plan.md](./change-plan.md))

- Q: How do admin tiles show their count? → A: "{n} aktiv" for every n (C1).
- Q: How are articles identified by people? → A: By name and the new optional "Herstellerartikelnummer" (unique per vendor). The system-assigned article number disappears from screens and API; the database column stays for one release (C2, C3).
- Q: How are movements identified by people? → A: By type and creation time ("Lieferung vom 01.11.2026, 14:32"); the movement number is removed (C4).
- Q: What happens in a delivery when the lookup finds nothing? → A: A scanned EAN without article opens a dialog (search by name or manufacturer number, create with this EAN, cancel); a text without match offers "Neuer Artikel mit Name …" and "Neuer Artikel mit Herstellerartikelnummer …" (C5).
- Q: Does the movement list keep the status filter? → A: No; "Offen" and "Abgeschlossen" are separate sections (C6).
- Q: Does the page scroll? → A: From 768 px only the main content scrolls; header and sidebar stay (C7).
- Q: What does the article details page show about stock movements? → A: Labelled groups, then "Bestand", a collapsed section "Lagerbewegungen" and a collapsed "Verlauf" (C8).
- Q: How is the state of a movement shown? → A: A badge next to the title: "Offen", "Abgeschlossen" or "Storniert" (C9).
- Q: May an article with stock be deactivated? → A: No (C10).

### Amended by 007 (2026-11-07)

Feature 007 (inventory count) changes these statements of 005. Where the text above and this note differ, this note wins.

- Q: When does a movement take effect? → A: Every movement has an **effective time** (`effectiveAt`): a finalized movement's is its finalization time; an inventory booking's is the run's Stichzeitpunkt (inventory date, 23:59:59 shop time). Stock "at a moment" is the sum of the ledger rows effective before it (research R3). The finalized section of "Lagerbewegungen" and the article's "Lagerbewegungen" are ordered and dated by the effective time, newest first (FR-035, FR-041).
- Q: How is an inventory booking named? → A: "Korrektur vom {effectiveAt dd.MM.yyyy}, {HH:mm}" on the details page, the list and the references (`movementRefName`), instead of the creation time (FR-017). Its details page links the run ("Aus Inventur …") to its evaluation for Admins.
- Q: What reason does an inventory booking have? → A: The fixed reason "Inventur" (FixedKind `inventory`, system-set, not changeable, not selectable for corrections, refused for rename, deactivate and delete with `fixedReason`). It is the fifth fixed reason, next to "Einkauf", "Verkauf", "Umlagerung" and "Storno" (FR-009).
- Q: May stock become negative? → A: Transfers and manual corrections (including reverts) are still refused when a count would go below 0 (FR-016). An **inventory booking may leave stock negative** (the count is the truth); the booking preview warns about it ("Bei folgenden Artikeln wird der Bestand … negativ"). The article list offers the quick filter "Bestand" → "Negativer Bestand" (`stock=negative`, total stock below 0); negative totals are shown with "−" (FR-015). "Mit Bestand" stays total `> 0`.
- Q: Can a movement be found by camera? → A: The EAN lookup field of the movement editors (005 lookup) gets the camera button "Mit Kamera scannen" when the page is secure and a camera exists; the camera closes on the first code and the editor's Enter flow continues.
- Q: How many lines may a revert have? → A: A revert draft of an inventory booking may have as many lines as the booking (more than the 500 of other drafts) and its save body up to 4 MB; all other drafts keep the 500-line limit.

## User Scenarios & Testing _(mandatory)_

The business keeps goods at several places (for example "Laden", "Lager Keller", "Schaufenster"). This feature lets the shop record how many pieces of each article are at each place. Stock is never typed in directly: it is always the sum of finalized stock movements. A stock movement ("Lagerbewegung") has one of three types:

| Type | German name | Source | Destination | Reason |
|------|-------------|--------|-------------|--------|
| Delivery | Lieferung | a vendor | one or more locations | always "Einkauf" |
| Transfer | Umlagerung | one location | another location | always "Umlagerung" |
| Correction | Korrektur | per line, a location (for a decrease) | per line, a location (for an increase) | chosen by the user (on reverts always "Storno") |

Each movement has a list of lines (article, location(s), count). A movement has no number: people name it by type and creation time, "Lieferung vom 01.11.2026, 14:32" (`dd.MM.yyyy, HH:mm`). While it is being entered it is a draft ("Offen"), saved automatically after every change; finalizing it ("Abschließen") makes it count for the stock. Finalized movements cannot be changed; they are undone by a correction with the reason "Storno" ("Stornieren"). The reason "Verkauf" is reserved for the selling feature that will follow; this feature creates no sales movements.

Two new master data lists, "Lagerorte" and "Bewegungsgründe", are maintained by Admins in the "Admin" section, following the rules of the existing master data (features 002 and 003). Stock movements are entered by both roles (Admin and User) from four new tiles on the start page.

### User Story 1 - Maintain locations and movement reasons (Priority: P1)

An Admin sets up the places where goods are kept and the reasons for stock changes. In the "Admin" section they open "Lagerorte", add "Laden" and "Lager Keller", rename one, deactivate one that is no longer used, and delete one that was created by mistake. In "Bewegungsgründe" they find the four fixed reasons "Einkauf", "Verkauf", "Umlagerung" and "Storno" and add their own reasons such as "Bruch", "Spende", "Retoure" and "Inventur".

**Why this priority**: Every movement needs at least one location and a reason; without them nothing else in this feature can be used.

**Independent Test**: As an Admin, create the locations "Laden" and "Lager Keller", try to create "laden " again (refused), rename "Lager Keller" to "Keller", deactivate and reactivate it, delete an unused location; in "Bewegungsgründe" check that the four fixed reasons are listed as active, cannot be deactivated, renamed or deleted, and that a new reason "Bruch" can be added, renamed, deactivated and deleted.

**Acceptance Scenarios**:

1. **Given** a signed-in Admin, **When** they open the "Admin" section, **Then** the sidebar and the index tiles also offer "Lagerorte" and "Bewegungsgründe", each tile with the count line "{n} aktiv" (for every n: "0 aktiv", "1 aktiv", "12 aktiv"), like all admin tiles.
2. **Given** "Lagerorte", **When** the Admin adds a location with the name "Laden", **Then** it is saved as active and shown in the list; a second location "laden" (different capitalisation, extra spaces) is refused with a German message that the name is already used, whether the existing one is active or deactivated.
3. **Given** a location, **When** the Admin renames it, **Then** the new name is shown everywhere it appears, including in existing movements and stock overviews; the new name must also be unique.
4. **Given** a location that holds no stock, **When** the Admin deactivates it and confirms, **Then** it is no longer offered for new movements; existing movements keep showing it; reactivating works the same way in reverse.
5. **Given** a location that still holds stock of any article, **When** the Admin tries to deactivate it, **Then** it is refused with a German message stating how many articles have stock there and pointing to "Umlagern" or "Korrektur" to clear it.
6. **Given** a location or reason that no movement (draft or finalized) refers to, **When** the Admin deletes it and confirms, **Then** it is gone; one that is referred to cannot be deleted, and the German message states how many movements use it and points to deactivation.
7. **Given** "Bewegungsgründe", **When** it is opened, **Then** "Einkauf", "Verkauf", "Umlagerung" and "Storno" are listed, active and marked as fixed ("Fest") by text, with the note "Wird vom System verwaltet."; they offer no edit, deactivate or delete action, and the data interface refuses such changes.
7a. **Given** an Admin-created reason, **When** the Admin adds or edits it, **Then** they choose what a correction with this reason may do ("Erlaubt bei Korrekturen"): "Erhöhen und verringern (+/−)" (default), "Nur erhöhen (+)" or "Nur verringern (−)" (for example "Bruch" can only decrease). The setting is shown in the list and on the details page, changes are recorded in the history, and the fixed reasons have no such setting.
8. **Given** a signed-in User, **When** they look for "Lagerorte" or "Bewegungsgründe", **Then** neither is offered to them, and a change requested through the data interface is refused; Users can read active locations and reasons as needed for entering movements.
9. **Given** every location and reason, **When** its details page is opened, **Then** it shows the name, status, created/last changed and the full history, as for the existing master data.

---

### User Story 2 - Record a delivery (Priority: P2)

A shipment from the vendor "Dekowelt" arrives. A User chooses the tile "Lieferung erfassen" on the start page, picks the vendor and the locations the goods go to ("Laden" and "Lager Keller"). They scan the barcode of each article: the article appears in the list straight away and the cursor goes to its counts, one field per chosen location. For an article without barcode they type part of its name or its manufacturer number ("Herstellerartikelnummer") and choose it from a short result table. One article is new: the scan finds nothing, the User chooses to create it, fills in the article form (vendor and the scanned EAN already set), saves, and is back in the delivery with the new article added. When everything is counted, they finalize the delivery and the stock of each article at each location goes up.

**Why this priority**: Deliveries are how goods enter the stock; they are the most frequent movement and the first one the shop needs.

**Independent Test**: With locations "Laden" and "Lager Keller", the vendor "Dekowelt" and two of its articles (one with EAN "4006381333931"), start a delivery, choose both locations, scan "4006381333931" (added at once), search "kerze" (preview table, pick one), scan an unknown valid EAN, create the article from the dialog (added after saving), enter counts, reload the page in the middle (nothing lost), finalize, and check the stock per location on each article's page.

**Acceptance Scenarios**:

1. **Given** the start page, **When** a signed-in User or Admin opens it, **Then** it shows the tiles "Lieferung erfassen", "Umlagern", "Korrektur" and "Lagerbewegungen", each with an icon and a short German description; "Lagerbewegungen" also shows the number of open (not finalized) movements.
2. **Given** "Lieferung erfassen", **When** it starts, **Then** the User must first choose one active vendor and one or more active locations; article search is unavailable until both are chosen. Starting creates a draft movement that is saved immediately.
3. **Given** a vendor and locations are chosen, **When** the User types or scans into the search field and presses Enter, **Then** the search starts immediately (no further click needed), and only articles of the chosen vendor are considered.
4. **Given** the input is a valid EAN (8, 12 or 13 digits with correct check digit, as in feature 004), **When** an article of the chosen vendor has exactly this EAN, **Then** it is added to the movement as a new line at once, the focus moves to its first count field, and the search field is cleared for the next scan. Partial EAN matches are not considered.
5. **Given** the input is neither a valid EAN nor digits of EAN length with a wrong check digit (see 10), **When** it is contained in the name or in the manufacturer number of articles of the vendor (ignoring capitalisation), **Then** the matches are shown in a preview table (manufacturer number, name, category, EANs, current total stock, "Deaktiviert" badge where it applies; no article number exists); articles whose manufacturer number equals the input come first, then the others by name; the User picks one with mouse or keyboard and it is added as a line; the preview also offers the two create buttons of 6.
6. **Given** a search with no match, **When** it finishes, **Then**: for a valid EAN a dialog "Keine Artikel mit der EAN {ean} bei {vendor}." offers "Nach Name oder Herstellerartikelnummer suchen" (runs the text search with the same input, ignoring its EAN form), "Neuen Artikel mit dieser EAN anlegen" and "Abbrechen"; for any other input (no match, or "Keiner passt" in the preview) the two buttons "Neuer Artikel mit Name „{input}“" and "Neuer Artikel mit Herstellerartikelnummer „{input}“" are offered next to "Abbrechen". Declining returns to the search field with the input kept.
7. **Given** the User chooses one of the create buttons, **When** the article form (feature 004) opens, **Then** the vendor is preset to the delivery's vendor and the chosen field is preset: the EAN, the name or the manufacturer number; **When** the article is saved, **Then** the User returns to the delivery with the new article added as a line and the focus on its count; **When** they cancel the form, **Then** they return to the delivery unchanged.
8. **Given** a scanned EAN belongs to an article of another vendor, **When** the search finishes, **Then** the article is not added, and a German message names the article and its vendor; creating a new article with this EAN is not offered, because the EAN is already taken.
9. **Given** an article that is already a line of the movement, **When** it is found again, **Then** no second line is created; the focus moves to the existing line's count and a German message says the article is already in the list.
10. **Given** the input has 8, 12 or 13 digits (spaces and hyphens removed) but its check digit is wrong, **When** it is searched, **Then** it is not searched as text; a German inline message "{input} ist keine gültige EAN." names the input, no create prompt is shown and the input stays in the search field for correction.
10. **Given** the lines, **When** the User enters counts, **Then** each line has one count per chosen location; a count may be empty or 0 for some locations, but each line needs a total greater than 0 to be finalized; lines can be removed.
11. **Given** a count with decimal places (for example "2,5"), **When** the User leaves the field, **Then** they are asked to confirm the decimal count in a dialog; confirming keeps it, declining returns to the field with the value selected so it can be corrected. A confirmed decimal count is not asked about again unless it is changed.
12. **Given** a complete delivery, **When** the User chooses "Abschließen" and confirms (the dialog states the number of lines, the total count and the locations), **Then** the movement is finalized with reason "Einkauf" and source vendor, the stock of every article at every location increases by its count, the movement can no longer be edited, and a German confirmation is shown.
13. **Given** a delivery draft, **When** the User changes the chosen locations, **Then** a removed location's counts are removed after a confirmation that names how many counts are affected; added locations get empty count fields.

---

### User Story 3 - Drafts survive reloads and can be discarded (Priority: P3)

The User is halfway through a delivery when the browser is closed by accident. They open "Lagerbewegungen", see the open delivery at the top, open it and continue where they stopped. Another draft was started by mistake; they delete it.

**Why this priority**: Deliveries can contain many lines; losing them would cost real work. It applies to every movement type, so it follows directly after the first one.

**Independent Test**: Start a delivery, add three lines with counts, reload the page and check that everything is there; close the browser, open "Lagerbewegungen", continue the draft from the list; delete another draft and check it is gone and the stock unchanged.

**Acceptance Scenarios**:

1. **Given** any draft movement, **When** the User changes anything (vendor, locations, lines, counts, reason), **Then** the change is saved automatically within 2 seconds without any save action; a German status text shows "Gespeichert" or "Wird gespeichert …", and a failed save is shown with an option to retry, without losing the entered values on the screen.
2. **Given** a draft, **When** the page is reloaded, the browser is closed, or another device is used, **Then** opening the movement again shows its last saved state, and its address can be bookmarked.
3. **Given** a draft, **When** the User chooses "Verwerfen" and confirms (the dialog says that the draft and its lines are deleted and that the stock is unchanged), **Then** the draft is deleted; it no longer appears in "Lagerbewegungen" and its history is kept.
4. **Given** a finalized movement, **When** it is opened, **Then** it is read-only and offers no "Verwerfen" action; the data interface refuses changing or deleting it.
5. **Given** the same draft is open in two windows, **When** a change is saved in one, **Then** a save from the other, based on the older state, is refused; the German "changed in the meantime" message is shown and the current state is loaded.
6. **Given** an article, location or vendor in a draft is deactivated or deleted by someone else, **When** the draft is opened or finalized, **Then** the affected lines or fields are marked with a German message and finalizing is refused until they are resolved.

---

### User Story 4 - Show stock on articles (Priority: P4)

A customer asks whether a candle is in stock. The User opens the article and sees how many pieces are at each location and in total, and can unfold the list of movements that changed it. In the article list and the advanced search, a column shows the total stock of each article.

**Why this priority**: Seeing the stock is the purpose of recording it, but it needs movements (Story 2) to show anything meaningful.

**Independent Test**: After finalizing a delivery of 10 pieces to "Laden" and 5 to "Lager Keller", open the article and check "Laden 10", "Lager Keller 5", "Gesamt 15"; check the "Bestand" column in the article list and in the advanced search shows 15; leave a delivery as draft and check the numbers do not change.

**Acceptance Scenarios**:

1. **Given** an article, **When** its details page is opened, **Then** it shows a "Bestand" block: a table of every location where the article has stock other than 0 (name, count; deactivated locations marked), sorted by location name, and the total; an article without stock shows "Kein Bestand".
2. **Given** the article list ("Artikelliste") and the advanced search results, **When** they are shown, **Then** each row has a right-aligned column "Bestand" with the total stock over all locations.
3. **Given** stock numbers, **When** they are shown, **Then** whole numbers are shown without decimals ("15") and decimal numbers with their decimal places in German format ("2,5").
4. **Given** draft movements, **When** stock is shown anywhere, **Then** drafts are not counted; only finalized movements are.
5. **Given** a movement is finalized, **When** the article page or list is opened or reloaded afterwards, **Then** the new stock is shown.
6. **Given** the article list, **When** the User sets the new quick filter "Bestand" to "Mit Bestand" or "Ohne Bestand", **Then** only articles with a total stock greater than 0, or of exactly 0, are shown; the count line updates, the list returns to page 1, and the filter is part of the address and is cleared by "Filter zurücksetzen". The default is "Alle".
7. **Given** the advanced search, **When** the User sets "Bestand" ("Alle", "Mit Bestand", "Ohne Bestand") and/or a location ("Lagerort"), **Then** only articles matching the stock filter, and with stock greater than 0 at the chosen location, are found; with a location chosen, the result table also shows the stock at that location.
8. **Given** an article, **When** its details page is opened, **Then** the data above the stock is arranged in labelled groups in a responsive grid (one column on phones, two from 768 px, three from 1200 px): "Artikel" (Lieferant, Herstellerartikelnummer, Kategorie, Status), "Preise" (EK netto, VK brutto) and "EANs"; below "Bestand" follow the collapsible sections "Lagerbewegungen" and "Verlauf", both collapsed when the page opens.
9. **Given** a User with `stockMovements.view`, **When** they unfold "Lagerbewegungen", **Then** the finalized movements that changed this article's stock are loaded (not before), newest first, one row per movement and location: Datum (finalization), Art, Grund, Lagerort, Änderung (signed, "+3", "−2") and a link to the movement; 50 rows per request, more with "Weitere laden". Without that permission the section is not shown. Drafts are not listed.
10. **Given** an article whose total stock is not 0, **When** the User tries to deactivate it (list row or details page), **Then** it is refused with the German message "„{name}“ hat noch Bestand ({n}) und kann nicht deaktiviert werden."; articles without stock deactivate as before; reactivating and editing an article with stock are unaffected.

---

### User Story 5 - Transfer goods between locations (Priority: P5)

The shelves in the shop are getting empty. A User chooses "Umlagern", picks "Lager Keller" as source and "Laden" as destination, scans the articles they carry upstairs, enters how many of each, and finalizes. The stock moves from the cellar to the shop.

**Why this priority**: Transfers matter as soon as there is more than one location, but deliveries and stock display come first.

**Independent Test**: With 5 pieces of an article in "Lager Keller" and 0 in "Laden", start a transfer, add the article by EAN, enter 7 (refused: only 5 available), enter 3, finalize, and check "Lager Keller 2", "Laden 3", total unchanged at 5.

**Acceptance Scenarios**:

1. **Given** "Umlagern", **When** it starts, **Then** the User must choose a source and a destination location, both active and different from each other, before searching articles; a draft is created immediately.
2. **Given** source and destination, **When** the User searches, **Then** the same single search field and logic as for deliveries apply (Enter starts the search, exact EAN match added at once, name and manufacturer number matches in a preview table), but over all articles regardless of vendor, and the preview shows the stock at the source location.
3. **Given** a search with no match, **When** it finishes, **Then** a German message ("Kein Artikel gefunden.") says that no article was found; creating a new article is not offered.
4. **Given** a line, **When** it is shown, **Then** it has one count and shows the current stock of the article at the source location.
5. **Given** a count greater than the article's current stock at the source location, **When** it is entered, **Then** a German message at the field names the available amount and the movement cannot be finalized; the check is repeated when finalizing, against the stock at that moment.
6. **Given** a complete transfer, **When** the User finalizes and confirms, **Then** the movement is finalized with reason "Umlagerung", each article's stock at the source decreases and at the destination increases by its count, the total stock is unchanged, and a German confirmation is shown.
7. **Given** a transfer is finalized by another User that leaves less stock at the source than a second open transfer needs, **When** the second one is finalized, **Then** it is refused, naming the affected articles and their available amounts, and nothing is changed.
8. **Given** a decimal count, **When** it is entered, **Then** it must be confirmed as in Story 2.

---

### User Story 6 - Correct stock (Priority: P6)

During a stock count a User finds 8 candles in the shop where the system says 10; two were broken. They choose "Korrektur", pick the article and the location "Laden", see the current stock of 10, enter the new count 8 (the system shows the change −2), choose the reason "Bruch" and finalize. Corrections can contain several lines, for different articles and locations.

**Why this priority**: Corrections keep the stock true over time and are the way to undo movements (Story 7); they are needed less often than deliveries and transfers.

**Independent Test**: With 10 pieces in "Laden", start a correction, add the article and "Laden", check the current stock 10 is shown, enter the new count 8 and check the change shows −2, switch to entering the change and enter +3 and check the new count shows 13, choose a reason, add a second line for another location, finalize, and check the stock.

**Acceptance Scenarios**:

1. **Given** "Korrektur", **When** it starts, **Then** a draft is created and the User chooses the reason from the active reasons created by Admins; the fixed reasons ("Einkauf", "Verkauf", "Umlagerung", "Storno") are not offered and are refused by the data interface. The reason applies to the whole correction. The list shows the direction a reason allows next to its name ("Bruch (−)"). Without any active Admin-created reason, a German message says so (with a link to "Bewegungsgründe" for Admins).
2. **Given** a correction, **When** the User adds a line, **Then** they choose an active location and search the article with the same single search field and logic as for transfers (all vendors, no new articles); the same article may appear in several lines for different locations, but not twice for the same location.
3. **Given** a line, **When** it is shown, **Then** it shows the article's current stock at that location and lets the User enter either the new count or the change (positive or negative); entering one fills in the other, and the line shows which one was entered.
4. **Given** a line, **When** the resulting stock would be below 0 (a new count below 0, or a decrease larger than the current stock), **Then** a German message at the line names the current stock, and the correction cannot be finalized; the check is repeated when finalizing, against the stock at that moment.
5. **Given** a line with a change of 0, **When** the User tries to finalize, **Then** finalizing is refused with a German message at that line.
6. **Given** a line was entered as a new count and the stock at that location changes (another movement is finalized) before the correction is finalized, **When** the User finalizes, **Then** they are told which lines' current stock has changed and the change they would cause is recalculated from the new count; the User confirms again before it is finalized. A line entered as a change keeps its change.
7. **Given** a complete correction, **When** the User finalizes and confirms, **Then** each line's change is applied to the stock of its article at its location: a decrease takes stock from the location (source), an increase adds stock to it (destination); a German confirmation is shown.
8. **Given** a decimal count or change, **When** it is entered, **Then** it must be confirmed as in Story 2.
9. **Given** a reason that allows only increasing or only decreasing, **When** a line's change goes the other way (entered as change or as new count), **Then** a German message at the line names the reason (for example "Mit dem Grund „Bruch“ kann der Bestand nur verringert werden."), "Abschließen" stays disabled with that message as hint, and the check is repeated when finalizing, against the reason as it is then (an Admin may have changed it meanwhile). Drafts can still be saved with such lines. Reverts ("Storno") are not restricted.

---

### User Story 7 - Review and revert stock movements (Priority: P7)

The owner wants to see what happened to the stock. They open "Lagerbewegungen": a section with the open drafts on top, then a section with all finalized movements, each newest first, each with date, type, source, destination, reason and the number of articles. A delivery was booked to the wrong vendor's articles by mistake; the owner opens it and chooses "Stornieren". A correction is prepared that undoes exactly its effect on the stock; they check it and finalize it.

**Why this priority**: It is the oversight and repair tool; it depends on the movement types above.

**Independent Test**: Finalize a delivery (10 pieces to "Laden", 5 to "Lager Keller"), leave a transfer open, open "Lagerbewegungen" and check the order and columns, open the delivery and check its lines and history, choose "Stornieren", check the prepared correction has the reason "Storno", −10 "Laden" and −5 "Lager Keller", finalize it, and check the stock is back to the state before and that both movements refer to each other.

**Acceptance Scenarios**:

1. **Given** "Lagerbewegungen", **When** it opens, **Then** it shows a table without a number column, with the columns date ("Erstellt" in "Offen": created at; "Abgeschlossen" in the finalized section: finalized at; the date is a link to the movement), type ("Lieferung", "Umlagerung", "Korrektur"), source, destination, reason, article count and an actions column (a pencil link "{Typ} vom {Datum}, {Uhrzeit} bearbeiten" for a draft, an eye link "… ansehen" for a finalized movement, both to the movement), in two sections with headings: "Offen" (all open drafts) on top and "Abgeschlossen" (finalized movements) below, with identical columns and widths. Drafts are ordered by creation time, finalized movements by finalization time, each newest first, ties by id. The "Offen" section is left out when there are no drafts, and says how many drafts it holds.
2. **Given** the list, **When** a row is shown, **Then** the source is the vendor (delivery), the source location (transfer) or the locations that decrease (correction); the destination is the location(s) (delivery), the destination location (transfer) or the locations that increase (correction); several locations are listed by name; the article count is the sum of all counts of the movement (for a correction, the sum of the absolute changes).
3. **Given** the list, **When** filters are used, **Then** it can be filtered by type, reason, "Von" (one list of locations, then vendors) and "Nach" (locations), matching the source and destination columns of 2, and is paged with 50 rows per page; filters and page are part of the address, as in the article list. There is no status filter: the two sections are always shown, and the other filters apply to both.
4. **Given** a movement, **When** it is opened, **Then** its page shows its title "{Typ} vom {Datum}, {Uhrzeit}" with a status badge, source, destination, reason, all lines (article as link, location(s), count or change), created/last changed/finalized (when, by whom) and the history; drafts open in their entry screen for editing.
5. **Given** a finalized movement that has not been reverted, **When** the User chooses "Stornieren", **Then** a new correction draft is created that contains, for every article and location the movement changed, the opposite change (a transfer's revert adds back to the source and takes from the destination), linked to the original, with the fixed reason "Storno" (not changeable). The User can check it, adjust or remove lines (for example when part of the goods has already been moved on and the stock would go below 0) and finalize or discard it. Nothing changes until it is finalized.
6. **Given** a movement with a revert draft or a finalized revert, **When** it is shown, **Then** it links to the revert ("Storniert durch Korrektur vom {Datum}, {Uhrzeit}", or "Storno in Vorbereitung" for a draft) and "Stornieren" is no longer offered; the revert links back to the original ("Storno zu Lieferung vom …"). If the revert draft is discarded, "Stornieren" is offered again.
7. **Given** the start page, **When** it is shown, **Then** the tile "Lagerbewegungen" shows the current number of open drafts (all users' drafts).
8. **Given** a movement, **When** its history is shown, **Then** it has one entry for the creation, entries for its changes (header changes and lines added, changed or removed, with old and new values), one for the finalization and, for drafts, one for discarding; each with when and by whom, newest first.
9. **Given** a movement page, **When** it is shown, **Then** a status badge stands next to the title, in the style of the "Deaktiviert" badge: "Offen" in the editor of a draft; "Abgeschlossen" on the details page of a finalized movement, or "Storniert" once its revert is finalized (a revert that is still a draft leaves "Abgeschlossen" and shows "Storno in Vorbereitung" in the data block).

### Edge Cases

- A barcode scanner sends the code followed by Enter, possibly faster than a person types: the search uses exactly the scanned digits, and the Enter does not trigger any other action (such as finalizing).
- The scanned input has spaces or hyphens: they are removed before checking whether it is an EAN, as in feature 004.
- Digits are entered that are not a valid EAN (for example "1042"): the input is treated as a text search in names and manufacturer numbers. Only digits of EAN length (8, 12 or 13) with a wrong check digit are refused as invalid EAN; other lengths are text searches.
- A text search finds articles whose manufacturer number equals the input and others whose name or manufacturer number merely contains it: the exact manufacturer number matches are listed first in the preview, then the others by name.
- A deactivated article is found in a movement: it is shown with the "Deaktiviert" badge. Choosing it (preview or EAN) asks "„{name}“ ist deaktiviert. Wieder aktivieren und hinzufügen?"; confirming reactivates it and adds the line, cancelling adds nothing; without the right to change articles only "„{name}“ ist deaktiviert und kann nicht erfasst werden." appears (C13). The server refuses a new line with a deactivated article on save and every such line on finalize (409 `articleInactive`, revert drafts included); a line whose article is deactivated later stays editable, is marked "Artikel deaktiviert – bitte entfernen." and blocks "Abschließen". An article with stock cannot be deactivated (FR-044), so a deactivated article never holds stock. The earlier rule that a delivery may add a deactivated article is withdrawn.
- A text lookup needs at least 3 characters ("Bitte mindestens 3 Zeichen eingeben."; an EAN is exempt) and shows at most 20 articles; with more matches the preview says "{n} Treffer, die ersten 20 werden angezeigt. Bitte die Suche genauer fassen." (C14).
- A vendor is deactivated while a delivery draft for it is open: the draft can still be finalized, because goods ordered before were received; a new delivery cannot choose it.
- A location used in a draft is deactivated (only possible when it has no stock): the draft shows a German message and cannot be finalized until the location is replaced or its lines removed.
- An article in a draft is deleted by an Admin: its line is shown as "Artikel gelöscht" and must be removed before finalizing. Articles with finalized movements cannot be deleted (see FR-034).
- Counts: at most three decimal places and at most 99.999,999; counts in deliveries and transfers must be greater than 0; a comma or a point are accepted as decimal separator.
- Two Users finalize different movements for the same article and location at the same moment: both are applied, or the one that would break a stock rule is refused; the stock is never computed from a stale value.
- A draft with no lines is left behind: it stays in "Lagerbewegungen" as an open draft until it is discarded or finalized; finalizing a draft without lines is refused.
- The revert of a correction that itself reverted a movement: allowed; it is a correction of a correction.
- Finalizing takes a moment and the User clicks "Abschließen" twice: the movement is finalized exactly once.
- A person without a role opens a movement address: they see the existing "not enabled" message (feature 001); an address of a movement that does not exist shows a German "not found" message.

## Requirements _(mandatory)_

### Functional Requirements

**Access**

- **FR-001**: "Lagerorte" and "Bewegungsgründe" MUST be maintained by Admins only, in the "Admin" section (sidebar entry, index tile with active count, phone menu sub-entry), following features 002 and 003. Users MUST be able to read active locations and reasons through the data interface; every other master data request from a User MUST be refused.
- **FR-002**: Both roles, Admin and User, MUST be able to create, edit, finalize, discard and revert stock movements and view the movement list, movement pages and their history, and see stock on articles.

**Locations (Lagerorte)**

- **FR-003**: A location MUST have a name and a status (active / deactivated), and a system-assigned identifier that never changes and is never reused.
- **FR-004**: The name MUST be 1 to 100 characters after removing leading and trailing spaces and MUST be unique among all locations (active and deactivated), ignoring capitalisation and leading/trailing spaces. The name MUST be editable.
- **FR-005**: A location MUST be deactivatable only while no article has stock other than 0 at it; otherwise the request MUST be refused with a German message stating the number of articles with stock there. A deactivated location MUST NOT be offered or accepted for new movements or new lines.
- **FR-006**: A location MUST be deletable only while no movement (draft or finalized) refers to it; otherwise the deletion MUST be refused with a German message stating the number of movements and pointing to deactivation.

**Movement reasons (Bewegungsgründe)**

- **FR-007**: A reason MUST have a name and a status, with the same rules for names, editing, deactivating (no stock condition), deleting (only while no movement refers to it) and identifiers as locations (FR-003, FR-004, FR-006).
- **FR-007a**: An Admin-created reason MUST have a setting "Erlaubt bei Korrekturen" with the values both directions (default, also for existing reasons), only increasing, or only decreasing. Changes of it are recorded in the history like name changes. The fixed reasons have no such setting (they count as both) and it MUST NOT be changeable for them.
- **FR-008**: The reasons "Einkauf", "Verkauf", "Umlagerung" and "Storno" MUST always exist, be active and be marked as fixed ("Fest"). They MUST NOT be renamed, deactivated or deleted, neither through the interface nor through the data interface; no other reason may take their names.
- **FR-009**: Deliveries MUST always have the reason "Einkauf" and transfers the reason "Umlagerung", and corrections created by "Stornieren" the reason "Storno", each set by the system and not changeable. Other corrections MUST use an active reason created by Admins; the fixed reasons MUST NOT be chosen for them. Every line's change in such a correction MUST match the direction allowed by its reason (FR-007a); this is checked when entering and again when finalizing, and reverts are not restricted. "Verkauf" is reserved for the later selling feature.

**Master data in general**

- **FR-010**: Both lists MUST follow the master data list pattern of the design guidelines: sorted by name ignoring capitalisation, search field, "Deaktivierte anzeigen" switch (off when opened), row actions, confirmations before deactivating, reactivating and deleting, details page with created/last changed and full history, and the "changed in the meantime" rule of the constitution for every change.
- **FR-011**: The system MUST record exactly one history entry for every successful creation, change, deactivation, reactivation and deletion of a location or reason (when, by whom, old and new values); entries cannot be changed and are kept after deletion.

**Stock**

- **FR-012** *(amended by 017: commission articles have no stock and no movement changes it, FR-014 of 017)*: The stock of an article at a location MUST be the sum of the changes of all finalized movements for that article and location (increases where the location is destination, decreases where it is source). Drafts MUST NOT affect stock. There is no other way to change stock.
- **FR-013** *(amended by 017: no total stock for a commission article, FR-014 and FR-018 of 017)*: The total stock of an article MUST be the sum of its stock over all locations (active and deactivated).
- **FR-014** *(amended by 017: not for a commission article, which is identified as "Kommissionsware" instead, FR-019 of 017)*: The article details page (feature 004) MUST show a "Bestand" block with the stock per location (every location with stock other than 0, deactivated ones marked) and the total, or "Kein Bestand".
- **FR-015** *(amended by 017: "–" for a commission article, which no stock filter other than "Alle" includes, FR-018 of 017)*: The article list and the advanced search results (feature 004) MUST show the total stock in a right-aligned column "Bestand". Whole numbers are shown without decimals, other numbers with up to three decimal places in German format. The article list toolbar MUST offer a quick filter "Bestand" ("Alle", "Mit Bestand": total greater than 0, "Ohne Bestand": total equal to 0; default "Alle"), combined with the other filters and kept in the address (feature 004, FR-022 and FR-025). The advanced search MUST offer the same filter plus a location filter (any location, active or deactivated): articles with stock greater than 0 at that location, with a column for the stock there. The lists are not sortable by stock.
- **FR-016**: Finalizing a transfer or a correction (including a revert) MUST be refused if it would leave the stock of any article at any location below 0, checked against the stock at the moment of finalizing. Deliveries only increase stock. Whether sales may cause negative stock is left to the later selling feature.

**Movements in general**

- **FR-017**: Every movement MUST have a type (delivery, transfer, correction), a status (draft "Offen" or finalized "Abgeschlossen"), a reason, a creation time and a list of lines; source and destination as given in the table in the introduction. A movement has no number: wherever it is named (titles, browser titles, messages, link and button labels), it is named "{Typ} vom {dd.MM.yyyy}, {HH:mm}" after its creation time, for example "Lieferung vom 01.11.2026, 14:32"; the revert note reads "Storno zu Lieferung vom …", the original shows "Storniert durch Korrektur vom …" (link).
- **FR-018**: Counts MUST be numbers with at most three decimal places and an absolute value of at most 99.999,999. When a count with decimal places other than zero is entered, the interface MUST ask for confirmation (FR-019) before keeping it.
- **FR-019**: The decimal confirmation dialog MUST name the article and the entered count; confirming keeps it, declining returns to the field. The confirmation is remembered for that value and asked again only when the value changes.
- **FR-020**: A movement MUST be stored as a draft from the moment it is started. Every change to a draft MUST be saved automatically, without an explicit save action, within 2 seconds of the change; the save state MUST be shown and announced to screen readers; a failed save MUST keep the entered values on screen and offer a retry.
- **FR-021**: Every draft MUST have its own address; reloading, closing and reopening the browser, or opening it on another device MUST show its last saved state. Drafts are shared: every User and Admin MUST be able to see, continue, finalize and discard every draft, regardless of who started it; simultaneous changes are handled by FR-022.
- **FR-022**: Changes to drafts MUST follow the constitution's optimistic concurrency rule; a save based on an outdated state is refused with the German "changed in the meantime" message and the current state is shown.
- **FR-023**: A draft MUST be deletable ("Verwerfen") after a confirmation; it then disappears from the list and its history is kept. Finalized movements MUST NOT be changeable or deletable.
- **FR-024**: Finalizing ("Abschließen") MUST ask for confirmation, stating the number of lines and the total count. The button MUST be disabled while the draft has a problem the editor can see (lines present, each count valid, confirmed and non-zero, a transfer count and a correction's new count within the stock known at entry, all header fields chosen, open server field errors); a muted hint MUST name the first problem. The stock is checked again at that moment (lines present, each count valid and non-zero, active locations, existing articles, stock rules) and the whole movement is either applied or nothing; a refusal MUST name every affected line. A movement MUST be finalized at most once, even under repeated or simultaneous requests.
- **FR-025**: An article MUST appear at most once per movement, except in corrections, where it may appear once per location.
- **FR-026**: Every movement MUST have a history: one entry for its creation, entries for changes (header fields; lines added, changed, removed, with old and new values), one for the finalization or discarding, each with when and by whom. Consecutive autosaves by the same person MUST be combined into one change entry until that person has made no change for 1 minute (or another person changes the draft, or it is finalized or discarded); the entry MUST list every changed field and line with its value before the first and after the last of these saves. A value changed and changed back within one entry is not listed. History entries cannot be changed and are kept after a draft is discarded.

**Article search in movements**

- **FR-027** *(amended by 017: commission articles are neither offered nor accepted in these screens, FR-016 of 017)*: Delivery, transfer and correction screens MUST offer one search field that searches by EAN, manufacturer number and name. Enter MUST start the search immediately. No article number is shown anywhere in the editors.
- **FR-028**: If the input (after removing spaces and hyphens) is a valid EAN (feature 004, FR-015), only an article carrying exactly this EAN MUST be considered; if one is found within the movement's search scope, it MUST be added as a line immediately and focus moved to its count. Otherwise (or when the text search is requested explicitly, `mode=text`) the input MUST be searched as text: articles whose name or manufacturer number contains it (ignoring capitalisation), with results in a preview table from which the User picks one; articles whose manufacturer number equals the input are listed first, then the others by name. If the input has EAN length (8, 12 or 13 digits) but a wrong check digit, it MUST NOT be searched and the German message "{input} ist keine gültige EAN." MUST be shown inline, without a create offer.
- **FR-029**: In deliveries the search scope MUST be the articles of the movement's vendor; in transfers and corrections all articles. Deactivated articles MUST be found and marked; they get no new movements without being reactivated first (C13). Text lookups MUST need 3 characters and return at most 20 articles (C14).
- **FR-030**: In deliveries, when no article is found, the interface MUST offer to create a new article. For a valid EAN without article a dialog offers "Nach Name oder Herstellerartikelnummer suchen" (the same input as text search), "Neuen Artikel mit dieser EAN anlegen" and "Abbrechen". For a text input without match, or when the User rejects all preview results, the two buttons "Neuer Artikel mit Name „{input}“" and "Neuer Artikel mit Herstellerartikelnummer „{input}“" MUST be offered. The article form opens with the vendor preset and the chosen field (EAN, name or manufacturer number) preset; after saving, the new article MUST be added to the delivery as a line and the User returned to the delivery. Creation MUST NOT be offered when the EAN belongs to another vendor's article; the message then names the article and its vendor. In transfers and corrections creating articles MUST NOT be offered; a miss reads "Kein Artikel gefunden.".

**Delivery (Lieferung erfassen)**

- **FR-031**: A delivery MUST have exactly one vendor (active when chosen) and one or more active locations, chosen before articles can be added; the locations can be changed while it is a draft (removing a location removes its counts after confirmation). The vendor MUST NOT be changeable while the delivery has lines (removing all lines unlocks it), every line's article MUST belong to the delivery's vendor, and saving and finalizing MUST refuse a mismatch (an article can be moved to another vendor after it was added), naming the lines. Each line MUST have one count per chosen location, each empty, 0 or greater than 0, and a total greater than 0.

**Transfer (Umlagern)**

- **FR-032**: A transfer MUST have one active source and one different active destination location. Each line MUST have one count greater than 0 that does not exceed the article's stock at the source; the stock at the source MUST be shown per line, and the check MUST be made while entering and again when finalizing. The source and the destination MUST NOT be changeable while the transfer has lines (removing all lines unlocks them); the server MUST refuse such a change on save.

**Correction (Korrektur)**

- **FR-033**: A correction MUST have one reason (FR-009) and lines of article, active location and change. For each line the current stock at that location MUST be shown and the User MUST be able to enter either the new count or the change, the other being calculated. A change of 0 MUST NOT be finalized, and a new count MUST NOT be below 0 (FR-016). When the stock changed since a line entered as new count was entered, the change MUST be recalculated and confirmed again on finalizing. The reason and the location MUST be chosen before articles can be added and MUST NOT be changeable while the correction has lines (removing all lines unlocks them); the server MUST refuse such a change on save. Revert drafts are covered by the same rule.
- **FR-034**: An article that has finalized movements MUST NOT be deletable (this extends feature 004, FR-003); the refusal MUST state the number of movements and point to deactivation.

**Movement list and revert (Lagerbewegungen)**

- **FR-035** *(amended by 017: sales and cancellations of commission articles are listed as well, marked as having no stock effect, FR-015 of 017)*: "Lagerbewegungen" MUST list all movements with date, type, source, destination, reason and article count (sum of counts; for corrections of absolute changes) and no number column, in two sections: "Offen" (all open drafts, newest created first, not paged) above "Abgeschlossen" (finalized movements, newest finalized first, paged by 50); ties are ordered by id. The date cell links to the movement. Filters for type, reason, source (location or vendor) and destination (location) are kept in the page address and apply to both sections; there is no status filter (the API parameter `status` may stay for other clients, the page does not send it).
- **FR-036**: Every movement MUST have a page with all its data, lines and history; drafts MUST open in their entry screen. The page shows a status badge next to the title: "Offen" (draft editor), "Abgeschlossen", or "Storniert" once a finalized revert exists.
- **FR-037**: A finalized, not yet reverted movement MUST offer "Stornieren", which creates a correction draft with the reason "Storno", containing the exact opposite change for every article and location the movement changed, linked to the original; its lines can be adjusted before finalizing. The original MUST show the link to its revert and MUST NOT offer "Stornieren" again while a revert draft or a finalized revert exists; discarding the revert draft makes "Stornieren" available again.

**Start page**

- **FR-038**: The start page MUST show, for both roles, the tiles "Lieferung erfassen", "Umlagern", "Korrektur" and "Lagerbewegungen", each with an icon, a German title and a one-line description, laid out like the admin index tiles; the "Lagerbewegungen" tile MUST show the number of open drafts. Without at least one active location, the three entry tiles MUST say so (with a link to "Lagerorte" for Admins) instead of starting a movement.

**General**

- **FR-039**: All screens MUST follow `.specify/memory/design-guidelines.md` (layout, colours, status bar, dialogs, accessibility, keyboard-only use, phone layout from 360 px without horizontal scrolling) and use German texts; names in the data interface and stored data are English. From 768 px the header and the sidebar stay in place and only the main content scrolls; on phones the header stays at the top.
- **FR-040**: Every rule above MUST be enforced by the data interface as well, not only by the screens, including at simultaneous requests.
- **FR-041**: The article details page (feature 004) MUST arrange its data in labelled groups ("Artikel", "Preise", "EANs") in a responsive grid and offer, below "Bestand", the collapsible sections "Lagerbewegungen" and "Verlauf", both collapsed on opening. "Lagerbewegungen" is shown only with `stockMovements.view`, is loaded when first expanded and lists the finalized movements that changed the article's stock, newest first, one row per movement and location (Datum, Art, Grund, Lagerort, Änderung, link), 50 per request with "Weitere laden".
- **FR-042**: The admin tiles of all master data (including "Lagerorte" and "Bewegungsgründe") MUST show the count line "{n} aktiv" for every n.
- **FR-043**: Articles MUST carry the optional manufacturer number of feature 004 (FR-004 as amended); the lookup of the movement editors matches it (FR-028). The system-assigned article number no longer exists in the interface or the data interface.
- **FR-044**: Deactivating an article whose total stock is not 0 MUST be refused (extends feature 004, FR-008), checked in the same transaction as the deactivation; the refusal states the stock. Reactivating and editing are unaffected.

### Key Entities _(include if feature involves data)_

- **Location (Lagerort)**: A place where goods are kept. Name (unique), status, created/last changed, history.
- **Movement reason (Bewegungsgrund)**: Why stock changes. Name (unique), status, allowed correction direction, fixed flag ("Einkauf", "Verkauf", "Umlagerung", "Storno" cannot be changed or deleted), created/last changed, history.
- **Stock movement (Lagerbewegung)**: Type (delivery, transfer, correction), creation time (it names the movement), status (draft, finalized), reason, vendor (delivery), source and destination locations (delivery: destinations; transfer: one source and one destination), lines, created/last changed/finalized (when, by whom), link to the movement it reverts or is reverted by, history.
- **Movement line**: One article in a movement: for deliveries a count per destination location, for transfers one count, for corrections one location and a signed change (with whether it was entered as new count or as change).
- **Stock (Bestand)**: Derived per article and location from finalized movements; total per article is the sum over locations.
- **Movement history entry**: Created, changed (with old/new values), finalized, discarded: when and by whom.
- **Article (feature 004)**: Gains its stock per location and total and the list of its finalized stock movements; has the optional manufacturer number and no article number; cannot be deleted once it has finalized movements and cannot be deactivated while it has stock.
- **Vendor (feature 002)**: Source of deliveries; filters the article search in a delivery.

## Success Criteria _(mandatory)_

### Measurable Outcomes

- **SC-001**: Adding an article to a delivery by scanning its EAN takes under 1 second from the scanner's Enter to the focused count field for 95 % of scans, at 5.000 articles.
- **SC-002**: A User can record a delivery of 20 articles with known EANs into two locations in under 5 minutes.
- **SC-003**: After a reload, browser restart or device change, 100 % of draft changes made more than 2 seconds before are present.
- **SC-004**: For every article and location, the shown stock equals the sum of finalized movements in 100 % of test cases, including simultaneous finalizations; drafts never change the shown stock.
- **SC-005**: No transfer can be finalized that takes more than the available stock at its source, including under simultaneous finalizations.
- **SC-006**: Reverting a finalized movement and finalizing the prepared correction restores every affected stock count to its value before the original movement in 100 % of test cases (when nothing else changed meanwhile), and no transfer or correction ever leaves a stock count below 0.
- **SC-007**: The movement list and article list with stock column and stock filter show their results within 1 second for 95 % of requests at 5.000 articles and 10.000 movements.
- **SC-008**: Every movement's history shows its creation, every change and its finalization or discarding, with who and when; nothing is lost or altered.
- **SC-009**: Every new screen passes the accessibility checks of the design guidelines (no automated violations, keyboard-only use, 360 px without horizontal scroll).

## Assumptions

- Roles: master data is Admin-only like all other master data; movements are everyday shop work and open to both roles, like articles.
- German names: the master data list is "Bewegungsgründe"; movement types are "Lieferung", "Umlagerung", "Korrektur"; statuses "Offen" and "Abgeschlossen"; actions "Abschließen", "Verwerfen" and "Stornieren". Exact texts are fixed in the plan's UI contract.
- Returns from customers, broken goods, donations and stock counts are recorded as corrections with an Admin-defined reason (for example "Retoure", "Bruch", "Spende", "Inventur"). A reason may restrict corrections to increasing or decreasing (FR-007a); otherwise the sign of each line's change decides.
- "Verkauf" is created now as a fixed reason so later selling can use it; this feature creates no sales movements and has no sales screen.
- The movement's date is the time of finalizing; there is no separate booking date to enter, and back-dating is not supported.
- A delivery has no delivery note number, prices or order reference in this feature; buying prices stay on the article (feature 004).
- Scanning an article that is already in the movement does not increase its count automatically; the User enters counts by hand. (A "scan adds 1" mode could be added later.)
- Deactivating a location is only possible when it is empty, so stock never stays "stuck" at a location that cannot be chosen; deactivated reasons simply cannot be chosen any more.
- The article details page shows stock per location and, in a collapsible section, the article's finalized movements (FR-041); the movement list can be filtered by location and vendor. A per-article filter of the movement list is not needed.
- Counts are stored exactly as entered (no rounding); units (pieces, metres, kg) are not modelled; the decimal confirmation guards against accidental decimals.
- Expected volume: about 5.000 articles, 2 to 5 locations, about 5 Admin-created reasons, about 10.000 movements (typically a few to a few dozen lines, rarely a few hundred); a few simultaneous users.
