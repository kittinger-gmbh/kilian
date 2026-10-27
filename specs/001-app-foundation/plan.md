# Implementation Plan: Application Foundation (Sign-in, Roles, Navigation Shell)

**Branch**: `feat/app-foundation` | **Date**: 2026-10-27 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/001-app-foundation/spec.md`

## Summary

This feature sets up the base of kilian: sign-in, the roles Admin and User, and a responsive German
navigation shell with the sections Start, Artikelverwaltung and Admin, each with an empty sidebar.

- **Architecture**: a **single stateless container**. An ASP.NET Core app serves the built React SPA and a
  JSON API from one origin.
- **Sign-in**: the SPA signs people in with **MSAL.js** against the business's Microsoft 365 (Entra ID)
  tenant and calls the API with bearer access tokens. The API validates each token and authorizes using
  its role claims.
- **Roles**: Entra app roles drive a small code-defined permission model. Admin has every permission; User
  has an explicit grant list, which today contains only Start.
- **No state or secrets**: no session, no database and no secrets.
- **Hosting**: **Azure Container Apps (consumption, scale to zero)** for dev and prod, with a shared Azure
  Container Registry. About €5–6 per month in total.
- **Self-hosting**: the same image can later run on any Docker host, needing only configuration changes.

Decisions and rejected alternatives are in [research.md](./research.md).

## Technical Context

- **Language/Version**: C# on .NET 10 (LTS); TypeScript 5.x (strict), with Node.js 24 LTS for the frontend
  build.
- **Primary Dependencies**:
  - Backend: ASP.NET Core 10 (minimal APIs), `Microsoft.AspNetCore.Authentication.JwtBearer`,
    `Microsoft.AspNetCore.OpenApi`, `Azure.Monitor.OpenTelemetry.AspNetCore`,
    `OpenTelemetry.Exporter.OpenTelemetryProtocol`.
  - Frontend: React 19, React Router 7 (library mode), `@azure/msal-browser` + `@azure/msal-react`, Vite.
  - Dev-only: `sharp`, `openapi-typescript`.
- **Storage**: None. The container is stateless (research R5).
- **Testing**:
  - Backend: xUnit with `Microsoft.AspNetCore.Mvc.Testing`, using real JWTs signed with a test key.
  - Frontend: Vitest, Testing Library and `vitest-axe`.
  - E2E: Playwright with `@axe-core/playwright`, run against the built container image.
  - Trivy image scan.
- **Target Platform**:
  - Container: Linux (`aspnet:10.0-noble-chiseled`, non-root, port 8080).
  - Hosting: Azure Container Apps today; any OCI runtime later.
  - Browsers: current Chrome, Edge, Safari and Firefox on desktop and mobile, at viewports from 360 px wide.
- **Project Type**: Web application (one deployable: an ASP.NET Core host serving the SPA and the API).
- **Performance Goals**:
  - Section switch under 1 s (client-side routing, no API call).
  - From opening the app to Start under 30 s, including sign-in and a cold start of about 5–15 s (to be
    verified in prod, see research R6).
  - Logo assets under 50 KB and cached.
- **Constraints**:
  - Accessibility: WCAG 2.1 AA.
  - Language: German UI, English API and data names.
  - Access: every API call needs a valid token; deny by default.
  - Security: no secrets anywhere; strict CSP.
  - Portability: no Azure-only APIs in application code.
  - Cost: about €6 per month.
- **Scale/Scope**: Fewer than 50 users. 6 screens: 3 sections plus Kein Zugriff, Seite nicht gefunden and
  Konto nicht freigeschaltet. 2 API endpoints, plus runtime config and health endpoints.

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle / Gate | How this plan complies | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Every user story maps to failing tests written first.</li><li>Integration tests mint real JWTs, so the actual token validation is tested.</li><li>Components have tests.</li><li>E2E tests run against the real image, one journey per story (research R15).</li><li>Real Entra sign-in is validated manually per [quickstart.md](./quickstart.md).</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>One stateless container.</li><li>No session, key ring, database, Key Vault, client credential or UI library.</li><li>Self-hosting is made possible through configuration, but nothing is built for it now.</li><li>New dependencies are listed under Complexity Tracking.</li></ul> | ✅ |
| **III. Observability** | <ul><li>OpenTelemetry, exporting to Application Insights in Azure or OTLP when self-hosted.</li><li>Structured logs.</li><li>W3C `traceparent` correlation.</li><li>`/api/client-errors` for frontend errors.</li><li>Health endpoints used as probes; 3 prod alerts (research R13).</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>Entra ID; every API call needs a validated token.</li><li>Deny-by-default authorization.</li><li>No secrets anywhere.</li><li>HTTPS-only ingress, CSP and HSTS.</li><li>Non-root, chiseled image scanned by Trivy.</li><li>Minimal personal data.</li></ul> **Accepted trade-offs** (research R2, maintainer decision 2026-10-27): the static app files are public but contain no data, and access tokens live in `sessionStorage`. Both are mitigated by the CSP, the no-HTML-from-data rule and short token lifetimes. | ✅ |
| **V. Cost-Effectiveness** | <ul><li>Container Apps consumption, scaling to zero in both environments.</li><li>One shared ACR Basic.</li><li>≈ €5–6 per month; the cost driver is ACR's flat fee (research R6).</li><li>Budgets with alerts; Log Analytics cap.</li><li>Everything provisioned in Bicep.</li></ul> | ✅ |
| **Platform constraints** | <ul><li>React + TS strict.</li><li>.NET LTS with nullable reference types and warnings-as-errors.</li><li>Azure, with Bicep.</li><li>OpenAPI document generated, with TS types generated from it.</li><li>Lock files, plus Dependabot (including the Docker base image).</li></ul> | ✅ |
| **Workflow gates** | <ul><li>Work on `feat/app-foundation`, landed via PR.</li><li>CI runs every gate, plus the image scan (research R17).</li><li>Deploy only from `main`.</li><li>The same image is promoted from dev to prod.</li><li>Rollback by redeploying the previous SHA tag.</li></ul> | ✅ |

**Post-design re-check (after Phase 1)**: The data model, contracts and quickstart introduce no services
beyond those above. E2E test auth is fenced:
- it requires both the `E2E` environment and an explicit flag;
- startup fails if either is set inside Container Apps;
- a unit test proves the Production configuration rejects test tokens.

**All gates pass.**

## Project Structure

### Documentation (this feature)

```text
specs/001-app-foundation/
├── spec.md
├── plan.md              # this file
├── research.md          # Phase 0
├── data-model.md        # Phase 1
├── quickstart.md        # Phase 1
├── contracts/
│   ├── openapi.yaml     # HTTP API contract
│   └── ui-routes.md     # routes, shell layout, German texts
├── checklists/requirements.md
└── tasks.md             # Phase 2 (/speckit-tasks)
```

### Source Code (repository root)

```text
Dockerfile                         # multi-stage: node (SPA) → dotnet sdk (publish) → aspnet chiseled (runtime)
.dockerignore
assets/logo/                       # source masters (kilian-logo.png, kilian-icon.png) – not shipped
backend/
├── Kilian.slnx
├── Directory.Build.props          # nullable, warnings as errors, analyzers
├── Directory.Packages.props       # central package management + lock files
├── src/Kilian.Api/
│   ├── Program.cs                 # composition: JWT bearer, authorization, OTel, health, static files + SPA fallback
│   ├── Auth/                      # AuthOptions, Roles, Permissions, PermissionAuthorizationHandler, CurrentUser
│   ├── Users/MeEndpoints.cs       # GET /api/me
│   ├── Telemetry/                 # ClientErrorEndpoints, ClientErrorReport validation, exporter selection
│   ├── Hosting/                   # AppConfigEndpoint (/app-config.json), SecurityHeaders, StaticAssetCaching,
│   │                              # E2E test auth (token endpoint + key) and startup guard
│   └── wwwroot/                   # SPA build output (copied in the Docker build; git-ignored)
└── tests/
    ├── Kilian.Api.UnitTests/
    └── Kilian.Api.IntegrationTests/   # WebApplicationFactory + test-signed JWTs
frontend/
├── package.json  vite.config.ts  tsconfig.json  eslint.config.js
├── scripts/build-brand-assets.mjs # sharp: masters → 2× WebP
├── src/
│   ├── main.tsx  App.tsx  routes.tsx
│   ├── config/                    # loads /app-config.json before anything else
│   ├── auth/                      # MSAL setup, AuthGate (redirect before render, local-path restore), useAccessToken, testAuth adapter
│   ├── api/                       # fetch wrapper (bearer token, traceparent, 401 → session.expired → sign-in), schema.d.ts (generated)
│   ├── session/                   # SessionProvider (/api/me), useSession, hasPermission
│   ├── shell/                     # AppShell, Header, MainNav, Sidebar (aside / mobile dialog), UserMenu, Logo
│   ├── sections/                  # start/, articles/, admin/
│   ├── pages/                     # Forbidden, NotFound, AccountNotEnabled, ErrorFallback
│   ├── telemetry/                 # global error capture → /api/client-errors
│   ├── i18n/de.ts                 # all German strings (contracts/ui-routes.md)
│   ├── styles/tokens.css          # palette (research R11)
│   └── assets/brand/              # derived WebP logo + icon (committed)
└── tests/
    ├── unit/
    └── e2e/                       # Playwright specs per user story (run against the container)
infra/
├── shared.bicep                   # Container Registry (Basic), shared by dev and prod
├── main.bicep                     # per env: Container Apps environment + app, user-assigned identity (AcrPull),
│                                  # App Insights + Log Analytics, alerts, budget
├── identity.bicep                 # Entra app registration: SPA redirect URIs, API scope, app roles (Graph extension)
├── modules/
└── env/dev.bicepparam  env/prod.bicepparam
.github/
├── workflows/ci.yml  workflows/deploy.yml
└── dependabot.yml
```

**Structure Decision**: There are two source roots, `backend/` and `frontend/`, but they build into **one
container image** through the root `Dockerfile`. The backend serves the SPA from `wwwroot` and gives the
frontend its runtime configuration via `/app-config.json`, so one image works in every environment. In
dev, the Vite proxy keeps a single origin. Infrastructure lives in `infra/`, with the registry shared and
everything else per environment.

## Complexity Tracking

No constitution violations. New third-party dependencies (Principle II):

| Dependency | Why needed | Simpler alternative rejected because |
|---|---|---|
| `@azure/msal-browser`, `@azure/msal-react` | Entra sign-in with PKCE and silent token renewal in the SPA (R2) | Hand-rolled OIDC in the browser is error-prone and security-critical |
| `Microsoft.AspNetCore.Authentication.JwtBearer` | Validate Entra access tokens (first-party ASP.NET Core) | — (the simplest option) |
| `Azure.Monitor.OpenTelemetry.AspNetCore` + `OpenTelemetry.Exporter.OpenTelemetryProtocol` | Telemetry in Azure, and a portable exporter for self-hosting (R9, R13) | Azure-only telemetry would block self-hosting |
| React Router | Per-section URLs, back/forward and 404 (FR-019, FR-023) | A hand-rolled router means reimplementing history handling |
| `sharp` (dev) | Derive the 2× WebP logos (FR-028b) | Hand-exporting images is not reproducible |
| `openapi-typescript` (dev) | Frontend types from the OpenAPI document | Hand-written types drift from the API |
| `vitest-axe`, `@axe-core/playwright` (dev) | Automated WCAG checks (SC-008) | Manual audits do not gate CI |
| Trivy (CI tool) | Container image vulnerability scanning (Principle IV) | `npm audit`/`dotnet list package` miss OS packages in the base image |
