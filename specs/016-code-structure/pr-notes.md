# PR draft: refactor: code-structure cleanup without behaviour change

## Summary

Fixes the duplication and separation-of-concerns findings from the code review, without splitting Kilian into modules and without behaviour change. The API contract (`openapi.json`, `schema.d.ts`) is byte-identical to `main`, and there is no migration.

- **Wave 1, shared helpers:** `HistoryWriter` for all history entries; `InTransactionAsync` for all transaction envelopes, with explicit rollbacks on refusal paths; OpenAPI setup split into `Hosting/OpenApi/*`; i18n split into `i18n/de/*`; shared formatters in `frontend/src/lib`; generic refusal result in `useResourceApi`.
- **Wave 2, update and admin patterns:** `ResourceUpdatePipeline` for simple update, set-active and delete handlers; `DomainRefusal` instead of `IResult` in domain code; `useAdminResource`, `AdminListPage` and `AdminDetailsPage` for admin pages; `useFormState`, `useDialogShell` and `useEditLoader` for form dialogs.
- **Wave 3, structure:** large endpoint files split into Endpoints (routing, HTTP mapping, OpenAPI metadata), Service (rules and transactions) and Queries (read models) for Printers, Stock movements, Inventory, Articles, Customers, Categories and Card terminals. `SaleRecorder` split into recording, validation and cancellation. EF mappings moved from `KilianDbContext` (795 → 114 lines) to one `IEntityTypeConfiguration` per entity in its feature folder. Nine large pages split into hooks and sub-components. One route registry (`app/appRoutes.tsx`) drives routes, navigation and admin tiles.
- **Wave 4:** design docs updated for moved paths and new shared components.

## Results

| Criterion | Target | Measured | Status |
|---|---|---|---|
| SC-003: history entries created outside `HistoryWriter` | 0 | 0 (baseline about 58) | Met |
| SC-003: transaction envelopes outside `TransactionExtensions` | 0 | 0 (baseline about 44) | Met |
| SC-004: files above 700 lines | none except exceptions | 0 | Met |

Largest remaining files: `Pos/CardPaymentService.cs` 671, `api/client.ts` 609, `stock/MovementEditor.tsx` 599, `Registers/RegisterEndpoints.cs` 596, `CardTerminals/CardTerminalEndpoints.cs` 593. `api/schema.d.ts` is generated and excluded.

29 `IResult`/`Results.` usages remain outside endpoint files. They are HTTP-facing helpers (label printing, connector auth, card payment responses, auth setup), not domain code.

## Tests (all run locally in Podman)

| Suite | Result |
|---|---|
| Frontend unit (vitest) | 214 files, 2495 passed |
| Lint, prettier, typecheck, `api:check` | clean (one pre-existing eslint warning, see exceptions) |
| Backend build `-warnaserror`, `dotnet format` | clean |
| Backend unit | 1284 passed |
| Backend integration | 2295 passed, 6 skipped (Key Vault PIN store), 0 failed |
| Import / LabelConnector | 295 passed / 160 passed, 1 skipped |
| EF `has-pending-model-changes` | no changes |
| API contract | `openapi.json` and `schema.d.ts` identical to `main` |
| Image e2e (Playwright on `kilian:ci`, phone, desktop, camera) | 352 passed, 4 skipped; 9 failures passed on re-run (loading/timing), 2 `us2-shell` failures came from a non-SHA build version and pass with a SHA |

Not run locally: the CI printer-state and retention jobs and the Trivy scan. The e2e run used the tree before the final Printers fix (7039b67), which is backend-only and covered by the backend suites above.

## Model use and escalations

Haiku and Sonnet only, as per CLAUDE.md. No task failed twice, so there were no escalations. Rework without escalation:

- T024 (admin list pages, Sonnet): sent back once for three behaviour differences (loading title, focus after "gone", unknown 409 on registers); fixed with tests.
- T029 (Printers split, Sonnet): the first split was built from pre-Wave-1 code and lost the `HistoryWriter`/`InTransactionAsync` usage. Found by the T044 audit and restored by a second Sonnet agent (7039b67).
- T031 (Inventory split, Sonnet) and T029: sent back once to move the remaining transactions into the services and use `DomainRefusal`.

## Exceptions

| Area | Exception | Reason |
|---|---|---|
| Hand-written handlers, not `ResourceUpdatePipeline` | MovementReasons; StockLocation set-active and delete; ProceedsAccount set-active; Category update and status; CardTerminals; Printers; Customers; DiscountLevel delete and set-default | Extra rules (cascades, defaults, SumUp calls, erase) that would make the pipeline more complex than the handler |
| Forms not on `useFormState` | ArticleForm, MovementEditor | "Done" result, EAN conflict handling and reset-after-save, or dialogs on `ConfirmDialog` |
| Unsplit file | `Registers/RegisterEndpoints.cs` (596 lines) | Below the 600-line split threshold |
| Partly split file | `CardTerminals/CardTerminalEndpoints.cs` (593 lines) | SumUp calls are interleaved with HTTP handling and have no transactions |
| Large non-endpoint file | `Pos/CardPaymentService.cs` (671 lines) | Below 700; payment state machine kept in one place |
| Pre-existing lint warning | `ProceedsAccountFormDialog.tsx:384` (`react-hooks/exhaustive-deps`) | Present before this branch; CI lint has no `--max-warnings` |

## Follow-ups (out of scope)

- Printer and card-terminal dialogs lack a focus trap and Escape handling.
- `fisc` (feature 011) needs to merge this branch after it lands on `main`.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
