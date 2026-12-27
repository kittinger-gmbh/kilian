<!--
Design Guidelines for Kilian (UI): the pattern reference of the design system. Binding via the
constitution, section "UI Design Guidelines". Every statement describes the implemented code; the
reference implementation is the vendor management page (feature 002). Change this file in the same
pull request as the code it describes.
-->

# Kilian Design Guidelines

**Version**: 2.13.0 | **Established**: 2026-10-28 | **Last Amended**: 2026-12-26

**Design system**: this file is the third layer of the design system in
[`design-system/`](design-system/). [`kittinger.md`](design-system/kittinger.md) (company layer) and
[`kilian.md`](design-system/kilian.md) (product layer) set the rules and take precedence, in that
order; this file describes how each page and component is built today. Where the code described here
does not fully meet the design system, the gap is listed in `kilian.md`, section 9 (the sections
below name the rule and the code as it is), and this file is brought in line together with the code.

**Changelog**: 2.6.0 (2026-12-11) adds section 3s "Kunde in der Kassa" for the customer bar, the customer search dialog, the "Kundenrabatt" line text, the muted "kein Kundenrabatt", the € | % line discount dialog and the locked bar during a card payment (feature 015); the customer pages of feature 015 are noted where they differ from articles (sections 3a, 3c, 3d, 3e, 3o) and the reference files list them. 2.5.0 (2026-12-10) section 3p: the day screen shows the balance once (the Soll-Kassastand of the calculation), counts every booking row, adds the intermediate sum "Barumsatz", collapses the tax table, moves Rücknahmen and Rabatte into the receipt list (with the total per receipt and the day's sums) and orders the sections Belege, Kartenzahlungen, Einlagen, Entnahmen; "Kasse wechseln" leaves the register sidebar. 2.4.0 (2026-12-10) section 3p: `/kassa` opens the last register by itself (loading state meanwhile, history entry replaced) and every register screen shows the register name with the link "Kasse wechseln" (`RegisterBar`). 2.3.0 (2026-12-02) adds the day screen of feature 014 to section 3p: review with collapsible sections (headings carry count and total, collapsed by default) and the count step, and the denomination count in a modal dialog (first field focused, Tab skips "−"/"+", Enter moves to the next field). 2.2.0 (2026-11-29) adds section 3r "Kartenzahlung" for the card payments of feature 013 (payment method control with its disabled reasons, cash part, card payment panel and its states, outcome banners, terminal status texts, admin terminal list, details page, add dialog, PIN reveal, closing screen block); the card terminal files are listed under reference files. 2.1.0 (2026-11-27) adds section 3q "Drucker" for the selectable printers of feature 011 (status badges and texts, printer list and details layout, printer page, queue table and clear dialog, start page card, install command box, certificate upload dialog) and extends section 3i with per-option `disabled`; the printer files are listed under reference files. 2.0.0 (2026-11-17) brings the pattern reference in line with the implementation of the design system (`design-system/kittinger.md` 1.0.0, `design-system/kilian.md` 1.1.0): the tokens of `tokens.css` (primitives, surface, control border, type, space, control size, radius, shadow, layer and motion scales; section 1, 2), the brand typefaces Inter and Fraunces, WCAG 2.2 and the contrast test of all pairs (section 1.3, 8); one shared button definition (`Button.module.css`) and one for fields (`Field.module.css`); the add button as a filled accent button with its label from 768 px, quiet row actions without a border, accent instead of green for "Abschließen" and the confirm button of the finalize dialog (section 1.2, 3, 3h, 5); surfaces for tables (cards from 768 px), phone card rows, tiles, details blocks (the stamps group stays a flat block between two 1 px lines), dialogs, popovers and register tiles (section 3 to 3p, 5); toned badges through `Badge` and the four view states through `ViewState` (section 3, 3d, 3a); the sticky bars with shadow and `data-sticky-bar`, the page padding of 1.5 rem from 1440 px (1 rem below), the tinted pill of the current sidebar link and the success toast that waits while hovered or focused (section 3h, 3j, 4); the Kassa screens take their target size from the density `data-density="touch"` instead of fixed 56 px (section 3p). 1.15.0 (2026-11-16) makes this file the pattern reference of the design system (`design-system/kittinger.md`, `design-system/kilian.md`); no pattern changes. 1.14.0 (2026-11-14) adds section 3p "Kassa" for the touch layout of the point-of-sale screens of feature 010 (target sizes, two-column and stacked layout with a sticky action bar, `NumberPad`, scan field, register tiles, basket lines, denomination grid) and reuses `ConfirmDialog` for all its confirmations. 1.13.0 (2026-11-09) uses the range filter for Bestand, Gezählt and Differenz of the evaluation and drops its Kalkulation column (section 3m); a reversed range (von above bis) is swapped, so the filter still works, and put in order when the popover closes (section 3d); makes the price filter of the article list one field with a von/bis popover (`RangeFilter`, section 3d); moves the sum of the counts of a valuation group back into the article row of the evaluation, in semibold, and drops the sum row (section 3m); adds the sort button of feature 008 (section 3o): one button beside every column filter of the article list and the inventory evaluation, three states, `aria-sort` on the header, 32 px in the table's filter row (a named deviation from the 44 px rule) and 44 px in the stacked phone layout; the controls of a table's filter row are 36 px high (section 3d); the filter columns of both tables are wider (section 3d, 3m); the arrows icons `SortOffIcon`, `SortAscIcon`, `SortDescIcon` (section 6). 1.12.0 (2026-11-08) removes the "Gesamtwert" column from both inventory tables and adds the EAN cell as

**Changelog**: 2.11.0 (2026-12-05) removes section 3u "Middleware-Verbindung" (feature 012, T133, T136): the admin page, its toolbar link and its certificate dialog are gone; the read-only status "fiskaltrust-Verbindung" (`FiscalConnectionStatus`, FR-047 to FR-049, T130) replaces them in section 3v, above the status line of the tab and in the toolbar of the register list. The texts of the outage kind, the refusals and the outage banner name fiskaltrust instead of the middleware. 2.10.0 (2026-12-04) adds the prints on request of feature 012 (T109): the quiet icon button of the review rows of the day screen and of the table "Sonderbelege" (`ReceiptPrintButton`: `PrinterIcon` "Beleg {Nr} drucken", `PrinterStackIcon` "Belegkopie {Nr} drucken"), the checkbox "Tagesbericht drucken" of the count step with its outcome and "Tagesbericht drucken" on a closed day (section 3p), and the table "Sonderbelege" of the Fiskalisierung tab (`SpecialReceiptsTable`, section 3v). 2.9.0 (2026-12-04) adds the lower sections of the Fiskalisierung tab of feature 012 (T103): "Jahresbelege" (`FiscalYearly`, read-only until T098), "DEP-Export" (`FiscalExports`: default last full quarter, "Exportieren" with "Export läuft …", "Herunterladen" as `DEP7_{Kassen-ID}_{von}_{bis}.json`, past exports, "Inhalt nach 7 Tagen entfernt"), the danger zone "Außer Betrieb nehmen" (`FiscalRetire`, a red-bordered group with a typed-name confirm dialog) and step 6 "Kassa in FinanzOnline abmelden" after the stop; adds the typed-name confirm (`ConfirmDialog` `confirmDisabled`, section 5); the null receipt's print ends with "Nullbeleg {Nr} gedruckt." (`useReceiptPrint` `successText`, section 3p-cash). 2.8.0 (2026-12-04) adds the cash actions and outage texts of feature 012 to section 3p (T085, T094): "Nullbeleg" beside "Einlage" and "Entnahme" with the hint "Zuerst den Verkauf abschließen oder verwerfen." linked by `aria-describedby`, the null receipt dialog (`NullReceiptDialog`, a confirm with the id reused on retry), the outage banner above the basket (`OutageBanner`, texts per kind), the blocking banner of a register that is not fiscalized, and the scan pause while a cash or null dialog is open (`useScan`); extends section 3v with section "Betrieb" (`FiscalOperation`: "Nullbeleg erstellen", the outage table with "Als gemeldet markieren"). 2.7.0 (2026-12-03) adds the receipts of feature 012 to the Kassa (T080, T081): the receipt outcome in the status bar after "Verkauf abschließen", a card success, a deposit or a withdrawal (`useReceiptPrint`, `ReceiptOutcome`, section 3p and 3r), the line "Belege nicht gedruckt: {n}" on the sales screen and the register tile, the payment step warning for a Bondrucker that is not ready, the fiscal status lines of the tile and the block "Beleg" of the transaction details (`ReceiptBlock`, section 3p). 2.6.0 (2026-12-03) adds section 3v "Register tabs and Fiskalisierung" (feature 012, T063): the tab links "Stammdaten" and "Fiskalisierung" on the register pages (`RegisterTabs`, as in section 3l, only with `fiscal.manage`) and the tab "Fiskalisierung" with its status line, Kassen-ID and warnings, the guide "Einrichtung" with its five steps, the queue form with its refusal texts and the start receipt with confirmation and print follow-up. 2.5.1 (2026-12-03) adds section 3u "Middleware-Verbindung" for the admin page of the middleware connection of feature 012 (toolbar link with its status, status line with icon and text, groups Status, Einrichtung, Zugang and Verlauf, certificate dialog with the middleware refusals). 2.5.0 (2026-12-02) adds section 3t "Steuersätze" for the RKSV category of the tax rates (feature 012, T053): the select "RKSV-Kategorie" in the add dialog (section 3i, with its hint; the server's "required" error at the select once a register is in operation) and the list column "RKSV" with the letter A to E. 2.4.0 (2026-12-02) adds section 3s "Firmendaten" and extends section 3q "Drucker" for the receipt printers (Bondrucker, model TSP143 of feature 012): the type text, no default mark and no "Als Standard festlegen", "Kein Papier", the queue entries as receipts, the group "Verwendet von", the type on the start page card, and the Bondrucker field of the Kasse form and of the register details (section 3q); extends section 3i with the per-option `detail` (the status after the label, read as the option's description). 2.2.0 (2026-11-28) adds section 3s "Firmendaten" for the company data form of feature 012 (the form page with the live receipt preview beside it, sticky from 1024 px, the logo dialog and the admin tile with its completeness line); the company files are listed under reference files. 2.1.0 (2026-11-27) adds section 3q "Drucker" for the selectable printers of feature 011 (status badges and texts, printer list and details layout, printer page, queue table and clear dialog, start page card, install command box, certificate upload dialog) and extends section 3i with per-option `disabled`; the printer files are listed under reference files. 2.0.0 (2026-11-17) brings the pattern reference in line with the implementation of the design system (`design-system/kittinger.md` 1.0.0, `design-system/kilian.md` 1.1.0): the tokens of `tokens.css` (primitives, surface, control border, type, space, control size, radius, shadow, layer and motion scales; section 1, 2), the brand typefaces Inter and Fraunces, WCAG 2.2 and the contrast test of all pairs (section 1.3, 8); one shared button definition (`Button.module.css`) and one for fields (`Field.module.css`); the add button as a filled accent button with its label from 768 px, quiet row actions without a border, accent instead of green for "Abschließen" and the confirm button of the finalize dialog (section 1.2, 3, 3h, 5); surfaces for tables (cards from 768 px), phone card rows, tiles, details blocks (the stamps group stays a flat block between two 1 px lines), dialogs, popovers and register tiles (section 3 to 3p, 5); toned badges through `Badge` and the four view states through `ViewState` (section 3, 3d, 3a); the sticky bars with shadow and `data-sticky-bar`, the page padding of 1.5 rem from 1440 px (1 rem below), the tinted pill of the current sidebar link and the success toast that waits while hovered or focused (section 3h, 3j, 4); the Kassa screens take their target size from the density `data-density="touch"` instead of fixed 56 px (section 3p). 1.15.0 (2026-11-16) makes this file the pattern reference of the design system (`design-system/kittinger.md`, `design-system/kilian.md`); no pattern changes. 1.14.0 (2026-11-14) adds section 3p "Kassa" for the touch layout of the point-of-sale screens of feature 010 (target sizes, two-column and stacked layout with a sticky action bar, `NumberPad`, scan field, register tiles, basket lines, denomination grid) and reuses `ConfirmDialog` for all its confirmations. 1.13.0 (2026-11-09) uses the range filter for Bestand, Gezählt and Differenz of the evaluation and drops its Kalkulation column (section 3m); a reversed range (von above bis) is swapped, so the filter still works, and put in order when the popover closes (section 3d); makes the price filter of the article list one field with a von/bis popover (`RangeFilter`, section 3d); moves the sum of the counts of a valuation group back into the article row of the evaluation, in semibold, and drops the sum row (section 3m); adds the sort button of feature 008 (section 3o): one button beside every column filter of the article list and the inventory evaluation, three states, `aria-sort` on the header, 32 px in the table's filter row (a named deviation from the 44 px rule) and 44 px in the stacked phone layout; the controls of a table's filter row are 36 px high (section 3d); the filter columns of both tables are wider (section 3d, 3m); the arrows icons `SortOffIcon`, `SortAscIcon`, `SortDescIcon` (section 6). 1.12.0 (2026-11-08) removes the "Gesamtwert" column from both inventory tables and adds the EAN cell as

**Changelog**: 2.3.0 (2026-12-02) adds the day screen of feature 014 to section 3p: review with collapsible sections (headings carry count and total, collapsed by default) and the count step, and the denomination count in a modal dialog (first field focused, Tab skips "−"/"+", Enter moves to the next field). 2.2.0 (2026-11-29) adds section 3r "Kartenzahlung" for the card payments of feature 013 (payment method control with its disabled reasons, cash part, card payment panel and its states, outcome banners, terminal status texts, admin terminal list, details page, add dialog, PIN reveal, closing screen block); the card terminal files are listed under reference files. 2.1.0 (2026-11-27) adds section 3q "Drucker" for the selectable printers of feature 011 (status badges and texts, printer list and details layout, printer page, queue table and clear dialog, start page card, install command box, certificate upload dialog) and extends section 3i with per-option `disabled`; the printer files are listed under reference files. 2.0.0 (2026-11-17) brings the pattern reference in line with the implementation of the design system (`design-system/kittinger.md` 1.0.0, `design-system/kilian.md` 1.1.0): the tokens of `tokens.css` (primitives, surface, control border, type, space, control size, radius, shadow, layer and motion scales; section 1, 2), the brand typefaces Inter and Fraunces, WCAG 2.2 and the contrast test of all pairs (section 1.3, 8); one shared button definition (`Button.module.css`) and one for fields (`Field.module.css`); the add button as a filled accent button with its label from 768 px, quiet row actions without a border, accent instead of green for "Abschließen" and the confirm button of the finalize dialog (section 1.2, 3, 3h, 5); surfaces for tables (cards from 768 px), phone card rows, tiles, details blocks (the stamps group stays a flat block between two 1 px lines), dialogs, popovers and register tiles (section 3 to 3p, 5); toned badges through `Badge` and the four view states through `ViewState` (section 3, 3d, 3a); the sticky bars with shadow and `data-sticky-bar`, the page padding of 1.5 rem from 1440 px (1 rem below), the tinted pill of the current sidebar link and the success toast that waits while hovered or focused (section 3h, 3j, 4); the Kassa screens take their target size from the density `data-density="touch"` instead of fixed 56 px (section 3p). 1.15.0 (2026-11-16) makes this file the pattern reference of the design system (`design-system/kittinger.md`, `design-system/kilian.md`); no pattern changes. 1.14.0 (2026-11-14) adds section 3p "Kassa" for the touch layout of the point-of-sale screens of feature 010 (target sizes, two-column and stacked layout with a sticky action bar, `NumberPad`, scan field, register tiles, basket lines, denomination grid) and reuses `ConfirmDialog` for all its confirmations. 1.13.0 (2026-11-09) uses the range filter for Bestand, Gezählt and Differenz of the evaluation and drops its Kalkulation column (section 3m); a reversed range (von above bis) is swapped, so the filter still works, and put in order when the popover closes (section 3d); makes the price filter of the article list one field with a von/bis popover (`RangeFilter`, section 3d); moves the sum of the counts of a valuation group back into the article row of the evaluation, in semibold, and drops the sum row (section 3m); adds the sort button of feature 008 (section 3o): one button beside every column filter of the article list and the inventory evaluation, three states, `aria-sort` on the header, 32 px in the table's filter row (a named deviation from the 44 px rule) and 44 px in the stacked phone layout; the controls of a table's filter row are 36 px high (section 3d); the filter columns of both tables are wider (section 3d, 3m); the arrows icons `SortOffIcon`, `SortAscIcon`, `SortDescIcon` (section 6). 1.12.0 (2026-11-08) removes the "Gesamtwert" column from both inventory tables and adds the EAN cell as

**Changelog**: 2.13.0 (2026-12-26) adds the commission goods of feature 017 (T072): section 3p gets the Kommissionsware dialog and the price dialog, the entered unit price of a basket line, the "Verrechnung (ohne USt)" row of the day calculation and tax table and its effect on the "Belege" footer; section 3b the badge "Fest" of the built-in category "Kommissionsware". 2.12.0 (2026-12-25) merges the customer section of feature 015 (3s "Kunde in der Kassa") with the receipt sections of feature 012: "Firmendaten" is now section 3u, "Steuersätze" 3t and the register tabs 3v.
the second column (section 3l); the evaluation table groups an article counted at several valuations into an article
row, one sub-row per valuation and a bold sum row (section 3m). 1.11.0 (2026-11-07) puts the camera button on every EAN field: the EAN list field of the article form, the EAN field of the extended search (also in the inventory search dialog) and the search field "Name oder EAN" of the article list (section 3n); the camera frame now shows the owner's outcome, green for a found or counted article, red for an unknown or refused code, neutral while a queued scan waits for its answer (section 3n). 1.10.1 (2026-11-07) adds the amount cell with a pill (section 3l, 3m): the basis or "angepasst" label is a pill at the left of a numeric cell, the amount stays right-aligned, and both inventory tables get a "Gesamtwert" column; it removes the clipboard-check icon (header sections carry no icon), gives closed and booked runs an eye link "{Inventur} ansehen" instead of the pencil and makes "Differenzen ausbuchen" an outline rust button like "Inventur schließen" and "Wieder öffnen". 1.10.0 (2026-11-07) adds the inventory parts of feature 007: the capture page with the scan field, Automatikmodus, the feedback of scans and the entries table (section 3l); the evaluation table with its column filter row, the `SegmentedControl` view switch and the value summary (section 3m); the camera scanner with its button, full-screen view and modes (section 3n); the count, no-match, advanced search, reopen and booking dialogs (section 5); the icons clipboard-check, camera and sun (section 6); the status bar stacking order above the camera dialog (section 4); the reuse and reference notes for the inventory and camera folders (section 9). 1.9.0 (2026-11-03) adds the label printing of feature 007 (US1–US3): the print action and the muted hint "Für Etiketten wird eine EAN benötigt." on details pages, with the header action (section 3a); the main EAN of an article (radio group in the form, the badge "Haupt-EAN", main EAN listed first, section 3f); the two print buttons per delivery line with the hint "Keine EAN – keine Etiketten möglich." and the bulk action "Alle Etiketten drucken" on the finalized delivery page (section 3h); the quantity and bulk print dialogs (section 5); the icons `printer` and `printerStack` (section 6). 1.8.0 (2026-11-01) follows the review of feature 005 (change plan C1–C10): the admin tile count line is "{n} aktiv" for every n (section 3c); the shell is fixed from 768 px, header and sidebar stay and only `main` scrolls (section 3j); the details page arranges its data in labelled groups in a responsive grid (section 3a) and offers the collapsible section pattern (`Collapsible`, section 3k), used for "Lagerbewegungen" and "Verlauf" of the article details; a status badge stands next to the title of movement pages (section 3h); articles and movements show no numbers: the manufacturer number replaces the article number in the form, list, search and lookup preview, movements are named "{Typ} vom {Datum}, {Uhrzeit}" (sections 3d, 3e, 3f, 3h, 5); the lookup dialogs of a delivery (EAN miss, two create buttons, section 5). 1.7.0 (2026-11-01) disables "Abschließen" in the movement editor while the draft has a problem and names the first problem in a hint under the button (section 3h). 1.6.0 (2026-11-01) adds the stockkeeping parts of feature 005: the start page tiles built from `IndexTile` (section 3c), the movement editor (section 3h: header row, lookup field, lines table with count inputs, per-line messages, sticky action bar with the autosave status), the dialog variants of section 5 (lookup preview, decimal confirmation, finalize summary, stock refusal, create-article prompt), the stock quantity format (section 2), the seven icons of the stock tiles and fields (section 6), the `--status-bar-offset` custom property of `StatusBar` (section 4), the `cancelLabel` prop of `ConfirmDialog` (section 5) and the `eventLabel` option of `HistoryList` (section 5a). Section 6 now names the file the icons live in (`components/Icons.tsx`, moved in 1.3.0). 1.5.0 (2026-10-31) adds the server-paged list (section 3d: count line, pagination, address state, filter toolbar and its phone disclosure, the second request for deactivated articles), the article form page (section 3e), the EAN list field (section 3f), the active article count column (section 3g), the euro format (section 2), the `filters` slot and `addHref` of `ListToolbar` (section 3), and the amber inline price warning (section 1.2). Section 2 radii now match the code (0.25 rem for dialog and form-page fields and their buttons). 1.4.0 (2026-10-29) adds the admin index tiles (section 3c) and the phone menu with sub-entries under the active section (section 3c). 1.3.0 (2026-10-28) adds the tree list (section 3b, category tree), the "Zurück" back link (`BackLink`, section 3a), related-item links on details pages (`RelatedLinks`, section 3a), and moves the shared components to `frontend/src/components/` (section 9, reference files). 1.2.0 (2026-10-28) removes the created/last-changed lines from the edit dialog (they are shown on the details page only) and the heading of the details page's stamps block: it is a labelled group between two 1 px lines (section 3a, section 5). 1.1.0 (2026-10-28) adds the details page pattern (section 3a: header with actions, section order, no duplicate name), the history entry layout (section 5a), name links in lists, and removes the history from the edit dialog. 1.0.0 (2026-10-28) initial version.

**Reference implementation**: the "Lieferanten" page, `frontend/src/sections/admin/vendors/`.
**Source of truth for colours**: `frontend/src/styles/tokens.css` (the only place hex/rgb values for
the palette are defined; components use `var(--color-...)`).

Keywords MUST, SHOULD, MUST NOT follow the constitution. There is no dark theme yet; do not add
one piecemeal.

## 1. Colour palette

### 1.1 Tokens

The rules for colour (three layers, one token file, the meanings) are in
[`kittinger.md`](design-system/kittinger.md) section 2; this section lists the tokens as implemented in
`tokens.css`. Contrast is measured (WCAG relative luminance) and given as in the comments of that file:
on the canvas `--color-bg` / on the surface `--color-surface`.

Primitives (prefix `--kt-`, used only inside `tokens.css`, never in components): `sand` 0, 50, 100, 200,
300, 500, 700, 900; `rust` 100, 600, 700, 800; `green` 100, 600, 700; `blue` 100, 600; `amber` 100, 600;
`red` 100, 600, 700. Their values are in kittinger.md section 2.2.

| Token                    | Value (hex)                | Role                                                                                             | Contrast (canvas / surface) |
| ------------------------ | -------------------------- | ------------------------------------------------------------------------------------------------ | --------------------------- |
| `--color-bg`             | rgb(248,246,245) `#F8F6F5` | Canvas: page and header background, sticky bars                                                  |                             |
| `--color-surface`        | rgb(255,253,251) `#FFFDFB` | Tables, cards, tiles, dialogs, popovers, form fields                                             |                             |
| `--color-surface-sunken` | rgb(238,233,229) `#EEE9E5` | Sidebar, table header and filter row, skeleton bars                                              |                             |
| `--color-row-alt`        | rgb(246,242,239) `#F6F2EF` | Banding of every second row; hover of neutral controls                                           |                             |
| `--color-border`         | rgb(215,207,201) `#D7CFC9` | Separators and container outlines (decorative only, never the sole cue)                          | 1.4 : 1                     |
| `--color-border-control` | rgb(143,128,120) `#8F8078` | Boundary of form controls and neutral outline controls                                           | 3.5 / 3.7 : 1               |
| `--color-text`           | rgb(46,29,20) `#2E1D14`    | Body text                                                                                        | 15.0 / 15.9 : 1             |
| `--color-text-muted`     | rgb(107,88,78) `#6B584E`   | Secondary text, table headers, hints                                                             | 6.2 / 6.6 : 1               |
| `--color-brand`          | rgb(150,68,27) `#96441B`   | **Accent rust**: primary buttons, links, current navigation, focus ring, switch "on"             | 6.2 / 6.6 : 1               |
| `--color-brand-hover`    | rgb(122,55,22) `#7A3716`   | Hover of filled accent; white on it 8.8 : 1                                                      |                             |
| `--color-brand-active`   | rgb(95,42,16) `#5F2A10`    | Pressed filled accent; white on it 11.5 : 1                                                      |                             |
| `--color-brand-bg`       | rgb(250,232,222) `#FAE8DE` | Accent tint: hover of quiet and secondary buttons, selected rows and tiles; accent on it 5.6 : 1 |                             |
| `--color-on-brand`       | rgb(255,255,255) `#FFFFFF` | Text and icons on filled accent, green and red                                                   | 6.7 : 1 on rust             |
| `--color-info`           | rgb(30,84,160) `#1E54A0`   | Information, edit actions (blue)                                                                 | 6.9 / 7.3 : 1               |
| `--color-success`        | rgb(46,107,62) `#2E6B3E`   | Success, positive status, reactivate (green)                                                     | 5.9 / 6.3 : 1               |
| `--color-success-hover`  | rgb(34,84,48) `#225430`    | Hover of filled green; white on it 8.8 : 1                                                       |                             |
| `--color-warning`        | rgb(138,90,0) `#8A5A00`    | Warning, conflict (amber)                                                                        | 5.5 / 5.8 : 1               |
| `--color-danger`         | rgb(178,34,34) `#B22222`   | Errors, delete (red)                                                                             | 6.2 / 6.6 : 1               |
| `--color-danger-hover`   | rgb(142,27,27) `#8E1B1B`   | Hover of filled red; white on it 9.0 : 1                                                         |                             |

Tints (backgrounds for badges, hover states and message bars; the tone colour on its tint >= 5.2 : 1):

| Token                | Value (hex)                | Used for                                                              |
| -------------------- | -------------------------- | --------------------------------------------------------------------- |
| `--color-info-bg`    | rgb(226,236,250) `#E2ECFA` | Hover tint of edit buttons; info badge                                |
| `--color-success-bg` | rgb(228,242,231) `#E4F2E7` | Hover tint of reactivate; success message bar; success badge          |
| `--color-warning-bg` | rgb(255,240,208) `#FFF0D0` | Warning/conflict message bar                                          |
| `--color-danger-bg`  | rgb(252,232,230) `#FCE8E6` | Hover tint of delete; error message bar and error state; danger badge |

Overlays (the text colour with alpha): `--color-overlay` (`rgb(46 29 20 / 0.4)`, the backdrop behind
dialogs) and `--color-overlay-hover` (`rgb(46 29 20 / 0.08)`, hover of a transparent control on a tint
and the pressed layer of tinted buttons).

Rules:

- New colours MUST be added to `tokens.css` as a primitive plus a semantic token with its measured
  contrast in the comment; components MUST NOT contain literal colours (the shadows and the overlays are
  tokens). The camera dialog still has three literal overlay colours (`kilian.md` section 9).
- The accent rust is exactly `--color-brand`. A near-miss shade (for example the amber
  `--color-warning`) MUST NOT be used where the accent is meant.

### 1.2 Semantic mapping

The meanings are those of kittinger.md section 2.3 and `kilian.md` section 4, which lists them per
action and per badge text.

| Meaning                                             | Colour                  | Where                                                                                                                            |
| --------------------------------------------------- | ----------------------- | -------------------------------------------------------------------------------------------------------------------------------- |
| Edit (non-destructive change)                       | blue `--color-info`     | Row edit button (the icon)                                                                                                       |
| Deactivate (reversible, takes something out of use) | rust `--color-brand`    | Row deactivate button (the icon); its dialog confirm button is filled rust                                                       |
| Reactivate, reopen                                  | green `--color-success` | Row reactivate button (the icon); the confirm button of its dialog is filled green                                               |
| Add / create (primary page action)                  | filled rust (accent)    | Add button in the toolbar, with its label from 768 px                                                                            |
| Save, finalize, pay                                 | filled rust (accent)    | "Speichern", "Abschließen" and the confirm button of its dialog, "Bezahlen", "Verkauf abschließen"                               |
| Success feedback                                    | green                   | Status bar; success badge ("Abgeschlossen", "Ausgebucht")                                                                        |
| Delete, errors                                      | red `--color-danger`    | Row delete button (the icon), delete confirm button (filled red), error messages, invalid fields                                 |
| Warning, conflict ("changed in the meantime")       | amber `--color-warning` | Warning status bar; inline price warning of the article form (3e); never on an action button                                     |
| Navigation state, focus, links, switch on           | rust `--color-brand`    | Active tab/link, focus ring, switch                                                                                              |
| Status of a record                                  | toned badge (section 3) | `Badge`: info for open and draft, success for finalized and booked, danger for cancelled, accent for "Neu", neutral for the rest |

Green and red are filled only on the confirm button of a confirmation dialog. Amber is kept for the
status bar tone: it reads as a warning, and since deactivate is rust, a
second amber control would again sit next to the accent and look like a near miss. The one other amber text is the inline price warning of the article form (3e): it is
information with an icon and text, never an error, and it never sets `aria-invalid`.

### 1.3 Contrast and colour use

- WCAG 2.2 AA: text >= 4.5 : 1, large text and UI components/icons >= 3 : 1; all tokens above
  meet >= 4.5 : 1 on the surface they are used on, and the control border >= 3 : 1. A test
  (`tests/unit/vendors/colourTokens.test.ts`) measures the pairs of kittinger.md section 2.2: text, muted
  text and every tone on the canvas, the surface and the banding colour; text and muted text on the
  sunken surface; every tone on its own tint; white on every filled colour and its hover and pressed
  step; the control border (>= 3 : 1) on the canvas, the surface and the sunken surface. It also checks
  that the add button, the confirm buttons and "Abschließen" use the shared button classes.
- Colour is never the only cue: every coloured control also has an icon shape and an accessible
  name (`aria-label`), every status has text ("Deaktiviert"), every message has an icon and text.
  Reactivate (counter-clockwise arrow) and deactivate (pause) are told apart by icon and name,
  not by colour.
- Focus ring: `:focus-visible { outline: 2px solid var(--color-brand); outline-offset: 2px }`
  (global.css); MUST NOT be removed. `prefers-reduced-motion` disables animations and transitions
  globally.
- Focus not obscured (WCAG 2.2, 2.4.11): a page with a sticky action bar marks the bar with
  `data-sticky-bar`; the scrolling container (the page on phones, `main` from 768 px) then keeps
  `--sticky-clearance` (14 rem, the tallest bar) of room at its bottom when it scrolls a focused control
  into view (`scroll-padding-bottom`, `global.css`, `AppShell.module.css`).

## 2. Typography and spacing

The rules are in kittinger.md sections 3 and 4; this section names what the code does.

- Fonts: Inter (`--font-sans`, everything except titles) and Fraunces (`--font-display`, page, dialog and
  tile titles), variable fonts from the npm packages `@fontsource-variable/inter` and
  `@fontsource-variable/fraunces`, imported in `main.tsx` and served from the application's own origin;
  the latin Inter file is preloaded. Fallbacks are in the token (`system-ui` stack, `Georgia`).
- Sizes are tokens: `--text-sm` 0.875 rem (hints, errors, badges, metadata, table headers), `--text-md`
  1 rem (body, controls, cells), `--text-lg` 1.125 rem (tile and group titles), `--text-xl` 1.375 rem
  (`h2`, dialog titles), `--text-2xl` 1.75 rem (`h1`), `--text-3xl` 2.5 rem (key figures of the Kassa).
  `global.css` sets the base type and the heading scale: `h1` and `h2` in Fraunces, weight 600,
  `text-wrap: balance`; `h3` in Inter. Weights: 400 text, 500 labels of controls and badges, 600 titles,
  names and table headers. Numbers use `font-variant-numeric: tabular-nums`.
- Euro amounts use `formatEuro` (`frontend/src/lib/formatEuro.ts`):
  `Intl.NumberFormat("de-DE", { style: "currency", currency: "EUR" })`, so 9.9 is shown as "9,90 €" with
  a no-break space before the €. In tables the amount is right-aligned with `tabular-nums`; the same
  format is used in hints (the price suggestion), the history (section 5a) and the details page. Price
  inputs take a comma or a point as decimal separator, at most two decimals (`parseDecimal`,
  `components/decimal.ts`); no thousands separator is accepted in input.
- Stock quantities use `formatQuantity` (`frontend/src/lib/formatQuantity.ts`):
  `Intl.NumberFormat("de-DE", { maximumFractionDigits: 3 })`, so 2.5 is shown as "2,5" and 1234.125 as
  "1.234,125". A stock change carries its sign (`formatSignedQuantity`): "+3", and "−2" with a true minus
  (U+2212). Count inputs take a comma or a point with at most three decimals (`parseQuantity`); a count
  with decimals is confirmed first (section 5). Quantities are right-aligned with `tabular-nums`.
- Spacing uses the tokens `--space-1` to `--space-16` (0.25 to 4 rem): page padding `--space-4` on
  phones and up to 1439 px and `--space-6` from 1440 px (`--page-padding` of `.main`; content at most 96 rem wide), gaps
  `--space-2`, `--space-3`, `--space-4`, table cells 0.625 rem x `--space-3`, dialog padding `--space-5`,
  form field gap `--space-1`.
- Radii: `--radius-md` (0.5 rem) for controls (buttons, fields, selects, icon buttons, pagination and
  filter inputs); `--radius-lg` (0.75 rem) for containers (tables, phone card rows, tiles, details
  blocks, dialogs, popovers, the status bar, view states); `--radius-full` for badges and the switch;
  `--radius-sm` is for small inner shapes.
- Control height: `--control-height` is `--control-md` (44 px) and `--control-lg` (56 px) inside a page
  or dialog with `data-density="touch"` (the Kassa, section 3p). Text buttons, fields and selects have
  at least this height; icon-only buttons are square at that size. `--control-sm` (36 px) is used only
  in a table's filter row. Interactive controls are at least 44 x 44 px; the one exception is the sort
  button in the filter row of a table (32 x 32 px, section 3o).
- Text wraps rather than overflows (`overflow-wrap: anywhere` in table cells); page and `html`
  never scroll horizontally (360 px minimum width).

## 3. List page layout (reference: "Lieferanten")

Structure of `VendorsPage`:

1. `<h1>` page title (`vendors.title`).
2. Toolbar row (`.listToolbar`, flex, wrapping, `justify-content: space-between`), directly above
   the table: search field on the left (`<input type="search">`, visually hidden label, placeholder,
   `flex: 1 1 14rem`, max 24rem, field look of `Field.module.css`: surface fill, control border, minimum
   height `--control-height`), then the switch, then the add button.
   The row has `padding-inline-end: 0.75rem` (1px more on phones) so the add button's right edge is
   level with the row action buttons below it.
   `ListToolbar` (1.5.0) has two optional extensions. `filters` is a slot rendered between the search
   field and the switch (the quick filters of section 3d). `addHref` turns the add button into a link to
   a page (same look, `aria-label` = `title`); the article list uses it, because its add opens the form
   page (3e), not a dialog, so no focus has to return to the button. Without `addHref` the add button is
   a button as described above. `extraButtons` (between switch and add) carries the reset button of 3d.
   The add button is the one primary button of the page: see "Add button" below.
3. Table (`VendorList`), then a visually hidden polite live region announcing the result count while
   a search term is set. A server-paged list (3d) shows its count as a visible status line instead.
4. Status bar fixed at the bottom (section 4); while a message is shown the page has
   `padding-bottom: 6rem` so the bar never hides the last row.

Table:

- Columns: Name (flexible width, left), numeric column (8rem, right-aligned,
  `tabular-nums`, German number format via `Intl.NumberFormat("de-DE")`), "Aktionen" (13rem,
  right-aligned). `table-layout: fixed` so toggling a view filter never shifts the layout.
- The status is an inline `Badge` (`components/Badge.tsx`, section 3 "Badges") next to the name; there is
  NO separate status column, so columns are identical with and without hidden rows.
- The name is a link to the details page (section 3a), bold, rust, underlined.
- Sorted by the server (by name, ignoring case). From 768 px the table is a card (`ListTable.module.css`):
  `--color-surface`, 1 px `--color-border`, `--radius-lg`, the header row (and a filter row) on
  `--color-surface-sunken` with `--text-sm`, muted, semibold text; rows are banded with `--color-row-alt`
  on every second row and separated by 1 px `--color-border`; with a pointer (`hover: hover`) the row
  under it is tinted `--color-brand-bg`. The row colour is the custom property `--row-bg`, painted by
  the cells, so the rounded corners clip it. Tables with their own module (`MovementLines`,
  `LookupPreviewDialog`) follow the same card look.

Row actions:

- Quiet icon buttons (kittinger.md 7.1): 44 x 44 px (also on touch pages), 24 px inline SVG icon, no border
  and no fill at rest, the tone on the icon, the tone tint on hover, focus and press (the overlay
  `--color-overlay-hover` as the pressed layer), `--radius-md`, `aria-label` that names the object
  ("{name} bearbeiten") and the same text as `title` tooltip. Component: `RowActionButton` (composes the
  `button quiet iconOnly` classes of `Button.module.css`) with tones `info`, `accent`, `success`,
  `danger` and `neutral` (muted icon; tint `--color-row-alt`). The edit link of a row has the same look.
  Disabled (`aria-disabled`) is dimmed with `opacity: 0.5` and has no hover.
- Order: edit, deactivate/reactivate, delete; gap 0.5rem, right-aligned, wrap on narrow cards.
- Buttons only open dialogs or forms; the change happens on confirm (section 5).

Buttons (`components/Button.module.css`, the single definition; every module composes it with
`composes: button <variant> from ...`): classes `button` (the base: `--control-height` high, padding
`--space-4`, `--radius-md`, weight 500, gap `--space-2`, disabled `opacity: 0.5` and `cursor: not-allowed`),
`primary` (filled rust, hover `--color-brand-hover`, pressed `--color-brand-active`), `secondary`
(surface fill, rust border and text, tint on hover; `--tone` and `--tone-bg` recolour it),
`quiet`, `danger` (red outline), `dangerFilled` and `successFilled` (only the confirm button of a
confirmation dialog) and `iconOnly` (square). Pressed is one step darker than hover. Text buttons
carry a verb; neutral outline controls (pagination, sort button, segmented control, camera button) use
`--color-border-control` and draw their own shape (`kilian.md` section 9).

Fields (`components/Field.module.css`): `field` (column, gap `--space-1`, 1 rem below), `label` (weight
500), `input` (for input, select and textarea: surface fill, 1 px `--color-border-control`,
`--radius-md`, minimum height `--control-height`, padding `--space-2` `--space-3`; invalid: red border;
disabled: `opacity: 0.5`), `hint` (muted, `--text-sm`) and `error` (red, `--text-sm`).

Add button: filled accent (rust) `primary` button with the plus icon, `--control-height` square below
768 px and with the visible label (the same text as `aria-label` and `title`, `vendors.add`) from 768 px;
hover `--color-brand-hover`. Focus returns to it when the add dialog closes.

Badges (`components/Badge.tsx`, `Badge.module.css`): `<Badge tone>` with the tones neutral (default),
info, success, warning, danger and accent. Pill (`--radius-full`), `--text-sm`, weight 500, padding
0.125 rem x `--space-2`, 1 px border in every tone so all badges have the same size, never
interactive, one line. Neutral: muted text, control border. Info, success, warning and danger: the tone on
its tint. Accent ("Neu"): rust outline, semibold, no fill. The tone is chosen by the status: open and
draft info, finalized and booked success, cancelled danger, "Neu" accent, everything else neutral
(the list is in `kilian.md` section 4). The text is the status; the colour only helps scanning.

Switch for boolean view filters ("Deaktivierte anzeigen"): native `<input type="checkbox"
role="switch">` drawn as track and thumb (3rem x 1.75rem; off: control border, on: rust fill with
white thumb); keyboard Space; always off on every visit, component state only, nothing persisted.

Search: client-side name filtering (case-insensitive, `toLocaleLowerCase("de")`, substring) while
the data set is small (the full list is loaded once); it works together with the switch and is not
remembered. For large data sets this MUST be revisited (server-side) in the plan; the article list is server-paged
(section 3d).

States (the `ViewState` component, `components/ViewState.tsx`, kittinger.md 7.7; German texts):

- Loading: the text "Wird geladen …" is always visible (muted, `--text-sm`); after 300 ms a skeleton of
  pulsing bars on the sunken surface appears below it (`aria-hidden`, the text stays the announcement; with
  `status` the text has `role="status"`). No layout jump: the text is there from the start.
- Empty (no records): a dashed `--color-border` block on the surface with `--radius-lg`, centred, with a
  32 px muted icon, the text (`vendors.empty`, weight 500) and the existing action, if the person may use it
  (for example the link "Neuen Artikel anlegen").
- No search results (`vendors.noResults`) and only hidden records, switch off (`vendors.onlyInactive`):
  the same dashed block (kind `noMatch`) with the search icon.
- Error: a red-tint box (`--color-danger-bg`, 1 px `--color-danger`, `--radius-lg`) with the alert icon, the
  message and a secondary "Erneut versuchen" button (network failure vs unexpected error with trace id); a
  further action may stand beside it. With `alert` it has `role="alert"`.
- Used by the list, details, form, inventory and Kassa pages and by the dialogs that load a record. Some
  states stay plain text on purpose: the no-match and "only deactivated" text directly under a table's
  filter row (3d), "Keine." in the details related-item lists, the basket and line lists, and "Keine Treffer."
  in a dropdown (3i).

Responsive (breakpoint `max-width: 767.98px`, same as the shell's phone breakpoint; minimum width
360 px, no horizontal scroll): the table becomes cards (`display: block` rows on the surface, header visually
hidden, 1px border, `--radius-lg`, `--space-3` gap, banding kept through `--row-bg`); numeric
cells get an inline label from `data-label`; the actions sit right-aligned at the card's end; the
search takes the whole first line, switch and add button share the second line (add right-aligned, icon only).

## 3a. Details page (reference: "Lieferant" details, `VendorDetailsPage`)

Page for one record, reached through the name link in the list (the name is a router link: rust,
underlined, bold, thicker underline on hover, standard focus ring, accessible name = record name).
Section order, top to bottom:

1. Back link (`BackLink`, text "Zurück"): rust, underlined, 44 px high, decorative arrow. It returns to
   the previous page: if the page was reached inside the app (`location.key !== "default"`) it calls
   `navigate(-1)`; otherwise (bookmark, reload, new tab) it navigates to the list of that kind, so browser
   back and forward behave the same. The same component is used on all details pages (vendors included,
   which previously said "Zurück zu Lieferanten").
2. Header: `<h1>` with the record name and the neutral `Badge` "Deaktiviert" when deactivated (separated by a space); the
   same quiet, tone-coloured `RowActionButton`s as the list row (edit, deactivate/reactivate, delete) at the
   right, wrapping below the title on phones. The actions reuse the list's dialogs and messages; a
   delete returns to the list, which shows the status message once (router state). 412 -> conflict
   message and re-read; 404 -> back to the list with the "gone" message.
   Print action (feature 006, `labels.print` only): a `RowActionButton` with the printer icon, tone info, label
   "Etiketten drucken für „{name}“", placed before the edit action. It opens the quantity dialog (section 5) with
   the prefill 1. Without a main EAN it is disabled (`disabledReason`), and the muted hint (0.875 rem,
   `--color-text-muted`) "Für Etiketten wird eine EAN benötigt." shows as text under the action row, linked by
   `aria-describedby` from the button.
3. Data block: a card (surface, 1 px `--color-border`, `--radius-lg`, padding `--space-4`) with a semantic
   `<dl>` as a grid, each term above its value (term muted `--text-sm` semibold),
   two columns from 768 px, one column below, max width 48 rem. A record with many
   facts (the article) splits the block into labelled groups instead: a responsive grid of `section`s, one
   column below 768 px, two from 768 px, three from 1200 px (max width 72 rem), gap `--space-4`, each group a
   card of the same look with a short group
   title (`h2` by document order, shown in the sans face at `--text-lg`, semibold) over its own `<dl>`
   (the article: "Artikel", "Preise", "EANs"). The group titles are the only headings of the block.
   The record name is NOT repeated here (the `h1` is the name); the document title and the back link
   must not repeat it visibly either.
4. Meta block: no visible heading; a `role="group"` with `aria-label` "Angelegt und zuletzt geändert"
   (the removed heading text) and a flat `<dl>` of who/when (two columns from 768 px, padding `--space-4` above
   and below). It is no card: the group draws one 1 px `--color-border` line above and one below.
5. Related data as a `<section>` with an `h2` (for example the history, section 5a). Long or rarely needed related
   data is a collapsible section (section 3k), collapsed on opening: the article details collapse "Verlauf" and
   "Lagerbewegungen"; the vendor and other details pages keep the expanded history. Lists of
   related items use `RelatedLinks`: a list of item links (rust, underlined, standard focus ring), each
   with its status badge as text (section 3, "Deaktiviert"); an empty list shows the text "Keine.".
   Related items are never shown as a separate table.
6. States through `ViewState` (section 3): loading ("Wird geladen …", skeleton after 300 ms), gone (error
   state with `role="alert"`, with the back link), error with the secondary button "Erneut versuchen".
   `StatusBar` present; 6 rem bottom space.
7. Document title "{record name} – KILIAN" once loaded (fallback from the route handle); the section
   tab and sidebar link stay current.
8. Tests: component tests incl. forbidden/no request, 404, error + retry, every action, axe;
   Playwright at 360 and 1280 px with axe and the overflow check.

**Customer details** (feature 015, `/kunden/:id`) differ from the article page in the actions and in the anonymised state. The
header actions are "Bearbeiten", "Kundenkarte drucken", "Deaktivieren" or "Reaktivieren", "Löschen" (no sales) and, for
Admins, "Anonymisieren" (with sales) and "Karte ersetzen". A deactivated customer offers only "Reaktivieren", "Löschen" or
"Anonymisieren" with the muted note "Deaktivierte Kunden können nicht bearbeitet werden."; an anonymised customer has no
actions. The groups are Person, Adresse, Kontakt, Kundenkarte (the number in digits and as a barcode image, the Rabattstufe)
and Umsatz; "Verkäufe" and "Verlauf" are collapsible (section 3k). An anonymised customer is titled "Anonymisierter Kunde Nr. {n}"
with the badge "Anonymisiert" and shows only Kundenkarte (without number), Umsatz, Verkäufe and Verlauf.

## 3b. Tree list (reference: "Kategorien" list)

A two-level list (parents with subcategories) uses the same `<table>`, toolbar, banding, states and
responsive cards as section 3. The tree is a table with disclosure buttons, not an ARIA `treegrid`.

- Each subcategory row follows its parent and is indented by 1.5 rem on desktop; on cards it is indented
  by 1 rem and has a 3 px `--color-border` left border. Subcategory rows carry the parent's id in
  `data-parent`. The subcategory's name shows only its own name; its accessible name includes the
  parent (visually hidden text).
- Top-level rows are sorted by name; each parent is followed by its subcategories, sorted by name.
- Parent rows start with a row toggle: 44 × 44 px icon button (chevron down when expanded, chevron right
  when collapsed), `aria-expanded`, `aria-controls` listing the ids of its child rows, `aria-label` and
  `title` "{name} einklappen" / "{name} ausklappen". Leaf top-level rows reserve the same width so the
  names align.
- Top-level rows have four row actions (edit, add subcategory, deactivate/reactivate, delete), so the
  "Aktionen" column is 14rem instead of 13rem to keep them on one line on desktop.
- A collapsed parent shows the muted text "{n} Unterkategorien ausgeblendet" after its name.
- Parent rows show the text badge "Nicht für Artikel wählbar" (text, never colour alone), because the
  parent cannot be chosen for articles.
- The built-in category "Kommissionsware" (feature 017, FR-001) shows the badge "Fest" after its name (`Badge`, text). Its row has the edit and add-subcategory actions only: no deactivate and no delete.
  In the form of one of its subcategories the account list also offers the Verrechnungskonten (`loadAccounts(commission)`
  in `CategoryFormDialog`).
- The toolbar, between the switch and the add button, has two icon buttons, 44 × 44 px, neutral tone,
  `aria-label` = `title`: "Alle einklappen" (chevrons pointing together) and "Alle ausklappen" (chevrons
  pointing apart). They act on all parents currently visible.
- The collapsed state is component state only (a set of collapsed ids): all parents are expanded on
  every visit; nothing is persisted.
- While a search term is set, parents of matching subcategories are shown expanded regardless of the
  collapsed state; a matching parent shows all its visible subcategories.
- Deactivated parents hide their whole family when the switch is off (section 3).
- Status confirmations for a family name every affected item (the deactivated parent and its active
  subcategories) in one sentence; the sentence and the success message are German texts from `de.ts`.
- Icons for the toggles and the collapse/expand-all buttons are inline SVG components (section 6).

## 3c. Section index tiles and phone menu (reference: `AdminPage`)

- The index page of a section (`/admin`) shows one tile per maintenance page the user may open, in the
  order of the sidebar links (`sections.ts`). A tile is a `Link` (not a button) on the surface: `--space-4` padding, 1 px
  `--color-border`, `--radius-lg`, minimum height 7.5 rem; hover uses `--color-brand-bg` with a rust
  border, pressed adds `--color-overlay-hover`; standard focus ring. Grid: `repeat(auto-fill, minmax(14rem, 1fr))` with 1 rem gap; one column
  on the phone, so the tiles replace opening the menu there.
- Content, top to bottom: a 32 px icon in `--color-brand` (decorative), the page name (Fraunces, `--text-lg`, semibold),
  and a muted count line "{n} aktiv" for every n ("0 aktiv", "1 aktiv", "12 aktiv"), the same for all tiles
  (Lieferanten, Steuersätze, Erlöskonten, Kategorien, Lagerorte, Bewegungsgründe). The
  count line keeps its height while loading; if the list cannot be read the tile simply has no count.
- Counts come from the existing list endpoints (items with `isActive`); the tile never blocks the page.
- Phone menu (burger): the top level lists the sections; the links of the current section appear
  indented below it as sub-entries (`SectionLinks` with `nested`). The desktop sidebar is unchanged and
  absent on the phone.

The stock entries of the start page (feature 005) use the same tiles (`StartPage.tsx`, `IndexTile`): "Lieferung
erfassen", "Umlagern", "Korrektur" (count line: the text of the tile, muted when no active location exists:
"Noch kein Lagerort angelegt") and "Lagerbewegungen" (count line: "{n} offen", "1 offen" or "Keine offenen", from the
open-count endpoint). The admin tiles "Lagerorte" and "Bewegungsgründe" (`AdminPage.tsx`) are `IndexTile`s as well.
`IndexTile` takes a `muted` flag for a note instead of a count; it reads the same, only the colour differs.

**Admin tiles and the retention page** (feature 015). The admin index (section 3c) gains the tiles "Rabattstufen"
("{n} Stufen") and "Aufbewahrungsfristen" ("{n} in 30 Tagen fällig", `customers.manage` only). The retention page
(`/admin/kunden-aufbewahrung`) is a plain table (Kunde as link, Letzter Verkauf, Fällig am, Aktion "wird anonymisiert" or
"wird gelöscht") with the intro text and the empty state "In den nächsten 30 Tagen ist kein Kunde fällig."; it has no filter
row and no sort button (section 3o).

## 3d. Server-paged list (reference: "Artikelliste", `ArticleListPage`)

Used when the data set is too large to load once. The article list (`/artikel`,
feature 004) keeps the structure of section 3 (`h1`, toolbar, table, status bar, banding, fixed columns,
cards below 768 px) and adds the following. Its code is `useArticleList.ts` (state, requests), `articleQuery.ts`
(address and API parameters), `ArticleFilters.tsx`, `ArticleTable.tsx`, `ArticleListPage.tsx` and `Pagination` (`components/Pagination.tsx`).

- **Address state.** The criteria and the page live in the query string: `q`, `name`, `vendorId`,
  `categoryId`, `sellingPriceFrom`, `sellingPriceTo`, `inactive=1` (switch on) and `page` (left out on page 1).
  Unknown or invalid values are dropped when the address is read; a reversed price range is dropped as a
  whole. Every change of the address replaces the current history entry, including typing and paging, so
  Back leaves the list instead of walking through its states. A change of a criterion or of the switch
  returns to page 1. A details page opened from the list comes back to the list with its criteria.
- **Typing.** The text fields (search, Name, VK von, VK bis) are drafts in component state. The address is
  written 300 ms after the last change (debounce). The quick filter selects and the switch apply at once
  and carry the pending text with them. An address change the page did not write (back, forward, a link)
  replaces the drafts. Text that does not parse as a price counts as not set.
- **Requests.** Each new query starts one request. A request that is replaced is aborted
  (`AbortController`), and a late answer for it is ignored. While the next answer is on its way the previous
  rows stay, the table is `aria-busy="true"`, and no spinner is shown.
- **Count line.** A `p role="status"` (polite, visible, `tabIndex="-1"`) above the table, texts
  `articles.count.*`: "38 von 120 Artikeln" when the criteria limit the list, "120 Artikel" when they do
  not, "1 Artikel" for one. With more than one page " · Seite 2 von 5" is appended. The line is absent when
  no article exists (the empty state replaces it). It replaces the hidden live region of section 3.
- **Pagination.** `Pagination` is a `nav` labelled "Seitennavigation" with the buttons "Zurück" and
  "Weiter", disabled on the first and the last page (`opacity: 0.5`). The buttons are neutral outline controls
  (surface, `--color-border-control`, `--radius-md`, hover `--color-row-alt`). Page numbers show the
  first page, the last page, the current page and its neighbours; a gap is "…" (a plain item, not
  focusable), and a gap that would hide exactly one page shows that page instead. The current page has
  `aria-current="page"` and is filled rust. All buttons are at least 44 × 44 px; the bar wraps on narrow widths; it is
  hidden when there is one page.
- **Focus on paging.** A page change sets a flag; when the new page has arrived the count line takes focus
  and is scrolled to the top of the viewport (`block: "start"`). The new count and "Seite x von y" are read
  out, and focus is not left on a button that may no longer exist.
- **Column filters (filter row).** From 768 px every column filter stands directly at its column: a
  second `<tr class="filterRow">` in the `<thead>` with one `<td>` per column (empty where a column has no
  filter), so each control has its column's width (cell padding 0.5 rem 0.75 rem, the control fills the
  cell). No visible labels: each control is named "Filter {Spalte}" (`aria-label`; `FilterSelect` and
  `FilterInput` in `components/FilterControls.tsx`). The controls of a filter row are 36 px high (2.25 rem,
  padding 0.25 rem 0.5 rem), tighter than the 44 px stacked controls of phones, to leave room for the sort
  button beside each of them (section 3o). Article list: Name (text), Lieferant (10.5 rem), Kategorie (11.5 rem),
  VK (9.5 rem; one field that shows the range, see "Range filter" below), Bestand (9.5 rem). Every master-data filter and every
  short fixed list uses the searchable dropdown (section 3i), so all selects look alike; vendors and
  categories, deactivated ones included, are read once (`useReferenceLists`) and read "{name}
  (deaktiviert)"; categories are sorted with the `de` collation. If they cannot be read, the dropdowns
  offer only "Alle ...". The table, with the filter row, is shown also when nothing matches (the
  no-match text stands below the header), so the filters never disappear. Filters that belong to no column
  (the movement list's Status) stay in the toolbar above the table.
- **Range filter** (`RangeFilter`, `components/RangeFilter.tsx`, feature 008). A from/to filter in a filter row is one field that looks like
  the text filters (36 px, control border) and shows the range: "{von} – {bis}", "ab {von}", "bis {bis}", or the column name in muted
  text while no range is set ("VK"). A click opens a small popover under the field (fixed, 224 px, surface, 1 px `--color-border`, `--radius-lg`,
  `--shadow-2` like the dropdown popup, kept inside the viewport) with two labelled inputs "VK von" and "VK bis" (`Filter VK von`, `Filter VK
bis` as accessible names); the first input takes the focus. The popover has `role="dialog"` named "Filter VK"; the field has
  `aria-haspopup="dialog"`, `aria-expanded`, and the name "Filter VK, {range}". Escape and Enter close it and return the focus to the
  field; a second click on the field, a click outside and leaving it with Tab close it. Typing changes the field at once and is
  applied to the list after the usual debounce (section 3d, "Address state"). A range typed the wrong way round (von above bis)
  is swapped and filters as von to bis; when the popover closes the two inputs are put in order. On phones the two inputs are shown stacked with
  visible labels, no popover.
- **Reset.** "Filter zurücksetzen" (secondary button, `--control-height`) clears the text fields, the selects, the
  prices, the search term and the switch, and goes back to page 1. It has one place whatever the list
  shows (results, no matches, one page or many): in the toolbar (`extraButtons`, between switch and add
  button) on desktop and as the last item of the phone panel; it is shown while a criterion is set. The
  no-match state has no second reset button.
- **Phone (below 768 px).** The filter row is not rendered (the header is hidden in the card layout); the
  search takes the first line. The quick filters sit behind a full-width
  button "Filter" with `aria-expanded` and `aria-controls` for the panel; with n quick filters set it reads
  "Filter (n)". The count covers Name, Lieferant, Kategorie, VK von and VK bis, not the search term or the
  switch. The panel is hidden while closed; its state is component state only, so it is closed on every
  visit.
- **Deactivated matches.** When the switch is off, no active article matches, and articles exist, a second
  request asks for all articles with the same criteria (page 1) and only reports whether any match. If so,
  the state reads "Nur deaktivierte Artikel entsprechen den Filtern." with the button "Deaktivierte anzeigen"
  (it sets the switch). Until that answer arrives the no-match text is replaced by "Wird geladen …"; if the
  request fails, the plain no-match state is shown. With the switch on, the no-match state is "Keine Artikel
  entsprechen den Filtern." with the reset button.
- **States.** `ViewState` as in section 3: loading "Wird geladen …" (skeleton after 300 ms); error with
  "Erneut versuchen" (the network text, or the unexpected-error text with the trace id); no articles
  "Es gibt noch keine Artikel." as the empty block with the link "Neuen Artikel anlegen" (only with
  `articles.edit`). The no-match and the "only deactivated" text stand directly under the table and its
  filter row as plain text (with the secondary button where there is one), not as a block, so the
  filters stay in view; the text "Wird geladen …" of the deactivated-matches check is plain as well.
- **Table** (`ArticleTable`, mode `list`). Columns with `table-layout: fixed`: Name (flexible; link to the
  details page, bold rust, inline badge "Deaktiviert"), Lieferant (10.5 rem; when the article has a manufacturer number it is the muted second line
  "Hersteller-Nr. {number}" in smaller text, otherwise nothing; there is no column of its own and no article number
  column: at 1280 px the content is 62 rem wide, and a further column left the name a few rem), Kategorie (11.5 rem from 768 px),
  VK brutto (9.5 rem, right-aligned, `tabular-nums`, `formatEuro`, section 2, the VK filters stacked),
  Bestand (9.5 rem; each filter column is 2.25 rem wider since feature 008 for its sort button), Aktionen (11 rem with the delete action, three 2.75 rem buttons; 7.5 rem for Users without it; the
  header never wraps, `white-space: nowrap`). The name takes the rest (about 10 rem for Users with the print action at 1280 px) and wraps
  (`overflow-wrap: anywhere`, no truncation). In the search result the number columns are 7 rem, Status 7 rem. A deactivated vendor or category is followed by the muted text
  "(deaktiviert)". Below 768 px the rows are cards with `data-label` for Lieferant, Kategorie and VK brutto.
- **Row actions** (`ArticleActionButtons`, section 3 pattern): the cell is a plain table cell and links and
  buttons alike sit on `vertical-align: middle`, so the icons line up within and across rows; edit is a link to the edit page with
  `data-tone="info"`; deactivate and reactivate are quiet icon buttons in the accent and success tone; delete is
  a quiet icon button in the danger tone for Admins. Each opens a `ConfirmDialog` (section 5). The list is read again after a change, so the row leaves
  the list when it was deleted or deactivated.
- **Add button**: `ListToolbar` with `addHref` to `/artikel/neu`, only with `articles.edit`.
- **Advanced search** (`/artikel/suche`) uses the same table (mode `search`: adds the EK netto and
  Status columns, no row actions; the form has the field "Herstellerartikelnummer" after "Name enthält"), the same count pattern ("Kein Artikel gefunden." for 0, "1 Artikel
  gefunden", "{n} Artikel gefunden") and `Pagination`. After "Suchen" the result heading takes focus.

**Customer list** (feature 015, `/kunden`) follows this pattern with three differences. It has a filter in the header row of
every column and no search box: text filters for Name (first or last name), Adresse (street, house number, PLZ or Ort),
E-Mail, Telefon and Kartennummer (substring, spaces ignored in the card number) and a searchable dropdown for Rabattstufe
("Alle Rabattstufen", "Ohne Rabattstufe", then the levels as "{Name} ({p} %)"). Filters and sort are kept in memory only, a
module-level store restored on return from a customer, and never in the address; only `page` is in the URL. This is a named
deviation from the address rule of this section, because personal data must not reach the address (feature 015, FR-003).
The Kartennummer cell groups the digits "2147391 12345 6". Row actions "Bearbeiten" and "Kundenkarte drucken" are hidden for
deactivated and anonymised rows; the badges "Deaktiviert" and "Anonymisiert" follow the name link.

## 3i. Searchable dropdown (`SearchableSelect`)

The one dropdown for master-data choices (vendor, category, location, reason, Von/Nach) and for the short
lists next to them in filters. It replaces the native `<select>` there; new forms use it for master data too
(article form, movement headers, category and proceeds account dialogs; `invalid` marks the combobox `aria-invalid`,
a locked choice is `disabled`, the other side of a transfer is left out of its list).
Code: `frontend/src/components/SearchableSelect.tsx` / `.module.css`; filter wrappers in `FilterControls.tsx`.

- **Look.** A `div` (not a `<button>`: reachable with Tab in Safari, which skips native buttons by default) with the look of a text field (`Field.module.css` `input`: `--control-height`, `--radius-md`, surface, 1 px control border, chevron right, text cut
  with an ellipsis). The popup (surface, 1 px `--color-border`, `--radius-lg`, `--shadow-2`, `--z-popover`) opens under the button (above it when there is no room), is at least 16 rem
  wide, never wider than the viewport minus 1 rem, and scrolls inside (max. 24 rem high). It is `position:
fixed` and follows scrolling and resizing, so a scrolling table or a dialog does not clip it. Options are
  44 px high; the active one has the light rust background, the chosen one is bold.
- **Search box.** The popup starts with a text field (focused on open) that filters the options by
  case-insensitive substring of the displayed text ("deaktiviert" included). Nothing found: one disabled
  option "Keine Treffer.". The "Alle ..." entry (`allLabel`, value `allValue`) is first and only shown while
  the search is empty. Groups (`groups`, like `<optgroup>`) have a muted bold header and are hidden when
  none of their options match. A deactivated entry (`isActive: false`) reads "{name} (deaktiviert)".
- **Keyboard (WAI-ARIA APG select-only combobox).** The trigger is a `div role="combobox"` with `tabindex="0"` (a disabled one has `aria-disabled="true"` and no `tabindex`) and
  `aria-haspopup="listbox"`, `aria-expanded`, `aria-controls`. Arrow down/up, Enter or Space open it; a
  letter typed on the closed combobox opens it and starts the search. In the popup the search field keeps
  focus and points at the active option with `aria-activedescendant`: Arrow down/up move, Page up/down move
  by 10, Home/End jump to the first/last option while the search is empty, Enter chooses, Escape closes and
  returns focus to the combobox, Tab closes. Clicking elsewhere or moving focus away closes it.
- **Names.** `label` is required plain text (accessible name; the popup's search field is "{label}
  durchsuchen"). With a visible `<label>` (stacked layouts, forms) pass `labelledBy` and `id`; the combobox's
  name is then "{label} {current choice}". A click on that label focuses the combobox (a `div` is not labelable, so the component forwards the click). In a filter row the name is "Filter {Spalte}".
- **Disabled options (feature 011).** An option with `disabled` stays in the list but reads muted, carries `aria-disabled="true"` and is skipped by Arrow up/down, Page up/down, Home and End. It cannot be chosen by click or Enter, and search still finds it, so the User can read why it is unavailable (the printer dialogs show "{name} – {status text}"). Used for unavailable label printers (section 3q).
- **Option detail (feature 012).** An option with `detail` shows it after the label ("Bondrucker Theke – Bereit"): the option is named by its label and the detail is its description, so screen readers read both. Used for the Bondrucker field of the Kasse form (section 3q).

## 3e. Form page (reference: "Neuer Artikel", `ArticleFormPage`)

A form is a page instead of a dialog (section 5) when it needs its own address (`…/neu`, `…/:id/bearbeiten`,
bookmarkable and reloadable) or a variable-length list (the EAN list, 3f). The vendor and category forms stay
dialogs.

- Create and edit share `ArticleFormPage`. The `h1` is "Neuer Artikel" or "{name} bearbeiten". Edit starts
  with the back link "Zurück" (`BackLink`, fallback: the details page). Create has no back link. "Abbrechen"
  goes one step back when the page was reached inside the app, otherwise to the list.
- Layout: the section is a column with 1 rem gaps and 6 rem bottom space for the status bar; the form has
  `max-width: 40rem` and is full width below that.
- Fields: the same rules as the form dialog (section 5): visible label (weight 500) above each field, 0.25 rem gap,
  1 rem below each field, `noValidate` with own validation and German messages, errors as red 0.875 rem text
  below the input, `aria-invalid="true"` with a red border, `aria-describedby` pointing at the hint and the
  error, the first invalid field focused after submit. Inputs and selects have the look of `Field.module.css`
  (surface fill, 1 px `--color-border-control`, `--radius-md`, `--space-2` `--space-3` padding, minimum
  height `--control-height`); disabled fields at `opacity: 0.5`.
- Field order: Lieferant (select, "Bitte wählen", active vendors; a deactivated vendor is offered only as the
  current value, "(deaktiviert)"), Kategorie (select, active leaf categories sorted by display name, same
  rule), Name (text, 200 characters), Herstellerartikelnummer (text, 50 characters, optional; a duplicate at the vendor
  is said at the field with the holder's name as link), EK netto, VK brutto, EANs (3f).
- EK netto and VK brutto are decimal text. Both are disabled until a vendor is chosen, with the hint "Bitte
  zuerst einen Lieferanten wählen." referenced by `aria-describedby`. The VK brutto field shows the price
  suggestion (EK × calculation factor) until the person types into it; the hint reads "Vorschlag: {price}
  (EK × Kalkulation {factor})" and a text button "Vorschlag übernehmen" appears when the field differs from
  the suggestion. A suggestion above the maximum price (99.999,99 €) is explained in a hint. A selling price
  below the buying price shows the amber warning line with an alert icon "Der VK liegt unter dem EK." (not an
  error, see section 1.2).
- Buttons: "Speichern" (primary button; "Wird gespeichert …" and disabled while saving, repeated submits are
  ignored) and "Abbrechen" (secondary button). Both have the standard button size (`--control-height`,
  `--radius-md`).
- Save: create (`POST`) shows the status bar success "Artikel „{name}“ wurde angelegt.", keeps only vendor and
  category, and focuses "Name". Edit (`PUT` with `If-Match`) navigates to the details page with the success
  "Artikel „{name}“ wurde gespeichert." (router state). 412 shows the warning "Der Artikel wurde inzwischen
  geändert …" and reads the article again (the form is keyed by the ETag, so it starts with the new values).
  404 navigates to the list with the error "Der Artikel existiert nicht mehr.". A network or server failure keeps
  the form open with a `role="alert"` text above the buttons. Server field errors are shown at their field;
  EAN errors at the EAN field (3f).
- Reading the article shows the placeholder states of section 3a; a failed list of vendors or categories
  replaces the form with a `role="alert"` network text.
- The document title is "{name} bearbeiten – KILIAN" (edit) or "Neuer Artikel – KILIAN" (create).

**Customer form** (feature 015, `/kunden/neu`, `/kunden/:id/bearbeiten`) uses this pattern with the groups Person (Vorname,
Nachname, required), Adresse (plain text, no lookup), Kontakt (E-Mail, Telefon) and Kundenkarte (Rabattstufe, pre-set to the
default level on create, and Kartennummer, create only, with the camera button as on the EAN fields; empty means the number
is generated on save). A duplicate dialog "Möglicher Doppeleintrag" can appear on save, with "Trotzdem speichern" as
primary action; it never blocks. A deactivated customer's edit page shows the note "Deaktivierte Kunden können nicht
bearbeitet werden." with a link back and no fields.

## 3f. EAN list field (`EanListField`, in the form page)

- Label "EANs" (bold), then one row: input (`inputmode="numeric"`, placeholder "EAN eingeben oder scannen",
  flexible, at least 12 rem) and the outline button "Hinzufügen". Enter in the input adds the EAN and is
  prevented from submitting the form, so a scanner that ends with Enter works; the button adds the same way.
- Input rules, checked in this order: spaces and hyphens are removed and a 12-digit UPC-A gets a leading
  zero (`normalise`); then digits only, length 8, 12 or 13, GS1 check digit, not already in the list, at most
  20 EANs, at most one custom EAN. The first failure is shown at the field as a red `role="alert"` text, with
  `aria-invalid` and `aria-describedby` on the input. Any change of the list or of the typed text clears it.
- Focus: after a remove, focus returns to the input (also after removing the placeholder). After "Hinzufügen"
  or Enter focus stays where it was (the button or the input).
- Grouping: a `ul`, the main EAN first, then the others in the order they were added; a newly added EAN goes to the
  end. Each EAN is printed grouped as
  shown on the product (`formatForDisplay`): EAN-13 "4 006381 333931", EAN-8 "9638 5074", digits with
  `tabular-nums`. The custom EAN carries the neutral `Badge` "Eigene EAN".
- Main EAN (feature 006, the EAN printed on labels): the first EAN added to an empty list is main. With one EAN it
  carries the neutral `Badge` "Haupt-EAN" (same as "Eigene EAN"; both badges may be shown) and no radio button. With two
  or more, a radio group `fieldset` with the legend "Haupt-EAN (für Etiketten)" (visually hidden, the list is the
  visual group); each row has a native radio before the digits, accessible name "{ean} als Haupt-EAN". The checked row
  also shows the badge, so the state is never only the radio. Arrow keys move within the group. Removing the main EAN
  makes the first remaining EAN (the earliest added) main, and a muted `role="status"` text under the list reads
  "Neue Haupt-EAN: {ean}." until the list changes again. The generated placeholder is never selectable: it is listed
  last without a radio and reads "wird Haupt-EAN" while it is the only EAN.
- Remove: a `RowActionButton` with tone danger (trash icon, 44 × 44 px) labelled "EAN {ean} entfernen" with
  the digits, for every EAN.
- "Eigene EAN erzeugen" (outline, under the list) is disabled while a custom EAN is listed or pending, with the
  hint "Der Artikel hat bereits eine eigene EAN." referenced by `aria-describedby`. A click adds a placeholder
  item "Eigene EAN wird beim Speichern vergeben" (italic, muted) with its own remove button ("Platzhalter für
  die eigene EAN entfernen"). No number is made on the client; the server assigns it on save.
- Empty list (and no placeholder): "Keine EANs." in muted text.
- Server refusals for the EAN field are shown in the same place and stay until the list changes. A 409 for an
  EAN already carried by another article shows the article name as a link to its details, inside the sentence
  "Die EAN {ean} gehört bereits zum Artikel „{name}“.". The details page shows the same list
  (grouped, with the badge), or "Keine.".

## 3g. Active article count (vendor and category lists)

- "Aktive Artikel" is a numeric column, 8 rem, right-aligned, `tabular-nums`, with German grouping
  (`toLocaleString("de-DE")`, for example "12.345"). On the vendor list it sits between "Kalkulation" and
  "Aktionen"; on the category tree between "Konto" and "Aktionen".
- The count is the number of active articles only; deactivated articles are not counted. A parent category row
  shows the sum of its subcategories. The details pages show the same figure as the data item "Aktive Artikel".
- Below 768 px the cell is a card row with its label from `data-label`, as for every numeric cell (section 3).

## 3h. Movement editor (reference: `MovementEditorPage`, feature 005)

Used by the entry pages of the three movement types (`/start/lieferung`, `/start/umlagern`,
`/start/korrektur`) and by the editor of a draft (`/start/lagerbewegungen/:id`). It is a form page with its own
address (section 3e) and a line table with inputs (section 3f style). From top to bottom:

- **Header row**: one `h1` with the type ("Lieferung erfassen", "Umlagern", "Korrektur"), for a saved draft the
  movement name "{Typ} vom {dd.MM.yyyy}, {HH:mm}" (from the creation time; movements have no number) followed by a
  `Badge` (section 3): "Offen" (info) in the editor, "Abgeschlossen" (success) on the
  details page of a finalized movement, "Storniert" (danger) once its revert is finalized. A revert reads "Storno zu
  {Typ} vom {Datum}, {Uhrzeit}" and links back to the original movement. Below it the stamp line (created and last changed, as in
  section 3a). The type fields (vendor, locations, source, destination, reason) are the fields of section 3e
  (`DeliveryHeader`, `TransferHeader`, `CorrectionHeader`). The fixed reason of a revert is text, not a select.
  **Locked fields**: while the draft has lines the delivery's vendor, the transfer's Von and Nach and the correction's
  reason and location are disabled (like EK/VK in section 3e, `opacity: 0.5`) with a muted hint below the field, linked by
  `aria-describedby`: "Der Lieferant kann nicht geändert werden, solange Artikel erfasst sind." for the vendor, "Kann
  nicht geändert werden, solange Artikel erfasst sind." for the others; removing the last line unlocks them.
- **Lookup field** (`ArticleLookupField`): one search input labelled "Artikel suchen (EAN, Herstellerartikelnummer oder
  Name)", the button "Suchen" with the search icon. Enter starts the search. An exact EAN match is added at once;
  several text hits open the lookup preview (section 5); in a delivery a miss offers a new article (EAN-miss dialog or
  two create buttons, section 5), in transfers and corrections it reads "Kein Artikel gefunden.". After a miss the
  field keeps the focus.
- **Print buttons** (feature 006, `MovementLines`, deliveries in status draft only, `labels.print`): two
  `RowActionButton`s per line, tone info, between "Summe" and the remove action. "Etiketten drucken…" (icon `printer`,
  name "Etiketten drucken für „{name}“") opens the quantity dialog prefilled with the line total rounded up, at least 1.
  "Etiketten für Liefermenge drucken" (icon `printerStack`, name "{count} Etiketten für Liefermenge drucken für „{name}“",
  count = total rounded up) prints a whole total of 1 to 50 at once without a dialog; a decimal total or one above 50
  opens the quantity dialog instead. The total is the sum of the counts as currently typed, including unsaved input;
  an invalid count counts as 0. An empty or 0 total disables only the second button. While a direct print runs, both
  buttons of the line are disabled and the second reads "Etiketten werden gedruckt …". Its outcome goes to the status
  bar, errors prefixed "„{name}“: ", and counts and autosave are untouched. Without a main EAN both buttons are
  disabled, and the muted hint (0.875 rem) "Keine EAN – keine Etiketten möglich." shows under the article name
  (table) or in the card, linked by `aria-describedby` from both buttons. Transfers and corrections have no print
  buttons. On a phone the two buttons sit in the card's action row with the remove action.
- **Finalized delivery** (`MovementDetailsPage`, also after revert): the header actions hold "Alle Etiketten drucken"
  (secondary button, printer icon and text). It is disabled when no line has a main EAN, with the hint "Keine Artikel mit
  EAN.". There are no per-line print actions. It opens the bulk dialog (section 5). Transfers, corrections and discarded
  drafts have no print action.
- **Lines table** (`MovementLines`): one row per line. Columns: Artikel (name link, no number; a deleted article
  reads "Artikel gelöscht – bitte entfernen."), one count column per location (a delivery) or the source and
  destination counts (a transfer), Summe (quantity format, section 2), and the remove action (`RowActionButton`).
  A count is a `spinbutton` with `inputMode="decimal"`. Per-line messages sit under the line's cells: errors in red
  (`p` with the error colour), hints muted; the input refers to them with `aria-describedby`. A status line under
  the table reads "{lines} Artikel, Summe {total}".
- **Sticky action bar** (`position: sticky; bottom: 0` inside the scrolling `main`, section 3j): on the left the autosave status in a `role="status"`
  region with `data-status` ("Wird gespeichert …", "Gespeichert", or "Nicht gespeichert" with the button "Erneut
  versuchen"). On the right "Verwerfen" (danger button, red outline; drafts only) and "Abschließen" (primary button, opens the finalize
  summary). The bar is on the canvas colour with a 1 px top border and `--shadow-1`, runs edge to edge
  (it pulls itself out by `--page-padding`) and carries `data-sticky-bar`. On the phone the bar stacks full width. The status bar of section 4 sits above it: the editor sets
  `--status-bar-offset` to `4.5rem`.
- **"Abschließen" waits for a valid draft**: while the draft has a problem (a missing header field, no line, a
  zero or invalid count, an unconfirmed decimal, a transfer above the stock at the source, a correction below 0,
  an open server field error) the button is disabled: filled rust at `opacity: 0.5`, `cursor: not-allowed`, no
  hover. A muted hint (0.875 rem, `--color-text-muted`, not an alert) under the button names the first problem
  (for example "Bitte Lieferant wählen."); a server field error is said at its field, so the hint reads "Bitte die
  markierten Angaben prüfen.". The button refers to the hint with `aria-describedby`. The hint wraps inside the bar
  at 360 px; a focused count is kept above the bar with `scroll-margin-bottom`.

## 3j. Fixed header and sidebar (shell, reference: `AppShell`)

- From 768 px the shell fills the viewport: the header and the sidebar stay in place and only the `main` element
  scrolls (it is the scroll container, `overflow-y: auto`; the page itself does not scroll). The sidebar has its own
  scroll when its links do not fit.
- On phones (below 768 px) the header stays at the top and the burger menu works as before; the content scrolls
  under it.
- `main` has the padding `--page-padding` (`--space-4`, `--space-6` from 1440 px: at 1280 px the fixed columns of the article list leave the name 10 rem); its content is at most 96 rem
  wide and sits at the left (a page may be narrower). Sticky action bars pull themselves out by
  `--page-padding` to run edge to edge; they are on the canvas colour with a 1 px top border and
  `--shadow-1` and carry `data-sticky-bar` (section 1.3).
- The sidebar is on the sunken surface. Its current link is a pill: `--color-brand-bg` fill, rust text,
  weight 600, `--radius-md`; hover is the tint alone. The current header tab is rust, semibold, with a 3 px
  rust line below it; the phone menu marks the current entry with the tint and a 3 px rust bar on the left.
- The skip link is a primary button that is visible only while focused.
- Everything that refers to scrolling refers to this container: the sticky action bar of the editors
  (`position: sticky; bottom: 0` inside `main`), the `StatusBar` offset (section 4), focus scrolling
  (`scroll-margin-bottom` on count inputs, the table-top scroll on page changes, section 3d), and dialogs (native
  `<dialog>`, unaffected). No page scrolls horizontally (section 2).
- Tests: a long page keeps the header and the sidebar in view after scrolling at 1280 px; no horizontal scrolling at
  360 px.

## 3k. Collapsible section (`Collapsible`, `frontend/src/components/Collapsible.tsx`)

- A section that can be folded: the heading element keeps its level (`h2` on details pages) and contains one
  button that spans the heading text: a chevron icon (down when expanded, right when collapsed, as the tree
  toggles of 3b), the title, `aria-expanded` and `aria-controls` pointing at the panel's id. Button: 44 px high,
  no border, left-aligned, the standard focus ring; the heading keeps its size and weight.
- The panel (`role="region"` with `aria-labelledby` the heading) is hidden with `hidden` while collapsed, so
  its content is neither focusable nor read. Sections are collapsed on opening unless stated otherwise; the state is
  component state only, nothing is persisted.
- Content that needs a request (the article's "Lagerbewegungen") is loaded on the first expansion, with "Wird geladen …",
  an error with "Erneut versuchen" and the data kept when folded again.
- Used on the article details page for "Lagerbewegungen" (table: Datum, Art, Grund, Lagerort, Änderung with sign,
  link; 50 per request, "Weitere laden" as a text button below the table) and "Verlauf".

## 3l. Inventory capture (reference: `InventoryCapturePage`, feature 007)

Used by an open run at `/inventur/:id` (`frontend/src/sections/inventory/`). From top to bottom:

- **Header**: `InventoryRunHeader` as on the evaluation page (`BackLink`, the run name as `h1` with the status badge of
  section 3h, the tabs "Erfassung" and "Auswertung" as links with `aria-current="page"` on the current one, the admin
  action row).
- **Scan row**: `ScanField`, one text input labelled "EAN scannen oder eingeben" with the hint "Enter übernimmt."
  (`aria-describedby`), focused on load. Enter takes the value and clears the field at once; the field is never
  disabled, not even while scans are being saved. The camera button sits right of the input (section 3n).
- **Focus**: `useStickyFocus` returns the focus to the field after a save, a delete, the close of a dialog and after a
  click on empty space or text. It leaves alone a button, link or form control that the person moved to (Tab or click)
  and anything while a dialog is open.
- **Automatikmodus**: a checkbox "Automatikmodus" right of the field (bold label, 2.75 rem touch height), hint "Jeder
  Scan zählt 1 Stück. Umschalten mit Alt+A.". The state is kept per device (`useAutoMode`); Alt+A toggles it.
- **Queue**: scans are posted one at a time in input order (`useScanQueue`). While requests are pending a muted
  polite line reads "{n} Scan wird gespeichert …" or "{n} Scans werden gespeichert …"; it is empty otherwise and keeps
  its height, so the layout does not jump.
- **Feedback** (section 4): every scan answers with one status bar message and one tone. Automatikmodus: success
  "„{Artikel}“ +1" (for a deactivated article "„{Artikel}“ +1 (deaktiviert)"); errors "Kein Artikel mit der EAN {ean}
  gefunden." or "{input} ist keine gültige EAN."; a stale entry (412) is a warning. The tone (`feedbackTones.ts`) is
  a short high sine for a success and two low square pulses for an error; without Web Audio it is silent and the
  status bar text is the feedback. Sound is never the only cue.
- **Manual mode** (Automatikmodus off): Enter looks the input up. A found article opens the count dialog (section 5);
  anything else plays the error tone and opens the no-match dialog.
- **Entries table** (`EntryTable`, heading "Erfasste Artikel"): the count line "{n} Einträge" (the focus target after a
  page change), newest first, 25 per page with the pagination of section 3d. Columns: **Artikel** (name link to the
  article, the "Deaktiviert" badge where it applies, and the `Badge` "Neu" (tone accent) for 2 s after a scan: rust outline and
  semibold text, so it is not colour alone), **EAN** (the first EAN, see "EAN cell" below), **Lieferant**, **EK netto** (right, euro), **Bewertung** (right, euro,
  with the pill "angepasst" at the left of the cell when the entry keeps its own valuation, see "Amount cell" below), **Anzahl** (right, quantity) and,
  on an open run only, **Aktionen**: pencil "Eintrag {Artikel} bearbeiten" (`RowActionButton`, blue; the count dialog
  with the values) and bin "Eintrag {Artikel} löschen" (red; a `ConfirmDialog` "Eintrag „{Artikel}“ ({Anzahl})
  löschen?").
- **Amount cell** (`amountCell` in `ListTable.module.css`): a numeric cell that carries a label next to its amount shows the
  label as a pill (a neutral `Badge`, section 3) at the LEFT edge of the
  cell and the amount right-aligned (`tabular-nums`, no wrapping), so all amounts of the column end on the same right edge,
  with and without a pill. The pill is real text. Below 768 px (cards) the pill and amount follow the card label.
- **EAN cell** (`EanCell`, both inventory tables, 9.5 rem on desktop): the first EAN of the article (`tabular-nums`, no
  wrapping); when the article has more, a muted "+{n}" follows and the cell's `title` lists all of them; without EAN "–".
- **Closed or booked run**: no scan row, no checkbox and no action column. A bold note "Die Inventur ist geschlossen."
  or "Die Inventur ist ausgebucht." sits under the header; the entries table stays.
- **Errors**: a failed load of the entries shows the list error block with "Erneut versuchen" (section 3d); a run that
  no longer exists or is not open shows "Diese Inventur ist nicht geöffnet." with the link "Zur Inventur-Übersicht".

## 3m. Evaluation table (reference: `InventoryEvaluationPage`, feature 007)

The evaluation page `/inventur/:id/auswertung` (`InventoryEvaluationPage`, `EvaluationFilters`, `evaluationQuery.ts`).
From top to bottom:

- **Summary**: a labelled group (`role="group"`, "Zusammenfassung") of four figures, each a label above its value:
  "Artikel", "Gezählter Wert", "Bestandswert" and "Wert der Differenzen". A value reads "angezeigt / gesamt" (one value
  when both are equal). Money uses the euro format; the difference value carries a true minus (U+2212) or a plus sign.
- **View switch** (`SegmentedControl`, `components/SegmentedControl.tsx`): a `radiogroup` with the caption "Anzeige" above
  three segments: **Alle anzeigen**, **Nur Differenzen anzeigen**, **Nur Fehlende anzeigen**. Roving tabindex: Tab enters
  on the checked segment and leaves the group; the arrow keys move and select with wrap-around; Home and End go to the
  ends. The checked segment has a heavier weight, a filled background and an underline, never colour alone. The choice
  is written to the address (`view`).
- **Filters** (the toolbar of section 3d): on tablet and desktop a filter row in the table header with one cell per
  column: Artikel (text), Lieferant (select), Wert (select "Alle", "Bewertung", "EK netto") and one range field each for
  Bestand, Gezählt and Differenz (the range filter of section 3d: the range is shown in the field, a click opens a von/bis popover),
  each with its sort button (section 3o; widths on desktop: Wert 9.5 rem, the three quantity columns 9 rem, EAN 9.5 rem, Artikel and
  Lieferant share the rest). On phones the same controls sit in the disclosure button
  "Filter" (`aria-expanded` and `aria-controls`; the button names the number of active filters). Text and range fields
  are written to the address after a short debounce; unusable text counts as not set. "Filter zurücksetzen" appears
  while a filter, a page after the first or a view other than "Alle anzeigen" is set.
- **Count line** (`role="status"`, the focus target after a page change): "{n} von {total} Artikeln", followed by
  "Seite x von y" when there are several pages.
- **Table**, 50 per page with the pagination of section 3d. Columns: **Artikel** (name link, manufacturer number muted
  below it, the "Deaktiviert" badge), **EAN** (section 3l, "EAN cell"), **Lieferant** (Artikel and Lieferant share the free width;
  the other columns are fixed on desktop; there is no Kalkulation column, the vendor's factor is shown in the count dialog), **Wert** (right, euro, the unit value, with the
  basis pill "Bewertung" or "EK netto" at the left of the cell), **Bestand**, **Gezählt** and **Differenz** (right; negative stock with a
  true minus; the difference signed: "+2", "−5", "0"). Each cell carries its column name as `data-label` for the card
  layout below 768 px; on phones the filter row becomes the disclosure.
- **Valuation groups**: an article counted at two or more valuations (an "angepasst" entry next to the default, or
  different adjusted values) is one group of rows in the same `tbody`. The article row keeps Artikel, EAN, Lieferant,
  Kalkulation, Bestand and Differenz; its Wert cell stays empty and its Gezählt cell is the sum of the counts of all
  valuations in semibold (no sum row). One sub-row per valuation follows (muted
  text, plain background, the first cell indented 1.5 rem with a 3 px border-colour line on the left): the Wert cell
  with the pill "angepasst" or the basis pill and the amount, and Gezählt. The last sub-row carries the bottom line
  of the group. The first cell of each sub-row carries visually hidden text ("{Artikel}, Bewertung {n} von {m}"). An
  article with a single adjusted valuation stays one row with the pill "angepasst" and that value. On phones the group
  is one card; the sub-rows are compact indented lines.
- **Booked runs**: the three quantity columns are named **Bestand alt**, **Bestand neu** and **Korrektur**; the same
  names are the card labels.
- **Admin actions**: in the run header. An open run offers "Inventur schließen" (rust, section 5). A closed run offers
  "Wieder öffnen" (green). "Differenzen ausbuchen" is an outline rust button like the other two; it opens the booking dialog of section 5.
  A booked run shows the link "Zur Korrektur vom {Datum}" instead.

## 3n. Camera scanner (reference: `frontend/src/components/camera/`, feature 007)

Used by every EAN field: the EAN field of the inventory capture page, the lookup field of the movement editors
(`ArticleLookupField`, section 3h), the EAN list field of the article form (section 3f; a code is added like "Hinzufügen"),
the EAN field of the extended search and the search field of the article list (a code fills the field, the search is
not started). Research R17 applies: the camera images stay in the browser and never reach the API.

- **Button** (`CameraScanButton`): an icon button "Mit Kamera scannen" with the camera icon (section 6), right of the
  field, a neutral outline button (surface, `--color-border-control`, text colour icon, `--radius-md`, hover
  `--color-row-alt`), as high and wide as the field (`--control-height`), with `aria-label` and `title`. It renders nothing unless the page is a secure context, `getUserMedia` exists and the device lists a
  video input; the check runs once on mount.
- **Full-screen view** (`CameraScanDialog`): a full-screen layer with `role="dialog"` and `aria-modal="true"`. It is not
  a native `<dialog>`, because the live image fills the whole page (the one exception to section 5); it has the same
  focus wrap and Escape handling. Title "Kamera-Scanner" (`h2`), a bar with the buttons **Licht** (secondary button, toggle with
  `aria-pressed`, filled accent while on, sun icon; only where the camera has a torch) and **Kamera schließen** (close icon). The live image
  (`playsInline`, `muted`, hidden from assistive technology) fills the stage; a centred frame with a 3 px white
  border marks the area, and the page is dimmed around it with the text colour at 0.45 alpha. The footer carries the
  hint "Barcode in den Rahmen halten." and a polite live region "Erkannt: {digits}". The frame shows the owner's outcome for
  1,5 s after each recognition: `--color-success` when the article was found or counted, `--color-danger` when the code
  is unknown or refused, a faint white tint while a queued scan waits for its answer (`onCode` may return a boolean or a
  promise of one; nothing counts as found). Only the newest code's outcome is shown.
- **Messages**: "Kein Kamerazugriff. Bitte den Zugriff in den Browsereinstellungen erlauben." (refused permission) and
  "Die Kamera konnte nicht gestartet werden." (no device or in use by another app) as `role="alert"` in red; while the
  recogniser loads "Der Kamera-Scanner wird geladen …".
- **Recognition**: EAN-13, EAN-8 and UPC-A. The browser's `BarcodeDetector` is used where it supports them; otherwise a
  ponyfill that loads only when the camera opens (`loadDetector.ts`). Frames go through `requestAnimationFrame`, with at
  most one detection per 100 ms.
- **Modes** (`CameraScanMode`): `once` closes at the first code (movement lookup). `session` closes at the first code
  and the owner reopens it after its follow-up dialog saved (capture page with Automatikmodus off; the session lasts
  until the camera is closed by hand or a dialog is cancelled). `continuous` stays open from code to code (capture page
  with Automatikmodus on). In `continuous` mode the same code is accepted again only after it has left the view or
  1,5 s have passed.
- **Status bar above the camera**: the `StatusBar` is raised above the dialog (`--z-toast` 50 over `--z-overlay` 40, section 4), so the
  message and tone of each scan stay visible while the camera is open.
- **Closing**: the camera stream stops on close, on unmount and when the page is hidden (`visibilitychange`). The
  owner moves the focus back: the capture page returns it to the scan field (section 3l), the lookup field returns
  it to its input.
- **Motion**: the frame's colour transition is removed under `prefers-reduced-motion`.

## 3o. Sort button (`SortButton`, `frontend/src/components/SortButton.tsx`, feature 008)

- **Where.** Every column that has a filter control in the article list and in the inventory evaluation has a sort button on the
  same line as its control, directly after it, never above or below. In a table's filter row the control and the button share a
  flex row (`FilterControls`, optional `sort` prop; the control takes the remaining width). A range filter is one field
  (section 3d, "Range filter") and has one button; the evaluation's ranges (Bestand, Gezählt, Differenz) are range filters too. In the stacked phone layout the label stays above and the button sits beside the control. The movement
  list, the admin lists, the run list, the run entries and the advanced search have no sort button.
- **Look.** Icon-only neutral outline button (surface, 1 px `--color-border-control`, `--radius-md`, muted icon, hover `--color-row-alt`); the sorted column is rust (border,
  icon, `--color-brand-bg` fill). Shapes: up-down arrows (not sorted), arrow up (ascending), arrow down (descending); the state is
  never shown by colour alone.
- **Size.** 32 x 32 px (2 rem, 20 px icon, `--radius-md`) in the filter row of a table, 44 x 44 px (24 px icon) in the stacked
  layout. The 32 px is a deviation from the 44 px rule of section 2: the table has about 62 rem at 1280 px and every filter column
  also holds its control; 32 px is above the 24 px minimum of WCAG 2.2 (2.5.8). Do not use it outside a table's filter row.
- **Behaviour.** One activation sorts ascending, the next descending, the next removes the sort (the list's default order); another
  column's button starts ascending and replaces the sort (one column at a time). The sort applies to the whole result, goes to page 1
  and is kept by changes of filters, the view and "Filter zurücksetzen". It lives in the address (`sort`, `dir`).
- **Names.** `aria-label` and `title` name the next action: "Nach {Spalte} aufsteigend sortieren" (off), "Nach {Spalte} absteigend
  sortieren" (ascending), "Sortierung nach {Spalte} aufheben" (descending). {Spalte} is the column header ("Bestand alt",
  "Bestand neu", "Korrektur" in a booked evaluation). The `<th>` of the sorted column has `aria-sort="ascending"` or `"descending"`.
  After the list has reloaded a visually hidden `role="status"` says "Sortiert nach {Spalte}, aufsteigend." / "…, absteigend." /
  "Sortierung aufgehoben." (`useSortAnnouncement`).

**Customer sort** (feature 015): the customer list shows the sort button of this section on every column, with the same
three states and names, but the sort lives in memory like the filters (section 3d), not in the address: the one
deviation from the address rule of this section.

## 3p. Kassa (reference: `SalePage`, feature 010)

The sales screens (`frontend/src/sections/pos/`) are used on a touch device at the counter, so targets are larger than
the 44 px of section 2. The pages and the Kassa dialogs set `data-density="touch"` on their root
(`SalePage`, `RegisterSelectionPage`, `RegisterOverviewPage`, `DayClosingPage`, `DayClosingsPage`,
`TransactionDetailsPage`, and the number pad, the discount dialog and the cash movement dialog on their
`<dialog>`), so `--control-height` is `--control-lg` (56 px) inside them; the modules read the token and never
hard-code the size. Everything else of this document applies: tokens, `--radius-md` for text buttons, focus ring,
the status bar (section 4), `ConfirmDialog` (section 5) and the German texts (section 7). Where a Kassa screen differs, it is
named here.

**Opening and switching the register.** `/kassa` opens the register used last on this browser (`lastRegister.ts`) at
once, with the loading state meanwhile and the history entry replaced (Back does not return to the selection): the
sale screen, or the closing screen while its earlier day has no closing. Only an active remembered register opens;
otherwise, and when a message is handed over after a day closing, the selection shows. Every register screen
(sale, closing, closings list, transaction details) starts with `RegisterBar`: the register icon and name in the
title style (the `h1` on the sale screen, a line above the title elsewhere) and the link "Kasse wechseln" (44 px,
brand colour, underlined), which goes to `/kassa` with the router state `{ chooseRegister: true }` so that the
selection shows. "Kasse wechseln" lives only in `RegisterBar` (top right); the register sidebar has no such entry, and the
main navigation entry "Kassa" does not pass the state.

- **Targets.** Primary targets (scan field, "Bezahlen", "Verkauf abschließen", "Zurück", quantity −/+ and count buttons,
  "Rabatt", quick selects, number pad keys, the "Kassa öffnen" button) are `--control-height` high, so 56 px on a
  touch page. The line remove button (an icon button of `--control-md`) and inline text actions are at least 44 px
  (2.75 rem). Gaps between targets are 8 px (0.5 rem).
- **Figures.** The total, the amount due and the change of the payment step are `--text-3xl` (2.5 rem), semibold,
  `tabular-nums`; the change in the sticky bar is `--text-xl`. Amounts use `formatEuro`.
- **Layout.** From 1024 px two columns: the basket on the left (2fr), the actions (totals, "Bezahlen", "Verkauf verwerfen") on
  the right (1fr). In the side panel "Bezahlen" and "Verkauf verwerfen" are stacked, both full width; "Rabatt auf Verkauf" is full width below them; "Einlage" and "Entnahme" sit side by side below that (issue #118). Below 1024 px the columns are stacked and the actions form a sticky action bar
  (`position: sticky; bottom: 0` inside the scrolling `main`, section 3j, full width through a negative margin of `--page-padding`, safe-area
  padding, top border, `--shadow-1`, `--color-bg`, `data-sticky-bar` while stacked), exactly like the one of the movement editor (section 3h); the page sets
  `--status-bar-offset` so the status bar sits above it. The layout follows a media query, not the user agent.
- **Buttons.** Text buttons are secondary buttons of `Button.module.css` (rust outline, `--radius-md`); the one primary
  action of a screen ("Bezahlen", "Verkauf abschließen", "Kassa öffnen") is a primary button. "Verkauf verwerfen" and the
  line remove button are danger buttons, red outline (they delete data; section 1.2). A disabled button is dimmed with `opacity: 0.5` and `cursor: not-allowed`, as on the other pages;
  there is no separate grey fill. A toggle (quick select, "Tastatur") uses `aria-pressed` and the `--color-brand-bg` fill plus
  semibold text, never colour alone.
- **Dialogs.** Confirmations (discard the basket, leave the page with lines, a refused sale) are `ConfirmDialog`
  (`alertdialog`, section 5): "Verkauf verwerfen?" is danger tone, a refusal ("Verkauf nicht möglich") is neutral with the
  text of the refusal and the confirm button "Schließen". The search is the shared `ArticleSearchDialog`. The Kassa dialogs
  of its own are the number pad, the Kommissionsware dialog and the price dialog (below). The number pad is a keypad, which
  no existing dialog is; the discount and cash movement dialogs are form dialogs on the touch density.
- **Number pad** (`NumberPad`, `frontend/src/components/NumberPad.tsx`, research R11): a native `<dialog>` like the others
  (backdrop, focus trap, Esc, focus returns to the opener) but 20 rem wide on the surface with the title, the value in `--text-2xl` tabular figures
  (right-aligned `<output>`), a 3 x 4 grid of keys (secondary buttons, `--control-height`) (7 8 9, 4 5 6, 1 2 3, "," 0 backspace), "−" (only where negative values
  make sense, for example the count of a return) and a full-width "OK" (filled rust, focused on open). A hardware keyboard
  types into the same value (a point becomes the comma). OK and Esc close the pad and apply the value. A validation message
  (`error`, for example "Der Rabatt darf den Betrag der Position nicht übersteigen.") is shown in red in a `role="alert"`
  under the value and `aria-describedby` points at it; the pad stays open, typing clears the message, and a second Esc or OK
  without a change dismisses the pad without applying the value.
- **Kommissionsware dialog** (`CommissionDialog`, feature 017, FR-021 to FR-024, FR-026): opened by the tool button
  "Kommissionsware" (`TagIcon`) beside the scan field. A dialog of the touch density, at most 36 rem wide, mounted anew on
  each opening so that the list is read again (`GET /api/pos/commission-articles`). It shows a loading state, an error with
  retry (network or unexpected, with the trace id), the empty text "Es ist noch keine Kommissionsware eingerichtet." or the
  tiles: one per subcategory with at least one active article, sorted by name. A tile is a button of at least 6 rem height
  and 10 rem width with the name in semibold and "{n} Artikel" in muted text. Once a tile is chosen, the heading is its name,
  a secondary button "Zurück zur Auswahl" with an arrow stands above the list, and each row shows name, price ("freier
  Preis" when none, `formatSellingPrice`) and an accent row action with the plus icon, labelled "„{Name}“ hinzufügen". The
  focus moves to the back button when a tile opens and back to that tile when the back button is used. A plus icon adds the
  article with count 1; the dialog closes and the scan field gets the focus. "Abbrechen" and Escape close it and add nothing; the focus returns to the scan field.
- **Price dialog** (`PriceDialog`, feature 017, FR-027, FR-028, FR-030): a form dialog of the touch density titled "Preis
  eingeben", with the article name as text and the field "Preis (brutto)" as its only input, which has the focus on opening
  (`useDialogShell`); the text is selected on focus. It opens for a commission article without a stored price (plus icon,
  scan or search) and for the unit price button of a basket line with an entered price, where the field starts with the
  current price and a new value applies to that line only. "Übernehmen" checks the entry: empty → "Bitte einen Preis eingeben.";
  not a price from 0,01 € to 99.999,99 € with at most two decimals (comma or point) → "Der Preis muss zwischen 0,01 € und
  99.999,99 € liegen und darf höchstens zwei Nachkommastellen haben."; for a line whose euro discount would exceed the new
  amount → "Der Preis ist niedriger als der Rabatt dieser Zeile. Bitte zuerst den Rabatt ändern." The message stands below the
  field in red as `role="alert"`; the field gets `aria-invalid` and `aria-describedby`, and is focused with its text selected,
  so that the next keys (for example a scanner's digits) replace the value. Typing clears the message. A valid price adds the
  article at count 1 (the same article at the same price raises the line) and closes both dialogs, or changes the line and
  all totals follow. "Abbrechen" adds nothing: after a plus icon the list shows again with the focus on that icon; after a
  scan or search the scan field gets the focus.
- **Scan field.** Always present while the register can sell (a read-only banner replaces it otherwise), labelled "Barcode
  scannen oder Artikel suchen", 56 px high, focused on open and again after every action (adding, removing, closing a pad
  or dialog, returning from the payment step). On a coarse pointer (`(pointer: coarse)`) it has `inputmode="none"` so the
  on-screen keyboard stays away; the toggle "Tastatur" (`aria-pressed`) switches it to `inputmode="text"`. Enter submits;
  "Erweiterte Suche" and, since feature 017, "Kommissionsware" (`TagIcon`) are buttons beside it, next to "Kunde suchen" while no customer is linked. Scan results are reported in the status bar, with an announcement in a visually
  hidden `aria-live` region for an added article.
- **Register tiles** (`RegisterSelectionPage`): buttons in a grid of `repeat(auto-fill, minmax(16rem, 1fr))` (one column on
  the phone), on the surface with a 1 px `--color-border`, `--radius-lg`, at least 10 rem high (larger than the 7.5 rem of the admin tiles because the tile
  is a touch button holding four lines: name in Fraunces, location, balance, status). The status is text plus icon (open, closed,
  closing missing), never colour alone; "Tagesabschluss für {Datum} fehlt" is amber text. The preselected tile (the last used one)
  has a 2 px rust border and the tint, `aria-pressed="true"` and the focus; a tap selects, a double tap opens, "Kassa öffnen"
  opens the selection.
- **Basket line** (`BasketLines`): zebra rows. Line one holds the name (semibold) with the muted "{Anzahl} × {Preis}" and,
  for a return (negative count), the tag "Rücknahme" (an outline pill of the same shape as a neutral badge, drawn by `BasketLines`, not a `Badge`); on
  the right the amounts, right-aligned and tabular: with a line discount the line amount struck through in muted text, the
  discount in red with a true minus ("−1,00 €"), then the line total in semibold. Line two holds the controls: "−", the
  count (opens the number pad), "+", "Rabatt" (opens the pad for euros) and the remove button with the trash icon. A line
  that was just added or raised is tinted `--color-success-bg` for 1.5 s (no motion, so reduced motion needs nothing extra).
  A line with an entered price (a commission article without a stored price, feature 017) shows its unit price as a text
  button "Preis ändern: {Preis}" (`BasketLines`) that opens the price dialog with the current price; other lines show the
  price as plain text.
- **Payment step.** Heading, amount due (2.5 rem), segmented control "Zahlungsart" (only "Bar"), the button "Gegeben"
  (opens the pad), the quick selects ("Passend" and the next bills, at most five) and the change (2.5 rem, `aria-live`). The
  amount handed over is optional: without it the sale is finalized directly and no change is shown; only an entered amount
  below the total shows the red `role="status"` text and disables "Verkauf abschließen". After the sale the basket is empty,
  the status bar reports the sale and the change stays visible in the action area until the next scan.
- **Day screen** (`DayClosingPage`, feature 014, replaces the overview): first the review (day status, the calculation
  `DayCalculation` "Umsatz brutto (n) − Stornos (n) − Kartenzahlungen (n) = Barumsatz; + Anfangsbestand + Einlagen (n)
  − Entnahmen (n) = Soll-Kassastand", which is the only place of the balance, then "Tag abschließen") with the
  collapsible sections "Umsatz nach Steuersatz", "Belege", "Kartenzahlungen", "Einlagen" and "Entnahmen" in this order
  (`Collapsible`, section 3k, collapsed on opening; the booking headings name count and total: "Einlagen (2) · 30,00 €").
  "Belege" shows each receipt's total (cash and card), Rücknahmen and Rabatte, with a footer row "Summe des Tages" (the
  sums of the whole day, not of the page); "Tag abschließen" (primary)
  leads to the count step with "Zurück zur Übersicht", the target, "Gesamtbetrag" | "Nach Stückelung", the difference and
  the final "Tag abschließen". A closed day shows the review and the closing record without a count step.
  - **Verrechnung (ohne USt)** (feature 017, FR-042, FR-043): on a day with lines on a Verrechnungskonto, the calculation
    has the row "Verrechnung (ohne USt)" after the cancellations, with its signed amount (`DayCalculation`; only on such a
    day). It is part of the Barumsatz, not of the turnover. The tax table "Umsatz nach Steuersatz" ends with the row
    `ClearingTaxRow` (gross amount, "–" for net and tax; the rates above stay the turnover). The footer "Summe des Tages" of
    "Belege" adds these amounts to its amount column; it has no row of its own. The transaction details show the same row in
    their tax table, and a line on a Verrechnungskonto reads "ohne USt" instead of a rate.
  - **Print buttons in the rows** (feature 012, T109): the receipts table and the tables of "Einlagen" and "Entnahmen" end
    with a column whose header "Aktionen" is visually hidden. Its cell holds `ReceiptPrintButton`, a quiet 44 px icon button
    (`RowActionButton`, info tone, section 3): `PrinterIcon` with the name and tooltip "Beleg {Nr} drucken" while no original
    was printed, `PrinterStackIcon` with "Belegkopie {Nr} drucken" after one. No text button in the rows. The print follows
    `useReceiptPrint` (outcome in the status bar, the register's Bondrucker named in the error text) and works for today and
    earlier days; a finished print reads the day again, so the icon changes.
  - **Count step: "Tagesbericht drucken"**: a checkbox (24 px box, 44 px row) with its hint "Druckt die Zahlen des Tages und die
    gezählten Scheine und Münzen auf den Bondrucker." above the final button, in the sticky bar, off on every visit. A
    register without Bondrucker has it disabled, the hint reads "Der Kassa ist kein Bondrucker zugeordnet."; the hint is
    linked by `aria-describedby`. The closing sends `printReport` (only when ticked) and, counted "Nach Stückelung", the
    non-zero `denominations` (`value` in euros, `count`). "Tagesbericht gedruckt." joins the closing text on the selection page;
    a report that was not printed keeps the person on the closed day with the error status "Tag … abgeschlossen. Der
    Tagesbericht wurde nicht gedruckt: {Grund}." and the text action "Tagesbericht drucken" (`dayReportStatusMessage`).
  - **Closed day**: the outline button "Tagesbericht drucken" (`printDayReport`) above "Tag wieder öffnen"; its outcome is
    the same status message.
- **Denomination dialog** (`DenominationDialog`, feature 014): "Nach Stückelung" opens the grid in a modal `<dialog>` so the
  page does not scroll; the first count field has the focus; Tab and Shift+Tab visit the count fields only (the "−" and "+"
  steps have `tabindex="-1"`, a named deviation from section 8's "every control is reachable": they stay operable by pointer
  and touch); Enter moves to the next count field and closes the dialog in the last; Esc and "Fertig" close it and keep the
  counts; focus returns to the opener. The running total and "Fertig" sit in a sticky footer. The page shows the counted
  total and "Stückelung ändern" / "Stückelung zählen".
  **Two columns**: from 58 rem the notes (500 € to 5 €) are the left column and the coins (2 € to 1 Cent) the right one, so all
  15 rows fit without scrolling at the touch size; below 58 rem they are one continuous list (the phone layout stays).
- **Denomination grid** (`DenominationCount`, the cash count of the closing screens): one
  row per note and coin (500 € to 0,02 €), the denomination as label, a count field at `--control-height`
  (`inputmode="numeric"`, `none` on a coarse pointer, where the field opens the pad) with "−" and "+" steps, and the row total
  right-aligned in tabular figures; the sum of the counted cash sits in the sticky bar next to the target amount and the difference.

- **Receipts (feature 012, `useReceiptPrint`, `ReceiptOutcome`, `ReceiptBlock`).** The server prints the receipt of a sale
  by itself; the browser only follows it and never starts an automatic print.
  - **Outcome in the status bar** (section 4). After "Verkauf abschließen" the success text reads "Verkauf {Nr} über {Summe}
    abgeschlossen. Beleg wird gedruckt …" while the hook polls `getReceiptPrint` every 500 ms for at most 25 s. The line
    then becomes "Beleg {Belegnummer} gedruckt." (success), "Ausfallbeleg und Zweitschrift gedruckt. Bitte die Zweitschrift
    aufbewahren." (warning, stays until dismissed) or an error that stays until dismissed: "Der Beleg wurde nicht gedruckt:
    Bondrucker „{Name}“ ist {Status}." / "… Drucker ist nicht bereit." / "… kein Papier.", "Der Beleg wurde nicht gedruckt." for an
    expired print and "Unklar, ob der Beleg gedruckt wurde. Bitte am Drucker prüfen." (also after 25 s without an outcome).
    An error carries the text action "Beleg drucken" (underlined link style, 44 px, inside the message), which starts a print
    with a new id and follows it the same way. The success-toned "Beleg wird gedruckt …" leaves the bar after the usual 6 s
    while the print is still followed; its outcome appears when it is known. The basket is already empty and the outcome
    never blocks the next sale.
  - **Deposit and withdrawal** print nothing by themselves: the success message ("Einlage {Nr} über {Betrag} gespeichert.")
    carries the action "Beleg drucken" when the movement has a fiscal receipt.
  - **"Belege nicht gedruckt: {n}"** (today's sales and cancellations without a printed original): a warning line with
    `AlertTriangleIcon` and the text as a link to the review's "Belege" (`/kassa/{id}/tagesabschluss#belege`, the section opens
    for that hash). It sits under the register name on the sales screen and, on the register tile, directly below the tile
    button (a link cannot sit inside the button). The count is read again after a sale and after a print ended.
  - **Printer not ready (FR-022a).** On the payment step a warning block (amber border and tint, icon and text, never colour
    alone) "Bondrucker nicht bereit – der Beleg kann nicht gedruckt werden." sits above the button row, so above "Verkauf
    abschließen" and above "Kartenzahlung starten"; both buttons stay enabled.
  - **Tile status lines** after the day status, most important first, each with the warning icon in amber text: "Nicht
    fiskalisiert", "Sicherheitseinrichtung ausgefallen seit {HH:mm}", "Bondrucker nicht bereit" (only for a register in operation).
  - **Block "Beleg"** on the transaction details (after the payment block, only for a transaction with fiscal data): the
    record block pattern with Belegnummer, Kassen-ID, Signatur ("Signiert", "Nachsigniert am …", "Sicherheitseinrichtung
    ausgefallen", "Signatur ausstehend", with "Als Ausfallbeleg gedruckt") and Druck ("Gedruckt" / "Nicht gedruckt" / "Unklar" with
    "{n} Kopien"). The action is the primary button "Beleg drucken" while no original was printed, otherwise the outline
    button "Belegkopie drucken", both with `PrinterIcon`; the outcome shows in the status bar. "Beleg anzeigen" is a
    `Collapsible` (section 3k, h3, collapsed) that loads the PNG on first opening (`getReceiptImage`, 576 px wide, at most
    100 % of the width) with the alt text "Beleg {Belegnummer}". The card part of the payment block gains "Kartendaten" with
    "{Marke} •••• {letzte 4}" (brand capitalised, a missing part leaves the other).

### 3p-cash. Cash actions and outage (feature 012, T085, T094)

- **Guard**: "Einlage", "Entnahme" and "Nullbeleg" are disabled while the basket has lines or a card payment runs. Their
  hint "Zuerst den Verkauf abschließen oder verwerfen." sits under them, linked by `aria-describedby`.
- **Nullbeleg dialog** (`NullReceiptDialog`): a confirm (section 5, accent tone) with the id made when it opens, reused by
  a retry. A refusal or a failed request keeps it open with its text. Success closes it and follows the print; the print ends with "Nullbeleg {Nr} gedruckt." (`useReceiptPrint` `successText`, a
  per-follow text that replaces "Beleg {Nr} gedruckt." once the print is sent).
- **Scan pause**: a scan adds nothing and looks nothing up while a cash, null, Kommissionsware or price dialog is open (`useScan` `paused`).
- **Outage banner** (`OutageBanner`): a `role="status"` warning above the basket with "Sicherheitseinrichtung
  ausgefallen seit {HH:mm}. Belege werden als Ausfallbelege gedruckt.". A failed device adds "Nullbeleg erstellen
  (Ausfall beenden)"; an unreachable fiskaltrust cloud cashbox adds the note on automatic re-signing.
- **Not fiscalized**: a register with `notFiscalized` shows the blocking alert instead of the scan field, and sells nothing.

## 3q. Drucker (reference: `VendorDetailsPage` for the admin pages, feature 011)

The printers of feature 011 (code under `frontend/src/sections/printers/`, planned by the feature's tasks): the admin list and details page at `/admin/drucker`
and `/admin/drucker/:id` (`printers.manage`), the read-only printer page at `/drucker/:id` (`printers.view`), the queue
and its clear dialog, the card on the start page and the certificate dialogs. The texts and their binding wording are in
`specs/011-printer-selection/contracts/ui-routes.md`; all of them are in `de.ts` (`printers.*`).

- **Status badges and texts.** Status is always text; the badge colour only repeats it (section 1.2, `Badge`): `ready` "Bereit"
  (success), `paused` "Pausiert" (warning), `noLabels` "Keine Etiketten" (warning; a Bondrucker reads "Kein Papier", feature 012), `error` "Fehler – {statusMessage}"
  (danger), `switchedOff` "Ausgeschaltet" (danger), `notConnected` "Nicht verbunden" (neutral), `notSetUp`
  "Noch nicht eingerichtet" (neutral). The default printer carries a text badge "Standarddrucker" (neutral). The certificate
  expiry is a warning line within 30 days ("Zertifikat läuft am {dd.MM.yyyy} ab.") and a danger line when expired
  (section 4 for the wording of the feedback).
- **List.** The vendor list pattern (section 3): Name (link), Modell, Typ, Status (badge and text), Standard; sorted by name;
  phone cards with the same fields. The toolbar holds the primary "Drucker anlegen"; the empty state is one line of text
  with the same button. The list polls every 15 s while visible.
- **Create and rename dialog.** `ConfirmDialog`-style dialog (section 5) with "Name" (text field, max. 60) and "Modell"
  (`SearchableSelect`, one option; disabled when renaming, with the hint "Das Modell kann nicht geändert werden."), and the
  read-only line "Typ: Etikettendrucker". A duplicate name is an error at the field, not a toast.
- **Details page.** The section 3a pattern: header with the name, the badges and the actions; groups in this order:
  Status (status text, "Zuletzt gemeldet", refused-attempt warning), Warteschlange, Einrichtung, Verlauf (section 5a).
  A disabled action (the default printer with other printers present, the last printer for "Löschen") shows its reason as
  muted text next to it, not only as a tooltip. The page polls every 5 s while visible.
- **Printer page (read-only).** The same header and the groups Status (without refused attempts) and Warteschlange. No
  setup, history or setup actions; Admins get the link "Verwalten" to the admin page. Polls every 5 s while visible.
- **Queue table and clear dialog.** A plain table (section 3d table styles, rows without actions): "Übergeben um" (time;
  date when not today), "Etiketten", "Zustand" as text ("Wartet", "Druckt", "Fehler"). More jobs than shown: the line
  "und {n} weitere Aufträge" under the table. Empty and unavailable states use `ViewState` (section 3, 3a). "Warteschlange
  leeren" is a secondary button with the danger tone; its confirm dialog is a `ConfirmDialog` (section 5) with the
  confirm button "Leeren" in the danger tone and "Abbrechen". Results go to the status bar (section 4).
- **Start page card.** At the bottom of `/start`, after the tiles (section 3c): a card on the sunken surface
  (`--radius-lg`, no shadow), one row per printer with name, type (muted), "Standarddrucker" badge and status badge; each row is a link
  to `/drucker/:id`. Hidden for roles without `printers.view`. Polls every 15 s while visible.
- **Install command box.** Monospace (`ui-monospace, SFMono-Regular, Menlo, monospace`; the tokens have no mono family), read-only, on the sunken surface with a 1 px control border and a
  "Kopieren" button next to it (secondary). Copying writes the command to the clipboard and confirms in the status bar
  ("Befehl kopiert."). The text is selectable; it never wraps inside a word (scroll horizontally on phones).
- **Certificate upload dialog.** A `<dialog>` (section 5) with one file input "Zertifikatsdatei (.cer)", accepting the
  `.cer` files only. When renewing, the warning "Die bisherige Installation kann danach nicht mehr drucken." is shown above
  the buttons "Hochladen" and "Abbrechen". Each refusal code (`certificateInvalid`, `certificateExpired`,
  `certificateWrongPrinter`, `certificateTooLong`, `certificateInUse`, 503) is one line of text in the dialog's
  error style (danger text with an icon, never colour alone); the dialog stays open and keeps the file input.
- **Label printer options.** The quantity and bulk print dialogs list label printers in a `SearchableSelect` with
  per-option `disabled` (section 3i); the option text is "{name}" plus " – {status text}" when not ready.
- **Receipt printers (Bondrucker, feature 012).** Model "TSP143 (Star)" on create, with the read-only line "Typ: Bondrucker"
  (the LW450 reads "Typ: Etikettendrucker"). The type text is a column or line on every list, details, printer and start
  page view. A Bondrucker never shows "Standarddrucker" and offers no "Als Standard festlegen"; its status reads "Kein
  Papier" instead of "Keine Etiketten". Its queue shows the column "Beleg" with the text "Beleg {Nummer} – {Kasse}" per
  entry; the clear dialog counts the jobs only. The details page has the group "Verwendet von" (after the queue): the
  registers that chose it as links to their master data, or "Keiner Kassa zugeordnet.". The delete refusal names them
  ("Der Drucker ist Bondrucker der Kassen {Namen}. …") in the status bar of the details page.
- **Bondrucker in the Kasse form (feature 012).** The form of section 3e gains the field "Bondrucker" (`SearchableSelect`,
  optional; hint "Mehrere Kassen können denselben Bondrucker verwenden. Bondrucker werden unter Admin › Drucker angelegt.").
  Each option is the printer's name with its status as `detail` (section 3i). Without a receipt printer the field shows
  "Noch kein Bondrucker angelegt." with a link to "Drucker" instead of the select. In edit mode the first option is
  "Kein Bondrucker" (`allLabel`), which clears the choice; in add mode the field starts empty. The refusal
  `notReceiptPrinter` is the field's error text. The details page shows "Bondrucker" as a fact with the link to the
  printer and its status text.

## 3r. Kartenzahlung (reference: `SalePage` payment step, `VendorDetailsPage` for the admin pages, feature 013)

The card payments of feature 013 (code under `frontend/src/sections/pos/` for the payment step and the card panel, under
`frontend/src/sections/admin/cardTerminals/` for the admin pages): the payment method of the Kassa (section 3p), the card
payment panel, the outcome banners, the admin list and details page of the card terminals at `/admin/kartenterminals`
(`cardTerminals.manage`), the PIN reveal and the "Kartenzahlungen" block of the closing screen. The texts and their binding
wording are in `specs/013-card-payments-sumup/contracts/ui-routes.md`; all of them are in `de.ts` (`cardTerminals.*`, `pos.card.*`).
Touch sizes follow section 3p (`data-density="touch"`, 56 px for the primary targets, 44 px for the others).

- **Payment method control.** A `SegmentedControl` (section 3m, `frontend/src/components/SegmentedControl.tsx`) at
  `--control-height` (56 px on the touch density) with the segments "Bar" | "Karte" | "Bar + Karte"; the selected segment
  has the fill `--color-brand-bg` and semibold text, never colour alone. Without a terminal on the register the control shows only "Bar" (the card segments are hidden, not
  disabled). For totals of 0,00 € or less (payouts, zero sales) the control is hidden and the sale stays cash (010 FR-036).
  With a terminal, the card segments are disabled when the terminal cannot take a payment, and the reason is visible text
  below the control, never a tooltip alone:
  - `offline`: "Kartenterminal nicht erreichbar" (disabled).
  - `lockInactive`: "Menüsperre des Kartenterminals nicht aktiv" (disabled).
  - `inactive`: "Kartenterminal deaktiviert" (disabled).
  - `busy`: stays enabled, with the hint "Kartenterminal ist gerade beschäftigt" (a `busy` terminal may still be asked; the
    start refusal `terminalBusy` covers a race).
  - `busyUnclear`: disabled with "Kartenterminal blockiert: Ergebnis einer Kartenzahlung unklar" (another register's card
    payment on the shared terminal has no known outcome yet).

  The state is checked in the background from the first article in the basket on (at once, then every 10 s); until the first answer the line reads "Kartenterminal wird geprüft …" and "Karte" waits. The reason text is a `role="status"` line in the
  muted style of section 1.3 when it only informs (`busy`) and in the warning colour with the warning icon when it blocks.

- **Cash part field ("Bar-Anteil").** In "Bar + Karte" the first field is "Bar-Anteil": a number field opened through the
  number pad (section 3p, `NumberPad`), `inputmode="none"` on a coarse pointer, required, valid only for 0 < x < total.
  Below it the "Gegeben" field and its quick selects work as in the cash payment (section 3p), relative to the cash part,
  then "Rückgeld {Betrag}" (2.5 rem). The line "Offen für Karte: {Summe − Bar-Anteil}" is shown in 1.5 rem, semibold.
  Errors sit under the field in danger text with an icon, in a `role="alert"`: "Der Bar-Anteil muss kleiner als die Summe
  sein. Für eine reine Barzahlung „Bar“ wählen." and "Der gegebene Betrag ist kleiner als der Bar-Anteil.". The button
  "Rest mit Karte zahlen" is the primary touch button (56 px). "Kartenzahlung starten" is the primary button of the "Karte"
  segment, also 56 px.
- **Card payment panel** (`CardPaymentPanel`, `frontend/src/sections/pos/CardPaymentPanel.tsx`). It replaces the content of the
  payment step while a card payment is active. The basket, the navigation and the other payment controls are locked and the
  leave guard (section 5, `ConfirmDialog`) is on. Its layout, top to bottom:
  - the amount "{Betrag}" in 3 rem, semibold, `tabular-nums` (the one figure larger than `--text-3xl` of section 2, used
    only here);
  - the line "Terminal: {Name}" in muted text; for a split payment also "davon bar {Bar-Anteil} (Rückgeld {Betrag})";
  - a spinner for `starting` and `running` (the progress text carries the meaning, not the spinner alone);
  - the progress text in a visible `aria-live="polite"` region, one of the texts of the table below;
  - the button "Zahlung abbrechen" as a danger outline button of 56 px (section 1.2, `Button.module.css`), shown in `starting`
    and `running`; after a tap the label becomes "Abbruch wird angefordert …" and the button is disabled. A refused abort
    (`abortNotPossible`) keeps the panel following and shows its text in the same live region.

  | State                                     | Progress text                                                                 |
  | ----------------------------------------- | ----------------------------------------------------------------------------- |
  | `starting`                                | "Betrag wird an das Terminal gesendet …"                                      |
  | `running` + `waitingForCard`              | "Bitte Karte an das Terminal halten oder einstecken."                         |
  | `running` + `waitingForPin`               | "Bitte PIN am Terminal eingeben."                                             |
  | `running` + `waitingForSignature`         | "Bitte am Terminal unterschreiben."                                           |
  | `running` + `processing`, or no sub-state | "Zahlung wird verarbeitet …"                                                  |
  | `timingOut`                               | "Die Zahlung dauert zu lange und wird abgebrochen …" (the button is disabled) |
  | `unclear`                                 | warning block (below)                                                         |

  The `unclear` state is a warning block with the warning icon and the text "Das Ergebnis der Kartenzahlung ist noch unklar.
  Bitte die Anzeige am Terminal prüfen." and, below it, "Es wird weiter bei SumUp nachgefragt." The panel keeps polling and
  the button "Zahlung abbrechen" is gone. For Admins only, after 5 minutes, the button "Als fehlgeschlagen markieren"
  (secondary, danger tone) opens a `ConfirmDialog` (section 5) with the text "Nur wählen, wenn die Zahlung im SumUp-Konto
  nicht als erfolgreich aufscheint." and the confirm button "Als fehlgeschlagen markieren". Other roles only see the text.

- **Outcome banners.** After a failed or aborted card payment the payment step is shown again with the cash part kept, and
  the banner sits above the segmented control. Errors use the danger style of section 1.2 with the error icon and `role="alert"`; an information
  (`aborted`, `resolvedFailed`) uses the info style (`--color-info-bg`) with the info icon and `role="status"`. Focus moves to the
  banner after an outcome; after a success the scan field gets the focus (section 3p). Success is the status bar message
  of section 4 ("Verkauf {Nr} über {Summe} abgeschlossen (Karte)." or "(Bar + Karte).") and the confirmation of section 3p.
  Start refusals (`terminalOffline`, `terminalBusy`, `serviceUnavailable`, `configuration`) stay on the step as the error
  banner with the texts of `contracts/ui-routes.md`; the 010 refusals keep their 010 dialogs.
- **Terminal status texts.** Status is text plus icon, colour only in addition (section 1.2 and section 3q for the badge
  pattern, `Badge`). The same texts are used in the admin list, the register tile (section 3p, line "Karte: {Terminalname} – {Status}")
  and the payment step:

  | Status         | Text                            | Tone                                                |
  | -------------- | ------------------------------- | --------------------------------------------------- |
  | `online`       | "Online"                        | success                                             |
  | `offline`      | "Nicht erreichbar"              | neutral, with the warning icon in the register tile |
  | `busy`         | "Beschäftigt"                   | neutral                                             |
  | `busyUnclear`  | "Beschäftigt (Ergebnis unklar)" | warning                                             |
  | `lockInactive` | "Menüsperre nicht aktiv"        | warning                                             |
  | `inactive`     | "Deaktiviert"                   | neutral                                             |

  The register tile line is "Karte: {Terminalname} – {Status}"; it is absent without a terminal.

- **Receipt after a card sale (feature 012, section 3p "Receipts").** After a success the status bar line follows 013's
  confirmation with "Beleg wird gedruckt …" and then the outcome texts of section 3p, in the tab that followed the payment;
  the printer warning of section 3p sits above "Kartenzahlung starten" and "Bar + Karte" too. A payment that was
  "Ergebnis unklar" and then succeeded is not printed: the warning line reads "Kartenzahlung nachträglich bestätigt. Verkauf
  {Nr} über {Summe} abgeschlossen. Beleg nicht gedruckt." with the action "Beleg drucken". The register is read again so
  "Belege nicht gedruckt: {n}" (section 3p) shows it on the tile and the sales screen, which does not depend on the
  announcement of a finished payment. The details page shows "{Marke} •••• {letzte 4}" in the card part.
- **Admin terminal list** (`CardTerminalList.tsx`). The vendor list pattern (section 3, section 3q): a `ListToolbar` with the
  search, the checkbox "Deaktivierte anzeigen" and the primary "Kartenterminal hinzufügen"; columns Name (link), Status (badge
  and text from the table above), Menüsperre ("Aktiv" or "Nicht aktiv") and Kassen (comma list, or "–"). Phone cards with the same fields (section 3d). The list polls every 15 s while visible.
- **Add terminal dialog** (`AddCardTerminalDialog.tsx`). A `ConfirmDialog`-style form dialog (section 5) with the three steps
  as an ordered list above the fields, then "Name" (required) and "Kopplungscode" (required, uppercase, monospace in the
  monospace stack of section 3q, `autocomplete="off"`). A wrong or expired code is an error at the field ("Der Kopplungscode
  ist ungültig oder abgelaufen. Bitte am Terminal einen neuen Code erzeugen."); a duplicate name is an error at the field, not
  a toast. The buttons are "Abbrechen" (secondary) and "Koppeln" (primary, busy text "Wird gekoppelt …").
- **Admin terminal details** (`CardTerminalDetailsPage.tsx`). The section 3a pattern: header with the name, the status badge
  and the actions "Umbenennen", "Deaktivieren" or "Aktivieren" and "Entfernen" (danger). Groups in this order: Gerät
  (model, serial number, software, battery "{n} %", connection, "Zuletzt aktiv {dd.MM.yyyy HH:mm}"), Menüsperre, Kassen
  (links to `/admin/kassen/:id`, or "Keiner Kassa zugeordnet."), Verlauf (section 5a). A warning line "Das Terminal ist bei
  SumUp nicht mehr gekoppelt. Bitte entfernen und neu hinzufügen." appears in the Gerät group when the terminal is unpaired at
  SumUp. A disabled action shows its reason as muted text next to it. The page polls every 5 s while visible.
- **Menüsperre group.** When active: the text "Aktiv" (success badge) and the outline button "PIN anzeigen". When not active:
  the warning "Menüsperre nicht aktiv" with the reason text of `error` as a line of text (for example "Das Terminal war nicht
  erreichbar.", "Die Software des Kartenterminals ist zu alt für die Menüsperre. Bitte am Terminal aktualisieren und erneut
  versuchen.", "Dieses Gerät unterstützt keine Menüsperre.") and the primary button "Menüsperre aktivieren"; the sentence
  "Ohne Menüsperre kann das Terminal nicht für Zahlungen verwendet werden." stays visible. Activation failures are the
  danger-styled line of section 4 after the attempt, not a dialog.
- **PIN reveal** (`PinReveal.tsx`). The button "PIN anzeigen" is an outline button with `aria-pressed="false"`. Pressed, it
  becomes "PIN verbergen" with `aria-pressed="true"` and the PIN appears below it in 2 rem, monospace (the monospace stack
  of section 3q) with letter spacing, inside an `aria-live` region so that a screen
  reader reads it once. While hidden the PIN is not in the DOM at all (no `hidden` attribute, no CSS hiding), and it is
  hidden again when the user leaves the page or the terminal changes. Revealing it writes the history event "PIN angezeigt".
  The button "PIN neu erzeugen" (secondary) opens a `ConfirmDialog` with the text "Eine neue PIN wird am Terminal gesetzt. Die
  bisherige PIN gilt danach nicht mehr." and the buttons "Neue PIN erzeugen" (primary) and "Abbrechen". Success shows the
  new PIN revealed and the status bar message "Neue PIN gesetzt."; `pinUnavailable` is the danger line "Das Kartenterminal ist
  nicht erreichbar. Die bisherige PIN bleibt gültig.".
- **Remove dialog.** A `ConfirmDialog` with the danger tone (section 5): "Das Kartenterminal wird bei SumUp entkoppelt. Danach
  am Terminal Verbindungen → API → Trennen wählen." When terminals are still assigned to registers (`terminalAssigned`) the
  dialog names them: "Das Kartenterminal ist noch folgenden Kassen zugeordnet: {Kassen}."
- **Closing screen block "Kartenzahlungen"** (`DayClosingPage`, section 3p). A section with the heading "Kartenzahlungen" and
  a table (Zeit, Nr., Art, Betrag, Terminal, Beleg-Nr. SumUp) with the total row "Summe Karte" in semibold, and the muted hint
  "Kartenzahlungen sind nicht in der Kassa und werden nicht gezählt." above it. Without card payments that day the line
  "Keine Kartenzahlungen an diesem Tag." replaces the table. The block is not part of the denomination count (section 3p).

## 3s. Kunde in der Kassa (reference: `SalePage`, feature 015)

The customer is linked at the till (scan of a card or "Kunde suchen"), so the section adds to 3p and keeps its
targets, layout and dialogs. Touch density as in 3p: every target of this section is `--control-height` (56 px) on the
Kassa screens.

- **Customer bar.** Above the basket while a customer is linked: the name in semibold, then the muted "{Rabattstufe} · {p} %",
  and on the right the buttons "Kunde wechseln" and "Entfernen" (secondary buttons, 56 px). Without a customer the bar is
  absent. Replacing asks with `ConfirmDialog` (section 5): "Kunde wechseln?" and the text "„{alt}“ durch „{neu}“ ersetzen?
  Die Kundenrabatte werden neu berechnet."
- **Lock.** Once a card payment has started (section 3r), the bar is locked: both buttons are disabled (opacity 0.5,
  `cursor: not-allowed`) with no separate hint until the payment is finished or aborted.
- **Search dialog** "Kunde suchen": a native `<dialog>` in the touch density (as the number pad and the discount dialog),
  one text field "Name, Adresse, E-Mail, Telefon oder Kartennummer" focused on open, results as a list of buttons with
  the name, "{PLZ} {Ort}" and the card number (never email or phone). Enter picks the first result, a tap picks any
  result, Escape closes and focus returns to "Kunde suchen" (the scan field stays the place of focus after a pick). An
  empty result is a muted line, not an error.
- **Scan of a customer card.** A scanned number with the prefix `2147391` links the customer; it never adds an article.
  Feedback goes to the status bar (section 4): "Unbekannte Kundenkarte {Nummer}." (error) and, for a deactivated customer,
  "Kunde „{Name}“ ist deaktiviert." (error). A value with the prefix and a wrong check digit is an invalid EAN and is
  handled as in 3p.
- **Line text.** A line with the customer default shows "{p} % Kundenrabatt" in the discount position of the line
  (the line amount struck through as for every discount, the discount in red with the true minus, then the total).
  A line the cashier excluded, or one in a category marked "kein Kundenrabatt" (the category flag of feature 003), shows
  "kein Kundenrabatt" in muted text while a customer is linked. Without a customer nothing is shown for it.
- **Line discount dialog.** The dialog of 3p gains a `SegmentedControl` "€ | %" (the same control as the discount dialog
  in section 3p, touch density), a value field with the number pad, "Übernehmen" (primary) and "Rabatt entfernen". Entering a value replaces the customer default; "Rabatt entfernen" (or 0) keeps the line without
  discount for the rest of the sale.
- **Totals.** "davon Kundenrabatt {€}" in muted text under the line discounts of the totals block; the amount is the
  sum of the default line discounts.
- **Refusal at payment.** "Kunde „{Name}“ ist nicht mehr aktiv. Bitte den Kunden entfernen." as a neutral
  `ConfirmDialog` refusal (section 3p) with the primary action "Kunde entfernen"; the basket is kept.
- **Receipt details.** "Kunde: {Name}" as a link (only with `customers.view`), "{Rabattstufe} · {p} %", and per line
  "Kundenrabatt" or "Rabatt" with "{p} %" when a percentage was used.

## 3u. Firmendaten (form page with receipt preview, reference: `CompanyProfilePage`, feature 012)

A form page (3e) for the one company record, with a live receipt preview beside it:

- **Layout**: the form (max. 40 rem) on the left and the preview on the right from 1024 px; the preview column is 16 to
  22 rem wide and sticky (`top: var(--space-4)`). Below 1024 px the preview follows the form. The page is a named
  region (`aria-labelledby` the `h1`).
- **Fields**: 3e rules (label above, hint, error text with `aria-describedby`, `aria-invalid`). The required fields
  (name, street, PLZ, Ort, Land) show "Bitte …" texts; the UID number has the hint "z. B. ATU12345678" and the error
  "Die UID-Nummer hat kein gültiges Format." The name is a text area of two rows with the hint "Höchstens 2 Zeilen";
  a third line shows "Bitte höchstens 2 Zeilen eingeben." The two text areas show the counter "{n}/200, max. 4 Zeilen".
- **Incomplete data**: a warning line with an alert icon and text, above the form, while name or address are missing.
- **Logo**: a block "Logo" with "Logo hochladen …" (secondary button) and "Logo entfernen" (quiet button); the upload
  is a dialog (section 5) with the file input, the threshold slider, the "Raster (für Fotos)" switch and the 1-bit
  result at 1:1 on a canvas. The file is checked for type and for 2 MB before conversion.
- **Receipt preview** ("Vorschau Beleg"): the server renders a sample receipt from the unsaved data 500 ms after the
  last change, never per keystroke. The picture is an `img` with the alt text "Vorschau des Belegs" and 50 % of the
  column on phones, 100 % from 1024 px. The previous picture stays until the next one arrives; before name and address
  are set a text says when the preview appears.
- **Save**: "Speichern" in the form; the status bar shows "Firmendaten gespeichert." (success), the concurrency text
  after 412 (warning, the data are read again) or "Die Firmendaten konnten nicht gespeichert werden." (error).
- **Admin tile** (3c): "Firmendaten" with the count line "Vollständig" or "Unvollständig" (a warning text).

## 3t. Steuersätze (reference: "Steuersätze", feature 003; RKSV category from feature 012)

The tax rate page is a list page (3) with an add dialog and no edit: the percentage of a rate is never changed. Only the
RKSV category can be set or changed later (change dialog below).

- **List**: columns Steuersatz (link to the details), **RKSV**, Erlöskonten (count, right) and Aktionen. The RKSV cell
  shows the letter of the category (A = normal, B = reduced 1, C = reduced 2, D = zero, E = special), the same letter the
  receipts print as their tax marker; a dash "–" while none is assigned. Below 768 px the cell is a card row labelled "RKSV".
- **Add dialog**: the percentage field (3e) and, below it, the select "RKSV-Kategorie" (the searchable dropdown of 3i,
  placeholder "Bitte wählen", options "Normal (A)", "Ermäßigt 1 (B)", "Ermäßigt 2 (C)", "Null (D)", "Besonders (E)").
  Its hint says the category is required once a register is in operation. The form does not know whether a register is
  in operation, so the choice is not required in the browser: the server's "required" (or "invalidValue") answer is shown
  at the select, which takes focus, and the dialog stays open with the values entered.
- **Change dialog** (2026-12-03, feature 012, T053 extended): rates created before a register was in operation have no
  category and block the start receipt (`missingRksvCategory`), so every list row has a row action "RKSV-Kategorie von
  Steuersatz {name} ändern" (tag icon, accent tone, between deactivate/reactivate and delete). It opens a small dialog
  of the add dialog's shell (`FormDialog.module.css`), titled "RKSV-Kategorie für {name}", with the same select
  "RKSV-Kategorie" (3i) preselected with the current category (placeholder "Bitte wählen" while none is set), a hint
  that only the category can be changed, "Speichern" and "Abbrechen". Choosing nothing and saving shows "Bitte eine
  RKSV-Kategorie wählen." at the select (no request); saving the unchanged value closes without a request. A save sends
  `PUT /api/tax-rates/{id}/rksv-category` with `If-Match`; the status bar says "RKSV-Kategorie von Steuersatz {name}
  wurde gespeichert." and the list shows the new letter. The server's `invalidValue` is shown at the select (the dialog
  stays open); 412 shows the concurrency text and 404 the "gone" text of the list (both close the dialog and refresh
  the list); any other failure shows the common save error ("Speichern ist fehlgeschlagen. …") in the dialog. Focus returns to the row
  action. The details page keeps its two actions (deactivate/reactivate, delete): it has no change action.
- **History**: the field "RKSV-Kategorie" shows the option label, like the other fields (section 5a); a change is an
  entry "Geändert" with that one field.

## 3v. Register tabs and Fiskalisierung (reference: `FiscalTab`, feature 012, T063)

Code under `frontend/src/sections/admin/registers/` (`RegisterTabs.tsx`) and `.../registers/fiscal/` (`FiscalTab.tsx`,
`FiscalStatusLine.tsx`, `FiscalWarnings.tsx`, `FiscalGuide.tsx`, `useRegisterFiscal.ts`).

- **Tabs.** `RegisterTabs` renders the links "Stammdaten" (`/admin/kassen/:id`) and "Fiskalisierung"
  (`/admin/kassen/:id/fiskalisierung`) in a `nav` with the label "Bereiche der Kassa", styled like the inventory tabs
  (section 3l): a 1 px rule, the current tab underlined 3 px and bold with `aria-current="page"`. Both pages show it
  directly below the header. Users without `fiscal.manage` see no tab bar (and cannot open the route).
- **Page.** Back link, the register name as `h1`, the tabs, then: status line, warnings, the section "Einrichtung" as a
  card (section 3q group). Title "Fiskalisierung {Kassa} – KILIAN". Then the sections "Betrieb", "Jahresbelege", "DEP-Export"
  "Sonderbelege", "DEP-Export" and the danger zone.
- **fiskaltrust-Verbindung** (`FiscalConnectionStatus`, `fiscal/useFiscalConnection.ts`, T130): a `role="status"` line above the status line, icon and text, with the time of the last echo in the text, and the button "Erneut prüfen" (secondary). Texts: "fiskaltrust: Nicht eingerichtet" with the hint "Die Zugangsdaten werden von der Administration der Anlage hinterlegt (Key Vault)." (warning), "fiskaltrust: Noch nicht geprüft" (neutral), "fiskaltrust: Verbunden (zuletzt geprüft {Zeit})" (success, check-circle icon), "fiskaltrust: Nicht erreichbar seit {Zeit}. …" (warning, alert-triangle icon), "fiskaltrust: Zugangsdaten abgelehnt (zuletzt geprüft {Zeit})" (error, alert-circle icon). It is checked when shown and never shows a value of the configuration.
- **Status line.** Icon and text, the tone only repeats them: "Nicht fiskalisiert" and "Außer Betrieb (Schlussbeleg)"
  (neutral, alert-circle icon), "Verbunden – Startbeleg fehlt", "In Betrieb – Startbeleg prüfen" and "Ausfall seit
  {Zeit}" (warning, alert-triangle icon), "In Betrieb" (success, check-circle icon). Below it "Kassen-ID: {id}" with a
  "Kopieren" button (accessible name "Kassen-ID kopieren") and "Offene Signaturen: {n}" when n > 0. Copying confirms in the
  status bar ("Kopiert.").
- **Warnings.** One bordered line per code in a list labelled "Hinweise": alert-triangle icon, the text of the contract and
  a link where it names one ("Steuersätze", "Stammdaten", "Firmendaten"). The tax rate names of
  `missingRksvCategory` are not in the register data, so the line reads "Steuersätze ohne RKSV-Kategorie." with the link.
- **Guide.** A numbered list; each step has an `h3`, then its values (each with "Kopieren", name "{Wert} kopieren") and
  either the check icon with "Erledigt am {Datum} von {Name}" (success colour) or its action button ("Als erledigt
  markieren", outline). Step 1: field "Queue-ID" (UUID, checked in the browser first) with "Verbinden"; while the server
  checks the queue with fiskaltrust the line "Verbindung wird geprüft …" (`role="status"`); a refusal shows one red line under the
  field (`role="alert"`) for the two fiskaltrust codes (`middlewareNotSetUp`, `middlewareNotConnected`); the field is read-only and
  the button gone once the start receipt exists. Step 4: "Startbeleg erstellen" is a primary button, disabled while a
  precondition is missing, with the reasons (the warning texts or "Zuerst die Queue verbinden.") as a muted line
  referenced by `aria-describedby`; it opens the confirm dialog (section 5, accent tone). After creating, the print is
  followed (every 500 ms, at most 25 s) and the status bar shows "Startbeleg {Nr} gedruckt." or the print error text of
  section 3p. Step 5 shows "Geprüft – als erledigt markieren" once the start receipt exists (the receipt image follows
  with T078).
- **Section "Betrieb"** (`FiscalOperation`, T094): the button "Nullbeleg erstellen", which reads "Nullbeleg erstellen
  (Ausfall beenden)" while a device failure is open; then the table "Ausfälle" (Beginn, Ende, Art, Belege, Gemeldet).
  An unreported outage has "Als gemeldet markieren" in its row; a reported one shows its stamp. The null receipt opens
  the dialog of section 3p and its print is followed as the start receipt's.
- **Section "Jahresbelege"** (`FiscalYearly`, T103): a table "Jahresbelege" with Jahr, Belegnummer and Geprüft (the check
  stamp or "–"); read-only until the check endpoint (T098), whose action "Als geprüft markieren" joins the Geprüft column.
  No section without yearly receipts.
- **Section "Sonderbelege"** (`SpecialReceiptsTable`, T109): the fields "Von" and "Bis" (`type="date"`, default: the current month),
  then a table with Nr., Zeit, Art (Startbeleg, Nullbeleg, Monatsbeleg, Jahresbeleg, Schlussbeleg), Belegnummer, Signatur
  ("Signiert", "Nachsigniert am …", "Sicherheitseinrichtung ausgefallen", "Signatur ausstehend"), Druck ("Gedruckt", "Nicht
  gedruckt", "Unklar") and the print icon button of the day review (section 3p, hidden "Aktionen" header). 50 rows per page
  (`Pagination`, a changed period goes back to page 1). Empty: "Keine Sonderbelege im Zeitraum." instead of the table.
  The print's outcome goes to the tab's status bar.
- **Section "DEP-Export"** (`FiscalExports`, T103): the fields "Von" and "Bis" (`type="date"`, default: the last full
  calendar quarter) and "Exportieren" (secondary). While the export is requested the status line "Export läuft …"
  (`role="status"`) shows; it is asked every second until ready or failed, then the tab is read again. The table "Bisherige
  Exporte" (Erstellt am, Zeitraum "dd.MM.yyyy – dd.MM.yyyy", von, Status "Läuft", "Fertig", "Fehlgeschlagen") offers
  "Herunterladen" (secondary) on a ready export with its content, the file `DEP7_{Kassen-ID}_{von}_{bis}.json`; a ready
  export without content says "Inhalt nach 7 Tagen entfernt". Refusals and failures go to the status bar.
- **Danger zone "Außer Betrieb nehmen"** (`FiscalRetire`, T103): the last section of the tab, a group with a red border
  (`--color-danger`) and its heading; one "Kassa außer Betrieb nehmen (Schlussbeleg)" button in the danger tone (red
  outline). It opens the typed-name dialog of section 5. Hidden once the Kassa is stopped or not fiscalized. A refusal
  (`dayOpen`, `confirmationMismatch`) closes the dialog and goes to the status bar; the stop receipt is followed like the
  start receipt's ("Schlussbeleg {Nr} gedruckt.").
- **Step 6 "Kassa in FinanzOnline abmelden"** appears in "Einrichtung" once the Kassa is stopped: "Als erledigt markieren"
  (outline), then the stamp "Erledigt am … von …".

## 4. Feedback: status bar

Component `StatusBar` (the toast; fixed bottom, full width with `--space-4` side padding, safe-area aware, `--z-toast`
(50), max 48rem, 1px tone border with 0.375rem left accent, tone tint background, `--radius-lg`, `--shadow-2`,
slide-in animation of `--duration-slow` that respects reduced motion).

- Two live regions are always in the DOM (empty when idle): success in `role="status"` (polite),
  warning and error in `role="alert"` (assertive).
- Each message has a tone icon (check circle, triangle, alert circle), text, and a 44 x 44 close
  button (`vendors.statusBar.close`; a quiet icon button in the text colour).
- Success auto-dismisses after 6 s (`STATUS_AUTO_DISMISS_MS`); the timer waits while the pointer is over the
  message or the focus is inside it and starts again (6 s) when both have left; warning and error stay until closed
  or replaced by a newer message. A new message object restarts the timer even with equal text. The wait
  state belongs to one message (`MessageView`), so it never carries over to the next.
- Tones: success (green), warning (amber; stale ETag/conflict), error (red; "gone", save failed).
- Clicks pass through the empty strip around the message.
- The bottom offset is the custom property `--status-bar-offset` (default 0). A page with a sticky action bar
  sets it to clear the bar (the movement editor, section 3h).
- The status bar stays above the full-screen camera dialog (`--z-toast` 50 over `--z-overlay` 40), so scan messages
  remain visible while the camera is open (section 3n).

## 5. Dialogs

All dialogs are native `<dialog>` opened with `showModal()` (focus trap with Tab/Shift+Tab wrap,
Esc cancels, focus returns to the element that opened it, backdrop `--color-overlay`), width
`min(28rem, 100vw - 2rem)`, padding `--space-5`, `--color-surface`, 1px `--color-border`, `--radius-lg`,
`--shadow-3`, title `h2` (Fraunces) referenced by `aria-labelledby`. Buttons are the shared classes of
`Button.module.css` (section 3); in a form dialog the actions row is `.actions` of `FormDialog.module.css`.

A form that needs its own address or a variable-length list is a page, not a dialog (section 3e); the
article form is one. Short forms with fixed fields stay dialogs.

Add/edit form dialog (`VendorFormDialog`):

- Labelled fields (visible `<label>`, weight 500), optional hint below the field (muted, 0.875rem),
  `noValidate` with own validation and German messages.
- Errors appear at the field, in red, text only below the input; the input gets `aria-invalid="true"`
  and `aria-describedby` pointing at the error; the first invalid field is focused.
- A choice of a few fixed values is a radio group: `<fieldset>` with a bold `<legend>` like the labels, one
  option per line (native radios, 1.25rem, `accent-color` rust, 2.75rem touch height), the current value
  preselected so the choice is always valid (movement reasons: "Erlaubt bei Korrekturen").
- Focus on open: first input (add) or name input (edit). Edit mode loads the current record (fields
  and ETag).
- Saving: the submit button shows "Wird gespeichert …" and is disabled, repeated submits are
  ignored; on network or server failure the dialog stays open with an error.
- Conflict (412): the dialog shows the `role="alert"` conflict text, re-reads the record and shows
  the current values; if the record is gone the dialog closes and the page shows the "gone" error.
- Edit mode shows no created/last-changed lines and no history; both live on the details page
  (section 3a).
- Buttons: "Speichern" primary (filled rust), "Abbrechen" secondary (rust outline).

Confirmation dialogs (`DeleteVendorDialog`, `kind` = delete | deactivate | reactivate):

- `role="alertdialog"`, `aria-describedby` on the one-sentence effect description; initial focus on
  "Abbrechen"; Tab trap; Esc cancels and sends nothing.
- Confirm button tone matches the action (`ConfirmDialog` `tone`): delete = `danger` (filled red, "Endgültig
  löschen"), deactivate and every other action = `accent` (filled rust, the primary button), reactivate and
  reopen = `success` (filled green); `neutral` has no filled button (the confirm button is a secondary button).
  Cancel is a secondary button (rust outline). Green and red are filled only here.
- Delete is always a danger action and states that it cannot be undone. Reversible actions are
  confirmed too, with the effect sentence.
- Failure keeps the dialog open with an inline `role="alert"` error; success, conflict and gone close it
  and report in the status bar.

`ConfirmDialog` takes `cancelLabel` when the cancel action has its own name (for example "Korrigieren" or
"Prüfen"); the default is "Abbrechen".

Typed-name confirmation (`FiscalRetire`, feature 012, T103): a `ConfirmDialog` of tone `danger` with a labelled text field
in its body ("Zur Bestätigung den Namen der Kassa eingeben"); `confirmDisabled` keeps the confirm button disabled until the
typed text equals the name exactly. The action cannot be undone, so the dialog states it in its body text.

Dialog variants of the movement editor (feature 005):

- **Lookup preview** (`LookupPreviewDialog`, native `<dialog>`, wider than the form dialog): the text hits of a lookup
  as a table (Hersteller-Nr., Name, Kategorie, EANs, Bestand; stock right-aligned, tabular; "—" without a manufacturer
  number; no article number). Rows are `role="row"` with `aria-selected`; the arrow keys move the selection and Enter
  or a click adds the article and closes. Under the table the hint "Pfeiltasten wählen, Enter übernimmt."; in a
  delivery the last actions are the two create buttons of the create prompt. There is no confirm button; Esc cancels.
- **Decimal confirmation** (`useDecimalConfirm`, `ConfirmDialog`, tone accent): a count with decimals asks "Soll für
  „{article}“ die Menge {value} übernommen werden?" with "Übernehmen" as the confirm button and "Korrigieren"
  (`cancelLabel`) returning to the field. A confirmed value is not asked again for the same field.
- **Finalize summary** (`FinalizeDialog`, `ConfirmDialog`, tone accent): the title names the type ("Lieferung
  abschließen?", "Umlagerung abschließen?", "Korrektur abschließen?"), the body gives the summary (lines, total,
  locations) and the warning "Danach kann die Lagerbewegung nicht mehr geändert werden."; the confirm button is
  "Abschließen".
- **Stock refusal** (`StockRefusalDialog`, `ConfirmDialog`): title "Bestand hat sich geändert"; a list with one item
  per article and location and its figures. For insufficient stock ("vorhanden {available}") the confirm button
  "Prüfen" closes the dialog and the lines stay as they are. For a changed stock the confirm button "Trotzdem
  abschließen" saves the recalculated lines and finalizes again, and "Prüfen" (`cancelLabel`) returns to the editor.
- **Create-article prompt** (`CreateArticlePrompt`, `ConfirmDialog`, tone accent): offered by a delivery when a text
  input finds no article, with two filled buttons "Neuer Artikel mit Name „{input}“" and "Neuer Artikel mit
  Herstellerartikelnummer „{input}“" and "Abbrechen". A valid EAN without article opens the EAN-miss dialog instead
  ("Keine Artikel mit der EAN {ean} bei {vendor}.") with "Nach Name oder Herstellerartikelnummer suchen" (text search with
  the same input), "Neuen Artikel mit dieser EAN anlegen" and "Abbrechen". The new article is added to the delivery
  after it is saved.

Label print dialogs (feature 006):

- **Quantity dialog** (`LabelPrintDialog`, native `<dialog>`, title "Etiketten drucken"): the article name in bold,
  "Haupt-EAN: {ean}" (tabular digits) and "Preis auf dem Etikett: € 9,90". The field "Anzahl Etiketten"
  (`inputmode="numeric"`) is focused and selected on open; its prefill is 1 on the details page, the line total rounded
  up (at least 1) in a delivery, and with a total with decimals the muted hint "Die Liefermenge {total} wurde auf
  {count} aufgerundet.", or with a total above 50 the limit message "Pro Druck sind höchstens 50 Etiketten möglich.
  Bitte drucken Sie in mehreren Teilen.". Errors at the field: "Bitte geben Sie eine ganze Zahl von 1 bis 50 ein.".
  Buttons "Drucken" (filled rust, Enter submits, "Wird gedruckt …" and disabled while printing) and "Abbrechen"
  (outline). `sent` closes the dialog and reports in the status bar; `failed`, `unknown`, a missing main EAN and network
  errors keep it open with a `role="alert"` text at the buttons. Esc cancels.
- **Bulk dialog** (`BulkLabelPrintDialog`, wide variant, title "Alle Etiketten drucken"): a table with the columns
  "Artikel", "Liefermenge" and "Etiketten", in line order (card rows below 768 px with `data-label`). Each line has a
  `inputmode="numeric"` field labelled "Etiketten für „{name}“", prefilled with the line total rounded up, with the
  muted marker "gerundet" linked by `aria-describedby` when rounded. Lines without a main EAN show "Keine EAN – wird
  übersprungen" instead of a field. Below the table, a live `role="status"`: "Insgesamt {labels} Etiketten für
  {articles} Artikel.". Each field takes a whole number from 0 to 50; the error "Bitte geben Sie eine ganze Zahl von
  0 bis 50 ein." sits at the field, and the first invalid field is focused. All 0 gives "Bitte geben Sie mindestens
  ein Etikett an." at the total. "Drucken" and "Abbrechen" as in the quantity dialog; lines with 0 are left out of the
  request, which keeps line order. Success: "{labels} Etiketten für {articles} Artikel gedruckt."; a failure keeps all
  counts.

Dialog variants of the inventory pages (feature 007, `frontend/src/sections/inventory/`):

- **Count dialog** (`CountDialog`, styled with `FormDialog.module.css`): title "{Artikel}", with the neutral "Deaktiviert" `Badge`
  when inactive. Read-only facts as a `dl` (Lieferant, Herstellerartikelnummer, Kategorie,
  EK netto, VK brutto, Kalkulation "2,50"). Fields **Anzahl** (focused; on edit prefilled and selected) and
  **Bewertung** (euro input, prefilled with the default; hint "Aus der gespeicherten Bewertung", "Aus EK netto" or,
  for an adjusted entry, "Für diesen Eintrag angepasst"). The checkbox **Bewertung merken** sits under the fields and
  is disabled without `articles.edit`; its hint says that it saves the valuation on the article and applies it to
  open runs. Enter in any field saves; Escape and "Abbrechen" close without saving. Field errors follow the form
  dialog ("Bitte eine Anzahl größer als 0 eingeben."). A decimal count asks first (`useDecimalConfirm`, see the
  movement editor variants). A conflict (412) replaces the valuation with the current default, shows the
  `role="alert"` text and waits for a new confirmation; a failed save keeps the dialog open with a `role="alert"`
  message. Success closes the dialog and reports to the status bar ("„{Artikel}“: {Anzahl} erfasst.", with the
  remembered-valuation sentence when it applies).
- **No-match dialog** (`NoMatchDialog`, native `<dialog>`, the width of the form dialog): one message paragraph
  ("Kein Artikel mit der EAN {ean} gefunden." or "Kein Artikel zu „{input}“ gefunden.") and two buttons:
  **Erweiterte Suche** (filled rust, focused on open) and **Abbrechen** (outline). No form, no field. Escape cancels;
  the focus returns to the scan field.
- **Advanced search** (`ArticleSearchDialog`, wide native dialog "Artikel suchen", shared with the advanced search of
  feature 004 and kept in `sections/articles/`): criteria and result table, the name field takes the focus on open,
  each row has the button "Auswählen" (Enter on a row picks it). Picking an article opens the count dialog. The
  criteria start with the input of the scan field (EAN or text).
- **Close** (`ConfirmDialog`, rust tone): "{Inventur} schließen?" with the effect sentence and the confirm button
  "Schließen", as the deactivate pattern above.
- **Reopen revaluation warning** (`ReopenDialog`): part of the
  "Wieder öffnen" confirmation (`ConfirmDialog`, confirm button in the success tone). When the revaluation preview is not empty, an
  amber block (`--color-warning-bg` background, `--color-warning` text) follows: "Beim Wiederöffnen werden die
  Bewertungen folgender Artikel aktualisiert:" and one line per article, "{Artikel}: {alt} → {neu} ({n} Einträge)".
  The arrow is text.
- **Booking confirmation with negative-stock list** (`BookingDialog`):
  "{Inventur}" differences are booked with the confirm button "Differenzen ausbuchen" in the danger tone (red; the
  booking cannot be undone, as for delete) and "Abbrechen". The body gives the number of articles and the change of
  the stock value ("{±€}") and states that the run cannot be opened afterwards. When the run would make stock at a
  location negative, an amber block lists one line per article, "{Artikel}: niedrigster Bestand {Menge}". When the
  figures changed in the meantime, the content is replaced by the new numbers with "Die Zahlen haben sich geändert.
  Bitte erneut bestätigen."

### 5a. History entry layout

One `<ol>`, newest first, one `<li>` per action (shared `HistoryList`). Inside the `<li>`, block lines:
a header line "date, time · **event** von name" (event bold, the `·` decorative and `aria-hidden`),
then one indented line per changed field: field label muted and semibold ("Name:"), old value muted
and struck through, the text arrow "→", new value semibold. `Created` lists the new values only.
Entries have 0.625 rem vertical padding and a 1px `--color-border` separator; text wraps
(`overflow-wrap: anywhere`). Colour and strike-through are never the only cue (arrow and field label
are text). Used on the details page (expanded, under an `h2`); the edit dialog shows no history.
`HistoryList` takes `eventLabel` to name the events of its entity; the movement history uses the stock names
for "Deleted" and "Finalized" and the common names for the others.

## 6. Icons

- Inline SVG components in `frontend/src/components/Icons.tsx`; no icon dependency
  (constitution Principle II). Stroke icons on a 24 x 24 viewBox, `stroke="currentColor"`, width 2,
  round caps and joins, `aria-hidden="true"`, `focusable="false"`.
- Default size 24 px (inside 44 x 44 buttons and in the status bar); a `size` prop exists for other
  sizes. Set: pencil (edit), pause circle (deactivate), counter-clockwise arrow (reactivate), trash
  (delete), truck, percent, book, tag (admin tiles), plus (add), check circle, alert triangle, alert circle, close.
  Feature 005 adds seven: package (delivery tile), arrows left-right (transfer tile), sliders (correction tile),
  list (movements tile), map pin (locations tile), bookmark (reasons tile) and search (lookup field).
  Label printing (feature 006) adds two: `printer` (print actions of articles and delivery lines, the bulk action; a printer body with a
  sheet) and `printerStack` (the whole-total print of a delivery line; three stacked labels with a down arrow). The
  shapes differ clearly.
  Inventur (feature 007) adds two: camera (the scanner button, `CameraIcon`) and sun (the camera light "Licht", `SunIcon`). Close and reopen reuse the pause circle and the
  counter-clockwise arrow.
  List sorting (feature 008) adds three: `SortOffIcon` (up and down arrows), `SortAscIcon` (arrow up) and `SortDescIcon` (arrow down),
  used by the sort button (section 3o) at 20 px (filter row) and 24 px.
- Icons are decorative; the accessible name always sits on the button.

## 7. German texts

- All UI text lives in `frontend/src/i18n/de/` (one file per area, merged by `frontend/src/i18n/de.ts`), read with `t(key, params)`; no literal UI strings
  in components; placeholders `{name}`. A missing placeholder value stays visible.
- Keys: lowercase dotted `area.subject.part` (`vendors.action.edit.label`, `vendors.form.save`,
  `vendors.error.name.required`, `nav.admin.vendors`); shared keys without prefix (`loading`).
  Messages with a record use curly German quotes: `Lieferant „{name}“ wurde angelegt.`
- Tone: formal address ("Sie"), short complete sentences, no exclamation marks except the welcome;
  errors say what is wrong and what to do ("Bitte geben Sie einen Namen ein."); confirmations are
  past tense („… wurde gespeichert.“); button labels are verbs ("Speichern", "Abbrechen",
  "Deaktivieren"); icon-only controls get a full-sentence accessible name with the object.
- Numbers and dates use German formats (decimal comma, `Intl` with `de-DE`). Euro amounts go through
  `formatEuro` (section 2); the count and page texts ("38 von 120 Artikeln", "Seite 2 von 5") are in
  `de/articles.ts` under `articles.count.*`, the pagination labels under `pagination.*` in `de/shared.ts`.
- Keep the text of the spec's contract (`contracts/ui-routes.md`) and `de.ts` identical.

## 8. Accessibility checklist and test expectations

Per page, before merge:

1. Exactly one `h1`; landmark structure from the shell; skip link works.
2. Every control reachable and operable by keyboard; visible focus; dialogs trap and restore focus.
3. Every icon-only control has `aria-label` and `title`; every input has a label; errors are linked
   with `aria-invalid` + `aria-describedby`.
4. Colour is never the only cue (section 1.3); all text/icons meet the contrast ratios.
5. Dynamic changes announced: status bar regions, result count, dialog alerts.
6. Works at 360 px without horizontal scroll and at 1280 px; touch targets >= 44 x 44 px (56 px on the touch
   density of the Kassa); a focused control is not hidden under a sticky bar (WCAG 2.2, 2.4.11).
7. Reduced motion respected.

Tests (constitution Principle I): every component test runs `axe` (`vitest-axe` matchers registered in
`tests/unit/setup.ts`) with no violations; unit tests cover states, filters, dialogs, focus and
messages; each user story has a Playwright spec that runs in the `phone` (360 x 740) and `desktop`
(1280 x 800) projects, includes an axe scan and a horizontal-overflow check. Colour pairs that
carry meaning are covered by a contrast test (section 1.3). The level is WCAG 2.2 AA.

## 9. How to apply to a new list/page

1. Read this file and `specs/002-vendor-management/contracts/ui-routes.md`; write the page's UI
   contract in the feature's `contracts/ui-routes.md` and reference the guideline sections it
   follows.
2. Start with failing tests (component + axe, E2E at 360 and 1280 px).
3. Layout: `h1`, toolbar (search left, view-filter switch, add button right), table card with fixed
   widths, banding, inline `Badge`, right-aligned numeric and action columns, card rows < 768px; the four
   states through `ViewState`. A list
   with too many rows for one load follows section 3d (count line, pagination, address state); a form that
   needs its own address or a variable-length list is a page (3e), with its list fields as in 3f.
4. Actions: `RowActionButton` with the semantic tone (section 1.2); every other button composes
   `Button.module.css`, every field `Field.module.css`; confirmation dialog for every
   state change and delete; ETag/`If-Match` per the constitution.
5. Feedback via `StatusBar`; German texts only through `de.ts`.
6. Use only tokens (colour, type, space, radius, shadow, layer, motion); add a token (with measured contrast)
   rather than a literal value.
7. Run eslint, prettier, tsc, `api:check`, Vitest and the E2E specs (in Podman, see CLAUDE.md).

Reuse: the generic parts live in `frontend/src/components/` and are imported from there by every list and
details page: `RowActionButton`, `StatusBar`, `Icons`, `ConfirmDialog` (title, body, confirm label and tone
as props; the former `DeleteVendorDialog`), `HistoryList`, `BackLink`, `ListToolbar`, `RelatedLinks`,
`Badge` (the status pill, tones neutral, info, success, warning, danger, accent), `ViewState` (loading, empty,
no match and error), `Pagination`, `formatStamp`, `decimal`, `useDecimalConfirm`, `useDialogShell` (with `useEditLoader`), and the admin shells `AdminListPage` / `AdminDetailsPage` (configured per resource by `useAdminResource` and the `*Resource.ts` files under `sections/admin/`); the helpers `formatEuro`, `formatQuantity` and `ean` live in `frontend/src/lib/`; and the shared styles `Button.module.css` (the one definition of
the button looks; composed with `composes: button <variant> from ...`), `Field.module.css` (label, input, hint,
error), `ListPage.module.css` (page, hint, error), `ListTable.module.css`, `ListToolbar.module.css` and `FormDialog.module.css` (dialog, fields, selects, read-only facts). The move happened with the second table page
(feature 003, research R11). Vendor-specific pieces (`VendorList`, `VendorsPage`, `VendorFormDialog`, `VendorDetailsPage` and its CSS module) stay under `sections/admin/vendors/`. A new page reuses a component from `components/` before it
writes its own; a component that is needed by one page only stays in that page's folder (YAGNI). A new
generic component is added to `components/` when a second page needs it, and the section above that
describes it is updated in the same change.

Feature 007 (1.9.0) adds `SegmentedControl` to `frontend/src/components/` (a generic single-choice control, section 3m)
and the camera scanner under `frontend/src/components/camera/` (section 3n). The inventory parts stay under
`frontend/src/sections/inventory/`: the scan field, the entries table, the count and no-match dialogs and the
evaluation table serve the inventory pages only. The camera scanner is shared by the inventory EAN field and the
lookup field of the movement editors (`sections/stock/ArticleLookupField.tsx`, section 3h).

Feature 004 (1.5.0) adds article-specific parts under `frontend/src/sections/articles/`: `Pagination`,
`ArticleFilters` (with `useReferenceLists`), `EanListField`. They stay in that folder because they serve the
article list, the advanced search and the form of this section only. `Pagination`, `formatEuro` and `ean.ts` have
since moved out (to `components/` and `frontend/src/lib/`) because other sections use them. A part moves to
`components/` when a page outside the section needs it.
`ListToolbar` is shared and gained the `filters` slot and `addHref` (section 3).

## Reference files

- Tokens and base: `frontend/src/styles/tokens.css`, `frontend/src/styles/global.css`; fonts imported in `frontend/src/main.tsx`
- Page and list: `VendorsPage.tsx` / `.module.css`, `VendorList.tsx` / `.module.css`
- Details page: `VendorDetailsPage.tsx` / `.module.css`
- Shared components (all under `frontend/src/components/`): `RowActionButton.tsx` / `.module.css`, `Button.module.css`, `Field.module.css`, `Badge.tsx` / `.module.css`,
  `ViewState.tsx` / `.module.css`, `Icons.tsx`,
  `StatusBar.tsx` / `.module.css`, `ConfirmDialog.tsx`, `HistoryList.tsx`, `BackLink.tsx`, `ListToolbar.tsx`,
  `RelatedLinks.tsx`, `formatStamp.ts`, `decimal.ts`, `Pagination.tsx` / `.module.css`, `useDecimalConfirm.tsx`,
  `AdminListPage.tsx`, `AdminDetailsPage.tsx`, helpers `frontend/src/lib/formatEuro.ts`, `formatQuantity.ts`, `ean.ts`, tree list and table styles
- Vendor-specific: `VendorFormDialog.tsx` (under `frontend/src/sections/admin/vendors/`)
- Texts: `frontend/src/i18n/de/` (merged by `frontend/src/i18n/de.ts`)
- Shell and navigation: `frontend/src/shell/` (`AppShell`, `Sidebar`, `SectionLinks`, `sections.ts`)
- Admin index tiles: `frontend/src/sections/admin/AdminPage.tsx` / `.module.css`, `useActiveCount.ts`
- Contract: `specs/002-vendor-management/contracts/ui-routes.md`
- Server-paged list, form page and EAN field (feature 004): `frontend/src/sections/articles/ArticleListPage.tsx` /
  `.module.css`, `useArticleList.ts`, `articleQuery.ts`, `ArticleFilters.tsx` / `.module.css`, `ArticleTable.tsx` /
  `.module.css`, `ArticleFormPage.tsx` / `.module.css`, `EanListField.tsx` /
  `.module.css`, `frontend/src/lib/ean.ts`, `frontend/src/lib/formatEuro.ts`, `ArticleDetailsPage.tsx`, `ArticleSearchPage.tsx`,
  `ArticleActionButtons.tsx`; collapsible section (3k): `components/Collapsible.tsx`; searchable dropdown and filter controls (3d, 3i): `SearchableSelect.tsx` /
  `.module.css`, `FilterControls.tsx` / `.module.css`; active count column: `sections/admin/vendors/VendorList.tsx`,
  `sections/admin/categories/CategoryTree.tsx`
- Contract: `specs/004-article-management/contracts/ui-routes.md`
- Stockkeeping (feature 005): `frontend/src/sections/stock/` (`MovementEditorPage.tsx` / `.module.css`, `MovementLines.tsx`,
  `ArticleLookupField.tsx`, `DeliveryHeader.tsx`, `TransferHeader.tsx`, `CorrectionHeader.tsx`, `LookupPreviewDialog.tsx`,
  `FinalizeDialog.tsx`, `StockRefusalDialog.tsx`, `CreateArticlePrompt.tsx`, `useAutosave.ts`,
  `MovementListPage.tsx`, `MovementDetailsPage.tsx`, `movementHistory.ts`), start tiles in
  `frontend/src/sections/start/StartPage.tsx` and `frontend/src/components/IndexTile.tsx`; contract
  `specs/005-stockkeeping/contracts/ui-routes.md`; tests `frontend/tests/unit/stock/` and `frontend/tests/e2e/stock-us*.spec.ts`
- Inventory (feature 007): `frontend/src/sections/inventory/` (`InventoryCapturePage.tsx` / `.module.css`, `ScanField.tsx`,
  `EntryTable.tsx`, `CountDialog.tsx` / `.module.css`, `NoMatchDialog.tsx`, `InventoryEvaluationPage.tsx` / `.module.css`,
  `EvaluationFilters.tsx` / `.module.css`, `InventoryRunHeader.tsx`, `feedbackTones.ts`, `useScanQueue.ts`,
  `useStickyFocus.ts`, `useAutoMode.ts`); `frontend/src/components/SegmentedControl.tsx` / `.module.css`; camera scanner
  (3n): `frontend/src/components/camera/` (`CameraScanButton.tsx`, `CameraScanDialog.tsx` / `.module.css`,
  `useCameraStream.ts`, `loadDetector.ts`); contract `specs/007-inventur/contracts/ui-routes.md`; tests
  `frontend/tests/unit/inventory/`, `frontend/tests/unit/camera/`, `frontend/tests/e2e/inventory-us*.spec.ts`
- Kassa (feature 010, section 3p): `frontend/src/sections/pos/` (`SalePage.tsx` / `.module.css`, `BasketLines.tsx` /
  `.module.css`, `PaymentStep.tsx` / `.module.css`, `RegisterSelectionPage.tsx` / `.module.css`, `basketReducer.ts`,
  `posMath.ts`, `useScan.ts`, `usePosApi.ts`), `frontend/src/components/NumberPad.tsx` / `.module.css`; contract
  `specs/010-pos-checkout/contracts/ui-routes.md`; tests `frontend/tests/unit/pos/`
- Receipts in the Kassa (feature 012, sections 3p and 3r): `frontend/src/sections/pos/` (`useReceiptPrint.ts`,
  `ReceiptOutcome.tsx` / `.module.css`, `ReceiptBlock.tsx` / `.module.css`); contract
  `specs/012-fiscalization-receipts/contracts/ui-routes.md`; tests `frontend/tests/unit/pos/` (`ReceiptOutcome`,
  `SalePageReceipt`)
- Card payments (feature 013, section 3r): `frontend/src/sections/pos/CardPaymentPanel.tsx` (added by feature 013), `frontend/src/sections/admin/cardTerminals/` (added by feature 013: `CardTerminalsPage.tsx`, `CardTerminalList.tsx`, `CardTerminalDetailsPage.tsx`, `AddCardTerminalDialog.tsx`, `PinReveal.tsx`, `cardTerminalHistory.ts`); contract `specs/013-card-payments-sumup/contracts/ui-routes.md`; tests `frontend/tests/unit/admin/cardTerminals/`, `frontend/tests/unit/pos/`
- Company data (feature 012, section 3u): `frontend/src/sections/admin/company/` (`CompanyProfilePage.tsx` / `.module.css`,
  `LogoDialog.tsx` / `.module.css`, `ReceiptPreview.tsx` / `.module.css`, `useCompanyProfile.ts`,
  `useCompanyComplete.ts`, `logoToPbm.ts`); the admin tile in `AdminPage.tsx`; contract
  `specs/012-fiscalization-receipts/contracts/ui-routes.md`; tests `frontend/tests/unit/company/`
- Printers (feature 011, section 3q): `frontend/src/sections/printers/` (admin list and details page, printer page, queue and
  clear dialog, certificate dialog, install command box), start page card in `frontend/src/sections/start/StartPage.tsx`; the Bondrucker field of the Kasse form in `frontend/src/sections/admin/registers/RegisterFormDialog.tsx` (feature 012);
  contract `specs/011-printer-selection/contracts/ui-routes.md`; tests `frontend/tests/unit/printers/`,
  `frontend/tests/e2e/printers-us*.spec.ts`
- Customers (feature 015, sections 3a, 3d, 3e, 3o, 3s): `frontend/src/sections/customers/` (`CustomerListPage.tsx`,
  `CustomerTable.tsx`, `CustomerFilters.tsx`, `CustomerDetailsPage.tsx`, `CustomerFormPage.tsx` with their `.module.css`);
  the customer bar, the search dialog and the line dialog of the Kassa in `frontend/src/sections/pos/`; contract
  `specs/015-customer-management/contracts/ui-routes.md`; tests `frontend/tests/e2e/customers-us*.spec.ts`
- Tests: `frontend/tests/unit/vendors/`, `frontend/tests/e2e/vendors-us*.spec.ts`; articles:
  `frontend/tests/unit/articles/`, `frontend/tests/e2e/articles-us*.spec.ts`
