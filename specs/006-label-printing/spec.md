# Feature Specification: Label Printing (Etikettendruck)

**Feature Branch**: `feat/006-label-printing`

**Created**: 2026-11-02

**Status**: Draft

**Input**: User description: "next feature is label printing. We have a Dymo LW450 printer with S0929120 labels (25,4 x 25,4 mm). A label has the barcode and below that, the gross sale price formatted with a leading € sign and 2 decimals. This also means, that one of the EANs of an article now has to be the "main" EAN which is used for label printing. If only one EAN exists, it is always the main EAN. If no EAN is linked to an article, labels cannot be printed. The printing function should be present on the article details page. When the user selects "Etiketten drucken", they are prompted for the number of labels. On the new shipment dialog, two print buttons exist for each article line. One opens the dialog for the number of labels, the other automatically prints the amount for the combined stock count coming in. Note for the plan later: The printer is located on-premises, accessible by a print server. Since the application is hosted in the cloud without access and printing should not require the user to go through the full printing dialog in the browser, a solution needs to be found to either 1. automate the printing from the browser or 2. have a small on-premises hosted connector for printing"

## Overview

Goods in the shop carry a small square price label: the article's barcode with its gross selling price ("VK brutto") below it. Labels are printed on the shop's label printer (Dymo LabelWriter 450, square labels S0929120, 25,4 × 25,4 mm). Every article with at least one EAN has exactly one main EAN ("Haupt-EAN"), which is the barcode printed on its labels. Labels are printed from the article details page and, line by line, while entering a delivery ("Lieferung erfassen", feature 005).

The printer stands in the shop and is reachable only from the shop's network, while KILIAN runs in the cloud. How a print request reaches the printer (automated browser printing or a small connector in the shop) is decided in the plan; this specification fixes what the User experiences: one confirmed action prints the labels, without the browser's print dialog.

## Clarifications

### Session 2026-11-02

- Q: Should Users be able to print labels from any signed-in device, only from devices in the shop, or only from one set-up shop computer? → A: Only from devices on the shop network (in the shop), any of them. *(Revised by the maintainer on 2026-11-02 during planning: the restriction is dropped; any signed-in device can print.)*
- Q: When a delivery line's total count has decimal places, how many labels should "Etiketten für Liefermenge drucken" print? → A: None directly; it opens the quantity dialog pre-filled with the total rounded up, and the User decides.
- Q: Should the print buttons also be available on a finalized delivery's page, or only while it is a draft? → A: Drafts keep the two buttons per line; a finalized delivery offers one "Alle Etiketten drucken" action for the whole delivery.
- Q: Should KILIAN keep a visible record of print jobs? → A: No; outcomes are written to operational logs only (who, article, count, outcome), no screen shows them.
- Q: When the main EAN is removed and several EANs remain, how is the new main EAN chosen? → A: Automatically the earliest added remaining EAN, marked in the form before saving and changeable by the User (FR-004 confirmed).
- Q: How many labels may one print request contain? → A: At most 50 per article (maintainer change after the session, replacing 500).
- Q: How are the two print actions shown in a delivery line? → A: As icon-only buttons, to save space.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Print labels from the article details page (Priority: P1)

A User relabels goods on the shelf after a price change. They open the article's details page, choose "Etiketten drucken", enter how many labels they need (for example 12), and confirm. The printer in the shop prints 12 labels, each with the article's main EAN as a barcode and its current gross selling price below it ("€ 9,90"). KILIAN confirms that the labels were sent to the printer.

**Why this priority**: It is the smallest slice that puts a label on a product. Every other way of printing reuses the label, the quantity dialog and the printing path built here.

**Independent Test**: With the article "Stumpenkerze rot" (one EAN "4006381333931", VK brutto 9,90), open its details page, choose "Etiketten drucken", enter 3, confirm, and check that three labels come out of the printer, each showing a barcode that a scanner reads as "4006381333931" and "€ 9,90" below it, and that a German confirmation is shown.

**Acceptance Scenarios**:

1. **Given** an article with at least one EAN, **When** a User or Admin opens its details page, **Then** the action "Etiketten drucken" is offered with the other actions of the page.
2. **Given** the details page, **When** the User chooses "Etiketten drucken", **Then** a dialog asks for the number of labels ("Anzahl Etiketten"), pre-filled with 1, and shows what will be printed: the main EAN and the price as it will appear on the label.
3. **Given** the dialog, **When** the User enters a whole number from 1 to 50 and confirms, **Then** that many labels are printed, each with the main EAN as a scannable barcode and the gross selling price below it, and a German confirmation in the status bar names the count and the article ("3 Etiketten für „Stumpenkerze rot“ gedruckt.").
4. **Given** the dialog, **When** the User enters 0, a negative number, a number with decimal places, a number above 50 or no number, **Then** nothing is printed and a German message at the field explains the allowed range; the dialog stays open.
5. **Given** the dialog, **When** the User cancels, **Then** nothing is printed.
6. **Given** an article without any EAN, **When** its details page is shown, **Then** "Etiketten drucken" is not available, and a German hint explains that labels need an EAN ("Für Etiketten wird eine EAN benötigt.").
7. **Given** the printer cannot be reached or reports an error, **When** the User confirms, **Then** a German error message says that the labels could not be printed and why as far as known (for example printer not reachable), the dialog stays open with the entered count, and the User can try again.

---

### User Story 2 - Choose the main EAN of an article (Priority: P1)

An article carries a vendor EAN and a custom EAN ("Eigene EAN"). The User decides which barcode goes on the labels: in the article form, they mark one EAN as main EAN. With a single EAN, that EAN is always the main EAN, without any choice to make.

**Why this priority**: Without a defined main EAN, labels for articles with several EANs cannot be printed. It is required by Story 1 for all but single-EAN articles and is small.

**Independent Test**: Create an article with the EAN "4006381333931" and check it is marked as main EAN; add a custom EAN, check the first stays main; mark the custom EAN as main, save, and check the details page, the history and a printed label show the custom EAN; remove the custom EAN and check the remaining EAN is main again.

**Acceptance Scenarios**:

1. **Given** an article with exactly one EAN, **When** it is shown in the form or on the details page, **Then** that EAN is marked as main EAN ("Haupt-EAN") and the mark cannot be removed.
2. **Given** an article without EANs, **When** the User adds the first EAN (typed, scanned or generated), **Then** it becomes the main EAN.
3. **Given** an article with a main EAN, **When** the User adds a further EAN, **Then** the main EAN stays unchanged.
4. **Given** an article with several EANs, **When** the User marks another EAN as main in the article form and saves, **Then** that EAN is the main EAN, exactly one EAN is marked, and the history shows one line for the change ("Haupt-EAN: 4006381333931 → 2100000000012").
5. **Given** an article with several EANs, **When** the User removes the main EAN, **Then** the EAN that was added earliest among the remaining ones becomes the main EAN, visibly marked in the form before saving, and the User can choose another one before saving.
6. **Given** an article whose only EAN is removed, **When** it is saved, **Then** it has no main EAN and labels can no longer be printed for it.
7. **Given** the details page, **When** an article has EANs, **Then** the "EANs" group lists the main EAN first, marked "Haupt-EAN" in text (not only by colour), followed by the others.

---

### User Story 3 - Print labels for a delivery line (Priority: P2)

A shipment from "Dekowelt" is being entered in "Lieferung erfassen". The User has counted 6 candles for "Laden" and 18 for "Lager Keller". In the candles' line they choose "Etiketten für Liefermenge drucken" and 24 labels are printed at once. For another line they only need a few labels for the shop floor, so they choose "Etiketten drucken…" and enter the number in the same dialog as on the details page.

**Why this priority**: Labelling new goods while unpacking a delivery is the most frequent use, but it depends on the label, the dialog and the printing path of Story 1.

**Independent Test**: Start a delivery for "Dekowelt" with the locations "Laden" and "Lager Keller", add an article with an EAN, enter 6 and 18, choose "Etiketten für Liefermenge drucken" and check 24 labels are printed; choose "Etiketten drucken…", enter 2 and check 2 labels are printed; add an article without EAN and check both print actions are unavailable in its line with a hint.

**Acceptance Scenarios**:

1. **Given** a delivery draft with lines, **When** it is shown, **Then** every line offers two icon-only print buttons with different icons: "Etiketten drucken…" (opens the quantity dialog) and "Etiketten für Liefermenge drucken" (prints the line's total count at once); each has a tooltip and an accessible name that include the article name.
2. **Given** a line, **When** the User chooses "Etiketten drucken…", **Then** the quantity dialog of Story 1 opens for that article, pre-filled with the line's total count rounded up to a whole number (1 when the total is empty or 0), and prints as in Story 1 on confirm.
3. **Given** a line with the counts 6 ("Laden") and 18 ("Lager Keller"), **When** the User chooses "Etiketten für Liefermenge drucken", **Then** 24 labels are printed without a further dialog, and a German confirmation names the count and the article.
4. **Given** a line whose total count has decimal places (for example 2,5), **When** the User chooses "Etiketten für Liefermenge drucken", **Then** nothing is printed directly; the quantity dialog opens pre-filled with the total rounded up to the next whole number (3), and labels are printed only when the User confirms.
5. **Given** a line with a whole-number total, **When** it is shown, **Then** the "Etiketten für Liefermenge drucken" icon button names the number of labels it will print in its tooltip and accessible name.
6. **Given** a line whose total count is empty or 0, **When** it is shown, **Then** "Etiketten für Liefermenge drucken" is unavailable; "Etiketten drucken…" stays available.
7. **Given** a line whose total count is above 50 (for example 60), **When** the User chooses "Etiketten für Liefermenge drucken", **Then** nothing is printed and the quantity dialog opens with the total, showing the limit message, so the User can print in several parts.
8. **Given** a line whose article has no EAN, **When** it is shown, **Then** both print actions are unavailable and a German hint in the line says that the article has no EAN.
9. **Given** a line, **When** the User prints labels, **Then** the label shows the article's main EAN, even if the article was found by scanning another of its EANs, and its gross selling price at the moment of printing.
10. **Given** printing from a delivery line fails, **When** the error is shown, **Then** the delivery and its counts are unchanged, and the User can retry.
11. **Given** a finalized delivery with five lines (one of them with a total of 2,5 and one whose article has no EAN), **When** the User chooses "Alle Etiketten drucken", **Then** a dialog lists the lines with pre-filled label counts (3 for the decimal line, marked "gerundet"; the line without EAN marked as skipped) and the total; after changing one count to 0 and confirming, the labels of the remaining lines are printed in line order as one job and the confirmation names the number of labels and articles.

---

### Edge Cases

- The gross selling price is 1.234,50: the label shows "€ 1.234,50" (German number format, thousands separator, two decimals). The label carries prices up to 9.999,99 (the price glyphs are about 4,5 mm high and the widest price still fits the safe area); an article with a higher gross selling price cannot be printed: the request is refused (409 `priceTooHigh`) and the user is told the price is too high for the label.
- The article was changed by someone else since the details page or delivery was opened (new price or main EAN): the labels show the values at the moment of printing, and the dialog shows those current values before confirming.
- The article is deactivated: labels can still be printed (deactivation is display logic only, feature 004).
- The main EAN is an EAN-8: it is printed as an EAN-8 barcode; EAN-13 (including UPC-A codes stored with a leading 0 and custom EANs) as EAN-13.
- The User confirms twice quickly or double-clicks: one print request is sent; the confirm button is unavailable while the request is running.
- The printer is out of labels or paused: if the printing path reports this, the German error says so; otherwise KILIAN reports the job as sent and the remaining labels print once the printer is ready again.
- Two Users print at the same time: both jobs are printed completely, one after the other, without labels of the two jobs being mixed.
- The connection to the printer is lost while a job runs: the User is told that the result is unknown and should check the printer before printing again, so labels are not printed twice by accident.
- A delivery draft is finalized or discarded: labels already printed are not affected; a finalized delivery offers "Alle Etiketten drucken" instead of the per-line actions (FR-021a; the draft offers it too), a discarded draft offers nothing.

## Requirements *(mandatory)*

### Functional Requirements

**Main EAN**

- **FR-001**: Every article with at least one EAN MUST have exactly one main EAN ("Haupt-EAN"); an article without EANs has none. This extends feature 004 (FR-015 to FR-019).
- **FR-002**: An article with exactly one EAN MUST have that EAN as main EAN. The first EAN added to an article without EANs MUST become its main EAN; adding further EANs MUST NOT change the main EAN.
- **FR-003**: Users and Admins MUST be able to choose any of an article's EANs as main EAN in the article form (feature 004, section "EAN list field"); the choice is saved with the article, following the optimistic concurrency rule of the constitution.
- **FR-004**: When the main EAN is removed and other EANs remain, the earliest added of the remaining EANs MUST become main EAN, shown in the form before saving and changeable by the User.
- **FR-005**: Existing articles MUST receive a main EAN when this feature is introduced: the earliest added EAN of each article with EANs.
- **FR-006**: A change of the main EAN MUST be recorded in the article's history as one line with old and new value ("Haupt-EAN: {alt} → {neu}"); a main EAN set implicitly by adding the first EAN or by removing the main EAN is recorded the same way, in the same entry as the EAN change.
- **FR-007**: Wherever an article's EANs are listed (form, details page), the main EAN MUST be shown first and marked "Haupt-EAN" in text.

**Label**

- **FR-008** *(amended by 017: without a stored selling price a commission article's label shows the barcode and its digits but no price, FR-020 of 017)*: A label MUST fit the square label S0929120 (25,4 × 25,4 mm) and show exactly: the main EAN as a barcode of its symbology (EAN-13 or EAN-8) with its digits in human-readable form, and below it the gross selling price formatted with a leading euro sign, a space, German thousands separator and two decimals ("€ 9,90", "€ 1.234,50").
- **FR-009**: The printed barcode MUST be readable by the shop's barcode scanners on the first scan and decode to the main EAN.
- **FR-010** *(amended by 017: no price for a commission article without a stored one, FR-020 of 017)*: Labels MUST show the article's main EAN and gross selling price as stored at the moment the print request is processed.

**Printing**

- **FR-011**: Labels MUST be printed on the shop's label printer with one confirmed action in KILIAN, without the browser's print dialog or any other further step at the User's computer.
- **FR-012**: Labels MUST NOT be printable for an article without EAN; every print action MUST be unavailable for such an article with a German hint, and the data interface MUST refuse such a request.
- **FR-013**: The number of labels per print request MUST be a whole number from 1 to 50 per article; other values are refused with a German message and nothing is printed, both in the interface and by the data interface.
- **FR-014**: The User MUST be told in German whether the labels were handed to the printer successfully, failed (with the reason as far as known), or have an unknown outcome; a failure MUST leave all entered data unchanged and allow a retry.
- **FR-015**: One confirmed print action MUST print each label exactly once; repeated clicks while a request is running MUST NOT print additional labels.
- **FR-016**: Signed-in Users and Admins MUST be able to print labels; requests without sign-in MUST be refused.
- **FR-016a**: Printing MUST be available from any signed-in device (computer, tablet or phone), wherever it is, and MUST NOT depend on one particular computer or browser being set up or open.
- **FR-017**: Printing MUST NOT change the article, its stock or any movement, and creates no entry in the article's history. There is no screen showing past print jobs; each print request and its outcome (who, article, number of labels, sent/failed/unknown) MUST be written to the operational logs.

**Quantity dialog**

- **FR-018** *(amended by 017: the dialog says that the label has no price when there is none, FR-020 of 017)*: The quantity dialog MUST show the article name, the main EAN and the price as it will appear on the label, and a field "Anzahl Etiketten" (pre-filled as stated in Story 1 and Story 3), with the actions "Drucken" and "Abbrechen"; it follows the dialog rules of the design guidelines (focus in the field, Enter confirms, Escape cancels, focus returns to the triggering button).

**Article details page**

- **FR-019**: The article details page MUST offer "Etiketten drucken" among its actions; it opens the quantity dialog.

**Delivery (Lieferung erfassen)**

- **FR-020**: In the delivery editor (feature 005), every line of a draft MUST offer "Etiketten drucken…" (opens the quantity dialog, pre-filled with the line total rounded up, at least 1) and "Etiketten für Liefermenge drucken" (prints the line total without a dialog when it is a whole number). Both MUST be icon-only buttons in the line (44 × 44 px row action buttons, design guidelines) with two clearly different icon shapes, a tooltip and an accessible name that include the article name, for example "Etiketten drucken für „Stumpenkerze rot“" and "24 Etiketten für Liefermenge drucken für „Stumpenkerze rot“"; the number of labels the second button will print MUST be part of its tooltip and accessible name. The second action MUST be unavailable when the line total is empty or 0. Instead of printing, it MUST open the quantity dialog pre-filled with the total rounded up when the total has decimal places, and with the limit message when the total exceeds 50.
- **FR-021**: The line total for printing MUST be the sum of the line's counts over all chosen locations, as currently entered (including counts not yet autosaved).
- **FR-021a**: The editor of a delivery draft, with the line totals as currently entered, and the page of a finalized delivery MUST offer one action "Alle Etiketten drucken" (also after it was reverted); the finalized page has no per-line print actions. It opens a dialog listing every line in line order with the article name and a label count field pre-filled with the line total (rounded up and marked "gerundet" when it has decimal places); each count can be changed to a whole number from 0 (skip) to 50; the limit applies to each line, not to the whole job. Lines whose article has no EAN are listed as "Keine EAN – wird übersprungen" without a field. The dialog shows the total number of labels; "Drucken" prints all labels of all lines with a count above 0, in line order, as one job, and the German confirmation names the number of labels and articles ("48 Etiketten für 5 Artikel gedruckt."). If the job fails, nothing is reported as printed and the dialog stays open with the entered counts. Transfers and corrections offer no print actions.

**Design**

- **FR-022**: All new interface elements MUST follow `.specify/memory/design-guidelines.md` (dialogs, status bar, icons, German texts, accessibility, keyboard-only use, phone layout from 360 px).

### Key Entities

- **Article** (feature 004): gains the main EAN, one of its EANs or none.
- **EAN** (feature 004): gains the "main" marker; at most one per article, exactly one when the article has EANs.
- **Print request**: a request to print labels for one article, or for several articles in one job from a finalized delivery: the articles, the number of labels, who asked and when, and its outcome (sent, failed, unknown). It is not shown anywhere in KILIAN and not kept as business data; it appears only in the operational logs (FR-017).
- **Label**: what is printed, derived at print time from the article: main EAN (barcode and digits) and gross selling price.
- **Label printer**: the single shop printer the labels are sent to, with its label type (S0929120).

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: From the article details page, a User prints labels for an article in under 15 seconds and with no more than three actions (open dialog, enter count, confirm).
- **SC-002**: From a delivery line, labels for the delivered quantity are printed with a single action.
- **SC-003**: The first label of a job comes out of the printer within 10 seconds of confirming, under normal shop network conditions.
- **SC-004**: 100 % of printed labels in a test run of 50 labels across EAN-13, EAN-8 and custom EANs scan correctly on the first attempt with the shop's scanners, and their price is legible at arm's length.
- **SC-005**: Every article with at least one EAN has exactly one main EAN after the feature is introduced and after every save (checked on all existing articles).
- **SC-006**: In tests, no print request produces more or fewer labels than requested, including double clicks and two Users printing at the same time.
- **SC-007**: No User has to open or confirm the browser's print dialog to print labels.

## Assumptions

- There is one label printer (Dymo LabelWriter 450 in the shop, behind the shop's print server) and one label type (S0929120); choosing among several printers or label sizes is out of scope.
- How print requests reach the printer from the cloud-hosted KILIAN (automated browser printing on a shop computer, or a small connector running in the shop) is decided in `/speckit-plan`, including setup, security of the connection and cost. It must satisfy FR-016a: any signed-in device can print.
- The label shows only barcode, EAN digits and price; no article name, vendor or logo.
- The price format on the label ("€ 9,90", leading euro sign) intentionally differs from the format inside KILIAN ("9,90 €").
- The limit of 50 labels per article and request protects against typing mistakes (for example 100 instead of 10); larger quantities are printed in several requests.
- Printing from the article list or from search results is out of scope.
- Deactivated articles can be printed like active ones.
- The main EAN choice is made in the existing article form; there is no separate dialog to change only the main EAN.
