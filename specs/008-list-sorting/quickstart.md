# Quickstart: validating List Sorting

**Feature**: [spec.md](./spec.md) | **Contracts**: [query-parameters.md](./contracts/query-parameters.md), [ui-routes.md](./contracts/ui-routes.md)

All commands run in Podman as described in `CLAUDE.md` (no tooling on the host).

## Automated

```bash
podman run --rm -v "$PWD":/work -v kilian-node-modules:/work/frontend/node_modules -w /work/frontend docker.io/library/node:24 sh -c "npm ci && npm test && npm run lint"
```

Backend (start SQL Server first, see `CLAUDE.md`):

```bash
podman run --rm --network kilian-net -e KILIAN_TEST_SQL="Server=kilian-sql,1433;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True" -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend
```

Then the Playwright e2e suite against `podman build -t kilian:ci .` (CI job `image-e2e`). Expected: all green, including the new
`articles-us7-sort.spec.ts` and `inventory-us8-sort.spec.ts`.

## Manual scenarios

1. **Article list, price** (US1-1..3): seed 120 articles with different prices. Open `/artikel`, press the button beside "VK brutto":
   first row of page 1 is the cheapest of all 120; press again: the most expensive; press again: back to name order, address without
   `sort`/`dir`.
2. **Replace and keep filters** (US1-4, 5): sort by Lieferant, then by Kategorie; only Kategorie shows an active state. Set a vendor
   filter, change the sort: filter and count line unchanged, page 1.
3. **Address round trip** (US1-6): sort descending by Bestand on page 3 with a filter; reload, and open the address in a new tab:
   identical view.
4. **Phone** (US1-7): at 360 px width open the stacked filters; every button sits right of its field, none wraps below it.
5. **Evaluation** (US2): in a run with counts, sort Differenz ascending: most negative first. Switch to "Nur Fehlende anzeigen":
   sort stays. Sort Artikel with "Ärmel", "Zebra", "Anker": order Anker, Ärmel, Zebra.
6. **Not touched**: movement list, admin lists, run list, advanced search look and behave as before.
7. **Invalid input**: `GET /api/articles?sort=nope` → 400 with field `sort`; `/artikel?sort=nope` shows the default order without an error.
8. **Performance** (SC-003): with 10,000 articles and a ledger, re-sorting by Bestand returns in under 1 s (p95 over 20 requests).
