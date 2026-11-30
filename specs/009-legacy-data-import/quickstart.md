# Quickstart: Legacy Data Import

**Feature**: [spec.md](./spec.md) | **CLI contract**: [contracts/cli.md](./contracts/cli.md)

All commands run in Podman (CLAUDE.md); nothing is installed on the host. The real backup is
business data: keep it outside the repository (for example `~/kilian-import/KILIAN.bak`) and never
commit it or a report.

## 1. Automated tests

Start the test SQL Server as described in CLAUDE.md, then:

```bash
podman run --rm --network kilian-net -e KILIAN_TEST_SQL="Server=kilian-sql,1433;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True" -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend
```

Expected: all tests green, including `Kilian.Import.Tests` (synthetic old database: every finding
code, every movement class, merge rules, stock verification, trial leaves the target unchanged,
rollback on failure, firewall restore with the fake rule store).

## 2. Build the import image

```bash
podman build -f backend/src/Kilian.Import/Dockerfile -t kilian-import .
```

On Apple silicon without Rosetta add `--build-arg SQL_IMAGE=mcr.microsoft.com/azure-sql-edge:latest`.
Expected: `podman run --rm kilian-import --help` prints the commands of
[contracts/cli.md](./contracts/cli.md).

## 3. Local trial against an empty kilian database

1. Start the local SQL Server from CLAUDE.md (`kilian-sql` on `kilian-net`), create a database
   `kilian_import` and let the app migrate it once (run the app image against it). Export its
   connection string:
   `export KILIAN_IMPORT_TARGET="Server=kilian-sql,1433;Database=kilian_import;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True"`.
   Without the app image, the same migration runs in the SDK container (creates the database if it is missing):

   ```bash
   podman run --rm --network kilian-net -e ConnectionStrings__Kilian="Server=kilian-sql,1433;Database=kilian_import;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True" -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 sh -c "dotnet tool restore && dotnet ef database update --project backend/src/Kilian.Api"
   ```
2. Run the trial:

   ```bash
   podman run --rm -it --network kilian-net -v ~/kilian-import:/import -e KILIAN_IMPORT_TARGET kilian-import trial --backup /import/KILIAN.bak
   ```

To repeat a trial against a database that already holds data from an earlier run, add
`--clear-test-data`. The target does not have to be empty then, but the option deletes every app data
row of the target. Use it on a test database only:

```bash
podman run --rm -it --network kilian-net -v ~/kilian-import:/import -e KILIAN_IMPORT_TARGET kilian-import trial --backup /import/KILIAN.bak --clear-test-data
```

The console prints a warning with the rows per kind; the report says that test data was cleared. A
trial rolls the deletion back too, so the data is still there afterwards. An `import` with the option
deletes it for good.

Expected with the 9 November 2026 sample backup: exit code 1 and a report whose "Blockierend"
section lists 295 `articleInParentCategory`, 21 `articleNoVendor`, 27 `articleNoCategory`,
26 `articleNoName`, 29 `articleNoSellingPrice`, 61 `eanInvalid` and 4 `eanShared` findings (an
article with several problems appears once per problem); "Warnung" lists the
`manufacturerNumberShared` groups. The target database still has no vendor, article or movement.

## 4. Fix, repeat, then import locally

Fix the blocking findings in the old system, take a new backup, repeat step 3 until exit code 0.
Then run the same command with `import` instead of `trial` against the local database and check in the local app:

- Article "coole socke 41-45" (EAN 4043651638556) has the old name, vendor, category, prices.
- Its stock per location equals the old system's (`locationStock` per place); the report's
  "Prüfung" section says OK.
- "Lagerbewegungen" lists deliveries, transfers and corrections back to 2016 under their original
  dates, by "Datenübernahme".
- No vendor or category without articles exists; "Lager Grafenegg" does not exist.
- Measure the run time (report start/end) for SC-004.

## 5. Azure trial and switch-over

Prerequisites (operator's responsibility, FR-020a): an Entra account that is a database user with
read/write on the kilian tables and read on `__EFMigrationsHistory`, and that may read and write the
SQL server's firewall rules and its Microsoft Entra administrator (for example "SQL Server Contributor"
on the server). For the run the tool makes the account the administrator, unless it already is one, and
restores the previous administrator afterwards.

```bash
export KILIAN_IMPORT_TARGET="Server=tcp:<server>.database.windows.net;Database=<db>;Encrypt=True"
```

```bash
podman run --rm -it -v ~/kilian-import:/import -e KILIAN_IMPORT_TARGET kilian-import trial --backup /import/KILIAN.bak --azure-sql-server /subscriptions/<sub>/resourceGroups/<rg>/providers/Microsoft.Sql/servers/<server>
```

Expected: one device-code sign-in; the console shows "Firewall-Regel kilian-import-… angelegt",
then "Warte, bis die Firewall-Regel wirksam ist (bis zu 5 Minuten)…" and at the end
"Firewall-Regeln wiederhergestellt"; exit code 0 ("Probelauf beendet (zurückgerollt)"); the app shows
no imported data afterwards; `<report>.firewall.json` exists and the server's firewall rules equal it.
If the account already reaches the server, no rule is added: the console says "Firewall: Zugriff
besteht bereits, keine Regel nötig" and no snapshot is written. The Entra administrator follows the same
pattern: the console shows "Entra-Administrator gesetzt auf …" and, after the run, "Entra-Administrator
wiederhergestellt"; `<report>.admin.json` holds the previous administrator (or "none"). If the account
already is the administrator, the console says "Entra-Administrator bereits gesetzt, keine Änderung nötig"
and no snapshot is written. Measure the time against SC-004.
Then run the same command with `import` at the switch-over.

If the run ends with exit code 4, restore the Entra administrator and the firewall rules first, with the
snapshot files named on the console and in the report (skip a line whose file does not exist). The command needs the same
`--azure-sql-server` resource ID as the run and signs in again:

```bash
podman run --rm -it -v ~/kilian-import:/import kilian-import restore-admin --snapshot /import/<report>.admin.json --azure-sql-server <resource id>
podman run --rm -it -v ~/kilian-import:/import kilian-import restore-firewall --snapshot /import/<report>.firewall.json --azure-sql-server <resource id>
```

## Importing while the data is still being fixed

`--skip-blocked-articles` leaves out the articles that have a blocking finding of their own (invalid EAN, missing selling price and so
on) and imports the rest. The skipped articles and their movements are not imported; they are listed in the report under
"Übersprungen". Fix them in the old system, take a new backup and run the import again on a cleared target (`--clear-test-data`).
Blocking findings about vendors, categories, places or movements still stop the run.
