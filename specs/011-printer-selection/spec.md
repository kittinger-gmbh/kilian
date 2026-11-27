# Feature Specification: Selectable Printers (Druckerverwaltung)

**Feature Branch**: `feat/011-printer-selection`

**Created**: 2026-11-26

**Status**: Draft

**Input**: User description: "Make printers selectable. We want to be able to have multiple printers set up in parallel. This means having a new admin section panel for printers. Each printer has a name, a model and derived from that the type. Right now the only model is the LW450 label printer. For label printers, one is the default printer. When adding a printer, a device is created that is then used to configure the printer connector. The printer connector in turn can be installed on multiple devices and also multiple times on the same device for multiple printers. Printer setup is reserved for admins. For label printers, one printer is set as the default (which can be reassigned). When using the quick print in the shipment mask, the default printer is used. When using the dialog to print a custom number, the printer is selectable, the default one is prefilled. The same is true for the print all function and for printing from the article details page in the artikelverwaltung."

## Overview

Feature 006 prints price labels on exactly one label printer (Dymo LabelWriter 450), reached through one connector installed in the shop. This feature lets KILIAN know several printers at once and lets Users choose which one prints.

Admins manage printers in a new admin page "Drucker". Each printer has a name, a model and a type that follows from the model. Today the only model is "LW450", whose type is "Etikettendrucker" (label printer). Adding a printer creates its own device: the access that one connector installation uses to receive that printer's print jobs. The installation creates its own certificate on its computer; the Admin uploads it to the printer in KILIAN, and from then on only that installation can print for that printer. The connector program can be installed on several computers, and several times on the same computer, one installation per printer.

Among the label printers, exactly one is the default printer ("Standarddrucker"); an Admin can reassign it. Quick prints without a dialog go to the default printer. Every print dialog lets the User choose the printer, with the default printer pre-selected.

## Clarifications

### Session 2026-11-27

- Q: When the feature goes live, what happens to the printer and connector installation of feature 006? → A: No migration. No printer exists after introduction; an Admin creates the first printer and sets up the connector again (FR-023).
- Q: Is there a way to tell whether a printer is online? → A: Today only at print time (connector connected or not). The connector now also reports the local printer's status on its own (FR-004a, FR-004b).
- Q: Can the queue be shown and cleared on the admin page? → A: Yes, the local printer queue of the connector installation, limited to KILIAN's own jobs (Story 5, FR-004c to FR-004e).
- Q: What happens when no suitable printer or the default printer is unavailable? → A: A printer is unavailable when it is "Nicht verbunden" or "Noch nicht eingerichtet"; paused, out of labels or in error still counts as available. With no available label printer, every label print action is disabled. With the default printer unavailable, quick print is disabled; the dialogs stay usable with the available printers (FR-020, FR-020a).
- Q: If the connector runs but the printer itself is switched off or unplugged, how is it treated? → A: New status "Ausgeschaltet"; the printer counts as unavailable (FR-004a, FR-020a).
- Q: Should printers keep a change history? → A: Yes, for setup changes only (created, renamed, made default, access renewed), with who and when; queue clearing goes to the operational logs only (FR-005a).
- Q: Who may view and clear a printer's queue? → A: Every signed-in User and Admin; only printer setup (create, rename, default, renew access, delete) stays Admin-only (FR-003, FR-004e).
- Q: Where do Users open a printer's status and queue? → A: On a read-only printer page outside the admin section, opened from a "Druckerstatus" link in every print dialog and print error message, and from a small "Drucker" card at the bottom of the start page (FR-004f, FR-004g).
- Q: Is the connector setup data shown once or retrievable later? → A: Shown once after creating the printer or "Zugang erneuern"; afterwards it can only be renewed (FR-007, FR-010). *(Superseded on 2026-11-27 during planning: the maintainer chose certificate upload. The setup data holds no secret and stays visible to Admins; the access is the certificate the connector installation creates and the Admin uploads. All printers share one connector app registration in Entra, and each printer's certificate is identified there by its name.)*

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Set up a printer (Priority: P1)

The shop gets a second Dymo LabelWriter 450 for the storage room. An Admin opens "Admin" → "Drucker", chooses "Drucker anlegen", enters the name "Lager Keller" and picks the model "LW450". KILIAN shows the type "Etikettendrucker" and, after saving, the setup data of the printer's device. The Admin installs a second connector instance on the print server with the setup data, uploads the certificate file the installation created, and the printer's status changes to "Bereit".

**Why this priority**: Without a second printer set up, there is nothing to select. Every other story builds on printers and their devices.

**Independent Test**: As Admin, create the printer "Lager Keller" (model LW450), check that its type is "Etikettendrucker", copy the setup data, set up a connector instance with it, upload its certificate, and check that the printer shows "Bereit" and that labels printed for an article with "Lager Keller" selected come out of that printer, while the existing printer keeps printing.

**Acceptance Scenarios**:

1. **Given** an Admin, **When** they open the admin section, **Then** a tile "Drucker" leads to the list of printers with name, model, type, a "Standarddrucker" mark in text, and the printer status (FR-004a).
2. **Given** the printer list, **When** the Admin chooses "Drucker anlegen", enters a name and selects a model, **Then** the type derived from the model is shown read-only ("LW450" → "Etikettendrucker") before saving.
3. **Given** a valid name (1 to 60 characters, unique among printers ignoring case and surrounding spaces) and a model, **When** the Admin saves, **Then** the printer is created together with its device, and its details page shows the device's setup data with a German instruction on how to use it to set up a connector, and the status "Noch nicht eingerichtet".
4. **Given** a connector instance set up with a printer's setup data, **When** the Admin uploads the certificate file it created ("Zertifikat hochladen"), **Then** KILIAN checks that the certificate belongs to this printer, that instance receives only the print jobs of its printer, and the printer's status becomes "Bereit" (or the status the printer reports) within 30 seconds.
5. **Given** a certificate file of another printer, an expired or unreadable one, **When** the Admin uploads it, **Then** nothing is changed and a German message says why.
6. **Given** two printers whose connector instances run on the same computer, **When** labels are printed on either, **Then** each job is printed only on its own printer.
7. **Given** an existing name (for example "lager keller " when "Lager Keller" exists), **When** the Admin saves, **Then** nothing is saved and a German message at the field says the name is already in use.
8. **Given** a User who is not an Admin, **When** they try to create, rename, set as default, renew access of or delete a printer, or see its setup data, in the interface or through the data interface, **Then** these actions are not offered and the request is refused.
9. **Given** a printer, **When** the Admin renames it, **Then** the new name is shown wherever printers are listed or selected, and the connector instance keeps printing without being set up again.

---

### User Story 2 - Choose the printer when printing (Priority: P1)

A User relabels goods in the storage room. On the article details page they choose "Etiketten drucken"; the dialog shows the printer "Laden" (the default) pre-selected. They change it to "Lager Keller", enter 12 and confirm. The labels come out of the printer in the storage room.

**Why this priority**: It is the value of the feature for daily work: labels are printed where the goods are.

**Independent Test**: With the printers "Laden" (default) and "Lager Keller" set up, open the details page of an article with an EAN, choose "Etiketten drucken", check that "Laden" is pre-selected, select "Lager Keller", print 3 labels and check they come out of "Lager Keller" only, and that the confirmation names that printer.

**Acceptance Scenarios**:

1. **Given** at least one label printer, **When** the User opens the quantity dialog from the article details page or from a delivery line ("Etiketten drucken…"), **Then** the dialog has a field "Drucker" listing all label printers by name, with the default printer pre-selected.
2. **Given** the dialog, **When** the User selects another printer and confirms, **Then** the labels are printed on the selected printer only, and the German confirmation names the count, the article and the printer ("3 Etiketten für „Stumpenkerze rot" auf „Lager Keller" gedruckt.").
3. **Given** the "Alle Etiketten drucken" dialog of a delivery (draft or finalized), **When** it opens, **Then** it has the same "Drucker" field with the default printer pre-selected, and the whole job is printed on the selected printer.
4. **Given** a connected printer whose status is not "Bereit" (paused, out of labels, error), **When** it is listed in the "Drucker" field, **Then** its status is shown in text next to its name (for example "Lager Keller – keine Etiketten") and it can still be selected; the job is handed to it and prints once the printer is ready, or fails with the German message of feature 006 for that reason, naming the printer, and the dialog stays open so the User can choose another printer.
5. **Given** an unavailable printer (FR-020a: switched off or not connected), **When** it is listed in the "Drucker" field, **Then** it is shown disabled with its status in text ("ausgeschaltet", "nicht verbunden") and cannot be selected; when it is the default printer, no printer is pre-selected and the User must choose an available one.
6. **Given** exactly one label printer, **When** a dialog opens, **Then** the field shows that printer and needs no choice.
7. **Given** the dialog was opened, **When** the selected printer is removed by an Admin before the User confirms, **Then** nothing is printed, a German message says the printer no longer exists, and the field is reloaded with the current printers and the current default.
8. **Given** the User chose another printer in one dialog, **When** they open a print dialog again, **Then** the default printer is pre-selected again.

---

### User Story 3 - Default printer and quick print (Priority: P1)

The shop's main label printer is "Laden". While unpacking a delivery, a User taps "Etiketten für Liefermenge drucken" in a line, and the labels are printed on "Laden" without a dialog. Later the shop moves label printing to the storage room; an Admin makes "Lager Keller" the default printer, and from then on quick prints go there.

**Why this priority**: Quick print is the most frequent print action (feature 006, Story 3) and has no dialog to choose in, so it must have a defined target.

**Independent Test**: With "Laden" as default, use "Etiketten für Liefermenge drucken" in a delivery line and check the labels come out of "Laden"; make "Lager Keller" the default, repeat, and check they come out of "Lager Keller" and that the tooltip of the button names the printer.

**Acceptance Scenarios**:

1. **Given** label printers exist, **When** they are listed, **Then** exactly one of them is marked "Standarddrucker".
2. **Given** no label printer exists, **When** the Admin creates the first label printer, **Then** it becomes the default printer automatically.
3. **Given** further label printers are created, **When** they are saved, **Then** the default printer stays unchanged.
4. **Given** a label printer that is not the default, **When** the Admin chooses "Als Standard festlegen" and confirms, **Then** it becomes the default printer, the previous one loses the mark, and from then on quick prints and the pre-selection in dialogs use it.
5. **Given** a delivery line with a whole-number total of 1 to 50, **When** the User chooses "Etiketten für Liefermenge drucken", **Then** the labels are printed on the default printer without a dialog, and the tooltip, accessible name and German confirmation name that printer.
6. **Given** the default printer is unavailable (FR-020a) while another label printer is available, **When** a delivery line is shown, **Then** "Etiketten für Liefermenge drucken" is disabled with a German hint naming the printer and its status ("Standarddrucker „Laden" nicht verbunden."), and "Etiketten drucken…" stays available.
7. **Given** a delivery line whose quick print would open the quantity dialog (total with decimal places or above 50, feature 006 FR-020), **When** the dialog opens, **Then** it has the "Drucker" field with the default printer pre-selected.
8. **Given** two Admins reassign the default at the same time, **When** both save, **Then** one change succeeds, the other is refused with the German message that the data was changed in the meantime, and exactly one default printer remains.

---

### User Story 4 - Maintain and remove printers (Priority: P2)

The connector computer in the storage room is replaced. The Admin opens the printer "Lager Keller", installs the connector on the new computer and chooses "Zugang erneuern" to upload its certificate: the old connector installation stops receiving jobs at once. When a computer is stolen, the Admin chooses "Zugang entziehen" right away. When the storage room printer is given away, the Admin deletes the printer.

**Why this priority**: Needed for a safe long-term setup (lost or replaced computers), but not for the first parallel use.

**Independent Test**: Renew the access of "Lager Keller" with the certificate of a second installation, check the old installation is refused and the new one prints; withdraw the access and check the printer shows "Noch nicht eingerichtet" and no installation prints; delete a non-default printer and check it is no longer offered in print dialogs and its connector instance is refused.

**Acceptance Scenarios**:

1. **Given** a printer with an uploaded certificate, **When** the Admin chooses "Zugang erneuern", uploads the certificate of the new installation and confirms a German warning that the current installation will stop printing, **Then** the previous certificate stops working at once and only the new installation receives jobs.
2. **Given** a printer with an uploaded certificate, **When** the Admin chooses "Zugang entziehen" and confirms, **Then** the certificate stops working at once, the printer shows "Noch nicht eingerichtet" and no installation receives its jobs until a certificate is uploaded again.
3. **Given** a printer that is not the default printer, **When** the Admin deletes it and confirms, **Then** the printer and its device are removed, it is no longer offered in any print dialog, and its connector instance is refused from then on.
4. **Given** the default printer while other label printers exist, **When** the Admin tries to delete it, **Then** it is not deleted, and a German message asks to make another printer the default first.
5. **Given** the only label printer, **When** the Admin deletes it and confirms a warning that labels can no longer be printed, **Then** it is deleted and no default printer exists.
6. **Given** a print job running on a printer, **When** the printer is deleted or its access renewed, **Then** the running job ends with the outcome "unknown" or "failed" of feature 006 and the User is told so; no job is printed on another printer instead.

---

### User Story 5 - Printer status and queue (Priority: P2)

A User's labels did not come out. They follow "Druckerstatus" in the error message, or open the printer from the "Drucker" card on the start page, and sees the status "Keine Etiketten" and three jobs waiting in its queue. They insert a new roll; the status changes to "Bereit" and the jobs print. Another time, a wrong job of 50 labels is still waiting, and the User chooses "Warteschlange leeren" so it is not printed.

**Why this priority**: It makes printer problems visible and fixable from KILIAN without going to the print server, also for the User standing at the printer, but printing works without it.

**Independent Test**: Pause the printer "Laden" at its computer and check its status shows "Pausiert" within 30 seconds on the admin page and in the start page card; print two jobs on it and check both appear in its queue with their time and number of labels; choose "Warteschlange leeren", confirm, and check the queue is empty, that the jobs do not print after resuming the printer, and that a job of another program in the same local printer queue was neither shown nor removed.

**Acceptance Scenarios**:

1. **Given** a printer with a connected connector installation, **When** the printer's state changes at its computer (for example paused, out of labels, error, switched off, ready again), **Then** the new status is shown in the printer list and details page within 30 seconds, without reloading the page.
2. **Given** a printer, **When** its connector installation stops running or loses its connection, **Then** the status becomes "Nicht verbunden" within 60 seconds.
3. **Given** a connected printer, **When** an Admin opens its details page or a User its printer page, **Then** a group "Warteschlange" lists the KILIAN jobs waiting or printing at that printer, oldest first, with the time they were handed to the printer, the number of labels and their state ("Wartet", "Druckt", "Fehler"); an empty queue says "Keine Aufträge in der Warteschlange.".
4. **Given** the queue is shown, **When** jobs are added, printed or removed, **Then** the list follows within 10 seconds while the page is open.
5. **Given** a queue with jobs, **When** a User or Admin chooses "Warteschlange leeren" and confirms a German warning naming the number of jobs and labels, **Then** all KILIAN jobs of that printer's queue are removed, including the one printing (labels already printed stay printed), and a German confirmation names the number of removed jobs.
6. **Given** jobs of other programs in the same local printer queue, **When** the queue is shown or cleared, **Then** they are neither shown nor removed.
7. **Given** a printer that is not connected, **When** its details page or printer page is shown, **Then** the queue says "Warteschlange nicht verfügbar – Drucker nicht verbunden." and "Warteschlange leeren" is unavailable.
8. **Given** a signed-in User who is not an Admin, **When** they view or clear a printer's queue, **Then** it works as for an Admin, while the setup actions stay unavailable to them (FR-003).
9. **Given** a signed-in User, **When** they open the start page, **Then** a small card "Drucker" at the bottom lists every printer with its status (for example "Laden – Standarddrucker – Keine Etiketten"), and choosing a printer opens its printer page with status and queue.
10. **Given** a print dialog or a print error message, **When** the User chooses "Druckerstatus", **Then** the printer page of the selected or failed printer opens, and the dialog's entries are kept when the User returns.

---

### Edge Cases

- The queue is cleared while a job from a User's dialog is being handed over: the installation handles one thing at a time, so the job is either handed over before the clearing (and is removed by it, the User having been told "sent") or after it (and prints). A job is never reported as sent and silently dropped before it reached the queue.
- The connector installation is restarted: jobs still in the local queue stay there and keep printing; the queue shows them again once it is connected.
- No label printer is set up (for example before the first Admin setup, or after deleting the last one), or none is available: every label print action (details page, delivery lines, "Alle Etiketten drucken") is disabled with a German hint ("Kein Etikettendrucker eingerichtet." or "Kein Etikettendrucker verbunden."); the data interface refuses print requests.
- A printer becomes unavailable or available again while a page is open: the print actions follow within 30 seconds (FR-004b), without reloading.
- The setup data holds no secret; Admins can show it again at any time. Only the installation whose certificate was uploaded can connect.
- A second installation is set up with the same setup data but its certificate is not uploaded: it is refused and receives no job; the printer's details page shows a German warning with the time of the last refused attempt. KILIAN never prints a job twice.
- The printer's certificate expires: from 30 days before, the details page and the printer list show a German warning with the date; after expiry the installation is refused until a new certificate is uploaded ("Zugang erneuern").
- A connector instance is set up for a printer whose model does not match the attached device (for example a different label size): this is refused by the connector as in feature 006 (format mismatch), and the job fails with that reason.
- The Dymo is switched off or unplugged while its connector runs: the status becomes "Ausgeschaltet" within 30 seconds and the printer is unavailable (FR-020a); jobs already in its local queue stay there and print when it is switched on, unless the queue is cleared.
- The default printer is not connected or switched off: quick print is disabled (FR-020a); nothing is printed on another printer automatically. If it disconnects between showing the button and the click, the print fails with the German message that "Laden" is not reachable.
- The same name with different spelling ("Laden" and "laden"): refused as duplicate.
- A User has a print dialog open while the default is reassigned: their pre-selection is not changed; the printer they selected is used.
- A printer is renamed while a dialog is open: the dialog keeps the old name until reopened; printing still goes to the same printer.

## Requirements *(mandatory)*

### Functional Requirements

**Printers (admin)**

- **FR-001**: KILIAN MUST manage any number of printers. Each printer has a name (1 to 60 characters, trimmed, unique among all printers ignoring case), a model and a type.
- **FR-002**: The model MUST be chosen from a fixed list of supported models; today it contains only "LW450" (Dymo LabelWriter 450 with labels S0929120). The type MUST be derived from the model and not entered: "LW450" → "Etikettendrucker". The model MUST NOT be changed after creation.
- **FR-003**: Only Admins MUST be able to create, rename, set as default, renew or withdraw access of and delete printers, and see their setup data and history; the admin section gains a tile "Drucker" for them. Such requests from other Users MUST be refused. Signed-in Users MUST be able to see every printer's name, type, default mark and status, and view and clear its queue (FR-004e).
- **FR-004**: The printer list MUST show name, model, type, the default mark in text and the printer status (FR-004a), and the details page also when the status was last reported.
- **FR-004a**: The printer status MUST be one of: "Noch nicht eingerichtet" (the device was never used), "Nicht verbunden" (no connector installation connected), or, as reported by the connector installation from the local printer: "Bereit", "Pausiert", "Keine Etiketten", "Fehler" (with the printer's message as far as known), "Ausgeschaltet" (the printer is switched off, unplugged or reported offline by the computer). Status is shown in text, never only by colour.
- **FR-004b**: Each connector installation MUST report its printer's status to KILIAN when it connects and whenever the status changes; when its connection ends or is lost, the status MUST become "Nicht verbunden" within 60 seconds. Open admin pages MUST show changes within 30 seconds without reloading.

**Queue**

- **FR-004c**: The printer's details page and printer page (FR-004f) MUST show its queue: the KILIAN jobs waiting or printing in the local printer queue of its connector installation, oldest first, with the time handed to the printer, the number of labels and the state ("Wartet", "Druckt", "Fehler"). It MUST follow changes within 10 seconds while open. Jobs of other programs MUST NOT be shown.
- **FR-004d**: Users and Admins MUST be able to clear a printer's queue ("Warteschlange leeren") after a German confirmation naming the number of jobs and labels. Clearing removes every KILIAN job of that printer's local queue, including a job being printed, and no job of other programs. The result (number of jobs removed) is confirmed in German and written to the operational logs with who cleared it.
- **FR-004e**: When the printer is not connected, the queue MUST be shown as unavailable and clearing MUST be unavailable. Viewing and clearing queues is allowed to every signed-in User and Admin (FR-003); requests without sign-in MUST be refused.
- **FR-004f**: Signed-in Users MUST be able to open a read-only printer page for every printer, outside the admin section, showing name, type, the default mark, the status (FR-004a) and the queue with "Warteschlange leeren" (FR-004c to FR-004e), but no setup data, history or setup actions. It is opened from a "Druckerstatus" link in every print dialog (next to the "Drucker" field, for the selected printer) and in every print error message (for the printer that failed). Admins see the same content in the admin details page.
- **FR-004g**: The start page MUST show, at the bottom, a small card "Drucker" listing every printer with its name, default mark and status in text, each linking to its printer page (FR-004f); when no printer exists, the card says "Kein Drucker eingerichtet." The card follows status changes within 30 seconds without reloading.
- **FR-005**: Changes to a printer (rename, set as default, renew access, delete) MUST follow the optimistic concurrency rule of the constitution, with the German message that the data was changed in the meantime.
- **FR-005a**: The printer's details page MUST show its history like the other admin pages (vendor page pattern): one entry per setup change (created, renamed with old and new name, made default, access renewed or withdrawn), each with who and when. A default change is recorded on both printers involved. Clearing the queue and status changes are not part of the history (FR-004d). The history is deleted with the printer.

**Devices and connectors**

- **FR-006**: Creating a printer MUST create exactly one device for it. The device is the access a connector installation uses to receive that printer's print jobs; it belongs to exactly one printer. The access is a certificate the installation creates on its computer (its private key never leaves that computer) and the Admin uploads to the printer; KILIAN registers it with the identity provider under a name that identifies the printer.
- **FR-007**: The printer's details page MUST show Admins the device's setup data (no secret) with a German instruction and a copyable install command, and the uploaded certificate's expiry date. Uploading MUST be refused unless the file is a valid, unexpired certificate made for this printer and not used by another printer.
- **FR-008**: The connector program MUST be installable on several computers and several times on the same computer; each installation serves one printer, set up with that printer's setup data, and keeps the printer-specific settings of feature 006 (local printer queue, placement) for its own printer.
- **FR-009**: A print job MUST be delivered only to the connector installation of its printer. A connector installation MUST NOT receive or see jobs of other printers.
- **FR-010**: "Zugang erneuern" (upload a replacing certificate) and "Zugang entziehen" (remove the certificate) MUST make the previous certificate stop working at once (within 10 seconds, SC-006). Deleting a printer MUST invalidate its device.
- **FR-011**: An installation whose certificate is not the one uploaded for the printer MUST be refused; the printer's details page MUST show a German warning with the time of the last refused attempt. Each job MUST be delivered to at most one installation.

**Default label printer**

- **FR-012**: When at least one label printer exists, exactly one label printer MUST be the default printer; when none exists, there is no default.
- **FR-013**: The first label printer created MUST become the default automatically. Creating further label printers MUST NOT change the default.
- **FR-014**: An Admin MUST be able to make any other label printer the default; the previous default loses the mark in the same change.
- **FR-015**: The default printer MUST NOT be deleted while other label printers exist; the last label printer MAY be deleted after a German warning.

**Printing (extends feature 006)**

- **FR-016**: Every label print request MUST name one label printer, and labels MUST be printed only on that printer. A request naming a printer that does not exist or is not a label printer MUST be refused with a German message, and nothing is printed.
- **FR-017**: The quantity dialog from the article details page (feature 006 FR-019), the quantity dialog from a delivery line (FR-020, including when the quick print opens it) and the "Alle Etiketten drucken" dialog (FR-021a) MUST offer a field "Drucker" listing the available label printers (FR-020a) by name, each whose status is not "Bereit" with its status in text; unavailable label printers are listed disabled with their status; the default printer is pre-selected every time the dialog opens when it is available, otherwise no printer is pre-selected and the User must choose one.
- **FR-018**: "Etiketten für Liefermenge drucken" (feature 006 FR-020) MUST print on the default printer without a dialog; its tooltip and accessible name MUST name the printer ("24 Etiketten auf „Laden" drucken für „Stumpenkerze rot"").
- **FR-019**: Confirmations and error messages of label printing MUST name the printer used.
- **FR-020**: When no label printer exists or none is available, every label print action MUST be disabled with the German hint "Kein Etikettendrucker eingerichtet." or "Kein Etikettendrucker verbunden.", and the data interface MUST refuse print requests.
- **FR-020a**: A printer is available when its status is "Bereit", "Pausiert", "Keine Etiketten" or "Fehler" (a connector installation is connected and the printer is switched on), and unavailable when it is "Ausgeschaltet", "Nicht verbunden" or "Noch nicht eingerichtet". When the default printer is unavailable, "Etiketten für Liefermenge drucken" MUST be disabled with a German hint naming the printer and its status, while the print dialogs stay usable with the other available printers. A print request naming an unavailable printer MUST be refused, and nothing is printed.
- **FR-021**: A failing printer MUST NOT cause a job to be printed on another printer. A failed or unknown outcome keeps the dialog open with its entries, so the User can choose another printer and retry.
- **FR-022**: Printing stays available to signed-in Users and Admins (feature 006 FR-016); only printer setup is reserved to Admins. The operational log of each print request (feature 006 FR-017) MUST include the printer.

**Introduction**

- **FR-023**: Nothing of the single-printer setup of feature 006 is carried over. After introduction no printer exists, and labels cannot be printed (FR-020) until an Admin creates the first printer and sets up its connector installation with the new setup data. The former connector access of feature 006 MUST stop working.

**Design**

- **FR-024**: All new interface elements MUST follow the design system (`.specify/memory/design-system/kittinger.md`, `kilian.md`, `design-guidelines.md`): the printer list and details page follow the admin list and details patterns of the vendor page, the "Drucker" field the form field rules, setup data is shown in a copyable form, all texts in German, WCAG 2.2 AA, keyboard-only use and phone layout from 360 px.

### Key Entities

- **Printer** (new): name, model, type (derived from the model), default mark (label printers only), status (FR-004a) and the time it was last reported, and its history of setup changes (FR-005a). Has exactly one device.
- **Queue entry**: one KILIAN job in a printer's local queue, as reported by its connector installation: time handed to the printer, number of labels, state. Read live from the connector installation, not stored in KILIAN.
- **Printer model** (new, fixed list): "LW450" with its type "Etikettendrucker" and label format S0929120. New models are added by a later feature.
- **Device** (new): the access of one printer's connector installation: setup data (no secret) and the uploaded certificate with its expiry date, registered with the identity provider under the printer's name. Belongs to exactly one printer and ends with it.
- **Connector installation**: one running instance of the connector program on a computer in the shop, set up with one device, printing on one local printer. Several may run on the same computer. Not stored in KILIAN beyond the printer's connection status.
- **Print request** (feature 006): gains the printer it is printed on.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: An Admin sets up a new printer in KILIAN, including copying the setup data, in under 2 minutes.
- **SC-002**: Two printers connected from the same computer and one from another computer print in parallel; in a test run of 20 jobs spread across them, 100 % of labels come out of the printer selected for their job, and none on another.
- **SC-003**: Printing on a non-default printer from any print dialog needs at most one action more than printing on the default printer.
- **SC-004**: Quick print from a delivery line still needs a single action and prints on the default printer in 100 % of test cases.
- **SC-005**: After a default reassignment, the next print dialog and quick print use the new default in 100 % of cases.
- **SC-006**: After "Zugang erneuern", "Zugang entziehen" or deleting a printer, the old connector installation receives no further job (checked within 10 seconds).
- **SC-007a**: A change of a printer's state at its computer (paused, out of labels, switched off, ready) is visible on the admin page within 30 seconds in 100 % of test cases.
- **SC-007b**: After "Warteschlange leeren", no removed job prints, even after the printer is resumed, and no job of another program is affected (checked with a foreign job in the same local queue).
- **SC-007**: Non-Admin Users can see printer status and view and clear queues, but can reach no printer setup function, neither in the interface nor through the data interface (checked for every setup action).

## Assumptions

- "Type" today has one value, "Etikettendrucker". Other types (for example receipt printers for the later Kassa receipts) and other models are added by later features; until then the default printer and the "Drucker" field only concern label printers.
- The printer-specific technical settings of feature 006 (local queue name, placement offsets, label lines) stay in each connector installation's configuration, not in KILIAN.
- Printers can be deleted rather than deactivated: they hold no business data that must be kept, and print requests are only kept in operational logs.
- The pre-selection in print dialogs is always the current default printer; KILIAN does not remember a User's or a device's last chosen printer.
- There is no separate test print on the printer's details page; an Admin checks a new printer by printing a label for any article with that printer selected.
- How the certificate is registered, how the connector signs in and proves its printer, and how jobs are routed to one installation is decided in `/speckit-plan`, within the security rules of the constitution (no secret anywhere, the connector has no inbound port).
- Printing from the article list or search results stays out of scope (feature 006).
