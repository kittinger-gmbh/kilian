# Change Plan: Review feedback on Stockkeeping (round 3)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Tasks**: [tasks.md](./tasks.md), Phase 12
**Date**: 2026-11-01 | **Source**: maintainer review of the running preview

Earlier review rounds on this branch (already implemented, documented in spec, contracts and guidelines 1.7.0):
EAN check digit and other-vendor refusal in the lookup; Von/Nach list filters, aligned list tables, row actions, creation and
finalization dates; "Abschließen" disabled with a hint; searchable dropdown and column-aligned filters for all tables; fixed
reason note "Wird vom System verwaltet."; correction direction per movement reason; editor switching via the sidebar.

This round changes features 004 (articles) and 005 (stock), the admin tiles (004/earlier) and the shell. The decisions below
are binding for the tasks; the spec documents are amended to match (T105).

## Decisions

### C1. Admin tiles: "{n} aktiv"

Every admin tile's count line reads "{n} aktiv", for every n ("0 aktiv", "1 aktiv", "12 aktiv"): Lieferanten,
Steuersätze, Erlöskonten, Kategorien, Lagerorte, Bewegungsgründe. The start page tiles keep their texts ("{n} offen").

### C2. Manufacturer article number ("Herstellerartikelnummer")

- New optional field on Article: `ManufacturerNumber`, any characters, trimmed, at most 50 characters; empty means none
  (`null`). Unique per vendor when set, ignoring capitalisation (the database collation): a filtered unique index on
  `(VendorId, ManufacturerNumber)` where not null. The migration is additive (old images ignore the column).
- A duplicate is refused like an assigned EAN: 409 `manufacturerNumberAssigned` with the article that holds it; the form says
  "Die Herstellerartikelnummer ist beim Artikel „{name}“ bereits vergeben." at the field. Changing the vendor re-checks
  uniqueness at the new vendor.
- Shown and edited: article form (after the name), article details, article list and search result (muted second line "Hersteller-Nr. {number}" in the Lieferant cell, no column of its own: with one the table was wider than the 62 rem of content at 1280 px),
  lookup preview (column), article history (field label "Herstellerartikelnummer").
- Advanced search: new criterion "Herstellerartikelnummer" (contains, ignoring capitalisation, combined with the other
  criteria).
- Movement lookup (all editors): the text search matches the name (contains) or the manufacturer number (contains); exact
  manufacturer number matches are listed first, then by name. Deliveries filter by their vendor as today.

### C3. Article numbers are removed

- The article number disappears from the API (requests, responses, history, lookup, list and search results, sorting) and
  from every screen. Lists sort by name, then by id. The lookup no longer searches article numbers, so the refusal
  "Artikelnummer … gehört zum Artikel … von …" is removed.
- Reversibility (constitution, Deployment): the column `Articles.ArticleNumber` is in production since feature 004. It stays
  in the database in this release (kept in the EF model as a shadow identity property with its indexes, never read or written
  by the code), so the previous image keeps working after a rollback. Dropping it is a follow-up once this release runs in
  production (noted in the PR).

### C4. Movement numbers are removed

- `StockMovements.Number` (and its indexes) is dropped by a new migration. The stock tables are not in production yet, so the
  previous production image is unaffected.
- A movement is named by type and creation time: "Lieferung vom 01.11.2026, 14:32" (title of editor and details, browser
  title, finalize and discard messages, aria-labels of the row actions). The revert draft's note reads "Storno zu Lieferung
  vom …"; the original shows "Storniert durch Korrektur vom …" (link). `MovementRef` carries `id`, `type`, `status` and
  `createdAt` instead of `number`.
- The list orders drafts by creation time, finalized movements by finalization time, ties by id. The list has no number
  column; the date cell links to the movement (besides the row action).

### C5. Lookup flow in deliveries

Transfers and corrections keep today's behaviour ("Kein Artikel gefunden.", no create). In a delivery:

- **EAN without a match** (valid check digit, no article): a dialog "Keine Artikel mit der EAN {ean} bei {vendor}." with
  "Nach Name oder Herstellerartikelnummer suchen" (runs the text search with the same input, `mode=text`), "Neuen Artikel
  mit dieser EAN anlegen" and "Abbrechen".
- **Text without a match, or a preview with no fitting article**: two create buttons, "Neuer Artikel mit Name „{input}“"
  and "Neuer Artikel mit Herstellerartikelnummer „{input}“"; the article form opens with the vendor and that field preset
  and returns to the delivery with the new article added (as today).
- No number is shown next to an article name, in the preview, the lines or anywhere in the editors.
- API: `GET /api/articles/lookup` gains `mode` (`auto` default, `text` forces the text search).

### C6. Movement list without the status filter

The status filter goes; "Offen" and "Abgeschlossen" are separate sections. The other filters apply to both sections. The
`status` query parameter of the API may stay for other clients but the page no longer sends it.

### C7. Fixed header and sidebar

From 768 px the header and the sidebar stay in place; only the main content scrolls (the main element is the scroll
container). On phones the header stays at the top and the menu works as today. The sticky action bar of the editors, the
status bar and focus scrolling keep working inside the scroll container; no page has horizontal scrolling.

### C8. Article details page

- The data above the stock is arranged in labelled groups in a responsive grid (one column on phones, two from 768 px, three
  from 1200 px): "Artikel" (Lieferant, Herstellerartikelnummer, Kategorie, Status), "Preise" (EK netto, VK brutto and
  what else the page shows today), "EANs".
- Below "Bestand": a collapsible section "Lagerbewegungen", collapsed by default, loaded on first expand: the finalized
  movements that changed this article's stock, newest first, one row per movement and location: Datum (finalization),
  Art, Grund, Lagerort, Änderung (signed), link to the movement. Pages of 50 with "Weitere laden". Shown only with
  `stockMovements.view`. API: `GET /api/articles/{id}/stock-movements?page=`.
- "Verlauf" (history) is collapsible too and collapsed by default.
- The collapsible pattern (button with `aria-expanded`/`aria-controls`, chevron, heading level kept) goes into the design
  guidelines.

### C9. Status badge on movement pages

The movement details page shows a status badge next to the title: "Abgeschlossen", or "Storniert" for a reverted movement.
The editor of a draft shows "Offen". Badge style as the "Deaktiviert" badge (guidelines section 3).

### C10. Articles in stock cannot be deactivated

Deactivating an article whose total stock is not 0 is refused: 409 `hasStock` (like locations), checked in the same
transaction as the deactivation. The list and details actions show "„{name}“ hat noch Bestand ({n}) und kann nicht
deaktiviert werden." Reactivation and editing are unaffected.

### C11. Delivery vendor locked once articles are added (added 2026-11-01)

- While a delivery draft has at least one line, its vendor cannot be changed: the vendor field is disabled with the hint
  "Der Lieferant kann nicht geändert werden, solange Artikel erfasst sind." Removing all lines unlocks it.
- Saving a delivery checks that every line's article belongs to the movement's vendor; finalizing checks it again (an
  article may have been moved to another vendor after it was added). A mismatch is refused with 409 `vendorMismatch` and the
  ids of the lines concerned; the editor marks those lines ("Gehört nicht zum Lieferanten {vendor}."), and "Abschließen" stays
  disabled until they are removed. Lines whose article was deleted are not a mismatch (they are refused as today).

### C12. Transfer and correction header locked once articles are added (added 2026-11-01)

- A transfer's source and destination, and a correction's location and reason, cannot be changed while the draft has at
  least one line: the fields are disabled with the hint "Kann nicht geändert werden, solange Artikel erfasst sind." Removing
  all lines unlocks them. The delivery's locations stay changeable (C11 covers only its vendor).
- Articles can be added only after these fields are set (the lookup stays disabled with its hint until then; today's rule,
  verified for all three types).
- The server enforces it on save: when the stored draft has lines and the saved document has lines, a changed source,
  destination, correction location or reason is refused with 409 `headerLocked` and the fields concerned. Revert drafts
  (Storno) are covered by the same rule.

### C13. Deactivated articles get no new movements (added 2026-11-01)

- The movement lookup still finds deactivated articles, marked "Deaktiviert". Choosing one (a preview row or an EAN hit)
  asks "„{name}“ ist deaktiviert. Wieder aktivieren und hinzufügen?" ("Aktivieren und hinzufügen", "Abbrechen"); confirming
  reactivates the article (`PUT /api/articles/{id}/active`) and adds the line. Users without the permission to change the
  article status get no prompt but "„{name}“ ist deaktiviert und kann nicht erfasst werden." and nothing is added (delivery,
  transfer and correction alike; a delivery offers no create prompt for it). Amended the same day at the maintainer's request
  (first version: not selectable).
- The server refuses lines with a deactivated article: on save for lines that are new in this save (409 `articleInactive`
  with the line ids), and on finalize for all lines (the article may have been deactivated after it was added); the editor
  marks those lines "Artikel deaktiviert – bitte entfernen." and "Abschließen" stays disabled. Revert drafts follow the
  same finalize rule.
- Together with C10 (no deactivation while in stock) a deactivated article never holds stock. The earlier rule that a
  delivery may add a deactivated article is withdrawn.

### C14. Lookup limits (added 2026-11-01)

- A text lookup needs at least 3 characters (after trimming); shorter input sends no request and says "Bitte mindestens 3
  Zeichen eingeben."; the API answers 400 `input: tooShort`. EAN input is unaffected (8, 12 or 13 digits).
- A text lookup returns at most 20 articles with the total `matchCount`; when there are more, the preview shows the first
  20 and says "{n} Treffer, die ersten 20 werden angezeigt. Bitte die Suche genauer fassen." (and the create buttons of a
  delivery stay available).

## Tasks and order

See [tasks.md](./tasks.md), Phase 12 (T105–T116). Order: T105 (docs), T106 and T107 in parallel with it; then T108; then
T109, T110 and T111 in parallel (disjoint files, see each task); then the gate T112. Then T113 (C11, C12) and its gate T114; then T115 (C13, C14) and its gate T116.
