# Research: Customer management (Kunden)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-12-10

Each item: Decision, Rationale, Alternatives considered. Facts marked **(unverified)** could not be checked from the authoring
session (its network blocks `bev.gv.at`); task T001 verifies them before any importer code is written.

## R1 Scheduled work under scale-to-zero

**Decision**: One **Azure Container Apps Job** `kilian-maintenance` with a schedule trigger, in the existing Container Apps environment,
running the same image with the argument `--job maintenance`. Cron `17 2 * * *` (UTC, i.e. 03:17/04:17 in Vienna), 0.5 vCPU / 1 GiB,
replica timeout 30 min, retry limit 1, the app's user-assigned managed identity (SQL access as the app). One run does, in order:

1. **Customer retention sweep** (FR-046a) — every run.
2. **Address directory check** (FR-037) — every run: a conditional `GET` of the configured source (stored `ETag`/`Last-Modified`);
   an import only when the file changed and its reference date is newer than the one in use.

`Program.cs` branches on `--job maintenance` before building the web host: it builds a plain `Host` with `KilianDbContext`, logging/
OpenTelemetry and the two job services, runs them once and exits with 0 (success) or 1 (any step failed). It does **not** run migrations
(the web app owns them; the job checks `__EFMigrationsHistory` contains the migration it needs and exits 1 otherwise).

**Rationale**: The web app scales to zero (`minReplicas = 0`, `infra/main.bicep`), so a `BackgroundService` like `CardPaymentSweeper`
runs only while someone uses the app; holidays would stop the daily sweep (FR-046a "at least daily") and the weekly check (SC-006). A
Container Apps Job stays in the same service category (Container Apps) and costs nothing within the monthly free grant (see plan, V).

**Alternatives considered**:
- *Hosted service in the web app* – rejected: does not run while scaled to zero.
- *`minReplicas = 1`* – rejected: ~€15–30/month for an always-on replica, against Principle V.
- *Azure Functions timer / Logic App* – rejected: a new service category and a second deployable.
- *Run on app start + on first request of the day* – rejected: no run on days nobody signs in; the sweep's due dates would slip.

## R2 BEV address register as the source of PLZ, Ort and street

**Decision**: Import the BEV product **"Adressregister – Relationale Tabelle Stichtagsdaten"** (CC BY 4.0) and keep only three things:
the PLZ, the place names of each PLZ, and the street names of each (PLZ, place). The importer streams the ZIP (never loads it whole),
reads only the tables it needs, aggregates the distinct `(PLZ, place, street)` triples in memory and bulk-inserts them.

What is known, all **(unverified)** and to be confirmed by T001 against the live download:

| Fact | Belief |
|---|---|
| Format | One ZIP with semicolon-separated CSV tables (relational export), UTF-8 or Windows-1252, header row |
| Tables used | `ADRESSE` (address: `ADRCD`, `GKZ`, `OKZ`, `PLZ`, `SKZ`, …), `STRASSE` (`SKZ`, `STRASSENNAME`), `ORTSCHAFT` (`OKZ`, `ORTSNAME`), possibly `GEMEINDE` (`GKZ`, `GEMEINDENAME`) |
| Size | ZIP in the low hundreds of MB; ~2.4 M addresses, ~65 000 streets, ~2 500 PLZ |
| Cadence | Reference-date releases about twice a year (April, October) |
| URL | Linked from `bev.gv.at` › Services › Downloads › Unentgeltliche Produkte › Adressregister; unknown whether the file URL is stable across releases |
| Licence | CC BY 4.0, attribution "© Österreichisches Adressregister, Stichtagsdaten vom TT.MM.JJJJ" |
| Reference date | In the file name and/or a metadata file inside the ZIP |

**Place name ("Ort")**: an Austrian postal address names the place as in `6020 Innsbruck`. The register's *Ortschaft* is the closest
match and is used as "Ort". A PLZ can cover several Ortschaften (the dropdown then offers them) and an Ortschaft several PLZ. If T001
finds a postal place name (Zustellort / PLZ name) in the files, that one is preferred; the decision is recorded in this file then.

**Design for the unknowns**: the source URL, the CSV encoding, delimiter, table and column names are options (`AddressDirectory:*`)
with defaults set by T001; a tiny fixture ZIP built from the real headers (`backend/tests/Fixtures/address-register/`) pins the parser.
If the URL changes per release, the job reads the download page and follows the first link matching a configured pattern
(`AddressDirectory:LinkPattern`); a parse or layout mismatch fails the import loudly (FR-037/038), never half-imports.

**Volume**: distinct triples ≈ 150 000–300 000 rows; with places ≈ 20 000 rows. ≈ 20–40 MB in SQL per version; two versions exist only
during an import. Memory in the job: a `HashSet` of triples (strings interned per street/place) < 150 MB.

**Rationale**: Offline, fast dropdowns; no personal data leaves the system (FR-041); official and free; meets the maintainer's choice.

**Alternatives considered**: Photon/OSM online API (personal data to a third party, internet needed while typing); Post PLZ list only
(no streets); full BEV with house numbers (0.5–1 GB, not asked for); a paid validation service (cost, third party).

## R3 Swapping the address directory without downtime

**Decision**: Versioned rows. `AddressDirectoryVersions` holds one row per import (reference date, source ETag, row counts, status
`importing | active | retired`). `AddressPlaces` and `AddressStreets` carry `VersionId`. The import writes a new version with
`SqlBulkCopy` (batches of 10 000, `TABLOCK` off), then in one short transaction sets the new version `active` and the old `retired`;
readers always filter on the single active version (`AddressDirectoryState.ActiveVersionId`). Retired versions are deleted in batches
of 5 000 afterwards (and at the start of the next run if a run died). A failed import marks its version `failed` and deletes its rows.

**Rationale**: Readers never see a mix; the previous directory stays usable during and after a failed import (Story 5, scenario 5);
Basic tier (5 DTU) copes with batched inserts at night.

**Alternatives**: `TRUNCATE` + reload (directory empty during the import), table rename/`ALTER SCHEMA TRANSFER` (needs DDL rights the
app identity does not have, and EF model drift), temporal tables (overkill).

## R4 Scrambled customer card numbers

**Decision**: EAN-13 = prefix `2147391` + 5-digit body + GS1 check digit (`Ean` module, weights 3/1). Body = `Scramble(counter)`:

- `counter` comes from a new SQL sequence `CustomerCardNumbers` (`START 0`, `MAXVALUE 99999`, `NO CYCLE`, `NO CACHE`), like the article
  sequence `CustomEanNumbers`.
- `Scramble` is a keyed **4-round Feistel network on 17 bits** (two halves of 9 and 8 bits, round function a fixed integer hash of the
  half and a round constant) with **cycle walking**: apply the 17-bit permutation until the result is below 100 000. This is a bijection
  of 0…99 999, so every counter value gives a different body and consecutive counters give unrelated bodies. The constants live in code
  (`CustomerCards.cs`); they are not a secret (obscurity, not security) and MUST never change once a card is issued (a unit test pins
  ten vectors).
- A generated number that is already taken (a pre-printed card was entered with it) is skipped by drawing the next counter value
  (as `CustomEans.NextAsync`). Exhaustion (SQL error 11728) → `customerRangeExhausted`.
- "Taken" means present in `CustomerCardNumbers` (the table of every number ever issued, R7), so numbers of deleted, anonymised or
  replaced cards are never issued again.

**Rationale**: Meets "not looking like a counter" with a provable bijection and no stored mapping; 100 000 numbers are ample for one shop.

**Alternatives**: affine map `(a·n + b) mod 100000` (consecutive cards differ by a constant `a`, visibly patterned); random draw with
retry (no exhaustion detection, unbounded retries near the end); storing a pre-shuffled table (100 000 rows for nothing).

## R5 Line discounts in € or %, the customer default and recomputation

**Decision**:

- **Request** (`SaleLineInput`) keeps `lineDiscount` (euros) and gains `lineDiscountPercent` (0 < p ≤ 100, two decimals) and
  `lineDiscountSource` (`"entered"` | `"customer"`, default `"entered"`) and `customerDiscountEligible` (bool, default `true`). At most
  one of `lineDiscount` and `lineDiscountPercent` is set (`lineDiscount.ambiguous`). `source = "customer"` requires a linked customer and
  `lineDiscountPercent` equal to the sale's `customer.discountPercent` and an eligible line (`lineDiscount.customerMismatch`).
- **Sale request** gains `customer: { id, discountPercent, discountLevelName }` (optional) — the snapshot the till took when the customer
  was linked (spec edge case "keeps the state from when the customer was linked").
- **Arithmetic** (`PosMath`, mirrored in `posMath.ts`, vectors added to `backend/tests/Fixtures/pos-math.json`):
  `LinePercentDiscount(count, unitPrice, p) = Round(|LineAmount(count, unitPrice)| × p / 100)` (positive, half away from zero); the line
  total stays `LineAmount − sign(count) × lineDiscountEuros` (sign-aware for returns). The transaction discount and its distribution are
  unchanged (010 FR-020–FR-022), so it applies after line discounts — the maintainer's "sequential" rule.
- **Trust**: the server recomputes every euro amount; it accepts the client's customer snapshot and eligibility flags as recorded facts,
  because a cashier may give any line discount by hand anyway — trusting them grants no extra power. The server still refuses a sale whose
  customer does not exist or is not active at finalize (FR-031, `customerInactive`).
- **Day figures**: `DayFigures` already sums line discounts into "Rabatte" (`DayFigures.cs`), so customer defaults are included without
  change (FR-032).
- **Card payments** (013): the sale input is stored with the card payment and restored (`basketFromSale`); the new fields travel with it.
  Stored inputs of payments in flight during the deploy lack the new fields and default to "entered/eligible", which is their meaning.

**Rationale**: smallest change to the 010 recorder; the shared fixture keeps both sides identical (as R7 of 010).

**Alternatives**: a separate "customer discount" stage between line and transaction discount (rejected by the maintainer); the server
deriving eligibility from today's categories (contradicts "decided when the line is added").

## R6 Linking a customer at finalize: locking and last-sale tracking

**Decision**: `SaleRecorder` reads the customer **after** the register state lock and **before** the articles, with `UPDLOCK, ROWLOCK`
(new lock order: register → state → customer → articles by id → location). It refuses `customerNotFound`/`customerInactive`, and sets
`Customers.LastSaleAt = RecordedAt` for sales (not for cancellations). Anonymisation and deletion take the same customer lock, so a sale
and an anonymisation never interleave. Cancellation copies `CustomerId` and the snapshot of the cancelled sale without a customer lock
(the customer may have been anonymised since; the link to the anonymised record stays).

**Rationale**: the retention sweep needs the last sale date cheaply (`LastSaleAt` + index instead of an aggregate over all sales); one
deterministic lock order keeps 010's deadlock analysis valid.

## R7 Anonymisation and erasure

**Decision**:

- **Anonymise** (Admin, or the sweep): in one transaction under the customer lock — set `FirstName`, `LastName`, `Street`, `HouseNumber`,
  `Plz`, `Place`, `Email`, `Phone` and `CardEan` to `NULL`, `Status = Anonymised`, `DiscountLevelId = NULL`; detach the card number in
  `CustomerCardNumbers` (`CustomerId = NULL`, row kept, so it stays blocked); rewrite every `HistoryEntries` row of the customer: keep
  event, time and actor, but drop every change whose field is personal (`firstName`, `lastName`, `street`, `houseNumber`, `plz`, `place`,
  `email`, `phone`, `cardNumber`); add one entry `Anonymised` without changes. Shown as "Anonymisierter Kunde Nr. {Number}" where
  `Number` is the customer's internal number from the sequence `CustomerNumbers` (not personal data, never printed on a card).
- **Delete** (customer without sales; any User, or the sweep): delete the customer row and all its `HistoryEntries`; the card number row in
  `CustomerCardNumbers` stays with `CustomerId = NULL`. Refused with `customerHasSales` when any transaction links it (checked under the lock).
- Sales store only `CustomerId` and the discount snapshot, never a copy of the name, so nothing in the sales needs wiping.
- Label print jobs (006) hold the card EAN for at most 24 h and no name; no change.

**Rationale**: satisfies FR-044/045, SC-005 with no copies to chase; keeps sales linked (maintainer decision).

**Alternatives**: crypto-shredding (a key per customer; complexity without need), soft-deleting history (data still present).

## R8 Customer list filters, search at the till and personal data in URLs

**Decision**:

- **List** (`/kunden`): column filters Name, Adresse, E-Mail, Telefon, Kartennummer (text, substring, case-insensitive via the database's
  CI collation) and Rabattstufe (dropdown incl. "ohne Rabattstufe"), "Deaktivierte anzeigen", sort per 008, 50 per page. Filters stay in
  the browser address (FR-003) as on the article list.
- **API**: `POST /api/customers/query` with the filters in a JSON body (not `GET` with a query string), and `POST /api/customers/card-lookup`
  for scans, so names, phone numbers and card numbers never appear in request URLs, which are logged and sent to Application Insights
  (Principle III/IV). The frontend's error reporting strips the query string of `/kunden` routes.
- **Till search** ("Kunde suchen"): `POST /api/customers/search` with one term; words split on spaces, each must match one attribute
  (`LIKE '%w%'` over the nine fields, active customers only), top 20 by last name.
- **Volume**: 10 000 customers is a small table; `LIKE '%…%'` scans stay well under 100 ms on Basic. Indexes: `(Status, LastName, FirstName)`
  for the default sort; `CardEan` unique (filtered, not null); `(Status, LastSaleAt)`, `(Status, CreatedAt)` for the sweep. A seeded
  10 000-row performance test pins SC-007.

**Alternatives**: full-text index (not on Basic tier's budget, unnecessary at this size); `GET` with query (puts personal data in logs).

## R9 Reusing label printing (006) for customer cards

**Decision**: New endpoint `POST /api/customers/{id}/card-labels` `{ jobId, printerId, count }` (1–50) that calls a new overload of
`LabelPrintService.PrintAsync` taking prepared snapshot items. `LabelSnapshotItem` gains an optional `CustomerId` and a nullable `Price`;
`LabelRenderer.Render(ean, price: null)` lays out the barcode and digits without the price line (same label S0929120, same symbology
code path as articles). Idempotency, printer checks, the 24 h job retention, the connector protocol and the German feedback stay as in
006/011. The log line carries `CustomerId`, never the name.

**Alternatives**: extending `POST /api/label-prints` with mixed item kinds (widens a tested contract for one caller); rendering on the
client (006 renders on the server).

## R10 Duplicate warning

**Decision**: `POST /api/customers/duplicates` `{ id?, firstName, lastName, plz, place, street, houseNumber }` returns up to 5 matches of
each kind (name+place, address), compared case-insensitively with spaces removed (persisted computed columns `NameKey`, `AddressKey`,
indexed). The form calls it on "Speichern"; with matches it shows a dialog "Möglicher Doppeleintrag" listing them with links and the
actions "Trotzdem speichern" / "Abbrechen". The server never refuses a duplicate (FR-008).

## R11 Category exclusion ("kein Kundenrabatt")

**Decision**: `Categories.NoCustomerDiscount bit NOT NULL DEFAULT 0`, edited in the category dialog (Admin, `categories.manage`), part of
the category history. Effective for an article when its category or that category's parent has it (categories have two levels).
`lookupArticle` and the article search results used by the till return `customerDiscountEligible`. The basket line keeps the value from
the moment it was added (spec edge case).

## R12 Discount levels

**Decision**: table `DiscountLevels` (`Name` unique CI, `Percent decimal(5,2)` 0–100, `IsDefault`, `rowversion`); filtered unique index
on `IsDefault = 1`; "set default" clears the previous default in the same transaction. Admin page `/admin/rabattstufen` follows the
vendor page pattern (list + dialog + details with history). Delete refused with `discountLevelInUse` + `customerCount`. Read for every
signed-in user (`discountLevels.view`).

## R13 Address input UI

**Decision**: the PLZ, Ort and street fields use `SearchableSelect` with a new **async options** mode (`loadOptions(term)`, debounced
200 ms, "Keine Treffer." / "Wird geladen…" states) — a sanctioned addition to guideline section 3i, written into
`design-guidelines.md` in the implementing PR. The street field allows keeping free text ("„{text}“ übernehmen") with the inline note
"Straße nicht im Adressregister". Without a directory the three are plain text fields with the note "Adressregister nicht verfügbar".
The attribution line sits under the address group.

## R14 Checkout UI additions

**Decision**: a **customer bar** above the basket (name, level "Stammkunde · 10 %", actions "Kunde wechseln", "Entfernen"), the button
"Kunde suchen" next to the scan field, a customer search dialog (term field, result list, Enter picks the first), and the line discount
dialog gaining a `SegmentedControl` "€ | %" like `DiscountDialog`. A line with the default shows "10 % Kundenrabatt"; an excluded line
shows "kein Kundenrabatt" in muted text while a customer is linked. New guideline section 3s "Kunde in der Kassa". Touch sizes per 3p.

## R15 Constitution and cost notes

- The Container Apps Job is the one new Azure resource (Complexity Tracking). Estimated cost €0/month: ~31 runs × ~3 min × 0.5 vCPU ≈
  2 800 vCPU-s and ≈ 5 600 GiB-s per month against the free grant of 180 000 vCPU-s and 360 000 GiB-s per subscription; the twice-yearly
  import adds ~10–20 min. Download is ingress (free). Database grows by ~30–80 MB (directory) plus a few MB for customers, inside 2 GB.
- One alert (`alerts.bicep`): a failed `kilian-maintenance` execution (log query on the job's `Failed` status, or no successful
  execution in 36 h).
