# Feature Specification: Legacy Data Import (Datenübernahme aus dem alten KILIAN)

**Feature Branch**: `claude/kilian-db-import-script-b965d9`

**Created**: 2026-11-09

**Status**: Draft

**Input**: User description: "I have attached a backup of the old kilian database that holds vendors, categories, articles, stock movements, and inventory data. Please create a script / console app that can process such a backup to import the data into the new system. If fields do not exist in the new system, ignore them. Ignore the following tables: inventoryCorrection, inventoryCorrection2, stockTemp."

## Context: the old database

The specification is based on the backup of 9 November 2026 (`KILIAN.bak`, a full backup of the
old KILIAN database). Its contents, as far as they matter for the import:

| Old table | Rows | Meaning | Target in kilian |
|---|---|---|---|
| `taxRates` | 2 | 20 % and 10 % | Tax rates |
| `accounts` | 3 | Proceeds accounts 4000 (20 %), 4001 (10 %), 4200 (20 %); no names | Proceeds accounts |
| `vendor` | 118 | Name and calculation factor (2.0–3.0) | Vendors |
| `category` | 62 | Two levels (6 top-level, 56 sub-categories), each with a proceeds account | Categories |
| `article` | 9,086 | Name, one EAN, manufacturer article number, vendor, category, buying and selling price | Articles with EANs |
| `location` | 33 | Real places (shops and stores in Stockerau, Wien, Grafenegg), gift boxes ("Weihnachten …", "Ostern …", with a barcode and a parent place) and bookkeeping places ("Einkauf", "Verkauf", "Korrektur", "Shöpping Verkauf", "Reservierungen") | Stock locations (real places and boxes only) |
| `stock` | 62,212 | Stock movements 2016–2026: each row moves an amount of one article from one place to another; stock at a place is everything moved in minus everything moved out | Stock movements |
| `inventory` | 74,081 | Yearly stocktake counts 2016–2026 per article and place, with the price and factor at the time | No counterpart (see FR-019) |
| `inventoryCorrection`, `inventoryCorrection2`, `stockTemp` | — | — | Ignored as requested |
| `csv`, `sysVar`, `dtproperties`, `sysdiagrams`, views, procedures | — | Leftovers of old imports and tooling | Ignored |

Data-quality findings that the import must handle (counts from this backup):

- 2 vendor names appear twice when capitalisation is ignored ("paperholic", "schaut").
- 295 articles sit in a top-level category that has sub-categories; kilian only allows articles in
  categories without sub-categories.
- 1 category ("Grundnahrungsmittel") uses proceeds account 4002, which does not exist; it has no
  articles.
- 21 articles have no vendor, 27 no category, 26 no name.
- 2,153 articles have no or a zero buying price (1,838 of them created in 2016); kilian requires a
  buying price above 0. For 1,696 of them the stocktake counts hold a price.
- 29 articles have no or a zero selling price.
- 61 EANs are not valid (wrong check digit, letters appended such as `4037846136569_m`, garbage);
  4 EANs are carried by two articles each; 12-digit codes (UPC) occur.
- 213 manufacturer article numbers are used by more than one article of the same vendor; kilian
  requires them to be unique per vendor.
- Stock balances at real places and boxes: 979 article/place combinations are negative, 99 are
  fractional; 17 gift boxes still hold goods, one box ("2099999000052") is at −1.
- Movements were recorded by Windows accounts (`KITTINGER\…`, the SQL agent and the POS account).

## Clarifications

### Session 2026-11-09

- Q: What should kilian receive from the ~62,000 old movement rows? → A: The full history: every
  old row that changes the stock of a real place becomes part of a finalized kilian movement,
  sales included (booked as corrections with the reason "Verkauf", since kilian has no sales
  movements yet).
- Q: How are articles without a buying price handled? → A: The buying price is derived: the
  price of the article's most recent stocktake count, otherwise the selling price divided by the
  vendor's calculation factor, rounded to cents (at least 0.01); every derived price is reported.
- Q: What if kilian already contains data? → A: The import refuses to run unless kilian contains
  no tax rates, proceeds accounts, vendors, categories, articles, stock locations, stock movements
  or Admin-created movement reasons (the four fixed reasons are expected).
- Q: How are the data-quality findings handled? → A: Duplicate vendors are merged; if their
  calculation factors differ, the import asks the operator which one to use. Articles in a
  category with sub-categories and bad EANs (invalid or carried by several articles) block the
  import: they are listed and must be fixed in the old data first. Manufacturer numbers used
  twice at one vendor are listed as a warning; articles still sharing one at import time are
  merged into one article, the newer article's data wins.
- Q: What about articles without vendor, category, name or selling price, and records nobody
  uses? → A: Articles without vendor, category, name or selling price block the import and must be
  fixed in the old data first. Empty records are not imported: vendors and categories without
  articles, locations without movements, and tax rates and proceeds accounts no imported record
  uses.
- Q: How does the import reach the production database, which only allows the app itself? → A:
  The operator must provide an account with sufficient permissions; the import checks them and
  refuses otherwise. For the run, the import saves the database server's network access rules,
  adds a rule for the machine it runs on, imports, and then restores the saved rules exactly.

### Session 2026-11-10

- Q: Which rights does the import need on the Azure SQL server besides the firewall rights? → A: The operator must be able to write the server's Microsoft Entra administrator. For the run the import makes the operator the Entra administrator, unless the operator already is one, and restores the previous administrator afterwards, the same way as the firewall rules.
- Q: How are old test imports removed from a test database? → A: With the option `--clear-test-data` the import first deletes all app data of the target, inside the same write transaction and before the first write, and then imports as on an empty target. A trial rolls the deletion back. Without the option the target must be empty, as before; the option is never implied.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Import master data (Priority: P1)

The maintainer switches the shop over from the old KILIAN to kilian. They take a fresh backup of
the old database, run the import tool against it and the new kilian, and afterwards find all tax
rates, proceeds accounts, vendors, categories, articles with their EANs and the stock locations in
kilian, ready to work with.

**Why this priority**: Without the articles nothing else in kilian (deliveries, transfers,
corrections, later selling) can be used with the existing range of goods. Retyping 9,000 articles
is not an option.

**Independent Test**: Run the import with the sample backup into an empty kilian; compare counts
and spot-check records against the old database.

**Acceptance Scenarios**:

1. **Given** an empty kilian and the backup, **When** the import runs, **Then** kilian has the tax
   rates 20 % and 10 %, the proceeds accounts 4000, 4001 and 4200 with their tax rate, all
   vendors with their name and calculation factor, all categories with their parent and proceeds
   account, and every article with name, vendor, category, buying price, selling price,
   manufacturer article number and EAN.
2. **Given** the old article "coole socke 41-45" (EAN 4043651638556, vendor 61, buying price
   4.99, selling price 12.50), **When** it is looked up in kilian by its EAN, **Then** it shows
   the same name, vendor, category and prices.
3. **Given** an old field that kilian does not have (picture, comments, per-article proceeds
   account, online-shop flags, old ids, category match strings, location barcodes), **When** the
   import runs, **Then** the field is ignored and nothing fails because of it.
4. **Given** the tables `inventoryCorrection`, `inventoryCorrection2` and `stockTemp`, **When**
   the import runs, **Then** they are not read.

---

### User Story 2 - Import stock and its history (Priority: P1)

After the import, every article shows the same stock per location in kilian as in the old
KILIAN at the moment of the backup, so counting does not start from zero, and "Lagerbewegungen"
shows the deliveries, transfers, corrections and sales of the past ten years with their original
dates, so questions like "when did we last get this from the vendor?" can be answered in kilian.

**Why this priority**: Stock is the reason the old system exists; a switch-over without it would
force a full stocktake on the day of the switch.

**Independent Test**: For a sample of articles compute the stock per place in the old database
(moved in minus moved out) and compare it with the stock kilian shows per location; open the
article's movements in kilian and compare them with the old rows.

**Acceptance Scenarios**:

1. **Given** an article with 4 pieces in "Geschäft STAW" and 2 in "Lager WIEN" in the old
   database, **When** the import has run, **Then** kilian shows 4 at "Geschäft STAW", 2 at
   "Lager WIEN" and 6 in total.
2. **Given** a gift box location that still holds goods, **When** the import has run, **Then** the
   box exists as a location in kilian with the same stock.
3. **Given** the old bookkeeping places "Einkauf", "Verkauf", "Korrektur" and "Shöpping Verkauf",
   **When** the import has run, **Then** none of them exists as a stock location in kilian.
4. **Given** an old row moving 12 pieces from "Einkauf" to "Geschäft STAW" on 02.03.2016,
   **When** the import has run, **Then** kilian lists a finalized "Lieferung vom 02.03.2016, …"
   from the article's vendor to "Geschäft STAW" containing that article with 12.
5. **Given** old rows booked together (same places, same second, same comment, same person),
   **When** the import has run, **Then** they appear as one kilian movement with one line per
   article.
6. **Given** an old row from "Geschäft WIEN" to "Verkauf", **When** the import has run, **Then**
   kilian shows a finalized correction with the reason "Verkauf" that lowers the stock at
   "Geschäft WIEN".
7. **Given** an old row from "Lager STAW" to "Geschäft STAW", **When** the import has run,
   **Then** kilian shows a finalized transfer ("Umlagerung") between the two locations.

---

### User Story 3 - Check the result before and after (Priority: P2)

Before the real switch-over the maintainer runs the import as a trial ("Probelauf") that changes
nothing and reads a report of what would be imported, what would be adjusted, what was skipped,
which findings block the import and which only warn. They fix the blocking findings (and any
warnings they care about) in the old system, take a new backup and repeat until no blocking
finding is left, then run the real import.

**Why this priority**: The old data has known quality problems (see Context); some must be fixed
by a person in the old system, and the maintainer needs the exact list to do that.

**Independent Test**: Run the trial against the sample backup; kilian stays unchanged and the
report lists each finding from the Context section.

**Acceptance Scenarios**:

1. **Given** the trial mode, **When** the import runs, **Then** nothing in kilian changes and the
   report shows the counts per kind (read, imported, adjusted, skipped).
2. **Given** an article whose EAN `4037846136569_m` is invalid, **When** the trial runs, **Then**
   the report lists it under "Blockierend" with the article's old id, name and EAN; **When** the
   real import is started with this backup, **Then** it refuses to run, changes nothing and shows
   the same list.
2a. **Given** a backup in which all blocking findings were fixed, **When** the real import runs,
   **Then** it proceeds; the warnings are listed in the report but do not stop it.
2b. **Given** two vendors "Schaut" (factor 2.5) and "schaut" (factor 3.0), **When** the import
   runs, **Then** it shows both with their factors and asks the operator which factor the merged
   vendor gets, and uses the answer.
3. **Given** a real import that fails halfway (for example the connection breaks), **When** the
   maintainer looks at kilian, **Then** nothing of that run was kept, and the report says why it
   failed.
4. **Given** a finished real import, **When** the maintainer opens the report, **Then** it ends
   with a check that compares, per location, the old stock with kilian's stock and per kind the
   old count with the imported count.
5. **Given** a test database that holds data from an earlier import and the option
   `--clear-test-data`, **When** the trial runs, **Then** the console warning lists the rows per
   kind, the target is unchanged afterwards, and the report says that test data was cleared and
   rolled back.

---

### Edge Cases

- **Duplicate vendors** (2 cases, names equal ignoring capitalisation and surrounding spaces):
  merged into one vendor; the name is taken from the vendor with the lower old id; the articles of
  both point to it. If the calculation factors are equal, nothing is asked. If they differ, the
  import shows both vendors with their factors and asks the operator which factor to use (in a
  trial too, so the answer can be checked in the report); without an answer the import stops
  and changes nothing. The merge and the chosen factor are reported.
- **Articles in a top-level category with sub-categories** (295): **blocking**. The report lists
  each article (old id, name, EAN, category); the real import refuses to run until they have been
  moved to a sub-category in the old system.
- **Category with an unknown proceeds account** ("Grundnahrungsmittel", account 4002): not
  imported because it has no articles (see "Empty records"). A category with articles and an
  unknown proceeds account, or a proceeds account without a known tax rate, is **blocking**.
- **Category with articles and no name** (after removing control characters): **blocking**. The
  report lists the category with its old id and proceeds account; a sub-category with articles
  makes its parent count as used too.
- **Article without vendor, category or name** (21 without vendor, 27 without category, 26 without
  a name, counted after trimming): **blocking**. The report lists each article (old id, EAN, name
  or vendor as far as present, and what is missing); the real import refuses to run until they are
  completed or deleted in the old system.
- **Empty records** are not imported and are listed as warnings:
  - vendors without articles;
  - sub-categories without articles, and top-level categories none of whose sub-categories is
    imported (and that have no articles themselves);
  - locations (real places and gift boxes) without any movement; a location with movements is
    imported even if its stock ends at 0, because the imported history refers to it;
  - tax rates and proceeds accounts that no imported proceeds account or category uses.
  Whether a record is empty is decided after merging duplicate vendors and articles.
- **Missing or zero buying price** (2,153): the price of the article's most recent stocktake count
  (covers 1,696), otherwise the selling price divided by the vendor's calculation factor, rounded
  to cents and at least 0.01; reported with the source of the price.
- **Missing or zero selling price** (29): **blocking**. The report lists each article (old id,
  name, EAN); the real import refuses to run until a selling price is entered in the old system.
- **Invalid EAN** (61: wrong check digit, wrong length, letters or other characters): **blocking**.
  The report lists each article (old id, name) with the EAN and why it is invalid; the real import
  refuses to run until they are fixed or removed in the old system. 12-digit codes are not
  invalid: they are stored as 13-digit EANs with a leading 0 (kilian's rule).
- **EAN carried by several articles** (4 cases): **blocking**. The report lists each EAN with all
  articles carrying it; the real import refuses to run until each EAN is on one article only.
  Articles that are merged because of a shared manufacturer number (below) are not affected: the
  merged article may carry the same EAN once.
- **Manufacturer article number used twice at one vendor** (213 cases, compared after trimming and
  ignoring capitalisation): **warning**. The report lists each vendor and number with all articles
  carrying it (old id, name, EAN, created) so they can be cleaned up in the old system. Articles
  that still share a number at import time are merged into one kilian article:
  - the most recently created article (by its old creation time, then by the higher old id) wins:
    its name, category, prices and manufacturer number are used;
  - the merged article carries the EANs of all merged articles;
  - the movements of all merged articles are carried over to the merged article, so its stock is
    the sum of their stock at every location;
  - each merge is reported with the old ids that became one article.
  Leading and trailing spaces are removed and empty values become none.
- **Old in-house EANs (2099999…)**: imported as ordinary EANs; they are not kilian's custom EANs
  (2100000…), so an article may still get a kilian custom EAN later.
- **Names and texts**: trimmed; control characters removed; texts longer than kilian allows
  cannot occur in this backup but would be cut and reported.
- **Gift boxes**: every box that appears in an old movement is imported, because the history
  refers to it; a box whose stock ends at 0 is imported deactivated (see FR-013). The 4 boxes
  without a name have no movements and are therefore not imported. A box without a name that has
  movements would be named "Kiste <barcode>".
- **Gift box with negative stock** ("2099999000052", −1): imported active with its stock, so the
  totals match; reported.
- **Negative stock** at a real place (for example sales booked without a delivery): imported as it
  is, so kilian matches the old system; listed in the report so the shop can correct it.
- **Fractional stock** (for example 0.5): imported as it is.
- **Locations "Reservierungen"** (holds goods put aside for customers): imported as a stock
  location.
- **Target not empty**: the import refuses to run (trial mode too) and names the kinds that
  already hold records; the maintainer removes them (or uses a fresh database) and runs again, or
  passes `--clear-test-data` (FR-019a).
- **Backup from a different old-database version** (a table or column the import needs is
  missing): the import stops before changing anything and names what is missing.
- **Same backup imported twice**: the second run is refused because kilian is no longer empty,
  unless `--clear-test-data` is given: then the first import is deleted and the backup is imported
  again.
- **`--clear-test-data` on a target with data**: before the first write every app data row of the
  target is deleted, except the migration history and the four fixed movement reasons (FR-019a). A
  trial rolls the deletion back; an import keeps it. The console warns with the number of rows per
  kind before anything is deleted, and the report records that test data was cleared. Without the
  option nothing is deleted.
- **Operator already Entra administrator**: nothing is changed and no administrator snapshot is
  written (FR-020c).
- **Entra administrator is another person** (the usual case in production): the administrator is
  saved in `<report>.admin.json`, replaced by the operator for the run and restored afterwards, also
  after a failure or Ctrl+C. If the snapshot says "none", the operator is removed as administrator
  again.
- **Restoring the Entra administrator fails**: exit code 4, as for the firewall rules, with the
  snapshot file and the `restore-admin` command named.

Old movement rows (each moves an amount of one article from one place to another):

- **"Einkauf" → real place** (about 11,900 rows): a delivery ("Lieferung") with the reason
  "Einkauf" from the article's vendor to that location. Rows booked together with articles of
  several vendors become one delivery per vendor.
- **Real place → real place** (about 4,100 rows, gift boxes included): a transfer ("Umlagerung").
- **Real place → "Verkauf" or "Shöpping Verkauf"** (about 42,700 rows) and back (returns): a
  correction with the fixed reason "Verkauf", lowering (or, for returns, raising) the stock.
  kilian otherwise refuses "Verkauf" on corrections; the import is the only exception.
- **"Korrektur" → real place and back** (about 3,400 rows, stocktake differences included), and
  real place → "Einkauf" (2 rows): a correction with the reason "Korrektur (Altsystem)", which
  the import creates as an Admin reason allowing both directions and deactivates afterwards so it
  is not offered for new corrections.
- **Negative amounts** (about 1,450 rows): treated as the same amount in the opposite direction
  (a negative sale is a return; a negative transfer runs the other way).
- **Rows that change no real place's stock** (between two bookkeeping places, or from a place to
  itself; about 75 rows) and **rows with amount 0** (about 150): skipped; reported as counts.
- **Old comments** ("kaputt", "Eigenbedarf", "Inventur 2016", …): kilian movements have no
  comment, so they are ignored (FR-005).
- **History that goes below 0** (sales booked before the delivery, for example): imported as it
  happened; kilian's rule that transfers and corrections may not leave negative stock applies to
  movements finalized in kilian, not to the imported past.
- **More than 500 articles booked together**: split into several movements of at most 500 lines
  (kilian's limit).

## Requirements *(mandatory)*

### Functional Requirements

**Running the import**

- **FR-001**: The import MUST be a tool the maintainer runs outside the kilian web interface,
  given a backup file of the old KILIAN database and the kilian database to import into.
- **FR-002**: The import MUST offer a trial mode that reads and checks everything and writes the
  full report, but changes nothing in kilian.
- **FR-002a**: The report MUST separate **blocking findings** ("Blockierend": articles without
  vendor, category, name or selling price, articles in a category with sub-categories, categories
  with articles and an unknown proceeds account or tax rate, categories with articles and no name,
  invalid EANs, EANs carried by several articles)
  from **warnings** ("Warnung": shared manufacturer numbers, empty records not imported and every
  other adjustment or skip). Each
  entry MUST list the affected old records (old id, name and the offending value) so they can be
  found and fixed in the old system.
- **FR-002b**: A real import MUST refuse to run, changing nothing, while the backup contains any
  blocking finding, and show the list of blocking findings.
- **FR-002c**: When a decision is needed from the operator (differing calculation factors of
  vendors to be merged), the import MUST ask for it while running and stop without changes if no
  answer is given.
- **FR-003**: A real import MUST be all-or-nothing: if any step fails, nothing of that run remains
  in kilian.
- **FR-004**: The import MUST NOT read the tables `inventoryCorrection`, `inventoryCorrection2`,
  `stockTemp`, `csv`, `sysVar`, `dtproperties` and `sysdiagrams`, nor rely on the old database's
  views, functions or procedures.
- **FR-005**: The import MUST ignore every old field that has no counterpart in kilian (article
  picture, comments, per-article proceeds account, movement comments, parent article, online-shop flags and unit,
  old ids, category match strings, location barcodes and parent places, stocktake device ids)
  without failing.
- **FR-006**: The import MUST write a plain-text report listing per kind the numbers read, imported, adjusted and skipped, and
  every adjustment and skip with the old id, the old value, what was done and why.
- **FR-007**: The import MUST NOT write passwords or connection secrets into the report, its
  output or any file.

**Master data**

- **FR-007a**: The import MUST NOT create empty records: vendors and categories without imported
  articles, locations without imported movements, and tax rates and proceeds accounts that no
  imported record uses (see Edge Cases).
- **FR-008**: The import MUST create the tax rates and proceeds accounts of the old database that
  imported records use.
  Proceeds accounts get the name "Erlöskonto <number>" (the old database has no names), which an
  Admin can rename later.
- **FR-009**: The import MUST create every vendor that has articles, with its name and calculation factor, merging
  vendors whose names differ only in capitalisation or surrounding spaces; differing factors are
  decided by the operator (FR-002c).
- **FR-010**: The import MUST create every category that has articles, and the top-level
  categories above them, with its name, parent and proceeds account.
- **FR-011**: The import MUST create every article with name, vendor, category, buying price,
  selling price, manufacturer article number and its EAN, applying the adjustments in Edge Cases
  so that every imported article satisfies kilian's article rules.
- **FR-011a**: Articles of one vendor that share a manufacturer number at import time MUST be
  merged into one kilian article as described in Edge Cases; the newer article's data wins.
- **FR-012**: The import MUST create a stock location for each real place ("Geschäft STAW",
  "Geschäft WIEN", "Lager STAW", "Lager WIEN", "Reservierungen"; "Lager Grafenegg" has no
  movements and is not imported) and each gift box that appears in an imported movement, and
  MUST NOT create locations for "Einkauf",
  "Verkauf", "Korrektur" and "Shöpping Verkauf".
- **FR-013**: All imported tax rates, proceeds accounts, vendors, categories, articles and
  locations MUST be active, except gift boxes whose final stock is 0 (deactivated) and the reason
  "Korrektur (Altsystem)" (deactivated after the import).
- **FR-014**: Every imported record MUST get a history entry "Erstellt" by the actor
  "Datenübernahme", dated the time of the import, so the history explains where the record came
  from.

**Stock**

- **FR-015**: After the import, kilian's stock of every article at every imported location MUST
  equal the old database's stock at that place (sum moved in minus sum moved out, all movements
  up to the backup); for a merged article, the sum of the stock of the old articles merged into
  it.
- **FR-016**: Imported stock movements MUST be finalized and count for the stock immediately; they
  MUST be recognisable as imported (actor "Datenübernahme") and carry the old row's date and time
  as their creation and finalization time, so kilian lists them under their original date.
- **FR-017**: Every old movement row that changes the stock of a real place MUST be carried over
  into a kilian movement as described under "Old movement rows" in Edge Cases; rows booked
  together (same places, same second, same comment, same person) MUST form one movement.
- **FR-017a**: Each imported movement MUST have history entries recording its creation and its
  finalization by "Datenübernahme" at the old date and time, as kilian shows them for movements
  entered by hand.
- **FR-018**: Old Windows account names MUST NOT be imported; imported movements and history
  entries name "Datenübernahme" as the person.
- **FR-019**: The yearly stocktake counts (`inventory`) MUST NOT be imported as records, since
  kilian has no stocktakes: their effect on stock is already contained in the old movement rows
  (the old system booked each stocktake's differences as movements). They MAY be read as a source
  for missing buying prices (see Edge Cases).

**Preconditions and verification**

- **FR-019a**: The import MUST refuse to run (trial included) while kilian contains any tax rate,
  proceeds account, vendor, category, article, stock location, stock movement or Admin-created
  movement reason, and name the kinds that hold records. The exception is the option
  `--clear-test-data`: when it is given, the import first deletes all app data of the target, inside
  the same write transaction and before the first write, and then imports as on an empty target. The
  deletion covers every app data table in an order that respects the foreign keys, and keeps only the
  migration history (`__EFMigrationsHistory`) and the four fixed movement reasons. The pending
  migration check and the permission check still apply; the account must also be allowed to delete in
  every table that is cleared. Before deleting anything the import MUST print a loud warning with the
  number of rows per kind, and the report MUST record that test data was cleared. A trial rolls the
  deletion back together with everything else, so SC-005 still holds. Without the option nothing is
  deleted and the rule above applies unchanged.
- **FR-020**: Before changing anything, the import MUST check that the backup contains the tables
  and columns it needs, and stop with a message naming what is missing otherwise.
- **FR-020a**: The import MUST run with an account the operator provides and MUST check before
  changing anything that this account may read and write everything the import touches (and, for
  a cloud database, change its network access rules and its Entra administrator); otherwise it
  refuses and names the missing
  permission.
- **FR-020b**: When the target database only accepts connections from allowed networks, the
  import MUST save the current access rules, add a rule for the machine it runs on, and after the
  run restore exactly the saved rules — after success, failure, refusal or cancellation alike. If
  restoring fails, it MUST say so prominently and name how to restore them from the saved copy.
- **FR-020c**: When the target is an Azure SQL server (`--azure-sql-server`), the import MUST, after
  the sign-in and inside the firewall guard, read the server's current Microsoft Entra administrator.
  Unless the operator already is the administrator, it MUST save the current one in a snapshot file
  next to the report (`<report>.admin.json`: the previous administrator, or "none"), make the operator
  the administrator, wait until the target accepts a connection with the operator's token, run, and
  restore the previous administrator in a `finally`, after success, failure, refusal or cancellation
  alike. Restoring "none" removes the administrator. If restoring fails, the import MUST say so
  prominently, name the snapshot file and the `restore-admin` command, and exit with code 4. Setting
  the administrator needs the rights named in FR-020a; if they are missing, the import refuses and
  restores the firewall rule it added.
- **FR-021**: After a real import, the import MUST compare per kind the old and imported counts
  and per location and article the old and new stock, and report every difference. Any stock
  difference MUST make the run fail (and so be undone, FR-003).

### Key Entities *(include if feature involves data)*

- **Old backup**: A full backup of the old KILIAN database; read only, never changed.
- **Import run**: One execution of the tool, trial or real; has a start, an end, an outcome
  (succeeded, failed, trial) and a report.
- **Import report**: Counts per kind and the list of adjustments, skips and verification
  differences, each with the old id and the reason.
- **"Datenübernahme" actor**: The name under which all imported records, history entries and
  movements appear in kilian.
- **Imported movement**: A finalized kilian delivery, transfer or correction made from one or more
  old rows booked together; dated like the old rows.
- **Mapping of old to new records**: Which old vendor, category, article and place became which
  kilian record; used during the run to connect articles to vendors and categories and movements
  to articles and locations. Kept only in the report, not in kilian.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: 100 % of the old articles appear in kilian, alone or as part of a reported merge, and
  100 % of the old vendors, categories and locations that are not empty; every record not imported,
  merged or adjusted is listed in the report with a reason.
- **SC-001a**: 100 % of the blocking findings in the sample backup (295 articles in a category with
  sub-categories, 21 without vendor, 27 without category, 26 without name, 29 without selling price,
  61 invalid EANs, 4 shared EANs) are listed in the trial report with enough detail to find each
  record in the old system.
- **SC-001b**: kilian contains no vendor, category or location without articles or movements after
  the import.
- **SC-002**: For 100 % of articles and imported locations, kilian's stock equals the old stock
  at the time of the backup.
- **SC-003**: 100 % of valid, unique EANs of the old database find their article in kilian.
- **SC-003a**: 100 % of old movement rows are accounted for in the report: carried over into a
  kilian movement or counted as skipped with a reason.
- **SC-004**: A full import of a backup of this size (about 9,000 articles and 62,000 movement
  rows) finishes within 15 minutes, so the switch-over fits into one evening without the shop
  being closed.
- **SC-005**: A trial run leaves kilian exactly as it was (same counts of every kind before and
  after).
- **SC-006**: The maintainer can go from a fresh backup file to an imported kilian by following
  a written guide with no more than one command per step.

## Assumptions

- The import is a one-off switch-over task run by the maintainer, possibly repeated in trial mode
  and against test environments first; it is not a feature for Users or Admins in the web
  interface and needs no German user interface beyond the report texts.
- The old system stays available read-only until the switch-over; there is no synchronisation
  between old and new after the import.
- The backup is a full SQL Server backup of the old KILIAN database in the structure described in
  Context (SQL Server 2019 era); other old-database versions are out of scope.
- The import runs where it can reach the kilian database (locally against a test database, or
  against production with the maintainer's own access); how it authenticates follows kilian's
  existing rules for secrets.
- Old vendor calculation factors (2.0–3.0) and prices (up to 9,999.99) fit kilian's limits; if a
  future backup holds values outside the limits, the record is adjusted to the nearest allowed
  value and reported.
- All imported records are active; deciding which old articles are no longer sold is left to the
  shop after the switch-over (articles can be deactivated in kilian).
- The only movement reason the import creates is "Korrektur (Altsystem)"; Admins can create
  their own reasons for future corrections as before.
- The later selling feature may want to treat the imported "Verkauf" corrections as sales; that
  is its decision, not part of this feature.
- The sample backup is personal business data and is never committed to the repository; tests use
  a small synthetic backup built for the purpose.
