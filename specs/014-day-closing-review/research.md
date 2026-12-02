# Research: Day closing review

**R1 – Where the work happens.** Decision: frontend merge of the two screens. Rationale: all figures are already in one
`RegisterOverview` answer. Alternative (new aggregate endpoint) rejected: duplicates data.

**R2 – Deposit/withdrawal/receipt lists.** The overview pages all transactions (50 per page, mixed kinds), so the sections
"Einlagen", "Entnahmen" and "Belege" cannot be filled from one page. Decision: optional `group` query on the overview
(`receipts` = sales and cancellations, `cashMovements` = deposits and withdrawals); the filter applies to `transactions` and
`totalCount`; the figures stay those of the whole day. The page loads `receipts` page by page and `cashMovements` (all pages,
few entries) so headings can show counts and totals. Alternatives: client-side filtering of all pages (many requests on busy
days); counts added to `DayFigures` (closing snapshots stored without them, needs migration of old snapshots).

**R3 – Review/count step.** Decision: component state, not address. A reload returns to the review; nothing is lost because the
count is not stored (010). Alternative (separate route per step) rejected: needs the count in the address or storage.

**R4 – Old address.** Decision: redirect (replace) `/kassa/:id/uebersicht[?datum]` to `/kassa/:id/tagesabschluss[?datum]`.

**R5 – Count dialog.** Decision: native `<dialog>` with `showModal()` like `ConfirmDialog`/`NumberPad`; focus first input on
open; return focus to opener on close. `−`/`+` get `tabIndex={-1}` (pointer/touch only). Enter advances to the next field by id;
the last field calls close. The nested `NumberPad` (touch) is its own dialog and works inside.

**R6 – Heading counts when collapsed.** The section title passed to `Collapsible` already contains count and total ("Einlagen (2) · 30,00 €"); no change to `Collapsible` is needed.
