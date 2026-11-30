<!--
Kittinger Design System: the company layer. It is product-neutral and binding for every Kittinger
application. Kilian's product layer is kilian.md in this folder; Kilian's implemented patterns are
described in ../design-guidelines.md. Order of precedence: this file, then kilian.md, then
design-guidelines.md.
-->

# Kittinger Design System

**Version**: 1.0.0 | **Established**: 2026-11-16 | **Last Amended**: 2026-11-16

**Scope**: every user interface built for Kittinger (web applications first). **Language of the
interfaces**: German (Austria). **Language of this document**: English.

**Sources**: the Kilian application as of 2026-11-16 (the rust and wood identity of its logo, its
tokens and its vendor page), cross-checked against WCAG 2.2 AA, the WAI-ARIA Authoring Practices and
the rule set of the `ui-ux-pro-max` skill (accessibility, touch and interaction, layout, typography
and colour, motion, forms and feedback, navigation). Where a rule below comes from that rule set its
id is given in brackets, for example (`primary-action`).

Keywords MUST, SHOULD and MUST NOT are used as in RFC 2119.

## 1. Brand foundation

Kittinger is a family business for gifts and decoration. Its tools are used all day by a few people
who know the shop well: at a desk, at the counter on a touch screen, and in the stock room on a
phone with a scanner. The logo is carved wood tiles with a hand-written word mark. The interface
takes its character from that: warm material, careful work, nothing loud.

| Attribute    | Means in the interface                                                                      |
| ------------ | ------------------------------------------------------------------------------------------- |
| **Warm**     | Warm neutrals instead of grey; one accent, the rust of the logo; a serif for titles.         |
| **Careful**  | Aligned figures, consistent spacing, complete states (loading, empty, error) on every page.  |
| **Calm**     | One primary action per screen; colour only where it means something; little motion.          |
| **Honest**   | Plain German sentences; errors say what happened and what to do; nothing is hidden by a UI.  |
| **Reliable** | The same pattern for the same job everywhere; input is never lost; every change is confirmed. |

### 1.1 Design principles

Use these to decide when a rule below does not cover a case. Earlier principles win.

1. **Usable by everyone.** WCAG 2.2 AA is the floor, not the goal. Keyboard, touch, scanner and
   screen reader are equal ways to work.
2. **Content is the interface.** Data, labels and actions come first; decoration that does not help
   reading is left out.
3. **One job, one pattern.** A new screen reuses an existing pattern before it invents one. A new
   pattern is added to the system, not to a page.
4. **One primary action.** Each screen or dialog has at most one filled primary button; everything
   else is visibly subordinate (`primary-action`).
5. **Forgive mistakes.** Destructive actions are confirmed and separated, drafts are saved, a failed
   request keeps what was typed and offers a retry (`error-recovery`, `form-autosave`).
6. **Colour carries meaning.** The accent marks action and navigation; green, amber, red and blue mark
   status. Colour is never the only cue (`color-not-only`).
7. **Fast and steady.** Feedback within 100 ms, no layout jumps when data arrives, motion only to
   show cause and effect (`content-jumping`, `motion-meaning`).

### 1.2 Logo

- The word mark and the icon are used unchanged: no recolouring, no effects, no rotation. Clear space
  on every side is at least half the icon height.
- Minimum height: 32 px for the icon, 40 px for the full logo.
- The logo sits on the canvas or the surface colour (section 2.2), never on a tinted or filled
  background.
- The orange wood colour of the logo tiles (about `#D4700F`) belongs to the logo. It is not a UI
  colour: it reaches only 3.2 : 1 on the canvas.

## 2. Colour

### 2.1 Architecture

Tokens are CSS custom properties in three layers (`color-semantic`):

1. **Primitive**: raw values, named by hue and step (`--kt-rust-600`). Never used in components.
2. **Semantic**: purpose names that point at primitives (`--color-brand`). Components use only these.
   A theme (a later dark theme) is a second set of semantic values.
3. **Component**: optional, for a component with several parts that must change together
   (`--control-height`). Defined on the component or a density scope, pointing at semantic tokens.

Rules:

- A product has one token file. It is the only place where a colour value, a font name, a shadow or a
  duration is written. Components MUST NOT contain literal colours; the neutral overlays use the
  overlay tokens of section 2.2.
- Every colour token carries its measured contrast (WCAG relative luminance) in a comment.
- A new colour is added as a primitive plus a semantic token with its contrast, never as a literal.

### 2.2 Palette

Primitives (prefix `--kt-`, steps as in common ramps; only the steps in use are defined):

| Ramp      | Steps                                                                                                         |
| --------- | ------------------------------------------------------------------------------------------------------------- |
| `sand`    | 0 `#FFFDFB`, 50 `#F8F6F5`, 100 `#F6F2EF`, 200 `#EEE9E5`, 300 `#D7CFC9`, 500 `#8F8078`, 700 `#6B584E`, 900 `#2E1D14` |
| `rust`    | 100 `#FAE8DE`, 600 `#96441B`, 700 `#7A3716`, 800 `#5F2A10`                                                     |
| `green`   | 100 `#E4F2E7`, 600 `#2E6B3E`, 700 `#225430`                                                                    |
| `blue`    | 100 `#E2ECFA`, 600 `#1E54A0`                                                                                   |
| `amber`   | 100 `#FFF0D0`, 600 `#8A5A00`                                                                                   |
| `red`     | 100 `#FCE8E6`, 600 `#B22222`, 700 `#8E1B1B`                                                                    |

Semantic tokens. Contrast is given on the canvas / on the surface.

| Token                    | Primitive   | Role                                                                                   | Contrast          |
| ------------------------ | ----------- | -------------------------------------------------------------------------------------- | ----------------- |
| `--color-bg`             | sand-50     | Canvas: the page behind everything                                                     |                   |
| `--color-surface`        | sand-0      | Raised surface: tables, cards, tiles, dialogs, popovers, form fields                   |                   |
| `--color-surface-sunken` | sand-200    | Sunken surface: sidebar, table header, read-only blocks                                |                   |
| `--color-row-alt`        | sand-100    | Banding of every second row on the surface                                             |                   |
| `--color-border`         | sand-300    | Separators and container outlines. Decorative, never the only cue                      | 1.4 : 1           |
| `--color-border-control` | sand-500    | Boundary of form controls and outline buttons in the neutral tone (WCAG 1.4.11)        | 3.5 / 3.7 : 1     |
| `--color-text`           | sand-900    | Text                                                                                   | 15.0 / 15.9 : 1   |
| `--color-text-muted`     | sand-700    | Secondary text, table headers, hints                                                   | 6.2 / 6.6 : 1     |
| `--color-brand`          | rust-600    | The accent: primary buttons, links, current navigation, focus ring, selected controls  | 6.2 / 6.6 : 1     |
| `--color-brand-hover`    | rust-700    | Hover of filled accent                                                                 | white on it 8.8   |
| `--color-brand-active`   | rust-800    | Pressed filled accent                                                                  | white on it 11.5  |
| `--color-brand-bg`       | rust-100    | Accent tint: hover of quiet controls, selected rows and tiles                          | rust on it 5.6    |
| `--color-on-brand`       | `#FFFFFF`   | Text and icons on filled accent, green and red                                         | 6.7 on rust       |
| `--color-info`           | blue-600    | Information                                                                            | 6.9 / 7.3 : 1     |
| `--color-success`        | green-600   | Success, positive status                                                               | 5.9 / 6.3 : 1     |
| `--color-success-hover`  | green-700   | Hover of filled green                                                                  | white on it 8.8   |
| `--color-warning`        | amber-600   | Warning, conflict                                                                      | 5.5 / 5.8 : 1     |
| `--color-danger`         | red-600     | Error, destructive action                                                              | 6.2 / 6.6 : 1     |
| `--color-danger-hover`   | red-700     | Hover of filled red                                                                    | white on it 9.0   |
| `--color-info-bg`, `--color-success-bg`, `--color-warning-bg`, `--color-danger-bg` | the 100 steps | Tints for messages, badges and hover of quiet controls | tone on its tint >= 5.2 : 1 |
| `--color-overlay`        | sand-900 at 40 % | Backdrop behind dialogs                                                            |                   |
| `--color-overlay-hover`  | sand-900 at 8 %  | Hover of a transparent control on a tinted surface                                 |                   |

Text in `--color-text` reaches at least 13.4 : 1 on every surface and tint; `--color-text-muted` and
every tone reach at least 4.9 : 1 on every surface and tint. Tones are not used as text on the sunken
surface except `--color-text` and `--color-text-muted`.

### 2.3 Meaning

| Meaning                                         | Colour                         |
| ----------------------------------------------- | ------------------------------ |
| Primary action of a screen or dialog            | filled accent                  |
| Other actions                                   | outline or quiet, accent tone  |
| Navigation state, links, focus, selected control | accent                        |
| Destructive action (delete, discard, cannot be undone) | red; filled only on the confirm button of its dialog |
| Success message, positive status                | green                          |
| Warning, conflict, something needs attention    | amber; never on a button       |
| Error, invalid input                            | red                            |
| Neutral information, hint                       | blue or muted text             |

- A screen has one filled accent button. Green and red are filled only on the confirm button of a
  confirmation dialog whose consequence they name (restore: green, destroy: red).
- Every status is text, and where space allows an icon, in addition to its colour.
- The accent is exactly `--color-brand`. A near miss (the amber tone) MUST NOT stand in for it.

### 2.4 Themes

There is one theme, light. The semantic layer is what a dark theme would replace; it is designed as a
whole (desaturated tones, contrast measured again; `color-dark-mode`) and MUST NOT be added piece by
piece.

## 3. Typography

| Token            | Value                                                              | Use                                           |
| ---------------- | ------------------------------------------------------------------ | --------------------------------------------- |
| `--font-sans`    | `"Inter Variable", system-ui, -apple-system, "Segoe UI", sans-serif` | Everything except titles                      |
| `--font-display` | `"Fraunces Variable", Georgia, "Times New Roman", serif`           | Page titles, dialog titles, tile titles       |

- Both families are variable fonts under the SIL Open Font License, **served from the application's
  own origin** (no font CDN: no third-party request, GDPR), with `font-display: swap`, the latin
  subset, and the text face preloaded (`font-loading`, `font-preload`).
- Inter is the working face: tall x-height, clear figures, tabular figures for every number column
  (`number-tabular`). Fraunces brings the hand-made warmth of the logo into the titles; it is used at
  1.125 rem and above only, weight 600, never for running text, figures or controls.

Scale (rem; the root size is the browser's, 16 px by default, and is never set in px so text scaling
works; `dynamic-type`):

| Token         | Size      | Line height | Weight | Use                                              |
| ------------- | --------- | ----------- | ------ | ------------------------------------------------ |
| `--text-xs`   | 0.75 rem  | 1.35        | 500    | Dense badges, key captions. Never body text      |
| `--text-sm`   | 0.875 rem | 1.45        | 400    | Hints, errors, metadata, table headers, badges   |
| `--text-md`   | 1 rem     | 1.5         | 400    | Body, controls, table cells                      |
| `--text-lg`   | 1.125 rem | 1.35        | 600    | Tile titles, group titles, lead figures          |
| `--text-xl`   | 1.375 rem | 1.25        | 600    | Section titles (`h2`), dialog titles             |
| `--text-2xl`  | 1.75 rem  | 1.2         | 600    | Page title (`h1`)                                |
| `--text-3xl`  | 2.5 rem   | 1.1         | 600    | Key figures (a total at the counter)             |

- Weights: 400 text, 500 labels of controls and badges, 600 titles, names and emphasis
  (`weight-hierarchy`). No italics for emphasis; italics only mark a placeholder value.
- Headings follow the document order without skipping a level; one `h1` per page
  (`heading-hierarchy`). Titles use `text-wrap: balance`.
- Running text is at most 70 characters wide (`line-length`). Text wraps; truncation with an ellipsis
  is allowed only inside controls with a fixed width and the full text stays reachable
  (`truncation-strategy`). Long tokens wrap with `overflow-wrap: anywhere`.
- Numbers in columns, prices, quantities and timers use `font-variant-numeric: tabular-nums` and are
  right-aligned.
- Text is never smaller than 0.75 rem; text that carries information is at least 0.875 rem.

## 4. Space, size and shape

**Spacing** is a 4 px grid in rem (`spacing-scale`). Only these steps are used:

| Token        | Value    | Typical use                                        |
| ------------ | -------- | -------------------------------------------------- |
| `--space-1`  | 0.25 rem | Label to field, icon to text in a badge            |
| `--space-2`  | 0.5 rem  | Between targets, inside compact controls           |
| `--space-3`  | 0.75 rem | Cell padding, between a control and its neighbour  |
| `--space-4`  | 1 rem    | Page padding on phones, between fields, card padding |
| `--space-5`  | 1.25 rem | Dialog padding                                     |
| `--space-6`  | 1.5 rem  | Page padding from 1440 px, between blocks of a page |
| `--space-8`  | 2 rem    | Between sections                                   |
| `--space-12` | 3 rem    | Empty-state padding                                |
| `--space-16` | 4 rem    | Largest gap                                        |

Closeness shows what belongs together: the gap inside a group is smaller than the gap between groups
(`whitespace-balance`).

**Control sizes** (the height of buttons, fields and other targets):

| Token          | Value    | Use                                                                             |
| -------------- | -------- | ------------------------------------------------------------------------------- |
| `--control-sm` | 2.25 rem | 36 px. Only inside a dense row of a table (a filter row); needs 8 px to the next target |
| `--control-md` | 2.75 rem | 44 px. The default for every control                                            |
| `--control-lg` | 3.5 rem  | 56 px. Touch-first screens (a counter)                                          |

- Targets are at least 44 x 44 px with at least 8 px between them (`touch-target-size`,
  `touch-spacing`). The hard minimum is 24 x 24 px (WCAG 2.2, 2.5.8); anything between 24 and 44 px is
  a named exception in the product layer.
- A page declares its density with `data-density="touch"` on its root when it is used on a touch
  screen at arm's length; inside it `--control-height` is `--control-lg`. Everywhere else it is
  `--control-md`.

**Radius**:

| Token           | Value    | Use                                                     |
| --------------- | -------- | ------------------------------------------------------- |
| `--radius-sm`   | 0.25 rem | Small inner shapes: checkbox, key of a compact control  |
| `--radius-md`   | 0.5 rem  | Every control: buttons, fields, selects                 |
| `--radius-lg`   | 0.75 rem | Containers: cards, tiles, tables, dialogs, popovers, messages |
| `--radius-full` | 999 px   | Badges, switches, pills                                 |

**Elevation.** The style is flat: containers at rest have a 1 px border and no shadow. Shadows mark
only what floats (`elevation-consistent`). They use the text colour, so they stay warm.

| Token        | Value                                                          | Use                                   |
| ------------ | -------------------------------------------------------------- | ------------------------------------- |
| `--shadow-1` | `0 1px 2px rgb(46 29 20 / 0.08)`                               | Sticky bars over scrolling content    |
| `--shadow-2` | `0 4px 12px rgb(46 29 20 / 0.14)`                              | Popovers, dropdowns, messages         |
| `--shadow-3` | `0 12px 32px rgb(46 29 20 / 0.22)`                             | Dialogs                               |

**Layers** (`z-index-management`): `--z-sticky` 10, `--z-header` 20, `--z-popover` 30,
`--z-overlay` 40 (a full-screen layer that is not a native dialog), `--z-toast` 50. Native dialogs
live in the browser's top layer and need no z-index.

**Breakpoints** (`breakpoint-consistency`; media queries cannot read custom properties, so these are
constants): the minimum width is 360 px; **768 px** phone to tablet; **1024 px** tablet to desktop;
**1280 px** wide. Layouts are written mobile first. No page scrolls sideways at any width
(`horizontal-scroll`). Heights use `dvh` with a `vh` fallback; fixed bars respect the safe area.

## 5. Motion

| Token             | Value                         | Use                                          |
| ----------------- | ----------------------------- | -------------------------------------------- |
| `--duration-fast` | 100 ms                        | Hover, press, colour change                  |
| `--duration-base` | 160 ms                        | Toggle, fade, something leaving              |
| `--duration-slow` | 240 ms                        | Something arriving: message, dialog, popover |
| `--ease-out`      | `cubic-bezier(0.2, 0, 0, 1)`  | Arriving                                     |
| `--ease-in`       | `cubic-bezier(0.4, 0, 1, 1)`  | Leaving                                      |

- Motion shows cause and effect, nothing else (`motion-meaning`). At most one thing moves at a time.
- Only `opacity` and `transform` are animated (`transform-performance`). Leaving is faster than
  arriving (`exit-faster-than-enter`). Input is never blocked by an animation.
- `prefers-reduced-motion: reduce` removes all animation and transition globally; nothing may depend
  on an animation ending.

## 6. Interaction states

Every interactive element has all of these states, and they look different from each other
(`state-clarity`):

| State         | Rule                                                                                                   |
| ------------- | ------------------------------------------------------------------------------------------------------ |
| Hover         | Tint or darker fill, `--duration-fast`. Never the only way to reach something (`hover-vs-tap`).         |
| Pressed       | One step darker than hover.                                                                            |
| Focus-visible | `outline: 2px solid var(--color-brand); outline-offset: 2px`. MUST NOT be removed. A focused element is never hidden under a sticky bar: scrolling containers set `scroll-padding` for their bars (WCAG 2.2, 2.4.11). |
| Selected, on  | Accent tint plus a second cue: weight, a marker line, a check or `aria-pressed`/`aria-current`.          |
| Disabled      | `opacity: 0.5`, `cursor: not-allowed`, no hover. A control that is disabled for a reason the person can fix stays focusable (`aria-disabled="true"`) and names the reason in a hint linked with `aria-describedby`. |
| Busy          | The control is disabled, its label says what is happening ("Wird gespeichert …"); repeated activation is ignored (`loading-buttons`). |
| Invalid       | Red boundary, `aria-invalid="true"`, the message below it with an icon, linked with `aria-describedby`.  |
| Read-only     | Text on the sunken surface without a control boundary; different from disabled (`read-only-distinction`). |

Clickable elements show `cursor: pointer`. Controls set `touch-action: manipulation`.

## 7. Components

A product implements these once and reuses them. Names are the roles; a product may name its
components differently.

### 7.1 Button

| Variant       | Look                                                          | Use                                                  |
| ------------- | ------------------------------------------------------------- | ---------------------------------------------------- |
| **Primary**   | Filled accent, white text, weight 500                          | The one main action of a screen or dialog            |
| **Secondary** | Surface fill, 1 px accent border, accent text                  | Other actions next to a primary ("Abbrechen")        |
| **Quiet**     | No border, no fill, tone-coloured text or icon; tint on hover  | Repeated actions (per row), toolbar tools            |
| **Danger**    | Secondary in red; filled red on the confirm button of its dialog | Delete, discard                                    |

- Height `--control-height`, horizontal padding `--space-4`, radius `--radius-md`, gap to an icon
  `--space-2`. An icon-only button is square.
- The label is a verb, or verb plus object when the object is not obvious ("Speichern", "Lieferant
  anlegen"). The primary action of a page carries its text from 768 px; below that it may be
  icon-only.
- Every icon-only button has an accessible name that names the object and a tooltip with the same
  text (`aria-labels`).
- Order in a group: primary first, then secondary; a destructive action is separated from the others
  (last, or on the other side) (`destructive-emphasis`).

### 7.2 Form field

- Visible label above the field, weight 500 (`input-labels`). A placeholder is an example, never the
  label. A hint stays visible below the field (`input-helper-text`).
- Fields are required unless marked: an optional field has "(optional)" after its label.
- Field: surface fill, 1 px `--color-border-control`, `--radius-md`, height `--control-height`,
  padding `--space-2` `--space-3`. Focus: the focus ring.
- Validation: on submit; after a failed submit also when a field is left. The message says what is
  wrong and what to do, sits below its field in red with an alert icon and is linked with
  `aria-describedby` (`error-placement`, `error-clarity`). After a failed submit the first invalid
  field takes the focus (`focus-management`). Typing is never interrupted by validation.
- The right keyboard and autofill: `inputmode`, `type` and `autocomplete` are set
  (`input-type-keyboard`).
- Related fields are grouped with a `fieldset` and `legend` (`field-grouping`).
- A form that takes more than a minute saves a draft or warns before input is lost
  (`sheet-dismiss-confirm`).

### 7.3 Selection controls

Checkbox, radio and switch are native inputs, restyled only by `accent-color` or drawn on the native
input, 44 px touch height with their label. A switch applies at once and is for settings and view
filters; a checkbox belongs to a form that is submitted. A choice among two to five fixed values is a
radio group or a segmented control; more is a select with search.

### 7.4 Badge

A short status next to a name: `--text-sm`, weight 500, `--radius-full`, padding `0.125rem 0.5rem`,
never interactive.

| Tone    | Look                                           | Use                                    |
| ------- | ---------------------------------------------- | -------------------------------------- |
| Neutral | Muted text, 1 px `--color-border-control`       | Out of use, plain facts ("Deaktiviert") |
| Info    | Blue text on blue tint                          | In progress, open                       |
| Success | Green text on green tint                        | Done, active, positive                  |
| Warning | Amber text on amber tint                        | Needs attention                         |
| Danger  | Red text on red tint                            | Cancelled, failed                       |

The text is the status; the colour only helps scanning. Badges keep their text on one line; a row of
badges wraps before a badge shrinks (`chip-collection-reflow`).

### 7.5 Card and tile

Surface fill, 1 px `--color-border`, `--radius-lg`, padding `--space-4`. A tile is a card that is one
link or button: hover shows the accent border and tint, pressed is one step darker, the whole tile is
the target.

### 7.6 Table

- A table sits in a card (surface, border, `--radius-lg`); the header row is on the sunken surface,
  `--text-sm`, weight 600, muted. Rows are separated by 1 px lines and banded with `--color-row-alt`;
  with a pointer the row under it is tinted.
- Text left, numbers right with tabular figures, actions right. Column widths are fixed so that
  filters and paging never shift the layout.
- Sorting marks the header with `aria-sort` and announces the change (`sortable-table`).
- Below 768 px each row becomes a card with labelled values; the header is hidden visually.
- The name of a record is the link to its page. Row actions are quiet icon buttons.

### 7.7 States of a view

Every view that loads data has all four, in the same place, built from one component
(`empty-states`, `error-recovery`, `progressive-loading`):

| State       | Content                                                                                           |
| ----------- | ------------------------------------------------------------------------------------------------- |
| **Loading** | Nothing for the first 300 ms, then a skeleton in the shape of the content. A polite status text ("Wird geladen …") for screen readers. Data that is already shown stays while it is refreshed (`aria-busy`). |
| **Empty**   | An icon, a title that says what is missing, one sentence, and the action that fills it, if the person may. |
| **No match** | The title says that nothing matches; the action resets the filters. Filters stay visible.          |
| **Error**   | An alert icon, what happened, a retry button; for an unexpected error the reference id.            |

Space for content that arrives later is reserved, so nothing jumps (`content-jumping`).

### 7.8 Messages

- **Toast** (status bar): the result of an action. Success leaves after 6 s and waits while it is
  hovered or focused; warnings and errors stay until closed. It never takes the focus; success is
  polite, warning and error are assertive (`toast-accessibility`). It has an icon, text and a close
  button.
- **Inline message**: belongs to a place (a form, a section): tint, 1 px tone border, icon, text.
- **Field message**: section 7.2.

### 7.9 Dialog

- Native `<dialog>` opened modally: focus is trapped, Escape cancels, the focus returns to the opener.
  Surface fill, `--radius-lg`, `--shadow-3`, padding `--space-5`, backdrop `--color-overlay`, title in
  the display face linked with `aria-labelledby`.
- A dialog is for a short task or a decision. Anything with its own address, many fields or a list of
  variable length is a page (`modal-vs-navigation`).
- A confirmation is an `alertdialog`: the title is the question with the object ("Lieferant „X“
  löschen?"), one sentence names the effect, the confirm button repeats the verb, the focus starts on
  the cancel button. Destructive and state-changing actions are confirmed (`confirmation-dialogs`).
- Buttons: primary first, then cancel; on phones they may stack full width.

### 7.10 Navigation

- The current place is always marked, with colour and a second cue (`nav-state-active`). Navigation
  stays in the same place on every page (`navigation-consistency`).
- Every page has an address; filters, sort and paging of a list live in the address
  (`deep-linking`). Back returns to the previous state with its filters (`state-preservation`).
- After a route change the focus moves to the main region and the document title names the page
  (`focus-on-route-change`). A skip link is the first focusable element (`skip-links`).
- Top-level destinations have an icon and a label (`nav-label-icon`).

### 7.11 Icons

One set, one style (`icon-style-consistent`): inline SVG, 24 x 24 view box, stroke `currentColor`,
stroke width 2, round caps and joins. Sizes 16, 20, 24 and 32 px. Icons beside text are decorative
(`aria-hidden`); an icon that stands alone is inside a control with an accessible name. No emoji as
icons.

## 8. Language

All interface text is German (Austria) and lives in one text file per product.

- **Address**: formal ("Sie"). Short, complete sentences. No exclamation marks, no jargon, no blame.
- **Buttons** are verbs ("Speichern", "Abbrechen"). **Titles** are nouns. **Confirmations** are past
  tense ("… wurde gespeichert."). **Errors** say what is wrong and what to do ("Bitte geben Sie einen
  Namen ein.").
- **Names of things** are fixed per product in a glossary and never varied for style.
- **Typography of text**: quotation marks „…“; ellipsis as one character with a space before it when
  it stands for "in progress" ("Wird geladen …"); dash "–" with spaces; true minus "−" (U+2212) for
  negative numbers; no-break space before "€" and "%".
- **Formats** come from `Intl` with `de-AT` or `de-DE`: decimal comma, thousands point, dates
  `dd.MM.yyyy`, time `HH:mm`, currency "9,90 €".
- A sentence that contains a record's name puts it in quotation marks.

## 9. Accessibility

WCAG 2.2 level AA is required. Per page:

1. One `h1`; landmarks; a skip link; headings in order.
2. Everything works with the keyboard alone, in visual order; the focus is always visible and never
   covered; dialogs trap and return it.
3. Every control has a name; every field a label; errors are linked to their field and announced.
4. Text contrast at least 4.5 : 1; large text, icons and control boundaries at least 3 : 1.
5. Colour, sound and motion are never the only cue.
6. Changes that happen without a page load are announced in a live region, as a whole phrase, without
   moving the focus.
7. Targets at least 44 x 44 px (exceptions named, never below 24 x 24 px), 8 px apart.
8. The page works from 360 px without sideways scrolling, at 200 % text size, in portrait and
   landscape.
9. Reduced motion is respected.
10. Nothing times out without warning; nothing has to be entered twice (WCAG 2.2, 3.3.7).

Each of these is covered by a test in the product: an automated axe scan per component and per page,
contrast tests for the colour pairs that carry meaning, and end-to-end runs on a phone and a desktop
viewport.

## 10. Governance

- **Layers.** This document is the company layer. Each product has a product layer that adds its
  context, its page patterns and its named exceptions, and may narrow but not contradict this
  document. A contradiction is resolved here first.
- **Change.** A change to this document is a pull request with a version bump (semantic versioning:
  MAJOR removes or redefines a rule, MINOR adds, PATCH clarifies) and a changelog line below.
- **Deviation.** A product that cannot follow a rule names the exception in its product layer with
  the reason and the rule's section.
- **Tokens.** Token names in this document are the contract. A product copies the token values into
  its own token file; when a second product exists, the tokens move to a shared package.

**Changelog**: 1.0.0 (2026-11-16) first version, distilled from Kilian's design guidelines 1.14.0.
New against that state: the three-layer token architecture with primitives; the surface, sunken
surface, control border, active and overlay colours; the brand typefaces Inter and Fraunces with a
type scale; spacing, control size, radius, elevation, layer and motion scales; one accent for every
primary action (green is no longer used for "add" and "finalize"); quiet row actions; toned badges;
the four view states with skeleton and empty-state layout; WCAG 2.2 instead of 2.1.
