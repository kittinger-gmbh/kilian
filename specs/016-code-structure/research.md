# Research: Code-structure cleanup

- **HistoryWriter**: Decision: a static helper `HistoryWriter.Add(db, entityType, entityId, action, userId, changes)` that serialises and adds the entry. Rationale: all 69 sites build the same object. Alternatives: DbContext SaveChanges interceptor (rejected: hides the diff logic, changes behaviour with batching).
- **InTransactionAsync**: Decision: extension on `KilianDbContext` taking `Func<CancellationToken, Task<T>>`; wraps execution strategy, `ChangeTracker.Clear()`, transaction, commit. Rationale: 53 identical envelopes. Alternative: MediatR-style behaviours (rejected, new dependency). Locks and their order stay in the callback.
- **Update pipeline (B3)**: Decision: a generic pipeline parameterised per feature by load, read-and-validate, diff, uniqueness check and apply delegates, returning the existing ProblemDetails responses. Reference: `Vendors/VendorEndpoints.cs`. Features with lock chains migrate last and may supply a lock step.
- **Domain results (B4)**: Decision: sealed result records with a refusal code; endpoints map them to the same `IResult`. `PosRefusal` already exists for Pos and is reused.
- **Endpoint split (B5)**: Decision: Endpoints / Service / Queries per feature, following Pos and Stock. Threshold about 700 lines.
- **OpenAPI split (B6)**: Decision: partial static classes by concern in `Hosting/OpenApi/`, same registration order. Check: `openapi.json` unchanged.
- **EF configurations (B7)**: Decision: one `IEntityTypeConfiguration<T>` per feature, applied via `ApplyConfigurationsFromAssembly`. Check: model snapshot and `has-pending-model-changes` clean.
- **Frontend shared code (F1)**: Decision: move to `frontend/src/lib/` (utilities) and `frontend/src/components/` (Pagination, decimal confirm); generic `ResourceResult` with `refused` kind carrying a code; sections map codes to German texts.
- **Admin resource hook (F2)**: Decision: generalise `useNamedItems` into `useAdminResource<TDto, TInput>` plus `AdminListPage`/`AdminDetailsPage` blocks; no data-fetching library.
- **Form hook (F3)**: Decision: `useFormState` for values, touched, validation and submit; pilot Vendor dialog.
- **Routes (F5)**: Decision: one typed route registry (path, element, permission, nav entry, admin tile) consumed by `routes.tsx`, `shell/sections.ts` and `AdminPage.tsx`; a `permitted()` wrapper replaces the 46 `RequirePermission` repeats. Texts: per-section files under `i18n/de/` merged into the same typed `de`.
