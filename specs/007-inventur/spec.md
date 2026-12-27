# Feature Specification: Inventory Count (Inventur)

**Feature Branch**: `claude/inventur-inventory-management-96ba2d`

**Created**: 2026-11-07

**Status**: Draft

**Input**: User description: "We want to be able to take an inventory ("Inventur") at various intervals, usually once per year. This functionality should go into a separate section of Kilian, called "Inventur". Admins can start a new inventory run, users can only add and remove articles to an existing inventory run. When starting an inventory run, the admin has to specify: The location that is being counted and the effective inventory date. An inventory run can be closed and re-opened, articles can only be added when the run is open (=active). The icons for deactivate and reactivate should be re-used. The admin should see a list of all inventory runs which contains the date, the location, the number of articles, the inventory value and the status. The action column should contain the edit and open/close icons. Above the table, there's the add option to add new inventory runs. Users get the same list but: only the open inventory runs and they do not get the permission to open/close runs or create new ones. When editing an inventory run, users get a simple input mask that looks up articles by EAN, similar to the shipment dialog. There is an EAN input box which is always focussed and a checkbox for "Automatikmodus". When auto mode is disabled and no match is found by EAN, the user is offered the option to use the advanced search (re-use from article management) to find the article in a modal. When auto mode is enabled, a non-match by EAN immediately produces an error (snackbar and sound). When successful, the auto mode adds one count of the article with the valuation (if present) or EK netto price as valuation (default) to the inventory. When auto mode is disabled, a modal opens that shows the article details (compact) and the vendor calculation and provides a focused input box for the amount of articles. The valuation is shown in a second box and can be edited by the user if desired. Next to the valuation is a checkbox with the text "Bewertung merken". When checked, the adjusted valuation is stored on the article itself (add to the article details page and make it editable there as well). If a valuation is stored on the article, it is used for all future inventory entries instead of the EK netto. Pressing enter automatically saves the inventory line. It is important to have this interface completely keyboard-controllable and the auto mode work with a barcode scanner as only input device as inventory taking is all about speed. The user needs to get both visual and auditive feedback about the success / lack thereof when adding an article to the inventory. In the inventory run view, below the input box needs to be a table that shows the last inventory entries in chronologically descending order. Add pagination. The table should show the article name, vendor, EK price, valuation, count and offer an edit button (to adjust count and/or valuation like without auto mode) and a delete button to delete that inventory line. For each run, there also needs to be a summary page that shows all articles that currently have stock at the location (positive or negative), their vendor, calculation, valuation / EK Netto depending on what is available (indicate which one it is), the stock count, the inventory count and the difference. Important: The stock count needs to be taken with the inventory date and 23:59:59 as timestamp. If there already were other transactions after that time, they are not considered for the "stock" count and the difference. There need to be filters per column, plus a three-way toggle "alle anzeigen" (shows all entries) "nur Differenzen anzeigen" (hides all articles where the counts match) and "nur Fehlende anzeigen" which hides all articles that have a inventory count > 0. On this page, an admin can close an inventory run. Once the run is closed, they get an additional button "Differenzen ausbuchen". When pressed, the admin gets a confirmation dialog that shows a summary of the number of articles being corrected and the total valuation change the correction would cause. If the user confirms, a correction with the reason "Inventur" (system reason) is applied with the inventory date and 23:59:59 as time to each article where there are differences. After applying, the inventory run still needs to show the old count, new count and the correction applied. Once this is done, the inventory run cannot be re-opened, the admin is made aware of this beforehand."

## Clarifications

### Session 2026-11-07

- Q: Does a repeated scan of the same article create a new entry or add to the existing one? → A: Every scan creates its own entry; the evaluation adds them up.
- Q: Which valuation applies, and what does "Bewertung merken" change? → A: A valuation changed without "Bewertung merken" applies to that one entry only (for example a slightly damaged piece). A remembered valuation is stored on the article and also applies to the article's entries in all currently open runs (for example an article that is out of fashion); individually adjusted entries keep their own valuation, and any entry can still be adjusted further without remembering.
- Q: What if a booking dated at the Stichzeitpunkt would push stock below 0 at a later moment? → A: Booking is allowed; the confirmation dialog warns and lists the affected articles.
- Q: What does "Bestand" show before the Stichzeitpunkt? → A: The current stock; it freezes once the Stichzeitpunkt has passed.
- Q: When may a run be closed? → A: Only after its Stichzeitpunkt: a run for 31.12. can be closed from 01.01. (00:00 local time) on. As booking needs a closed run, differences are always booked after the Stichzeitpunkt.
- Q: When are date and location locked? → A: As soon as the run has its first entry; neither can be changed afterwards.
- Q: What happens to valuations when a closed run is reopened? → A: Entries that are not individually adjusted take the articles' current default valuations again. If any would change, the Admin sees a warning with the affected articles before confirming; otherwise no warning is shown.
- Q: Does an existing Admin-created reason "Inventur" need migrating? → A: No; the database is empty, the fixed reason is simply added.
- Q: (planning review) How are articles with negative stock found, now that bookings can make stock negative? → A: The article list's "Bestand" filter gets a fourth option "Negativer Bestand" (total below 0).
- Q: (planning review) How do people scan on a phone without a barcode scanner? → A: The EAN field of the inventory and the search field of the stock movement editors (feature 005) get a camera scanner.

## User Scenarios & Testing _(mandatory)_

Once a year (sometimes more often) the shop counts what is physically at a location and compares it with the stock Kilian has recorded (feature 005). This feature adds a new main section "Inventur" next to the existing sections.

An inventory run ("Inventur") belongs to exactly one location and has an inventory date ("Stichtag"). All stock comparisons use the end of that day, **{Stichtag} 23:59:59** (local time of the shop), the "Stichzeitpunkt": only finalized movements up to that moment count; movements after it are ignored. Before the Stichzeitpunkt is reached, the comparison uses the current stock, which then freezes once the Stichzeitpunkt has passed. A run has one of three statuses:

| Status | German | Who sees it | What can happen |
|--------|--------|-------------|-----------------|
| Open | Offen | Admins and Users | Count entries are added, changed and deleted; Admins may close it |
| Closed | Geschlossen | Admins only | Read-only; Admins may reopen it or book the differences |
| Booked | Ausgebucht | Admins only | Read-only forever; shows the corrections that were applied |

People count by scanning or typing an article's EAN. Each recorded count is a **count entry** ("Zählposition"): one article, a count and a unit valuation ("Bewertung", in euros). Articles gain an optional stored valuation; when it is set it is the default valuation for new count entries, otherwise the article's net buying price ("EK netto") is.

### User Story 1 - Start and manage inventory runs (Priority: P1)

An Admin prepares the annual count. In "Inventur" they choose "Neue Inventur", pick the location "Laden" and the date 31.12.2026, and save. The run appears in the list as "Offen". Later they close it, reopen it because a shelf was forgotten, and close it again.

**Why this priority**: Nothing can be counted without a run; it is the frame for every other story.

**Independent Test**: As an Admin, create a run for "Laden" on 31.12.2026, check the list row (date, location, 0 articles, 0,00 €, "Offen"), close it and reopen it with the icon actions, try to create a second run for "Laden" while the first is not booked (refused). As a User, check that only open runs are listed and that no create, close or reopen action is offered.

**Acceptance Scenarios**:

1. **Given** a signed-in Admin or User, **When** they open Kilian, **Then** the main navigation offers a new section "Inventur" (with its own icon, also in the phone menu); opening it shows the list of inventory runs.
2. **Given** an Admin in "Inventur", **When** the list is shown, **Then** it shows every run (all statuses) with the columns "Stichtag" (dd.MM.yyyy), "Lagerort", "Artikel" (number of distinct articles counted), "Inventurwert" (sum of count × valuation of all entries, in euros), "Status" (as text: "Offen", "Geschlossen", "Ausgebucht") and an actions column; newest inventory date first, ties by location name. Above the table the toolbar of the design guidelines offers the add button "Neue Inventur".
3. **Given** "Neue Inventur", **When** the Admin chooses an active location and a date and saves, **Then** the run is created with status "Offen" and appears in the list; both fields are required.
4. **Given** a location that already has a run that is not booked ("Offen" or "Geschlossen"), **When** an Admin tries to create another run for it, **Then** it is refused with a German message naming the existing run ("Für „Laden“ gibt es bereits die Inventur zum 31.12.2026."). Likewise, the date of a new or changed run must lie after the date of the location's last booked run ("Der Stichtag muss nach dem 31.12.2025 liegen, dem Stichtag der letzten ausgebuchten Inventur für „Laden“."), so a booking never changes the stock on which an earlier booking was based.
5. **Given** a row, **When** the Admin uses the actions, **Then** an edit action (pencil, as in the other lists) opens the run, an open run offers "Schließen" with the existing deactivate icon and colour (disabled until the Stichzeitpunkt has passed, with the hint "Schließen ist ab dem {Stichtag + 1 Tag} möglich."), a closed run offers "Wieder öffnen" with the existing reactivate icon and colour, each after a confirmation; a booked run offers neither (only the edit action, which opens it read-only).
6. **Given** a signed-in User, **When** they open "Inventur", **Then** the same list shows only open runs, without the add button and without close/reopen actions; the data interface refuses creating, closing, reopening and booking runs for Users, and refuses a User's access to closed or booked runs.
7. **Given** an open run without entries, **When** an Admin changes its location or date (edit form), **Then** the change is saved; once the run has at least one entry, neither the location nor the date can be changed (the edit form shows both read-only with the note "Ort und Stichtag sind festgelegt, sobald gezählt wurde."), and the data interface refuses such a change. Deleting all entries unlocks them again.
8. **Given** a run that has no entries and is not booked, **When** an Admin deletes it after a confirmation, **Then** it is gone; a run with entries or a booked run cannot be deleted.

---

### User Story 2 - Count articles quickly with a barcode scanner (Priority: P2)

A User stands at the shelves with a handheld scanner. They open the open run for "Laden", tick "Automatikmodus" and scan every piece: each scan adds one piece with a short success tone and a green confirmation, without touching the keyboard or mouse. A product without a known barcode produces an error tone and a red message, and the next scan works right away.

**Why this priority**: Speed is what decides whether the count can be done in one day; scanner-only counting is the core of the feature.

**Independent Test**: In an open run, enable "Automatikmodus", scan (type + Enter) a known EAN three times, check three new entries of count 1 each with the default valuation at the top of the table, a success message and tone each time; scan an unknown EAN, check the error message and tone and that the field is empty and focused for the next scan; reload the page and check "Automatikmodus" is still enabled.

**Acceptance Scenarios**:

1. **Given** an open run, **When** a User or Admin opens it, **Then** the page shows the run's location and date as title, the EAN input field (focused), the checkbox "Automatikmodus", and below them the table of the latest entries.
2. **Given** the run page, **When** focus would otherwise be left on the page (after saving, after closing a dialog, after an error, after clicking into empty space), **Then** focus returns to the EAN field, so a scanner always types into it; it never leaves the field except when the person deliberately moves it (tabbing to the checkbox, the table or a link).
3. **Given** "Automatikmodus" is on, **When** an EAN of an article is entered and Enter is pressed, **Then** a new entry with count 1 and the article's default valuation (stored valuation if set, otherwise EK netto) is saved, shown at the top of the table, the field is cleared, a success message naming the article ("„Duftkerze Vanille“ +1") is shown in the status bar and a success tone plays.
4. **Given** "Automatikmodus" is on, **When** the entered EAN matches no article (or is not a valid EAN), **Then** no entry is saved, an error message ("Kein Artikel mit der EAN {ean} gefunden." or "{input} ist keine gültige EAN.") is shown in the status bar, an error tone plays that is clearly different from the success tone, and the field is cleared and focused for the next scan.
5. **Given** the EAN belongs to a deactivated article, **When** it is scanned in auto mode, **Then** the entry is saved like any other (counting what is physically there is always allowed) and the success message adds "(deaktiviert)".
6. **Given** a scan is still being saved, **When** further scans arrive, **Then** they are processed in the order they were scanned, none is lost or saved twice, and each gets its own feedback.
7. **Given** the checkbox "Automatikmodus", **When** the User toggles it (mouse, Space, or keyboard shortcut), **Then** the mode changes immediately and is remembered on this device for the next visit; focus returns to the EAN field.
8. **Given** a run that an Admin closed while a User is counting, **When** the User's next entry is saved, **Then** it is refused with a German message that the inventory is closed, an error tone plays, and the page switches to read-only.

---

### User Story 3 - Count with details and valuation (manual mode) (Priority: P3)

For goods that are counted in bulk (a box of 24 candles) or where the value has dropped, the User turns "Automatikmodus" off. After scanning, a dialog shows the article in short, its vendor's calculation factor, a count field (focused) and the valuation. The User types 24, adjusts the valuation for this old stock from 4,20 € to 2,00 €, ticks "Bewertung merken" and presses Enter. For a product whose barcode is unreadable they use the advanced search instead.

**Why this priority**: Needed for bulk counts and devaluation, but less frequent than single scans.

**Independent Test**: With auto mode off, scan a known EAN, check the dialog content and that the count field is focused, type 24, Tab, change the valuation, tick "Bewertung merken", press Enter, and check the new entry (24, 2,00 €) and the stored valuation on the article's details page; scan an unknown EAN and find the article through the offered advanced search; do all of it with the keyboard only.

**Acceptance Scenarios**:

1. **Given** "Automatikmodus" is off, **When** a known EAN is entered and Enter pressed, **Then** a dialog opens showing the article compactly (name, vendor, manufacturer number, category, EK netto, VK brutto, "Deaktiviert" where it applies), the vendor's calculation factor ("Kalkulation"), a count field ("Anzahl", focused and empty), a valuation field ("Bewertung", prefilled with the default valuation and a note whether it comes from the stored valuation or from EK netto) and the checkbox "Bewertung merken" (unticked) next to it.
2. **Given** the dialog, **When** the User presses Enter in any of its fields, **Then** the entry is saved with the entered count and valuation, the dialog closes, the entry is shown at the top of the table, a success message and tone follow, and focus returns to the EAN field. Escape (or "Abbrechen") closes the dialog without saving and returns focus to the EAN field.
3. **Given** the count, **When** it is empty, 0, negative, or not a number, **Then** saving is refused with a German message at the field and an error tone; a count with decimal places must be confirmed as in feature 005 (FR-018, FR-019) before it is saved.
4. **Given** "Bewertung merken" is ticked, **When** the entry is saved, **Then** the entered valuation is also stored on the article as its valuation (recorded in the article's history), is the default for every later count entry of that article, and replaces the valuation of the article's existing entries in all open runs, except entries whose valuation was adjusted individually; entries of closed and booked runs are unchanged. The success message says how many other entries were updated.
5. **Given** "Bewertung merken" is not ticked and the valuation was changed, **When** the entry is saved, **Then** only this entry carries the changed valuation and is marked as individually adjusted ("angepasst", as text in the table); the article is unchanged. Example: a slightly damaged piece is valued at 1,00 € while the others keep 4,20 €.
5a. **Given** an individually adjusted entry, **When** the User edits it and sets its valuation back to the article's current default, **Then** it is no longer marked as adjusted and follows later remembered valuations again.
6. **Given** "Automatikmodus" is off and the entered EAN matches no article, **When** the lookup finishes, **Then** an error tone plays and a dialog says "Kein Artikel mit der EAN {ean} gefunden." and offers "Erweiterte Suche" (default button) and "Abbrechen"; choosing "Erweiterte Suche" opens the advanced search of feature 004 in a dialog (all its criteria; the scanned EAN is not prefilled because it did not match); picking a result opens the count dialog of scenario 1 for that article.
7. **Given** "Automatikmodus" is off, **When** the User enters something that is not an EAN (for example a part of a name) and presses Enter, **Then** the same "no match" dialog of scenario 6 is shown, so the advanced search is always reachable from the field.
8. **Given** every dialog of this story, **When** it is used with the keyboard only, **Then** every field, checkbox, button and result row is reachable with Tab and arrow keys and operable with Enter and Space, with visible focus, as required by the design guidelines.

---

### User Story 4 - Review, correct and delete count entries (Priority: P4)

While counting, the User notices they scanned a box twice. In the table under the input field they find the last entries, newest on top, delete the duplicate, and change the count of another entry from 12 to 10.

**Why this priority**: Mistakes happen at high scanning speed; fixing them must be easy, but it relies on Stories 2 and 3.

**Independent Test**: Add 30 entries, check the table shows the newest first with paging, edit one entry's count and valuation through the edit dialog (keyboard only), delete another after confirmation, and check the run's article count and value in the list follow.

**Acceptance Scenarios**:

1. **Given** a run, **When** its page is shown, **Then** below the input area a table lists its entries newest first with the columns "Artikel" (name, linked to the article), "Lieferant", "EK netto", "Bewertung", "Anzahl", and an actions column with edit (pencil) and delete (bin) icons; it is paged (25 entries per page) with the pagination of the article list, and shows the total number of entries.
2. **Given** a new entry is saved, **When** the table is on page 1, **Then** the entry appears at the top immediately, marked briefly as new (not by colour alone); on another page, the table returns to page 1.
3. **Given** the edit icon of an entry, **When** it is used, **Then** the dialog of Story 3 opens with the entry's count and valuation filled in (count focused and selected) and "Bewertung merken" unticked; Enter saves the changes, with the same rules and feedback as when adding.
4. **Given** the delete icon of an entry, **When** it is used and confirmed, **Then** the entry is removed and a German confirmation is shown; focus returns to the EAN field.
5. **Given** two people change or delete the same entry, **When** the second change is based on an outdated state, **Then** it is refused with the German "changed in the meantime" message and the current state is shown (constitution, concurrency).
6. **Given** a closed or booked run, **When** an Admin opens it, **Then** the input area is not shown and the table offers no edit or delete actions; the page states why ("Die Inventur ist geschlossen." or "Die Inventur ist ausgebucht.").

---

### User Story 5 - Compare counted and recorded stock (Priority: P5)

After counting, the Admin opens the evaluation ("Auswertung") of the run. For every article that had stock at "Laden" at 31.12.2026 23:59:59, or that was counted, it shows vendor, calculation factor, unit value (marked "Bewertung" or "EK netto"), recorded stock, counted quantity and the difference. They switch to "nur Fehlende anzeigen" to see what was not found and filter by vendor.

**Why this priority**: The comparison is the purpose of the inventory, and the basis for booking differences.

**Independent Test**: With recorded stock "Laden": A 10, B 5, C 0 (but counted), D −2 (if possible), a movement of +3 for A finalized on 01.01.2027 (after the date), count A 8 and C 2, open "Auswertung" and check A: stock 10 (not 13), counted 8, difference −2; B: 5, 0, −5; C: 0, 2, +2; then check the three toggle states and each column filter.

**Acceptance Scenarios**:

1. **Given** a run, **When** "Auswertung" is opened from the run page (a link/tab "Erfassung" and "Auswertung" on both pages), **Then** a table shows one row per article that has stock other than 0 at the run's location at the Stichzeitpunkt, or has at least one count entry in the run, with the columns "Artikel", "Lieferant", "Kalkulation", "Wert" (unit value with a text marker "Bewertung" or "EK netto"), "Bestand" (recorded stock at the Stichzeitpunkt), "Gezählt" (sum of the article's entries in the run) and "Differenz" (Gezählt − Bestand, signed, "+2", "−5", "0"); rows ordered by vendor, then article name.
2. **Given** finalized movements after the Stichzeitpunkt, **When** "Bestand" is calculated, **Then** only movements effective up to the Stichzeitpunkt count; the page states the moment ("Bestand zum 31.12.2026, 23:59:59"). While the Stichzeitpunkt has not been reached, "Bestand" is the current stock and the page says so ("Aktueller Bestand – wird am 31.12.2026 um 23:59:59 festgeschrieben").
3. **Given** the three-way toggle "Alle anzeigen" (default) / "Nur Differenzen anzeigen" / "Nur Fehlende anzeigen", **When** a state is chosen, **Then** respectively all rows, only rows with a difference other than 0, or only rows with "Gezählt" equal to 0 are shown; the toggle is a single-choice control operable by keyboard.
4. **Given** the column filters above the table, **When** they are used, **Then** "Artikel" filters by text contained in the name or manufacturer number, "Lieferant" and "Kalkulation" by choosing a value, "Wert" by its basis ("Bewertung", "EK netto"), and "Bestand", "Gezählt" and "Differenz" by a from–to range; filters combine with each other and with the toggle, the count line shows "{n} von {total} Artikeln", and filters and toggle are kept in the page address and cleared by "Filter zurücksetzen".
5. **Given** the evaluation, **When** it is shown, **Then** a summary above the table states the number of articles, the counted value (Σ count × valuation of the entries, so individual adjustments count), the recorded value (Σ Bestand × Wert) and the value of the differences (Σ Differenz × Wert), each for the rows currently shown and for all rows.
6. **Given** an open run, **When** a User opens "Auswertung", **Then** they see it read-only like an Admin, without the close and booking actions.

---

### User Story 6 - Close the run and book the differences (Priority: P6)

The count is complete. On the evaluation page the Admin closes the run; no more entries can be added. They choose "Differenzen ausbuchen": a dialog says that 37 articles will be corrected, the stock value changes by −412,80 €, and that the inventory cannot be reopened afterwards. They confirm. The stock of every article with a difference is set to the counted quantity as of 31.12.2026 23:59:59, and the evaluation now shows old stock, new stock and the correction per article.

**Why this priority**: It closes the loop, making the recorded stock match reality; it depends on all stories above.

**Independent Test**: Using the data of Story 5, close the run, choose "Differenzen ausbuchen", check the dialog (number of articles 3, value change, irreversibility warning), confirm, and check: one correction movement "Korrektur vom 31.12.2026, 23:59" with reason "Inventur" and lines A −2, B −5, C +2 at "Laden"; the article stock at the Stichzeitpunkt equals the counted quantities; the later +3 for A still applies on top (current stock A = 11); the run is "Ausgebucht", cannot be reopened, and its evaluation shows old, new and correction per article.

**Acceptance Scenarios**:

1. **Given** an open run whose Stichzeitpunkt has passed, **When** an Admin chooses "Inventur schließen" on the evaluation page (or the close action in the list) and confirms, **Then** the run becomes "Geschlossen": no entries can be added, changed or deleted, Users no longer see it, and the evaluation stays available to Admins.
1a. **Given** an open run whose Stichzeitpunkt has not passed yet (for example on 31.12.2026 for a run to 31.12.2026), **When** an Admin tries to close it, **Then** the action is disabled with the hint "Schließen ist ab dem 01.01.2027 möglich." and the data interface refuses it.
2. **Given** a closed run, **When** an Admin chooses "Wieder öffnen" and confirms, **Then** it is "Offen" again with all its entries, and every entry that is not individually adjusted takes its article's current default valuation (stored valuation, otherwise EK netto).
2a. **Given** a closed run in which at least one such entry would get a different valuation (the article's valuation or EK netto changed while the run was closed), **When** the Admin chooses "Wieder öffnen", **Then** the confirmation dialog additionally warns "Beim Wiederöffnen werden die Bewertungen folgender Artikel aktualisiert:" and lists each affected article with old and new valuation; when no valuation would change, the plain confirmation is shown without this warning.
3. **Given** a closed run, **When** the evaluation is shown to an Admin, **Then** it offers the button "Differenzen ausbuchen" (a closed run is always past its Stichzeitpunkt).
4. **Given** "Differenzen ausbuchen", **When** it is chosen, **Then** a confirmation dialog shows the number of articles that will be corrected (rows with a difference other than 0), the total change of value (Σ Differenz × Wert, signed, in euros), and the warning "Danach kann die Inventur nicht mehr geöffnet werden."; the confirm button reads "Differenzen ausbuchen", cancel leaves everything unchanged.
4a. **Given** movements effective after the Stichzeitpunkt, **When** the booking would leave the stock of an article at the location below 0 at any later moment (for example 10 on 31.12, count 8, 9 moved out on 02.01: −1 afterwards), **Then** the dialog additionally shows a warning listing those articles with their lowest resulting stock; the Admin may still confirm, and the stock then becomes negative.
5. **Given** the Admin confirms, **When** the booking is carried out, **Then** one finalized correction movement (feature 005) with the fixed reason "Inventur" is created for the run's location, with one line per article with a difference, whose change is Gezählt − Bestand (as recalculated at this moment). It is effective at the Stichzeitpunkt, so the stock at that moment equals the counted quantity of every article. The run becomes "Ausgebucht" and its "Bestand" is frozen at the values used; all of it happens completely or not at all, and at most once even under repeated requests.
6. **Given** the recorded stock at the Stichzeitpunkt has changed since the dialog was opened (for example a movement was reverted), **When** the Admin confirms, **Then** the booking uses the recalculated differences only after showing the Admin the new numbers and asking again.
7. **Given** a booked run, **When** its evaluation is opened, **Then** it shows per article "Bestand alt" (recorded stock at the Stichzeitpunkt before booking), "Bestand neu" (counted quantity), "Korrektur" (the applied change) and the unit value used, frozen as booked, with a link to the correction movement; it offers no reopen action anywhere, and the data interface refuses reopening and changing it.
8. **Given** the movement list and article pages of feature 005, **When** the inventory correction is shown, **Then** it appears as "Korrektur vom {Stichtag}, 23:59" with reason "Inventur" and a link back to the run ("Inventur Laden zum 31.12.2026"); it can be reverted ("Stornieren") like any correction, which does not reopen the run.

### User Story 7 - Scan with the phone camera (Priority: P7)

A helper counts the shelves in "Keller" with a phone and no barcode scanner. Next to the EAN field they tap the camera button, allow camera access once, and hold the phone over each article: in "Automatikmodus" every recognised barcode counts one piece with the same tone and message as a hand scanner, and the camera stays open for the next article. The same camera button helps when a delivery is unpacked away from the counter.

**Why this priority**: It makes counting and receiving goods possible on any phone, but a hand scanner remains the fastest input and everything else works without it.

**Independent Test**: On a phone (or a browser with a test camera image), open an open run, tap "Mit Kamera scannen", allow access, show an EAN-13 barcode: in auto mode one entry is added and the camera stays open; show the same barcode again after the pause and a second entry is added; in manual mode the camera closes and the count dialog opens. In a delivery editor, scanning a barcode with the camera adds the line as typing the EAN and Enter would. Deny camera access and check the German message and that typing still works.

**Acceptance Scenarios**:

1. **Given** the EAN field of an open run, or the search field of a delivery, transfer or correction editor (feature 005), **When** the device has a camera and the browser can use it, **Then** a camera button "Mit Kamera scannen" is shown next to the field; on devices without a camera or browser support it is not shown.
2. **Given** the camera button, **When** it is used, **Then** a full-screen camera view opens with the rear camera, a frame showing where to hold the barcode, a close button ("Kamera schließen", also Escape) and, where the device supports it, a light switch ("Licht"); the browser asks for camera access the first time.
3. **Given** the camera view, **When** an EAN-8, EAN-13 or UPC-A barcode is recognised, **Then** its digits are processed exactly as if they had been typed into the field followed by Enter, and a short visual confirmation shows the recognised digits.
4. **Given** the inventory in "Automatikmodus", **When** a barcode is recognised, **Then** the camera stays open, the entry is added with the usual tone, and the status message (success or error) is shown on top of the camera view for its usual time, without covering the frame; the same barcode is accepted again only after it has left the view or after a pause of 1,5 seconds, so one held article is not counted repeatedly.
5. **Given** the inventory with "Automatikmodus" off, **When** a barcode is recognised, **Then** the camera pauses (switched off) and the flow continues as after typing (count dialog, or no-match dialog with the advanced search); **When** the entry has been saved, **Then** the camera view opens again by itself for the next article. When the dialog is cancelled (Escape, "Abbrechen") the camera stays closed and focus returns to the EAN field.
5a. **Given** a stock movement editor, **When** a barcode is recognised, **Then** the camera closes and the flow continues as after typing (new line with focus on its count, lookup preview, or the editor's messages).
6. **Given** camera access is refused or the camera cannot be started, **When** the camera button is used, **Then** a German message explains it ("Kein Kamerazugriff. Bitte den Zugriff in den Browsereinstellungen erlauben.") and the field keeps working with typing and hand scanners.
7. **Given** the camera view is closed, **When** it closes, **Then** the camera is switched off and focus returns to the field.

### Edge Cases

- A barcode scanner sends digits and Enter faster than a person types; several scans can arrive before the first save has finished: all are saved in order, none is merged or lost (Story 2, scenario 6).
- The same article is scanned several times: each scan is its own entry (a single wrong scan is undone by deleting its row); the evaluation adds them up.
- An article has several EANs: any of them finds it. An EAN that belongs to no article in auto mode is an error; Kilian does not offer to create articles from the inventory.
- A count entry's valuation differs from the article's current value (adjusted individually, or the article is in a closed or booked run when its valuation changes): the entry keeps its valuation; the run's Inventurwert and the counted value use the entries' valuations, while the evaluation's "Wert" column and the value of the differences use the article's current value.
- The article's valuation is changed in the article form (not through "Bewertung merken"): the same rule applies as for remembering, so entries of open runs that are not individually adjusted follow it. A change of EK netto on an article without stored valuation also updates those entries, because EK netto is then their default.
- A movement effective after the Stichzeitpunkt has taken stock out of the location (for example a transfer of 9 out of 10 on 02.01.); booking a −2 correction at the Stichzeitpunkt leaves the current stock at −1, which feature 005 otherwise never allows for corrections: the booking dialog warns and lists these articles, and the Admin decides (Story 6, scenario 4a).
- An article is counted but has no stock and was never at this location: it is listed with Bestand 0 and a positive difference; booking increases its stock.
- An article has negative recorded stock at the Stichzeitpunkt: it is listed; when it is not counted the difference is positive and booking sets the stock to 0.
- An article was deactivated or its vendor deactivated: counting, evaluation and booking work unchanged; the article is marked "Deaktiviert". An article with count entries in a run that is not booked cannot be deleted.
- The location is deactivated: impossible while it has stock (feature 005); a run for an empty, deactivated location can still be completed and booked. New runs need an active location.
- A run was created with the wrong date or location and already has entries: the entries must be deleted first; there is no way to move entries between runs.
- A count with decimal places is entered in manual mode: confirmation as in feature 005; auto mode always adds exactly 1.
- Counts and valuations at the limits: count greater than 0, at most 99.999,999 with at most three decimal places (as feature 005); valuation from 0,00 € to 99.999,99 € with two decimal places (0 for worthless goods).
- The device has no sound or it is muted: the visual feedback alone remains complete; the tones never carry information that is not also shown.
- Two Admins book the same run at the same time: it is booked exactly once; the second gets a German message that it is already booked.
- An Admin closes a run while a User has the count dialog open: saving is refused with a German message and an error tone (Story 2, scenario 8).
- A User opens the address of a closed or booked run: they see a German message that the inventory is not open, with a link to the list.
- The camera recognises a barcode that is not an EAN-8, EAN-13 or UPC-A (for example a QR code): it is ignored. A recognised EAN with a wrong check digit is not possible (the recogniser checks it), so camera scans never produce "keine gültige EAN".
- The phone is locked or the page is left while the camera view is open: the camera is switched off; it is not reopened automatically.
- The page is not served over a secure connection (only possible in local development): the camera button is not shown.
- Bookings can make stock negative: such articles are found with the article list's filter "Negativer Bestand".

## Requirements _(mandatory)_

### Functional Requirements

**Access and navigation**

- **FR-001**: Kilian MUST have a main section "Inventur" for both roles (navigation entry with icon, phone menu), whose start page is the list of inventory runs.
- **FR-002**: Only Admins MUST be able to create, change, delete, close, reopen and book runs and to see closed and booked runs. Users MUST see open runs only and MUST be able to add, change and delete count entries in open runs and view their evaluation. The data interface MUST enforce this for every request (deny by default).

**Inventory runs**

- **FR-003**: A run MUST have a location (active when chosen), an inventory date, a status ("Offen", "Geschlossen", "Ausgebucht"), created/last changed (when, by whom) and a history of its creation, changes, closing, reopening and booking. Its Stichzeitpunkt is the inventory date at 23:59:59 local time of the shop.
- **FR-004**: A location MUST have at most one run that is not booked, and a run's date MUST lie after the date of every booked run of the same location. Location and date of a run MUST NOT be changeable once it has at least one entry. A run MUST be deletable only while it has no entries and is not booked.
- **FR-005**: The run list MUST show Stichtag, Lagerort, Artikel (number of distinct counted articles), Inventurwert (Σ count × valuation of the entries) and Status (as text) with edit and close/reopen actions as described in Story 1, using the existing deactivate and reactivate icons for close and reopen, and the toolbar add button "Neue Inventur" for Admins; Users see only open runs and no add, close or reopen actions.
- **FR-006**: Closing and reopening MUST ask for confirmation. A run MUST NOT be closed before its Stichzeitpunkt has passed (from the day after the inventory date, local time). Reopening MUST set every entry that is not individually adjusted to its article's current default valuation; when this changes any valuation, the reopen confirmation MUST list the affected articles with old and new valuation, otherwise it shows no such warning. A booked run MUST NOT be reopened or changed in any way; the booking confirmation MUST say so beforehand.

**Counting**

- **FR-007**: An open run's page MUST offer an EAN input field that has focus when the page opens and gets it back after every save, dialog, message and click outside an interactive element, and a checkbox "Automatikmodus" whose state is remembered per device.
- **FR-008**: The lookup MUST find an article by any of its EANs (after removing spaces and hyphens, as in feature 004), including deactivated articles, across all vendors, within the response times of SC-001.
- **FR-009** *(amended by 017: a commission article is refused with the reason, nothing saved, FR-017 of 017)*: In auto mode a found EAN MUST immediately save an entry with count 1 and the article's default valuation; a miss or an invalid EAN MUST save nothing and give error feedback (FR-012). Scans MUST be processed strictly in order, each exactly once.
- **FR-010** *(amended by 017: a commission article is refused with the reason, also when picked through the advanced search, FR-017 of 017)*: In manual mode a found EAN MUST open the count dialog (Story 3, scenario 1); a miss or any non-EAN input MUST offer the advanced search of feature 004 in a dialog, from which a picked article opens the count dialog. Enter MUST save the entry from any field of the count dialog; Escape MUST cancel.
- **FR-011**: A count MUST be greater than 0 with at most three decimal places and at most 99.999,999; decimal counts MUST be confirmed as in feature 005 (FR-018, FR-019). A valuation MUST be from 0,00 to 99.999,99 € with at most two decimal places.
- **FR-012**: Every attempt to add or change an entry MUST give both visual feedback (a status bar message naming the article and count, or the reason of the failure, announced to screen readers) and an audible tone, one for success and a clearly different one for failure. Sound MUST never be the only cue.
- **FR-013**: The whole counting workflow (field, checkbox, dialogs, advanced search, table, paging, edit, delete) MUST be fully operable with the keyboard only; auto mode MUST be fully operable with a barcode scanner (digits + Enter) as the only input device, without any confirmation step.
- **FR-014**: Entries MUST be addable, changeable and deletable only while the run is open; the data interface MUST refuse it otherwise, with a German message on screen.

**Article valuation**

- **FR-015** *(amended by 017: no valuation is offered for a commission article, FR-009 of 017)*: Articles (feature 004) MUST gain an optional valuation ("Bewertung", 0,00–99.999,99 €). It MUST be shown in the "Preise" group of the article details page, be editable in the article form (empty means none), and its changes MUST be recorded in the article history.
- **FR-016**: The default valuation of a new entry MUST be the article's valuation when set, otherwise its EK netto. Ticking "Bewertung merken" in the count dialog (when adding or editing an entry) MUST store the entered valuation on the article in the same step as saving the entry.
- **FR-017**: An entry whose valuation was set to something other than the article's default without remembering MUST be marked as individually adjusted and keep its valuation. When the article's default valuation changes (remembered valuation, valuation or EK netto changed in the article form), the entries of that article in open runs that are not individually adjusted MUST take the new default in the same step; entries of closed and booked runs MUST NOT change (closed runs catch up when reopened, FR-006).

**Entries table**

- **FR-018**: Below the input area the run page MUST list its entries newest first, 25 per page, with Artikel, Lieferant, EK netto, Bewertung, Anzahl and edit/delete actions (Story 4); edits use the count dialog, deletions need a confirmation; changes follow the constitution's concurrency rule.

**Evaluation (Auswertung)**

- **FR-019** *(amended by 017: commission articles are not counted and do not appear in the evaluation or the booking, FR-017 of 017)*: Every run MUST have an evaluation page listing every article with stock other than 0 at the run's location at the Stichzeitpunkt or with entries in the run, with Artikel, Lieferant, Kalkulation, Wert (with its basis "Bewertung" or "EK netto" as text), Bestand at the Stichzeitpunkt, Gezählt and Differenz (Story 5).
- **FR-020**: Bestand MUST include exactly the finalized movements effective up to and including the Stichzeitpunkt and none after it; while the Stichzeitpunkt has not been reached it is the current stock. After booking it is frozen at the values used for the booking.
- **FR-021**: The evaluation MUST offer the three-way toggle "Alle anzeigen" / "Nur Differenzen anzeigen" / "Nur Fehlende anzeigen", the column filters of Story 5, scenario 4, a count line, and the value summary of Story 5, scenario 5; toggle and filters are kept in the page address.

**Booking (Differenzen ausbuchen)**

- **FR-022**: A fixed movement reason "Inventur" MUST exist like the other fixed reasons of feature 005 (always active, not renamable, deactivatable or deletable, not selectable for manual corrections).
- **FR-023**: "Differenzen ausbuchen" MUST be offered to Admins only and only for a closed run (hence always after its Stichzeitpunkt). Its confirmation MUST show the number of articles to correct, the total value change (Σ Differenz × Wert) and the irreversibility warning, and, when the booking would leave any article's stock at the location below 0 at a later moment, a warning listing those articles; the booking MAY then still be confirmed (an exception to feature 005's FR-016 for inventory bookings only).
- **FR-024**: Booking MUST create one finalized correction movement with reason "Inventur" for the run's location, effective at the Stichzeitpunkt (this extends feature 005, whose movements are otherwise effective at the moment they are finalized), with one line per article whose difference is not 0, recalculated at booking time; if the numbers differ from the ones shown, the Admin MUST confirm again. Booking MUST be atomic and happen at most once; afterwards the run is "Ausgebucht".
- **FR-025**: A booked run MUST keep showing, per article, the stock before booking, the stock after booking, the applied correction and the unit value used, unchanged by anything that happens later, with a link to the correction movement; the movement MUST link back to the run.

**Negative stock in the article list**

- **FR-028** *(amended by 017: the stock filters other than "Alle" exclude commission articles, FR-018 of 017)*: The quick filter "Bestand" of the article list (feature 005, FR-015) MUST offer a fourth option "Negativer Bestand": articles whose total stock is below 0. It combines with the other filters and is kept in the page address like the other options. "Mit Bestand" (total greater than 0) and "Ohne Bestand" (total equal to 0) keep their meaning.

**Camera scanner**

- **FR-029**: The EAN field of the inventory capture page and the search field of the delivery, transfer and correction editors (feature 005) MUST offer a camera scanner (Story 7) where the device has a camera, the browser can use it and the page is served securely; otherwise the button MUST NOT be shown.
- **FR-030**: The camera scanner MUST recognise EAN-8, EAN-13 and UPC-A barcodes and pass the digits to the field's normal Enter handling, so every rule of the field (lookups, auto mode, dialogs, feedback, focus) applies unchanged. In inventory auto mode it MUST stay open, show each scan's status message on top of the camera view, and accept the same code again only after it has left the view or after 1,5 seconds. In inventory manual mode it MUST close on the first recognised code and reopen automatically once the resulting entry has been saved (not after a cancel). In the stock movement editors it MUST close after the first recognised code.
- **FR-031**: The camera MUST be switched off whenever the camera view closes or the page is hidden. Refused or unavailable camera access MUST be explained in German without affecting the field. The camera view MUST be operable by keyboard (close with Escape) and announce recognised codes to screen readers.

**General**

- **FR-026**: All screens MUST follow `.specify/memory/design-guidelines.md` (layout, colours, icons, status bar, dialogs, accessibility, phone layout from 360 px without horizontal scrolling) and use German texts; names in the data interface and in stored data are English.
- **FR-027**: Every rule above MUST be enforced by the data interface as well, including at simultaneous requests.

### Key Entities _(include if feature involves data)_

- **Inventory run (Inventur)**: Location, inventory date (Stichtag; Stichzeitpunkt = date 23:59:59), status (open, closed, booked), link to its booking correction, created/last changed, history.
- **Count entry (Zählposition)**: Belongs to one run; article, count, unit valuation, whether the valuation was adjusted individually, created/last changed (when, by whom). Ordered by creation time.
- **Booking result**: Per article of a booked run: stock before, counted stock after, applied change, unit value used; frozen at booking.
- **Article (feature 004)**: Gains the optional valuation ("Bewertung"); default value of new count entries.
- **Movement reason (feature 005)**: Gains the fixed reason "Inventur".
- **Stock movement (feature 005)**: Gains an effective time that may lie before its finalization (only for inventory bookings); stock at a point in time is the sum of movements effective up to it.
- **Location (feature 005)**: Each run counts exactly one location.

## Success Criteria _(mandatory)_

### Measurable Outcomes

- **SC-001**: In auto mode, 95 % of scans give their success or error feedback within 0,5 seconds of the scanner's Enter, at 5.000 articles.
- **SC-002**: A person can count 100 single pieces with a scanner alone in auto mode at one scan every 2 seconds without a single lost, duplicated or mis-ordered entry.
- **SC-003**: Every action of the counting workflow can be completed with the keyboard only; an accessibility test of the run page and its dialogs finds no violations of the design guidelines.
- **SC-004**: For every article in the evaluation, "Bestand" equals the sum of movements effective up to the Stichzeitpunkt in 100 % of test cases, including movements finalized after it.
- **SC-005**: After booking, the stock of every evaluated article at the Stichzeitpunkt equals its counted quantity in 100 % of test cases, and movements after the Stichzeitpunkt still apply on top.
- **SC-006**: A run is booked at most once and a booked run can never be reopened or changed, including under simultaneous requests.
- **SC-007**: The evaluation of a run with 2.000 articles and 5.000 entries is shown, filtered or toggled within 2 seconds for 95 % of requests.
- **SC-008**: Users cannot see or change closed or booked runs, nor create, close, reopen or book runs, through the screens or the data interface.
- **SC-009**: On a current mid-range phone in normal shop lighting, the camera scanner recognises 95 % of EAN-13 barcodes held in the frame within 1 second.

## Assumptions

- "Users can only add and remove articles" means Users may add, change and delete count entries of open runs (any person's entries, as shared drafts in feature 005), and view the evaluation of open runs; everything else is Admin work.
- One run counts one location; the whole shop is counted with one run per location. A location has at most one run that is not yet booked, so differences are never booked twice.
- The Stichzeitpunkt is 23:59:59 in the shop's local time zone (Europe/Vienna).
- Counting may happen before or after the inventory date; movements between the count and the Stichzeitpunkt are the shop's responsibility (usually the count happens on the inventory day after closing).
- "Articles that currently have stock" is read as "have stock other than 0 at the Stichzeitpunkt (before it: now)", because the comparison is made at that moment; counted articles without stock are included so they can be booked.
- The fixed reason "Inventur" is simply added; the database holds no Admin-created reason of that name, so no migration is needed.
- The booking correction is one movement for the whole run, effective at the Stichzeitpunkt. It is the only kind of back-dated movement; everything else in feature 005 stays effective at finalization.
- "Currently open runs" for remembered valuations means runs with status "Offen"; a closed run keeps its valuations, so an Admin's evaluation does not change under their hands; it catches up with the current defaults when it is reopened (FR-006).
- The advanced search dialog reuses the criteria and result table of feature 004 unchanged, with a "Auswählen" action per row.
- Sounds are short, built-in tones played by the browser, without a setting; the device volume controls them.
- Users have the same scanner setup as in feature 005 (keyboard-emulating scanner sending Enter).
- No export (PDF, spreadsheet) of the evaluation is part of this feature.
- Expected volume: 1 to 3 runs per year per location, up to a few thousand entries per run, a few people counting at the same time.
