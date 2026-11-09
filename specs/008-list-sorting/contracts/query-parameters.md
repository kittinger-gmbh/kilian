# API Contract: List Sorting

**Feature**: [spec.md](../spec.md) | **UI**: [ui-routes.md](./ui-routes.md)

Two optional query parameters on two existing operations. Nothing else changes: no new path, schema or permission.

The contract test merges `specs/*/contracts/openapi.yaml` and replaces a path as a whole when a later feature repeats it, so this
feature has no `openapi.yaml` of its own. The parameters are written into the contracts that own the operations, marked "Amended by 008":

| Operation | Contract | Parameters added |
|---|---|---|
| `listArticles` (`GET /api/articles`) | [004 openapi.yaml](../../004-article-management/contracts/openapi.yaml) | `sort`: `name`, `vendor`, `category`, `sellingPrice`, `stock`; `dir`: `asc` (default), `desc` |
| `getInventoryEvaluation` (`GET /api/inventory-runs/{id}/evaluation`) | [007 openapi.yaml](../../007-inventur/contracts/openapi.yaml) | `sort`: `article`, `vendor`, `factor`, `value`, `stock`, `counted`, `difference`; `dir`: `asc` (default), `desc` |

- Absent `sort` = the list's default order (articles: name, id; evaluation: vendor, article name, id). `dir` without `sort` is ignored; `sort` without `dir` is ascending.
- Ties fall back to the default order, then the id.
- Invalid values: 400 validation problem with the field errors `sort` / `invalidValue` and `dir` / `invalidValue`.
- Same permissions as before (`articles.view`, `inventory.view`).
