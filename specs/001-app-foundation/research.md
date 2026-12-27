# Research: Application Foundation

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-10-27

Each entry records a decision, why it was made, and what was rejected. All "NEEDS CLARIFICATION"
items from the Technical Context are resolved here.

**Architecture in one line**: a single **stateless ASP.NET Core container** serves the built React SPA and
a JSON API from one origin. The SPA signs people in with **MSAL.js** against Microsoft Entra ID and calls
the API with **bearer access tokens**. The API validates each token and reads the roles from its claims.
There is no server-side session. The container runs on **Azure Container Apps (consumption, scale to
zero)** in dev and prod, and can later be self-hosted on any Docker host. These are maintainer decisions
from 2026-10-27; see R2 and R6 for the alternatives that were dropped.

---

## R1. Identity provider and account model

- **Decision**: Microsoft Entra ID (the business's existing Microsoft 365 workforce tenant).
  - **One single-tenant app registration per environment** (`kilian-dev`, `kilian-prod`) serves both the
    SPA and the API:
    - **SPA platform** redirect URIs: `https://<host>/` and `http://localhost:5173/`.
    - **Exposed scope**: `api://<clientId>/access_as_user`, with the registration pre-authorised for its
      own scope so users get no consent prompt.
    - **App roles**: `Admin` and `User`, assigned to individual users in the Enterprise Application.
    - `requestedAccessTokenVersion: 2`.
  - "Assignment required" stays **off**, so a tenant member without a role can still sign in. kilian then
    shows its German "account not enabled" page (FR-015) instead of Entra's English error `AADSTS50105`.
- **Rationale**:
  - Employees already have Microsoft 365 work accounts, as the maintainer confirmed.
  - App roles are free: assignment to users needs no P1 licence.
  - The `roles` claim is in both the ID token and the access token, so kilian needs no user table (FR-005
    to FR-007, Principle IV).
  - Entra works the same whether kilian runs in Azure or is self-hosted.
- **Alternatives considered**:
  - *Entra External ID*: no workforce tenant needed, but the business has one.
  - *"Assignment required" on*: unassigned users would see an English error.
  - *Separate SPA and API registrations*: extra consent setup with no benefit at this size.

## R2. Authentication pattern: SPA + MSAL.js, stateless bearer-token API

- **Decision**:
  - **Frontend**: `@azure/msal-browser` + `@azure/msal-react`, using the authorization code flow with
    PKCE and **redirects** (no popups, which work poorly on mobile).
    - On start-up the SPA renders only "Wird geladen …" until `handleRedirectPromise()` has finished.
    - With no account it calls `loginRedirect()`, carrying the requested path in `state`. After sign-in,
      only a local path is restored from `state` (FR-004).
    - Token cache: **`sessionStorage`**, cleared when the tab closes.
    - Every API call gets a token via `acquireTokenSilent`. `InteractionRequiredAuthError` or an API `401`
      leads to `session.expired` and then `loginRedirect()`.
    - "Abmelden" calls `logoutRedirect()`, which also ends the Entra session (US1-3).
  - **Backend**: the built-in ASP.NET Core **JWT bearer** handler (`Microsoft.AspNetCore.Authentication.JwtBearer`).
    - Authority: `https://login.microsoftonline.com/<tenantId>/v2.0`. Signing keys come from the OIDC
      metadata and are cached.
    - It checks issuer, audience (`<clientId>`), lifetime, and that `scp` contains `access_as_user`.
    - No cookies and no server session; every `/api/*` request stands alone.
  - **Static files**: the container serves the SPA's files (HTML/JS/CSS/logo) **without authentication**,
    because the SPA must load before it can sign anyone in. They contain no business or personal data.
    FR-001 and SC-001 are worded to match (maintainer decision 2026-10-27).
- **Rationale**:
  - No server state at all: scale to zero, restarts and multiple replicas need no shared key ring.
  - The backend needs **no client credential**, because only the browser talks to Entra's token endpoint.
    That removes the managed-identity federation in Azure and the certificate for self-hosting.
  - Bearer tokens make the API immune to CSRF.
  - The JWT handler is first-party ASP.NET Core and works anywhere.
- **Accepted trade-offs**:
  1. The static app files can be downloaded without signing in. They contain code only, no data.
  2. Access tokens live in `sessionStorage`, so an XSS bug could read one for its remaining lifetime
     (about 60–90 min). This is mitigated by the strict CSP (R14), no HTML rendered from data (enforced by
     an ESLint rule), and short token lifetimes.
- **Alternatives considered**:
  - *Backend-for-frontend with an encrypted cookie session* (the previous plan): everything behind sign-in
    and no tokens in the browser, but it needs a confidential-client credential and a persisted key ring.
    The maintainer judged that unnecessary for this app.
  - *Container Apps built-in authentication*: Azure-only.

## R3. Token lifetime and role freshness

- **Decision**: Keep Entra's defaults.
  - **Access tokens**: about 60–90 min, renewed silently by MSAL.
  - **SPA refresh tokens**: valid for 24 h. After that, renewal needs a redirect, usually invisible thanks
    to the Entra session cookie.
  - **Backend**: reads the role from the current access token on every request. The UI's permissions come
    from `GET /api/me`, which is reloaded whenever the app regains focus after more than 15 min.
- **Rationale**: A role change or removal takes effect at the API with the next access token, within about
  90 min. The maintainer confirmed this is acceptable on 2026-10-27, and it covers US3-6 and the
  "role withdrawn" edge case. Disabling an account in Entra blocks the next token renewal.
- **Alternatives considered**: *A Graph lookup on every request*: adds latency and a dependency for
  fresher roles that nobody needs.

## R4. Permission model (Admin = everything, User = explicit grants)

- **Decision**:
  - Permissions are code-defined strings, e.g. `sections.start.view`.
  - One ASP.NET Core `PermissionAuthorizationHandler` grants a permission to role `Admin`, or to role
    `User` if the permission is in the static `UserGrants` list. Today that list is
    `{ sections.start.view }`.
  - API endpoints declare `RequireAuthorization(Permissions.X)`.
  - The `/api` route group requires "authenticated **and** has a role" by default (deny by default). The
    only exception is `GET /api/me`, which needs a valid token but no role.
  - Static files, `/app-config.json` and health endpoints are explicitly anonymous.
  - `GET /api/me` returns the effective permissions, which the UI uses to hide tabs (FR-011).
- **Rationale**: Delivers FR-008 to FR-010 with very little code. Future features add a constant and,
  optionally, a User grant.
- **Alternatives considered**: *`[Authorize(Roles=…)]` scattered across endpoints*; *DB-driven
  permissions* (YAGNI).

## R5. Persistence

- **Decision**: **None.** The container is fully stateless: identity data comes from the token on each
  request, and nothing is written to disk or to any store.
- **Rationale**: The spec's entities are identity-provider facts (Principles II and V). The first
  business-data feature (Artikelverwaltung) will choose a datastore. Using EF Core with PostgreSQL or SQL
  Server keeps it portable.

## R6. Hosting and cost (Principle V)

- **Decision**:
  - **Azure Container Apps**, consumption-only environment, one per environment (`dev`, `prod`).
  - **Scale to zero in both environments** (min replicas 0, max replicas 2), 0.25 vCPU / 0.5 GiB per
    replica.
  - Built-in HTTPS-only ingress, with a custom domain and free managed certificate in prod.
  - One shared **Azure Container Registry (Basic)**, pulled via a user-assigned managed identity
    (`AcrPull`).
  - Per environment: **workspace-based Application Insights**, with Log Analytics capped at 0.5 GB/day.
    Container console logs are not duplicated to Log Analytics.
  - An **Azure budget** per resource group, with alerts at 50 / 80 / 100 % of €10.

  **Estimated monthly cost (both environments)** (prices in EUR, approximate; check the Azure pricing pages):

  | Item | Cost driver | Estimate |
  |---|---|---|
  | Container Apps (consumption) | vCPU-s, GiB-s and requests while active. At < 50 users this is well within the monthly free allowance (≈ 180k vCPU-s, 360k GiB-s, 2M requests per subscription) | €0 |
  | Container Registry Basic | flat, shared | ≈ €5 |
  | App Insights / Log Analytics | ingestion, far below the 5 GB free allowance | €0 |
  | Alert rules (prod, 3) | per rule | ≈ €0.30 |
  | **Total** | | **≈ €5–6 per month** |

- **Accepted trade-off**: **cold starts**. After idle time, the first request starts a replica, which takes
  roughly 5–15 s.
  - SC-003 (≤ 30 s to Start, including sign-in) must be verified in prod.
  - If prod misses it, setting min replicas to 1 costs about €5–10/month more and needs no code change.
- **Alternatives considered** (discussed with the maintainer on 2026-10-27):
  - *App Service B1*: always on, but ≈ €12 plus the registry.
  - *SWA + Flex Consumption Functions*: the Functions programming model ties the backend to Azure, so
    self-hosting would mean a rewrite.
  - *Azure Container Instances*: no scale to zero.
  - *AKS*: oversized.
  - *GitHub Container Registry*: Azure would need a stored access token (Principle IV).

## R7. Secrets

- **Decision**: **No secrets exist in any environment.**
  - The SPA is a public client (PKCE).
  - The API only validates tokens, using public signing keys.
  - **Azure**: a user-assigned managed identity pulls images from ACR. The Application Insights connection
    string is configuration, not a credential.
  - **CI**: GitHub Actions logs in to Azure with **OIDC federated credentials**.
  - **Local development and self-hosting**: only non-secret IDs (tenant id, client id) are needed.
  - No Key Vault.
- **Rationale**: Principle IV, with nothing to store, rotate or leak.

## R8. Entra app registration as code

- **Decision**: `infra/identity.bicep` uses the **Microsoft Graph Bicep extension** to declare the app
  registration: SPA redirect URIs, the `access_as_user` scope with self pre-authorisation, the app roles,
  and the token version.
  - The maintainer deploys it with Entra *Application Administrator* rights; CI holds no directory rights.
  - App role assignments to people stay a manual Entra task.
  - Fallback if the extension is unavailable: an idempotent `az ad app` script in `infra/`.

## R9. Container image, runtime configuration and portability

- **Decision**:
  - **Build**: a multi-stage `Dockerfile` at the repo root.
    1. A `node` image builds the SPA.
    2. The `dotnet/sdk:10.0` image publishes the API.
    3. The final image is `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled`: no shell, runs as
       **non-root**, listens on port **8080** over HTTP. TLS ends at the ingress or reverse proxy.
  - **Runtime frontend configuration**: the same image is promoted from dev to prod, so tenant and client
    ids cannot be baked into the SPA build.
    - The backend serves an anonymous **`GET /app-config.json`** built from environment variables:
      `tenantId`, `clientId`, `apiScope`, `releaseVersion`, `authMode`.
    - The SPA fetches it before initialising MSAL.
    - These values are public identifiers, not secrets.
  - **All server configuration comes from environment variables** (`Auth__TenantId`, `Auth__ClientId`,
    `Telemetry__*`).
  - **Telemetry exporter is chosen by configuration**: Azure Monitor if
    `APPLICATIONINSIGHTS_CONNECTION_STRING` is set, otherwise OTLP if `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
  - **Tags**: images are tagged with the git SHA.
  - **Self-hosting later**: `docker run -p 8080:8080 --env-file kilian.env <image>` behind any HTTPS
    reverse proxy, plus an extra SPA redirect URI in Entra. No volume and no credential are needed. Not
    built now (YAGNI).
- **Rationale**: Only configuration differs between Azure and self-hosting, and the image carries no state.
- **Alternatives considered**:
  - *Build-time SPA config (`VITE_*`)*: would need one image per environment, breaking promotion.
  - *Two containers (nginx + API)*: more parts for no benefit.

## R10. Frontend stack details

- **Decision**:
  - React 19 + TypeScript (strict), built with **Vite**.
  - **React Router** (library mode) for `/start`, `/artikelverwaltung`, `/admin` and the 404 page.
  - MSAL React for sign-in (R2).
  - **CSS Modules + CSS custom properties** for styling.
  - The mobile sidebar is a native `<dialog>`.
  - Main navigation is `<nav aria-label="Hauptmenü">` with links and `aria-current="page"`.
  - In dev, the Vite server proxies `/api` and `/app-config.json` to the backend, keeping a single origin.
  - The server falls back to `index.html` for unknown non-API paths. `/api/*` and `/assets/*` never fall
    back, so a missing asset returns a real 404.
- **Rationale**: Few dependencies (Principle II). Native elements give WCAG AA keyboard behaviour
  (FR-021a). Each section has its own URL (FR-019). German path slugs are fine because URLs are visible
  to users; English applies to the API and data names (FR-025).
- **Alternatives considered**: *Fluent UI / MUI*; *Tailwind*; *Next.js* (needs a Node server).

## R11. Brand palette and contrast (FR-021a, FR-026, FR-029)

- **Decision**: These design tokens, with WCAG contrast measured against the background they sit on:

  | Token | Value | Use | Contrast |
  |---|---|---|---|
  | `--color-brand` | rgb(150, 68, 27) | active tab marker, primary buttons, links, focus ring | 6.21 : 1 on off-white, 5.55 : 1 on sidebar |
  | `--color-brand-hover` | rgb(122, 55, 22) | hover/pressed primary | white text 8.80 : 1 |
  | `--color-bg` | rgb(248, 246, 245) | header and page background | — |
  | `--color-surface-sidebar` | rgb(238, 233, 229) | sidebar background | — |
  | `--color-border` | rgb(215, 207, 201) | header/sidebar separators (decorative) | — |
  | `--color-text` | rgb(46, 29, 20) | body text | 14.97 : 1 on off-white, 13.38 : 1 on sidebar |
  | `--color-text-muted` | rgb(107, 88, 78) | secondary text | 6.23 : 1 / 5.56 : 1 |
  | `--color-on-brand` | rgb(255, 255, 255) | text on rust buttons | 6.69 : 1 |
  | `--color-danger` | rgb(178, 34, 34) | errors | 6.20 : 1 |
  | `--color-success` | rgb(46, 107, 62) | success | 5.93 : 1 |
  | `--color-warning` | rgb(138, 90, 0) | warnings | 5.50 : 1 |

  The sidebar differs from the header by its tone **and** a 1 px border. Its boundary is not needed to
  identify any component, so WCAG 1.4.11 does not apply.
- **Rationale**: Every text pairing clears AA's 4.5 : 1, and the focus ring clears 3 : 1.

## R12. Logo delivery (FR-027, FR-028, FR-028a, FR-028b, SC-009)

- **Decision**:
  - **Display sizes**: on desktop (≥ 768 px) the logo is 40 px tall (≈ 173 px wide); on phones the icon is
    32 × 32 px.
  - **Derived files**: 2× WebP copies, `kilian-logo-345x80.webp` and `kilian-icon-64.webp`.
    - Generated by `frontend/scripts/build-brand-assets.mjs` with **sharp** (dev dependency only).
    - Committed to `frontend/src/assets/brand/`; the masters stay in `assets/logo/`.
  - **Caching**: Vite fingerprints the file names, and the server sends
    `Cache-Control: public, max-age=31536000, immutable` for `/assets/*`. `index.html` and
    `/app-config.json` get `no-cache`.
  - **Test**: a unit test asserts the 2× dimensions and the < 50 KB total.
  - **Fallback**: `<img alt="kilian">` inside a fixed-size box, so a failed image does not shift the layout.
- **Rationale**: WebP works in all target browsers. The expected total is about 15–25 KB.

## R13. Observability (Principle III)

- **Decision**:
  - **Backend**:
    - OpenTelemetry for ASP.NET Core sends requests, dependencies, exceptions and logs. The exporter
      depends on configuration (R9): `Azure.Monitor.OpenTelemetry.AspNetCore` or
      `OpenTelemetry.Exporter.OpenTelemetryProtocol`.
    - Logging is structured via `ILogger` message templates.
    - The user is logged by `oid` only; tokens are never logged.
  - **Correlation**: the frontend `fetch` wrapper sends a W3C **`traceparent`** header per user action. The
    trace id appears on German error screens as "Fehler-ID".
  - **Frontend errors**:
    - Captured from `window.onerror`, `unhandledrejection` and the React error boundary.
    - Sent to `POST /api/client-errors` with route, release version, trace id, message and stack. The
      payload is size-limited and rate-limited with ASP.NET Core's built-in rate limiter.
    - Errors before sign-in are not reported, because no token exists yet.
  - **Health**:
    - `/health/live` and `/health/ready`, where ready means configuration is valid and the OIDC metadata
      can be fetched.
    - These are used as Container Apps **liveness/readiness probes**, which do not keep the app awake.
    - The deploy pipeline also smoke-tests `/health/ready`.
  - **Alerts (prod)**:
    - HTTP 5xx > 5 in 5 min.
    - Client-error reports > 20 in 15 min.
    - Container restarts > 3 in 15 min.
  - **No paid availability tests.**

## R14. Security headers and request hardening (Principle IV)

- **Decision**: A small in-repo middleware sets these headers on all responses:
  - `Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:;
    connect-src 'self' https://login.microsoftonline.com; frame-src 'self' https://login.microsoftonline.com;
    frame-ancestors 'self'; base-uri 'self'; form-action 'self'; object-src 'none'`
  - `Strict-Transport-Security: max-age=31536000; includeSubDomains`
  - `X-Content-Type-Options: nosniff`
  - `Referrer-Policy: strict-origin-when-cross-origin`
  - `Permissions-Policy: camera=(), microphone=(), geolocation=()`

  Other hardening:
  - **API responses** are `Cache-Control: no-store`.
  - **CORS** is closed: same origin only.
  - **Request bodies** must be `application/json` and at most 16 KB.
  - **Ingress** is HTTPS-only (`allowInsecure: false`).
  - **Image scanning**: CI scans the image with **Trivy** and fails on High/Critical findings.
  - **No HTML from data**: the frontend never uses `dangerouslySetInnerHTML` (ESLint rule). This matters
    because tokens live in the browser (R2).

## R15. Testing strategy (Principle I)

- **Decision**:
  - **Backend unit tests** (xUnit): permission handler, role mapping (both roles → Admin, unknown roles
    ignored), client-error validation, runtime config, telemetry exporter selection.
  - **Backend integration tests** (xUnit + `WebApplicationFactory`): the JWT bearer handler is
    reconfigured to trust a **test signing key**, and tests mint real JWTs. This exercises the **actual
    token validation** with wrong audience, wrong issuer, expired tokens, missing scope and bad signatures.
    - Callers covered: anonymous, no-role, User and Admin.
    - Also covered: every endpoint, anonymous static files and `/app-config.json`, security and cache
      headers, and the SPA fallback that excludes `/api` and `/assets`.
    - A test-only endpoint protected by an Admin-only permission proves FR-010 without shipping a fake
      admin endpoint.
  - **Frontend component tests** (Vitest + Testing Library + `vitest-axe`): header, tabs by permission,
    mobile drawer, the German pages, the auth gate, and the API wrapper's handling of token failures and
    401s. MSAL is replaced by a fake `IPublicClientApplication`.
  - **E2E tests** (Playwright + `@axe-core/playwright`) run against the **actual container image**,
    started in CI with `ASPNETCORE_ENVIRONMENT=E2E`.
    - In that environment the server trusts a test signing key, serves
      `/test-auth/token?as=admin|user|norole`, and returns `authMode: "test"` in `/app-config.json`. The
      SPA then uses a small test-auth adapter instead of MSAL.
    - Guards:
      - The test endpoints and key are registered **only** when the environment is `E2E` **and**
        `Testing__EnableTestAuth=true`.
      - Startup **fails** if either is set while `CONTAINER_APP_NAME` is present (running in Container Apps).
      - A unit test asserts that the Production configuration rejects test tokens.
    - Viewports: 360 × 740 and 1280 × 800.
    - Journeys: US1 to US3, plus an axe scan of every screen (SC-008).
  - **Real Entra sign-in** is validated manually against `dev` per [quickstart.md](./quickstart.md),
    because CI cannot hold test-account credentials.
- **Rationale**: Integration tests cover the real JWT validation, not a stand-in. E2E against the real
  image catches problems with configuration and the non-root user.

## R16. API contract and client types

- **Decision**: `Microsoft.AspNetCore.OpenApi` (built into .NET) generates `openapi.json` at build time,
  with the OAuth2 security scheme. The frontend generates `src/api/schema.d.ts` with
  **openapi-typescript** (dev dependency), and CI fails if the committed file is stale.
  [contracts/openapi.yaml](./contracts/openapi.yaml) is the design contract; an integration test compares
  it with the generated document.

## R17. CI/CD (free GitHub plan)

- **Decision**: GitHub Actions.
  - **`ci.yml`** runs on PRs:
    - Build and tests (unit, integration, component).
    - Build the container image, scan it with **Trivy**, and run Playwright E2E against it.
    - ESLint/Prettier, `dotnet format --verify-no-changes`, analyzers with warnings as errors.
    - `npm audit --audit-level=high`, `dotnet list package --vulnerable`.
    - gitleaks, Semgrep.
    - `az bicep lint`/`build`, and `what-if` against dev via OIDC.
  - **`deploy.yml`** runs on `main` only:
    - Build the image once and push it to ACR, tagged with the git SHA, using an OIDC login.
    - Deploy infrastructure, then run `az containerapp update --image …:<sha>` in **dev**.
    - Smoke-test `/health/ready`.
    - Promote the **same image** to **prod**.
    - Rollback = redeploy the previous SHA tag.
  - **Dependabot** for npm, NuGet, Docker base images and GitHub Actions.
