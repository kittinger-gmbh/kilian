# Instructions for Claude

## Never install tooling on the host machine

Do not install or upgrade anything on the user's machine: no `brew install`, `npm install -g`, `pip install`, `dotnet tool install`, `nvm`/`pyenv` setups, SDK installers, or similar. Do not run `npm ci`, `npm install` or `dotnet restore` directly on the host either, since that leaves `node_modules`, `bin/`, `obj/` and NuGet caches behind. If a tool is missing, run it in a container instead.

## Run tools in Podman

Podman is installed (`podman`). Use it for anything that needs Node, Python, .NET, Playwright browsers or other runtimes. Use throwaway containers (`--rm`) and mount the working directory.

Match the versions the repo pins: Node from `.nvmrc` (`docker.io/library/node:24`), .NET SDK from `global.json` (`mcr.microsoft.com/dotnet/sdk:10.0`).

Frontend (keep `node_modules` in a named volume so Linux binaries never land in the checkout):

```bash
podman run --rm -v "$PWD":/work -v kilian-node-modules:/work/frontend/node_modules -w /work/frontend docker.io/library/node:24 sh -c "npm ci && npm test && npm run lint"
```

Backend:

The integration tests need a SQL Server container on the `kilian-net` network and `KILIAN_TEST_SQL` (see [specs/002-vendor-management/quickstart.md](specs/002-vendor-management/quickstart.md#local-sql-server)). Start it once per session, with a password generated into the shell environment (never written to files or logs):

```bash
podman network create kilian-net 2>/dev/null || true
export KILIAN_SQL_PASSWORD="$(openssl rand -base64 24)Aa1!"
podman run -d --name kilian-sql --network kilian-net -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD="$KILIAN_SQL_PASSWORD" -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest
```

Then run the tests in a throwaway .NET container attached to that network:

```bash
podman run --rm --network kilian-net -e KILIAN_TEST_SQL="Server=kilian-sql,1433;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True" -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend
```

On Apple silicon without Rosetta in the Podman VM, the SQL Server image segfaults (exit 139). Locally use the arm64-native `mcr.microsoft.com/azure-sql-edge:latest` instead (`-e ACCEPT_EULA=1`, same `MSSQL_SA_PASSWORD`); CI keeps SQL Server 2022.

Without `KILIAN_TEST_SQL` the integration tests fail. When finished, clean up with `podman rm -f kilian-sql` (and `podman network rm kilian-net` if no longer needed).

EF migrations (the local tool is pinned in `.config/dotnet-tools.json`):

```bash
podman run --rm -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 sh -c "dotnet tool restore && dotnet ef migrations has-pending-model-changes --project backend/src/Kilian.Api"
```

Other rules:

- Python and one-off scripts: `podman run --rm -v "$PWD":/work -w /work docker.io/library/python:3 python ...`.
- Servers: publish ports with `-p` (for example 5173, 5000, 8080) and stop them when done.
- Full image: `podman build -t kilian:local .` (the README says `docker`; use `podman` here).
- Playwright e2e: use the `mcr.microsoft.com/playwright` image matching the version in `frontend/package.json`.
- Use named volumes for caches rather than writing into the repo. Clean up with `podman rm`/`podman volume rm` for anything you created and no longer need.
- If the Podman machine is not running, `podman machine start` is acceptable; anything beyond that, ask first.
- Do not commit build output or caches that a container run created (`bin/`, `obj/`, `dist/`, `node_modules/`); check `git status` afterwards.

### Clean up after every build or test run

The Podman VM has a 30 GB disk, so leftovers pile up quickly. Clean up automatically, without being asked, as part of finishing any task that used Podman:

- Remove every container, network and volume you created for the task and no longer need (`kilian-sql`, `kilian-net`, e2e containers, ad-hoc volumes). Keep only the named caches `kilian-nuget` and `kilian-node-modules`, unless they are the problem.
- Remove the images you built for the task (`kilian:ci`, `kilian:local`) once the e2e run is done, and prune dangling layers and build cache: `podman image prune -f` and `podman builder prune -f`.
- Remove build output the containers wrote into the checkout (`bin/`, `obj/`, `dist/`, `playwright-report/`, `test-results/`) when they are untracked or git-ignored, then check `git status`.
- Delete scratch files and logs you created in the scratchpad or checkout once their results are reported.
- Finish with `podman system df` and report the remaining usage if it exceeds 15 GB. If the disk is nearly full, run `podman system prune -f` (never `--volumes` or `-a` without asking).
- Clean up on failure paths too: do not leave a failed run's containers or volumes behind.

## Model choice for tasks

When `/speckit-tasks` assigns models, or when implementation tasks are delegated to subagents:

- Assign each task the most cost-effective of Haiku and Sonnet. Haiku is the default, including for running the test suites; assign Sonnet only where Haiku is likely to fail and a retry costs more (transactions and locking, race tests, migrations, a new UI pattern, complex state handling).
- Never use Opus.
- If a task fails twice on Haiku (tests stay red, or the result contradicts the design documents), escalate it to Sonnet.
- If a task fails twice on Sonnet, stop work on it and ask the maintainer, with what was tried, which tests fail and the suspected cause. Independent tasks may continue.
- Record every escalation in the PR description.

## Before submitting a PR

All tests must pass locally first, including the Playwright e2e tests: frontend unit tests, lint, typecheck, backend tests and the e2e suite against the locally built image (`podman build -t kilian:ci .`, then the container setup from the CI `image-e2e` job). Run them in Podman as described above. Do not open or update a PR on the hope that CI will sort it out; if a suite cannot run locally, say so explicitly in the PR description.

## Commit messages and PR titles

Follow [Conventional Commits](https://www.conventionalcommits.org/): `type(scope): summary`, for example `feat(pos): camera barcode scan button`. Use `feat`, `fix`, `docs`, `refactor`, `test`, `chore`, `ci` or `perf`; keep the summary lowercase, imperative and without a trailing full stop. This applies to every commit message and to the PR title, which becomes the squash-commit subject.

## Design

UI work (colours, typography, tables, dialogs, feedback, German texts, accessibility) MUST follow the design system, in this order of precedence:

1. `.specify/memory/design-system/kittinger.md`: the company layer (brand, tokens, components, language, accessibility).
2. `.specify/memory/design-system/kilian.md`: the product layer (shell, colour mapping, page patterns, glossary, named exceptions, open gaps).
3. `.specify/memory/design-guidelines.md`: the pattern reference with the implemented detail of every page and component.

The vendor page is the reference implementation.
