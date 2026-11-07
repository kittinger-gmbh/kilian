# UI Contract: Label Printing (Etikettendruck)

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

There are no new routes. Changed: the article form's EAN list field, the article details page, the delivery editor
(`/start/lieferung`, and `/start/lagerbewegungen/:id` for a delivery draft), and the details page of a finalized
delivery.

This contract extends [005's UI contract](../../005-stockkeeping/contracts/ui-routes.md) and follows
[design-guidelines.md](../../../.specify/memory/design-guidelines.md). Its additions are written into the guidelines
(1.9.0) in the implementing PR (research R11).

All texts live in `de.ts`. The German wording below is binding; the keys are indicative (`labels.*`,
`articles.ean.main.*`). `{name}` is the article name, `{count}` a number, and `{ean}` the EAN grouped as in section 3f
("4 006381 333931").

## Shared: when print actions are available

Print actions are available on every signed-in device with `labels.print` (FR-016a). The only reason an action is
unavailable is an article without a main EAN. Such an action is disabled (`aria-disabled`, focusable,
`disabledReason`), with a muted hint (0.875 rem): "Für Etiketten wird eine EAN benötigt." on the details page, and
"Keine EAN – keine Etiketten möglich." in a delivery line. Whether the printer is reachable is only known when
printing; it is reported by the print outcome below.

## Quantity dialog (`LabelPrintDialog`)

This is a native `<dialog>` following section 5, as a form dialog.

- **Title**: "Etiketten drucken".
- **Body**, top to bottom:
  - the article name (bold);
  - "Haupt-EAN: {ean}" (tabular digits);
  - "Preis auf dem Etikett: € 9,90" (`formatLabelPrice`).

  The dialog reads the article (`getArticle`) on opening and shows these values. While it loads, a muted
  "Wird geladen …" is shown and "Drucken" is disabled. If the article has no EAN by then, the body reads
  "Für Etiketten wird eine EAN benötigt." and "Drucken" stays disabled.
- **Field** "Anzahl Etiketten": `type="text"`, `inputmode="numeric"`, focused and selected on open. The prefill
  depends on the caller:
  - details page: 1;
  - "Etiketten drucken…" in a delivery line: the line total rounded up, at least 1;
  - opened by "Etiketten für Liefermenge drucken": the rounded-up total, with the muted hint "Die Liefermenge {total}
    wurde auf {count} aufgerundet.", or with the limit message already shown when the total exceeds 50.
- **Validation** on confirm, at the field (section 5): empty, not a whole number, below 1 or above 50 →
  "Bitte geben Sie eine ganze Zahl von 1 bis 50 ein." When the count came from a total above 50: "Pro Druck sind
  höchstens 50 Etiketten möglich. Bitte drucken Sie in mehreren Teilen."
- **Buttons**: "Drucken" (filled rust; Enter submits) and "Abbrechen" (outline). Esc cancels, and focus returns to the
  button that opened the dialog.
- **While printing**: "Drucken" reads "Wird gedruckt …" and is disabled. A repeated Enter or click is ignored (FR-015).
  The `jobId` is made once per confirm.
- **Outcomes**:

  | Outcome | Dialog | Status bar (section 4) |
  |---|---|---|
  | `sent` | closes | success: "{count} Etiketten für „{name}“ gedruckt." ("1 Etikett für …" for one) |
  | `failed` | stays open with the count, `role="alert"` above the buttons | — |
  | `unknown` | stays open, `role="alert"` | — |
  | 409 `noEan` | stays open, `role="alert"` "Für Etiketten wird eine EAN benötigt." | — |
  | 409 `priceTooHigh` | stays open, `role="alert"` "Der Verkaufspreis ist zu hoch für das Etikett (höchstens € 9.999,99)." | — |
  | network / 5xx | stays open, `role="alert"` "Die Etiketten konnten nicht gedruckt werden. Bitte versuchen Sie es erneut." | — |

  Failure texts (`labelTexts.ts`) are "Die Etiketten konnten nicht gedruckt werden: " followed by the reason:

  | `reason` | Text |
  |---|---|
  | `printerOffline` | "Der Etikettendrucker ist nicht erreichbar. Bitte prüfen Sie, ob der Druckdienst im Geschäft läuft." |
  | `notReached` | "Der Druckauftrag hat den Drucker nicht erreicht. Bitte versuchen Sie es erneut." |
  | `printerPaused` | "Der Drucker ist angehalten." |
  | `paperOut` | "Im Drucker sind keine Etiketten eingelegt." |
  | `printerError` | "Der Drucker meldet einen Fehler." |

  The `unknown` text is "Unklar, ob die Etiketten gedruckt wurden. Bitte prüfen Sie den Drucker, bevor Sie erneut
  drucken."

## EAN list field (form page, design guidelines 3f)

- **Order**: main EAN first, then the others in the order they were added. A newly added EAN goes to the end. This
  replaces "custom first, then ascending".
- **One EAN**: it carries the badge "Haupt-EAN" (same style as "Eigene EAN"; both badges may be shown). There is no
  radio button.
- **Two or more**: a radio group `fieldset` with the legend "Haupt-EAN (für Etiketten)", visually hidden because the
  list is the visual group. Each EAN row has a native radio before the digits, accessible name "{ean} als Haupt-EAN".
  The checked row also shows the "Haupt-EAN" badge, so the state is never only the radio. Arrow keys move within
  the group as usual.
- **First EAN added** to an empty list: it becomes main (badge). "Eigene EAN erzeugen" on an empty list: the
  placeholder shows "wird Haupt-EAN".
- **Main EAN removed**: the first remaining EAN in the list, which is the earliest added, becomes checked. A muted
  `role="status"` text under the list reads "Neue Haupt-EAN: {ean}." until the list changes again. Focus returns to
  the input as before.
- **Generated placeholder** with other EANs present: not selectable. It is listed last, with no radio.
- **Saving** sends `mainEan` (the checked EAN, or `null` when the list is empty). A 400 `mainEan: notInList` (not
  reachable from the UI) shows "Bitte wählen Sie eine Haupt-EAN." at the list.

## Article list

Every row has the same printer action as the details page (label "Etiketten drucken für „{name}“", before the edit action), for
everyone with `labels.print`, also without `articles.edit`. The list rows do not carry the EAN, so the action is always
enabled and the quantity dialog (prefill 1) says "Für Etiketten wird eine EAN benötigt." for an article without one.

## Article details page

- **EANs group**: the main EAN first with the badge "Haupt-EAN" (text), then the others in added order, with
  "Eigene EAN" as before. Without EANs: "Keine.".
- **Actions**: a `RowActionButton` with the printer icon, tone info, label "Etiketten drucken für „{name}“", placed
  before the edit action. It opens the quantity dialog (prefill 1). When unavailable it is disabled with
  `disabledReason`, and the no-EAN hint appears as muted text under the action row.
- **History**: field label "Haupt-EAN", for example "Haupt-EAN: 4 006381 333931 → 2 100000 000012". `null` reads
  "—".

## Delivery editor (`MovementLines`, deliveries in status draft)

There are two `RowActionButton`s per line, between the "Summe" cell and the remove action. Tone info; icons `printer`
and `printerStack`.

| Button | Label (accessible name = tooltip) | Enabled when | Click |
|---|---|---|---|
| "Etiketten drucken…" | "Etiketten drucken für „{name}“" | available and the line has a main EAN | quantity dialog, prefill = total rounded up, at least 1 |
| "Etiketten für Liefermenge drucken" | "{count} Etiketten für Liefermenge drucken für „{name}“", where `{count}` is the total rounded up | as above, and the total > 0 | whole total 1–50: print at once (no dialog); total with decimals or above 50: quantity dialog as described above |

- **Total**: the sum of the line's counts as currently entered (FR-021), including unsaved input. A count that is
  not a valid number counts as 0.
- **While a direct print runs**, both buttons of that line are disabled and the second one's label reads "Etiketten
  werden gedruckt …". Its outcome goes to the status bar:
  - `sent`: success, as in the dialog;
  - `failed` / `unknown`: error, with the texts above, prefixed "„{name}“: ".

  The counts and the autosave are untouched (Story 3, AS 10).
- **No main EAN**: both disabled, with the per-line muted hint "Keine EAN – keine Etiketten möglich." (5 per-line
  messages, `aria-describedby` from both buttons).
- **Phone**: the two buttons sit with the remove action in the card's action row.

## Finalized delivery (`MovementDetailsPage`)

The same "Alle Etiketten drucken" action and bulk dialog are also offered in the action bar of a delivery draft
(`MovementEditorPage`), next to "Verwerfen", using the line totals as currently entered. It is disabled with the
hint "Keine Artikel mit EAN." when no line has a main EAN.

- **Action**: a button "Alle Etiketten drucken" (outline rust, printer icon and text) in the header actions. It is
  shown for finalized deliveries, also after revert, and never for transfers, corrections or discarded drafts. It is
  disabled when no line has a main EAN, with the hint "Keine Artikel mit EAN."
- **Bulk dialog** (`BulkLabelPrintDialog`, native `<dialog>`, wide variant like the lookup preview):
  - **Title**: "Alle Etiketten drucken".
  - **Table**: columns "Artikel", "Liefermenge", "Etiketten", in line order.
    - "Etiketten" is a `type="text"`, `inputmode="numeric"` field per line, labelled "Etiketten für „{name}“",
      prefilled with the line total rounded up. When rounded, the muted marker "gerundet" follows the field, linked by
      `aria-describedby`.
    - Lines without a main EAN show "Keine EAN – wird übersprungen" instead of a field.
  - **Below the table**: "Insgesamt {labels} Etiketten für {articles} Artikel." (`role="status"`, live).
  - **Validation**: each field must be a whole number from 0 to 50, with the error at the field "Bitte geben Sie eine
    ganze Zahl von 0 bis 50 ein." The first invalid field is focused. All 0 gives "Bitte geben Sie mindestens ein
    Etikett an." at the total.
  - **Buttons**: "Drucken" and "Abbrechen", with the same busy and repeat rules as the quantity dialog. Lines with 0
    are left out of the request, and the request keeps line order.
  - **Outcomes**: as in the quantity dialog. The success text is "{labels} Etiketten für {articles} Artikel gedruckt."
    On failure the dialog keeps all counts.

## Icons (design guidelines 6)

Two new icons in `components/Icons.tsx`:

- `printer`: printer body with a sheet.
- `printerStack`: three stacked labels with a down arrow.

The shapes are clearly different (FR-020). They follow the stroke rules of section 6.

## Accessibility and tests

Section 8 applies to every new element:

- axe in component tests for both dialogs, the EAN field with one and with several EANs, the delivery line buttons,
  and the disabled states;
- keyboard-only journeys in E2E: Tab to the button, Enter, type the count, Enter;
- 360 px layout for the line buttons and the bulk table, which becomes card rows below 768 px with `data-label`.
