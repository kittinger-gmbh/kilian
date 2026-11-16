<!--
Kilian Design System: the product layer on top of kittinger.md (same folder). It adds Kilian's
context, shell, page patterns, colour mapping, glossary and named exceptions. The implemented detail
of every pattern is in ../design-guidelines.md. Order of precedence: kittinger.md, this file,
design-guidelines.md.
-->

# Kilian Design System

**Version**: 1.0.0 | **Established**: 2026-11-16 | **Last Amended**: 2026-11-16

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
  (text, muted, accent and every tone on canvas, surface and its tint; white on every filled colour;
  the control border on canvas and surface).

## 3. Shell

- **Header** (canvas, 1 px bottom border): logo, the section tabs with icon and label, the user menu.
  The current tab is accent-coloured, semibold and has a 3 px accent line below it.
- **Sidebar** (sunken surface, from 768 px, 16 rem): the links of the current section. The current
  link has the accent tint as a pill, accent text and weight 600; hover is the tint alone.
- **Main**: the only scrolling container from 768 px. Padding `--space-4` on phones, `--space-6` from
  768 px. Content is at most 96 rem wide. Sticky action bars and the toast sit inside it;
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

Badges:

| Text                                               | Tone    |
| -------------------------------------------------- | ------- |
| "Deaktiviert", "Nicht für Artikel wählbar", "Haupt-EAN", "Eigene EAN", "angepasst", "Bewertung", "EK netto", "Rücknahme", "Geschlossen" | neutral |
| "Offen" (a draft movement, an open run, an open register) | info |
| "Abgeschlossen", "Ausgebucht"                      | success |
| "Tagesabschluss fehlt"                             | warning |
| "Storniert"                                        | danger  |
| "Neu" (2 s after a scan)                           | accent outline, semibold |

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
| Table (7.6)                | `ListTable.module.css`; `SortButton`; `FilterControls`; `RangeFilter`; `Pagination` |
| View states (7.7)          | `ViewState` (loading, empty, no match, error)                                 |
| Messages (7.8)             | `StatusBar`; inline alerts of dialogs and forms                               |
| Dialog (7.9)               | `ConfirmDialog`; `FormDialog.module.css`; the camera layer                    |
| Navigation (7.10)          | `shell/` (`Header`, `MainNav`, `Sidebar`, `SectionLinks`, `PhoneMenu`); `BackLink`; `Collapsible` |
| Icons (7.11)               | `Icons.tsx`                                                                   |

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

## 8. Named exceptions

| Exception                                                        | Rule (kittinger.md)        | Reason                                                                 |
| ---------------------------------------------------------------- | -------------------------- | ---------------------------------------------------------------------- |
| Sort button 32 x 32 px in a table's filter row                   | 4, control sizes           | The article table holds a control and a sort button in every column at 1280 px; 32 px is above the 24 px minimum; 44 px on phones |
| Filter controls 36 px in a table's filter row                    | 4, control sizes           | Same row; `--control-sm`                                               |
| The camera scanner is a full-screen layer, not a native dialog   | 7.9                        | The live image fills the page; it has the same focus trap and Escape handling, and the toast must stay above it |
| The Kassa selects a register tile with a tap and opens it with a second | 7.5                 | The selected register is confirmed before money is involved            |
| No bottom navigation on phones                                   | none (considered)          | Section 3                                                              |
| Success toast stays 6 s instead of 3 to 5 s                      | 7.8 sets 6 s               | Messages name the record and are read while scanning                   |

## 9. Conformance

State of the implementation against this document on 2026-11-16 (Kilian after feature 010). Each gap
is closed by code and by the matching change of design-guidelines.md in one pull request; the row is
removed then.

| Gap                                                                                                   | Rule              |
| ----------------------------------------------------------------------------------------------------- | ----------------- |
| `tokens.css` has only colours; no primitives, no surface, control border, type, space, radius, shadow, layer or motion tokens | K 2.1, 3 to 5 |
| System font stack; headings at browser defaults; twelve different font sizes in the modules            | K 3               |
| Form fields and selects use the decorative border (1.4 : 1) as their boundary in about fifty places    | K 2.2, WCAG 1.4.11 |
| Radii of 0.25 rem, 0.375 rem, 0.5 rem, 4 px and 6 px are mixed on the same kinds of element            | K 4               |
| Disabled controls use opacity 0.5, 0.55, 0.6 and 0.7                                                   | K 6               |
| Literal overlay and shadow colours in the modules; z-index values without a scale                     | K 2.1, 4          |
| Buttons are drawn again in most modules; no shared button or field styles; `visuallyHidden` is copied into six modules | K 7.1, 7.2 |
| Row actions are outlined in four colours; the add button is an icon-only green button; "Abschließen" is green | K 7.1, section 4 |
| Everything sits on the canvas: tables, tiles and dialogs have no surface; the sidebar's current link is marked by colour and weight only | K 2.2, 7.5, 7.6, section 3 |
| All badges are neutral                                                                                 | K 7.4, section 4  |
| Loading, empty and error states are plain paragraphs                                                   | K 7.7             |
| The toast does not wait while hovered or focused                                                       | K 7.8             |
| The Kassa hard-codes its 56 px targets                                                                 | K 4, section 2    |
| The contrast test covers the green and rust pairs only; the guidelines name WCAG 2.1                   | K 9, section 2    |

("K" is kittinger.md.)

**Changelog**: 1.0.0 (2026-11-16) first version.
