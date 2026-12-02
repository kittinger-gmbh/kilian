# Quickstart: Day closing review

Run in Podman as described in the repository's CLAUDE.md.

1. Frontend: `npm ci && npm test && npm run lint && npx tsc --noEmit` (node:24 container, `kilian-node-modules` volume).
2. Backend: `dotnet test backend` with the SQL container (`OverviewEndpointTests` covers `group`).
3. E2E (`pos-us2-closing`, `pos-us3-overview`): build `kilian:ci`, run the image-e2e setup.
4. Manual: seed two sales, a card payment, a deposit and a withdrawal; open "Tagesabschluss": four collapsed sections with counts;
   "Tag abschließen" → "Nach Stückelung": dialog, first field focused, Tab skips −/+, Enter advances; `/kassa/{id}/uebersicht` redirects.
