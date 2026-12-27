# Feature Specification: Fiscalization and Receipts (RKSV, Belege, Drucker)

**Feature Branch**: `worktree-011-fiscalization`

**Created**: 2026-11-21

**Status**: Draft

**Renumbered**: 011 → 012 on 2026-11-27, because feature 011 is now "Selectable Printers (Druckerverwaltung)",
[specs/011-printer-selection](../011-printer-selection/spec.md). This feature builds on its printer management.

**Update (2026-11-27)**: "update the specification to incorporate the changed printer preconditions from spec 011. This spec needs to add a new printer model (Star TSP143), a new printer type (Bondrucker) and a configuration in the register to select a printer from the existing options configured in the admin ui."

**Update (2026-11-30)**: "We need to go back to the specification phase for this task. In the meantime, card payments and printer management have been added, so please read the specs that are new since you branched off main, and update the spec accordingly." Feature 013 (card payments with SumUp Solo, [specs/013-card-payments-sumup](../013-card-payments-sumup/spec.md)) is now on main; this feature signs and prints card and split sales and card refunds as well (FR-036 to FR-039).

**Update (2026-12-02)**: after rebasing onto main with feature 014 (day closing review, [specs/014-day-closing-review](../014-day-closing-review/spec.md)), the maintainer decided: "the special receipts don't need to be available for regular users, so in the fiscalization tab is perfectly fine. For the receipt printing, also add the option to reprint any receipt to the overview and daily closing views of the register. Also the Withdrawals and deposits should get an option to print the receipt, but not automatically, because most times it's not needed. And the daily closing also gets the option to print the receipt when closing, so make that a checkbox. That just prints the most important parts of the day and the counted denominations if they were counted, so it's easier to check on the next day." (FR-004, FR-027 to FR-029, Story 8.)

**Update (2026-12-04)**: "Please adapt to use the cloud cashbox instead of the local install" and "only use the cashbox, not the full package that also includes automatic interaction with the fiscal authority for special receipts". The fiskaltrust Middleware 1.x on the shop's print server and the connector's relay to it (the "middleware connection", FR-046 to FR-049) are replaced by fiskaltrust's cloud cashbox ("fiskaltrust.CloudCashBox"), which KILIAN's backend calls directly over HTTPS. Only the bare cloud cashbox is used, not the "Carefree" bundle and not the FinanzOnline notification entitlement: KILIAN still never talks to FinanzOnline, and the manual FinanzOnline duties stay as specified. Printing is unchanged. See the Session 2026-12-04 clarifications; the revised wording is marked "(revised 2026-12-04)" or "(replaced 2026-12-04)".

**Input**: User description: "The spec is about fiscalization. I have decided to use the fiskaltrust open source solution. Please research the integration and testing requirements to integrate it. Each Kassa will be its own tool concerning RKSV. Any administrative task should be in the admin panel of the Kassa. The feature needs a few adjustments to the existing specs / code: when articles are in the checkout, deposits and withdrawals are not possible - the transaction type needs to be clear. There needs to be a "null transaction" to test the signature unit and printer - same rule applies. We need to print receipts. Our printers are Star TSP 143 connected to POS terminals via USB with 80mm paper. Any receipt should have the company logo and info (address, etc.) in addition to the legal requirements. I would suggest adapting the printing connector for labels and introducing a printers section in the admin UI. Multiple registers might share the same printer."

## Overview

Feature 010 records every sale, cancellation, deposit and withdrawal of a register ("Kassa"), and feature 013 lets sales be paid by card or split into cash and card, but neither signs nor prints anything, so it is not yet allowed for live use under the Registrierkassenpflicht (§ 131b BAO). This feature closes that gap:

- **Fiscalization.** Every register becomes its own cash register in the sense of the Registrierkassensicherheitsverordnung (RKSV): its own receipt chain, its own cash register identifier ("Kassen-ID") and its own registration in FinanzOnline. Every receipt is signed by a security device ("Sicherheitseinrichtung"), using the fiskaltrust cloud cashbox ("fiskaltrust.CloudCashBox", maintainer decision, revised 2026-12-04: before, a self-hosted middleware on the print server). KILIAN calls it directly over the internet; nothing fiscal runs in the shop. One signature creation device in the cloud is shared by all registers.
- **Receipts.** Every sale, cancellation and special receipt prints a receipt ("Beleg") on the receipt printer of its register, whether it is paid in cash, by card or both. Deposits and withdrawals are signed and printed only on request. Any receipt can be printed again from the day closing review. Each receipt carries the company logo and company data, everything § 132a BAO and the RKSV require, the payment parts, and the signature as a QR code.
- **Printers.** Receipt printers are set up in the existing admin page "Drucker" of feature 011: a new printer model "TSP143" (Star TSP143, USB, 80 mm paper) with the new printer type "Bondrucker". In each register's details the Admin chooses its receipt printer from the receipt printers set up there. Several registers may share one receipt printer.
- **Clear transaction types.** A transaction is a sale, a cancellation, a deposit, a withdrawal or a special receipt, never a mix. While the basket holds articles, no deposit, withdrawal or null receipt is possible.
- **Null receipt.** A "Nullbeleg" tests the signature device and the printer without moving money.
- **Day report.** Closing the day can print a short, unsigned "Tagesbericht" with the day's key figures and the counted denominations, to check the closing the next day.

All administrative tasks for fiscalization (connecting the register to its queue in the fiskaltrust cloud cashbox, start receipt, FinanzOnline guidance, monthly and yearly receipts, outages, data export, taking a register out of service) live in the admin panel of the register (Admin › Kassen › register details), tab "Fiskalisierung".

**Terms used in this spec**

| Term | German (UI) | Meaning |
|---|---|---|
| Security device | Sicherheitseinrichtung | The fiskaltrust cloud cashbox plus the signature creation device behind it that together sign each receipt (RKSV) (revised 2026-12-04) |
| Cloud cashbox | fiskaltrust-Cloud-Cashbox | fiskaltrust's hosted middleware ("fiskaltrust.CloudCashBox"). One cashbox for the shop holds one queue per register. KILIAN reaches it over HTTPS with the cashbox id and an access token; both are kept as secrets outside the database (FR-008) |
| Signature creation device | Signaturerstellungseinheit | The cloud certificate (A-Trust) that creates the signatures; one for all registers |
| Queue | Queue | The receipt chain of one register inside the cloud cashbox; one per register |
| Kassen-ID | Kassenidentifikationsnummer | The register's identifier as registered in FinanzOnline and printed on every receipt |
| Receipt number | Belegnummer | The fiscal, sequential receipt number assigned by the queue and printed on the receipt |
| Receipt | Beleg | The printed document for one transaction |
| Special receipt | Sonderbeleg | A signed receipt without money: start, null, monthly, yearly and stop receipt |
| Start receipt | Startbeleg | The first signed receipt of a register; nothing is signed before it |
| Null receipt | Nullbeleg | A signed receipt of 0,00 € used to test the device and printer and to end an outage |
| Monthly / yearly receipt | Monatsbeleg / Jahresbeleg | Null receipts due at the end of each month / year, recording the turnover counter |
| Stop receipt | Schlussbeleg | The last signed receipt of a register taken out of service; irreversible |
| Outage | Ausfall der Sicherheitseinrichtung | A period in which receipts cannot be signed |
| Receipt copy | Belegkopie | Any further print of a receipt after the original |
| Receipt printer | Bondrucker | A printer of the type "Bondrucker" (feature 011 printer management); today only the model "TSP143" |
| Printer model / type | Druckermodell / Druckertyp | As in feature 011: the Admin chooses the model, and the type follows from it ("TSP143" → "Bondrucker", "LW450" → "Etikettendrucker") |
| Connector installation | Connector-Installation | As in feature 011: one installation of the shop connector serves one printer; several can run on one computer |
| fiskaltrust connection | fiskaltrust-Verbindung | (replaced 2026-12-04, was "Middleware connection") KILIAN's read-only view of whether the cloud cashbox is configured and answered its last echo (FR-047, FR-048). Not a device and not managed in KILIAN |
| Data export | DEP-Export | The data collection protocol (Datenerfassungsprotokoll) of a register as required by the RKSV |

## Clarifications

### Session 2026-11-21

- Q: Where does the fiscal middleware run? → A: *(Revised by the maintainer on 2026-11-21 during planning.)* At first: self-hosted next to KILIAN in the cloud. Research showed that the open-source Launcher 2.0 does not support Austria yet (Austria stays on Middleware 1.x). Final answer: the fiskaltrust Middleware 1.x runs as a Windows service on the shop's print server, signing with the cloud signature creation device. A connector installation on the print server (the middleware connection, FR-046) relays signing requests from KILIAN to it. *(Superseded 2026-12-04: the fiskaltrust cloud cashbox, called directly by KILIAN; see Session 2026-12-04.)*
- Q: Which signature creation device? → A: One cloud signature creation device (A-Trust) shared by all registers; each register still has its own queue and Kassen-ID.
- Q: What runs on the counter computers with the receipt printers? → A: Windows; the receipt printers are Star TSP143 on USB, 80 mm paper.
- Q: How do receipts reach the customer? → A: Always printed automatically, for every transaction and special receipt; later prints are marked as copies. Digital receipts are out of scope. *(Revised 2026-12-02: deposits and withdrawals print only on request.)*
- Q: Where is the company data for receipts kept? → A: Once, globally, in a new Admin page "Firmendaten".
- Q: Who registers in FinanzOnline? → A: The maintainer, manually (FinanzOnline or the BMF app). KILIAN shows the data to enter, guides the steps and records their status; it does not call FinanzOnline itself.
- Q: Existing sales before go-live? → A: None; the system is not in production. Test data may be cleared; no migration of unsigned transactions is needed.
- Q: How is it tested without FinanzOnline or a real signature device? → A: A deterministic fake of the fiskaltrust cloud cashbox (a fake HTTP handler, revised 2026-12-04) and a fake printer with expected output files in the automated tests; a manual checklist on a real counter computer and TSP143 before go-live.
- Q: Should KILIAN open a cash drawer connected to the TSP143? → A: No, out of scope; the drawer is opened by hand.

### Session 2026-11-21 (clarify)

- Q: Should a sale still be finalized when the register's receipt printer is known not to be ready? → A: Yes, with a warning on the payment screen before finalizing; the confirmation offers "Beleg drucken".
- Q: Should a day closing also print a day report? → A: No; the day closing stays digital only. Only a due monthly or yearly receipt is printed with it. *(Revised 2026-12-02: an optional, unsigned day report, see Session 2026-12-02.)*
- Q: Does the shop need receipts with customer name and address (full invoices, § 11 UStG)? → A: No; every receipt is a small-amount invoice without customer data, and none is planned.

### Session 2026-11-27 (printer preconditions of feature 011)

- Q: Where are receipt printers set up now that feature 011 manages printers? → A: In feature 011's admin page "Drucker". This feature adds the model "TSP143" (Star TSP143) with the new type "Bondrucker"; it adds no admin section, print stations or label printer migration of its own.
- Q: How does a register get its receipt printer? → A: A new field "Bondrucker" in the register's master data (Admin › Kassen), chosen from the printers of type "Bondrucker" set up in "Drucker". Several registers may choose the same printer.
- Q: Is there a default receipt printer, like the default label printer? → A: No. The default printer of feature 011 stays a label-printer concept; each register names its receipt printer.
- Q: How is a receipt printer tested? → A: With a null receipt (Story 5), as feature 011 has no test print.
- Q: How does the fiscal middleware's relay fit the feature 011 rule "one connector installation per printer"? → A: It is its own connector installation with its own access, set up once for all registers in Admin › Kassen › "Middleware-Verbindung". The pattern is that of a feature 011 printer device: setup data without secret, a certificate created by the installation and uploaded by the Admin, renew and withdraw access, history, status. It is not a printer and does not appear in "Drucker" (FR-046, FR-047). *(Superseded 2026-12-04: there is no middleware connection any more, hence no device, certificate or page.)*

### Session 2026-11-30 (card payments of feature 013)

These answers were derived from feature 013 and the RKSV while updating the spec, not asked; `/speckit-clarify` may revisit them.

- Q: Are card and split sales signed like cash sales? → A: Yes. Under § 131b BAO, payments by debit or credit card count as cash turnover ("Barumsatz"). Every sale is signed and counted in the register's turnover counter, whatever its payment parts (FR-036).
- Q: When is a card sale signed and printed? → A: Only once it is recorded, after the card payment succeeded (feature 013 FR-023). A card payment that fails or is aborted records nothing, so nothing is signed or printed. A sale the server finalizes while no screen is open is signed and printed in the same way (FR-038).
- Q: When is a cancellation with a card refund signed? → A: Only after SumUp confirms the refund and the cancellation is recorded (feature 013 FR-036). A failed refund records, signs and prints nothing (FR-039).
- Q: What does the receipt show about the card? → A: The payment parts: "Bar" with the amount given and the change, "Karte" with its amount, SumUp's reference, and the card brand and last four digits (as decided below). It shows no full card number and no card holder. KILIAN prints no card slip; the customer's card receipt is the terminal's own (FR-032, FR-039).
- Q: Do the fiscal checks of this feature run before the card amount goes to the terminal? → A: Yes, like every other check of feature 013 FR-025. A card payment that has succeeded is always recorded and signed (FR-037).
- Q *(asked, `/speckit-clarify` 2026-11-30)*: Besides "Karte {Betrag}", what does a receipt show about the card payment? → A: SumUp's transaction reference plus the card brand and last four digits as SumUp reports them ("Visa •••• 4242"). Feature 013's card part gains these two values (FR-032).
- Q *(asked during `/speckit-plan` 2026-11-30)*: Feature 013 says KILIAN never sees or stores card data; does D still hold? → A: Yes. Brand and last four digits are stored on the card payment, and 012 amends 013's "Personal data" assumption. SumUp's refund has no reference of its own in feature 013, so a cancellation shows the original payment's reference.
- Q *(asked, `/speckit-clarify` 2026-11-30)*: What happens to the receipt of a card sale that is confirmed only after its payment was "Ergebnis unklar" (feature 013 FR-028)? → A: It is signed at once but not printed automatically. The register shows "Beleg nicht gedruckt" with "Beleg drucken" when it is next opened (FR-038).

### Session 2026-12-02 (after feature 014 and the rebase)

- Q: Where are special receipts (start, null, monthly, yearly, stop) listed, now that feature 014 merged the overview into the day closing review, whose "Belege" are only sales and cancellations? → A: Only in the register's "Fiskalisierung" tab (Admins). Regular users do not need them; the review stays as 014 defines it (FR-004).
- Q: Where can a receipt be printed again? → A: From the transaction details (as before) and from every entry of the "Belege" section of the "Tagesabschluss" review, for today and for earlier days (FR-028).
- Q: Do deposits and withdrawals print a receipt automatically? → A: No. They are signed as before, but their receipt is printed only when the User asks for it, in the dialog's confirmation or later from their details or the review's "Einlagen"/"Entnahmen" sections (FR-027).
- Q: Does the day closing print anything? → A: Optionally. The count step has a checkbox "Tagesbericht drucken" (off by default). When it is ticked, closing prints an unsigned day report with the key figures and, if they were counted, the denominations (FR-029).
- Q: Does the day report name the person who closed the day? → A: Yes, "Abgeschlossen von {Name}"; it is an internal printout and helps the next day's check (FR-029).
- Q: How are reprints offered in lists (review sections, "Sonderbelege")? → A: As quiet icon buttons (printer icon for the original, printer stack for a copy) with the accessible name and tooltip "Beleg {Nr} drucken" / "Belegkopie {Nr} drucken", as the design system defines row tools (FR-028).
- Q: How does the User learn about the receipt of a card sale that was finished without a screen, now that 013 announces a finished card payment only in the browser tab that followed it (main, #91)? → A: Through this feature's own signals: the register's tile and the sales screen show "Belege nicht gedruckt: {n}" and the transaction details offer "Beleg drucken"; nothing depends on 013's announcement (FR-038).

### Session 2026-12-04 (fiskaltrust cloud cashbox)

Maintainer decision 2026-12-04: "Please adapt to use the cloud cashbox instead of the local install" and "only use the cashbox, not the full package that also includes automatic interaction with the fiscal authority for special receipts". The answers below were taken in the maintainer session that followed and are binding defaults; `/speckit-clarify` may revisit them.

- Q: Where does the signing run now? → A: In fiskaltrust's cloud cashbox (hosted middleware). KILIAN's backend calls it directly over HTTPS (outbound port 443 only, no fixed IP, nothing in the shop). The self-hosted Middleware 1.x on the print server, its connector role and the relay are dropped.
- Q: Which fiskaltrust product? → A: The bare cloud cashbox only. Not the "Carefree" bundle and not the FinanzOnline notification entitlement (`AT_FON_NOTIFICATION`). KILIAN never talks to FinanzOnline; registration, the start receipt check, the yearly receipt check, outage reports and the data export stay manual duties of the Admin, as specified.
- Q: Where are the cashbox id and the access token kept? → A: Both as secrets in Azure Key Vault (it exists since feature 013), handed to the app through Container Apps secret references. The POS system id and the API base URL are plain app settings. They are never in the database, logs, screens, history or exports (FR-008, SC-008). They are configured by infrastructure code or in Key Vault, never in KILIAN's UI.
- Q: What replaces the "Middleware-Verbindung" page? → A: Nothing to manage: a small read-only status "fiskaltrust-Verbindung" ("Nicht eingerichtet", "Verbunden", "Zugangsdaten abgelehnt", "Nicht erreichbar", with the time of the last echo). It is shown in the header of the "Fiskalisierung" tab and on the admin list of registers (FR-047, FR-048). It shows no secret.
- Q: How does the queue connection (FR-007) check the queue now? → A: KILIAN asks the cloud cashbox directly (echo, and whatever the spike shows identifies the Kassen-ID) instead of going through a relay.
- Q: What happens to outages? → A: As designed. "Middleware unreachable" now reads "fiskaltrust not reachable": the 3 s mark, the outage receipt with the Zweitschrift, lookup, late signing, the closing null receipt, device failure and the 48-hour report are unchanged. Signing runs in an in-process worker of the backend, strictly in recording order per queue, also when several replicas run.
- Q: What about the data export? → A: KILIAN asks the cloud journal endpoint for the DEP. If the spike shows the cloud API cannot serve it, the tab links to the export in the fiskaltrust portal instead (the Admin downloads it there; KILIAN records that it was done).
- Q: Does printing change? → A: No. Receipts are rendered by KILIAN and printed through feature 011's printer connectors on the TSP143 as before; the connector no longer has any fiscal role.
- Q: Cost and retention? → A: About €74 a year for the cloud cashbox, borne by the maintainer. fiskaltrust keeps digital receipts for three months only; KILIAN keeps its own complete copy of every request and response for seven years (FR-014, FR-052).

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Signed receipt for every sale (Priority: P1)

A User finalizes a sale at "Kassa 1" as in feature 010. Within a few seconds the receipt printer next to the register prints the receipt: company logo, company name and address, UID number, the register's Kassen-ID, the fiscal receipt number, date and time, every line with count, name, price and tax rate, discounts, the total, the totals per tax rate, the payment (cash with the amount given and the change, card with its amount, or both), and the signature as a QR code. When the customer pays by card (feature 013), the receipt prints as soon as the terminal reports success. The customer takes the receipt; the card slip, if wanted, comes from the terminal. Cancellations print their own receipts in the same way. Deposits and withdrawals are signed too, but print their receipt only when the User asks for it.

**Why this priority**: Signing and handing over a receipt is the legal precondition for using the register at all (§ 131b, § 132a BAO, RKSV). Without it nothing else in this feature has value.

**Independent Test**: With "Kassa 1" fiscalized (Story 2) and a receipt printer assigned (Story 3), finalize a sale with a 20 % and a 10 % article, a line discount and cash given; check the printed receipt contains every item of FR-030 and FR-031, that the BMF Belegcheck app accepts its QR code, and that the receipt number follows the previous one of this register. Then, with the fake card terminal of feature 013, finalize a split sale and cancel it; check both receipts show the payment parts (FR-032).

**Acceptance Scenarios**:

1. **Given** a fiscalized register with an assigned receipt printer, **When** the User finalizes a sale, **Then** the sale is signed and its receipt is printed without a further action, and the confirmation on screen shows the fiscal receipt number.
2. **Given** a printed sale receipt, **When** it is read, **Then** it shows all mandatory content (FR-030), the company data (FR-031) and a QR code that the BMF Belegcheck app verifies.
3. **Given** a sale with a 20 % and a 10 % article and a transaction discount, **When** its receipt is printed, **Then** each line shows its tax-rate marker, and a tax table shows net, tax and gross per tax rate whose gross amounts add up to the total.
4. **Given** a finalized sale, **When** it is cancelled (feature 010, Story 7), **Then** the cancellation is signed as a void that refers to the original receipt and prints a receipt titled "Storno" with the original's receipt number.
5. **Given** a deposit or withdrawal is recorded, **When** it is finalized, **Then** it is signed and nothing is printed; the confirmation offers "Beleg drucken", which prints a receipt titled "Einlage" or "Entnahme" with amount and reason and no turnover.
6. **Given** a sale with return lines and a negative total, **When** its receipt is printed, **Then** the return lines show negative counts and amounts and the payment shows "Auszahlung".
7. **Given** two registers in the shop, **When** a sale is finalized on each, **Then** each receipt shows its own register's Kassen-ID, and receipt numbers follow each register's own sequence.
8. **Given** a sale of 47,30 € with a cash part of 20,00 € (50,00 € given) and a card part of 27,30 € (feature 013), **When** the terminal reports success, **Then** the sale is signed as turnover of 47,30 € and its receipt is printed without a further action. The receipt shows "Bar 20,00 €", "Gegeben 50,00 €", "Rückgeld 30,00 €" and "Karte 27,30 €" with SumUp's reference and the card as SumUp reports it (for example "Visa •••• 4242"), never the full card number.
9. **Given** a card payment that fails or is aborted, **When** the payment screen returns to its earlier state, **Then** nothing is signed and nothing is printed.
10. **Given** a card payment that succeeds after the screen was closed (feature 013 FR-026), **When** the sale is finalized by the server, **Then** it is signed and its receipt is printed on the register's receipt printer. If it could not be printed, the register's tile and the sales screen show "Belege nicht gedruckt: 1", and the transaction details offer "Beleg drucken".
12. **Given** a card payment shown as "Ergebnis unklar" (feature 013 FR-028), **When** SumUp or an Admin's resolution later confirms its success, **Then** the sale is signed but no receipt is printed automatically. The register's tile and the sales screen show "Belege nicht gedruckt: 1", and "Beleg drucken" in the transaction details or the review's "Belege" prints the original.
11. **Given** a sale with a card part of 25,00 €, **When** it is cancelled and SumUp confirms the refund (feature 013 FR-036), **Then** the cancellation is signed as a void and its receipt "Storno zu Beleg {Nummer}" shows "Karte −25,00 € (Erstattung)" with the original payment's SumUp reference and card. If the refund fails, nothing is signed or printed.

---

### User Story 2 - Put a register into fiscal operation (Priority: P1)

An Admin opens "Admin › Kassen › Kassa 1", tab "Fiskalisierung". The tab shows a step-by-step guide and the register's fiscal status. The Admin enters the identifier of the queue the maintainer created for this register in the fiskaltrust portal. KILIAN checks the connection to the fiskaltrust cloud cashbox and shows the register's Kassen-ID and the signature device's certificate serial number. The guide lists exactly what to register in FinanzOnline: the signature creation device, once for all registers; the register with its Kassen-ID; and the AES key, taken from the fiskaltrust portal. Once registered, the Admin creates the start receipt; it is printed, and the guide asks them to check it with the BMF Belegcheck app and confirm the check. From the start receipt on, the register can sell.

**Why this priority**: No register may sign, and therefore sell, before it is set up and its start receipt exists. Together with Story 1 this is the smallest legal operation.

**Independent Test**: With a new register and the fake cloud cashbox, open "Fiskalisierung", check that sales are refused with a German message pointing to the setup; enter an unknown queue identifier and check the German error; enter the correct one and check Kassen-ID and certificate serial number are shown; mark the FinanzOnline steps done, create the start receipt, check it is printed and marked "Startbeleg", and that sales now work.

**Acceptance Scenarios**:

1. **Given** a register that is not fiscalized, **When** a User opens it at "Kassa", **Then** its tile shows "Nicht fiskalisiert" (text and icon), and every sale, cancellation, deposit, withdrawal and null receipt is refused with a German message that an Admin must set up the fiscalization first.
2. **Given** the "Fiskalisierung" tab of a register, **When** the Admin enters the queue identifier and confirms, **Then** KILIAN checks the connection. On success it shows the Kassen-ID, the certificate serial number of the signature device and the status "Verbunden – Startbeleg fehlt". On failure a German message says what failed (fiskaltrust not configured, fiskaltrust not reachable, queue unknown to the cloud cashbox, queue already used by another register), and nothing is saved.
3. **Given** a connected register, **When** the Admin views the guide, **Then** it lists the FinanzOnline steps with the values to enter (signature device type and certificate serial number; Kassen-ID of the register; where to find the AES key in the fiskaltrust portal), each value with a copy action, and each step can be marked as done with date and person.
4. **Given** a connected register, **When** the Admin chooses "Startbeleg erstellen" and confirms, **Then** the start receipt is signed and printed (title "Startbeleg"), and the register's status becomes "In Betrieb – Startbeleg prüfen".
5. **Given** a start receipt, **When** the Admin confirms "Startbeleg mit BMF-App geprüft", **Then** the status becomes "In Betrieb" and the check is recorded with date and person.
6. **Given** the fiskaltrust cashbox credentials (revised 2026-12-04), **When** KILIAN is set up for the cloud cashbox, **Then** the cashbox id and access token exist only as Key Vault secrets handed to the app by the infrastructure configuration. No screen, database column, log, history entry or export of KILIAN holds or shows them; the "Fiskalisierung" tab shows only whether the connection is configured and whether the last echo succeeded.
7. **Given** a queue already connected to register A, **When** an Admin tries to connect it to register B, **Then** it is refused with a German message naming register A.
8. **Given** a register in operation, **When** any User or Admin views its "Fiskalisierung" tab, **Then** only Admins see it; Users neither see the tab nor can call its functions.

---

### User Story 3 - Set up receipt printers and assign them to registers (Priority: P2)

An Admin opens "Admin › Drucker" (feature 011) and chooses "Drucker anlegen". They enter the name "Bondrucker Theke" and pick the new model "TSP143"; KILIAN shows the type "Bondrucker". As for any printer of feature 011, they set up a connector installation on the counter computer the TSP143 is plugged into and upload its certificate, and the printer shows "Bereit". In the master data of "Kassa 1" and "Kassa 2" they choose "Bondrucker Theke" in the new field "Bondrucker". A null receipt (Story 5) on each register comes out of that printer.

**Why this priority**: Receipts can only be printed once a receipt printer is set up and assigned. It reuses the printer management of feature 011 and is a one-time setup.

**Independent Test**:

1. Create a printer of model "TSP143" and check its type is "Bondrucker" and that it gets no default mark.
2. Connect a (fake) connector installation and check the status "Bereit".
3. Choose it as receipt printer of two registers.
4. Create a null receipt on each and check both are printed on it.
5. Try to delete it and check the refusal names both registers.
6. Check that label printers are not offered as receipt printers, and receipt printers are not offered in any label print dialog.

**Acceptance Scenarios**:

1. **Given** the Admin creates a printer in "Drucker" (feature 011, Story 1), **When** they open the model list, **Then** it offers "LW450" and the new "TSP143". Choosing "TSP143" shows the type "Bondrucker" read-only. Everything else works as for a label printer: name rules, device, setup data, certificate upload, renewing and withdrawing access, history.
2. **Given** printers of both types, **When** the printer list or the start page card "Drucker" (feature 011) is shown, **Then** each printer shows its type, and only label printers can carry the mark "Standarddrucker"; "Als Standard festlegen" is not offered for a "Bondrucker".
3. **Given** a receipt printer, **When** its connector installation reports its state, **Then** the status uses the feature 011 values, with "Kein Papier" instead of "Keine Etiketten"; an open cover counts as "Fehler" with the printer's message. Its queue lists the KILIAN receipts waiting or printing ("Beleg {Belegnummer} – {Kassa}") instead of a number of labels, and "Warteschlange leeren" works as in feature 011.
4. **Given** a register's master data (Admin › Kassen › register), **When** the Admin edits it, **Then** a field "Bondrucker" lists every printer of type "Bondrucker" by name, with its status in text.
   - Unavailable printers (feature 011 FR-020a) can be chosen too, marked with their status, because a printer can be set up before it is switched on.
   - Several registers may choose the same printer.
   - The field can stay empty.
5. **Given** a receipt printer chosen by registers, **When** the Admin tries to delete it, **Then** it is refused with a German message naming the registers ("Der Drucker ist Bondrucker der Kassen Kassa 1, Kassa 2."). Renaming it changes nothing for the registers.
6. **Given** label printing (features 006 and 011), **When** a User opens any label print dialog or uses quick print, **Then** only label printers are offered or used; receipt printers never appear there, and the default printer stays a label printer.

---

### User Story 4 - Company data on receipts (Priority: P2)

An Admin opens "Admin › Firmendaten" and enters the company name, address, UID number, phone, e-mail, website, an optional header and footer text ("Danke für Ihren Einkauf!"), and uploads the logo. A preview shows how the top and bottom of a receipt will look on 80 mm paper. Every receipt printed afterwards uses these data.

**Why this priority**: Name and address of the business are mandatory on every receipt, and the logo and contact details were requested; it is a small, one-time setup.

**Independent Test**: Enter all fields and a colour logo, check the preview shows the logo in black and white at receipt width; print a null receipt and compare; leave the name empty and check saving is refused; check a register cannot be put into operation while name or address are missing.

**Acceptance Scenarios**:

1. **Given** the "Firmendaten" page, **When** the Admin saves name, street, postcode, town and country, **Then** they are stored with a history entry; the UID number, phone, e-mail, website, header and footer text are optional.
2. **Given** the Admin uploads a logo (PNG, JPEG or SVG, at most 2 MB), **When** it is saved, **Then** the preview shows it converted to black and white and scaled to the receipt width; files of other types or larger sizes are refused with a German message.
3. **Given** incomplete company data (name or address missing), **When** an Admin tries to create a start receipt, **Then** it is refused with a German message linking to "Firmendaten".
4. **Given** the company data are changed, **When** the next receipt is printed, **Then** it shows the new data; a copy of an older receipt shows the data stored with that receipt.

---

### User Story 5 - Clear transaction types and the null receipt (Priority: P3)

A User has scanned two articles and wants to put change money into the drawer. "Einlage", "Entnahme" and "Nullbeleg" are not available while the basket holds articles; a hint explains that the sale must be finished or discarded first. With an empty basket, the User chooses "Nullbeleg": a signed receipt of 0,00 € is printed, which shows that the signature device and the printer work.

**Why this priority**: The rule removes ambiguous transactions that the receipt chain cannot represent; the null receipt is the everyday self-test. Both are small and depend on Stories 1–3.

**Independent Test**: Scan an article and check "Einlage", "Entnahme" and "Nullbeleg" are disabled with the hint; send a deposit request while a sale is being finalized and check both are recorded as separate transactions of one type each; empty the basket, create a null receipt and check it is printed with title "Nullbeleg", amount 0,00 € and QR code, and that the balance and turnover are unchanged.

**Acceptance Scenarios**:

1. **Given** the basket holds at least one line, **When** the User looks at the sales screen, **Then** "Einlage", "Entnahme" and "Nullbeleg" are disabled and a German hint says that the open sale must first be finished or discarded.
2. **Given** the deposit, withdrawal or null receipt dialog is open, **When** a barcode is scanned, **Then** no article is added and nothing in the dialog changes.
3. **Given** an empty basket on a register in operation, **When** the User chooses "Nullbeleg" and confirms, **Then** a null receipt is signed and printed, listed in the register's "Fiskalisierung" tab with type "Nullbeleg", and the cash balance, turnover and business day are unchanged.
4. **Given** a register whose day is closed or whose previous day closing is missing, **When** the User creates a null receipt, **Then** it is allowed (special receipts do not belong to a business day).
5. **Given** the data interface, **When** a request mixes article lines with a deposit or withdrawal amount, **Then** it is refused with a German message; a sale needs at least one line, and a deposit, withdrawal or null receipt has none.

---

### User Story 6 - Keep selling when signing fails (Priority: P3)

The signature device cannot be reached. The User keeps selling: each receipt is printed with "Sicherheitseinrichtung ausgefallen" instead of a valid signature, and the sales screen and the selection page show the outage. Once the device works again, a null receipt ("Sammelbeleg") ends the outage, and all receipts of the outage are kept in the correct order. If the outage lasts longer than 48 hours, the register's "Fiskalisierung" tab tells the Admin that it must be reported to FinanzOnline and lets them record the report.

**Why this priority**: The RKSV explicitly allows selling during an outage, and a shop cannot stop at the counter because a cloud service is slow. It depends on Stories 1 and 2.

**Independent Test**: With the fake cloud cashbox switched to "signature device down", finalize three sales; check each receipt is printed with "Sicherheitseinrichtung ausgefallen" and the outage is shown; switch the fake back; check the outage is ended by a printed "Sammelbeleg", the three sales are in order, and the outage (start, end, number of receipts) is listed in the tab; simulate 49 hours and check the reporting hint and record it.

**Acceptance Scenarios**:

1. **Given** the signature device reports a failure, **When** a sale is finalized, **Then** the sale is recorded and its receipt is printed with the caption "Sicherheitseinrichtung ausgefallen" exactly as returned by the security device, within the time of FR-021.
2. **Given** an ongoing outage, **When** Users open "Kassa", **Then** the affected registers show "Sicherheitseinrichtung ausgefallen seit {Zeit}" with a warning icon, and the sales screen shows a permanent warning; selling stays possible.
3. **Given** an outage, **When** it is ended by a null receipt (FR-019: automatically after late signing, or by "Nullbeleg erstellen (Ausfall beenden)" or before a day closing), **Then** the null receipt is printed ("Sammelbeleg" or "Ausfall-Nacherfassung"), and the outage is listed with start, end and number of affected receipts in the register's "Fiskalisierung" tab. A null receipt still answered with a failure leaves the outage open.
4. **Given** the security device was not reachable at all for a transaction, **When** it becomes reachable, **Then** the transaction is signed afterwards in recording order and marked as signed late, without being printed again; its stored receipt shows the late signature on any later copy.
5. **Given** an outage longer than 48 hours, **When** an Admin opens the register's "Fiskalisierung" tab, **Then** a warning says the outage must be reported to FinanzOnline with start time and Kassen-ID, and the Admin can record "Ausfall gemeldet" with date and person; the warning also appears on the admin start tile "Kassen".
6. **Given** the shared signature device fails, **When** several registers are in operation, **Then** each affected register shows and records its own outage.

---

### User Story 7 - Monthly and yearly receipts, data export, end of operation (Priority: P4)

On the last day of a month the User closes the day as usual; KILIAN creates and prints the monthly receipt along with it. In December it is the yearly receipt, and the "Fiskalisierung" tab reminds the Admin to check it with the BMF app. Once a quarter the Admin exports the data collection protocol of each register and stores it outside KILIAN; the tab shows the last export date. When a register is retired, the Admin creates the stop receipt after a clear warning that the register can never sign again.

**Why this priority**: Required periodically or once in a register's life, not for daily selling.

**Independent Test**: With the clock set to 30 November, close the day and check a monthly receipt is printed and listed; with no transaction on the last days of a month, check the monthly receipt is created before the first transaction of the new month; on 31 December check the yearly receipt and the reminder; export the data for a period and check the file is offered for download; create a stop receipt and check every further transaction and special receipt is refused.

**Acceptance Scenarios**:

1. **Given** a register in operation, **When** the last business day of a month is closed, **Then** the monthly receipt is signed and printed together with the closing ("Monatsbeleg {Monat}").
2. **Given** no day was closed in the last days of a month, **When** the first transaction of the new month is started, **Then** KILIAN first creates and prints the missing monthly receipt, then records the transaction.
3. **Given** December, **When** the monthly receipt is due, **Then** a yearly receipt ("Jahresbeleg {Jahr}") is created instead, and the "Fiskalisierung" tab shows "Jahresbeleg mit BMF-App prüfen" until an Admin confirms the check.
4. **Given** the "Fiskalisierung" tab, **When** the Admin chooses "DEP exportieren" with a period, **Then** the data collection protocol of that register for the period is offered as a download, and the export is recorded with date, period and person.
5. **Given** the last export of a register is older than three months, **When** the tab or the admin start tile "Kassen" is shown, **Then** a reminder to export and store the data externally is displayed.
6. **Given** the Admin chooses "Kassa außer Betrieb nehmen (Schlussbeleg)", **When** they confirm a warning that this cannot be undone and type the register's name, **Then** the stop receipt is signed and printed, the register is deactivated, every further transaction or special receipt on it is refused, and the guide lists the FinanzOnline deregistration step.
7. **Given** a register with an open business day, **When** the Admin tries to create the stop receipt, **Then** it is refused with a German message that the day must be closed first.

---

### User Story 8 - Print on request: reprints, deposits and withdrawals, day report (Priority: P5)

A customer asks for their receipt again, or the printer ran out of paper. The User opens "Tagesabschluss", expands "Belege", and chooses "Beleg drucken" on the sale (or does so in the transaction's details). If the original was never printed successfully, the original is printed; otherwise a copy marked "BELEGKOPIE" is printed. A deposit of change money prints nothing, unless the User chooses "Beleg drucken" in its confirmation. At the end of the day the User counts by denominations, ticks "Tagesbericht drucken" and closes; a short day report with the figures and the counted denominations comes out of the receipt printer for the next morning's check.

**Why this priority**: Recovers from printer problems and customer requests, and supports checking the closing; selling works without it.

**Independent Test**: Let the fake printer fail on a sale; check the confirmation says the receipt was not printed and offers "Beleg drucken"; print it from the review's "Belege" and check it is the original; print again and check it is marked "BELEGKOPIE" with the same receipt number and signature. Record a deposit and check nothing is printed until "Beleg drucken". Close a day by denominations with "Tagesbericht drucken" ticked and check the printed report.

**Acceptance Scenarios**:

1. **Given** a receipt could not be printed, **When** the sale is finalized, **Then** the sale stays recorded and signed, a German message says the receipt was not printed and why (as far as known), and offers "Beleg drucken".
2. **Given** a transaction whose receipt was never printed successfully, **When** the User chooses "Beleg drucken", **Then** the original is printed.
3. **Given** a transaction whose receipt was printed (or whose print outcome is unknown), **When** the User prints it again, **Then** the receipt shows "BELEGKOPIE" clearly at the top and bottom, with the same content, number and signature as the original, and the print is recorded.
4. **Given** the transaction details, **When** they are opened, **Then** they show the fiscal receipt number, the signature status (signed, signed late, device failed, pending) and the print status with the number of copies.
5. **Given** the "Tagesabschluss" review of today or an earlier day (feature 014), **When** the User expands "Belege", **Then** every sale and cancellation has "Beleg drucken" (or "Belegkopie drucken" once printed), with the same rule as in the details; the sections "Einlagen" and "Entnahmen" offer the same for deposits and withdrawals.
6. **Given** a deposit or withdrawal was just recorded, **When** the confirmation is shown, **Then** nothing has been printed, and "Beleg drucken" prints its original ("Einlage"/"Entnahme", amount, reason, signature).
7. **Given** the count step of the day closing, **When** the User ticks "Tagesbericht drucken" (off by default) and closes, **Then** the day closes as in 010/014 and the receipt printer prints the day report of FR-029; with "Nach Stückelung" it lists each denomination with count and subtotal, with "Gesamtbetrag" only the counted total.
8. **Given** the day report could not be printed (printer not ready, no receipt printer), **When** the day is closed, **Then** the closing stays done, a German message says the report was not printed and why, and "Tagesbericht drucken" is offered there and in the review of that closed day.

---

### Edge Cases

- A sale is finalized but the security device answers slowly: the receipt waits at most the time of FR-021, then the sale is treated as an outage receipt (Story 6); a late answer never prints a second receipt.
- The same finalize request arrives twice (retry after a dropped connection): it is signed once and printed once (feature 010, FR-029).
- Two devices finalize sales on the same register at the same moment: both are signed in recording order; fiscal receipt numbers follow that order.
- Several registers share one receipt printer: receipts are printed one after the other, never interleaved; each receipt names its register.
- The receipt printer is offline or out of paper:
  - Known beforehand (status other than "Bereit", feature 011 FR-004a): the payment screen warns "Bondrucker nicht bereit – der Beleg kann nicht gedruckt werden." before finalizing, and finalizing stays possible (FR-022a).
  - In every case: the sale is recorded and signed, the error and "Beleg drucken" are offered (Story 8), and the register's tile shows "Bondrucker nicht bereit".
- No receipt printer is assigned to a register in operation: transactions are refused with a German message that a receipt printer must be assigned, because a receipt must be issued.
- The receipt printer is unavailable ("Nicht verbunden", "Ausgeschaltet", "Noch nicht eingerichtet", feature 011 FR-020a): printing fails immediately with the printer's name and status; nothing is queued for later printing, and no other printer is used instead (feature 011 FR-021).
- The receipt printer of a register is deleted in "Drucker": refused while a register names it (Story 3); an Admin first chooses another receipt printer or none for those registers.
- The receipt printer's access is renewed or withdrawn (feature 011 Story 4) while receipts are printing: the running print ends as "unknown" or "failed", and the User is offered "Beleg drucken" (Story 8).
- A cancellation of a sale signed during an outage: it is signed as a void referring to the original's receipt.
- A monthly receipt is due while the security device is down: it is created as soon as the device is reachable again, before the outage-ending null receipt is counted as done.
- The day closing is reopened (feature 010, FR-044) after the monthly receipt was printed: the monthly receipt stays; it is not created twice.
- The register is deactivated (feature 010, FR-009) without a stop receipt: its queue stays intact; reactivating it continues the same receipt chain.
- An Admin changes the queue of a register in operation to another queue: refused; a register can be connected to another queue only before its start receipt.
- fiskaltrust cannot be reached (the shop's internet connection is down, or the cloud cashbox does not answer) while the counter computers and printers still work: receipts are printed as outage receipts (FR-017) and signed late once fiskaltrust is reachable again (revised 2026-12-04; before, this was the print server running the middleware being off). A print server that is off no longer affects signing, only label printing.
- The company logo is very wide or very tall: it is scaled to fit the receipt width and at most 25 mm height, keeping its proportions.
- An article name is longer than one receipt line: it wraps; amounts stay right-aligned.
- A sale with 100 lines: the receipt is printed completely in one piece.
- The total is 0,00 € (exchange): a sale receipt is printed with 0,00 €.
- Characters outside the printer's character set (for example emoji in an article name) are replaced by "?"; German umlauts, ß and € print correctly.
- A deposit or withdrawal is recorded while the security device cannot be reached: nothing is printed, so no outage receipt or Zweitschrift exists; it is signed once the device is reachable. If the User prints it before that, the print follows FR-017 like any other.
- The day report is requested on a register without a receipt printer, or the printer is unavailable: the day still closes; the report is not printed and can be printed later from the closed day's review.
- A card payment stays "Ergebnis unklar" and its success is confirmed minutes or hours later: the sale is signed, but nothing prints at the counter, where another customer may be served by then. "Beleg drucken" prints the original (FR-038).
- A card payment succeeds while the security device is down: the sale is recorded and printed as an outage receipt (FR-017) and signed late. The card payment is never undone because of signing.
- A card payment succeeds although a fiscal check would refuse the sale now, for example because the register's receipt printer was removed during the payment: the sale is recorded and signed, because the customer was charged (FR-037). Printing fails with the message of FR-022, and "Beleg drucken" is offered.
- A card payment starts at 23:59 on the last day of a month and succeeds at 00:01: the sale belongs to the business day that was open when it started (feature 013), but it is recorded and signed at 00:01, in the new month. The monthly receipt of the old month, now due, is therefore created first, and the sale follows it in the receipt chain (FR-037).
- The refund of a card cancellation is confirmed but the security device is down: the cancellation is recorded and printed as an outage receipt and signed late; the refund stays.
- The cashbox access token or id configured for KILIAN is revoked, expired or wrong (the cloud cashbox answers 401/403): signing fails like an unreachable cashbox and is treated as an outage (Story 6). The "fiskaltrust-Verbindung" status says "Zugangsdaten abgelehnt" without showing any value, and the Admin corrects the Key Vault secret (revised 2026-12-04).
- The cloud cashbox answers faster than 3 s only most of the time and a burst of sales exceeds its limit (about 30 receipts a minute): the surplus waits in recording order, is printed as outage receipts after 3 s and signed late (Story 6). The shop's sales rate does not reach this limit in normal operation.

## Requirements *(mandatory)*

### Functional Requirements

**Transaction types (changes feature 010)**

- **FR-001**: Every transaction MUST have exactly one type: sale, cancellation, deposit, withdrawal, or special receipt (start, null, monthly, yearly, stop). A sale MUST have at least one line; every other type MUST have no article lines.
- **FR-002**: While the basket holds at least one line, or a card payment for it runs (feature 013 FR-021), the sales screen MUST disable "Einlage", "Entnahme" and "Nullbeleg" with a German hint; while one of their dialogs is open, scans MUST NOT add articles. The data interface MUST refuse any request that mixes lines with a deposit or withdrawal amount.
- **FR-003**: Both roles MUST be able to create a null receipt ("Nullbeleg") on a register in operation from the sales screen with an empty basket, after a confirmation; Admins MUST also be able to create one from the register's "Fiskalisierung" tab.
- **FR-004**: Special receipts MUST be recorded in the register's transaction sequence (with the next number of feature 010, FR-031) and listed, with type, number, time and signature and print status, only in the register's "Fiskalisierung" tab (Admins), filterable by period; they are not part of the day closing review of feature 014. They MUST NOT change the cash balance or the turnover total, MUST NOT open a business day, and MUST be allowed when the day is closed or a previous day closing is missing.

**Fiscal setup (admin panel of the register)**

- **FR-005**: Each register's details page MUST have a tab "Fiskalisierung", visible to and usable by Admins only, holding every fiscal administrative function of this feature.
- **FR-006**: The tab MUST show the register's fiscal status, one of: "Nicht fiskalisiert", "Verbunden – Startbeleg fehlt", "In Betrieb – Startbeleg prüfen", "In Betrieb", "Ausfall seit {Zeit}", "Außer Betrieb (Schlussbeleg)". The status MUST also be shown on the register's tile at "Kassa" whenever it is not "In Betrieb".
- **FR-007**: An Admin MUST be able to connect the register to its queue by entering the queue's identifier. KILIAN MUST check directly with the fiskaltrust cloud cashbox that the queue exists, and show the Kassen-ID (and, when the cloud cashbox reports it, the signature device's certificate serial number) before saving (revised 2026-12-04; before, through the middleware connection). One queue MUST belong to at most one register. The queue MUST be changeable only before the start receipt.
- **FR-008** (revised 2026-12-04): The fiskaltrust cashbox id and access token MUST exist only as Azure Key Vault secrets, handed to the app through Container Apps secret references; the POS system id and the API base URL are plain app settings, configured by the infrastructure code. KILIAN MUST NOT store them in its database or history, return them in any API response, show them on any screen, write them to logs or include them in exports. The app MUST refuse to start signing, and the status MUST say "Nicht eingerichtet", while a required value is missing.
- **FR-009**: The tab MUST guide the FinanzOnline registration with these steps. Each step shows the values to enter, each value with a copy action, and can be marked as done (date, person):
  1. Register the signature creation device. It is shared by all registers, so marking it done applies to all.
  2. Register the cash register with its Kassen-ID and the AES key. The guide says where the AES key is found in the fiskaltrust portal; KILIAN does not hold it.
  3. Check the start receipt with the BMF Belegcheck app.
  4. After a stop receipt: deregister the cash register.
- **FR-010**: An Admin MUST be able to create the start receipt once the register is connected, a receipt printer is assigned and the company data are complete (FR-034). Before the start receipt, every transaction and special receipt other than the start receipt MUST be refused with a German message.
- **FR-011**: Every fiscal admin action (connect, mark a step done, start/null/stop receipt, outage reported, export) MUST be recorded in the register's history with time and person, without secret values.

**Signing**

- **FR-012**: Every transaction and special receipt MUST be signed by the register's queue, after it is recorded and outside the recording itself, so that a slow or failed signing never undoes or blocks the recording.
- **FR-013**: Signing MUST happen in the order of recording per register and MUST be idempotent: repeating a signing request for the same transaction MUST NOT create a second fiscal receipt.
- **FR-014**: For each transaction KILIAN MUST store, unchangeably and for at least seven years: the fiscal receipt number, the signature data to be printed, the signature status (pending, signed, signed late, device failed) and the time of signing.
- **FR-015**: A cancellation MUST be signed as a void that refers to the original's fiscal receipt. A sale with return lines MUST mark them as returns. Deposits and withdrawals MUST be signed as cash transfers without turnover.
- **FR-016** *(amended by 017: amounts on a Verrechnungskonto are reported in the RKSV category for 0 % and have no tax rate, FR-044 of 017)*: Each tax rate MUST be mapped to the RKSV rate category (normal, reduced 1, reduced 2, zero, special). The mapping MUST be set for every active tax rate before a start receipt can be created, and the receipt's rate amounts MUST follow it.

**Outage**

- **FR-017**: When the security device returns a failure for a transaction, the receipt MUST be printed with the failure marking returned by the device. When the security device does not answer within the time of FR-021 (fiskaltrust not reachable, or answering too slowly), the transaction MUST remain pending. Its receipt MUST then be printed twice with "Sicherheitseinrichtung ausgefallen" and all other mandatory content: once for the customer, and once as "Zweitschrift" to keep until the transaction is signed. Transactions that are not printed automatically (deposits, withdrawals, FR-027) get the outage marking only if they are printed while the device cannot be reached; otherwise they stay pending and are signed when it is reachable again.
- **FR-018**: Selling, cancelling, deposits and withdrawals MUST remain possible during an outage. Pending transactions MUST be signed afterwards in recording order, marked as late signing, without printing again.
- **FR-019**: An outage MUST be ended by a null receipt, created and printed as follows:
  - When fiskaltrust was not reachable, KILIAN MUST create it automatically right after the late signing of FR-018.
  - When the signature device reported a failure, the sales screen and the tab MUST offer "Nullbeleg erstellen (Ausfall beenden)" to both roles, and KILIAN MUST try it automatically before each day closing.

  A null receipt that is still answered with a failure leaves the outage open. KILIAN MUST record each outage per register with start, end, cause as far as known, and number of affected transactions, and list them in the "Fiskalisierung" tab.
- **FR-020**: An outage longer than 48 hours MUST show a warning to report it to FinanzOnline, in the tab and on the admin tile "Kassen", until an Admin records "Ausfall gemeldet" (date, person). While an outage lasts, Users MUST see it on the register's tile and on its sales screen.

**Receipts and printing**

- **FR-021**: The receipt of a sale, cancellation or special receipt MUST be printed automatically on the register's receipt printer (deposits and withdrawals: FR-027). The first line of paper MUST come out within 5 seconds of finalizing under normal conditions. The time KILIAN waits for a signature before printing an outage receipt MUST NOT exceed 3 seconds.
- **FR-022**: A failed print MUST NOT change the transaction. The User MUST see a German message with the printer's name and the reason as far as known (the printer's status of feature 011 FR-004a, for example "nicht verbunden", "ausgeschaltet", "kein Papier", or an unknown outcome) and the action "Beleg drucken".
- **FR-022a**: When the register's receipt printer is known not to be ready, the payment screen MUST say so before finalizing, with the warning "Bondrucker nicht bereit – der Beleg kann nicht gedruckt werden." in text and icon. Known not ready means any feature 011 status other than "Bereit": "Pausiert", "Kein Papier", "Fehler", "Ausgeschaltet", "Nicht verbunden" or "Noch nicht eingerichtet". The warning MUST be shown before a card payment starts as well. Finalizing MUST remain possible, by cash or card, and the confirmation MUST offer "Beleg drucken".
- **FR-023**: "Beleg drucken" MUST be available to both roles on every transaction's details and in the day closing review (FR-028). It MUST print the original when no print of the transaction is known to have succeeded or to have an unknown outcome. Otherwise it MUST print a copy marked "BELEGKOPIE" at top and bottom. Every print MUST be recorded (time, person, original or copy, outcome).
- **FR-024**: A printed receipt MUST be reproducible exactly from stored data: company data, register name, lines, payment parts and signature as at the time of the transaction.
- **FR-025**: Receipts sharing one printer MUST be printed one after the other, never interleaved, each exactly once per print request.
- **FR-026**: A register in operation MUST have a "Bondrucker" chosen (FR-043). Without one, transactions MUST be refused with a German message pointing to the register's master data. An unavailable chosen printer does not refuse transactions (FR-022a).

- **FR-027**: Deposits and withdrawals MUST be signed like every transaction, but their receipt MUST NOT be printed automatically. The confirmation of the deposit or withdrawal dialog, their details and the review's "Einlagen" and "Entnahmen" sections MUST offer "Beleg drucken" (FR-023 rules for original and copy).
- **FR-028**: In the "Tagesabschluss" review of feature 014, for today and for earlier days, every entry of "Belege", "Einlagen" and "Entnahmen" MUST offer "Beleg drucken" (original) or "Belegkopie drucken" (copy) to both roles, as a quiet icon button at the row's end (printer icon, or printer stack for a copy) whose accessible name and tooltip name the receipt ("Beleg {Nr} drucken", "Belegkopie {Nr} drucken"); the "Sonderbelege" table of the "Fiskalisierung" tab uses the same buttons, with the outcome shown in the status bar as after a sale. Opening the entry's details stays possible as 014 defines.
- **FR-029**: The count step of the day closing MUST offer a checkbox "Tagesbericht drucken", off by default. When it is ticked, closing the day MUST print a **day report** ("Tagesbericht") on the register's receipt printer after the closing is recorded:
  - header: company name, register name, "Tagesbericht {Datum}", the time of closing and the person who closed the day ("Abgeschlossen {HH:mm} von {Name}"), and the line "Kein Beleg – nur zur Kontrolle";
  - figures of the day as on the review (010 FR-036, 013 FR-033): opening balance, number of sales, gross turnover, cash and card turnover, returns, cancellations (count and total), discounts, deposits and withdrawals (count and total), gross turnover per tax rate, expected cash balance, counted amount and difference;
  - when counted "Nach Stückelung": each denomination with count and subtotal, and the counted total; with "Gesamtbetrag" only the counted total;
  - a due monthly or yearly receipt is still printed as its own receipt (Story 7).

  The day report is not signed, not a receipt in the sense of § 132a BAO and not part of the data collection protocol; it names only the person who closed the day. A failed print MUST NOT undo the closing and MUST be offered again ("Tagesbericht drucken") on the confirmation and in the review of that closed day, which prints the report as stored with the closing (figures and denominations of that moment).

**Receipt content**

- **FR-030**: Every receipt MUST contain at least what § 132a BAO and the RKSV require:
  - the business's name and address (FR-031);
  - the Kassen-ID and the fiscal receipt number;
  - date and time of issue;
  - for each line: count and description, with the tax-rate marker;
  - the amount paid, separated by tax rate;
  - the signature as a QR code (or the failure marking);
  - for special receipts their title ("Startbeleg", "Nullbeleg", "Sammelbeleg", "Monatsbeleg {Monat}", "Jahresbeleg {Jahr}", "Schlussbeleg").
- **FR-031**: Every receipt MUST also show the company logo (when one is set), name, address, UID number, phone, e-mail and website (when set), the header and footer text (when set), the register's name, and the receipt type ("Rechnung", "Storno zu Beleg {Nummer}", "Einlage", "Entnahme" or the special receipt's title).
- **FR-032** *(amended by 017: the tax table has its own row "Verrechnung (ohne USt)" with the gross amounts of Verrechnungskonto lines, FR-043 of 017)*: Sale and cancellation receipts MUST show each line with count, name, unit price, line discount (if any) and line total. They MUST also show the transaction discount (if any), the total, a tax table (rate, net, tax, gross per rate) and the payment parts (feature 013 FR-017):
  - a cash part as "Bar {Betrag}", with "Gegeben" and "Rückgeld";
  - a card part as "Karte {Betrag}", with SumUp's transaction reference and the card brand and last four digits as SumUp reports them ("{Marke} •••• {letzte 4}"); when SumUp reports neither, the line is left out;
  - on a cancellation, a refunded card part as "Karte −{Betrag} (Erstattung)", with the original payment's SumUp reference and the original card's brand and last four digits, and a cash part as paid out;
  - a negative total as "Auszahlung", always in cash.

  Receipts MUST NOT show more of the card number than its last four digits, and MUST NOT show the card holder's name. Deposit and withdrawal receipts MUST show the amount and the reason.
- **FR-033**: Receipts MUST fit 80 mm paper, use German number and date formats, print the QR code at a size the BMF Belegcheck app reads on the first try, and cut the paper after each receipt.

**Company data**

- **FR-034**: Admins MUST be able to maintain the company data on a new page "Admin › Firmendaten":
  - required: name (at most 2 lines), street, postcode, town, country;
  - optional: UID number (format-checked for Austrian UIDs "ATU" + 8 digits), phone, e-mail, website, header text and footer text (each at most 200 characters, at most 4 lines);
  - optional logo: PNG, JPEG or SVG, at most 2 MB.

  The page MUST follow the constitution's concurrency rule and keep a history. It MUST also show a live preview of the top and bottom of a receipt.
- **FR-035**: The logo MUST be printed in black and white at most 72 mm wide and 25 mm high, keeping its proportions.

**Card payments (feature 013)**

- **FR-036**: Sales paid by card or split into cash and card MUST be signed and counted in the turnover counter exactly like cash sales (RKSV cash turnover, "Barumsatz"). The security device MUST receive each payment part with its kind (cash or card). A cancellation with a card refund MUST carry the negated parts.
- **FR-037**: The checks of this feature that refuse a transaction MUST be made before the card amount is sent to the terminal (feature 013 FR-025): register not fiscalized, start receipt missing, stop receipt created, no receipt printer chosen. A due monthly or yearly receipt (Story 7) MUST be created before the amount is sent, and again before the sale is recorded if one has become due meanwhile (a payment across midnight at month end). Once a card payment has succeeded, the sale MUST be recorded and signed (or handled as an outage) even if one of these checks would refuse it now; the reason MUST be logged.
- **FR-038**: A sale that the server finalizes after a successful card payment (feature 013 FR-023, FR-026) MUST be signed and printed like any other transaction, also when no screen of the register is open. Exception: when the payment was "Ergebnis unklar" before its success became known (feature 013 FR-028, by SumUp or an Admin's resolution), the sale MUST be signed but its receipt MUST NOT be printed automatically; it counts as not printed (FR-023 prints the original). A failed or aborted card payment records nothing and MUST NOT be signed or printed. A sale whose receipt was not printed (failed, expired or not printed after "Ergebnis unklar") MUST be counted in "Belege nicht gedruckt: {n}" on the register's tile and on its sales screen (today's transactions) until it is printed; the count links to the review's "Belege". This does not depend on feature 013's announcement of a finished card payment, which shows only in the browser tab that followed the payment.
- **FR-039**: A cancellation with a card refund MUST be signed and printed only after it is recorded, that is after SumUp confirms the refund (feature 013 FR-036). A failed refund MUST NOT be signed or printed. KILIAN MUST NOT print a card slip; the customer's card receipt stays the terminal's own.

**Receipt printers (extends feature 011 "Drucker")**

- **FR-040**: The printer models of feature 011 (FR-002) MUST gain the model "TSP143" (Star TSP143, USB, 80 mm paper with cutter). Its type, derived from the model and not entered, MUST be the new type "Bondrucker". "LW450" → "Etikettendrucker" stays unchanged.
- **FR-041**: Printers of type "Bondrucker" MUST be set up, renamed, renewed, withdrawn and deleted exactly as feature 011 defines for printers (FR-001 to FR-011): one device and one connector installation per printer, certificate upload, history. They MUST show status and queue as in feature 011 (FR-004a to FR-004g), with these adjustments:
  - the status "Kein Papier" instead of "Keine Etiketten";
  - queue entries named by receipt ("Beleg {Belegnummer} – {Kassa}") instead of a number of labels.
- **FR-042**: The default printer of feature 011 (FR-012 to FR-015) MUST remain a label-printer concept: a "Bondrucker" can never be the default printer, and "Als Standard festlegen" MUST NOT be offered for one. Label print dialogs and quick print (feature 011 FR-016 to FR-020) MUST offer and use only label printers, and the data interface MUST refuse a label print request naming a "Bondrucker".
- **FR-043**: Each register's master data (feature 010 FR-005) MUST gain an optional field "Bondrucker".
  - **Choice**: it offers every printer of type "Bondrucker" set up in "Drucker", with its status in text. Unavailable ones (feature 011 FR-020a) can be chosen as well, marked with their status.
  - **Sharing**: several registers MAY choose the same printer.
  - **History**: the choice follows the constitution's concurrency rule and is recorded in the register's history ("Bondrucker: {alt} → {neu}").
  - **Validation**: the data interface MUST refuse a printer that does not exist or is not a "Bondrucker".
- **FR-044**: Deleting a printer (feature 011 Story 4) MUST be refused while any register names it as its "Bondrucker", with a German message naming those registers. Renaming it or renewing its access MUST keep the registers' choice.
- **FR-045**: Receipts MUST be printed only on the register's chosen "Bondrucker", never on another printer (feature 011 FR-021). A receipt print naming an unavailable printer MUST fail at once, naming the printer and its status (FR-022). No test print exists; the null receipt (FR-003) prints on the register's receipt printer and serves as its test.
- **FR-046** (revised 2026-12-04): Signing is not part of the connector program. Printer installations print only, and no installation receives signing requests or fiscal credentials. Each print job outcome (sent, failed with reason, unknown) MUST be reported back to KILIAN and written to the operational logs, naming the printer, without personal data (feature 011 FR-022).

**fiskaltrust connection (read-only status, replaces "Middleware connection", 2026-12-04)**

- **FR-047** (replaced 2026-12-04; was the managed middleware connection with certificate, renewal and history): KILIAN MUST show a read-only status "fiskaltrust-Verbindung" in the header of every register's "Fiskalisierung" tab and on the admin list of registers (Admin › Kassen). It MUST NOT be a managed device: there is no setup page, certificate, install command or history, and no value can be entered or changed in KILIAN. It is visible to Admins only and shows no secret value (FR-008).
- **FR-048** (replaced 2026-12-04): The status MUST be one of, in text and icon: "Nicht eingerichtet" (cashbox id, access token, POS system id or base URL missing in the configuration), "Verbunden" (the last echo to the cloud cashbox succeeded), "Zugangsdaten abgelehnt" (the cloud cashbox answered 401 or 403) or "Nicht erreichbar" (no answer or an error), each with the time of the last echo. The status MUST be refreshed by an echo when the tab or the list is opened (at most once a minute), and MUST change after every signing attempt. While it is not "Verbunden", queue connections (FR-007) are refused with the matching message, and transactions are signed late as in Story 6.
- **FR-049** (replaced 2026-12-04): Only KILIAN's backend MUST call the fiskaltrust cloud cashbox, over HTTPS to the configured base URL, with the cashbox id and access token as request headers. No browser and no connector installation receives the credentials or can sign, and the printer connector endpoints MUST NOT accept or hand out signing requests.

**General**

- **FR-050**: Signing and printing status, outages and fiscal steps MUST be visible as text and icon, never by colour alone, and all screens MUST follow `.specify/memory/design-guidelines.md`.
- **FR-051**: Every rule MUST also be enforced by the data interface, including at simultaneous requests.
- **FR-052**: Recorded transactions, their signature data, special receipts, outages and print records MUST be kept for at least seven years and MUST NOT be removable by any function of the application (feature 010, FR-034).
- **FR-053**: The quickstart MUST contain a manual go-live checklist covering:
  - the fiskaltrust cloud cashbox ordered without "Carefree", its secrets in Key Vault and a successful echo (revised 2026-12-04);
  - a real counter computer and TSP143: logo, umlauts, cut, paper out, offline;
  - a start receipt and a sale receipt checked with the BMF Belegcheck app;
  - a card sale, a split sale and the cancellation of a card sale on a real SumUp Solo, each receipt checked with the BMF Belegcheck app;
  - an outage and its end;
  - a shared printer used by two registers;
  - a deposit printed on request and a day report with denominations;
  - a data export.

### Changes to earlier features

- **Feature 010**: FR-035 (deposits/withdrawals) gains the empty-basket rule (FR-002). New transaction kinds are added for special receipts (FR-004). The register details gain the receipt printer and the "Fiskalisierung" tab. The assumption "Receipts and fiscalization out of scope" is replaced by this feature. The register tiles gain the fiscal and printer statuses. Transaction details gain the fiscal number, signature status, print status and "Beleg drucken". The day closing triggers due monthly and yearly receipts and can print a day report (FR-029); the overview of 010 is the review of feature 014.
- **Feature 011**: the fixed list of printer models gains "TSP143" with the new type "Bondrucker" (FR-040). The status value "Keine Etiketten" reads "Kein Papier" for receipt printers, and queue entries name receipts (FR-041). The default printer stays limited to label printers (FR-042). Deleting a printer is refused while a register uses it (FR-044). The connector program serves the TSP143 as well as the LW450, still one installation per printer. *(Revised 2026-12-04: the connector gets no middleware role; it stays a printer-only program, FR-046.)* Its assumption "Other types (for example receipt printers for the later Kassa receipts) … are added by later features" is fulfilled by this feature.
- **Feature 013**: card and split sales and card-refund cancellations are signed and printed (FR-036, FR-038, FR-039). The checks made before the card amount is sent gain the fiscal checks of FR-037. The confirmation shown when a register is opened again after a card payment gains the fiscal receipt number and print outcome (FR-038). Its assumption "Receipts and fiscalization: still out of scope … payment parts are recorded so a receipt can later list 'Bar' and 'Karte'" is fulfilled by this feature. The terminal still provides the card slip. The card part (013 FR-031) gains the card brand and last four digits as SumUp reports them, read with the transaction result, for the receipt (FR-032). This amends 013's assumption "Personal data", which was reworded to: KILIAN never sees or stores full card numbers, expiry or security codes; it stores only brand and last four digits (maintainer decision 2026-11-30). Stop receipt and queue change are refused while a card payment runs on the register.
- **Feature 014**: the day closing review is unchanged in content; its "Belege", "Einlagen" and "Entnahmen" entries gain "Beleg drucken"/"Belegkopie drucken" (FR-028), and the count step gains the checkbox "Tagesbericht drucken" (FR-029); the close request carries the denomination counts when counted "Nach Stückelung". Special receipts are not shown there (FR-004). 014's assumption "printed receipts are still out of scope" is replaced by this feature.
- **Feature 006**: unchanged by this feature (label printing as amended by feature 011).
- **Feature 003**: tax rates gain the RKSV rate category (FR-016).

### Key Entities

- **Company data (Firmendaten)**: Name, address, UID number, contact data, header and footer text, logo; history. One record.
- **Register (Kassa)** (extends feature 010): fiscal status, queue identifier, Kassen-ID, receipt printer, FinanzOnline steps with status.
- **Signature creation device (Signaturerstellungseinheit)**: The shared cloud certificate: certificate serial number, FinanzOnline registration status.
- **Fiscal receipt data**: Per transaction: fiscal receipt number, signature data, signature status, signing time, late-signing marker, reference to the original for voids. The payment parts printed on the receipt are those recorded by feature 013 (kind, amount, SumUp reference); this feature adds the card brand and last four digits to the card part.
- **Special receipt (Sonderbeleg)**: A transaction of type start, null, monthly, yearly or stop; no lines and no money.
- **Outage (Ausfall)**: Register, start, end, cause, affected transactions, reported to FinanzOnline (date, person).
- **Data export (DEP-Export)**: Register, period, time, person.
- **Printer (Drucker)** (feature 011): gains the model "TSP143" with type "Bondrucker"; a receipt printer has no default mark and knows the registers that use it.
- **fiskaltrust connection (fiskaltrust-Verbindung)** (replaces the middleware connection, 2026-12-04): not a managed entity. A read-only status (FR-048) derived from the configuration (Key Vault secrets and app settings, FR-008) and the last echo result, which KILIAN stores as one record (time, outcome, HTTP status; no secret). Shown in the "Fiskalisierung" tab header and on the admin register list.
- **Receipt print (Belegdruck)**: Transaction, original or copy, automatic or on request, time, person, outcome.
- **Day report (Tagesbericht)** (extends the 010 day closing): the denomination counts entered at closing (when counted "Nach Stückelung"), stored with the closing so the report can be printed again; the figures come from the closing's snapshot. Not a receipt, not signed.
- **Tax rate** (extends feature 003): RKSV rate category.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: In 95 % of sales under normal conditions, the receipt starts printing within 5 seconds of "Verkauf abschließen".
- **SC-002**: 100 % of the receipts in the go-live checklist (start receipt, sales with every tax rate, card sale, split sale, cancellation with card refund, deposit, null receipt) are verified on the first scan by the BMF Belegcheck app.
- **SC-003**: Every recorded transaction is signed or marked as an outage receipt; after any test sequence with outages, 0 transactions remain unsigned 10 minutes after the security device is reachable again.
- **SC-004**: Fiscal receipt numbers of each register have no gaps or duplicates and follow the recording order in 100 % of cases, including simultaneous use from two devices and repeated requests.
- **SC-005**: During a simulated outage, a User completes a sale as fast as without one (within 5 seconds of the normal duration), and is told about the outage on screen.
- **SC-006**: An Admin puts a new register into operation, from the empty "Fiskalisierung" tab to a checked start receipt, in under 30 minutes using only the guide in KILIAN and FinanzOnline.
- **SC-007**: With two registers sharing one receipt printer, 50 sales finalized alternately produce exactly 50 complete, unmixed receipts.
- **SC-008** (revised 2026-12-04): The fiskaltrust access token (and the cashbox id) appear nowhere in KILIAN's data, screens, logs, history or exports (checked by tests). They are configured only through infrastructure code and Key Vault.
- **SC-009**: Label printing works unchanged after receipt printers are added: 100 % of the acceptance scenarios of features 006 and 011 still pass, and no receipt printer is ever offered or used for labels.

## Assumptions

- **fiskaltrust** (revised 2026-12-04). KILIAN uses fiskaltrust's cloud cashbox ("fiskaltrust.CloudCashBox", a hosted middleware on Azure) through its documented POS system interface v2 (sign, echo, journal), called directly from KILIAN's backend over HTTPS. Nothing runs on the print server for fiscalization. The maintainer orders the bare cloud cashbox in the fiskaltrust portal (one cashbox for the shop with one queue per register, and the signature creation unit), puts the cashbox id and access token into Key Vault, and owns the portal account, the A-Trust certificate and the fees. Costs: about €74 a year for the cashbox (to confirm with the order whether additional queues cost extra), no Azure resource added. Constraints taken from fiskaltrust's documentation and to confirm in spike S1: a burst limit of about 30 receipts a minute, outbound HTTPS on port 443 only with no fixed IP addresses, fiskaltrust keeps digital receipts for three months while KILIAN keeps its own copy for seven years, and the sandbox signs receipts that are not fiscally valid (the BMF Belegcheck app is not meaningful there). Whether the cloud cashbox is generally available for Austria, which signature creation unit it uses and its latency against the 3 s budget (FR-021) are not confirmed yet and are settled in spike S1.
- **No automatic FinanzOnline, no Carefree.** Only the bare cloud cashbox is ordered: not the "Carefree" bundle and not the `AT_FON_NOTIFICATION` entitlement that reports special receipts and outages to FinanzOnline. KILIAN does not call FinanzOnline, and the Admin does the FinanzOnline duties by hand as specified (FR-009, FR-020, Stories 2, 6, 7).
- **Outage receipts when fiskaltrust is unreachable.** Confirmed during planning (research R6) against the fiskaltrust failure scenarios and § 17 RKSV. The POS prints its own receipt and a copy marked as failed. It later sends them with the late-signing flag and the original time, in their original order, and ends with a null receipt.
- **One receipt per transaction.** Sales, cancellations and special receipts are always printed; no e-mail or digital receipts, no "no receipt" option. Exceptions: deposits and withdrawals (not sales, so no receipt obligation; printed on request, FR-027) and a card sale confirmed only after its payment was "Ergebnis unklar" (printed on request, FR-038). Every receipt is a small-amount invoice ("Kleinbetragsrechnung") without customer data, at any amount. Full invoices with recipient name, address or UID (§ 11 UStG) are not needed and not planned (Clarifications); no customer data is entered or stored.
- **Card payments.** Feature 013 records the payment parts, finalizes card sales on the server and refunds card parts on cancellation; this feature only signs and prints them. Card sales count as cash turnover under § 131b BAO. The pay item for a card payment is chosen in the plan. The card slip is the terminal's own (SumUp offers it on the device or by e-mail or SMS); KILIAN prints none. Its receipt shows only the card brand and last four digits, which SumUp reports with the transaction and which are not sensitive card data under the card industry's rules (PCI DSS allows them to be shown); a card part without them prints without them.
- **The person is not printed.** Receipts show no name of the person who sold (data minimization); it stays recorded internally as in feature 010.
- **Cash drawer.** KILIAN does not open a cash drawer; any drawer is opened by hand (Clarifications).
- **Day report on request.** A day closing prints a due monthly or yearly receipt, and the unsigned day report only when "Tagesbericht drucken" is ticked (FR-029). The report is an internal printout: it names the person who closed the day (unlike receipts, which name nobody) and is clearly marked as no receipt.
- **Training mode.** There is no training mode in the live system; tests use the fake cloud cashbox (a fake HTTP handler) and the fake printer, and the fiskaltrust sandbox cloud cashbox is used for the manual spike S1 and the checks before go-live.
- **No migration.** The system is not in production; existing test transactions without signatures may be cleared before go-live. There is no handling for unsigned historical sales.
- **Printers.** Receipt printers are Star TSP143 on USB at Windows computers, with 80 mm paper and an automatic cutter; other receipt models are out of scope. Each TSP143 gets its own connector installation on the computer it is plugged into, set up with the printer's setup data (feature 011). A computer serving both a TSP143 and a label printer runs two installations. Printer-specific technical settings stay in the installation's configuration, as in feature 011.
- **Roles.** Admins set up receipt printers in "Drucker" (feature 011) and do everything under "Firmendaten", the register's "Bondrucker" field and "Fiskalisierung". Both roles sell, create null receipts and reprint receipts, and, as in feature 011, view and clear a printer's queue.
- **Dependencies.** Features 003 (tax rates), 006 (label printing), 010 (registers, transactions, day closing), **011 (printer management: models, types, devices, connector installations, status, queue)**, **013 (card payments: payment parts, server-finalized card sales, card refunds)**, **014 (day closing review: one screen for review and count)**, Azure Key Vault from feature 013 (secrets of the cloud cashbox), the design system and the constitution (concurrency, test-first, no secrets).
