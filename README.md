# kilian

A stock-keeping web application for a small business focused on gifts and decoration. It is responsive and works in the browser on desktop and mobile.

Sign-in is required for the frontend and the API. Sign-in goes through the business's Microsoft Entra ID (Microsoft 365) tenant, and there are two roles, **Admin** and **User**.

The application is a single container: an ASP.NET Core API (.NET 10) serves the built React SPA (React 19, TypeScript, Vite) from one origin.

## Conventions

- **UI in German, API and data in English.** All visible text is German (`frontend/src/i18n/de.ts`). API routes, JSON fields and database terms are English.
- Specs, plan and tasks live in `specs/`. The current feature is [specs/001-app-foundation](specs/001-app-foundation/spec.md).

## Run locally

Prerequisites: .NET SDK (see `global.json`), Node.js LTS (see `.nvmrc`), Docker or Podman, and access to the Entra ID tenant to sign in. The one-time identity setup is in [quickstart.md](specs/001-app-foundation/quickstart.md#one-time-setup).

1. Install the frontend dependencies: `npm ci --prefix frontend`
2. Set `Auth__TenantId` and `Auth__ClientId` in `backend/src/Kilian.Api/appsettings.Development.json`, or as environment variables. These are IDs, not secrets.

Then either:

**Hot reload**

- Backend: `dotnet run --project backend/src/Kilian.Api` (http://localhost:5000)
- Frontend: `npm run dev --prefix frontend` (http://localhost:5173, proxies `/api` and `/app-config.json` to the backend)

**The container image**

- Build: `docker build -t kilian:local .`
- Run: `docker run -p 8080:8080 -e Auth__TenantId=… -e Auth__ClientId=… kilian:local`
- Open http://localhost:8080

## Checks

| Command | What it checks |
|---|---|
| `dotnet test backend` | Backend unit and integration tests |
| `npm test --prefix frontend` | Frontend component tests and accessibility checks |
| `npm run lint --prefix frontend` | ESLint and Prettier |
| `dotnet format backend --verify-no-changes` | C# formatting |
| `npm run api:check --prefix frontend` | Generated API types match `openapi.json` |
| `npm run brand:check --prefix frontend` | Logo asset size limits |
| `scripts/test-next-version.sh` | Version computation (`scripts/next-version.sh`) |
| `npm run e2e --prefix frontend` | Playwright end-to-end tests (run after `docker build -t kilian:ci .`) |

The full list, with the image scan and the infrastructure build, is in [quickstart.md](specs/001-app-foundation/quickstart.md#automated-checks-the-same-as-ci). The manual validation against real Entra ID is in the same file.

## Repository layout

- `backend/` - ASP.NET Core API and tests
- `frontend/` - React SPA and tests
- `infra/` - Azure infrastructure as Bicep, plus the identity fallback script
- `specs/` - feature specifications, plans and tasks
- `Dockerfile` - the single image that serves the API and the SPA

## Deploying

- Merging to `main` builds one image (tagged with the git SHA and the version) and deploys it to **dev** (`deploy.yml`).
- **Prod is never deployed automatically.** Run the manual workflow **Promote to prod** (`promote-prod.yml`) from `main` with the version (`vX.Y.Z`) or SHA of an image that has already passed in dev. It refuses a build without a successful dev deployment (including the `/health/ready` smoke test). The same workflow is the prod rollback: promote an older version or SHA. Rolling back dev works the same way: run `deploy.yml` manually with the `image_tag` input.
- If the GitHub plan is upgraded, additionally add required reviewers to the `prod` environment.

## Versioning and releases

The single source of the version is the git tag `vX.Y.Z` (`package.json` stays at `0.0.0`). Frontend, backend and API contract share it.

- Every build on `main` gets the next version, computed by `scripts/next-version.sh` from the Conventional Commit subjects since the last tag: `type!:` or a `BREAKING CHANGE:` footer bumps **major**, `feat` bumps **minor**, everything else (including dependency bumps) bumps **patch**. Because PRs are squash-merged, **the PR title must follow Conventional Commits**: it becomes the commit subject.
- `deploy.yml` builds the image with that version, pushes `kilian:<sha>` and `kilian:<X.Y.Z>`, then pushes the annotated tag `vX.Y.Z` on the built commit.
- PR builds are not tagged. Their version is `<next>-pr.<PR>.<run>+<short sha>`, and the `+<short sha>` points to the commit.
- The version is visible in the UI: bottom-right on desktop, at the bottom of the burger menu on the phone, and on error and status pages.
- From a reported version to the code: `git fetch --tags && git checkout vX.Y.Z`.
