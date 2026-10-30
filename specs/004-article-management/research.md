# Research: Article Management (Artikelverwaltung)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-10-31

Each entry records a decision, why it was made, and what was rejected. Everything decided in
[001](../001-app-foundation/research.md), [002](../002-vendor-management/research.md) and
[003 research](../003-tax-accounts-categories/research.md) still applies (Azure SQL via EF Core, startup
migrations, Guid v7 ids, rowversion ETags, FKs without cascade, locked reads for status rules, the shared
`HistoryEntries` table, error codes instead of prose, shared frontend components). This file covers only
what is new.

**In one line**: two new tables, `Articles` and `ArticleEans`, where **the EAN is the primary key** (global
uniqueness and the fast lookup come from the same index); **server-side filtering, counting and offset
paging** in one list endpoint used by both the list and the advanced search; custom EANs from a **database
sequence** handed out at save time; the price suggestion computed **in the form, in integer cents**; and the
article rules that 002 and 003 deferred (`hasArticles`) now enforced.

---

## R1. Permissions

- **Decision**: Three new code-defined permissions; `sections.articles.view` joins `UserGrants`:

  | Permission | Holders | Used by |
  |---|---|---|
  | `sections.articles.view` | User and Admin (now in `UserGrants`) | the section, its routes and sidebar |
  | `articles.view` | User and Admin | list/search, single read (stamps **with** `by`), history |
  | `articles.edit` | User and Admin | create, update, deactivate/reactivate |
  | `articles.delete` | Admin | delete |

  The form and filters need `vendors.view` and `categories.view`, which Users already hold.
- **Rationale**: FR-001/FR-003: the split between "edit" and "delete" is exactly the role difference. Users
  see `by` and the history because they maintain articles (spec assumption), unlike vendors, where both are
  tied to `manage`. `HistoryEndpoints.ReadStamps(showActor: true)` already supports this.
- **Alternatives considered**: *`articles.manage` for everything plus a role check for delete*: hides a
  permission in code and breaks the "permission per endpoint" rule of 001 R4. *Admin-only history*: the
  people who change articles would not see what changed.

## R2. Tables, keys and constraints

- **Decision**:
  - `Articles(Id uniqueidentifier PK, ArticleNumber int IDENTITY(1,1) unique, Name nvarchar(200) CI_AS,
    VendorId FK → Vendors NO ACTION, CategoryId FK → Categories NO ACTION, BuyingPrice decimal(7,2),
    SellingPrice decimal(7,2), IsActive bit, RowVersion rowversion)`. CHECK constraints: both prices
    `> 0 AND <= 99999.99`.
  - `ArticleEans(Ean varchar(13) PK, ArticleId FK → Articles ON DELETE CASCADE, IsCustom AS
    (CASE WHEN LEN(Ean) = 13 AND LEFT(Ean, 7) = '2100000' THEN 1 ELSE 0 END) PERSISTED)`. CHECK: `Ean` is 8
    or 13 digits (`NOT LIKE '%[^0-9]%'`). Filtered unique index `(ArticleId) WHERE IsCustom = 1` (at most
    one custom EAN per article, FR-017). Index `(ArticleId)` for loading an article's EANs.
  - Sequence `CustomEanNumbers` (int, 0…99999, `NO CYCLE`, cache off) for generated custom EANs (R5).
  - Indexes on `Articles`: `(Name, ArticleNumber)` including `VendorId, CategoryId, BuyingPrice,
    SellingPrice, IsActive` (list order and the narrow scan for name search); `(VendorId, IsActive)` and
    `(CategoryId, IsActive)` (FKs, filters, active counts).
  - **One migration** `AddArticles`; purely additive, so the 003 image still runs against the new schema
    and rollback by image works.
- **Rationale**: Every invariant that can be stated per row lives in the database, as in 003 R2: an EAN can
  never be on two articles (PK; 2627 → 409 `eanAssigned`), never two custom EANs on one article (filtered
  index), never a deleted vendor or category under an article (FK 547 → 409 `hasArticles`). The EAN as PK
  also gives SC-003 for free: a complete-EAN lookup is one clustered index seek. `ArticleNumber` as an
  identity column is unique, never reused (gaps after failed inserts are harmless) and costs nothing. EANs
  cascade with their article because they are part of it; deleting an article frees its EANs (FR-003).
- **Alternatives considered**: *EANs as a JSON/CSV column on `Articles`*: no uniqueness, no seek.
  *Surrogate key on `ArticleEans` plus unique index on `Ean`*: one index more for nothing. *Article number
  as the PK*: every other table uses Guid v7 ids; the number is a display attribute. *`decimal(9,2)`*:
  the range of FR-007 fits `decimal(7,2)`.

## R3. EAN rules (FR-015 – FR-019)

- **Decision**: One pure function per side, with identical test vectors (`ean` unit tests in both suites):
  1. remove spaces and hyphens; anything other than digits → `invalidFormat`;
  2. length 8 or 13 → as is; length 12 (UPC-A) → prefix `0`; other lengths → `invalidLength`;
  3. GS1 modulo-10 check digit (weights 3/1 from the right, excluding the check digit) → `invalidCheckDigit`;
  4. custom = 13 digits starting `2100000`.
  The request carries the final EAN list of the article (create and update alike). The server normalises,
  removes duplicates within the list, refuses more than 20 EANs (`tooMany`), more than one custom EAN
  (`customLimit`), and EANs on another article (`eanAssigned` with `{ean, article {id, articleNumber,
  name}}`). The pre-check gives the friendly error; the PK catches a race (US2-8, SC-004).
- **Rationale**: The client checks while scanning, so the User gets the message at the field before saving;
  the server is authoritative (FR-039). GS1 prefixes 20–29 are "restricted circulation" in general; only the
  `2100000` block is treated specially, because the spec defines no rule for the others.
- **Alternatives considered**: *Accept only EAN-13*: refuses real EAN-8 and UPC-A goods. *A validation
  library*: 15 lines of code (Principle II).

## R4. List, filters, search and paging (FR-021 – FR-025, FR-031 – FR-034)

- **Decision**: **One endpoint** `GET /api/articles` serves the list and the advanced search. Query
  parameters, all optional, combined with AND:

  | Parameter | Meaning |
  |---|---|
  | `q` | list search: name contains `q` **or** an EAN contains the digits of `q` |
  | `name` | words: every whitespace-separated word (max 10) is contained in the name |
  | `vendorId` | vendor |
  | `categoryId` | category; a parent includes its subcategories |
  | `sellingPriceFrom`, `sellingPriceTo`, `buyingPriceFrom`, `buyingPriceTo` | inclusive ranges |
  | `ean` | pattern of digits and `?` (one unknown digit), contained in an EAN |
  | `status` | `active` (default), `inactive`, `all` |
  | `page` | 1-based, default 1; beyond the last page → the last page |

  Response: `{ items, page, pageSize: 50, pageCount, matchCount, totalCount }`, where `totalCount` counts all
  articles and `matchCount` the matching ones (FR-023). Sort: `Name`, then `ArticleNumber`. Paging by
  `OFFSET/FETCH`. Items carry `vendor {id, name, isActive}` and `category {id, displayName, isActive}`, so
  the table needs no second request.
  - The list's quick filter "Name" uses `name` (words). For one word this is the substring match of FR-022;
    for several words it is "all words", which is what a person typing two words expects. Spec FR-022 is
    met for every single-word filter.
  - The list sends `status=active` with the switch off and `status=all` with it on. The advanced search
    sends its own status choice (default `all`).
  - Translation: `Contains` → `LIKE '%…%'` (EF Core escapes `%`, `_`, `[`); `ean` → `LIKE '%…%'` with `?`
    mapped to `_` after validating that only digits and `?` remain; `q` with 13 digits → exact EAN match
    (a 13-digit value can only be contained in itself, so the result is identical and the query is a seek).
    EAN conditions are `EXISTS (SELECT … FROM ArticleEans WHERE ArticleId = a.Id AND …)`.
  - Invalid values (`from > to`, non-numbers, unknown status, letters in `ean`) → 400 with field codes; the
    UI ignores invalid parts of an address and shows the list without them (spec edge case).
  - Three queries in one request: page, `COUNT(*)` with filters, `COUNT(*)` without.
- **Rationale**: Thousands of articles cannot be loaded at once as the admin lists do (design guidelines
  section 3 asks for this to be revisited for large data sets). At 50.000 rows a substring search scans the
  narrow `(Name, ArticleNumber)` index (a few MB), well under SC-002 even on the small database tier; the
  plan checks this with the seeded performance run in [quickstart.md](./quickstart.md). One endpoint keeps
  one query builder and one set of tests for both screens.
- **Alternatives considered**: *Keyset (seek) paging*: faster on deep pages, but the UI needs page numbers
  and "Seite 2 von 3"; offset over 50.000 rows is fast enough. *Full-text index*: Azure SQL supports it, but
  it matches word prefixes, not substrings inside words ("kerze" in "Stumpenkerze"), and adds a catalog.
  *A separate `/api/articles/search` endpoint*: duplicates the builder. *Client-side filtering*: loads the
  whole table (Principle V).

## R5. Custom EAN generation (FR-018, FR-019)

- **Decision**: The create and update bodies carry `generateCustomEan: true` instead of a number. In the
  save transaction the server takes `NEXT VALUE FOR CustomEanNumbers`, builds `2100000` + 5 digits + check
  digit, and repeats if that EAN already exists (entered by hand, FR-019). The sequence never hands out a
  number twice, even after the EAN is removed or the article deleted. Sequence exhausted → 409
  `customRangeExhausted`. Generating when the final list already has a custom EAN → 400 `customLimit`.
  The form shows "Eigene EAN wird beim Speichern vergeben" until the article is saved; the details page
  and the edit form show the number afterwards.
- **Rationale**: Atomic with the save, so no number is lost when the form is abandoned, and no extra
  endpoint or reservation state is needed. A sequence is the database's own "never reuse" counter.
- **Alternatives considered**: *`POST /api/articles/custom-ean` reserving a number before saving*: shows
  the number earlier but wastes numbers on cancelled forms and needs a second request. *`MAX(Ean) + 1`*:
  reuses the number of a deleted article's EAN, against FR-018, and races.

## R6. Price suggestion (FR-011 – FR-014)

- **Decision**: Computed in the frontend only, by a pure function in integer arithmetic:
  `raw = buyingCents × factorHundredths` (unit 1/10.000 €), `suggestionCents = max(10, floor((raw + 500) /
  1000) × 10)`. Values above 9.999.999 cents are not pre-filled; the hint says the suggestion exceeds the
  maximum. The factor comes from the vendor list the form already loads. The server only validates the
  selling price that is sent (FR-007); it never recomputes it.
  - Create: the selling price follows the suggestion while a flag `sellingPriceTouched` is false; typing in
    the field sets it; "Vorschlag übernehmen" applies the suggestion and clears it.
  - Edit: the flag starts true (FR-012).
  - Hint when selling < buying (FR-013), not an error.
- **Rationale**: The suggestion is a convenience, not a stored value; integer math avoids `0.1 + 0.2`
  errors (largest product 9.999.999 × 999 ≈ 10¹⁰ < 2⁵³). Test vectors from the spec: 3,96 × 2,50 = 9,90;
  3,98 × 2,50 = 10,00; 1,23 × 2,50 = 3,10; 0,01 × 1,00 = 0,10.
- **Alternatives considered**: *A server endpoint for the suggestion*: a request per keystroke for a
  multiplication. *Floating point with `Math.round`*: rounding errors on halves.

## R7. Writes, status rules and concurrency

- **Decision**:
  - `POST /api/articles`, `PUT /api/articles/{id}` (full replacement of name, vendor, category, prices and
    EAN list), `PUT /api/articles/{id}/active`, `DELETE /api/articles/{id}`, `GET /api/articles/{id}`,
    `GET /api/articles/{id}/history`. `If-Match` on every `PUT`/`DELETE` (404 → 428 → 412, shared
    `Preconditions`).
  - Vendor and category are read **with `UPDLOCK`** (`RowLocks`) in the save transaction when they are new
    for the article (create, or changed on update): the vendor must be active (`vendorId: inactive`), the
    category active and a leaf (`categoryId: inactive | notLeaf`). Lock order follows 003 R5 (parent
    category → category), so adding a subcategory beneath a leaf and assigning an article to it serialise.
    An unchanged reference is not checked (FR-006).
  - **ETag covers the EANs**: an update that changes only EANs still writes the article row (the entity is
    marked modified), so the rowversion, and with it the ETag, changes whenever anything about the article
    changes.
  - No-op updates write nothing and keep the ETag (as vendors).
- **Rationale**: Same shape and guarantees as 002/003; the EAN rule is the only article-specific twist.

## R8. History

- **Decision**: `HistoryEntityType.Article = 4` in the shared table. Tracked fields: `name`, `vendor`
  (`{id, name}` snapshot), `category` (`{id, displayName}` snapshot), `buyingPrice`, `sellingPrice`,
  `isActive`, and `ean`: one change per added EAN (`old: null, new: "…"`) and per removed EAN (`old: "…",
  new: null`), with `isCustom` folded into the value as `{ean, isCustom}`. `Created` lists all fields and
  every initial EAN; `Deleted` lists all fields. Entries are kept after deletion (no FK).
  `HistoryChange.field` gains `vendor`, `category`, `buyingPrice`, `sellingPrice`, `ean`.
  `HistoryEntry.by` is now "the person", not "the Admin" (the contract text changes; the data does not).
- **Rationale**: One line per EAN matches the spec ("EAN hinzugefügt: …") and the `{field, old, new}` shape
  of the shared `HistoryList` without a new change type.

## R9. Active article counts and the deferred article rules (FR-035 – FR-037)

- **Decision**:
  - `GET /api/vendors` and `GET /api/vendors/{id}` gain `activeArticleCount`; `GET /api/categories` and
    `GET /api/categories/{id}` gain `activeArticleCount` (for a parent the sum over its subcategories). Each
    is one grouped subquery in the existing list query, using the `(VendorId, IsActive)` /
    `(CategoryId, IsActive)` indexes.
  - Vendor delete, category delete and "add subcategory beneath a leaf" now refuse with 409
    `code: hasArticles` and `count` (all articles, any status), at the places marked by 002 R8 and 003 R12.
    The FK backstops the deletes; adding a subcategory checks with the parent row locked (R7).
  - UI: a right-aligned numeric column "Aktive Artikel" (8 rem) in both lists, and a data item on both
    details pages. The vendor list's actions column stays 13 rem, the category tree's 14 rem.
- **Rationale**: Counts in the list query keep one request per list (Principle V); a distinct `hasArticles`
  code lets the UI say "Artikel" rather than "Unterkategorien" without guessing.
- **Alternatives considered**: *Stored counters on vendors/categories*: must be maintained on every article
  write and raced. *Reuse `inUse`*: the category UI could not tell subcategories from articles.

## R10. Frontend

- **Decision**:
  - **Routes** (German slugs): `/artikelverwaltung` → redirect to `/artikelverwaltung/artikel`;
    `/artikelverwaltung/artikel` (list), `/artikelverwaltung/artikel/neu` (form),
    `/artikelverwaltung/artikel/:id` (details), `/artikelverwaltung/artikel/:id/bearbeiten` (edit form),
    `/artikelverwaltung/suche` (advanced search). Sidebar `links` of the section: "Artikelliste", "Neuer
    Artikel", "Erweiterte Suche" (`articles.view`, `articles.edit`, `articles.view`).
  - **Address state**: list and search keep their criteria and page in the query string
    (`useSearchParams`, `replace` while typing so history is not flooded; the search field is debounced by
    300 ms; the previous request is aborted). "Zurück" from details therefore restores the list (FR-025).
  - **Form as a page** (`ArticleFormPage`, create and edit): the sidebar entry "Neuer Artikel" needs an
    address of its own, and a long form with an EAN list is too big for a 28 rem dialog. Field order of
    FR-026; native `<select>`s for vendor (active vendors, by name) and category (active leaves, by display
    name; a current inactive one is added as selected, marked "(deaktiviert)"). The price fields are
    disabled until a vendor is chosen. Errors, saving state, conflict handling as the form dialog
    (guidelines section 5), on a page. After creating, the form resets keeping vendor and category and
    focuses the name.
  - **EAN editor** (`EanListField`): an input with "Hinzufügen" (Enter adds, so a scanner's trailing Enter
    adds instead of submitting), a list of EANs with "Eigene EAN" badge and a remove button each, and
    "Eigene EAN erzeugen" (disabled while a custom EAN is in the list). Client-side checks per R3; the
    server's `eanAssigned` is shown at the field with a link to the other article.
  - **Table and pagination**: `ArticleTable` (columns by prop: list or search result) and `Pagination`
    (previous, page numbers with ellipsis, next; `nav` with `aria-label` "Seitennavigation", current page
    `aria-current="page"`, 44 px targets) live in `sections/articles/` (used by one section only, YAGNI rule
    of guidelines section 9). The count line ("38 von 120 Artikeln") is a polite live region.
  - **Filter toolbar**: search field, then quick filters (name, vendor `<select>`, category `<select>` with
    parents and subcategories, price from/to), the "Deaktivierte anzeigen" switch, "Filter zurücksetzen"
    and the add button (link to "Neuer Artikel"). On phones the quick filters collapse behind a "Filter"
    disclosure button showing the number of active filters.
  - **Details page**: `ArticleDetailsPage` per guidelines 3a; vendor and category as links for Admins
    (`vendors.manage` / `categories.manage`), as text for Users; delete only with `articles.delete`.
  - **Prices**: `formatEuro` (`Intl.NumberFormat("de-DE", { style: "currency", currency: "EUR" })`) and the
    existing `decimal.ts` parser (comma or point, two decimals).
- **Rationale**: Existing components (`ListToolbar` parts, `RowActionButton`, `ConfirmDialog`,
  `StatusBar`, `HistoryList`, `BackLink`, `DetailsParts`) cover most of it; the new pieces are those the
  admin lists never needed (paging, server filters, a form page).
- **Alternatives considered**: *Edit in a dialog, create on a page*: two forms for the same data. *A table
  or form library*: not needed (Principle II). *Filters in component state*: lost on "Zurück", against
  FR-025.

## R11. Design guideline additions

- **Decision**: Amend `.specify/memory/design-guidelines.md` (1.5.0) in the implementing PR with: the
  server-paged list (count line, pagination, address state, filter toolbar and its phone disclosure), the
  form page (layout, max width 40 rem, same field/error rules as the form dialog), the EAN list field, and
  euro formatting. These extend, not relax, the guidelines.
- **Rationale**: Constitution "UI Design Guidelines": a lasting pattern is documented in the PR that
  introduces it.

## R12. Observability

- **Decision**: One structured log per action (`"Article {Id} {Event}"`, `EanCount`, `Code` for 409);
  list requests log `MatchCount` and duration at debug level only. No names or EANs in logs (EANs are not
  personal, but they are business data and add volume). No new alerts.

## R13. Testing

- **Decision**: As 003 R14, plus:
  - **Unit**: EAN normalisation and check digit (shared vectors, both suites); price suggestion vectors;
    query-parameter parsing; history builders including EAN diffs.
  - **Integration** (real SQL Server): authorization matrix for every operation × {anonymous, no role,
    User, Admin} (User may edit but not delete); filters, counts and paging, including `?` patterns, words,
    parent categories and `status`; EAN races (two parallel saves with the same EAN → one 201/200, one 409);
    custom EAN generation never repeats after removal and deletion; vendor/category deactivation racing an
    article create; `hasArticles` on vendor delete, category delete and add subcategory; ETag changes on an
    EAN-only update; active counts on vendor and category lists.
  - **Component + axe**: list (filters, address state, pagination, counts, empty/no-result states), form
    (suggestion behaviour of FR-012, EAN field, errors, conflict), details, advanced search, the new count
    column on vendors and categories.
  - **E2E** `articles-us1…us6` at 360 and 1280 px with axe and the overflow check.
  - **Performance check** (not a CI gate, run before merge per [quickstart.md](./quickstart.md)): seed
    50.000 articles and 100.000 EANs into the local database, then time list, filters, search, advanced
    search and a complete-EAN lookup against SC-002, SC-003 and SC-006.
- **Rationale**: Timing tests in CI on shared runners are flaky (constitution: deterministic tests); the
  query shapes are fixed by the integration tests and their speed is checked once with realistic volume.
