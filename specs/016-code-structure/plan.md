# Implementation Plan: Code-structure cleanup

**Branch**: `016-code-structure` | **Date**: 2026-12-12 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `/specs/016-code-structure/spec.md`

## Summary

Behaviour-neutral refactor of backend (`backend/src/Kilian.Api`) and frontend (`frontend/src`): shared helpers for history entries, transactions and the ETag update pipeline; HTTP-free domain classes; split oversized endpoint, OpenAPI, DbContext, page and text files; shared frontend utilities, generic admin resource hook and page blocks, one route/nav/tile source. Pilot each helper on one feature (Vendors), then migrate the rest by copying the pilot. The existing suites are the safety net; each new helper gets unit tests first.

## Technical Context

**Language/Version**: C# on .NET 10 (ASP.NET Core minimal APIs, EF Core); TypeScript strict, React 19, Vite (Node 24)

**Primary Dependencies**: none added (constitution Principle II); no TanStack Query

**Storage**: SQL Server via EF Core; schema unchanged, no migration

**Testing**: xUnit unit + integration (`backend/tests`), Vitest, ESLint, `tsc`, Playwright e2e against the built image

**Target Platform**: Azure-hosted single container image (backend serves frontend)

**Project Type**: web application (backend + frontend)

**Performance Goals**: unchanged

**Constraints**: OpenAPI document (`backend/src/Kilian.Api/openapi.json`) byte-identical; `dotnet ef migrations has-pending-model-changes` clean; all German texts, routes and permissions unchanged; lock order in transactions unchanged; `Hosting/TestAuth` fakes stay in the production assembly (image e2e needs them)

**Scale/Scope**: about 69 history-entry sites in 18 files, 53 execution-strategy sites in 20 files, 17 domain/endpoint files mentioning `IResult` in Pos/Stock/Inventory, 46 `<RequirePermission>` wrappers in `routes.tsx`

## Verified counts on this branch (main incl. Customers, DiscountLevels, day closing)

| Item | Review figure | Found | Notes |
|---|---|---|---|
| `HistoryEntries.Add` | ~58 / ~15 files | 69 / 18 files | Customers, DiscountLevels, CustomerEraser, DayClosing add sites |
| `CreateExecutionStrategy` | ~44 | 53 / 20 files | also `Data/RowLocks.cs`, `CustomerEraser`, `DayClosingEndpoints`, `CashMovementEndpoints`; RowLocks is checked first, may be kept as is |
| `OpenApiExtensions.cs` | ~1785 | 1981 lines | |
| Endpoint files > 700 lines | 8 | StockMovement 1163, Article 1159, InventoryRun 1063, Customer 971, Printer 934, InventoryEntry 846, Category 810 | Register 694 and CardTerminal 681 are below the limit: only split if the shared pipeline leaves them above 600; `SaleRecorder.cs` 846 is domain code and is split in B4 |
| Frontend large files | | de.ts 2179, MovementEditorPage 1127, ArticleFormPage 922, DayClosingPage 882, SalePage 880, RegisterFormDialog 691, MovementLines 680, CategoryFormDialog 677, ProceedsAccountFormDialog 662, PaymentStep 651, InventoryCapturePage 611, CustomerFormPage 608 | DayClosingPage, PaymentStep, CustomerFormPage added to F4 as optional follow-ups |
| Admin hooks | ~8 | useVendors, useTaxRates, useRegisters, useCategories, useProceedsAccounts, usePrintersAdmin, useCardTerminals, useDiscountLevels (+ useNamedItems already generic) | |

## Constitution Check

- I Test-First: every new helper (HistoryWriter, InTransactionAsync, update pipeline, resource hook, form hook, route registry, text merge) gets a failing unit test first; C# test and implementation share one task. Refactored code is covered by the existing suites. PASS.
- II Simplicity: helpers replace existing duplicates and are only introduced where at least three call sites exist. No new dependency, project or layer beyond Service/Queries files per feature (the pattern Pos and Stock already use). PASS.
- III Observability, IV Security (deny-by-default permissions per endpoint unchanged), V Cost: untouched. PASS.
- Concurrency (ETag / If-Match, 412/428): preserved by the shared pipeline; integration tests cover it. PASS.
- UI Design Guidelines: rendered UI unchanged; building blocks follow `.specify/memory/design-system/kittinger.md`, `kilian.md`, `design-guidelines.md`; vendor page is the pilot. PASS.
- Workflow: PR from this branch; all suites incl. image e2e run locally in Podman first (CLAUDE.md).

Re-check after design: no violations. Complexity Tracking: none.

## Project Structure

### Documentation

```text
specs/016-code-structure/
├── spec.md, plan.md, research.md, data-model.md, quickstart.md, tasks.md
└── checklists/requirements.md
```

No `contracts/`: the external contract must not change; it is guarded by the byte-identical OpenAPI check.

### Source code (target layout)

```text
backend/src/Kilian.Api/
├── Data/            HistoryWriter.cs, TransactionExtensions.cs (InTransactionAsync), Configurations/ (shared)
├── Hosting/         OpenApi/ (split of OpenApiExtensions.cs), ResourceUpdatePipeline.cs
├── <Feature>/       <Feature>Endpoints.cs, <Feature>Service.cs, <Feature>Queries.cs, <Feature>Configuration.cs
backend/tests/Kilian.Api.UnitTests/   HistoryWriterTests, TransactionExtensionsTests, ResourceUpdatePipelineTests
frontend/src/
├── shared/ (or lib/)   formatEuro, formatQuantity, ean, Pagination, useDecimalConfirm
├── api/                useResourceApi.ts (generic ResourceResult), useAdminResource.ts
├── components/         AdminListPage, AdminDetailsPage, useFormState
├── app/                appRoutes.ts (routes + nav + admin tiles source), routes.tsx consumes it
└── i18n/               de.ts (merge) + de/<section>.ts
```

## Decisions and migration order

Details in [research.md](research.md); per-item targets in [data-model.md](data-model.md); runnable checks in [quickstart.md](quickstart.md).

Four waves, each ends with a verification task and a commit checkpoint:

1. Helpers without cross-dependencies: B1 HistoryWriter, B2 InTransactionAsync, B6 OpenAPI split, F1 shared utilities and generic ResourceResult, F5 i18n split.
2. Pilots and migrations: B3 pipeline, B4 domain results, F2 admin resource hook, F3 form hook.
3. Structural splits: B5 endpoint/service/queries, B7 EF configurations, F4 page splits, F5 routes registry.
4. Docs (S2), full suite including the image e2e, PR preparation.

Order inside a wave is by file ownership so parallel tasks never touch the same file. Histories in specs 001-015 stay unchanged because behaviour and routes do not change; only the living docs (`design-guidelines.md`, `design-system/kilian.md`, `README.md`, `CLAUDE.md` if relevant) are updated, where names or paths change.

## Risks

- OpenAPI drift from moved metadata: guarded by comparing `openapi.json` after every backend wave (the integration test that regenerates it).
- Lock-order change in B2/B3/B5: locks stay inside the callback; Sonnet tasks for Categories, ProceedsAccounts, Registers, Stock and Inventory.
- Snapshot drift in B7: `has-pending-model-changes` after each feature.
- Wave size and quota: waves are planned so a Haiku task is a copy of an established pilot.

## Complexity Tracking

None.
