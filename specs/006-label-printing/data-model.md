# Data Model: Label Printing

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Research**: [research.md](./research.md)

All tables live in the existing Azure SQL database and are created by one additive EF Core migration,
`AddLabelPrinting`, with an SQL backfill. Conventions are as in 002–005: Guid v7 ids made by the application, UTC
`datetimeoffset`, `tinyint` enums that are appended to but never renumbered, and English names.

The label itself is not stored: it is derived at print time (R4).

---

## ArticleEan (004) changes (`ArticleEans`)

| Column | Type | Rules |
|---|---|---|
| `IsMain` | `bit NOT NULL`, default `0` | At most one per article: filtered unique index `UX_ArticleEans_OneMain (ArticleId) WHERE IsMain = 1`. Exactly one when the article has EANs, enforced by `MainEan.Resolve` on every save (FR-001, FR-002) |
| `AddedOrder` | `bigint NOT NULL`, default `NEXT VALUE FOR ArticleEanOrder` | Strictly increasing in insertion order; never changed after insert. "Earliest added" is the lowest value (FR-004). Index `IX_ArticleEans_ArticleId_AddedOrder (ArticleId, AddedOrder)` |

**Sequence** `ArticleEanOrder`: `bigint`, starting at 1, increment 1, `NO CACHE`, no cycle. A gap after a rolled-back
save is harmless; only the order matters.

### Main EAN rule (`MainEan.Resolve`, research R3)

The inputs are the stored EANs with their main flag and order, the requested EAN list, and the optional requested
`mainEan`. The main EAN after the save is the first that applies:

1. `mainEan` from the request, when it is in the new list.
2. The current main EAN, when it is kept.
3. The kept EAN with the lowest `AddedOrder`.
4. The first new EAN in the order of the request's `eans`. The generated custom EAN (`generateCustomEan`) comes after
   all listed EANs.
5. None, when the new list is empty.

If `mainEan` is given but not in the list, the request is refused with `mainEan: notInList` (400). Nothing is
changed.

New EANs get their `AddedOrder` from the default, in the order of the request's list, with the generated custom EAN
last. EF inserts them one by one in list order, inside the save transaction.

### Migration backfill (FR-005)

This runs inside `AddLabelPrinting` after the columns were added as nullable:

1. **Rank** every existing EAN by the earliest `HistoryEntries` row (`EntityType = 4`, article) of its `ArticleId` whose
   `Changes` holds an element with `field = 'ean'` and `new.ean` equal to the EAN (`OPENJSON`). The order is
   `OccurredAt`, then entry `Id`, then the array index. EANs without such a row rank after all others, by `Ean`.
2. **Number** the rows in rank order with `NEXT VALUE FOR ArticleEanOrder`, so new EANs continue above.
3. **Mark** `IsMain = 1` on the row with the lowest `AddedOrder` per `ArticleId`.
4. Make both columns `NOT NULL` and create both indexes.

A migration integration test seeds legacy rows and history, migrates, and asserts the following:

- every article with EANs has exactly one main EAN;
- it is the earliest added;
- articles without EANs have none (SC-005).

### Response order

`ArticleDetails.eans` lists the main EAN first, then the others by `AddedOrder`. This replaces 004's order (custom
first, then ascending), and the form derives "earliest remaining" from it.

---

## LabelPrintJob (`LabelPrintJobs`): operational, not business data

There is one row per print request. No screen reads it. Rows are deleted 24 h after `CreatedAt` (FR-017, research R9).

| Column | Type | Rules |
|---|---|---|
| `Id` | `uniqueidentifier` PK | The client's `jobId` (idempotency key) |
| `CreatedAt` | `datetimeoffset` | Index `IX_LabelPrintJobs_CreatedAt` for the purge |
| `ActorId` | `nvarchar(64)` | Entra `oid` of the requester. Personal data, retained ≤ 24 h, never exposed |
| `Items` | `nvarchar(max)` | JSON array of the snapshot, in request order: `[{ "articleId": "…", "ean": "4006381333931", "price": 9.90, "count": 3 }]`. At most 500 entries |
| `ItemsHash` | `binary(32)` | SHA-256 of the canonical request items (`articleId`, `count`, in order). Detects a reused `jobId` with other items |
| `ArticleCount` | `int` | Number of entries, 1–500 |
| `LabelCount` | `int` | Sum of `count`, 1–25.000 |
| `Status` | `tinyint` | `LabelPrintStatus`, below |
| `Reason` | `varchar(32) NULL` | Set with `Failed`: `printerOffline`, `printerPaused`, `paperOut`, `printerError` (from the connector), or `notReached` (expired) |
| `FetchedAt` | `datetimeoffset NULL` | Set by the transition to `Fetched` |
| `CompletedAt` | `datetimeoffset NULL` | Set by the transition to `Sent`, `Failed` or `Expired` |

CHECK constraints: `ArticleCount BETWEEN 1 AND 500`, `LabelCount BETWEEN 1 AND 25000`, and `Status BETWEEN 0 AND 4`.

### `LabelPrintStatus` (state transitions)

| Value | Name | Entered by |
|---|---|---|
| 0 | `Pending` | Insert by `POST /api/label-prints` |
| 1 | `Fetched` | Connector `GET /api/label-connector/jobs/{id}`, only from `Pending` |
| 2 | `Sent` | Connector result `sent`, only from `Fetched` |
| 3 | `Failed` | Connector result `failed`, from `Fetched`, or from `Pending` when the connector refused the job by printer status without fetching it |
| 4 | `Expired` | KILIAN's wait, only from `Pending`, 5 s after insert |

```text
Pending ──fetch──▶ Fetched ──result sent──▶ Sent
   │                  └────result failed──▶ Failed
   ├──result failed (printer status, not fetched)──▶ Failed
   └──5 s, not fetched──▶ Expired
```

- Every transition is one conditional `UPDATE … SET Status = @to … WHERE Id = @id AND Status = @from`. If no row is
  affected, the transition is refused: `410` for a fetch, `409` for a result, and the expiry lost to a fetch or a result.
- **Outcome for the user** (R9):
  - `Sent` → `sent`.
  - `Failed` or `Expired` → `failed` with the reason.
  - Still `Fetched` 20 s after the request → `unknown`. The row stays as it is, and a late result is accepted and
    logged.
  - Still `Pending` because the expiry lost to a concurrent fetch → wait for the result as for `Fetched`.
- A **repeated `POST` with the same `jobId`** and the same `ItemsHash` waits on the existing row and returns its
  outcome, or `unknown` once 20 s from the original `CreatedAt` have passed. With another hash it gets
  `409 jobIdReused`.
- **Purge**: before each insert, `DELETE FROM LabelPrintJobs WHERE CreatedAt < @now - 24 h`.

---

## History (`HistoryEntries`, shared) changes

| Entity | Change | Shape |
|---|---|---|
| Article (`EntityType = 4`) | `{ field: "mainEan", old, new }` | `old` and `new` are the normalised EAN as a string, or `null` when the article had or has no EAN. It is written whenever the main EAN differs before and after a save, including when it is set implicitly by adding the first EAN or removing the main EAN (FR-006). It sits in the same entry as the `ean` changes, after them. `Created` with EANs records `{ field: "mainEan", old: null, new: "<ean>" }` |

The article delete (004) records the `ean` removals only, without `mainEan`: the article is gone. Printing writes no
history (FR-017).

---

## Derived: Label (not stored)

| Part | Source | Format |
|---|---|---|
| Barcode | `Items[i].ean` (snapshot of the main EAN) | EAN-13 when 13 digits, EAN-8 when 8 (R4) |
| Digits | same | EAN-13 "4 006381 333931", EAN-8 "9638 5074" |
| Price | `Items[i].price` (snapshot of `Articles.SellingPrice`) | `LabelPrice.Format`: "€ " + `de-DE` `N2` ("€ 9,90", "€ 1.234,50", "€ 9.999,99") |

Rendered as a 1-bit image of the label format `S0929120`: 300 × 300 px (25,4 × 25,4 mm at 300 dpi), 1 mm safe area,
encoded as binary PBM (R4). KILIAN holds no printer settings: placement on the LW450 (`DotTab`, `TopOffsetLines`,
`LabelLines`) is the connector's printer profile ([connector.md](./contracts/connector.md#configuration-appsettingsjson-next-to-kilianlabelconnectorexe)).

## Configuration: `LabelPrintingOptions` (`LabelPrinting:*`)

| Key | Default | Meaning |
|---|---|---|
| `Relay` | `WebPubSub` | `WebPubSub`, `Test` (only together with the E2E test-auth switch; refused at startup otherwise), or `None` (every print answers `failed` / `printerOffline`) |
| `WebPubSubEndpoint` | (none) | `https://<name>.webpubsub.azure.com`. Empty means `None` |
| `Hub` | `labels` | Web PubSub hub |
| `FetchTimeout` | `00:00:05` | Pending → Expired |
| `ResultTimeout` | `00:00:20` | Fetched → `unknown` |

---

## API representations (summary)

Full schemas are in [contracts/openapi.yaml](./contracts/openapi.yaml).

- `ArticleEan`: + `isMain: boolean`.
- `ArticleDetails.eans`: order main first, then by `AddedOrder`.
- `ArticleInput`: + `mainEan: string | null`, optional; normalised like `eans` entries.
- `LineArticle` (005): + `mainEan: string | null`.
- `LookupArticle` (005): + `mainEan: string | null`, the current main EAN, even when the lookup matched another EAN of
  the article.
- `LabelPrintRequest`: `{ jobId: uuid, items: [{ articleId: uuid, count: 1–50 }] (1–500, unique articleId) }`.
- `LabelPrintResult`: `{ outcome: sent | failed | unknown, reason?: printerOffline | printerPaused | paperOut |
  printerError | notReached, articleCount, labelCount }`.
- `LabelPrintRefusal` (404/409): `code`: `articleNotFound` (404), `noEan` (409), `priceTooHigh` (409, selling price above 9.999,99), `jobIdReused` (409); plus
  `articleId` for the article codes.
- Connector: `ConnectorNegotiation` `{ url }`; `LabelJobDocument` `{ format: { widthMm, heightMm, dpi }, labels: [{ copies,
  image (base64 PBM) }] }`, gzip; `ConnectorJobResult` `{ outcome: sent | failed, reason? }`.
- `Permission`: + `labels.print`.
- `HistoryChange.field`: + `mainEan`.

## Validation codes

| Field | Codes |
|---|---|
| `mainEan` (article) | `invalidFormat`, `invalidLength`, `invalidCheckDigit` (as `eans[i]`), `notInList` |
| `jobId` | `required`, `invalidFormat` |
| `items` | `required` (missing or empty), `tooMany` (> 500) |
| `items[i].articleId` | `required`, `invalidFormat`, `duplicateInList` |
| `items[i].count` | `required`, `notWholeNumber`, `outOfRange` (< 1 or > 50) |
| result `outcome` / `reason` | `required`, `invalidValue` |

The frontend maps them to German texts:

- count range: "Bitte geben Sie eine ganze Zahl von 1 bis 50 ein.";
- no EAN: "Für Etiketten wird eine EAN benötigt."

All texts are listed in [contracts/ui-routes.md](./contracts/ui-routes.md).
