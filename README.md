# kilian

A stock-keeping web application for a small business focused on gifts and decoration. It is responsive and works in the browser on desktop and mobile.

Sign-in is required for the frontend and the API. Sign-in goes through the business's Microsoft Entra ID (Microsoft 365) tenant, and there are two roles, **Admin** and **User**.

The application is a single container: an ASP.NET Core API (.NET 10) serves the built React SPA (React 19, TypeScript, Vite) from one origin.

## Conventions

- **UI in German, API and data in English.** All visible text is German (`frontend/src/i18n/de.ts`). API routes, JSON fields and database terms are English.
- Specs, plan and tasks live in `specs/`. The current feature is [specs/001-app-foundation](specs/001-app-foundation/spec.md).

## Vendors (Lieferanten)

- Admins (`vendors.manage`) manage vendors on the Admin page **Lieferanten** (`/admin/lieferanten`): add, edit, deactivate, reactivate, delete, and view the history. Users have no access to the page.
- The API is `/api/vendors`. Reading the list and a single vendor needs `vendors.view`. Creating, changing, activating, deleting and reading the history (`/api/vendors/{id}/history`) need `vendors.manage`. Changes use ETags (`If-Match`). Details are in [specs/002-vendor-management](specs/002-vendor-management/spec.md).

## Label printing

- Users with `labels.print` print price labels for the **Dymo LabelWriter 450** (25.4 × 25.4 mm labels). A label shows the article's **main EAN** as a barcode and the selling price below it. The main EAN is chosen on the article form and marked "Haupt-EAN"; with one EAN it is always the main one.
- Labels can be printed from the article details page (one label, or a chosen count), from a delivery line in the editor (the line total at once, or a chosen count), and for all lines of a finalized delivery in one job. Nothing is printed without a main EAN.
- The printer is not reachable from the cloud. A **shop connector** (`Kilian.LabelConnector`, a Windows service on the shop's print server, source in `backend/src/Kilian.LabelConnector`) receives print jobs from KILIAN through Azure Web PubSub and prints them. It has no inbound port and holds no business data. Setup, installation and the checks are in [quickstart.md](specs/006-label-printing/quickstart.md#shop-setup); the contract is in [contracts/connector.md](specs/006-label-printing/contracts/connector.md).
- The label relay uses an **Azure Web PubSub** resource (tier `Free_F1`, **€0 per month**), enabled by `deployLabelRelay` in the infrastructure parameters. The feature is specified in [specs/006-label-printing](specs/006-label-printing/spec.md).

## Kassa (point of sale)

The Kassa records sales at the shop counter: each sale is numbered per register, reduces stock at the chosen location, and is stored with its tax totals and cash-ledger rows. Sales can be discounted, cash can be deposited or withdrawn, a day can be closed with a denomination count, and a sale can be cancelled with a reversal. The feature is specified in [specs/010-pos-checkout](specs/010-pos-checkout/spec.md); setup and the manual validation scenarios are in [quickstart.md](specs/010-pos-checkout/quickstart.md).

Run the checks with the Podman commands in [Database](#database) and [Checks](#checks).

## Fiscalization (Fiskalisierung)

Feature 012 adds RKSV fiscalization and receipts to the Kassa: every sale, cancellation, deposit, withdrawal and null receipt is signed by KILIAN through the fiskaltrust cloud cashbox and printed on a receipt printer. No middleware runs on the shop's print server. A register sells only after its start receipt (Startbeleg) is printed and checked. The feature is specified in [specs/012-fiscalization-receipts](specs/012-fiscalization-receipts/spec.md).

- **Admin › Firmendaten**: company data, logo and header and footer text, printed on every receipt. A preview shows the top and bottom of an 80 mm receipt.
- **Admin › Drucker**: receipt printers have the type **Bondrucker** (model TSP143, Star TSP143). They are set up like label printers, each with its own connector installation and certificate.
- **Admin › Kassen › Kassa**, tab **Fiskalisierung** (Admins only): the queue identifier from the fiskaltrust portal, the FinanzOnline steps, the start receipt, special receipts (Sonderbelege), the DEP export, outages and the stop receipt. The register's **Bondrucker** is chosen in its master data.
- The status of the fiskaltrust connection ("Nicht eingerichtet", "Verbunden", "Zugangsdaten abgelehnt", "Nicht erreichbar", with the time of the last echo) is shown on the Fiskalisierung tab and in the list of registers. It shows no secret.

The print server needs no fiscal installation: the connector only prints labels and receipts ([backend/src/Kilian.LabelConnector/README.md](backend/src/Kilian.LabelConnector/README.md)). An install command with `-Middleware` or `-ConfigureFiscal` from older instructions is no longer valid.

Only the bare fiskaltrust cloud cashbox is ordered (research R26): not the "Carefree" bundle and not the FinanzOnline notification, so KILIAN never calls FinanzOnline. Signing is off unless configured; the app still starts and a register then shows "Nicht eingerichtet". Settings: `Fiscal__Enabled`, `Fiscal__BaseUrl` (https, under fiskaltrust.eu or .at), `Fiscal__PosSystemId`, and the two Key Vault secrets `fiskaltrust-cashbox-id` and `fiskaltrust-access-token`, handed in as `Fiscal__CashBoxId` and `Fiscal__AccessToken`. They are never stored in the database, shown or logged. The Azure steps are in [specs/013-card-payments-sumup/quickstart.md](specs/013-card-payments-sumup/quickstart.md#azure-setup-once-per-environment).

### Fiscalization go-live checklist

Maintainer checklist for the first live sale, run in the shop. Details: [specs/012-fiscalization-receipts](specs/012-fiscalization-receipts/) (quickstart.md, section 3).

Context: the fiskaltrust cloud rate-limits calls (HTTP 429, possibly with `Retry-After`). The signing worker paces calls at 2.2 s or more and backs off 30 s, 1, 2 and 5 minutes; the burst limit has not been measured yet.

- [ ] **G1** Clear the test data: `kilian-import --clear-test-data` (009), check the registers are empty. Expected: no transactions
- [ ] **G2** fiskaltrust (2026-12-04): order the **bare cloud cashbox** (no Carefree, no FinanzOnline notification); put cashbox id and access token into the Key Vault secrets `fiskaltrust-cashbox-id` and `fiskaltrust-access-token`, set `fiscalEnabled`, the POS system id and the base URL in the infrastructure parameters, redeploy; on the print server uninstall any old fiskaltrust Middleware and `KilianFiscalMiddleware` service. Label printing still works. Expected: the status "fiskaltrust: Verbunden"; a label is printed (SC-009); no secret appears in any screen or log (SC-008)
- [ ] **G3** In "Drucker", create each TSP143 (model "TSP143"), install its connector installation on the counter computer (`-Model TSP143`), upload the certificates. Expected: status "Bereit"; no "Standarddrucker" mark
- [ ] **G4** "Firmendaten" complete, logo checked in the preview. Expected: preview matches the printout
- [ ] **G5** Tax rates: every active rate has an RKSV category. Expected: no warning
- [ ] **G6** Per register: assign the receipt printer, connect the queue, mark the FinanzOnline steps (SCU once, register), create the start receipt. Expected: start receipt printed
- [ ] **G7** Check each start receipt with the BMF Belegcheck app and mark it checked. Expected: status "In Betrieb"
- [ ] **G8** Sale with all tax rates, a discount and a return; then a cancellation, a deposit, a withdrawal and a null receipt. Expected: all receipts printed; BMF app verifies each QR (SC-002)
- [ ] **G8a** On a real SumUp Solo: a card sale, a split sale, and the cancellation of the card sale. Expected: each receipt shows the payment parts, the SumUp code and "{Marke} •••• {letzte 4}"; BMF app verifies each QR; the refund appears in SumUp
- [ ] **G8b** Card sale, then close the browser tab before the terminal reports success. Expected: the receipt prints anyway; reopening the register shows the sale and "Beleg gedruckt" (spec FR-038)
- [ ] **G8c** A deposit (nothing printed), then "Beleg drucken" in its confirmation; reprint a sale from the "Tagesabschluss" review's "Belege". Expected: the deposit prints only on request; the sale prints "BELEGKOPIE"
- [ ] **G9** Two registers on one shared printer: 10 alternating sales. Expected: 10 complete receipts, not mixed (SC-007)
- [ ] **G10** Cut the shop's internet connection (not only the print server's), make one sale, restore it. Expected: outage receipt plus Zweitschrift; late-signed within 10 min; "Ausfall-Nacherfassung" null receipt printed (SC-003)
- [ ] **G11** Printer paper out during a sale, then "Beleg drucken". Expected: error with action; the original is printed after refilling
- [ ] **G12** DEP export of the day, stored on the external medium. Expected: file downloaded
- [ ] **G12a** Close the day "Nach Stückelung" with "Tagesbericht drucken" ticked; next morning compare the report with the drawer. Expected: report shows the figures and every counted denomination, marked "Kein Beleg – nur zur Kontrolle"
- [ ] **G13** Note the printers' certificate renewal dates, the fiskaltrust access token expiry (if any) and the yearly receipt check deadline (15 Feb) in the operations calendar. Expected: —

## Database

The app uses SQL Server through EF Core. The connection string is `ConnectionStrings__Kilian`. Migrations live in `backend/src/Kilian.Api/Data/Migrations/` and are applied at startup, before the app starts listening. If a migration fails, the process exits and the platform keeps the previous revision serving.

Schema changes must be **backward compatible** with the previous release (expand, then contract in a later release). Rollback means redeploying the previous image, and that image runs against the newer schema. See [research R2](specs/002-vendor-management/research.md#r2-data-access-ef-core-migrations-and-startup).

Local SQL Server, in a Podman container with a throwaway password (never commit it):

```bash
podman network create kilian-net
export KILIAN_SQL_PASSWORD="$(openssl rand -base64 24)Aa1!"
podman run -d --name kilian-sql --network kilian-net -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD="$KILIAN_SQL_PASSWORD" -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest
```

On Apple silicon without Rosetta in the Podman VM, the SQL Server image segfaults. Use `mcr.microsoft.com/azure-sql-edge:latest` locally instead (arm64-native, `-e ACCEPT_EULA=1`, same `MSSQL_SA_PASSWORD`). CI keeps SQL Server 2022.

The integration tests need the server in `KILIAN_TEST_SQL`. Without it they fail; they are not skipped:

```bash
podman run --rm --network kilian-net -e KILIAN_TEST_SQL="Server=kilian-sql,1433;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True" -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend
```

When you are done, remove the container with `podman rm -f kilian-sql`.

## Datenübernahme

The legacy KILIAN data (stock, articles, vendors, movements) is imported with the separate `kilian-import` tool in `backend/src/Kilian.Import`. A `trial` run reads the backup, reports every problem it finds and rolls back, so it never changes the target. Everything runs in Podman. How to run it, read the report, fix the old data and do the switch-over is in the usage guide [backend/src/Kilian.Import/README.md](backend/src/Kilian.Import/README.md); the validation steps are in [specs/009-legacy-data-import/quickstart.md](specs/009-legacy-data-import/quickstart.md).

```bash
podman build -f backend/src/Kilian.Import/Dockerfile -t kilian-import .
podman run --rm -it --network kilian-net -v ~/kilian-import:/import -e KILIAN_IMPORT_TARGET kilian-import trial --backup /import/KILIAN.bak
```

## Run locally

Prerequisites: .NET SDK (see `global.json`), Node.js LTS (see `.nvmrc`), Docker or Podman, and access to the Entra ID tenant to sign in. The one-time identity setup is in [quickstart.md](specs/001-app-foundation/quickstart.md#one-time-setup).

1. Install the frontend dependencies: `npm ci --prefix frontend`
2. Set `Auth__TenantId` and `Auth__ClientId` in `backend/src/Kilian.Api/appsettings.Development.json`, or as environment variables. These are IDs, not secrets. For the `kilian-dev` app registration they are:
   - `Auth__TenantId`: `3ea334c0-18d4-4a6a-89cf-3e4ac271aaf7`
   - `Auth__ClientId`: `405967ee-cd65-43d1-991a-797e0d245424`

Then either:

**Hot reload**

- Backend: `dotnet run --project backend/src/Kilian.Api` (http://localhost:5000)
- Frontend: `npm run dev --prefix frontend` (http://localhost:5173, proxies `/api` and `/app-config.json` to the backend)

**The container image**

- Build: `podman build -t kilian:local .`
- Run: `podman run -p 8080:8080 -e Auth__TenantId=3ea334c0-18d4-4a6a-89cf-3e4ac271aaf7 -e Auth__ClientId=405967ee-cd65-43d1-991a-797e0d245424 -e ConnectionStrings__Kilian=… kilian:local` (the database is in [Database](#database)) <!-- gitleaks:allow (tenant and client ids, not secrets) -->
- Open http://localhost:8080

## Checks

| Command                                     | What it checks                                                                                           |
| ------------------------------------------- | -------------------------------------------------------------------------------------------------------- |
| `dotnet test backend`                       | Backend unit and integration tests (integration tests need `KILIAN_TEST_SQL`, see [Database](#database)) |
| `npm test --prefix frontend`                | Frontend component tests and accessibility checks                                                        |
| `npm run lint --prefix frontend`            | ESLint and Prettier                                                                                      |
| `dotnet format backend --verify-no-changes` | C# formatting                                                                                            |
| `npm run api:check --prefix frontend`       | Generated API types match `openapi.json`                                                                 |
| `npm run brand:check --prefix frontend`     | Logo asset size limits                                                                                   |
| `npm run e2e --prefix frontend`             | Playwright end-to-end tests (run after `podman build -t kilian:ci .`)                                    |

The full list, with the image scan and the infrastructure build, is in [quickstart.md](specs/001-app-foundation/quickstart.md#automated-checks-the-same-as-ci). The manual validation against real Entra ID is in the same file.

## Repository layout

- `backend/` - ASP.NET Core API and tests
- `frontend/` - React SPA and tests
- `infra/` - Azure infrastructure as Bicep, plus the identity fallback script
- `specs/` - feature specifications, plans and tasks
- `Dockerfile` - the single image that serves the API and the SPA

## Deploying

- Merging to `main` builds one image (tagged with the git SHA) and deploys it to **dev** (`deploy.yml`).
- **Prod is never deployed automatically.** Run the manual workflow **Promote to prod** (`promote-prod.yml`) from `main` with the SHA of an image that has already passed in dev. It refuses a SHA without a successful dev deployment (including the `/health/ready` smoke test). The same workflow is the prod rollback: promote an older SHA.
- If the GitHub plan is upgraded, additionally add required reviewers to the `prod` environment.

## License

Licensed under the [Apache License 2.0](LICENSE). Copyright 2026 Ferdinand Kittinger Gesellschaft m.b.H.
