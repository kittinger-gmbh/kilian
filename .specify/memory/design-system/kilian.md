<!--
Kilian Design System: the product layer on top of kittinger.md (same folder). It adds Kilian's
context, shell, page patterns, colour mapping, glossary and named exceptions. The implemented detail
of every pattern is in ../design-guidelines.md. Order of precedence: kittinger.md, this file,
design-guidelines.md.
-->

# Kilian Design System

**Version**: 1.5.0 | **Established**: 2026-11-16 | **Last Amended**: 2026-12-26

**Builds on**: [Kittinger Design System](kittinger.md) 1.0.0. Everything there applies. This file
says how Kilian uses it and where Kilian is allowed to differ.

**Pattern reference**: [design-guidelines.md](../design-guidelines.md) describes every implemented
page and component in detail (sizes, texts, ARIA, tests). It is changed in the same pull request as
the code. Where it still differs from this file, this file is the target and section 9 lists the gap.

## 1. Product context

Kilian is the stock-keeping and point-of-sale application of the shop. A handful of people use it
every working day; they are trained and fast, and they are interrupted often.

| Situation      | Device                                  | Input                         | What matters                                          |
| -------------- | --------------------------------------- | ----------------------------- | ----------------------------------------------------- |
| **Back office** | Desktop, 1280 px and wider              | Keyboard, mouse, hand scanner | Density, scanning long tables, filters, keyboard flow |
| **Counter**    | Touch screen, 1024 px and wider         | Touch, hand scanner           | Large targets, large figures, no keyboard popping up  |
| **Stock room** | Phone from 360 px, sometimes one-handed | Touch, camera scanner         | One column, the scan field always in focus, sound     |

Consequences:

- Every page works in all three situations; none is desktop only.
- Speed for the trained person wins over explanation for the first-time person, as long as nothing
  becomes ambiguous: no onboarding, no tours, but complete labels and states.
- A scan is the most frequent input. A page with a scan field keeps the focus in it, never disables
  it, and answers every scan with one message and one tone (sound is an extra cue, never the only one).
- Stock and money are changed here. Every change is confirmed, attributed and visible in a history;
  concurrent edits are detected and reported, never overwritten silently.

## 2. Tokens and fonts

- **Token file**: `frontend/src/styles/tokens.css` holds the primitives (`--kt-*`) and the semantic
  tokens of kittinger.md sections 2 to 5. It is the only place with literal values. Base styles
  (fonts, headings, links, focus, reduced motion, utilities) are in `frontend/src/styles/global.css`.
- **Fonts**: Inter and Fraunces are npm packages (`@fontsource-variable/inter`,
  `@fontsource-variable/fraunces`), imported once in `main.tsx`, so Vite serves them from Kilian's own
  origin and the Content Security Policy needs no font host. Justification for the two dependencies
  (constitution, Principle II): a brand typeface is part of the company identity and makes the
  application look the same on the Windows counter PC, the iPhone and the Android phone; the rejected
  alternative, the system font stack, looks different on each and has no character. They are fonts,
  not code: no runtime, no attack surface beyond a static file.
- **Density**: the Kassa pages set `data-density="touch"` on their root; all other pages use the
  default density. Components read `--control-height` and never hard-code 44 or 56 px.
- **Tests**: `tests/unit/vendors/colourTokens.test.ts` measures the colour pairs that carry meaning
  (text, muted, accent and every tone on canvas, surface and banding colour; text and muted on the sunken
  surface; every tone on its tint; white on every filled colour and its hover and pressed step; the control
  border on canvas, surface and sunken surface).

## 3. Shell

- **Header** (canvas, 1 px bottom border): logo, the section tabs with icon and label, the user menu.
  The current tab is accent-coloured, semibold and has a 3 px accent line below it.
- **Sidebar** (sunken surface, from 768 px, 16 rem): the links of the current section. The current
  link has the accent tint as a pill, accent text and weight 600; hover is the tint alone.
- **Main**: the only scrolling container from 768 px. Padding `--space-4` on phones and up to 1439 px, `--space-6` from
  1440 px (the article list needs the room at 1280 px). Content is at most 96 rem wide. Sticky action bars and the toast sit inside it;
  `scroll-padding-bottom` keeps a focused control above them.
- **Phone** (below 768 px): the header keeps the logo icon, the section title and the menu button; the
  menu lists the sections with the current section's links indented below it. Kilian keeps the menu
  instead of a bottom navigation bar because the bottom edge already holds the sticky action bar of
  editors and the Kassa, and the toast.
- **Titles**: `h1` in the display face, `--text-2xl`, no top margin; the document title is
  "{page} – KILIAN".

## 4. Colour mapping

Kilian's use of the meanings of kittinger.md section 2.3:

| Action or state                                        | Component                          | Tone                |
| ------------------------------------------------------ | ---------------------------------- | ------------------- |
| Add a record (the primary action of a list page)       | Primary button, plus icon and text from 768 px | accent |
| Save, finalize ("Abschließen"), pay, open the register | Primary button                     | accent              |
| Cancel, reset filters, secondary tools                 | Secondary button                   | accent              |
| Edit a row                                             | Quiet icon button, pencil          | blue                |
| Deactivate, close a run                                | Quiet icon button, pause           | accent              |
| Reactivate, reopen                                     | Quiet icon button, arrow           | green               |
| Delete a row, remove a line, discard                   | Quiet icon button or danger button | red                 |
| Print, other row tools                                 | Quiet icon button                  | blue or neutral     |
| Confirm button of a dialog                             | Filled                             | red for delete, discard and booking; green for reactivate and reopen; accent otherwise |

Row actions keep their learned colours, but as quiet buttons: the colour is on the icon, there is no
border, and the tint appears on hover and focus. A row of data stays calm and the eye finds the name
first.

Badges (the `Badge` component; every badge text in the code):

| Text                                               | Tone    |
| -------------------------------------------------- | ------- |
| "Deaktiviert", "Nicht für Artikel wählbar", "Haupt-EAN", "Eigene EAN", "wird Haupt-EAN", "Fest" (a fixed movement reason), "Wieder geöffnet" (a reopened day closing), "angepasst", "Bewertung", "EK netto", "Geschlossen" (an inventory run), "Nicht verbunden", "Noch nicht eingerichtet", "Standarddrucker" (printers) | neutral |
| "Offen" (a draft movement, an open inventory run)  | info    |
| "Abgeschlossen" (a movement), "Ausgebucht" (an inventory run), "Bereit" (a printer) | success |
| "Pausiert", "Keine Etiketten" (printer statuses)   | warning |
| "Storniert" (a reverted movement, a cancelled transaction), "Ausgeschaltet", "Fehler – {Meldung}" (printer statuses) | danger  |
| "Neu" (2 s after a scan)                           | accent outline, semibold |

The warning tone is used by the printer statuses "Pausiert" and "Keine Etiketten" and by the amber certificate
line of a printer ("Zertifikat läuft am {Datum} ab."). "Rücknahme" (a return line in the basket) is an outline pill
drawn by `BasketLines`, not a `Badge`. "Tagesabschluss für {Datum} fehlt" is an amber status line with an
alert icon in the register tile (and a banner on the sales page), not a badge; the status of an open
register is a text line with an icon too.

## 5. Page patterns

Each pattern has one reference implementation; a new page copies it. The section numbers are those of
design-guidelines.md.

| Pattern                     | Reference                         | Section | Use it for                                          |
| --------------------------- | --------------------------------- | ------- | --------------------------------------------------- |
| List page                   | `VendorsPage`                     | 3       | Master data that loads at once                      |
| Tree list                   | `CategoryTree`                    | 3b      | Two-level master data                               |
| Server-paged list           | `ArticleListPage`                 | 3d, 3o  | Large data: filters at the columns, sort, paging, state in the address |
| Details page                | `VendorDetailsPage`               | 3a, 3k  | One record: facts, stamps, related data, history    |
| Form dialog                 | `VendorFormDialog`                | 5       | Up to about six fixed fields                        |
| Form page                   | `ArticleFormPage`                 | 3e, 3f  | Own address, many fields or a variable list         |
| Editor with lines           | `MovementEditorPage`              | 3h      | A draft with lines, autosave and a sticky action bar |
| Capture page                | `InventoryCapturePage`            | 3l, 3n  | Scan after scan into a list                         |
| Evaluation table            | `InventoryEvaluationPage`         | 3m      | Grouped figures with a view switch and a summary    |
| Section index               | `AdminPage`, `StartPage`          | 3c      | Tiles to the pages of a section                     |
| Touch screen                | `SalePage`                        | 3p      | The Kassa: 56 px targets, two columns from 1024 px  |
| Read-only status page       | `PrinterPage`                     | 3q      | One printer's status and queue for every user, no setup |
| Start card                  | `PrinterCard` (bottom of `StartPage`) | 3q, 3c | A short list of rows with status, on the sunken surface |
| Till customer bar           | `SalePage` (customer bar, search dialog) | 3s, 3p | The linked customer and its discount above the basket; locked during a card payment (feature 015) |

Customer pages (feature 015) use the patterns above with the differences named in `design-guidelines.md`: list and form as
3d and 3e, details as 3a, the admin tiles as 3c, the sort as 3o. Section 3s is an addition to the till pattern (3p), not a
named exception (section 8).

Rules that hold for all of them:

- **Page frame**: back link (details and edit pages), `h1` with its badge, the page actions on the
  right of the title, then the content. One primary button per page.
- **Tables** sit in a card; names are links; row actions are quiet icon buttons at the right; numbers
  are right-aligned tabular figures; below 768 px rows are cards.
- **View states** come from the shared `ViewState` component (kittinger.md section 7.7): skeleton after
  300 ms, empty state with icon, title, sentence and action, no-match state with the reset action,
  error with retry. The German texts stay those of `de.ts`.
- **Feedback** goes to the toast (`StatusBar`); a failure inside a dialog or form stays there as an
  inline alert.
- **Confirmation** before every delete, state change and finalize (`ConfirmDialog`).
- **Addresses**: every page, filter, sort and page number has one; Back returns to the list as it was.

## 6. Components

Shared components live in `frontend/src/components/`; a component used by one section stays in that
section until a second one needs it.

| Role (kittinger.md)        | Kilian component                                                              |
| -------------------------- | ----------------------------------------------------------------------------- |
| Button (7.1)               | `Button.module.css` (classes `button`, `primary`, `secondary`, `quiet`, `danger`, composed by every module that draws a button); `RowActionButton` for quiet icon buttons |
| Form field (7.2)           | `Field.module.css` (label, input, hint, error, composed by `FormDialog.module.css` and the form pages); `SearchableSelect`; `EanListField`; `NumberPad` |
| Selection (7.3)            | Switch in `ListToolbar`; `SegmentedControl`; native radios and checkboxes     |
| Badge (7.4)                | `Badge` with `tone`                                                           |
| Card and tile (7.5)        | `IndexTile`; register tiles                                                   |
| Table (7.6)                | `ListTable.module.css`; `SortButton`; `FilterControls`; `RangeFilter`; `Pagination` (in `components/`, shared by the article list, the search and the inventory) |
| View states (7.7)          | `ViewState` (loading, empty, no match, error)                                 |
| Messages (7.8)             | `StatusBar`; inline alerts of dialogs and forms                               |
| Dialog (7.9)               | `ConfirmDialog`; `FormDialog.module.css`; the camera layer                    |
| Navigation (7.10)          | `shell/` (`Header`, `MainNav`, `Sidebar`, `SectionLinks`, `PhoneMenu`); `BackLink`; `Collapsible` |
| Icons (7.11)               | `Icons.tsx`                                                                   |
| Copy box (monospace, read-only) | `InstallCommand` (sections/admin/printers): the install command of a printer with "Kopieren" (3q) |

## 7. Glossary

These German terms are fixed. The API and the code use the English word.

| German              | English (code)   | Note                                             |
| ------------------- | ---------------- | ------------------------------------------------ |
| Artikel             | article          |                                                  |
| Lieferant           | vendor           |                                                  |
| Kategorie           | category         | "Unterkategorie" for the second level            |
| Lagerort            | stock location   |                                                  |
| Lagerbewegung       | stock movement   | Kinds: Lieferung, Umlagerung, Korrektur, Storno  |
| Bestand             | stock            |                                                  |
| Inventur            | inventory run    | States: offen, geschlossen, ausgebucht           |
| Kassa               | register, POS    | Austrian usage; never "Kasse"                    |
| Verkauf             | sale             | "Rücknahme" for a return line                    |
| Tagesabschluss      | day closing      |                                                  |
| EK netto, VK brutto | buying price, selling price | Always with "netto" and "brutto"      |
| Kalkulation         | calculation factor |                                                |
| Etikett             | label            |                                                  |
| Deaktivieren, Reaktivieren | deactivate, reactivate | Reversible; "Löschen" is final         |
| Drucker             | printer          | Type "Etikettendrucker" (label), model LW450     |
| Standarddrucker     | default printer  | One per type; the text badge of the default printer |
| Warteschlange       | queue            | The jobs KILIAN handed to a printer: "Wartet", "Druckt", "Fehler" |
| Zugang erneuern     | renew certificate | New certificate of a printer's installation ("Zertifikat hochladen") |
| Zugang entziehen    | withdraw access  | The installation can no longer print; its certificate is removed |
| Bar-Anteil          | cash part        | The cash share of a split card and cash payment; the rest goes to the card |
| Kartenterminal      | card terminal    | A SumUp Solo paired with KILIAN; status: Online, Nicht erreichbar, Beschäftigt, Menüsperre nicht aktiv, Deaktiviert |
| Kartenzahlung       | card payment     | One attempt to charge an amount on a terminal; ends successful, failed, aborted or unclear |
| Kopplungscode       | pairing code     | Shown by the terminal (API connection), valid for 5 minutes |
| Menüsperre          | menu lock        | The terminal's menu is locked with a PIN so that staff cannot change it; required for card payments |
| Menü-PIN            | menu PIN         | The PIN of the menu lock, generated by KILIAN and shown to Admins on demand |
| Kartenerstattung    | card refund      | Refund of a card sale to the card on a Storno ("Karte −{Betrag} (Erstattung)") |
| Kunde               | customer         | A person who buys regularly; "Kunden" is the section; "Deaktiviert" and "Anonymisiert" are states |
| Kundenkarte         | customer card    | The card a customer carries; printed as a label (006) or generated by KILIAN |
| Kartennummer        | card number      | The 13-digit EAN of a customer card, prefix 2147391, grouped "2147391 12345 6" |
| Rabattstufe         | discount level   | A named percentage (0–100 %) assigned to customers; one may be the default for new customers |
| Kundenrabatt        | customer discount | The customer's percentage as the default line discount ("10 % Kundenrabatt"); the cashier can replace it; "kein Kundenrabatt" marks an excluded line or category |
| Anonymisieren       | anonymise        | Irreversibly wipes a customer's personal data, also from the history; the sales stay as "Anonymisierter Kunde Nr. {n}" |
| Aufbewahrungsfrist  | retention period | Three years without a sale (counted from the last linked sale, or from creation); then the customer is anonymised or deleted automatically |
| Bondrucker          | receipt printer  | Printer type for receipts, model TSP143; several registers may share one |
| Belegdruck          | receipt print    | Printing a receipt, original or copy, automatic or on request |
| fiskaltrust-Verbindung | fiskaltrust connection | Read-only status of the fiskaltrust cloud cashbox: "Nicht eingerichtet", "Verbunden", "Zugangsdaten abgelehnt", "Nicht erreichbar"; replaces "Middleware-Verbindung" (2026-12-04) |
| Sonderbeleg         | special receipt  | Signed receipt without money: start, null, monthly, yearly or stop receipt |
| Tagesbericht        | day report       | Unsigned report printed when a day closes with "Tagesbericht drucken" |
| Kommissionsware     | commission goods | Articles sold for a consignor without buying them: no stock, not counted in an Inventur. The built-in category "Kommissionsware" and its subcategories; code `isCommission` |
| freier Preis        | free price       | The selling price of a commission article without a stored one ("freier Preis" in lists); the cashier enters it at the till, for that line only |
| Verrechnungskonto   | clearing account | Account 3000–3999 without tax rate, for commission goods only (code `clearing`); its amounts are shown as "Verrechnung (ohne USt)", not as turnover |

## 8. Named exceptions

| Exception                                                        | Rule (kittinger.md)        | Reason                                                                 |
| ---------------------------------------------------------------- | -------------------------- | ---------------------------------------------------------------------- |
| Sort button 32 x 32 px in a table's filter row                   | 4, control sizes           | The article table holds a control and a sort button in every column at 1280 px; 32 px is above the 24 px minimum; 44 px on phones |
| Filter controls 36 px in a table's filter row                    | 4, control sizes           | Same row; `--control-sm`                                               |
| The camera scanner is a full-screen layer, not a native dialog   | 7.9                        | The live image fills the page; it has the same focus trap and Escape handling, and the toast must stay above it |
| The Kassa selects a register tile with a tap and opens it with a second | 7.5                 | The selected register is confirmed before money is involved            |
| No bottom navigation on phones                                   | none (considered)          | Section 3                                                              |

## 9. Conformance

State of the implementation against this document on 2026-11-17 (Kilian after the design system
implementation). Each gap is closed by code and by the matching change of design-guidelines.md in one
pull request; the row is removed then.

| Gap                                                                                                   | Rule              |
| ----------------------------------------------------------------------------------------------------- | ----------------- |
| The buttons of the shell (menu button, close, "Abmelden") draw their own outline look and fill solid on hover instead of composing `Button.module.css`; `Pagination` draws its own neutral shape | K 7.1 |
| Neutral outline controls (pagination, sort button, segmented control, camera button) are drawn by hand in the control border; kittinger.md has no neutral button variant | K 7.1 |
| Five form modules (`FormDialog`, `ArticleFormPage`, `ArticleSearchDialog`, `LabelPrintDialog`, `BulkLabelPrintDialog`) repeat the declarations of `Button.module.css` through `.actions button`, and about eight modules repeat those of `Field.module.css` `.input` through element selectors; they are aligned by hand, not composed | K 7.1, 7.2 |
| `CameraScanDialog` has literal overlay colours (the dim around the frame, the green and red tint, the white tint); the logo has its own type sizes and `BasketLines` a literal 0.4 s highlight transition | K 2.1, 3, 5 |
| "Rücknahme" in the basket is an outline pill drawn by `BasketLines`, not a `Badge`                       | K 7.4             |
| Some states are plain text, not `ViewState`: the no-match and "only deactivated" text under a table's filter row, "Keine." in details, basket and line lists, and "Keine Treffer." in a dropdown (the filters and the table must stay in view; a person has to decide whether kittinger.md 7.7 allows this) | K 7.7 |

("K" is kittinger.md.)

**Changelog**: 1.4.0 (2026-12-05) replaces the glossary term "Middleware-Verbindung" by "fiskaltrust-Verbindung" (feature 012, T136). 1.2.0 (2026-11-27) adds the printers of feature 011: the printer status badges and their tones (section 4,
where the warning tone now has uses); the printer page and the start card as page patterns (section 5, guideline 3q); the
install command box as a component (section 6); the glossary terms Drucker, Standarddrucker, Warteschlange, Zugang erneuern
and Zugang entziehen (section 7). 1.1.0 (2026-11-17) the implementation of the design system is in the code: section 9 lists
the remaining gaps (the rows of the tokens, fonts, control border, radii, disabled opacity, row actions, surfaces,
badges, toast, Kassa density and contrast test are closed); section 4 lists every badge text of the code and says
what "Rücknahme" and "Tagesabschluss fehlt" are instead; section 8 drops the toast exception, because 6 s is the
rule of kittinger.md 7.8; section 6 names `Pagination` in `sections/articles/`. 1.4.0 (2026-12-11) adds the customer glossary terms (section 7), the till customer bar pattern (section 5, 3s) and the customer page notes (feature 015); no named exception. 1.0.0 (2026-11-16) first version.
