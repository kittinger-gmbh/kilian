# Implementation Plan: Legacy Data Import (Datenübernahme aus dem alten KILIAN)

**Branch**: `claude/kilian-db-import-script-b965d9` | **Date**: 2026-11-09 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/009-legacy-data-import/spec.md`

## Summary

A one-off console tool moves the old KILIAN database into kilian at the switch-over: tax rates,
proceeds accounts, vendors, categories, articles with EANs, stock locations and the complete stock
movement history 2016–2026, so every article shows the same stock per location as in the old
system. The maintainer runs it from a backup file, first as a trial that changes nothing, fixes the
blocking findings it lists in the old system, and repeats until the real run succeeds.

How:

- **One container**: an image `kilian-import` contains a SQL Server and the tool. One `podman run`
  mounts the folder with the backup and writes into kilian; the tool starts the embedded SQL
  Server, restores the backup into it, reads the old tables and stops it again (R1).
- **Tool**: new console project `backend/src/Kilian.Import` referencing `Kilian.Api`, writing through
  `KilianDbContext` and reusing the app's history, ledger and EAN code (R2). Not in the app image.
- **Checks first**: the complete old data is loaded into memory and checked; blocking findings stop
  the run before any write, warnings are reported, differing vendor factors are asked (R5–R7).
- **Mapping**: vendors and articles merged as specified; old movement rows classified by their places
  into deliveries, transfers and corrections ("Verkauf", "Korrektur (Altsystem)"), grouped, and
  written as finalized movements at their original time with the app's ledger code (R8, R10, R12).
- **Safety**: one transaction per run, trial = the same run rolled back; verification of counts and
  of stock per article and location before commit (R4, R11).
- **Production access**: the operator's own Entra account (device code sign-in); the tool saves the
  Azure SQL firewall rules, adds one for this machine and restores the saved rules afterwards,
  whatever happened (R3). Where the server needs it, the tool makes the operator the Entra
  administrator for the run and restores the previous administrator afterwards (R16).
- **Test runs**: `--clear-test-data` empties a test target inside the same transaction as the
  import, so a trial still changes nothing (R17).
- **Cost**: no new Azure resource; €0/month.

Decisions and rejected alternatives are in [research.md](./research.md).

## Technical Context

**Language/Version**: C# on .NET 10 (`global.json` 10.0.100), nullable enabled, warnings as errors
(`backend/Directory.Build.props`)

**Primary Dependencies**: `Kilian.Api` (project reference: `KilianDbContext`, entities, history and
ledger helpers), EF Core SQL Server 10.0.14 (existing), `Microsoft.Data.SqlClient` (existing,
transitive), new: `Azure.Identity` and `Azure.ResourceManager.Sql` (firewall rules, Entra administrator and Entra sign-in, R3, R16)

**Storage**: Source: SQL Server backup restored into the SQL Server embedded in the import container.
Target: the kilian SQL database (local SQL Server / Azure SQL Edge for trials and tests, Azure SQL
Database in production); no schema change

**Testing**: xUnit; unit tests for mapping and checks; integration tests against the
`KILIAN_TEST_SQL` server with a synthetic old database built and backed up by the tests (R15)

**Target Platform**: One Linux container image `kilian-import` (base
`mcr.microsoft.com/mssql/server:2022-latest`, or Azure SQL Edge on Apple silicon without Rosetta,
plus the self-contained tool), run with Podman on the maintainer's Mac

**Project Type**: CLI tool (one-off data migration) next to the existing web service

**Performance Goals**: Whole run for the sample backup (9,086 articles, 62,212 movement rows) in
under 15 minutes against production (SC-004); trial runs locally in a few minutes

**Constraints**: All-or-nothing (FR-003); trial changes nothing (SC-005); no secrets or connection
strings in report, console or files (FR-007); firewall restored after every run (FR-020b); Entra administrator restored after every run
(FR-020c); old user
names never written (FR-018); sample backup never committed

**Scale/Scope**: ≈ 400,000 rows written in one transaction (R9); 1 operator; used a handful of times

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Assessment |
|---|---|
| I. Test-First | Pure mapping/check logic test-first with unit tests; restore → check → write → verify covered by integration tests on a synthetic old database backed up by the tests (R15); firewall guard against a fake rule store. The real ARM path is a manual quickstart step (no test Azure subscription in CI) — stated here and in the PR. ✅ |
| II. Simplicity & YAGNI | One new tool project and one test project, justified in Complexity Tracking. Reuses the app's DbContext and helpers instead of copies. Bulk copy only if the measured time requires it (R9). Two new packages, justified below. ✅ (with tracking) |
| III. Observability | The tool is not a deployed service: no App Insights. Its observability is the report (counts, findings, verification) and console progress per phase; no personal data in either (old Windows user names are never output). Health endpoints/alerts: n/a. ✅ |
| IV. Security & Privacy | Entra sign-in with the operator's account, no SQL logins or passwords for production; the embedded SQL Server's `sa` password is generated in memory per run and never leaves the process. Connection strings only via environment variables, never in arguments, report or logs. Firewall opened only for the client IP and only for the run; snapshot and restore (R3). The Entra administrator is changed only for the run, snapshotted and restored (R16). Personal data: old user names used only in memory for grouping (FR-018). Dependencies scanned by the existing CI step. ✅ |
| V. Cost | No Azure resource added or changed in IaC; the temporary firewall rule costs nothing. €0/month. ✅ |
| Platform constraints | .NET current LTS, nullable, analyzers, central package management and lock files — the new projects follow `Directory.Build.props`/`Directory.Packages.props`. No API change, so no OpenAPI or ETag impact. ✅ |
| Deployment / IaC | Temporarily adding a firewall rule outside Bicep is a manual production change; justified in Complexity Tracking. The tool restores the exact previous rules, so the server matches the IaC again after the run. Setting the Entra administrator is a second temporary change outside Bicep, restored the same way (R16). ⚠️ tracked |
| UI design guidelines | No UI. The only user-facing texts are the German report and console questions. ✅ |
| Workflow gates | Format, build, tests, vulnerable-package scan run on the new projects through `dotnet … backend` in CI unchanged (the solution file gains the two projects). ✅ |

**Post-design re-check (after Phase 1)**: unchanged. The design adds no table, no endpoint and no
Azure resource; the only deviations are the three tracked below.

## Project Structure

### Documentation (this feature)

```text
specs/009-legacy-data-import/
├── plan.md              # This file
├── research.md          # Phase 0: decisions R1–R15
├── data-model.md        # Phase 1: old schema read, in-memory model, mapping, checks
├── quickstart.md        # Phase 1: how to run and validate
├── contracts/
│   └── cli.md           # Phase 1: commands, options, environment, exit codes, report
├── checklists/
│   └── requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
backend/
├── Kilian.slnx                          # + Kilian.Import, Kilian.Import.Tests
├── Directory.Packages.props             # + Azure.Identity, Azure.ResourceManager.Sql
├── src/
│   ├── Kilian.Api/                      # unchanged (referenced; possibly InternalsVisibleTo for one helper)
│   └── Kilian.Import/
│       ├── Kilian.Import.csproj
│       ├── Dockerfile                   # multi-stage: publish self-contained → FROM ${SQL_IMAGE}; ENTRYPOINT the tool
│       ├── Program.cs                   # command parsing, exit codes, Ctrl+C
│       ├── ImportRun.cs                 # orchestrates phases: preconditions → restore → read → check → ask → write → verify → commit/rollback
│       ├── Legacy/                      # EmbeddedSqlServer (start/wait/stop sqlservr), LegacyRestore, LegacyReader, LegacyData
│       ├── Checks/                      # Finding, Checks (blocking/warnings), VendorFactorQuestion
│       ├── Mapping/                     # VendorMerge, ArticleMerge, BuyingPrice, Locations, MovementClassifier, MovementGrouping, LegacyTime
│       ├── Target/                      # TargetPreconditions, ImportWriter, StockVerification, TestDataClearing
│       ├── Azure/                       # AzureSignIn (device code), FirewallGuard (snapshot/add/restore), FirewallRuleStore, AdministratorGuard (snapshot/set/restore), EntraAdministratorStore
│       └── Report/                      # ImportReport (model), ReportWriter (German text)
└── tests/
    └── Kilian.Import.Tests/
        ├── Kilian.Import.Tests.csproj
        ├── Mapping/ Checks/ Azure/      # unit tests
        ├── Integration/                 # restore → write → verify against KILIAN_TEST_SQL
        └── Support/                     # LegacyDatabaseBuilder (synthetic old DB + BACKUP), TargetDatabase (fresh migrated kilian DB)
```

**Structure Decision**: Backend-only addition: one console project (with its own Dockerfile for the
`kilian-import` image) and its test project in the existing `backend` solution. The frontend, the
API project's behaviour, the database schema and the app's container image stay unchanged. CI
builds the `kilian-import` image (not pushed) so it keeps building.

## Complexity Tracking

| Choice | Why needed | Simpler alternative rejected because |
|---|---|---|
| Second container image `kilian-import` (SQL Server + tool) | A `.bak` can only be read by SQL Server; one image keeps the run to a single command | A wrapper script with two containers is two moving parts and passes the staging password through the shell |
| New projects `Kilian.Import` and `Kilian.Import.Tests` | A one-off tool must not ship in the production image, and it needs its own entry point and interactive console | A command mode inside `Kilian.Api` would put import code and Azure management packages into the production image |
| New packages `Azure.Identity`, `Azure.ResourceManager.Sql` | Production SQL is Entra-only and closed to non-Azure clients; the maintainer decided the tool opens and restores the firewall itself | Calling the `az` CLI from a script needs a second sign-in and a CLI in the container, and the restore-on-failure logic would live in shell |
| Temporary firewall rule outside Bicep (production change not made through the pipeline) | The import must reach production from the maintainer's machine for the duration of one run | A rule added through Bicep stays until a second deployment removes it and widens access for longer; snapshot + exact restore returns the server to the IaC state within the run |
| Temporary Entra administrator change outside Bicep (production change not made through the pipeline) | The tool must connect as the operator's own Entra identity, and Azure SQL has one Entra administrator per server | The maintainer as permanent administrator widens access for good; a manual change before the run leaves its restore to a manual step; snapshot + exact restore returns the previous administrator within the run |
