# UI Contract: Tax Rates, Proceeds Accounts and Categories

**Feature**: [spec.md](../spec.md) | **Data model**: [data-model.md](../data-model.md) | **API**: [openapi.yaml](./openapi.yaml)

Extends [002's UI contract](../../002-vendor-management/contracts/ui-routes.md) and follows
[design-guidelines.md](../../../.specify/memory/design-guidelines.md) sections 3 (list page), 3a (details
page), 4 (status bar), 5/5a (dialogs, history), 6 (icons), 7 (texts) and 8 (accessibility). Everything
not stated here is as for "Lieferanten". All texts live in `de.ts`; the German wording below is binding,
the keys are indicative.

## Routes

| Route | Permission | Renders | Title |
|---|---|---|---|
| `/admin/steuersaetze` | `taxRates.manage` | tax rate list | "Steuersätze – KILIAN" |
| `/admin/steuersaetze/:id` | `taxRates.manage` | tax rate details | "20 % – KILIAN" (fallback "Steuersatz – KILIAN") |
| `/admin/erloeskonten` | `proceedsAccounts.manage` | account list | "Erlöskonten – KILIAN" |
| `/admin/erloeskonten/:id` | `proceedsAccounts.manage` | account details | "4020 – Erlöse 20 % – KILIAN" (fallback "Erlöskonto – KILIAN") |
| `/admin/kategorien` | `categories.manage` | category tree | "Kategorien – KILIAN" |
| `/admin/kategorien/:id` | `categories.manage` | category details | "Weihnachten \| Kerzen – KILIAN" (fallback "Kategorie – KILIAN") |
| any of these as User | — | "Kein Zugriff", no data request (US5-6) | |

Bookmarkable, reloadable, back/forward (FR-001). Admin sidebar ("Aktionen") order: Lieferanten,
Steuersätze, Erlöskonten, Kategorien; the current link has `aria-current="page"` on the list and its
details pages.

## Shared components (moved to `frontend/src/components/`, research R11)

`RowActionButton`, `StatusBar`, `Icons`, `ConfirmDialog` (was `DeleteVendorDialog`; title, body, confirm
label and tone as props, focus starts on "Abbrechen"), `HistoryList`, `BackLink`, `ListToolbar`,
`RelatedLinks`, `formatStamp`, `decimal` (parse "7,5"/"7.5"). Vendor pages import them unchanged in
behaviour, except the details back link (below).

## Common list behaviour (all three)

As vendors: `h1`, toolbar (search left, switch "Deaktivierte anzeigen" off on every visit, green plus add
button right), loading / error / empty / only-deactivated / no-results states, banded fixed-layout table
on ≥ 768 px and cards below, inline "Deaktiviert" badge after the name, icon row actions 44 × 44 px with
`aria-label` = `title` naming the item, StatusBar, focus handling after actions. Item names are links to
the details page. 412 → `*.conflict` (warning) and refresh; 404 → `*.gone` (error) and refresh.

Row actions per kind:

| Kind | Bearbeiten (pencil) | Deaktivieren / Reaktivieren | Unterkategorie hinzufügen (plus in a folder) | Löschen |
|---|---|---|---|---|
| Steuersatz | — (never) | ✓ | — | ✓ |
| Erlöskonto | ✓ | ✓ | — | ✓ |
| Kategorie (top-level) | ✓ | ✓ | ✓ (disabled with hint when deactivated) | ✓ |
| Kategorie (sub) | ✓ | ✓ | — | ✓ |

## Steuersätze (`/admin/steuersaetze`)

- Columns: **Steuersatz** (the link "20 %", "7,5 %"), **Erlöskonten** (count, right-aligned), **Aktionen**.
- Search placeholder "Steuersatz suchen"; matches the formatted value as text ("7,5" finds "7,5 %").
- Empty: "Es gibt noch keine Steuersätze."
- Feature 012: a row action "RKSV-Kategorie von Steuersatz {name} ändern" opens the dialog "RKSV-Kategorie für {name}" (the select
  "RKSV-Kategorie", Speichern / Abbrechen; `setTaxRateRksvCategory`, If-Match). The percentage still never changes, and the details page
  has no such action.
- Add dialog "Steuersatz hinzufügen": one field "Steuersatz in %" (`inputmode="decimal"`, hint
  "z. B. 20 oder 7,5"). Messages: required "Bitte einen Steuersatz eingeben.", format "Bitte eine Zahl
  eingeben, z. B. 20 oder 7,5.", outOfRange "Der Steuersatz muss zwischen 0 und 100 % liegen.",
  tooManyDecimals "Höchstens zwei Nachkommastellen.", duplicate "Diesen Steuersatz gibt es bereits."
- Deactivate confirmation: "Steuersatz 20 % deaktivieren?" — "Er kann danach nicht mehr für neue
  Erlöskonten gewählt werden. Die {n} Erlöskonten, die ihn verwenden, behalten ihn unverändert." (n = 0:
  sentence omitted). Reactivate: "… kann danach wieder für neue Erlöskonten gewählt werden."
- Delete confirmation names "20 %" and "Das kann nicht rückgängig gemacht werden." `inUse`: "Der
  Steuersatz wird noch von {n} Erlöskonten verwendet und kann nicht gelöscht werden. Sie können ihn
  stattdessen deaktivieren." (singular forms for n = 1 throughout).

## Erlöskonten (`/admin/erloeskonten`)

- Columns: **Konto** (number, link together with the name: "4020 – Erlöse 20 %"), **Steuersatz** ("20 %",
  with "Deaktiviert" badge if the rate is deactivated), **Kategorien** (count), **Aktionen**.
- Search placeholder "Nummer oder Name suchen".
- No active tax rate: the add button is disabled (`aria-disabled`, still focusable, tooltip) and the
  hint "Zum Anlegen eines Erlöskontos wird ein aktiver Steuersatz benötigt." with a link "Zu den
  Steuersätzen" is shown above the table (US2-2).
- Add dialog "Erlöskonto hinzufügen": "Kontonummer" (`inputmode="numeric"`, hint "4000 bis 4999"),
  "Name", "Steuersatz" (`<select>`, active rates, highest first, no preselection). Edit dialog "Erlöskonto
  bearbeiten": "Kontonummer" and "Steuersatz" shown as read-only text (not disabled inputs) with the note
  "Kontonummer und Steuersatz können nicht geändert werden."; "Name" editable.
- Messages: number "Die Kontonummer muss eine vierstellige Zahl von 4000 bis 4999 sein.", duplicate number
  "Diese Kontonummer gibt es bereits.", duplicate name "Ein Erlöskonto mit diesem Namen gibt es bereits.",
  tax rate inactive/notFound "Dieser Steuersatz ist nicht mehr aktiv. Bitte einen anderen wählen." (list of
  options reloaded).
- Deactivate/reactivate texts as for tax rates with "Kategorien" instead of "Erlöskonten".
  `reactivationBlocked`: "Das Erlöskonto kann erst reaktiviert werden, wenn der Steuersatz [10 %] wieder
  aktiv ist." with the bracketed part a link to the rate's details page (error tone, stays until closed).

## Kategorien (`/admin/kategorien`)

- Columns: **Name**, **Erlöskonto** ("4020 – Erlöse 20 %", badge if deactivated), **Aktionen**.
- **Tree** (FR-022, FR-023):
  - Top-level rows in alphabetical order; each parent is followed by its subcategories, indented
    (1.5 rem on desktop; on cards 1 rem plus a 3 px `--color-border` left border). The subcategory name
    shows only the own name; its accessible name includes the parent ("Kerzen, Unterkategorie von
    Weihnachten" via visually hidden text).
  - Parent rows start with a 44 × 44 px toggle button: chevron down (expanded) / right (collapsed),
    `aria-expanded`, `aria-controls` listing its child rows' ids, `aria-label` and `title` "Weihnachten
    einklappen" / "Weihnachten ausklappen". Collapsed parents show "{n} Unterkategorien ausgeblendet"
    (muted, after the name). Leaf top-level rows reserve the same width so names align.
  - Parent rows show the badge "Nicht für Artikel wählbar" (text, not colour alone).
  - Toolbar, between switch and add button: two icon buttons "Alle einklappen" (chevrons pointing
    together) and "Alle ausklappen" (chevrons pointing apart), 44 × 44 px, neutral tone, `aria-label` =
    `title`. They act on all parents currently visible.
  - All parents are expanded on every visit; state is not stored (FR-023).
  - Search (placeholder "Kategorie suchen") matches the own name; a matching subcategory is shown with its
    parent, expanded during the search; a matching parent shows all its (visible) subcategories.
  - With the switch off, deactivated categories are hidden; a deactivated parent hides its whole family
    (its subcategories are all deactivated, FR-028).
- No active account: add button disabled with the hint "Zum Anlegen einer Kategorie wird ein aktives
  Erlöskonto benötigt." and link "Zu den Erlöskonten" (US3-2).
- **Add dialog** "Kategorie hinzufügen" / "Unterkategorie von Weihnachten hinzufügen": "Name",
  "Erlöskonto" (`<select>`, active accounts by number; for a subcategory preselected with the parent's
  account if active). For a subcategory the parent is shown as text "Übergeordnete Kategorie:
  Weihnachten". Feature 015 (FR-027a): checkbox "Kein Kundenrabatt", hint "Gilt auch für alle Unterkategorien.",
  Admins only (for a User the checkbox is read-only); unchecked by default.
- **Edit dialog** "Kategorie bearbeiten": "Name", "Erlöskonto" (active accounts; a deactivated current
  account stays selected as "4010 – Alt (deaktiviert)"), parent as read-only text with "Die übergeordnete
  Kategorie kann nicht geändert werden.", checkbox "Kein Kundenrabatt" as in the add dialog.
- **Details** (feature 015): a subcategory whose parent is marked shows "Kein Kundenrabatt (von {Oberkategorie})".
- "Unterkategorie hinzufügen" on a deactivated top-level row is `aria-disabled` with the tooltip
  "Weihnachten muss zuerst reaktiviert werden." (US4-7).
- Messages: duplicate "Eine Kategorie mit diesem Namen gibt es hier bereits.", account inactive "Dieses
  Erlöskonto ist nicht mehr aktiv. Bitte ein anderes wählen.", parent inactive/notFound/notTopLevel "Die
  übergeordnete Kategorie ist nicht mehr verfügbar." (list refreshed).
- **Status confirmations** (`cascade.ts`, FR-029), title "Kategorie deaktivieren?" / "Kategorie
  reaktivieren?", naming the display name:
  - deactivate parent with active subcategories: "„Weihnachten“ und ihre 3 Unterkategorien „Kerzen“,
    „Kugeln“ und „Sterne“ werden deaktiviert und können nicht mehr für neue Artikel gewählt werden.
    Bestehende Artikel bleiben unverändert." (already deactivated subcategories are not named);
  - deactivate a leaf or subcategory: "„Weihnachten | Kerzen“ wird deaktiviert …";
  - reactivate a subcategory with deactivated parent: "„Weihnachten | Kerzen“ und die übergeordnete
    Kategorie „Weihnachten“ werden reaktiviert …"; the other subcategories stay deactivated;
  - reactivate a parent with deactivated subcategories: "… Die Unterkategorien bleiben deaktiviert und
    können einzeln reaktiviert werden."
  - Success: "{n} Kategorien deaktiviert." / "{n} Kategorien reaktiviert." (singular "Kategorie … " for 1).
  - `reactivationBlocked`: "Die Kategorie kann erst reaktiviert werden, wenn das Erlöskonto [4010 – Alt]
    wieder aktiv ist, oder Sie wählen zuerst ein aktives Erlöskonto." with the link.
- Delete confirmation names the display name; `inUse`: "Die Kategorie hat noch {n} Unterkategorien und
  kann nicht gelöscht werden."

## Details pages (FR-030 to FR-032)

Layout per guidelines 3a. Top to bottom: `BackLink`, header (`h1` + badge + the row actions of that kind),
data `<dl>`, meta group (Angelegt / Zuletzt geändert), related items, history (expanded, newest first).

| Page | `h1` | Data block | Related items (`RelatedLinks`, `h2`) |
|---|---|---|---|
| Steuersatz | "20 %" | Status | "Erlöskonten mit diesem Steuersatz": "4020 – Erlöse 20 %" links (+ badge); empty: "Keine." |
| Erlöskonto | "4020 – Erlöse 20 %" | Status, Steuersatz (link "20 %" + badge) | "Kategorien mit diesem Erlöskonto": display names as links (+ badge) |
| Kategorie | display name | Status, Erlöskonto (link), Übergeordnete Kategorie (link, subcategories only), "Für Artikel wählbar": "Ja" / "Nein – hat Unterkategorien" | parent: "Unterkategorien" as links (+ badge) |

- **BackLink** "Zurück" (arrow icon, 44 px high): `navigate(-1)` when the page was reached inside the app
  (`location.key !== "default"`), else the list of that kind (FR-032). The vendor details page uses the
  same component (text changes from "Zurück zu Lieferanten" to "Zurück").
- After a delete on a details page: back to the list with the status message (router state), as vendors.
- Gone (404): "Dieser Steuersatz / Dieses Erlöskonto / Diese Kategorie existiert nicht mehr." with the
  back link (US5-5).
- History fields (5a): Steuersatz "Steuersatz: 20 %", Status; Erlöskonto "Kontonummer", "Name",
  "Steuersatz", "Status"; Kategorie "Name", "Übergeordnete Kategorie", "Erlöskonto", "Status". Cascaded
  entries add a line "Ausgelöst durch: Weihnachten" (text, the causing category as named at that time, not
  a link).

## Accessibility and layout checks (all pages)

axe with zero violations (SC-009); no horizontal scrolling at 360 px including the tree indentation and
toggles (edge case); all icon buttons have German accessible names and tooltips; disabled actions use
`aria-disabled` with an explanation, not `disabled` alone; badges and markers are text.
