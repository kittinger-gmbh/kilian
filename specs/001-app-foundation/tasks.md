---

description: "Task list for Application Foundation (Sign-in, Roles, Navigation Shell)"
---

# Tasks: Application Foundation (Sign-in, Roles, Navigation Shell)

**Input**: Design documents from `/specs/001-app-foundation/`

**Prerequisites**: plan.md, spec.md, research.md, data-model.md, contracts/openapi.yaml, contracts/ui-routes.md, quickstart.md

**Tests**: REQUIRED. Constitution Principle I (Test-First, non-negotiable): in every phase, test tasks come first and MUST be observed to fail before the matching implementation task starts.

**Organization**: Grouped by user story (US1 sign-in P1, US2 shell P2, US3 roles P3) so each can be built and tested on its own.

## Format: `[ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an unfinished task)
- **[Story]**: US1, US2 or US3 (user story phases only)
- **Model**: the model that MUST run the task. **Opus is never used.**
  - **Haiku** (default, cheapest): scaffolding, config, constants, static text, simple presentational code, simple tests whose assertions are fully spelled out in the task, running commands and reporting results.
  - **Sonnet**: anything security-critical (token validation, authorization, MSAL flows, CSP, test-auth fence), multi-file logic, tests that need design (JWT matrix, dialog/focus behaviour, E2E), and Bicep/CI.
  - **Manual**: done by the maintainer in a browser or the Entra portal; no model.
- If a Haiku task fails twice (build or test still red), escalate that single task to Sonnet. Never escalate to Opus.

## Path Conventions

Two source roots built into one image (plan.md): `backend/`, `frontend/`, plus `infra/`, `.github/` and a root `Dockerfile`. Backend tests: `backend/tests/Kilian.Api.UnitTests/` (unit) and `backend/tests/Kilian.Api.IntegrationTests/` (integration). Frontend tests: `frontend/tests/unit/` and `frontend/tests/e2e/`. All German strings live in `frontend/src/i18n/de.ts`; API and data names are English (FR-024, FR-025).

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Empty but buildable projects with lint, test and format tooling in place.

- [X] T001 [P] Create repo-root `.gitignore` (bin/, obj/, node_modules/, `backend/src/Kilian.Api/wwwroot/`, `frontend/dist/`, `*.local`, `appsettings.Development.json` is NOT ignored), `.editorconfig`, `.nvmrc` (Node 24), `global.json` (.NET 10 SDK, `rollForward: latestFeature`) and `.dockerignore` (everything except `backend/`, `frontend/`, `Dockerfile`; exclude `bin`, `obj`, `node_modules`, `specs`, `assets`) — Model: Haiku
- [X] T002 Create `backend/Kilian.slnx`, `backend/Directory.Build.props` (`Nullable=enable`, `TreatWarningsAsErrors=true`, `AnalysisLevel=latest`, `RestorePackagesWithLockFile=true`) and `backend/Directory.Packages.props` (central package management; pin JwtBearer, Microsoft.AspNetCore.OpenApi, Azure.Monitor.OpenTelemetry.AspNetCore, OpenTelemetry.Exporter.OpenTelemetryProtocol, xunit, Microsoft.AspNetCore.Mvc.Testing) — Model: Haiku
- [X] T003 Create `backend/src/Kilian.Api/Kilian.Api.csproj` (net10.0 Web SDK) with a minimal `Program.cs` that builds and runs an empty app and ends with `public partial class Program;` so tests can use `WebApplicationFactory<Program>`; add to the solution; run `dotnet restore` to produce lock files — Model: Haiku
- [X] T004 [P] Create test projects `backend/tests/Kilian.Api.UnitTests/Kilian.Api.UnitTests.csproj` and `backend/tests/Kilian.Api.IntegrationTests/Kilian.Api.IntegrationTests.csproj` (xunit, Mvc.Testing in the integration project, both reference `Kilian.Api`); add to the solution; confirm `dotnet test backend` runs with zero tests — Model: Haiku
- [X] T005 [P] Scaffold `frontend/`: `package.json` (scripts: `dev`, `build`, `test`, `lint`, `e2e`, `api:check`, `brand:check`; deps React 19, react-router 7, `@azure/msal-browser`, `@azure/msal-react`; dev deps Vite, TypeScript 5, `sharp`, `openapi-typescript`), `vite.config.ts` (dev proxy for `/api`, `/app-config.json` and `/test-auth` to `http://localhost:5000`), `tsconfig.json` (`strict: true`), `index.html` (`lang="de"`, mounts `#root`), `src/main.tsx` rendering an empty `<div>`; run `npm install` to create `package-lock.json` — Model: Haiku
- [X] T006 [P] Add `frontend/eslint.config.js` (typescript-eslint, react-hooks, jsx-a11y, and `react/no-danger` set to error so `dangerouslySetInnerHTML` is forbidden) and `frontend/.prettierrc`; make `npm run lint` pass on the scaffold — Model: Haiku
- [X] T007 [P] Add `frontend/vitest.config.ts` (jsdom, setup file, `tests/unit/**/*.test.{ts,tsx}`) and `frontend/tests/unit/setup.ts` (Testing Library cleanup, `vitest-axe` matchers via `expect.extend`); add dev deps vitest, @testing-library/react, @testing-library/user-event, jsdom, vitest-axe — Model: Haiku
- [X] T008 [P] Add `frontend/playwright.config.ts` with two projects (`phone` 360×740 and `desktop` 1280×800), `baseURL` `http://localhost:8080`, tests in `frontend/tests/e2e/`; add dev deps `@playwright/test` and `@axe-core/playwright` — Model: Haiku
- [X] T009 [P] Create `.github/dependabot.yml` for npm (`/frontend`), NuGet (`/backend`), Docker (`/`) and GitHub Actions (`/`), weekly — Model: Haiku

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Hosting, config, headers, telemetry, test-auth fence, container image, and the frontend building blocks every story needs.

**⚠️ CRITICAL**: No user story work can begin until this phase is complete.

### Backend

- [X] T010 Create the integration test harness in `backend/tests/Kilian.Api.IntegrationTests/Support/`: `TestJwt.cs` (generates an RSA test key; mints real signed JWTs with options for `oid`, `name`, `preferred_username`, `roles`, `scp`, `aud`, `iss`, lifetime) and `KilianFactory.cs` (`WebApplicationFactory<Program>` that sets `Auth__TenantId`/`Auth__ClientId` and reconfigures the JWT bearer handler to trust the test key; helper `CreateClientAs(Caller)` where `Caller` is Anonymous, NoRole, User, Admin) — Model: Sonnet
- [X] T011 [P] Write failing integration tests in `backend/tests/Kilian.Api.IntegrationTests/Hosting/HostingTests.cs`: `GET /app-config.json` is anonymous, returns `tenantId`, `clientId`, `apiScope`, `releaseVersion`, `authMode` from env vars and `Cache-Control: no-cache`; `GET /health/live` returns 200; `GET /health/ready` returns 200 when config is valid and 503 when `Auth__ClientId` is missing; every response carries the five security headers from research R14 (CSP exactly as specified there, HSTS, nosniff, Referrer-Policy, Permissions-Policy); `/assets/x.js` missing returns real 404 while `/artikelverwaltung` returns `index.html`; `/api/unknown` never returns `index.html`; `/assets/*` files get `public, max-age=31536000, immutable`, `index.html` gets `no-cache`; `/api/*` responses get `Cache-Control: no-store` — Model: Haiku
- [X] T012 [P] Write failing unit tests in `backend/tests/Kilian.Api.UnitTests/Telemetry/ExporterSelectionTests.cs`: Azure Monitor chosen when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set, OTLP when only `OTEL_EXPORTER_OTLP_ENDPOINT` is set, none otherwise — Model: Haiku
- [X] T013 [P] Write failing tests for the E2E test-auth fence: unit tests in `backend/tests/Kilian.Api.UnitTests/Hosting/TestAuthGuardTests.cs` (guard throws at startup when `Testing__EnableTestAuth=true` and `CONTAINER_APP_NAME` is set; guard throws when only one of the two switches is set inside Container Apps; Production configuration rejects a token signed with the test key) and integration tests in `backend/tests/Kilian.Api.IntegrationTests/Hosting/TestAuthEndpointTests.cs` (`/test-auth/token?as=admin|user|norole` returns a valid token only when environment is `E2E` and `Testing__EnableTestAuth=true`, otherwise 404; `/app-config.json` returns `authMode: "test"` only then) — Model: Sonnet
- [X] T014 Implement `AuthOptions` binding and validation in `backend/src/Kilian.Api/Auth/AuthOptions.cs` (section `Auth`, `TenantId` and `ClientId` required GUIDs, fail-fast message in English for logs) — Model: Haiku
- [X] T015 [P] Implement `backend/src/Kilian.Api/Hosting/AppConfigEndpoint.cs` (`GET /app-config.json`, anonymous, `tenantId`, `clientId`, `apiScope = api://{clientId}/access_as_user`, `releaseVersion` from env `RELEASE_VERSION` default `dev`, `authMode`) — Model: Haiku
- [X] T016 [P] Implement `backend/src/Kilian.Api/Hosting/SecurityHeaders.cs` middleware with the exact header values from research R14 and `Cache-Control: no-store` for `/api/*` — Model: Sonnet
- [X] T017 [P] Implement `backend/src/Kilian.Api/Hosting/StaticAssetCaching.cs` and the SPA fallback (research R10/R12: immutable for `/assets/*`, `no-cache` for `index.html`; fallback to `index.html` excludes `/api/*`, `/assets/*`, `/health/*`, `/test-auth/*`) — Model: Haiku
- [X] T018 [P] Implement telemetry in `backend/src/Kilian.Api/Telemetry/TelemetryExtensions.cs`: OpenTelemetry for ASP.NET Core with exporter selection per R9/R13, structured logging, W3C trace context, log user only by `oid`, never tokens — Model: Sonnet
- [X] T019 [P] Implement the health checks in `backend/src/Kilian.Api/Hosting/HealthEndpoints.cs` (`/health/live` always 200; `/health/ready` checks that `AuthOptions` is valid and the OIDC metadata endpoint is reachable, cached for 60 s; both anonymous) — Model: Sonnet
- [X] T020 Implement the test-auth fence in `backend/src/Kilian.Api/Hosting/TestAuth/`: `TestAuthGuard.cs` (startup failure per T013), `TestAuthEndpoints.cs` (`GET /test-auth/token?as=admin|user|norole`, registered only when `ASPNETCORE_ENVIRONMENT=E2E` **and** `Testing__EnableTestAuth=true`), and a throw-away test signing key generated in memory at startup and trusted only in that mode; `authMode` becomes `test` in that mode — Model: Sonnet
- [X] T021 Compose `backend/src/Kilian.Api/Program.cs`: bind `AuthOptions`, add telemetry, security headers, health, app-config, static files from `wwwroot` with caching and SPA fallback, test-auth fence, `Cache-Control` rules; make T011, T012 and T013 pass (`dotnet test backend`) — Model: Sonnet

### Frontend building blocks

- [X] T022 [P] Create `frontend/src/i18n/de.ts` exporting every German string from the "German texts" table in `contracts/ui-routes.md` (keys exactly as listed, e.g. `nav.start`, `error.notEnabled.body`; placeholders `{name}`/`{traceId}` filled by a tiny `t(key, params?)` helper) — Model: Haiku
- [X] T023 [P] Create `frontend/src/styles/tokens.css` (all tokens from research R11, exact values) and `frontend/src/styles/global.css` (box-sizing, body background `--color-bg`, text `--color-text`, visible 2 px focus ring in `--color-brand`, `prefers-reduced-motion`, no horizontal page overflow) and import both in `main.tsx` — Model: Haiku
- [X] T024 [P] Brand assets: write failing `frontend/tests/unit/brandAssets.test.ts` (files `kilian-logo-345x80.webp` and `kilian-icon-64.webp` exist in `frontend/src/assets/brand/`, dimensions exactly 345×80 and 64×64, combined size < 50 KB); then create `frontend/scripts/build-brand-assets.mjs` (sharp, reads `assets/logo/kilian-logo.png` and `kilian-icon.png`, writes WebP), run it, commit the output, and wire `npm run brand:check` — Model: Haiku
- [X] T025 [P] Write failing test `frontend/tests/unit/appConfig.test.ts` and implement `frontend/src/config/appConfig.ts` (fetch `/app-config.json` once, validate the five fields, throw a typed error that the UI maps to `error.unexpected.*` if invalid) — Model: Haiku

### Container image

- [X] T026 Create the multi-stage root `Dockerfile` (node 24 builds the SPA → `dotnet/sdk:10.0` publishes the API and copies the SPA build into `wwwroot` → `mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled`, non-root, port 8080, `ASPNETCORE_URLS=http://+:8080`, `RELEASE_VERSION` build arg); verify `docker build -t kilian:local .` and `docker run` serves `/health/live` — Model: Sonnet

**Checkpoint**: Foundation ready — user stories can start.

---

## Phase 3: User Story 1 - Sign in before using kilian (Priority: P1) 🎯 MVP

**Goal**: Nobody sees application content or data without signing in; sign-in lands on the requested section (or Start); sign-out and expired sessions lead back to sign-in.

**Independent Test**: With the built image in `E2E` mode (or against real Entra per quickstart steps 1, 4, 5): open `/artikelverwaltung` signed out → only "Wird geladen …" then sign-in; signed in → lands on the requested path; `curl /api/me` without a token → 401; "Abmelden" → sign-in required again.

### Tests for User Story 1 ⚠️ write first, watch them fail

- [X] T027 [P] [US1] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Auth/TokenValidationTests.cs` against `GET /api/me`: no token → 401 `application/problem+json`; expired, wrong audience, wrong issuer, missing `access_as_user` in `scp`, tampered signature, `alg: none` → each 401 with no user data in the body; valid token → 200 with `id` (from `oid`) and `displayName` (from `name`, falling back to `preferred_username` when `name` is empty) — Model: Sonnet
- [X] T028 [P] [US1] Integration test `backend/tests/Kilian.Api.IntegrationTests/Auth/DenyByDefaultTests.cs`: an anonymous call to an undefined `/api/does-not-exist` and to a test-only route registered without explicit authorization both return 401 (fallback policy requires an authenticated user); `/app-config.json`, `/health/*` and static files stay anonymous (SC-001, FR-002) — Model: Sonnet
- [X] T029 [P] [US1] Component tests `frontend/tests/unit/AuthGate.test.tsx` with a fake `IPublicClientApplication`: before sign-in only `loading` text ("Wird geladen …") is rendered and no children; no account → `loginRedirect` called with `state` carrying the requested path; after redirect a local path (`/artikelverwaltung`) is restored but `https://evil.example/` and `//evil.example` are ignored and `/start` is used (FR-004); `handleRedirectPromise` rejecting renders `error.unexpected.title` and an `auth.signInAgain` button that calls `loginRedirect` again — Model: Sonnet
- [X] T030 [P] [US1] Unit tests `frontend/tests/unit/apiClient.test.ts` for the fetch wrapper: sends `Authorization: Bearer <token>` from `acquireTokenSilent` and a valid W3C `traceparent`; HTTP 401 shows `session.expired` then calls `loginRedirect`; `InteractionRequiredAuthError` does the same; `fetch` rejecting maps to the `error.network` page state; ProblemDetails `traceId` is exposed for `error.unexpected.body` — Model: Sonnet
- [X] T031 [P] [US1] Component test `frontend/tests/unit/UserMenu.test.tsx`: shows `user.signedInAs` with the display name, button labelled `user.menu`, "Abmelden" (`auth.signOut`) calls `logoutRedirect` — Model: Haiku
- [X] T032 [P] [US1] Playwright journey `frontend/tests/e2e/us1-signin.spec.ts` (runs in E2E mode with the test-auth adapter at both viewports): signed out → only "Wird geladen …" and no section text; sign in as `admin` via `/test-auth/token`, deep link `/artikelverwaltung` lands there; `fetch('/api/me')` without token returns 401; "Abmelden" returns to the signed-out state; expiring the token mid-session shows `session.expired` and re-authenticates — Model: Sonnet

### Implementation for User Story 1

- [X] T033 [US1] Implement JWT bearer validation in `backend/src/Kilian.Api/Auth/AuthExtensions.cs` (authority `https://login.microsoftonline.com/{TenantId}/v2.0`, audience `{ClientId}`, issuer/lifetime validation, required scope `access_as_user` as authorization requirement, ProblemDetails 401, cached signing keys) and a **fallback authorization policy** that requires an authenticated user (deny by default, FR-002); register in `Program.cs` — Model: Sonnet
- [X] T034 [US1] Implement `backend/src/Kilian.Api/Auth/CurrentUser.cs` (record `Id`, `DisplayName`; built from `oid`, `name` falling back to `preferred_username`; `Role`/`Permissions` are added in US3) and `backend/src/Kilian.Api/Users/MeEndpoints.cs` (`GET /api/me`, operationId `getCurrentUser`, requires a valid token only); make T027 and T028 pass — Model: Sonnet
- [X] T035 [P] [US1] Implement `frontend/src/auth/msal.ts` (`PublicClientApplication` from `/app-config.json`: single-tenant authority, `redirectUri` = origin, `cacheLocation: "sessionStorage"`, scope `apiScope`, redirect flow only, no popups) — Model: Sonnet
- [X] T036 [P] [US1] Implement `frontend/src/auth/testAuth.ts`: adapter with the same interface as the MSAL client, used only when `authMode === "test"`; fetches `/test-auth/token?as=…` (role chosen via `?as=` query or `sessionStorage`), supports `loginRedirect`, `logoutRedirect` and `acquireTokenSilent` equivalents — Model: Sonnet
- [X] T037 [US1] Implement `frontend/src/auth/AuthGate.tsx` and `useAccessToken.ts` per the "SPA start-up" section of `contracts/ui-routes.md`: render only `loading` until `handleRedirectPromise()` completes, `loginRedirect` with local-path `state`, restore only local paths, German error page on Entra error; make T029 pass — Model: Sonnet
- [X] T038 [US1] Implement `frontend/src/api/client.ts` (bearer token, `traceparent`, 401/`InteractionRequiredAuthError` → `session.expired` → `loginRedirect`, network failure → `error.network`); make T030 pass — Model: Sonnet
- [X] T039 [P] [US1] Implement `frontend/src/pages/ErrorFallback.tsx` (variants `network` with `error.retry` button, `unexpected` with Fehler-ID, `signInFailed` with `auth.signInAgain`; headings and body from `de.ts`, an `<h1>` and `role="alert"`) — Model: Haiku
- [X] T040 [P] [US1] Implement `frontend/src/shell/UserMenu.tsx` (+ `UserMenu.module.css`): button `user.menu`, shows `user.signedInAs`, "Abmelden" calls `logoutRedirect`; make T031 pass — Model: Haiku
- [X] T041 [US1] Implement `frontend/src/session/SessionProvider.tsx` and `useSession.ts`: loads `GET /api/me` after sign-in, exposes `user`, refreshes when the window regains focus after more than 15 minutes (research R3), shows `ErrorFallback` on failure — Model: Sonnet
- [X] T042 [US1] Wire the SPA: `frontend/src/main.tsx` (load config → `MsalProvider` or test adapter → `AuthGate` → `SessionProvider` → router), `frontend/src/App.tsx`, `frontend/src/routes.tsx` with `/` → `/start` and a **temporary** frame (UserMenu + `<Outlet/>`) and a plain `frontend/src/sections/start/StartPage.tsx`; this frame is replaced by `AppShell` in US2 — Model: Sonnet
- [X] T043 [US1] Generate the API contract: configure `Microsoft.AspNetCore.OpenApi` build-time document generation to emit `backend/src/Kilian.Api/openapi.json` (OAuth2 scheme per `contracts/openapi.yaml`), create `frontend/src/api/schema.d.ts` with `openapi-typescript`, and add `npm run api:check` (fails when the committed file is stale) — Model: Sonnet
- [X] T044 [US1] Build the image, start it with `ASPNETCORE_ENVIRONMENT=E2E` and `Testing__EnableTestAuth=true`, and run `npm run e2e --prefix frontend -- us1-signin`; fix failures — Model: Sonnet

**Checkpoint**: US1 works alone — MVP. Stop and validate quickstart steps 1, 4, 5.

---

## Phase 4: User Story 2 - Navigate the application shell on desktop and mobile (Priority: P2)

**Goal**: Header with logo, tabs and user menu, plus a left sidebar per section (empty), usable from 360 px to desktop, all German, WCAG 2.1 AA.

**Independent Test**: As Admin at 1280 px and 360 px: switch Start / Artikelverwaltung / Admin, check the active tab, the empty sidebar (panel on phone), back/forward/reload, no horizontal scroll, all text German, axe finds zero violations.

### Tests for User Story 2 ⚠️ write first, watch them fail

- [X] T045 [P] [US2] Component test `frontend/tests/unit/MainNav.test.tsx`: `<nav aria-label="Hauptmenü">` contains links Start, Artikelverwaltung, Admin in that order with paths `/start`, `/artikelverwaltung`, `/admin`; the link for the current route has `aria-current="page"` and others do not — Model: Haiku
- [X] T046 [P] [US2] Component test `frontend/tests/unit/Logo.test.tsx`: renders the full logo image (alt "kilian", 40 px high) at ≥ 768 px and the icon (32×32) below 768 px using `<picture>`/media query; when the image fires `error`, the text "kilian" is shown inside a box of the same fixed size — Model: Haiku
- [X] T047 [P] [US2] Component test `frontend/tests/unit/Sidebar.test.tsx`: on desktop an `aside` with `aria-label="Aktionen"` is present and empty; on phone the sidebar button (label `sidebar.open`, `aria-expanded=false`) opens a modal `<dialog>` (button then `aria-expanded=true`, close button labelled `sidebar.close`), Esc closes it and returns focus to the opening button; focus is trapped while open — Model: Sonnet
- [X] T048 [P] [US2] Component test `frontend/tests/unit/AppShell.test.tsx` (memory router): header contains logo, nav and user menu; `/` redirects to `/start`; Start shows `start.welcome` with the display name (FR-022); each route sets `document.title` to "{Section} – kilian"; unknown path renders `error.notFound.title` with a link `error.backToStart` to `/start`; no network request is made on tab switch (SC-004) — Model: Haiku
- [X] T049 [P] [US2] Accessibility tests `frontend/tests/unit/a11y.test.tsx` running `vitest-axe` on the shell at both widths, the NotFound page and ErrorFallback variants; expect zero violations — Model: Haiku
- [X] T050 [P] [US2] Playwright journey `frontend/tests/e2e/us2-shell.spec.ts` at 1280×800 and 360×740 as admin: tabs and active state, sidebar visible (desktop) vs. panel via button (phone, closes with Esc), `document.documentElement.scrollWidth <= clientWidth` on every section, back/forward/reload keep the section, all visible text matches the German list in `de.ts`, `@axe-core/playwright` finds zero violations on each screen (SC-005, SC-008) — Model: Sonnet

### Implementation for User Story 2

- [X] T051 [P] [US2] Implement `frontend/src/shell/Logo.tsx` (+ css): uses the derived WebP files from `frontend/src/assets/brand/`, fixed-size box so a failed load does not shift layout, text fallback "kilian"; make T046 pass — Model: Haiku
- [X] T052 [P] [US2] Implement `frontend/src/shell/MainNav.tsx` (+ css): links via React Router `NavLink`, active link rust underline/marker (`--color-brand`), tab strip scrolls sideways only when it does not fit; shows all three sections for now (permission filtering arrives in US3); make T045 pass — Model: Haiku
- [X] T053 [US2] Implement `frontend/src/shell/Sidebar.tsx` (+ css): desktop fixed-width `aside aria-label="Aktionen"` on `--color-surface-sidebar` with a 1 px `--color-border`; phone: button with `aria-expanded` and native modal `<dialog>` panel from the left, closed by Esc or the close button, focus returned; button hidden when the section has no actions (empty); make T047 pass — Model: Sonnet
- [X] T054 [US2] Implement `frontend/src/shell/Header.tsx` and `frontend/src/shell/AppShell.tsx` (+ css): layout per "Shell layout" in `contracts/ui-routes.md` (≥ 768 px two-area layout; < 768 px one-row header: icon · sidebar button · nav · user menu), off-white header with dark-brown text, `<main>` landmark with a skip link; reuse `UserMenu` from T040 — Model: Sonnet
- [X] T055 [P] [US2] Implement the section pages `frontend/src/sections/start/StartPage.tsx` (replace the US1 plain page with the greeting `start.welcome` using `useSession().user.displayName`), `frontend/src/sections/articles/ArticlesPage.tsx` and `frontend/src/sections/admin/AdminPage.tsx` (each an `<h1>` with the section name and an empty sidebar slot) — Model: Haiku
- [X] T056 [P] [US2] Implement `frontend/src/pages/NotFound.tsx` (`error.notFound.*`, link `error.backToStart` to `/start`) — Model: Haiku
- [X] T057 [US2] Update `frontend/src/routes.tsx`: replace the temporary frame from T042 with `AppShell`, add routes `/start`, `/artikelverwaltung`, `/admin`, catch-all NotFound, per-route `document.title`; make T048 and T049 pass — Model: Sonnet
- [X] T058 [US2] Rebuild the image and run `npm run e2e --prefix frontend -- us2-shell`; fix failures — Model: Sonnet

**Checkpoint**: US1 and US2 both work independently.

---

## Phase 5: User Story 3 - Role-based access with Admin and User (Priority: P3)

**Goal**: Exactly two roles; Admin has every permission, User only the explicit grant list (today `sections.start.view`); enforced by the API on every request and mirrored in the UI; accounts without a role see "Konto nicht freigeschaltet".

**Independent Test**: Admin sees all tabs; User sees only Start and gets "Kein Zugriff" on `/admin` and `/artikelverwaltung`; no-role account sees only "Konto nicht freigeschaltet"; a User calling an admin-only API function gets 403.

### Tests for User Story 3 ⚠️ write first, watch them fail

- [X] T059 [P] [US3] Unit tests `backend/tests/Kilian.Api.UnitTests/Auth/PermissionTests.cs` for `has(user, p) = user.role == Admin || (user.role == User && p ∈ UserGrants)`: Admin has all three permissions and a permission not in any list; User has only `sections.start.view`; role `null` has none; plus `RoleResolverTests`: both roles in `roles` → `Admin` and a warning logged, unknown role values ignored, empty/absent `roles` → `null` — Model: Haiku
- [X] T060 [P] [US3] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Auth/RoleAuthorizationTests.cs`: `/api/me` returns `role`+`permissions` per caller (NoRole → 200, `role: null`, `permissions: []`; User → `["sections.start.view"]`; Admin → all three); a test-only endpoint registered in the test factory with `RequireAuthorization(Permissions.AdminView)` returns 403 ProblemDetails for User and NoRole and 200 for Admin (FR-010, SC-002); any other `/api/*` route returns 403 for NoRole; role removed from a new token takes effect on the next request with that token — Model: Sonnet
- [X] T061 [P] [US3] Component tests `frontend/tests/unit/permissions.test.tsx`: `hasPermission` mirrors the server rule using `user.permissions`; `MainNav` shows only Start for a User and all three for an Admin (FR-011); direct navigation to `/admin` or `/artikelverwaltung` as User renders `error.forbidden.title`/`body` inside the shell, not Admin content; `role: null` renders only `error.notEnabled.title`/`body` with no tabs and no section routes reachable (FR-015) — Model: Sonnet
- [X] T062 [P] [US3] Playwright journey `frontend/tests/e2e/us3-roles.spec.ts` using `?as=admin|user|norole` at both viewports: tab visibility per role, "Kein Zugriff" for User on `/admin`, "Konto nicht freigeschaltet" for no-role, unknown path "Seite nicht gefunden", axe scan on the three error pages, and a direct `fetch('/api/me')`-style call showing the role from the token — Model: Sonnet

### Implementation for User Story 3

- [X] T063 [P] [US3] Create `backend/src/Kilian.Api/Auth/Roles.cs` (constants `Admin`, `User`), `Permissions.cs` (constants `sections.start.view`, `sections.articles.view`, `sections.admin.view`; `UserGrants = { sections.start.view }`) and `RoleResolver.cs` per `data-model.md` ("Exactly one role; Admin wins and a warning is logged if both are present; unknown values are ignored") — Model: Haiku
- [X] T064 [US3] Implement `backend/src/Kilian.Api/Auth/PermissionAuthorizationHandler.cs` and permission policy registration; make the `/api` route group require "authenticated **and** has a role" by default with `GET /api/me` as the only exception (research R4); make T059 pass — Model: Sonnet
- [X] T065 [US3] Extend `CurrentUser` with `Role` (`"Admin"|"User"|null`) and `Permissions`, update `MeEndpoints.cs` to return them, and regenerate `openapi.json` and `frontend/src/api/schema.d.ts`; make T060 pass — Model: Sonnet
- [X] T066 [P] [US3] Implement `frontend/src/session/hasPermission.ts` and extend `useSession` with `hasPermission(p)` — Model: Haiku
- [X] T067 [P] [US3] Implement `frontend/src/pages/Forbidden.tsx` (`error.forbidden.*`) and `frontend/src/pages/AccountNotEnabled.tsx` (`error.notEnabled.*`, with `auth.signOut`) — Model: Haiku
- [X] T068 [US3] Add permission guards: filter tabs in `MainNav.tsx` by `Section.requiredPermission` (table in `data-model.md`), wrap section routes in `routes.tsx` with a guard that renders `Forbidden` when the permission is missing, and render only `AccountNotEnabled` (no shell navigation) when `user.role === null`; make T061 pass — Model: Sonnet
- [X] T069 [US3] Rebuild the image and run `npm run e2e --prefix frontend` (all journeys); fix failures — Model: Sonnet

**Checkpoint**: All three user stories independently functional.

---

## Phase 6: Telemetry from the Browser (cross-cutting, Principle III)

**Purpose**: `POST /api/client-errors` and frontend error capture. Needs the role model from US3.

- [X] T070 [P] Write failing integration tests `backend/tests/Kilian.Api.IntegrationTests/Telemetry/ClientErrorEndpointTests.cs`: valid report → 202 and the user `id` is logged; anonymous → 401; no-role → 403; non-JSON content type → 415; body over 16 KB → rejected; 21st report within a minute from one user → 429; validation per `data-model.md`, each → 400 ProblemDetails: `message` required, "1–1000 chars"; `stack` "≤ 8000 chars"; `route` required, "local path, ≤ 300 chars" (must start with `/`, `//` and absolute URLs rejected); `releaseVersion` required, "≤ 64 chars"; `traceId` "32 lowercase hex chars if present"; `occurredAt` required ISO-8601 — Model: Sonnet
- [X] T071 Implement `backend/src/Kilian.Api/Telemetry/ClientErrorEndpoints.cs` and `ClientErrorReport.cs` (validation exactly as in T070, 16 KB limit, JSON-only, built-in rate limiter 20 per user per minute keyed by `oid`, 202 on success, log structured with `oid`, route, releaseVersion, traceId — no tokens); make T070 pass; regenerate `openapi.json` and `schema.d.ts` — Model: Sonnet
- [X] T072 [P] Write failing tests `frontend/tests/unit/clientErrors.test.ts`: `window.onerror`, `unhandledrejection` and the React error boundary each send one report with route, `releaseVersion` (from app-config), `traceId`, truncated `message` (≤ 1000) and `stack` (≤ 8000); nothing is sent before sign-in; sending failures never throw — Model: Haiku
- [X] T073 Implement `frontend/src/telemetry/clientErrors.ts` and an error boundary in `frontend/src/shell/ErrorBoundary.tsx` that renders `ErrorFallback` (variant `unexpected` with the Fehler-ID); make T072 pass — Model: Haiku
- [X] T074 [P] Add an integration test `backend/tests/Kilian.Api.IntegrationTests/Contract/OpenApiContractTests.cs` comparing the generated `openapi.json` with `specs/001-app-foundation/contracts/openapi.yaml` (paths, operationIds, status codes, schema fields) and fix any drift — Model: Sonnet

---

## Phase 7: Infrastructure & Delivery (cross-cutting)

**Purpose**: Everything provisioned as code (Principle V, constitution workflow gates). Cost target ≈ €5–6/month.

- [X] T075 [P] Create `infra/shared.bicep` (Azure Container Registry **Basic**, admin user disabled) — Model: Sonnet
- [X] T076 [P] Create `infra/identity.bicep` using the Microsoft Graph Bicep extension (research R8): single-tenant app registration `kilian-{env}`, SPA redirect URIs (`https://<host>/`, `http://localhost:5173/`, `http://localhost:8080/`), scope `access_as_user` pre-authorised for itself, app roles `Admin` ("Administrator") and `User` ("Benutzer") with exactly those values, `requestedAccessTokenVersion: 2`; add the idempotent `az ad app` fallback script `infra/identity-fallback.sh` — Model: Sonnet
- [X] T077 Create `infra/main.bicep` and `infra/modules/` (Container Apps consumption environment and app: min replicas 0, max 2, 0.25 vCPU / 0.5 GiB, HTTPS-only ingress with `allowInsecure: false`, liveness `/health/live` and readiness `/health/ready` probes, env vars `Auth__TenantId`, `Auth__ClientId`, `RELEASE_VERSION`, `APPLICATIONINSIGHTS_CONNECTION_STRING`; user-assigned identity with `AcrPull`; workspace-based Application Insights; Log Analytics daily cap 0.5 GB with console logs not duplicated; prod alerts: HTTP 5xx > 5 in 5 min, client-error reports > 20 in 15 min, container restarts > 3 in 15 min; budget €10 with alerts at 50/80/100 %) — Model: Sonnet
- [X] T078 [P] Create `infra/env/dev.bicepparam` and `infra/env/prod.bicepparam` (non-secret IDs as parameters, prod custom-domain parameter, all cost-relevant settings explicit) — Model: Haiku
- [X] T079 [P] Create `.github/workflows/ci.yml` for pull requests (research R17): `dotnet test backend`, `npm test`, lint and `dotnet format --verify-no-changes`, `api:check`, `brand:check`, `npm audit --audit-level=high`, `dotnet list package --vulnerable`, gitleaks, Semgrep, `az bicep lint/build`, image build + **Trivy** (`--severity HIGH,CRITICAL --exit-code 1`) + Playwright E2E against the image in `E2E` mode — Model: Sonnet
- [X] T080 Create `.github/workflows/deploy.yml` for `main` only: OIDC Azure login (no stored secrets), build image once tagged with the git SHA, push to ACR, deploy infra, `az containerapp update` in dev, smoke-test `/health/ready`, then promote the same image to prod; rollback = redeploy the previous SHA tag — Model: Sonnet

---

## Phase 8: Polish & Verification

- [X] T081 [P] Write `README.md` at the repo root (what kilian is, how to run locally, link to `specs/001-app-foundation/quickstart.md`, German-UI/English-API convention) — Model: Haiku
- [X] T082 Run the full automated check table from `quickstart.md` ("Automated checks") and report every failure with its output; do not fix in this task — Model: Haiku
- [X] T083 Review all user-facing strings against `contracts/ui-routes.md` and grep `frontend/src` for hard-coded English text outside `de.ts` and for `dangerouslySetInnerHTML` (SC-006); report findings and fix trivial ones — Model: Haiku
- [X] T084 Security pass: confirm no secrets in the repo or image layers, verify the E2E test-auth fence cannot activate in Container Apps config (`infra/main.bicep` sets neither switch), confirm the CSP in a running container matches research R14 — Model: Sonnet
- [ ] T085 Manual validation (maintainer): deploy identity config, assign the test accounts' roles and run steps 1–16 of "Manual validation against real Entra ID" in `quickstart.md` against `dev`; for step 16 time the cold start in prod and decide on min replicas — Model: Manual
- [ ] T086 Manual after-deploy checks (maintainer): `/health/ready`, `/app-config.json`, trace-id correlation in Application Insights, budgets at 50/80/100 % — Model: Manual

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (1)** → **Foundational (2)** → **US1 (3)** → **US2 (4)** → **US3 (5)** → **Telemetry (6)** → **Polish (8)**.
- **Infrastructure (7)** depends only on Foundational (T026 Dockerfile) and can run in parallel with Phases 3–6; CI (T079) needs the test suites of the stories it runs.
- US2 builds on the US1 session and routing wiring (T041, T042); US3 builds on the US2 shell (T052, T057). US2/US3 stay independently testable through the E2E journeys.

### Within Each Phase

- Tests first, confirmed failing, then implementation, then the "run E2E" task.
- Backend: `Program.cs` edits (T021, T033) are sequential — never run two tasks that edit `Program.cs` at the same time.
- Regenerate `openapi.json` and `schema.d.ts` whenever an endpoint changes (T043, T065, T071).

### Parallel Opportunities

- Setup: T004–T009 after T003 (T005–T009 only need T001).
- Foundational: T011/T012/T013 (tests) together; then T015–T019 together; T022–T025 (frontend) can run beside all backend work.
- US1: T027–T032 together; T035/T036/T039/T040 together.
- US2: T045–T050 together; T051/T052/T055/T056 together.
- US3: T059–T062 together; T063/T066/T067 together.
- Phase 7: T075, T076, T078, T079 together.

### Parallel Example: User Story 1 tests

```text
Task: "T027 TokenValidationTests.cs"   (Sonnet)
Task: "T028 DenyByDefaultTests.cs"     (Sonnet)
Task: "T029 AuthGate.test.tsx"         (Sonnet)
Task: "T030 apiClient.test.ts"         (Sonnet)
Task: "T031 UserMenu.test.tsx"         (Haiku)
```

---

## Implementation Strategy

### MVP First (US1 only)

1. Phase 1 Setup → Phase 2 Foundational → Phase 3 US1.
2. **Stop and validate**: E2E `us1-signin` and quickstart steps 1, 4, 5. Nothing is visible without sign-in, and the API refuses anonymous calls.

### Incremental Delivery

1. Foundation + US1 → sign-in works (MVP).
2. + US2 → real shell, responsive, accessible.
3. + US3 → roles enforced in API and UI.
4. + Phase 6 → browser errors reach telemetry.
5. + Phase 7 → deployable to Azure dev/prod; validate manually (T085, T086).

### Cost note on model use

39 of 86 tasks run on Haiku (scaffolding, constants, static pages, simple tests, running checks); 45 are security- or design-sensitive and need Sonnet; 2 are manual. Opus is never used. If a Haiku task fails twice, rerun that one task on Sonnet.

## Notes

- [P] = different files, no dependencies on unfinished tasks.
- Commit after each task or logical group, on `feat/app-foundation`; changes land through a pull request (constitution).
- Never add a secret, token or e-mail address to code, config, logs or fixtures (Principle IV).
