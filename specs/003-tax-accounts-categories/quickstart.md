# Quickstart & Validation: Tax Rates, Proceeds Accounts and Categories

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

How to check that the feature works. Setup (Podman network, local SQL Server container, test auth) is
exactly as in [002's quickstart](../002-vendor-management/quickstart.md#local-sql-server); per `CLAUDE.md`
every tool runs in a container. No Azure change is needed: the migration runs at startup.

## Automated checks

| Command (see 002's quickstart for the full invocations) | Covers |
|---|---|
| `dotnet test backend` in the SDK container with `KILIAN_TEST_SQL` | Unit tests (validation, history builders, display name, cascade planning); integration tests for all 20 operations: 401/403 matrix (User may only read), CRUD, error codes, `notChangeable`, 405 on `PUT /api/tax-rates/{id}`, 428/412/404, `inUse`, `reactivationBlocked`, cascades, family ETags, race tests, history per action; OpenAPI contract (001 + 002 + 003 merged); vendor tests still green after the helper move and the switch to the shared history table |
| `npm ci && npm test && npm run lint && npm run api:check` in the Node container | Shared components, the three pages and details pages, tree building, collapse/expand, cascade texts, number/percentage parsing, axe |
| `dotnet ef migrations has-pending-model-changes` in the SDK container | Migration matches the model |
| E2E: image + SQL Server on `kilian-net`, Playwright container | `master-data-us1…us5` at 360 and 1280 px with axe and overflow check |

## Manual validation scenarios

As Admin unless stated. Each maps to the spec.

1. **Tax rates (US1)**: Admin → "Steuersätze": empty message. Add "20" and "7.5" → "20 %", "7,5 %", sorted
   highest first. Add "20,00" → "Diesen Steuersatz gibt es bereits." Try "-1", "101", "7,555", "abc" →
   field messages. No edit action on rows or details page. Deactivate "7,5 %" → hidden until "Deaktivierte
   anzeigen"; delete it.
2. **Accounts (US2)**: with no active rate, "Erlöskonten" shows the hint and link. With 20 % active, add
   4020 "Erlöse 20 %" → listed. Try 3999, 5000, 400, 40200, "4 020" → number message; 4020 again →
   duplicate; name " erlöse 20 % " → duplicate. Edit: only the name is editable. Deactivate 20 % on its
   page, then deactivate and try to reactivate 4020 → refused with a link to "20 %".
3. **Categories (US3)**: add "Weihnachten" (4020), "Unterkategorie hinzufügen" → account preselected; add
   "Kerzen", "Kugeln"; add "Geschenkpapier". "Kerzen" has no "Unterkategorie hinzufügen"; "Weihnachten"
   shows "Nicht für Artikel wählbar". Collapse "Weihnachten" → "2 Unterkategorien ausgeblendet"; "Alle
   einklappen" / "Alle ausklappen"; search "kerzen" while collapsed → shown with its parent. Rename
   "Weihnachten" to "Advent" → details title of Kerzen becomes "Advent | Kerzen". Delete "Advent" → refused
   with the count.
4. **Cascades (US4, SC-003)**: deactivate "Weihnachten" with three active subcategories → confirmation
   names all three; four deactivated, status bar "4 Kategorien deaktiviert." Reactivate "Kerzen" →
   confirmation names "Weihnachten"; both active, others stay deactivated. "Unterkategorie hinzufügen" on a
   deactivated parent is disabled with the hint.
5. **Stale confirmation (SC-003, constitution)**: open the categories list in two browsers; in the second,
   add a subcategory to "Weihnachten"; in the first, deactivate "Weihnachten" → "changed in the meantime"
   warning, list refreshed, nothing changed. Then the confirmation names the new subcategory too.
6. **Details and back (US5, SC-006)**: from "Weihnachten | Kerzen" follow the account, then the tax rate;
   "Zurück" twice returns to "Weihnachten | Kerzen". Open a details URL in a new tab → "Zurück" leads to
   the list. Delete an item in another tab and reload its page → "existiert nicht mehr".
7. **API directly (SC-002, SC-005)**: with an Admin token `PUT /api/proceeds-accounts/{id}` with
   `{"name":"X","taxRateId":"…"}` → 400 `taxRateId: notChangeable`; `PUT /api/tax-rates/{id}` → 405;
   `POST /api/categories` with a subcategory as `parentId` → 409 `parentId: notTopLevel`;
   `DELETE /api/tax-rates/{id}` of a used rate → 409 `inUse` + `count`. With a User token: all three
   `GET` lists and `GET /{id}` → 200 (categories with `displayName`, stamps without `by`); every write and
   history request → 403. Without a token → 401.
8. **History (SC-004)**: on each details page the history lists one entry per action, newest first; the
   cascaded entries of step 4 show "Ausgelöst durch: Weihnachten"; refused actions added nothing. A
   vendor's history still shows its create, change, deactivate and reactivate entries as before (now
   stored in the shared `HistoryEntries` table).
9. **Phone (FR-042)**: at 360 px all three lists, the tree with indentation and toggles, the dialogs and
   the details pages have no horizontal scrolling; all actions reachable.
10. **Performance (SC-007)**: seed 50 rates, 200 accounts, 500 categories through the API (a loop of `POST`
    requests against the local app); each list opens and filters/collapses in under a second.
