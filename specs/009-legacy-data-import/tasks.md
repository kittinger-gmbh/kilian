---

description: "Task list for the legacy data import (Datenübernahme aus dem alten KILIAN)"
---

# Tasks: Legacy Data Import (Datenübernahme aus dem alten KILIAN)

**Input**: Design documents from `/specs/009-legacy-data-import/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/cli.md](./contracts/cli.md), [quickstart.md](./quickstart.md)

**Tests**: INCLUDED. Constitution Principle I (Test-First) requires failing tests before implementation: unit tests for the pure mapping and check logic, integration tests against a real SQL Server for restore → check → write → verify (research R15).

**Organization**: Grouped by user story (US1–US3 of the spec), plus a phase for production access (FR-020a/b). Paths are relative to the repository root.

## Format: `- [ ] [ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: US1–US3 (user story phases only)
- **Model**: the most cost-effective of Haiku and Sonnet for each task (rule in `CLAUDE.md`, "Model choice for tasks"). **Haiku is the default. Opus is never used.**
  - **Haiku**: everything fully specified by this file and the design documents: unit tests, records, pure helpers (classification, checks, merges, buying price, time zone), the report writer, reader queries, test builders, running the test suites.
  - **Sonnet**: only where Haiku is likely to fail and a retry costs more: the image Dockerfile (T006), the embedded SQL Server process (T013), the one-transaction run with trial rollback (T020), movement grouping and replay (T044), the movement writer (T046), the firewall guard (T054).
  - **Escalation**: if a Haiku task fails twice (tests stay red, or the result contradicts the design documents), rerun it with Sonnet. If a task fails twice on Sonnet, stop work on it, leave it unchecked and ask the maintainer with a short summary (what was tried, which tests fail, the suspected cause); independent tasks may continue. Never switch to Opus. Record every escalation in the PR description.

## Rules for every task

- Follow `CLAUDE.md`: **install nothing on the host**; run .NET and SQL Server in Podman (`--rm`, named volumes such as `kilian-nuget`). Tests need `KILIAN_TEST_SQL` pointing at the `kilian-sql` container on `kilian-net` (on Apple silicon without Rosetta use `mcr.microsoft.com/azure-sql-edge:latest`). Check `git status` afterwards; never commit `bin/`, `obj/`, reports, snapshots or any `.bak`.
- **The real backup is business data.** Never copy `KILIAN.bak` (or anything derived from it) into the repository or a test. Tests use the synthetic old database of T010 only.
- Code style follows `backend/src/Kilian.Api` (file-scoped namespaces, XML summaries on public types, `sealed` records/classes, nullable, warnings as errors). New projects inherit `backend/Directory.Build.props` and `backend/Directory.Packages.props` (central versions, lock files).
- Write through `Kilian.Api.Data.KilianDbContext` and reuse the app's helpers instead of copying them: `Ean.Normalise`, `TaxRateHistory.Created`, `ProceedsAccountHistory.Created`, `VendorHistory.Created`, `CategoryHistory.Created`, `ArticleHistory.Created`, `StockLocationHistory.Created`, `MovementReasonHistory.Created`, `MovementHistory.Created`, `MovementLedger.ForDelivery/ForTransfer/ForCorrection`, `MovementLedger.FinalizedChanges`, `HistoryEndpoints.Json` for serialising changes. Snapshot helpers read navigation properties (tax rate of an account, account of a category, vendor and category of an article): set them on the entity before calling. If a needed member is `internal`, add `<InternalsVisibleTo Include="Kilian.Import" />` to `backend/src/Kilian.Api/Kilian.Api.csproj` instead of copying code.
- History actor for every imported record and movement: `ActorId = "legacy-import"`, `ActorName = "Datenübernahme"` (constants in one place, T015).
- Report and console texts are German and use the finding codes of [data-model.md](./data-model.md#checks) verbatim. Never print or write a connection string, token, password or old Windows user name (FR-007, FR-018).
- Tests are written first and MUST fail for the right reason before the implementation task starts.
- Shared files touched by several tasks (`backend/Kilian.slnx`, `backend/Directory.Packages.props`, `backend/src/Kilian.Import/ImportRun.cs`, `backend/src/Kilian.Import/Program.cs`, `backend/src/Kilian.Import/Checks/Checks.cs`, `backend/src/Kilian.Import/Report/ReportWriter.cs`, `backend/src/Kilian.Import/Cli/CommandLine.cs`, `backend/src/Kilian.Import/Azure/FirewallGuard.cs`, `backend/src/Kilian.Import/Target/TargetPreconditions.cs`, `backend/tests/Kilian.Import.Tests/Support/LegacyDatabaseBuilder.cs`): only one task at a time may edit them.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Green baseline, the two new projects, the import image.

- [X] T001 Run the baseline from `CLAUDE.md`: start `kilian-sql` on `kilian-net`, run `dotnet test backend` with `KILIAN_TEST_SQL`; record any pre-existing failure for the PR description instead of fixing it here. Leave the SQL container running for later tasks. — Model: Haiku
- [X] T002 Create `backend/src/Kilian.Import/Kilian.Import.csproj` (`Microsoft.NET.Sdk`, `OutputType Exe`, `net10.0`, `AssemblyName kilian-import`, `InvariantGlobalization false`, project reference `../Kilian.Api/Kilian.Api.csproj`, packages `Azure.Identity` and `Azure.ResourceManager.Sql` without versions) and a placeholder `backend/src/Kilian.Import/Program.cs` that prints the usage of [contracts/cli.md](./contracts/cli.md#commands) for `--help` and returns 2 for anything else. — Model: Haiku
- [X] T003 Add `Azure.Identity` and `Azure.ResourceManager.Sql` with their current stable versions to `backend/Directory.Packages.props` (check `dotnet list package --vulnerable --include-transitive` stays clean; pin a transitive package directly as done for `System.Security.Cryptography.Pkcs` if needed). — Model: Haiku
- [X] T004 Create `backend/tests/Kilian.Import.Tests/Kilian.Import.Tests.csproj` (pattern: `backend/tests/Kilian.Api.IntegrationTests/Kilian.Api.IntegrationTests.csproj`: xunit, `Microsoft.NET.Test.Sdk`, runner; references `../../src/Kilian.Import/Kilian.Import.csproj` and `../../src/Kilian.Api/Kilian.Api.csproj`; global `using Xunit`), with one trivial passing test so the project builds. — Model: Haiku
- [X] T005 Add both projects to `backend/Kilian.slnx` (`/src/` and `/tests/` folders), restore in the SDK container so `packages.lock.json` files are generated for both, run `dotnet build backend -c Release` and `dotnet format backend --verify-no-changes`. — Model: Haiku
- [X] T006 Create `backend/src/Kilian.Import/Dockerfile` (research R1): stage 1 `mcr.microsoft.com/dotnet/sdk:10.0` copies `backend/`, `dotnet publish src/Kilian.Import/Kilian.Import.csproj -c Release --self-contained -r linux-$TARGETARCH` mapped to `linux-x64`/`linux-arm64`, `-p:PublishSingleFile=true -o /out`; stage 2 `ARG SQL_IMAGE=mcr.microsoft.com/mssql/server:2022-latest`, `FROM ${SQL_IMAGE}`, copies `/out/kilian-import` to `/opt/kilian-import/`, `WORKDIR /import`, `ENTRYPOINT ["/opt/kilian-import/kilian-import"]`, runs as the image's `mssql` user (uid 10001) so `/var/opt/mssql` stays writable. Build it from the repository root with `podman build -f backend/src/Kilian.Import/Dockerfile -t kilian-import .` and, on Apple silicon, also with `--build-arg SQL_IMAGE=mcr.microsoft.com/azure-sql-edge:latest`; run `podman run --rm kilian-import --help` for both. **Risk check (research R1)**: if the binary does not start on the Azure SQL Edge base (glibc), record it and document in `specs/009-legacy-data-import/quickstart.md` that Apple silicon uses the amd64 image under Rosetta. — Model: Sonnet
- [X] T007 Add a step to the `backend` job in `.github/workflows/ci.yml` after "Test" that builds the import image without pushing (`docker build -f backend/src/Kilian.Import/Dockerfile -t kilian-import:ci .`). — Model: Haiku

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Synthetic old database for tests, embedded SQL Server, restore, reader, the run frame (preconditions, one transaction, trial rollback), findings and report skeleton, command parsing. Shared by every story.

**⚠️ CRITICAL**: No user story work can begin until T008–T024 are complete.

### Tests first

- [X] T008 [P] Create `backend/tests/Kilian.Import.Tests/Support/TargetDatabase.cs`: creates a uniquely named database on the `KILIAN_TEST_SQL` server, applies the kilian migrations (`new KilianDbContext(options).Database.MigrateAsync()`), exposes its connection string and a `KilianDbContext` factory, drops the database on dispose (pattern: `backend/tests/Kilian.Api.IntegrationTests/Support/KilianFactory.cs` lines 160–190); without `KILIAN_TEST_SQL` construction throws (tests fail, never skip). — Model: Haiku
- [X] T009 [P] Write failing unit tests `backend/tests/Kilian.Import.Tests/Cli/CommandLineTests.cs` for `CommandLine.Parse` per [contracts/cli.md](./contracts/cli.md): `trial`/`import` require `--backup`; `--report` default `kilian-import-<yyyyMMdd-HHmmss>.txt` in the backup's folder; `--vendor-factor "Schaut=2,5"` and `"Schaut=2.5"` both parse (repeatable, name case-insensitive, duplicates refused); `restore-firewall` requires `--snapshot` and `--azure-sql-server`; unknown options → exit code 2 with a German message; connection strings are never accepted as arguments. — Model: Haiku
- [X] T010 Create `backend/tests/Kilian.Import.Tests/Support/LegacyDatabaseBuilder.cs`: creates a uniquely named database on the `KILIAN_TEST_SQL` server with the old tables and columns of [data-model.md](./data-model.md#legacy-schema-read) **with the old types** (`taxRates`, `accounts`, `vendor`, `category`, `article`, `location`, `stock`, `inventory`, plus empty `inventoryCorrection`, `inventoryCorrection2`, `stockTemp`, `csv` to prove they are ignored), fluent methods to add rows (`Vendor(id, label, factor)`, `Category(...)`, `Article(...)`, `Location(...)`, `Stock(...)`, `Inventory(...)`), a `Clean()` preset (bookkeeping places 1 "Einkauf", 2 "Verkauf", 3 "Korrektur", 44 "Shöpping Verkauf"; places 4 "Geschäft STAW", 6 "Lager STAW", 8 "Lager Grafenegg" without movements, box 13 "Weihnachten 2" with barcode; tax rates 20/10; accounts 4000/4001; two top-level categories with sub-categories; three vendors; a dozen valid articles) and `BackupAsync()` that runs `BACKUP DATABASE … TO DISK = '/var/opt/mssql/data/<name>.bak'` on the same server and returns that server-side path. Drops the database (not the file) on dispose. — Model: Haiku
- [X] T011 [P] Write failing integration tests `backend/tests/Kilian.Import.Tests/Integration/LegacyRestoreTests.cs`: restoring the `Clean()` backup through `LegacyRestore` with the test server as staging server yields a readable database under a random name; `LegacyReader` returns exactly the rows of the builder (types, nulls, `decimal(10,1)` amounts, `datetime` timestamps); a backup lacking `stock.comment` → precondition error naming `stock.comment` (FR-020); the restored database is dropped afterwards. — Model: Haiku
- [X] T012 [P] Write failing integration tests `backend/tests/Kilian.Import.Tests/Integration/RunFrameTests.cs` (research R4, R5): a target with pending migrations → exit code 2 "Ausstehende Migrationen"; a target containing a vendor (or a tax rate, account, category, article, location, movement, or a `MovementReason` with `FixedKind IS NULL`) → exit code 2 naming the kinds that hold records (FR-019a), the four fixed reasons alone are fine; a target login lacking `INSERT` on `Articles` → exit code 2 naming the permission (FR-020a; create a contained user with `SELECT` only for this test); a trial of the `Clean()` backup leaves every target table's row count unchanged (SC-005) and exits 0; an exception thrown by a test hook after the first write rolls everything back (exit code 3). — Model: Haiku

### Implementation

- [X] T013 Implement `backend/src/Kilian.Import/Legacy/EmbeddedSqlServer.cs` (research R1): `StartAsync()` starts `/opt/mssql/bin/sqlservr` as a child process with `ACCEPT_EULA=Y` and `MSSQL_SA_PASSWORD` set to a random password generated in memory (`RandomNumberGenerator`, ≥ 20 chars with upper, lower, digit, symbol), never logged; its stdout/stderr are swallowed except a final error excerpt on failure; polls `SELECT 1` on `localhost,1433` until ready (timeout 120 s → exit code 3 "Der eingebettete SQL Server ist nicht gestartet"); exposes the connection string to the restore; `DisposeAsync()` sends `SHUTDOWN WITH NOWAIT`, waits, kills the process if needed. Used only by the CLI path; tests pass their own staging connection. — Model: Sonnet
- [X] T014 Implement `backend/src/Kilian.Import/Legacy/LegacyRestore.cs` (`RESTORE FILELISTONLY` → logical names, `RESTORE DATABASE [kilian_legacy_<guid>] FROM DISK = @path WITH MOVE … TO '/var/opt/mssql/data/<db>_<n>'`, drop on dispose with `SINGLE_USER WITH ROLLBACK IMMEDIATE`) and `backend/src/Kilian.Import/Legacy/LegacyReader.cs` + `backend/src/Kilian.Import/Legacy/LegacyData.cs` (records `LegacyTaxRate`, `LegacyAccount`, `LegacyVendor`, `LegacyCategory`, `LegacyArticle`, `LegacyLocation`, `LegacyMovementRow`, `LegacyStocktakePrice` exactly as in [data-model.md](./data-model.md#in-memory-model); a schema check against `INFORMATION_SCHEMA.COLUMNS` for every table and column read, before reading; plain `SqlCommand` queries, no views/functions/procedures; `inventory` read as `articleID, price, timestamp WHERE price > 0`), until T011 passes. — Model: Haiku
- [X] T015 [P] Implement `backend/src/Kilian.Import/ImportActor.cs` (`Id = "legacy-import"`, `Name = "Datenübernahme"`, `HistoryEntry NewEntry(HistoryEntityType, Guid, HistoryEvent, IReadOnlyList<HistoryChange>, DateTimeOffset)` serialising with `HistoryEndpoints.Json`) and `backend/src/Kilian.Import/Checks/Finding.cs` (`FindingSeverity { Blocking, Warning, Answer }`, record `Finding(Severity, Code, IReadOnlyList<int> OldIds, string? Name, string? Value, string Message)`) and `backend/src/Kilian.Import/Checks/Findings.cs` (collector with `HasBlocking`). — Model: Haiku
- [X] T016 [P] Implement `backend/src/Kilian.Import/Cli/CommandLine.cs` and `backend/src/Kilian.Import/Cli/ExitCodes.cs` (0 ok, 1 blocking, 2 precondition, 3 failure, 4 firewall restore failed, 5 cancelled/no answer) until T009 passes. — Model: Haiku
- [X] T017 [P] Implement `backend/src/Kilian.Import/Report/ImportReport.cs` (model: mode, start, end, outcome, backup file name only, target server and database name parsed from the connection string with `SqlConnectionStringBuilder` — never the string itself, findings, counts per kind `read/imported/merged/notImported`, movement classification counts, verification results) and `backend/src/Kilian.Import/Report/ReportWriter.cs` writing the sections of [contracts/cli.md](./contracts/cli.md#report) in that order, UTF-8, German, numbers with German formatting (`2,5`); empty sections print "keine". — Model: Haiku
- [X] T018 [P] Write unit tests `backend/tests/Kilian.Import.Tests/Report/ReportWriterTests.cs`: section order; a finding line starts with `[code]`; a connection string with `Password=` given to the report never appears in the output; German number formatting. Make them pass with T017. — Model: Haiku
- [X] T019 Implement `backend/src/Kilian.Import/Target/TargetPreconditions.cs` (research R5): pending migrations (`GetPendingMigrationsAsync`), emptiness of the kinds listed in FR-019a, permissions via `HAS_PERMS_BY_NAME` (`SELECT`, `INSERT`, `UPDATE` on `TaxRates`, `ProceedsAccounts`, `Vendors`, `Categories`, `Articles`, `ArticleEans`, `StockLocations`, `MovementReasons`, `StockMovements`, `StockMovementLocations`, `StockMovementLines`, `StockMovementLineCounts`, `StockEntries`, `HistoryEntries`; `SELECT` on `__EFMigrationsHistory`), each refusal a German message naming kinds/permissions. — Model: Haiku
- [X] T020 Implement `backend/src/Kilian.Import/ImportRun.cs` (research R4, data-model "Run state"): phases preconditions → restore → read → checks → questions → write → verify → commit (import) or rollback (trial); one `KilianDbContext` built with `UseSqlServer(target, sql => sql.CommandTimeout(600))` and **without** `EnableRetryOnFailure`; one `BeginTransactionAsync` for all writes; a staging connection factory parameter (CLI: `EmbeddedSqlServer`; tests: `KILIAN_TEST_SQL`); a test hook `Func<string, Task>? afterPhase` for failure injection; console progress one line per phase; `CancellationToken` honoured everywhere; restored database dropped and report written in `finally`. Write phase and checks are empty stubs filled by the stories. Until T012 passes (the vendor example in T012 only needs preconditions). — Model: Sonnet
- [X] T021 Wire `backend/src/Kilian.Import/Program.cs`: parse (T016), start `EmbeddedSqlServer` (T013), read `KILIAN_IMPORT_TARGET` from the environment (missing → exit 2), run `ImportRun`, Ctrl+C → cancellation (exit 5), print the report path and outcome, return the exit code. — Model: Haiku
- [X] T022 [P] Implement `backend/src/Kilian.Import/Mapping/LegacyTime.cs` (research R12: `Europe/Vienna`; ambiguous → standard-time offset; invalid → +1 hour; returns UTC `DateTimeOffset`) with unit tests `backend/tests/Kilian.Import.Tests/Mapping/LegacyTimeTests.cs` written first: `2016-03-02 18:35:29.307` → `17:35:29.307Z`; `2020-07-01 12:00` → `10:00Z`; `2021-10-31 02:30` (ambiguous) → `01:30Z`; `2021-03-28 02:30` (invalid) → `01:30Z`. — Model: Haiku
- [X] T023 [P] Implement `backend/src/Kilian.Import/Mapping/TextCleaner.cs` (trim, remove `\u0000`–`\u001F` and `\u007F`, report whether something was removed; empty after cleaning → null) with unit tests `backend/tests/Kilian.Import.Tests/Mapping/TextCleanerTests.cs` written first. — Model: Haiku
- [X] T024 Build the image again (T006) and run the CLI end to end against a migrated empty local database on `kilian-net` with a synthetic backup copied out of the test server (`podman cp kilian-sql:/var/opt/mssql/data/<name>.bak`) into a temp folder **outside** the repository: `podman run --rm -it --network kilian-net -v <folder>:/import -e KILIAN_IMPORT_TARGET kilian-import trial --backup /import/<name>.bak` restores, reads, writes nothing yet, exits 0 and leaves a report in `<folder>`. — Model: Haiku

**Checkpoint**: the tool runs in its container, restores a backup, refuses wrong targets, and rolls back trials.

---

## Phase 3: User Story 1 - Import master data (Priority: P1) 🎯 MVP

**Goal**: Tax rates, proceeds accounts, vendors (merged), categories, articles (merged) with EANs, all checks that guard them, nothing empty imported.

**Independent Test**: Trial and import of synthetic backups into an empty migrated database; counts and spot checks against the builder's rows; blocking backups write nothing.

### Tests for User Story 1

- [X] T025 [P] [US1] Write failing unit tests `backend/tests/Kilian.Import.Tests/Checks/ArticleChecksTests.cs` for the blocking article checks of [data-model.md](./data-model.md#checks), each on every old article **before** merging (research R7 "Order"): `articleNoVendor` (null or unknown vendor id), `articleNoCategory` (null or unknown), `articleNoName` (empty after `TextCleaner`), `articleNoSellingPrice` (null or ≤ 0), `articleInParentCategory` (category has sub-categories), `categoryUnknownAccount` (category **with articles** whose account is not in `accounts`; without articles no finding), `valueOutOfRange` (price > 99,999.99, factor outside 1.00–9.99, name longer than 200 after cleaning); an article with two problems yields two findings; each finding lists old id, name and EAN. — Model: Haiku
- [X] T026 [P] [US1] Write failing unit tests `backend/tests/Kilian.Import.Tests/Checks/EanChecksTests.cs`: `eanInvalid` with the reasons from `Ean.Normalise` (`4037846136569_m` → invalidFormat, `060450` → invalidLength, `2099999000276` → invalidCheckDigit); a 12-digit UPC is valid and normalised with a leading 0; `eanShared` lists the EAN with every article carrying it, but **not** when all carriers are in the same article merge group (T028); empty EAN → no EAN, no finding. — Model: Haiku
- [X] T027 [P] [US1] Write failing unit tests `backend/tests/Kilian.Import.Tests/Mapping/VendorMergeTests.cs` (research R6): names equal after trim ignoring case merge; name from the lowest old id; equal factors → no question, `vendorMerged` warning; differing factors → a question with the distinct factors; an answer from `--vendor-factor` that is one of the factors is used and recorded as `Answer` finding; an answer not among the factors is refused; no answer and no terminal → exit code 5. — Model: Haiku
- [X] T028 [P] [US1] Write failing unit tests `backend/tests/Kilian.Import.Tests/Mapping/ArticleMergeTests.cs` (research R7): grouping by (merged vendor, trimmed manufacturer number ignoring case); survivor = newest old `timestamp`, tie → higher old id; survivor's name, category, prices, manufacturer number win; EANs are the union (deduplicated); `manufacturerNumberShared` warning lists vendor, number and every article (old id, name, EAN, created); `articlesMerged` warning lists old ids → survivor; singletons are groups of one; empty manufacturer numbers never group. — Model: Haiku
- [X] T029 [P] [US1] Write failing unit tests `backend/tests/Kilian.Import.Tests/Mapping/BuyingPriceTests.cs` (research R13): price > 0 kept; missing/≤ 0 → newest stocktake price > 0 of the group ("Inventur" source); none → `round(selling / factor, 2, AwayFromZero)` with the merged vendor's factor, at least 0.01 ("aus Verkaufspreis"); each derivation a `buyingPriceDerived` warning with the source. — Model: Haiku
- [X] T030 [P] [US1] Write failing unit tests `backend/tests/Kilian.Import.Tests/Mapping/EmptyRecordsTests.cs` (FR-007a): vendors without articles, sub-categories without articles, top-level categories without imported sub-categories and without own articles, accounts not used by an imported category, tax rates not used by an imported account are not imported and each yields a `notImportedEmpty` warning; emptiness is decided after merging. — Model: Haiku
- [X] T031 [US1] Write failing integration tests `backend/tests/Kilian.Import.Tests/Integration/MasterDataImportTests.cs` with `LegacyDatabaseBuilder`: (a) `Clean()` import → exact counts per kind, every vendor/category/article/EAN/account/tax rate as built (names, factor, parent, account, prices, manufacturer number, normalised EAN), proceeds accounts named "Erlöskonto 4000", every record `IsActive`, one `Created` history entry each by "Datenübernahme"; (b) a backup with one blocking finding of each kind → exit code 1, nothing written, report lists all of them; (c) duplicate vendors with differing factors and a pre-given answer → one vendor with the chosen factor; (d) two articles of one vendor sharing manufacturer number "504978" → one article with the newer data and both EANs; (e) a vendor and a category without articles and account 4002 unused → not in the target, warnings in the report; (f) the ignored tables contain rows and nothing breaks (FR-004). — Model: Haiku

### Implementation for User Story 1

- [X] T032 [P] [US1] Implement `backend/src/Kilian.Import/Checks/Checks.cs` (article, category and value checks) and `backend/src/Kilian.Import/Checks/EanChecks.cs` until T025 and T026 pass. — Model: Haiku
- [X] T033 [P] [US1] Implement `backend/src/Kilian.Import/Mapping/VendorMerge.cs` and `backend/src/Kilian.Import/Checks/VendorFactorQuestion.cs` (console question text exactly as in [contracts/cli.md](./contracts/cli.md#interaction); `Console.IsInputRedirected` → no terminal) until T027 passes. — Model: Haiku
- [X] T034 [P] [US1] Implement `backend/src/Kilian.Import/Mapping/ArticleMerge.cs` until T028 passes. — Model: Haiku
- [X] T035 [P] [US1] Implement `backend/src/Kilian.Import/Mapping/BuyingPrice.cs` until T029 passes. — Model: Haiku
- [X] T036 [US1] Implement `backend/src/Kilian.Import/Mapping/MasterDataPlan.cs`: from `LegacyData` + merges build the planned tax rates, accounts, vendors, categories and articles with new `Guid.CreateVersion7()` ids and the old→new maps; apply `EmptyRecords` until T030 passes. — Model: Haiku
- [X] T037 [US1] Implement `backend/src/Kilian.Import/Target/MasterDataWriter.cs`: insert in FK order (tax rates → accounts → vendors → categories (parents first) → articles with EANs), set navigation properties before calling each `…History.Created`, add one `Created` entry per record via `ImportActor` at the import time, `SaveChangesAsync` in chunks of 2,000 with `ChangeTracker.Clear()` (research R9); hook into the write phase of `ImportRun` together with the checks and questions, until T031 passes. — Model: Haiku
- [X] T038 [US1] Extend `backend/src/Kilian.Import/Target/Verification.cs` with the count check per kind (research R11, part 1): imported counts in the target equal the plan's counts; a difference → exit code 3 and rollback, listed under "Prüfung". Add a case to T031 that injects a wrong count through the test hook. — Model: Haiku

**Checkpoint**: an empty kilian receives all master data from a clean backup; blocking backups write nothing.

---

## Phase 4: User Story 2 - Import stock and its history (Priority: P1)

**Goal**: Locations, the "Korrektur (Altsystem)" reason and every old movement row as finalized kilian movements at their original time; stock per article and location equals the old stock.

**Independent Test**: Synthetic backups with every movement class; kilian's stock per (article, location) equals the old in-minus-out; the movement list shows the expected movements.

### Tests for User Story 2

- [X] T039 [P] [US2] Write failing unit tests `backend/tests/Kilian.Import.Tests/Mapping/MovementClassifierTests.cs` for the table in [research.md R8](./research.md#r8-old-movement-rows--kilian-movements): negative amount swaps source and destination; 1 → real = delivery "Einkauf"; real → real = transfer "Umlagerung"; real → 2 or 44 = correction "Verkauf" negative; 2 or 44 → real = correction "Verkauf" positive; 3 → real, real → 3, real → 1 = correction "Korrektur (Altsystem)" signed; bookkeeping → bookkeeping, a place → itself, amount 0 = skipped with reason; amount with one decimal kept exactly. — Model: Haiku
- [X] T040 [P] [US2] Write failing unit tests `backend/tests/Kilian.Import.Tests/Mapping/MovementGroupingTests.cs`: group key (type, reason, source, destination, vendor for deliveries, timestamp truncated to the second, comment, user); deliveries split per article vendor (after vendor and article merges); same (article, location) in a group summed; a correction line summing to 0 dropped; an empty group skipped and counted; more than 500 lines split into chunks of ≤ 500 ordered by article name; `BaseStock` of a correction line = running stock of the pair before the movement (replay in time order, then old id); `OccurredAt` via `LegacyTime`; movement ids `Guid.CreateVersion7(occurredAt)`. — Model: Haiku
- [X] T041 [P] [US2] Write failing unit tests `backend/tests/Kilian.Import.Tests/Mapping/LocationPlanTests.cs` (research R10): bookkeeping ids 1, 2, 3, 44 with labels "Einkauf", "Verkauf", "Korrektur", "Shöpping Verkauf" (a different label → precondition error); every other place used by an imported movement becomes a location, unused ones are `notImportedEmpty`; empty label → "Kiste <barcode>"; final stock 0 for every article → `IsActive = false`; two names equal ignoring case → `locationNameDuplicate` (blocking); negative final stock pairs → `negativeStock` warnings. — Model: Haiku
- [X] T042 [US2] Write failing integration tests `backend/tests/Kilian.Import.Tests/Integration/StockImportTests.cs`: a backup with at least one row of every class (including a negative sale, a fractional amount `0.5`, a gift box that ends at 0 and one that still holds goods, a row between bookkeeping places, a zero row, rows of two merged articles) → (a) `SUM(Delta)` per (article, location) equals the builder's in-minus-out for every pair (FR-015, merged articles summed); (b) a delivery "Einkauf" from the article's vendor with one location and one line count; a transfer with source and destination; corrections with reasons "Verkauf" and "Korrektur (Altsystem)", signed quantities, `EnteredAs = Change` and `BaseStock`; (c) every movement `Finalized`, `CreatedAt = FinalizedAt` = old time in UTC, all stamps "Datenübernahme", with a `Created` and a `Finalized` history entry at that time; (d) "Korrektur (Altsystem)" exists, inactive, `FixedKind` null, direction both; (e) the empty box is inactive, "Lager Grafenegg" absent; (f) no old Windows user name appears in any target table or in the report. — Model: Haiku

### Implementation for User Story 2

- [X] T043 [P] [US2] Implement `backend/src/Kilian.Import/Mapping/MovementClassifier.cs` until T039 passes. — Model: Haiku
- [X] T044 [US2] Implement `backend/src/Kilian.Import/Mapping/MovementGrouping.cs` (grouping, merging lines, chunking, replay for `BaseStock`, `PlannedMovement` records) until T040 passes. — Model: Sonnet
- [X] T045 [P] [US2] Implement `backend/src/Kilian.Import/Mapping/LocationPlan.cs` until T041 passes; extend `MasterDataPlan`/`EmptyRecords` so locations follow the same rule. — Model: Haiku
- [X] T046 [US2] Implement `backend/src/Kilian.Import/Target/MovementWriter.cs` (research R8, R9): create locations (with `StockLocationHistory.Created`) and the reason "Korrektur (Altsystem)" (`MovementReasonHistory.Created`, created inactive); per `PlannedMovement` build `StockMovement` (`Status = Finalized`, reason id — fixed ids `MovementReason.PurchaseId`, `SaleId`, `TransferId` or the new reason —, vendor/source/destination, all stamps and `FinalizedByName` from `ImportActor`), `StockMovementLocation` + `StockMovementLineCount` for deliveries, `Quantity` for transfers, `LocationId`/`Quantity`/`EnteredAs`/`BaseStock` for corrections, `ArticleName` of the surviving article; ledger rows from `MovementLedger.For…`; history `Created` via `MovementHistory.Created(type, header, lines, names)` (build `MovementNames` once for all vendors, locations, reasons, articles) and `Finalized` via `MovementLedger.FinalizedChanges`, both at `OccurredAt`; chunks of 2,000 entities with `ChangeTracker.Clear()`; wire into `ImportRun` after master data, until T042 (b)–(f) pass. — Model: Sonnet
- [X] T047 [US2] Extend `backend/src/Kilian.Import/Target/Verification.cs` with the stock check (research R11, part 2): expected stock computed straight from `LegacyMovementRow`s (in minus out, mapped through article merges and the location plan, bookkeeping places excluded), compared with `SUM(Delta)` grouped by (article, location) in the target inside the transaction; any difference → exit code 3, rollback, every difference listed under "Prüfung"; add movement counts per classification to the report. Until T042 (a) passes, plus a case that injects a wrong ledger row through the test hook. — Model: Haiku

**Checkpoint**: the full old data, master data and history, imports into an empty kilian with matching stock.

---

## Phase 5: User Story 3 - Check the result before and after (Priority: P2)

**Goal**: A trial report that lists every blocking finding and warning with enough detail to fix the old data, identical behaviour between trial and import, clean failure handling.

**Independent Test**: Trials of synthetic backups produce the expected report; the target is unchanged afterwards; failures and cancellation leave nothing behind.

- [X] T048 [P] [US3] Write failing integration tests `backend/tests/Kilian.Import.Tests/Integration/TrialReportTests.cs`: a backup with one instance of **every** finding code of [data-model.md](./data-model.md#checks) → the trial exits 1, the report's "Blockierend" and "Warnung" sections contain each code once with old id, name and value, "Fragen und Antworten" contains the factor answer, "Zahlen" has read/imported/merged/not-imported per kind, and the target is unchanged; a clean backup → trial exit 0 with "Prüfung: OK" for counts and stock and the target unchanged (SC-005); the same backup as `import` → exit 0 and the data present; a second `import` → exit 2 (target not empty). — Model: Haiku
- [X] T049 [P] [US3] Write failing integration tests `backend/tests/Kilian.Import.Tests/Integration/CancellationTests.cs`: cancelling the token during the write phase → exit code 5, nothing in the target, the restored legacy database dropped, a report with outcome "Abgebrochen". — Model: Haiku
- [X] T050 [US3] Complete `backend/src/Kilian.Import/Report/ReportWriter.cs` and `backend/src/Kilian.Import/ImportRun.cs` until T048 and T049 pass: all checks run to the end before the run stops on blocking findings (research R6); outcome texts "Probelauf beendet (zurückgerollt)", "Übernahme abgeschlossen", "Blockiert", "Fehlgeschlagen (zurückgerollt)", "Abgebrochen"; console summary prints the number of blocking findings and warnings and the report path. — Model: Haiku

**Checkpoint**: the maintainer can iterate trial → fix old data → trial until clean, then import.

---

## Phase 6: Production access (FR-020a, FR-020b)

**Purpose**: Device code sign-in for SQL and ARM, firewall snapshot/add/restore, `restore-firewall`.

- [X] T051 [P] Write failing unit tests `backend/tests/Kilian.Import.Tests/Azure/FirewallGuardTests.cs` against an in-memory `IFirewallRuleStore` fake (research R3): the snapshot file `<report>.firewall.json` is written before any change and contains every rule (name, start IP, end IP); a rule `kilian-import-<yyyyMMddHHmmss>` for the client IP is added; restore deletes rules not in the snapshot, recreates missing ones and resets changed ones, leaving the store equal to the snapshot; restore runs after success, failure, blocking findings and cancellation; a failing restore → exit code 4, which wins over every other code, and the console/report name the snapshot file and the `restore-firewall` command; `restore-firewall --snapshot` restores a store from a file; a refused list/create → exit code 2 "fehlende Berechtigung Microsoft.Sql/servers/firewallRules/write". — Model: Haiku
- [X] T052 [P] Write failing unit tests `backend/tests/Kilian.Import.Tests/Azure/ClientIpTests.cs`: `--client-ip` wins; otherwise the IP is parsed from SQL error 40615's message ("Client with IP address '203.0.113.7' is not allowed to access the server."); no IP found → exit code 2 asking for `--client-ip`. — Model: Haiku
- [X] T053 Implement `backend/src/Kilian.Import/Azure/AzureSignIn.cs` (one `DeviceCodeCredential` with a German device-code message "Melde dich unter {url} mit dem Code {code} an"; `SqlConnection.AccessTokenCallback` for scope `https://database.windows.net/.default`; an `ArmClient` with the same credential) and `backend/src/Kilian.Import/Azure/ArmFirewallRuleStore.cs` (implements `IFirewallRuleStore` with `Azure.ResourceManager.Sql` on the server from `--azure-sql-server`). Used only when `--azure-sql-server` is given; the target connection string must then contain no credentials (refuse otherwise, exit 2). — Model: Haiku
- [X] T054 Implement `backend/src/Kilian.Import/Azure/FirewallGuard.cs` and `backend/src/Kilian.Import/Azure/ClientIp.cs` until T051 and T052 pass; wire them into `backend/src/Kilian.Import/Program.cs` around `ImportRun` (snapshot → add rule → run → restore in `finally`, also on Ctrl+C) and add the `restore-firewall` command. — Model: Sonnet
- [ ] T055 Manual check (no Azure in CI, plan Constitution Check I): with an Entra account that has the rights of [quickstart.md](./quickstart.md#5-azure-trial-and-switch-over), run the Azure **trial** against a non-production environment; confirm one sign-in, "Firewall-Regel … angelegt", "Firewall-Regeln wiederhergestellt", rules equal to the snapshot afterwards, target unchanged; record the run time against SC-004 in the PR description. If it exceeds 15 minutes, open a follow-up for `SqlBulkCopy` on the three largest tables (research R9) instead of building it here. — Model: Haiku

---

## Phase 7: Polish & Cross-Cutting Concerns

- [X] T056 [P] Run the local quickstart [quickstart.md](./quickstart.md) steps 2–4 with the **real** backup outside the repository (`~/kilian-import/KILIAN.bak`): the trial's blocking counts match quickstart step 3 (295 / 21 / 27 / 26 / 29 / 61 / 4); report run time. Do not commit the report. Update the expected numbers in quickstart.md only if the backup changed. — Model: Haiku
- [X] T057 [P] Update `README.md` (or the backend section of it) with a short "Datenübernahme" paragraph linking [quickstart.md](./quickstart.md); keep the command examples Podman-based. — Model: Haiku
- [ ] T058 Run the full gates in Podman: `dotnet format backend --verify-no-changes`, `dotnet build backend -c Release`, `dotnet test backend` with `KILIAN_TEST_SQL`, `dotnet list backend package --vulnerable --include-transitive`, the import image build, and the frontend/e2e suites required by `CLAUDE.md` "Before submitting a PR" (unchanged code, but the gate applies); `git status` shows no build output, report, snapshot or `.bak`. — Model: Haiku

---

## Phase 8: Entra administrator guard (FR-020c) and test data clearing (FR-019a, `--clear-test-data`)

**Purpose**: The operator becomes the Entra administrator for the run and the previous one is restored (`restore-admin`, FR-020c, R16); `--clear-test-data` empties a test target inside the write transaction (FR-019a, R17). Added after the design of these features; the code tasks are pending, the documentation tasks are done.

**Model**: As instructed by the maintainer for this phase, every code task is Sonnet and the documentation tasks are Haiku. CLAUDE.md defaults to Haiku for most tasks; if the maintainer wants that split here, the model of T061–T068 changes to Haiku.

- [X] T059 Update the design documents for FR-020c and `--clear-test-data`: [spec.md](./spec.md) (FR-019a, FR-020a, FR-020c, edge cases, session 2026-11-10, acceptance scenario 5 of User Story 3), [plan.md](./plan.md), [research.md](./research.md) (R3, R5, R16, R17), [data-model.md](./data-model.md) (run state, snapshot files, clearing order), [contracts/cli.md](./contracts/cli.md) and [quickstart.md](./quickstart.md). — Model: Haiku
- [X] T060 Update `backend/src/Kilian.Import/README.md`: target-empty rule with the exception, Entra administrator rights and section, `--clear-test-data` section, exit code 2 and 4 wording, `restore-admin` for exit code 4. — Model: Haiku
- [X] T061 [P] Write failing unit tests `backend/tests/Kilian.Import.Tests/Azure/EntraAdminGuardTests.cs` against an in-memory `IArmEntraAdminStore` fake (research R16): the snapshot `<report>.admin.json` is written before any change and holds `"none"` or the previous administrator (login, object id, principal type); operator already administrator → no change and no snapshot; operator not administrator → set, wait until reachable with the token, run, restore in a `finally` after success, failure, blocking findings and cancellation; previous `none` → restore removes the administrator; a failing restore → exit code 4 which wins, console and report name the snapshot file and `restore-admin`; a refused set → exit code 2 "fehlende Berechtigung Microsoft.Sql/servers/administrators/write" and the firewall rule added before is restored; the administrator is restored before the firewall rules (nested guard). — Model: Sonnet
- [X] T062 [P] Extend `backend/tests/Kilian.Import.Tests/Cli/CommandLineTests.cs` (T009) for `restore-admin --snapshot <file> --azure-sql-server <resource id>` (both required, refused without them) and for `--clear-test-data` (accepted by `trial` and `import`; refused with exit code 2 by `restore-firewall` and `restore-admin`). — Model: Sonnet
- [X] T063 [P] Write failing integration tests `backend/tests/Kilian.Import.Tests/Integration/ClearTestDataTests.cs` (research R17): a target holding rows in every app table, including an Admin movement reason and a fixed reason → without the flag exit code 2 naming the kinds (behaviour unchanged); with the flag and `trial` → exit code 0, every table's row count unchanged after the rollback, report section "Testdaten gelöscht" with counts per kind; with the flag and `import` → exit code 0, only imported data present, the four fixed reasons present, the Admin reason and all old history entries gone, `__EFMigrationsHistory` unchanged; pending migrations still refused with the flag (exit code 2); an account without `DELETE` on one cleared table → exit code 2 naming the permission; a failure injected after the deletion → exit code 3 and everything restored; a unit test that the deletion list covers every table of the model except `__EFMigrationsHistory`. — Model: Sonnet
- [X] T064 [P] Extend `backend/tests/Kilian.Import.Tests/Report/ReportWriterTests.cs` (T018): the section "Testdaten gelöscht" appears only with the flag, between the run data and "Blockierend", with counts per kind and the trial rollback note; the Entra administrator line appears only with `--azure-sql-server`; the outcome text for exit code 4 names the snapshot file. — Model: Sonnet
- [X] T065 Implement `backend/src/Kilian.Import/Azure/ArmEntraAdminStore.cs` (`ServerAzureADAdministrator` get, set and delete with `Azure.ResourceManager.Sql`; the operator's object id from the sign-in token) and `backend/src/Kilian.Import/Azure/AdministratorGuard.cs` (snapshot `<report>.admin.json` as in research R16, set, reachability wait with the firewall guard's probing, restore, German console texts of [contracts/cli.md](./contracts/cli.md#interaction)) until T061 passes; nest it inside `backend/src/Kilian.Import/Azure/FirewallGuard.cs` so the administrator is restored before the firewall rules. — Model: Sonnet
- [X] T066 Implement the `restore-admin` command in `backend/src/Kilian.Import/Cli/CommandLine.cs` and `backend/src/Kilian.Import/Program.cs` (same rules as `restore-firewall`: device code sign-in, exit code 2 when refused, exit code 4 when the restore fails) and the `--clear-test-data` flag (accepted by `trial` and `import` only) until T062 passes. — Model: Sonnet
- [X] T067 Implement `backend/src/Kilian.Import/Target/TestDataCleaner.cs` (row counts per kind for the warning; the ordered, foreign-key-safe deletion of research R17 as one constant list; keeps `__EFMigrationsHistory` and the fixed reasons; the post-check before the first write) and wire it into `backend/src/Kilian.Import/ImportRun.cs` inside the write transaction before the first write. In `backend/src/Kilian.Import/Target/TargetPreconditions.cs` skip the emptiness check when the flag is given and require `DELETE` on every cleared table. Console warning text per [contracts/cli.md](./contracts/cli.md#interaction). Until T063 passes. — Model: Sonnet
- [X] T068 Extend `backend/src/Kilian.Import/Report/ReportWriter.cs` and `backend/src/Kilian.Import/ImportRun.cs` with the "Testdaten gelöscht" section, the Entra administrator run-data line and the outcome text for a failed restore (exit code 4), until T064 passes. — Model: Sonnet
- [ ] T069 Manual check (no Azure in CI, as T055): with an Entra account that may write the server's administrators, run the Azure **trial** with `--azure-sql-server` against a non-production test server: one sign-in, "Entra-Administrator gesetzt auf …", then "Entra-Administrator wiederhergestellt"; the server's administrator equals the snapshot afterwards; target unchanged. Then once with `--clear-test-data` on that test server only. Record the outcome and the run time in the PR description. — Model: Haiku
- [ ] T070 Re-run the gates of T058 for the Phase 8 changes (format, build, `dotnet test backend` with `KILIAN_TEST_SQL`, vulnerable-package scan, import image build, frontend and e2e suites per CLAUDE.md); `git status` shows no build output, snapshot, report or `.bak`; record any escalation (Haiku to Sonnet) in the PR description. — Model: Haiku

---

## Dependencies & Execution Order

### Phase dependencies

- **Setup (T001–T007)**: T002–T004 after T001; T005 after T002–T004; T006 after T005; T007 after T006.
- **Foundational (T008–T024)**: after Setup. T010 before T011, T012. T013–T017 in parallel after the tests; T019 → T020 → T021 → T024.
- **US1 (T025–T038)**: after Foundational. Tests T025–T030 in parallel, T031 after T010's presets exist; T032–T035 in parallel; T036 → T037 → T038.
- **US2 (T039–T047)**: after US1 (needs the article and vendor plan and the master data writer). T039–T041 in parallel; T043, T045 in parallel; T044 → T046 → T047.
- **US3 (T048–T050)**: after US2 (the report must cover every finding and the stock check).
- **Production access (T051–T055)**: after Foundational; independent of US1–US3 except the wiring in T054 (`Program.cs`), so it can run in parallel with US1/US2 by a second worker; T055 after everything else.
- **Polish (T056–T058)**: last.
- **Phase 8 (T059–T070)**: after Phase 6 (T054 nests the administrator guard inside the firewall
  guard) and Phase 5 (`ImportRun`). T059–T060 are done. T061–T064 in parallel; T065 after T061; T066
  after T062; T067 after T063; T068 after T064 and T067; T069 after T065–T068; T070 last.

### Parallel opportunities

- Setup: T003 and T004 together.
- Foundational: T008, T009 together; T013, T015, T016, T017, T022, T023 together.
- US1: T025–T030 together; T032–T035 together.
- US2: T039–T041 together; T043 and T045 together.
- Production access T051–T053 alongside US1/US2.

### Parallel example: User Story 1

```text
Worker A: T025 → T032        Worker B: T027 → T033
Worker C: T028 → T034        Worker D: T029 → T035
then: T030 → T036 → T037 → T038 (one worker; touches ImportRun.cs)
```

## Implementation Strategy

### MVP first

1. Phases 1–2: the container runs, restores, refuses wrong targets, rolls back trials.
2. Phase 3 (US1): master data import with all blocking checks — already useful: the maintainer can start fixing the old data from the trial report.
3. **Stop and validate** with the real backup locally (T056 partially): the blocking list is the maintainer's work list.

### Incremental delivery

4. Phase 4 (US2): stock and history; stock verification green.
5. Phase 5 (US3): complete report, cancellation.
6. Phase 6: production access; manual Azure trial.
7. Phase 7: gates, docs, PR. The real switch-over (`import` against production) is a separate maintainer action after merge, not a task here.
