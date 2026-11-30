# Research: Legacy Data Import

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

Facts about the old database come from restoring the sample backup `KILIAN.bak` (9 November 2026)
into a throwaway `azure-sql-edge` container. The backup was taken on SQL Server 2019
(`D:\MSSQL15.MSSQLSERVER\...`) and restores on SQL Server 2022 and on Azure SQL Edge.

## R1 Reading a `.bak` file

- **Decision**: **One container image, `kilian-import`**, holds both a SQL Server and the tool. The
  image is built from the SQL Server image (`mcr.microsoft.com/mssql/server:2022-latest`; build
  argument `SQL_IMAGE=mcr.microsoft.com/azure-sql-edge:latest` on Apple silicon without Rosetta)
  with the tool published self-contained for the image's architecture, so it needs no .NET runtime.
  The tool is the entry point: it starts `/opt/mssql/bin/sqlservr` as a child process with a random
  `sa` password generated in memory (never written or printed), waits until it accepts connections,
  restores the backup with `RESTORE DATABASE … WITH MOVE` (logical names from
  `RESTORE FILELISTONLY`), reads the old tables with plain SQL queries, and stops the server at the
  end. The operator runs one `podman run` that mounts the folder with the backup at `/import`
  (the report is written there too) and passes the target connection string; nothing else is
  started, no network or second container is needed, and `--rm` removes everything afterwards.
- **Rationale**: Only SQL Server can read the Microsoft Tape Format of a `.bak`. One image with one
  entry point is a single thing to build and run (SC-006), the throwaway SQL Server lives and dies
  with the run, and the staging password never leaves the process.
- **Alternatives considered**: A wrapper script that starts a SQL Server container and a tool
  container on a Podman network (two moving parts, password passed between them through the
  shell). A compose file (the same two containers, plus a compose tool on the host). Parsing the
  MTF format (no maintained .NET library). Restoring into Azure SQL Database (it cannot restore
  `.bak` files).
- **Risk to verify early**: the self-contained .NET 10 binary on the Azure SQL Edge base (Ubuntu
  18.04, older glibc) — the first task builds the image for arm64 and runs `--help`; if it does
  not start, Apple silicon uses the amd64 image under Rosetta instead.
- **Tests**: integration tests do not start the embedded server; they hand the pipeline a
  connection to the `KILIAN_TEST_SQL` server as the staging server (R15).

## R2 Where the tool lives

- **Decision**: A new console project `backend/src/Kilian.Import` that references `Kilian.Api` and
  writes through its `KilianDbContext`, entities and history snapshot helpers
  (`VendorHistory.Created`, `ArticleHistory.Created`, `MovementHistory.Created`,
  `MovementLedger.ForDelivery/ForTransfer/ForCorrection`, `MovementLedger.FinalizedChanges`,
  `Ean.Normalise`). A test project `backend/tests/Kilian.Import.Tests` covers it. The tool is not
  part of the container image.
- **Rationale**: The schema, constraints, collations and history shapes exist exactly once; the
  import cannot drift from what the app expects. Referencing a web project from a console project
  works as for the test projects. Keeping it out of the image keeps the production surface
  unchanged.
- **Alternatives considered**: A command mode inside `Kilian.Api` (`dotnet Kilian.Api.dll import`):
  puts import code and Azure management dependencies into the production image. A separate SQL
  script: no access to the history and EAN rules, no interactive questions, no verification
  logic. A copy of the entity classes: drift.

## R3 Access to the production database

- **Decision**: The operator provides the account (FR-020a). For Azure SQL the tool signs in once
  with **device code** (works inside a container) through `Azure.Identity` and uses that one
  credential for both SQL (token via `SqlConnection.AccessTokenCallback`) and Azure Resource Manager
  (`Azure.ResourceManager.Sql`). Before anything else the **firewall guard** lists the server's
  firewall rules and saves them to a snapshot file next to the report, adds the rule
  `kilian-import-<yyyyMMddHHmmss>` for the client IP, and in a `finally` (also on Ctrl+C) restores
  the snapshot: it deletes rules that are not in the snapshot and recreates or resets rules that
  differ. `restore-firewall --snapshot <file>` repeats the restore by hand. The client IP comes
  from `--client-ip` or, if not given, from the SQL error 40615 of a first connection attempt
  ("Client with IP address '…' is not allowed"), so no third-party IP service is called.
- **Permission check** (before any change): ARM — list firewall rules (read) and the caller's
  ability to write them is proven by creating the rule; a refusal is reported as
  "missing permission Microsoft.Sql/servers/firewallRules/write"; the Entra administrator is covered
  by R16. SQL —
  `HAS_PERMS_BY_NAME` for `SELECT`, `INSERT`, `UPDATE` on every table written and `SELECT` on
  `__EFMigrationsHistory`; `VIEW DEFINITION` is not needed.
- **Rationale**: Matches the maintainer's decision; no new Azure resource, no permanent widening of
  access, and the server returns to the state the IaC defines. One sign-in for both scopes keeps
  the run to one interaction besides the factor questions.
- **Alternatives considered**: Permanent firewall rule or permanent maintainer access via Bicep
  (permanent widening). Bacpac copy of a locally imported database (replacing the production
  database is a heavier, riskier procedure). Container Apps job with a storage account (new Azure
  resources for a one-off task).

## R4 One transaction, trial = rollback

- **Decision**: All writes of a run happen in **one database transaction** without the retry
  execution strategy (the import builds its own `DbContextOptions` without `EnableRetryOnFailure`;
  a failure rolls back and the run ends with exit code 3). A **trial** performs the identical run,
  including the verification (R11), and then rolls back.
- **Rationale**: FR-003 and SC-005 with no separate code path for the trial: the trial finds
  constraint violations and verification differences exactly as the real run would. The volume
  (≈ 400,000 rows, see R9) fits easily in one transaction's log on every Azure SQL tier.
- **Alternatives considered**: A trial that only validates in memory (would miss database
  constraint violations). Batches with compensation (FR-003 forbids partial results).

## R5 Preconditions

- **Decision**: Before restoring or writing: (1) the target has **no pending migrations**
  (`GetPendingMigrationsAsync` is empty; the operator starts the app once against the database
  first); (2) the target is **empty** (FR-019a): no rows in `TaxRates`, `ProceedsAccounts`, `Vendors`,
  `Categories`, `Articles`, `StockLocations`, `StockMovements`, and no `MovementReasons` with
  `FixedKind IS NULL` (not checked with `--clear-test-data`, R17); (3) permissions (R3; R16 and R17 add
  the administrator and `DELETE` rights); (4) the restored backup has every table and column of
  [the legacy schema](./data-model.md#legacy-schema-read) (FR-020).
- **Rationale**: Each refusal names what is wrong and changes nothing (exit code 2).

## R6 Findings: blocking, warnings, questions

- **Decision**: The import first builds the complete in-memory model of the old data and runs all
  checks before it writes. Findings are `Blocking` or `Warning`, each with old id(s), name and the
  offending value. All checks run to the end so the report lists every
  finding at once; any blocking finding then ends the run — trial or real — with exit code 1
  before anything is written. The rules and their categories are listed in
  [data-model.md](./data-model.md#checks).
- **Operator questions**: Only for duplicate vendors with different factors. The tool prints both
  vendors (old id, name, factor, number of articles) and asks "Welchen Kalkulationsfaktor soll der
  zusammengeführte Lieferant bekommen?" with the distinct factors as numbered choices. Answers can
  be given in advance with `--vendor-factor "<name>=<factor>"` (repeatable) so trials and the real
  run give the same answer without typing it again; an answer not matching one of the factors is
  refused. Without a terminal and without a pre-given answer the run stops (exit code 5).
- **Rationale**: Spec FR-002a–c; pre-given answers keep repeated runs reproducible.

## R7 Article merge (shared manufacturer number)

- **Decision**: Group articles by (merged vendor, trimmed manufacturer number, case-insensitive with
  the `Latin1_General_100_CI_AS` semantics approximated by `StringComparer.OrdinalIgnoreCase` after
  trimming — accent-sensitive like the collation). In each group of two or more the newest article
  (old `timestamp`, then higher `articleID`) survives with its name, category, prices and
  manufacturer number; it carries the union of the group's valid EANs; every old movement row and
  stocktake price of the group is attributed to it. The groups are formed **before** the shared-EAN
  check, so an EAN shared only within one merge group is not a finding.
- **Rationale**: Spec Edge Cases; the old procedure `ArticleMerge` did the same in the old system
  (moving stock and inventory rows to the surviving id).
- **Order**: The blocking checks on missing vendor, category, name or selling price and on the
  category level run on **every** old article before merging, because the maintainer fixes them in
  the old system; the finding list does not depend on merge decisions.

## R8 Old movement rows → kilian movements

- **Decision**: Each old `stock` row is normalised (negative amount → swap source and destination,
  positive amount), classified by its places, and grouped:

  | Old source → destination | kilian | Reason |
  |---|---|---|
  | Einkauf (1) → real | Delivery, vendor = article's vendor, one destination location | Einkauf (fixed) |
  | real → real | Transfer | Umlagerung (fixed) |
  | real → Verkauf (2) / Shöpping Verkauf (44) | Correction, negative change | Verkauf (fixed) |
  | Verkauf (2) / Shöpping Verkauf (44) → real | Correction, positive change | Verkauf (fixed) |
  | Korrektur (3) → real, real → Korrektur (3), real → Einkauf (1) | Correction, signed change | Korrektur (Altsystem) |
  | bookkeeping → bookkeeping, a place → itself, amount 0 | skipped, counted | — |

  "Real" means every place that becomes a stock location (R10). The group key is (kilian type,
  reason, source, destination, vendor for deliveries, old `timestamp` truncated to the second,
  `comment`, `usr`); the old user and comment are only used for grouping and never stored (FR-018).
  Within a group, lines for the same (article, location) are summed; a summed correction change of
  0 is dropped; a group without lines is skipped and counted. Groups are split into chunks of at
  most 500 lines (kilian's limit), ordered by article name.
- **Writing**: Movement `Status = Finalized`, `CreatedAt = LastChangedAt = FinalizedAt` = the old
  timestamp converted to UTC (R12); actor id `legacy-import`, name "Datenübernahme" in every
  stamp. Id = `Guid.CreateVersion7(createdAt)` so ids follow time. Lines carry `ArticleName` of the
  (surviving) article. Delivery: one `StockMovementLocation` and one `StockMovementLineCount` per
  line. Transfer: `Quantity` per line. Correction: `LocationId`, signed `Quantity`,
  `EnteredAs = Change`, `BaseStock` = the running stock of the pair before this movement (the
  import replays all movements in time order, so it has it). Ledger rows from the existing
  `MovementLedger.For…` methods; history: `Created` (via `MovementHistory.Created`) and
  `Finalized` (via `MovementLedger.FinalizedChanges`), both at the old timestamp.
- **Rationale**: FR-015–FR-018; reusing the ledger methods guarantees the same stock arithmetic as
  finalizing in the app. Replaying keeps `BaseStock` meaningful in the movement view.
- **Not applied**: The finalizer's business checks (non-negative stock, active article/location,
  fixed reason "Verkauf" not allowed on corrections, vendor match) do not apply to the imported
  past (spec Edge Cases); the database constraints all hold.

## R9 Volume and speed

- **Decision**: EF Core `AddRange` + `SaveChangesAsync` in chunks of 2,000 entities, clearing the
  change tracker after each chunk, inside the one transaction; command timeout 10 minutes.
  Estimated rows: articles ≈ 9,000, EANs ≈ 9,000, movements ≈ 40,000 (after grouping), lines
  ≈ 60,000, line counts ≈ 12,000, ledger rows ≈ 65,000, history entries ≈ 100,000.
- **Rationale**: SC-004 (15 minutes). EF batching reaches several thousand rows per second against
  a local SQL Server; Azure SQL "Basic" is the slowest target and is measured in the quickstart.
  If the measured time exceeds the budget, `SqlBulkCopy` for `StockMovementLines`, `StockEntries`
  and `HistoryEntries` (the three largest tables) on the same connection and transaction is the
  fallback; it is not built up front (Principle II).

## R10 Locations

- **Decision**: Old places 1 Einkauf, 2 Verkauf, 3 Korrektur and 44 Shöpping Verkauf are
  bookkeeping places (fixed list by old id, checked against their labels; a mismatch is a
  precondition error). Every other old place becomes a stock location **if it appears in an
  imported movement** (FR-012, FR-007a). Name = trimmed label, or "Kiste <barcode>" when empty. A
  location whose final stock is 0 for every article is created deactivated (FR-013). Duplicate
  names ignoring case are a blocking finding (kilian requires unique names).
- **Rationale**: The old database has no flag for bookkeeping places; the ids are fixed in its
  procedures (`FaktImport` books sales to 2 and 4/5, `ApplyInventoryCorrection` uses 3).

## R11 Verification

- **Decision**: After writing, inside the transaction: (1) counts per kind compared with the
  expected counts from the in-memory model; (2) `SUM(Delta)` per (article, location) from
  `StockEntries` compared with the old stock (moved in minus moved out over all rows, mapped through
  merges and location mapping, bookkeeping places excluded). Any difference ends the run with exit
  code 3 and a rollback (FR-021); the differences are listed in the report.
- **Rationale**: Independent of the movement mapping code path: the expected stock is computed
  straight from the old rows.

## R12 Time zone of old timestamps

- **Decision**: Old `datetime` values are local Austrian time; they are converted with
  `TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna")`. An ambiguous time (the hour repeated when
  summer time ends) takes the standard-time offset; an invalid time (the skipped hour) is moved
  forward by one hour. kilian stores `datetimeoffset` in UTC.
- **Rationale**: kilian shows times in the browser's local time; without conversion every imported
  movement would appear one or two hours off.

## R13 Buying price derivation

- **Decision**: For an article whose buying price is missing or ≤ 0: the `price` of its most recent
  `inventory` row (by `timestamp`) with a price > 0; otherwise `round(sellingPrice / factor, 2,
  AwayFromZero)` with the merged vendor's factor, at least 0.01. Each derivation is a warning with
  the source ("Inventur 2024" or "aus Verkaufspreis"). For merged articles the rule runs on the
  surviving article, using the group's stocktake rows.

## R14 Report

- **Decision**: A UTF-8 plain-text report in German (`--report`, default
  `kilian-import-<yyyyMMdd-HHmmss>.txt` in the working directory), sections in this order: run
  data (mode, start, end, outcome, backup file name, target server and database name — never a
  connection string or token), "Blockierend", "Fragen und Antworten", "Warnung", counts per kind
  (read / imported / merged / not imported), movement rows per classification, verification. The
  console prints the summary and the path. Format details in
  [contracts/cli.md](./contracts/cli.md#report).
- **Rationale**: FR-006/FR-007; German because the maintainer fixes the data in the German old
  system and the report quotes German names.

## R15 Tests

- **Decision**: Unit tests for the pure parts (classification, grouping, merge, checks, buying
  price, time zone, firewall diff). Integration tests against the `KILIAN_TEST_SQL` server: a
  `LegacyDatabaseBuilder` creates a small synthetic old database (the old tables' `CREATE TABLE`
  statements and a few dozen rows covering every finding and every movement class), backs it up
  with `BACKUP DATABASE … TO DISK` on the same server, and the tests run the tool's restore → check
  → write → verify pipeline into a fresh, migrated kilian database. The Azure firewall guard is
  tested against an in-memory fake of the rule store; the real ARM path is exercised manually
  (quickstart step "Azure trial").
- **Rationale**: Principle I; the sample backup is business data and never enters the repository
  (spec Assumptions).

## R16 Entra administrator guard (FR-020c)

- **Decision**: Only with `--azure-sql-server`, after the device code sign-in and inside the firewall
  guard (R3), the tool:
  1. reads the server's current Microsoft Entra administrator with `Azure.ResourceManager.Sql`
     (`ServerAzureADAdministrator`) and the operator's object id from the sign-in token;
  2. if the operator already is the administrator, changes nothing and writes no snapshot (console:
     "Entra-Administrator bereits gesetzt, keine Änderung nötig");
  3. otherwise writes the snapshot `<report>.admin.json` before any change. Its field
     `previousAdministrator` is either `"none"` or the previous administrator's login name, object id
     and principal type (`User`, `Group` or `Application`). It holds no token, secret or connection
     string;
  4. sets the operator as administrator and waits until the target accepts a connection with the
     operator's token, probing like the firewall guard (every 15 seconds, at most 20 times). If it
     stays unreachable, the run is refused (exit code 2) and both guards restore;
  5. runs the import (R4) and in a `finally`, also on failure, refusal or cancellation, restores the
     previous administrator from the snapshot: it is set again, or removed when the snapshot says
     `"none"`.
  The administrator guard is nested inside the firewall guard, so the administrator is restored
  first and the firewall rules after it. `restore-admin --snapshot <file> --azure-sql-server <resource
  id>` repeats the restore by hand, as `restore-firewall` does.
- **Rights**: write on `Microsoft.Sql/servers/administrators` (for example "SQL Server Contributor"),
  in addition to the firewall rights (FR-020a). The write right cannot be proven without making the
  change, so a refused set is reported as exit code 2 "fehlende Berechtigung
  Microsoft.Sql/servers/administrators/write"; the firewall rule added before is restored.
- **Restore failure**: exit code 4 (as for the firewall, R3), printed with the snapshot path and the
  `restore-admin` command. Exit code 4 takes precedence over every other code.
- **Rationale**: Azure SQL has one Entra administrator per server, and the tool connects with the
  operator's own identity (R3). The change is the same kind of temporary, snapshotted change as the
  firewall rule, so the decision of R3 holds, and the server returns to its previous state within
  the run.
- **Alternatives considered**: The maintainer as permanent Entra administrator (permanent widening).
  Setting the administrator by hand before the run (its restore is then a manual step too). A SQL
  login as administrator (the production server only accepts Entra sign-in).

## R17 Clearing test data (`--clear-test-data`, FR-019a)

- **Decision**: With `--clear-test-data` (accepted by `trial` and `import` only) the target need not
  be empty. Inside the write transaction (R4), before the first write, `TestDataClearing`:
  1. counts the rows of every table it clears, prints the warning with the counts per kind (console
     and report), and records that test data was cleared;
  2. deletes the rows in foreign-key order, dependents first: movement lines, line counts and
     locations, stock entries, history entries, stock movements, article EANs, articles, categories
     (children before parents), vendors, proceeds accounts, tax rates, stock locations, and movement
     reasons with `FixedKind IS NULL`. The list is one constant in the code; a unit test checks that
     it covers every table of the kilian model except `__EFMigrationsHistory`, so a new table cannot be
     forgotten;
  3. keeps `__EFMigrationsHistory` and the four movement reasons with a `FixedKind`;
  4. checks before the first write that every cleared table holds only the kept rows; a mismatch
     ends the run with exit code 3 and a rollback.
  The pending-migration check and the permission check (R5) still apply. `DELETE` is required on
  every cleared table, which includes all written tables. A trial rolls the deletion back with
  everything else (R4, SC-005). There is no interactive confirmation: the option is explicit and the
  warning is printed before the deletion.
- **Rationale**: Test databases are imported again and again during trials. Putting the deletion into
  the same transaction keeps the trial guarantee without a second code path, and the option keeps the
  default (target must be empty) unchanged.
- **Alternatives considered**: `TRUNCATE` (fails on tables that a foreign key references). Dropping
  and recreating the database (needs database-creation rights that a database user does not have on
  Azure SQL, and loses the migrated schema and its permissions). A separate `reset` command (a second
  destructive entry point; the option on `trial` and `import` was requested).
