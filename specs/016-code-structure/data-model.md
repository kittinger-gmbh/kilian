# Data Model

No entity, table, column or index changes. `has-pending-model-changes` must report none and no migration is added.

## Refactor targets (code structure only)

| Item | From | To |
|---|---|---|
| B1 | 69 inline `HistoryEntries.Add` | `Data/HistoryWriter.cs` only |
| B2 | 53 `CreateExecutionStrategy` | `Data/TransactionExtensions.cs` only (RowLocks decided in task) |
| B3 | per-feature update/set-active/delete | `Hosting/ResourceUpdatePipeline.cs` |
| B4 | `IResult` in domain classes | result records, mapped in endpoints |
| B5 | 7 endpoint files > 700 lines | Endpoints + Service + Queries |
| B6 | `Hosting/OpenApiExtensions.cs` 1981 | `Hosting/OpenApi/*.cs` |
| B7 | `Data/KilianDbContext.cs` mappings | one configuration per feature |
