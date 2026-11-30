# kilian-import: usage guide

`kilian-import` moves the data of the old KILIAN database into kilian once, at the switch-over:
tax rates, proceeds accounts, vendors, categories, articles with EANs, stock locations and the
complete stock movement history. Afterwards every article shows the same stock per location as in
the old system, and every movement keeps its original date.

The tool ships as one container image. It contains its own SQL Server, which restores the backup
file, so all you need is Podman, the `.bak` file and an empty, migrated kilian database.

Design and background: [spec](../../../specs/009-legacy-data-import/spec.md),
[CLI contract](../../../specs/009-legacy-data-import/contracts/cli.md) (every option, exit code and
report section), [quickstart](../../../specs/009-legacy-data-import/quickstart.md) (validation steps).

## How it works

```text
trial:  restore backup → read → check → (ask) → write → verify → roll back   (target unchanged)
import: restore backup → read → check → (ask) → write → verify → commit
```

- **Blocking findings stop the run before anything is written.** You fix them in the old system,
  take a new backup and run again.
- **Warnings are only reported.** For example, merged articles, derived buying prices or negative
  stock.
- **Everything is written in one transaction.** A failure, a verification difference or Ctrl+C
  leaves the target exactly as it was.
- **The target must be empty.** The tool refuses a database that already holds data, so the import
  can only happen once. The exception is `--clear-test-data` for test databases: it deletes all app
  data first (see "Repeated runs on a test database").

## 1. Prepare

### The backup

Put the backup into a folder **outside the repository**, for example `~/kilian-import/KILIAN.bak`.
This folder is mounted into the container. The report (and, for Azure, the firewall snapshot) is
written next to the backup. The backup and the reports contain business data: never commit them.

The container runs as uid 10001, so the folder must be writable for it:

```bash
mkdir -p ~/kilian-import && chmod 777 ~/kilian-import
```

### The image

```bash
podman build -f backend/src/Kilian.Import/Dockerfile -t kilian-import .
```

On Apple silicon without Rosetta in the Podman VM, use the arm64 SQL Server base:

```bash
podman build -f backend/src/Kilian.Import/Dockerfile --build-arg SQL_IMAGE=mcr.microsoft.com/azure-sql-edge:latest -t kilian-import .
```

Check it: `podman run --rm kilian-import --help`.

### The target database

The target is given only through the environment variable `KILIAN_IMPORT_TARGET`, never as an
argument, and the tool never prints it.

- **Local test database:** start `kilian-sql` as described in `CLAUDE.md`, then create and migrate a
  database (see [quickstart step 3](../../../specs/009-legacy-data-import/quickstart.md#3-local-trial-against-an-empty-kilian-database)):

  ```bash
  export KILIAN_IMPORT_TARGET="Server=kilian-sql,1433;Database=kilian_import;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True"
  ```

- **Azure SQL (production):** the connection string has no credentials. The tool signs you in with
  your own Entra account.

  ```bash
  export KILIAN_IMPORT_TARGET="Server=tcp:<server>.database.windows.net;Database=<db>;Encrypt=True"
  ```

  Your account needs:
  - read/write on the kilian tables and read on `__EFMigrationsHistory`, as a database user;
  - read/write on the SQL server's firewall rules, for example "SQL Server Contributor" on the
    server.
  - write on the server's Microsoft Entra administrator (also "SQL Server Contributor"): for the run
    the tool makes you the administrator, unless you already are, and restores the previous one
    afterwards.

  You also need the server's resource ID (Azure portal → SQL server → Properties → Resource ID),
  in the form `/subscriptions/<sub>/resourceGroups/<rg>/providers/Microsoft.Sql/servers/<server>`.

The app must have migrated the target to the current version: the tool refuses pending migrations.

## 2. Run a trial

Local:

```bash
podman run --rm -it --network kilian-net -v ~/kilian-import:/import -e KILIAN_IMPORT_TARGET kilian-import trial --backup /import/KILIAN.bak
```

Azure:

```bash
podman run --rm -it -v ~/kilian-import:/import -e KILIAN_IMPORT_TARGET kilian-import trial --backup /import/KILIAN.bak --azure-sql-server <resource id>
```

- `-it` is needed for the Azure sign-in and for the vendor factor question.
- `--network kilian-net` is only for a local target on that network.
- For Azure, the console shows a device code ("Melde dich unter … mit dem Code … an"). Sign in
  once; the same sign-in is used for the database and the firewall.

A trial with the current old data takes well under a minute locally.

### Repeated runs on a test database

`--clear-test-data` removes the "target must be empty" rule for test databases:

```bash
podman run --rm -it --network kilian-net -v ~/kilian-import:/import -e KILIAN_IMPORT_TARGET kilian-import trial --backup /import/KILIAN.bak --clear-test-data
```

Before anything is written, the tool deletes all app data of the target (articles, EANs, vendors,
categories, tax rates, proceeds accounts, stock locations, movements, stock entries, history and every
other app table). The migration history and the four fixed movement reasons stay. The console prints a
warning with the number of rows per kind, and the report records that test data was cleared. The
deletion runs in the same transaction as the import: a trial rolls it back, so the data stays; an
`import` with the option deletes it for good. Use it only on test databases. It is refused for
`restore-firewall` and `restore-admin`.

## 3. Read the report and fix the old data

The report `kilian-import-<date>-<time>.txt` lands in the mounted folder. It is German and has these
sections: Blockierend, Fragen und Antworten, Warnung, Zahlen, Lagerbewegungen, Prüfung. Every
finding line starts with its code in square brackets, followed by the old id(s), the name and the
value, so you can search for a code and work through the list in the old system:

```bash
grep -c '^\[eanInvalid\]' ~/kilian-import/kilian-import-*.txt
```

### Blocking findings: fix in the old system

| Code | What is wrong | What to do in the old KILIAN |
|---|---|---|
| `articleNoVendor` | article without vendor, or with a vendor that does not exist | assign a vendor, or delete the article |
| `articleNoCategory` | article without category, or with one that does not exist | assign a category |
| `articleNoName` | article without a name | enter a name |
| `articleNoSellingPrice` | selling price missing or 0 | enter the selling price |
| `articleInParentCategory` | article in a top-level category that has sub-categories | move it to a sub-category |
| `categoryUnknownAccount` | a category's account, or that account's tax rate, does not exist | assign an existing account / tax rate |
| `categoryNoName` | category without a name | enter a name |
| `eanInvalid` | EAN with wrong characters, length or check digit (the reason is in the line) | correct or remove the EAN |
| `eanShared` | the same EAN on several articles | keep it on one article |
| `movementUnknownArticle` | stock rows of an article that no longer exists | contact the maintainer; these rows cannot be assigned |
| `locationNameDuplicate` | two places with the same name | rename one |
| `valueOutOfRange` | a price, factor, quantity or name that kilian cannot store (the field is in the line) | correct the value |

An article with several problems appears once per problem.

### Question: vendors with different calculation factors

Vendors with the same name (ignoring upper/lower case and leading or trailing spaces) are merged into one. If their calculation
factors differ, the tool asks which one to keep, but only once the run has no blocking findings:

```text
Lieferanten werden zusammengeführt: "Beispiel" (alt 41, Faktor 2,5, 12 Artikel), "beispiel" (alt 97, Faktor 3,0, 3 Artikel)
Welchen Kalkulationsfaktor soll der zusammengeführte Lieferant bekommen?
  1) 2,5
  2) 3,0
Auswahl:
```

To answer in advance (for example for the final run), pass the factor on the command line. The
option can be repeated, and the factor must be one of the merged vendors' factors:

```bash
... kilian-import import --backup /import/KILIAN.bak --vendor-factor "Beispiel=2,5"
```

The answer is listed under "Fragen und Antworten". Without a terminal and without an answer the run
stops with exit code 5.

### Warnings: check, no action needed

| Code | Meaning |
|---|---|
| `vendorMerged` | vendors with the same name became one vendor |
| `manufacturerNumberShared` | several articles of one vendor share a manufacturer number |
| `articlesMerged` | those articles became one article: the newest one's data wins, the EANs are combined and the stock movements are added up |
| `buyingPriceDerived` | buying price was missing: taken from the last stocktake, otherwise selling price ÷ vendor factor |
| `textCleaned` | invisible control characters were removed from a name |
| `notImportedEmpty` | a vendor, category, place, account or tax rate without any use is not imported |
| `movementRowsSkipped` | old stock rows without effect (amount 0, between bookkeeping places) are skipped |
| `negativeStock` | an article ends with negative stock at a place; imported as it is |

If a merge is not what you want, change the manufacturer numbers in the old system before the next
backup.

Repeat **take backup → trial → fix** until the trial ends with exit code 0 and "Prüfung" says OK for
both the counts and the stock.

## 4. Import

Run the same command with `import` instead of `trial`, against the empty production database, at
the switch-over:

```bash
podman run --rm -it -v ~/kilian-import:/import -e KILIAN_IMPORT_TARGET kilian-import import --backup /import/KILIAN.bak --azure-sql-server <resource id>
```

Afterwards check a few articles in the app: name, vendor, category, prices, EANs, stock per location
and the movement list (by "Datenübernahme", with the original dates). A second `import` is refused,
because the target is no longer empty (unless it is a test database and `--clear-test-data` is given).

## Azure firewall

Azure SQL only accepts connections from allowed addresses. With `--azure-sql-server` the tool:

1. checks whether your machine already reaches the database. If so, it changes nothing ("Firewall:
   Zugriff besteht bereits, keine Regel nötig");
2. otherwise saves all firewall rules to `<report>.firewall.json`, adds a rule
   `kilian-import-<timestamp>` for your IP address and waits up to 5 minutes for it to take effect;
3. after the run, whatever happened (success, blocking findings, failure, Ctrl+C), restores
   exactly the saved rules ("Firewall-Regeln wiederhergestellt").

Your IP is detected from Azure's refusal message. If that does not work, pass it with
`--client-ip <ip>`.

If the run ends with **exit code 4**, a restore failed (firewall rules or Entra administrator): the server may still have the temporary rule or the temporary administrator. See the section below for the administrator.
Restore the rules first, with the snapshot file named on the console and in the report:

```bash
podman run --rm -it -v ~/kilian-import:/import kilian-import restore-firewall --snapshot /import/<report>.firewall.json --azure-sql-server <resource id>
```

## Azure Entra administrator

Azure SQL has one Microsoft Entra administrator per server. With `--azure-sql-server` the tool
therefore:

1. checks whether you already are the administrator. If so, it changes nothing ("Entra-Administrator
   bereits gesetzt, keine Änderung nötig");
2. otherwise saves the current administrator to `<report>.admin.json` (or "none"), makes you the
   administrator and waits until the database accepts your connection;
3. after the run, whatever happened, restores the saved administrator ("Entra-Administrator
   wiederhergestellt"), or removes the administrator again if there was none.

If the restore fails, the run ends with exit code 4 and names the snapshot file. Restore the
administrator first, then the firewall rules:

```bash
podman run --rm -it -v ~/kilian-import:/import kilian-import restore-admin --snapshot /import/<report>.admin.json --azure-sql-server <resource id>
```

## Exit codes

| Code | Meaning | What to do |
|---|---|---|
| 0 | Trial rolled back, or import committed; verification OK | — |
| 1 | Blocking findings; nothing written | fix the old data (see the report) |
| 2 | Refused: target not empty (unless `--clear-test-data`), pending migrations, missing permission, backup lacks a table or column, wrong arguments, wrong `--vendor-factor` | read the console message |
| 3 | Failure during restore, write or verification; rolled back | read the report's "Ergebnis" and "Prüfung" |
| 4 | Restore of the firewall rules or the Entra administrator failed | run `restore-admin` and/or `restore-firewall` (see above) |
| 5 | Cancelled, or the vendor question could not be asked | rerun with `-it` or `--vendor-factor` |

## Privacy and secrets

- Connection strings, tokens and passwords never appear on the console or in the report.
- Old Windows user names are used only in memory and are never written.
- The embedded SQL Server gets a random password per run, and the restored copy disappears with
  the container.
- Keep the backup, reports and snapshots outside the repository and delete them when they are no
  longer needed.
