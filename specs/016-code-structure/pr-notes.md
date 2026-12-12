# Code-structure cleanup (016): audit notes (T044)

Audit only, no source files changed. Branch base: `016-code-structure` (ed49010).

## Gates

Quickstart step 5 duplication gates. Both must return 0 outside the helper.

| Gate | Excluded helper | Hits | Result |
|---|---|---|---|
| `grep -rn "HistoryEntries.Add" backend/src/Kilian.Api --include=*.cs \| grep -v HistoryWriter` | `HistoryWriter` | 6 | FAIL |
| `grep -rn "CreateExecutionStrategy" backend/src/Kilian.Api --include=*.cs \| grep -v TransactionExtensions` | `TransactionExtensions` | 6 | FAIL |

All 12 hits are in `backend/src/Kilian.Api/Printers/PrinterService.cs`:
- `HistoryEntries.Add` at lines 74, 161, 258, 335, 341, 395.
- `CreateExecutionStrategy` at lines 52, 108, 202, 309, 369, 437.

Not re-run in this audit (no test or build containers started): quickstart steps 1 to 4 and 6.

## SC-003 and SC-004

| Criterion | Target | Measured | Status |
|---|---|---|---|
| SC-003: history-entry creation outside `HistoryWriter` | 0 | 6 | Not met (all in PrinterService.cs) |
| SC-003: transaction envelopes outside `TransactionExtensions` | 0 | 6 | Not met (all in PrinterService.cs) |
| SC-004: files above 700 lines (endpoint, mapping, text) | none except documented exceptions | 0 | Met |

Spec baseline for SC-003 was about 58 history and 44 envelope occurrences. The remaining 6 and 6 are the Printer service's own writes, which the T029 split left in place.

### Remaining `IResult` / `Results.` in non-endpoint files

Scope: `backend/src/Kilian.Api`, files not named `*Endpoints*.cs` and not under `Hosting/`. All 29 hits were checked and are real HTTP result usages.

| File | Hits |
|---|---|
| `Labels/LabelPrintService.cs` | 7 |
| `Articles/ArticleMovements.cs` | 4 |
| `Pos/PosRefusal.cs` | 3 |
| `Printers/PrinterCommandService.cs` | 3 |
| `Auth/AuthExtensions.cs` | 2 |
| `CardTerminals/CardTerminalRefusal.cs` | 2 |
| `Categories/CategoryService.cs` | 2 |
| `Inventory/InventoryRunService.cs` | 2 |
| `Pos/CardPaymentResponse.cs` | 2 |
| `Printers/PrinterConnectorAuth.cs` | 2 |
| **Total** | **29** |

## Files above 700 lines

Scope: `.cs`, `.ts`, `.tsx` under `backend/src` and `frontend/src`. Excludes `Migrations/` and `frontend/src/api/schema.d.ts`.

| File | Lines |
|---|---|
| none above 700 | |

Largest files, for reference:

| File | Lines | Note |
|---|---|---|
| `backend/src/Kilian.Api/Pos/CardPaymentService.cs` | 671 | Exception (below) |
| `frontend/src/api/client.ts` | 609 | Generated-style client, not split |
| `frontend/src/sections/stock/MovementEditor.tsx` | 599 | Form not on `useFormState` (below) |
| `backend/src/Kilian.Api/Registers/RegisterEndpoints.cs` | 596 | Exception (below) |
| `backend/src/Kilian.Api/CardTerminals/CardTerminalEndpoints.cs` | 593 | Exception (below) |

## Exceptions

Recorded on this branch. Items marked "from brief" come from the audit request and are not written in a spec file; they were not re-verified against the code in this audit.

| Area | Exception | Source |
|---|---|---|
| Hand-written handlers, not `ResourceUpdatePipeline` | MovementReasons | from brief |
| Hand-written handlers, not `ResourceUpdatePipeline` | StockLocation set-active and delete | from brief |
| Hand-written handlers, not `ResourceUpdatePipeline` | ProceedsAccount set-active | from brief |
| Hand-written handlers, not `ResourceUpdatePipeline` | Category update and status | from brief |
| Hand-written handlers, not `ResourceUpdatePipeline` | CardTerminals | from brief; tasks.md T017 says erase and card handling stay as is |
| Hand-written handlers, not `ResourceUpdatePipeline` | Printers | from brief |
| Hand-written handlers, not `ResourceUpdatePipeline` | Customers | from brief; tasks.md T017 says erase and card handling stay as is |
| Hand-written handlers, not `ResourceUpdatePipeline` | DiscountLevel delete and set-default | from brief |
| Forms not on `useFormState` | ArticleForm | from brief |
| Forms not on `useFormState` | MovementEditor | from brief |
| Unsplit file | `Registers/RegisterEndpoints.cs` (596 lines) | from brief; plan.md says split only if above 600 |
| Partly split file | `CardTerminals/CardTerminalEndpoints.cs` (593 lines): SumUp calls mixed with HTTP | from brief |
| Large non-endpoint file | `Pos/CardPaymentService.cs` (671 lines) | from brief |
| Lint warning (pre-existing) | `sections/admin/proceedsAccounts/ProceedsAccountFormDialog.tsx:384` (`useEffect` on `[mode]`) | from brief; eslint not re-run in this audit |
| Duplication gate (not in brief) | `Printers/PrinterService.cs`: 6 history adds and 6 execution-strategy envelopes | this audit; blocks SC-003 |
