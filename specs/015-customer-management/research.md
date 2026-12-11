# Research: Customer management (Kunden)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-12-10

Each item: Decision, Rationale, Alternatives considered. Numbers of removed items are not reused, so references stay stable.

## R1 Scheduled work under scale-to-zero

**Decision**: One **Azure Container Apps Job** `kilian-maintenance` with a schedule trigger, in the existing Container Apps environment,
running the same image with the argument `--job maintenance`. Cron `17 2 * * *` (UTC, i.e. 03:17/04:17 in Vienna), 0.5 vCPU / 1 GiB,
replica timeout 10 min, retry limit 1, the app's user-assigned managed identity (SQL access as the app). One run does one step:

1. **Customer retention sweep** (FR-046a).

`Program.cs` branches on `--job maintenance` before building the web host: it builds a plain `Host` with `KilianDbContext`, logging/
OpenTelemetry and the retention service, runs it once and exits with 0 (success) or 1 (the step failed). It does **not** run migrations
(the web app owns them; the job checks `__EFMigrationsHistory` contains the migration it needs and exits 1 otherwise).

**Rationale**: The web app scales to zero (`minReplicas = 0`, `infra/main.bicep`), so a `BackgroundService` like `CardPaymentSweeper`
runs only while someone uses the app; holidays would stop the daily sweep (FR-046a "at least daily"). A Container Apps Job stays in the
same service category (Container Apps) and costs nothing within the monthly free grant (see plan, V).

**Alternatives considered**:
- *Hosted service in the web app* – rejected: does not run while scaled to zero.
- *`minReplicas = 1`* – rejected: ~€15–30/month for an always-on replica, against Principle V.
- *Azure Functions timer / Logic App* – rejected: a new service category and a second deployable.
- *Run on app start + on first request of the day* – rejected: no run on days nobody signs in; the sweep's due dates would slip.

## R2 Address fields as plain text

**Decision**: Street, house number, PLZ and Ort are plain text fields with format and length checks only (FR-036): PLZ `^[1-9][0-9]{3}$`,
lengths as in FR-006. No lookup, no dropdown, no directory, no import, and typed address input goes to no external service. Address
lookup was dropped on 2026-12-11 and may follow in a later feature.

**Rationale**: no extra data source, job step, tables or UI pattern; nothing to keep current.

**Alternatives considered**: an official address register or a PLZ list as dropdown source (dropped by the maintainer: source
unavailable, effort out of proportion); an online geocoding API (personal data to a third party).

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
  one of `lineDiscount` and `lineDiscountPercent` is set (`lineDiscount.ambiguous`). `source = "customer"` requires a linked customer
  (`lineDiscount.noCustomer`); the server does not compare the percentage with the customer's current level (trust model below).
- **Removal sticks** (FR-027): `lineDiscountSource: "entered"` with `lineDiscount: 0` (or neither amount nor percent) means "explicitly
  none". 010's rule that a line discount is greater than 0 is relaxed for exactly this case. The till keeps a `discountRemoved` flag per
  line in `basketReducer`; neither recomputation, a count change, a customer replacement nor re-linking applies the default again to a
  flagged line; entering a new discount clears the flag. Stored: `LineDiscountSource = 1 (Entered)` with `LineDiscount = 0` and no percent.
- **Zero rounding** (FR-027b): a percentage that rounds to € 0.00 is stored with its percent, its source and `LineDiscount = 0`; the
  data-model CHECK therefore has no `Source = 0 ⇔ LineDiscount = 0`.
- **Sale request** gains `customer: { id, discountPercent, discountLevelName }` (optional) — the snapshot the till took when the customer
  was linked (spec edge case "keeps the state from when the customer was linked").
- **Arithmetic** (`PosMath`, mirrored in `posMath.ts`, vectors added to `backend/tests/Fixtures/pos-math.json`):
  `LinePercentDiscount(count, unitPrice, p) = Round(|LineAmount(count, unitPrice)| × p / 100)` (positive, half away from zero); the line
  total stays `LineAmount − sign(count) × lineDiscountEuros` (sign-aware for returns). The transaction discount and its distribution are
  unchanged (010 FR-020–FR-022), so it applies after line discounts — the maintainer's "sequential" rule.
- **Trust** (FR-028): cashiers are trusted. The server recomputes euro amounts only; the customer snapshot (level name and percentage),
  each line's source and eligibility are taken as sent, because a cashier may give any line discount by hand anyway. The server still
  refuses a customer that does not exist (`customerNotFound`) or is not active (`customerInactive`, FR-031) at payment.
- **Day figures**: `DayFigures` already sums line discounts into "Rabatte" (`DayFigures.cs`), so customer defaults are included without
  change (FR-032).
- **Test vectors** (`pos-math.json`, both sides, written first): 1 % of € 0.10 → € 0.00 (stored with percent and source); removed discount
  (`entered`, 0) on an eligible line with a linked customer → line total unchanged; the same after a count change, customer replacement
  and re-link (`posMath.test.ts`/`basketReducer` tests for `discountRemoved`).
- **Card payments** (013): the sale input is stored with the card payment and restored (`basketFromSale`); the new fields travel with it.
  Stored inputs of payments in flight during the deploy lack the new fields and default to "entered/eligible", which is their meaning.

**Rationale**: smallest change to the 010 recorder; the shared fixture keeps both sides identical (as R7 of 010).

**Alternatives**: a separate "customer discount" stage between line and transaction discount (rejected by the maintainer); the server
deriving eligibility from today's categories (contradicts "decided when the line is added").

## R6 Linking a customer at finalize: locking and last-sale tracking

**Decision**: `SaleRecorder` reads the customer **after** the register state lock and **before** the articles, with `UPDLOCK, ROWLOCK`
(new lock order: register → state → customer → articles by id → location). It refuses `customerNotFound`/`customerInactive`, and sets
`Customers.LastSaleAt = RecordedAt` for sales (not for cancellations). A `LastSaleAt` update changes the customer's `RowVersion` (ETag), so
an edit form open while that customer is buying gets 412 and the current state; accepted by the maintainer (rare). Anonymisation and deletion take the same customer lock, so a sale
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
  CI collation) and Rabattstufe (dropdown incl. "ohne Rabattstufe"), "Deaktivierte anzeigen", sort per 008, 50 per page. Filters and sort
  live **in memory only** (FR-003): React state in a module-level store (or context above the router outlet) so they survive going to a
  customer's details and back, but never in the address; only `page` is in the URL. They are lost on reload, by design (personal data).
- **API**: `POST /api/customers/query` with the filters in a JSON body (not `GET` with a query string), and `POST /api/customers/card-lookup`
  for scans, so names, phone numbers and card numbers never appear in request URLs, which are logged and sent to Application Insights
  (Principle III/IV). Since only `page` is in the route, no query string of `/kunden` can hold personal data.
- **Till search** ("Kunde suchen"): `POST /api/customers/search` with one term; words split on spaces, each must match one attribute
  (`LIKE '%w%'` over the nine fields, active customers only), top 20 by last name. Returns the slim `TillCustomer` (id, displayName, PLZ, Ort, card number, level), as does
  `card-lookup` (FR-022, FR-024); email, phone and street never reach the till.
- **Volume**: 10 000 customers is a small table; `LIKE '%…%'` scans stay well under 100 ms on Basic. Indexes: `(Status, LastName, FirstName)`
  for the default sort; `CardEan` unique (filtered, not null); `(Status, LastSaleAt)`, `(Status, CreatedAt)` for the sweep; `Plz` for the duplicate check. A seeded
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
each kind (name+place, address) as the slim `DuplicateMatch` {id, displayName, PLZ, Ort, street, house number} (the address is needed to
judge an address match; no email or phone). No keys are stored. The endpoint loads the customers with the **same PLZ** (index on
`Plz`; at most a few hundred rows) and compares the keys of the form values with theirs in C# using one shared function `DuplicateKeys`
(`Kilian.Api/Customers/DuplicateKeys.cs`). SQL cannot express the folding cleanly (ß→ss, "str."/"strasse"→"straße"). Without a PLZ there
is no duplicate check. The frontend does not need the function: the server does the check.

Normalisation (FR-008), applied per field before joining with `|`:

1. Trim, lower-case (invariant culture), remove all spaces.
2. **Names and streets**: `ß` → `ss`. (Order matters: after lower-casing, so `ẞ` and `SS` also fold.)
3. **Streets only**: a trailing or inner `str.` / `str` as street suffix and `strasse` / `straße` all become one form. Implementation: after
   step 2 (`straße` is now `strasse`), replace `strasse` and `str.` at the end of a word group with `str`; `str` without dot at the end
   is kept as is. So `Hauptstraße`, `Hauptstrasse`, `Hauptstr.` and `HAUPTSTR.` yield `hauptstr`.
4. **House number, PLZ, Ort**: as typed, only case and spaces ignored (no folding of ß for Ort: keys use step 1 only).

Compared keys (computed in memory): name key `first|last|plz|ort`, address key `street|houseNumber|plz|ort`; the address key does not exist
when the street is missing.

Unit-test vectors (written first): `Hauptstraße 5` = `Hauptstrasse 5` = `Hauptstr. 5` = `HAUPTSTR.5` (same address key for PLZ/Ort
equal); `Groß` = `GROSS` = `gross` (name); `Maria-Theresien-Str. 3` = `Maria-Theresien-Straße 3`; `Hauptstraße 5a` = `Hauptstraße 5 A`;
`Hauptstraße 5` ≠ `Hauptstraße 50`; `Hauptstraße 5` ≠ `Hauptgasse 5`; `Anna Muster` in 6020 Innsbruck = `ANNA  MUSTER` in 6020 `innsbruck`.

The form calls the endpoint on "Speichern"; with matches it shows a dialog "Möglicher Doppeleintrag" listing them with links and the
actions "Trotzdem speichern" / "Abbrechen". The server never refuses a duplicate (FR-008). Changing the function needs no data migration.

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

## R14 Checkout UI additions

**Decision**: a **customer bar** above the basket (name, level "Stammkunde · 10 %", actions "Kunde wechseln", "Entfernen"), the button
"Kunde suchen" next to the scan field, a customer search dialog (term field, result list, Enter picks the first), and the line discount
dialog gaining a `SegmentedControl` "€ | %" like `DiscountDialog`. A scanned value with the customer prefix and a wrong
check digit is an invalid EAN and handled as in 010 (advanced search prefilled; nothing linked). Once a card payment has started, the
customer bar is locked (no change, no remove) until the payment ends. A line with the default shows "10 % Kundenrabatt"; an excluded line
shows "kein Kundenrabatt" in muted text while a customer is linked. New guideline section 3s "Kunde in der Kassa". Touch sizes per 3p.

## R15 Constitution and cost notes

- The Container Apps Job is the one new Azure resource (Complexity Tracking). Estimated cost €0/month: ~31 runs × ~1 min × 0.5 vCPU ≈
  950 vCPU-s and ≈ 1 900 GiB-s per month against the free grant of 180 000 vCPU-s and 360 000 GiB-s per subscription. Database grows by a few
  MB for customers, inside 2 GB.
- One alert (`alerts.bicep`): a failed `kilian-maintenance` execution (log query on the job's `Failed` status, or no successful
  execution in 36 h). Job outcomes are in the structured log (`Retention {Anonymised} {Deleted}`) and Azure Monitor; there is no
  `MaintenanceRuns` table.
- GDPR access and portability requests are answered manually by an Admin from the details page (spec Assumptions); no export function.
