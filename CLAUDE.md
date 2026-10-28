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

```bash
podman run --rm -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend
```

Other rules:

- Python and one-off scripts: `podman run --rm -v "$PWD":/work -w /work docker.io/library/python:3 python ...`.
- Servers: publish ports with `-p` (for example 5173, 5000, 8080) and stop them when done.
- Full image: `podman build -t kilian:local .` (the README says `docker`; use `podman` here).
- Playwright e2e: use the `mcr.microsoft.com/playwright` image matching the version in `frontend/package.json`.
- Use named volumes for caches rather than writing into the repo. Clean up with `podman rm`/`podman volume rm` for anything you created and no longer need.
- If the Podman machine is not running, `podman machine start` is acceptable; anything beyond that, ask first.
- Do not commit build output or caches that a container run created (`bin/`, `obj/`, `dist/`, `node_modules/`); check `git status` afterwards.
