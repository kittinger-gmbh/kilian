# Quickstart & Validation: Application Foundation

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

How to run kilian locally and check that this feature works. Project layout: see [plan.md](./plan.md#project-structure).

## Prerequisites

- .NET SDK (current LTS, see `global.json`)
- Node.js LTS (see `.nvmrc`)
- Docker (or Podman)
- Azure CLI with Bicep
- Access to the business's Entra ID tenant with rights to create app registrations (*Application Administrator*)
- Three test work accounts in the tenant: one with app role **Admin**, one with **User**, and one with **no role**

## One-time setup

1. **Deploy the identity configuration** (research R8). This creates `kilian-dev` with the SPA redirect URIs (dev host, `http://localhost:5173/` and `http://localhost:8080/`), the `access_as_user` scope and the app roles `Admin`/`User`:
   `infra/env/dev.bicepparam` is for `infra/main.bicep` and does not apply here. `infra/identity.bicep` takes `environmentName` (`dev` or `prod`), `appHost` (the host name without scheme, e.g. the Container Apps FQDN) and an optional `selfClientId`. Self pre-authorisation needs the app's own client id, which exists only after the first deployment, so it takes two runs:
   1. `az deployment group create -g rg-kilian-dev -f infra/identity.bicep -p environmentName=dev appHost=<app-host>`. Note the `clientId` output.
   2. Same command with `-p selfClientId=<clientId>`. This sets the identifier URI `api://<clientId>` and pre-authorises the SPA for `access_as_user`.

   Or do both in one pass with the fallback script (idempotent, needs `az login` as a user with Entra *Application Administrator*): `infra/identity-fallback.sh dev <app-host>`. It prints the tenant and client id at the end.
2. **Assign the app roles** in Entra → Enterprise applications → kilian-dev → Users and groups.
3. **Configure the backend for local use**. These are only IDs, not secrets:
   - Set `Auth__TenantId` and `Auth__ClientId` in `backend/src/Kilian.Api/appsettings.Development.json`, or as environment variables. For `kilian-dev`: tenant `3ea334c0-18d4-4a6a-89cf-3e4ac271aaf7`, client `405967ee-cd65-43d1-991a-797e0d245424`.
4. Install the frontend dependencies: `npm ci --prefix frontend`

## Run locally

**Option 1: hot reload**
- Backend: `dotnet run --project backend/src/Kilian.Api` (http://localhost:5000)
- Frontend: `npm run dev --prefix frontend` (http://localhost:5173; proxies `/api` and `/app-config.json` to the backend)

**Option 2: the real image**
1. Build: `docker build -t kilian:local .`
2. Run: `docker run -p 8080:8080 -e Auth__TenantId=… -e Auth__ClientId=… kilian:local`
3. Open http://localhost:8080. This is the same shape as self-hosting later, minus the HTTPS proxy.

## Automated checks (the same as CI)

| Command | Covers |
|---|---|
| `dotnet test backend` | Unit and integration tests: real JWT validation with a test key, the 401/403/200 matrix, anonymous static files and config, headers, SPA fallback, client-errors validation |
| `npm test --prefix frontend` | Component tests and axe checks (MSAL faked) |
| `docker build -t kilian:ci . && npm run e2e --prefix frontend` | Playwright at 360 px and 1280 px against the container in environment `E2E` with test auth enabled |
| `trivy image --severity HIGH,CRITICAL --exit-code 1 kilian:ci` | Image vulnerability scan |
| `npm run lint --prefix frontend && dotnet format backend --verify-no-changes` | Lint and format |
| `npm run api:check --prefix frontend` | Generated API types match `openapi.json` |
| `npm run brand:check --prefix frontend` | Logo files are ≤ 2× display size and < 50 KB together |
| `az bicep build -f infra/main.bicep && az bicep build -f infra/shared.bicep` | Infrastructure as code compiles |

## Manual validation against real Entra ID (local or `dev`)

| # | Steps | Expected | Spec |
|---|---|---|---|
| 1 | In a private window, open `/artikelverwaltung` | Only "Wird geladen …", then the redirect to Microsoft sign-in; no section, name or data shown | US1-1, FR-001 |
| 2 | Sign in as the **Admin** account | Lands on `/artikelverwaltung`; tabs Start · Artikelverwaltung · Admin; logo top left | US1-2, FR-004, US3-1 |
| 3 | Click each tab, then use Back/Forward and reload | Matching section and active tab each time; sidebar empty; no API call on tab switch (Network tab) | US2-2, US2-5, SC-004 |
| 4 | `curl -i https://<host>/api/me` without a token; repeat with an expired or foreign token | `401` ProblemDetails both times | US1-4, FR-002 |
| 5 | Choose **Abmelden**, then open `/start` | Redirect to Microsoft sign-in again | US1-3 |
| 6 | Sign in as the **User** account | Only the "Start" tab; greeting "Willkommen, {Name}!" | US3-2, FR-022 |
| 7 | As the User, open `/admin` and `/artikelverwaltung` directly | "Kein Zugriff" page | US3-3 |
| 8 | Sign in with the **no-role** account | "Konto nicht freigeschaltet"; no tabs | US3-5, FR-015 |
| 9 | Open `/gibt-es-nicht` | "Seite nicht gefunden" with a link to Start | FR-023 |
| 10 | DevTools device mode at 360 × 740 | One-row header with icon, tabs, sidebar button and user menu; no horizontal page scroll; the sidebar opens as a panel and closes with Esc | US2-3, FR-020, FR-028a |
| 11 | DevTools Network, reload twice | Logo + icon < 50 KB on the first load; served from cache on the second | SC-009 |
| 12 | Lighthouse / axe DevTools on every screen | 0 WCAG 2.1 AA violations | SC-008 |
| 13 | Block the logo request, reload | The text "kilian" shows in its place; the layout does not shift | Edge case |
| 14 | Remove the Admin role in Entra, wait ≤ 90 min (or sign out and in) | API and UI reflect the User role | US3-6 |
| 15 | `curl -I https://<host>/` | CSP, HSTS, nosniff, Referrer-Policy and Permissions-Policy are present | Principle IV |
| 16 | **Prod**: leave the app idle for at least 15 min (it scales to zero), then open it in a fresh private window and time it until Start appears | < 30 s including sign-in. If not, set min replicas to 1 in prod (research R6) | SC-003 |

## After deploying to Azure

- `curl https://<host>/health/ready` returns `200`
- `curl https://<host>/app-config.json` shows the environment's tenant and client id, `authMode: "msal"`, and the deployed git SHA
- In Application Insights → Transaction search, a request from step 2 shows the same trace id as the browser's `traceparent` header
- In Cost Management, the budget for each resource group exists with alerts at 50/80/100 %
