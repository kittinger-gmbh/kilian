# Quickstart & Validation: Vendor Management (Lieferanten)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

How to run kilian with its new database and check that vendor management works. Everything from
[001's quickstart](../001-app-foundation/quickstart.md) still applies; this covers what is new. Per
`CLAUDE.md`, all tools run in Podman containers; nothing is installed on the host.

## Prerequisites

- Podman (machine running; on Apple silicon with Rosetta enabled, the default for Podman 5 on `applehv`,
  because the SQL Server image is x86-64 only)
- For Azure: Azure CLI with Bicep, and the rights from 001's quickstart
- Test accounts as in 001: one **Admin**, one **User**

## Local SQL Server

One container on a Podman network, shared by the backend, the tests and the app image. The password is
throwaway and generated per machine; it is never committed.

```bash
podman network create kilian-net
```

```bash
export KILIAN_SQL_PASSWORD="$(openssl rand -base64 24)Aa1!"
```

```bash
podman run -d --name kilian-sql --network kilian-net -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD="$KILIAN_SQL_PASSWORD" -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest
```

Connection string used below (server only; tests create their own databases, the app uses `kilian`):
`Server=kilian-sql,1433;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True` (inside
the network) or `Server=localhost,1433;…` (from the host).

## Automated checks

| Command | Covers |
|---|---|
| `podman run --rm --network kilian-net -e KILIAN_TEST_SQL="Server=kilian-sql,1433;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True" -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend` | Unit tests (validation, history diff, ETags) and integration tests against SQL Server: 401/403 matrix for every vendor endpoint, CRUD, validation codes, duplicate names incl. a parallel insert, 428/412/404, history entries, persistence across a restarted host, OpenAPI contract (001 + 002 merged). Without `KILIAN_TEST_SQL` the integration tests **fail**. |
| `podman run --rm -v "$PWD":/work -v kilian-node-modules:/work/frontend/node_modules -w /work/frontend docker.io/library/node:24 sh -c "npm ci && npm test && npm run lint && npm run api:check"` | Component tests and axe checks for the vendor page, factor parsing, lint, generated API types up to date |
| `podman run --rm -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 sh -c "dotnet tool restore && dotnet ef migrations has-pending-model-changes --project backend/src/Kilian.Api"` | The committed migrations match the model |
| E2E: build the image (`podman build -t kilian:local .`), start it on `kilian-net` in environment `E2E` with `ConnectionStrings__Kilian` pointing at `kilian-sql` (database `kilian`), then run Playwright from the `mcr.microsoft.com/playwright` image | Vendor journeys US1–US4 at 360 px and 1280 px, axe scans of the page and both dialogs |

## Manual validation scenarios

Run the app image against the local SQL Server (environment `E2E` with test auth, as in CI), or against
dev in Azure with real Entra accounts. Each scenario maps to the spec.

1. **Add and persist (US1, SC-001, SC-004)**: as Admin open Admin → "Lieferanten". The empty message
   shows. Add "Dekowelt GmbH" with "2,5" → listed as "2,50", confirmation shown. Reload, open in a second
   browser, restart the app container: still there.
2. **Validation (US1-5/6, SC-002)**: try an empty name, "0,8", "2,555", "25", "abc", " dekowelt gmbh " →
   each refused with the German message at the field, values kept. "1,0" and "9,99" are accepted.
3. **Directly through the API (SC-002, SC-003)**: with an Admin token, `POST /api/vendors` with
   `{"name":"DEKOWELT GMBH","calculationFactor":2.5}` → 409 `errors.name = ["duplicate"]`; with
   `calculationFactor: 0.8` → 400 `outOfRange`. With a User token, `GET /api/vendors` and
   `GET /api/vendors/{id}` → 200, with `created.at`/`lastChanged.at` but **without** `by`; the same
   request with an Admin token includes `by`. Every change and `GET /api/vendors/{id}/history` as User → 403.
   Without a token → 401. Responses use `isActive: true|false`, no status strings.
4. **Edit and history (US2, FR-012e)**: edit "Dekowelt GmbH", change the factor to "2,8" → saved; the
   dialog shows only the fields (no "Erstellt am …" or "Zuletzt geändert am …" lines, no history). On the
   details page the same save shows "Angelegt" and "Zuletzt geändert" with your name in a block without
   heading, and "Verlauf" is expanded with entries newest first, e.g. "Kalkulation: 2,50 → 2,80" and
   "Angelegt". Change name **and** factor in one save → the history shows that save as **one** row with
   both changes. Rename "Papierhaus" to "PapierHaus" → saved.
5. **Concurrency (US2-6, constitution)**: open the same vendor in two browsers, save in the first, then
   in the second → "Dieser Lieferant wurde inzwischen geändert …" with the current values. Via the API:
   `PUT` without `If-Match` → 428; with an old ETag → 412; nothing changed.
6. **Deactivate / toggle (US3, SC-006)**: deactivate a vendor → it disappears; "Deaktivierte anzeigen" on
   → listed with "Deaktiviert"; reactivate → stays after switching the toggle off. Deactivate all →
   "Es gibt nur deaktivierte Lieferanten …". Reopen the page → toggle is off again.
7. **Delete (US4, SC-002a)**: delete a vendor → confirmation names it; "Abbrechen" keeps it; "Endgültig
   löschen" removes it (also with the toggle on). Add a vendor with the same name → accepted. Delete the
   same vendor from an outdated second browser → "Diesen Lieferanten gibt es nicht mehr …".
8. **History is complete (SC-002b, FR-012f)**: as Admin call `GET /api/vendors/{id}/history` for the
   vendors from the scenarios above → one entry per successful action, none for refused ones, newest
   first, `changes` with typed values (`"isActive": false`), and a save that changed two fields is one
   entry with two items in `changes`. For the deleted vendor the history is still
   returned (200).
9. **Phone and accessibility (FR-022, SC-007)**: at 360 px wide, the list shows cards without horizontal
   scrolling, long names wrap, dialogs are usable; keyboard only: add, edit, toggle and delete work,
   focus returns to the triggering button; axe reports no violations.
10. **Performance (SC-005)**: seed 500 vendors (a loop of `POST /api/vendors`), open the page and switch
    the toggle: both under 1 s.

## Azure (dev, then prod via the pipeline)

1. Deploy `infra/main.bicep` as in 001; it now also creates `sql-kilian-<env>` (Entra-only, the app's
   managed identity as administrator, TLS 1.2, "Allow Azure services") and the database `kilian` (dev:
   serverless free offer, auto-pause; prod: Basic). The app receives `ConnectionStrings__Kilian` with
   `Authentication=Active Directory Managed Identity` and no password.
2. On first start the app applies the migrations. Check `/health/ready` and then scenario 1 with a real
   Entra Admin account.
3. Check the cost settings in the portal: dev database shows "Free offer" with auto-pause on exhaustion;
   prod shows Basic 5 DTU. Budgets are unchanged at €10.
4. **Incident access** (maintainer): set yourself as the server's Entra administrator temporarily
   (`az sql server ad-admin create …`), connect with Entra authentication, and restore the managed
   identity as administrator afterwards (redeploy `main.bicep`).
5. **Rollback check**: redeploying the previous image must still start against the migrated schema
   (migrations are backward compatible, research R2).

## Cleanup (local)

```bash
podman rm -f kilian-sql
```

```bash
podman network rm kilian-net
```
