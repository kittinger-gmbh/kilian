# Contract: `kilian-import` command line

**Feature**: [spec.md](../spec.md) | **Research**: [research.md](../research.md)

The tool is `backend/src/Kilian.Import`, shipped as the container image `kilian-import`, which also
contains the SQL Server that reads the backup. The image's entry point is the tool; the commands
below are its arguments.

## Build and run

```text
podman build -f backend/src/Kilian.Import/Dockerfile -t kilian-import .
podman build -f backend/src/Kilian.Import/Dockerfile --build-arg SQL_IMAGE=mcr.microsoft.com/azure-sql-edge:latest -t kilian-import .   # Apple silicon without Rosetta

podman run --rm -it -v <folder with the backup>:/import -e KILIAN_IMPORT_TARGET [--network kilian-net] kilian-import <command> [options]
```

- `/import` is the only mount: the backup is read from it, the report and firewall snapshot are
  written to it.
- `-it` is needed for the device code sign-in and the vendor factor question.
- `--network kilian-net` only when the target is a local SQL Server container on that network.

## Commands

| Command | Does |
|---|---|
| `trial` | Full run, then rollback. Changes nothing in the target (SC-005). |
| `import` | Full run, commit on success. |
| `restore-firewall --snapshot <file> --azure-sql-server <resource id>` | Restores Azure SQL firewall rules from a snapshot file written by an earlier run (manual recovery, FR-020b). |

## Options (`trial`, `import`)

| Option | Required | Meaning |
|---|---|---|
| `--backup <path>` | yes | Path of the `.bak` inside the container, e.g. `/import/KILIAN.bak`. |
| `--report <file>` | no | Report path; default `kilian-import-<yyyyMMdd-HHmmss>.txt` in the backup's folder (so it lands in the mounted folder). The firewall snapshot is written next to it as `<report>.firewall.json`. |
| `--azure-sql-server <resource id>` | no | ARM id of the target Azure SQL server (`/subscriptions/…/resourceGroups/…/providers/Microsoft.Sql/servers/…`). Enables device code sign-in and the firewall guard (R3). Omit for local targets. |
| `--client-ip <ip>` | no | IP for the temporary firewall rule; default: detected from SQL error 40615. |
| `--vendor-factor "<name>=<factor>"` | no, repeatable | Pre-given answer for a vendor merge with differing factors; name compared ignoring case; factor must be one of the merged vendors' factors. |

## Options (`restore-firewall`)

| Option | Required | Meaning |
|---|---|---|
| `--snapshot <path>` | yes | The snapshot file of the run, `<report>.firewall.json`. |
| `--azure-sql-server <resource id>` | yes | The same ARM id as the run. Without it the command is refused (exit code 2). It signs in with a device code, like a run. |

## Environment

The embedded SQL Server needs no configuration: the tool sets `ACCEPT_EULA` and a random `sa`
password for its child process. Connection strings are only read from the environment, never from arguments (shell history,
process lists) and never printed (FR-007).

| Variable | Meaning |
|---|---|
| `KILIAN_IMPORT_TARGET` | Connection string of the kilian database. For Azure SQL without credentials in it (`Server=tcp:<server>.database.windows.net;Database=<db>;Encrypt=True`); the token comes from the sign-in. |

## Interaction

- Azure sign-in: prints the device code message once ("Melde dich unter … mit dem Code … an").
- Vendor factor question (only without a matching `--vendor-factor`):

  ```text
  Lieferanten werden zusammengeführt: "Schaut" (alt 41, Faktor 2,5, 12 Artikel), "schaut" (alt 97, Faktor 3,0, 3 Artikel)
  Welchen Kalkulationsfaktor soll der zusammengeführte Lieferant bekommen?
    1) 2,5
    2) 3,0
  Auswahl:
  ```

  Without a terminal (stdin redirected) the run ends with exit code 5.
- Azure firewall guard (`--azure-sql-server`):
  - If the account already reaches the target, no rule is added and no snapshot is written. The
    console says "Firewall: Zugriff besteht bereits, keine Regel nötig" and the run starts.
  - Otherwise the snapshot is written first, then the rule `kilian-import-<yyyyMMddHHmmss>` for the
    client IP ("Firewall-Regel … angelegt").
  - The console then waits for the rule to take effect ("Warte, bis die Firewall-Regel wirksam ist
    (bis zu 5 Minuten)…"), probing the target every 15 seconds at most 20 times. If it is still
    unreachable, the run is refused (exit code 2) and the rules are restored.
  - If the target is unreachable for another reason (not SQL error 40615) and no `--client-ip` is
    given, the run ends with exit code 3 and no rule is added.
  - The rules are restored after every run that added one, also after blocking findings,
    failures and Ctrl+C ("Firewall-Regeln wiederhergestellt").
- Progress: one line per phase with counts; Ctrl+C cancels, rolls back, stops the embedded SQL
  Server and restores the firewall.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | Trial finished (rolled back) or import committed; verification passed. |
| 1 | Blocking findings; nothing written. |
| 2 | Precondition refused: target not empty, pending migrations, missing permission, backup lacks a table/column, invalid arguments. |
| 3 | Failure during restore, write or verification, or an unreachable target without a firewall block; rolled back. A failed rule creation is restored from the snapshot first. |
| 4 | Firewall restore failed — the console and report say so first and name the snapshot file and the `restore-firewall` command. Takes precedence over every other code. |
| 5 | Cancelled, or a required answer could not be asked. |

## Report

UTF-8 text, German, sections in this order (R14):

```text
KILIAN Datenübernahme – Probelauf | Übernahme
Start / Ende / Ergebnis
Sicherung: KILIAN.bak (Name only)
Ziel: <server> / <database>

== Blockierend (n) ==
[articleNoVendor] Artikel 1234 "Dekoherz gelb" (EAN 4009079495324): kein Lieferant
...

== Fragen und Antworten ==
[vendorFactorDiffers] "Schaut" (41) / "schaut" (97): Faktor 2,5 gewählt

== Warnung (n) ==
[articlesMerged] 3135, 3451 → 3451 (Herstellernummer 504978 bei Lieferant "…")
...

== Zahlen ==
Art            gelesen  übernommen  zusammengeführt  nicht übernommen
Lieferanten        118         ...
...

== Lagerbewegungen ==
Lieferungen / Umlagerungen / Korrekturen (Verkauf) / Korrekturen (Altsystem) / übersprungen …

== Prüfung ==
Anzahl je Art: OK | Abweichungen …
Bestand je Artikel und Lagerort: OK | Abweichungen …
```

The `Ergebnis` line holds one of these outcomes:

| Outcome | Exit code |
|---|---|
| "Probelauf beendet (zurückgerollt)" | 0 |
| "Übernahme abgeschlossen" | 0 |
| "Blockiert: nichts geschrieben." | 1 |
| "Abgelehnt: <reason>" | 2 |
| "Fehlgeschlagen (zurückgerollt): <reason>" | 3 |
| "Abgebrochen" (also when the vendor question is not answered) | 5 |

Every finding line starts with its code (data-model "Checks"), then old id(s), name and value, so
the list can be searched and worked through in the old system. The report never contains
connection strings, tokens, passwords or old Windows user names.
