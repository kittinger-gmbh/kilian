# Data Model: Vendor Management (Lieferanten)

**Feature**: [spec.md](./spec.md) | **Research**: [research.md](./research.md)

kilian's first persistent data, stored in Azure SQL Database / SQL Server (research R1). Names are
English (FR-021). Identity data (`CurrentUser`, roles) is unchanged from
[001's data model](../001-app-foundation/data-model.md); this feature adds two permissions.

## Vendor (table `Vendors`)

| Field | DB type | API (JSON) | Rules |
|---|---|---|---|
| `Id` | `uniqueidentifier`, PK | `id` (string, GUID) | Assigned by the server (`Guid.CreateVersion7()`), never changes, never reused (FR-004). Not shown in the UI. |
| `Name` | `nvarchar(100)`, collation `Latin1_General_100_CI_AS`, **unique index** | `name` | Trimmed before validation and storage. Required, 1–100 characters after trimming (FR-005). No control characters (`\u0000`–`\u001F`, `\u007F`). Unique across all vendors ignoring capitalisation, accent-sensitive (FR-006, R5). |
| `CalculationFactor` | `decimal(3,2)` | `calculationFactor` (number) | Required. `1.00 ≤ value ≤ 9.99`, at most two decimal places (FR-007, R6). |
| `IsActive` | `bit` | `isActive` (boolean) | `true` for new vendors (FR-008). Only the UI turns it into "Aktiv" / "Deaktiviert". |
| `RowVersion` | `rowversion`, concurrency token | `etag` (list items) / `ETag` header | Changes on every update. Formatted as a quoted 16-hex-digit strong ETag, e.g. `"00000000000007D1"` (R4). |

**Indexes**: PK on `Id`; unique on `Name` (also serves the alphabetical sort, FR-018).

**Validation error codes** (returned per field, mapped to German in the UI, R9):

| Field | Code | When |
|---|---|---|
| `name` | `required` | missing, empty, or only white space |
| `name` | `tooLong` | more than 100 characters after trimming |
| `name` | `invalidCharacters` | contains a control character |
| `name` | `duplicate` | another vendor has the same name ignoring capitalisation (HTTP 409) |
| `calculationFactor` | `required` | missing or not a number |
| `calculationFactor` | `outOfRange` | below 1.00 or above 9.99 |
| `calculationFactor` | `tooManyDecimals` | more than two decimal places |
| `isActive` | `required` | missing or not a boolean (`PUT …/active` only) |

Invalid input saves nothing (FR-013). All errors for a request are returned together.

### State transitions

```text
                POST /api/vendors
                       │
                       ▼
   ┌──────────►  isActive = true  ── PUT …/active {false} ──►  isActive = false  ◄──┐
   │                 │   ▲                                          │   │           │
   │  PUT /{id}      │   └────────── PUT …/active {true} ───────────┘   │  PUT /{id}│
   └─────────────────┘              (reactivate)                        └───────────┘
       (name/factor; isActive unchanged)            (name/factor; stays deactivated, US3-5)

   either state ── DELETE /{id} (no articles) ──► deleted (row removed; history kept)
```

- Setting `isActive` to the value it already has is a no-op: 200, unchanged ETag, no history entry.
- A `PUT /{id}` with the same name and factor is a no-op: 200, unchanged ETag, no history entry.
- Deletion is permanent; the name becomes free again, the id is never reused (FR-012a).
- **Future (article feature)**: deletion is refused with 409 while articles reference the vendor; the
  article table gets a foreign key with `ON DELETE NO ACTION` (R8). Only active vendors can be chosen
  for new articles.

## VendorHistoryEntry (table `VendorHistoryEntries`)

| Field | DB type | API (JSON) | Rules |
|---|---|---|---|
| `Id` | `bigint identity`, PK | `id` (integer) | Insertion order; tie-breaker for sorting. |
| `VendorId` | `uniqueidentifier`, **indexed, no foreign key** | — (in the path) | The vendor the entry belongs to; survives the vendor's deletion (FR-012d). |
| `Event` | `tinyint` (`byte`-backed enum) | `event`: `"Created"` \| `"Changed"` \| `"Deactivated"` \| `"Reactivated"` \| `"Deleted"` | Kind of action. German wording only in the UI. |
| `OccurredAt` | `datetimeoffset` (UTC) | `occurredAt` (date-time) | From the injected `TimeProvider` at the time of the action. |
| `ActorId` | `nvarchar(64)` | — (never exposed) | Entra `oid` of the Admin (stable identifier). Personal data, see below. |
| `ActorName` | `nvarchar(256)` | `by` | Display name of the Admin at that time. Personal data. |
| `Changes` | `nvarchar(max)`, JSON | `changes` (array) | `[{ "field": "name" \| "calculationFactor" \| "isActive", "old": value \| null, "new": value \| null }]`; values keep their JSON type (string, number, boolean). |

**Index**: `(VendorId, OccurredAt, Id)`, used by the history endpoint (newest first).

**Content per event**:

| Event | Written by | `changes` |
|---|---|---|
| `Created` | `POST /api/vendors` | `name`, `calculationFactor`, `isActive` with `old: null` |
| `Changed` | `PUT /api/vendors/{id}` (only if something changed) | only the changed fields among `name`, `calculationFactor` |
| `Deactivated` | `PUT /api/vendors/{id}/active` with `false` | `isActive: true → false` |
| `Reactivated` | `PUT /api/vendors/{id}/active` with `true` | `isActive: false → true` |
| `Deleted` | `DELETE /api/vendors/{id}` | `name`, `calculationFactor`, `isActive` with `new: null` |

**Rules**:
- Written in the same database transaction as the vendor change: exactly one entry per successful
  action, none for refused ones (SC-002b). An action that changes several attributes writes **one**
  entry listing all of them in `changes`; entries are never split per field.
- Append-only: no endpoint and no code path updates or deletes entries.
- Read with `GET /api/vendors/{id}/history` (Admin only, FR-012f): all entries, newest first, also after
  the vendor was deleted; 404 only if the id has no entries at all. No paging (spec assumption).
- "Created" (the `Created` entry) and "last changed" (the newest entry) are returned by
  `GET /api/vendors/{id}`: `at` always, `by` only to Admins (FR-012g).
- **Personal data** (Principle IV): `ActorId`, `ActorName`. Purpose: traceability of business data.
  Retention: as long as the business keeps its vendor records. Anonymisation for leavers: later feature.
  Only `ActorName` leaves the server, and only to Admins. Users see only the times.

## Permissions (constants, extend 001)

| Value | Granted to | Used by |
|---|---|---|
| `vendors.view` | **User and Admin** (added to `UserGrants`) | `GET /api/vendors`, `GET /api/vendors/{id}` (actor names only with `vendors.manage`) |
| `vendors.manage` | Admin only | `POST`, `PUT`, `DELETE` on vendors, `GET /api/vendors/{id}/history`, the route `/admin/lieferanten` |

Users have no vendor screen in this feature (FR-002); `vendors.view` serves the API and later features
such as articles. `GET /api/me` lists both permissions for Admins and `vendors.view` for Users.

## API views

- **`Vendor`** (list items, write responses): `id`, `name`, `calculationFactor`, `isActive`, `etag`.
- **`VendorDetails`** (`GET /{id}`): `Vendor` plus `created` and `lastChanged`, each `{ at, by? }`.
  `at` is always present; `by` (Admin display name) only when the caller is an Admin.
- **`VendorHistoryEntry`** (history endpoint): `id`, `event`, `occurredAt`, `by`, `changes`.

Full schemas: [contracts/openapi.yaml](./contracts/openapi.yaml).
