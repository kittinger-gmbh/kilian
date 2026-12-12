# Quickstart: validating the cleanup

All commands run in Podman as described in `/CLAUDE.md`; nothing is installed on the host.

1. Frontend: unit tests, lint and typecheck in the `node:24` container with the `kilian-node-modules` volume.
2. Backend: start the SQL container on `kilian-net`, run `dotnet test backend` in the .NET 10 SDK container.
3. Migrations: `dotnet ef migrations has-pending-model-changes --project backend/src/Kilian.Api` reports no changes.
4. API contract: `git diff --exit-code backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts` show no change after the backend tests.
5. Duplication gates (each returns 0 outside the helper):
   - `grep -rn "HistoryEntries.Add" backend/src/Kilian.Api --include=*.cs | grep -v HistoryWriter`
   - `grep -rn "CreateExecutionStrategy" backend/src/Kilian.Api --include=*.cs | grep -v TransactionExtensions`
6. Image e2e: `podman build -t kilian:ci .`, then the CI `image-e2e` setup and Playwright.
7. Clean up containers, networks and volumes created; check `git status` for `bin/`, `obj/`, `node_modules/`.
