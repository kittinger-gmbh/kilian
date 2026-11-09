# Data Model: List Sorting

**Feature**: [spec.md](./spec.md) | **Research**: [research.md](./research.md)

No database change and no migration. The sort is a read-time choice.

## Sort choice (transient, per list)

| Field | Type | Rules |
|---|---|---|
| `sort` | one key of the list, or absent | Article list: `name`, `vendor`, `category`, `sellingPrice`, `stock`. Evaluation: `article`, `vendor`, `factor`, `value`, `stock`, `counted`, `difference`. Absent = default order. |
| `dir` | `asc` \| `desc`, or absent | Meaningful only with `sort`; `sort` without `dir` = `asc`. |

States of a control: *off* (not this column), *asc*, *desc*. Transitions on activation: off → asc; asc → desc; desc → off (default order); activating another column's control leaves the current one and puts the other on asc.

## Sortable columns and comparison rules

| List | Key | Column | Compared by |
|---|---|---|---|
| Articles | `name` | Name | text, case-insensitive, column collation |
| Articles | `vendor` | Lieferant | vendor name, text |
| Articles | `category` | Kategorie | display name "Parent \| Child": parent (or own) name, then child name |
| Articles | `sellingPrice` | VK brutto | number |
| Articles | `stock` | Bestand | total ledger stock, number (no entries = 0) |
| Evaluation | `article` | Artikel | article name, text, German rules |
| Evaluation | `vendor` | Lieferant | vendor name, text, German rules |
| Evaluation | `value` | Wert | unit value, number (basis marker ignored) |
| Evaluation | `stock` | Bestand | number, signed |
| Evaluation | `counted` | Gezählt | number |
| Evaluation | `difference` | Differenz | number, signed |

Tie-break (always appended): the list's default order (articles: name, id; evaluation: vendor, article name, id). Empty values: none of the sortable columns is nullable today; the general rule (last ascending, first descending) is implemented in the comparison helper so a future nullable column behaves as specified.

## Validation codes

`sort` → `invalidValue` (not a key of that list); `dir` → `invalidValue` (not `asc`/`desc`). Field names are the JSON names, like the other criteria.
