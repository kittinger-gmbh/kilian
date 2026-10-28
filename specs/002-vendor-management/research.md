# Research: Vendor Management (Lieferanten)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-10-28

Each entry records a decision, why it was made, and what was rejected. All "NEEDS CLARIFICATION" items
from the Technical Context are resolved here. Everything decided in
[001 research](../001-app-foundation/research.md) (single container, Entra bearer tokens, permission
model, Container Apps, OpenTelemetry, test strategy) still applies; this file covers only what is new.

**In one line**: vendors and their history live in **Azure SQL Database**, accessed through **EF Core**
from the existing ASP.NET Core app with a **managed identity** (no secrets). Optimistic concurrency uses a
SQL `rowversion` column exposed as a strong **ETag**. The UI is a new "Lieferanten" page in the Admin
section, built from native elements like the rest of the shell.

---

## R1. Datastore

- **Decision**: **Azure SQL Database**, one logical server and one database per environment.
  - **prod**: **Basic (5 DTU, 2 GB)**, always on, with 7-day point-in-time restore included.
  - **dev**: **Basic (5 DTU, 2 GB)** as in prod (2026-10-28). The first choice was General Purpose
    serverless on the free offer, but Azure rejects it in Austria East (`ProvisioningDisabled`: free limit
    database not supported for the service level objective or region, tested with 1 and 2 vCores), and the
    subscription cannot create SQL servers in West Europe. The Bicep module still supports the
    `ServerlessFree` tier for a region that offers it.
  - **Locally, in CI and when self-hosting**: the SQL Server container image
    (`mcr.microsoft.com/mssql/server:2022-latest`), same EF Core provider and same migrations.
- **Rationale**:
  - The spec needs a relational guarantee that two vendors can never share a name, "even when added at
    the same moment" (FR-006): a unique index does exactly that. Append-only history written in the same
    transaction as the vendor change (FR-012d) needs a real transaction across two tables.
  - SQL Server's `rowversion` gives a ready-made, server-maintained concurrency token for ETags (R4).
  - Cost (Principle V): Basic is a flat ≈ €4.50/month with no cold start, in dev and in prod. Each stays
    inside its existing €10 budget per environment.
  - Portability: SQL Server runs in a container, so self-hosting stays a configuration change (001 R9).
- **Cost estimate** (EUR, approximate list prices; first estimated for West Europe, check the Azure pricing pages for Austria East):

  | Item | Cost driver | Estimate |
  |---|---|---|
  | prod: Azure SQL Database Basic (5 DTU) | flat per month | ≈ €4.50 |
  | prod: backup storage | 7-day PITR, within the included allowance for a database this small | €0 |
  | dev: Azure SQL Database Basic (5 DTU) | flat per month (the free serverless offer is not available in Austria East) | ≈ €4.50 |
  | Logical SQL servers | no charge | €0 |
  | **Added per month** | | **≈ €9** (dev ≈ €4.50 and prod ≈ €4.50) |

- **Alternatives considered**:
  - *Azure SQL serverless (free offer) in prod too*: €0 while idle, but serverless bills at least 0.5
    vCore while online. A shop open 8 h a day keeps it online about 90 h a month, roughly three times the
    free allowance, so the overage would cost about €25–30/month; with auto-pause on exhaustion prod would
    simply stop working late in the month. Resume after a pause also adds up to a minute to the first
    request, on top of the container cold start.
  - *Azure Database for PostgreSQL Flexible Server (B1ms)*: ≈ €13/month per environment plus storage,
    about €30 for both. Equally good technically and slightly more portable, but triple the cost.
  - *SQLite on an Azure Files share*: almost free, but SQLite file locking over SMB is unreliable and
    the app scales to 2 replicas; corruption risk is unacceptable for the first business data.
  - *Cosmos DB (free tier)*: €0 and native ETags, but only one free account per subscription, no unique
    constraint across partitions without care, no multi-container transactions for the history, and no
    self-hostable equivalent beyond an emulator.

## R2. Data access: EF Core, migrations and startup

- **Decision**:
  - **EF Core 10** with `Microsoft.EntityFrameworkCore.SqlServer`; one `KilianDbContext` in the existing
    `Kilian.Api` project (no repository layer, no separate data project).
  - **Migrations** are generated with `dotnet-ef` (pinned as a **local tool** in
    `.config/dotnet-tools.json`, run in the SDK container per `CLAUDE.md`) and committed under
    `backend/src/Kilian.Api/Data/Migrations/`. Generated files are marked `generated_code = true` in
    `.editorconfig` so analyzers and `dotnet format` leave them alone.
  - **Applied at startup** with `Database.MigrateAsync()` before the app starts listening. EF Core 9+
    takes a database lock during migration, so two replicas starting together are safe. If migration
    fails, the process exits and Container Apps keeps the previous revision serving.
  - **Schema changes must be backward compatible with the previous release** (expand, then contract in a
    later release), because rollback is "redeploy the previous image" (001 R17) and the older code then
    runs against the newer schema.
  - **Connection resiliency**: `EnableRetryOnFailure()` so transient errors (including the dev database
    resuming from pause, error 40613) are retried. Writes that use an explicit transaction run inside the
    execution strategy.
- **Rationale**: EF Core is the framework built-in for .NET data access (Principle II). Startup migration
  needs no extra pipeline step and no database rights for the CI identity.
- **Alternatives considered**:
  - *Migration bundle (`efbundle`) run by the deploy pipeline*: cleaner separation, but the GitHub OIDC
    identity would need database DDL rights and network access; more moving parts for one small schema.
  - *Dapper + hand-written SQL scripts*: fewer abstractions, but concurrency tokens, migrations and change
    tracking for the history diff would all be hand-rolled.

## R3. Database authentication, network and secrets

- **Decision**:
  - **Entra-only authentication** on the logical server (SQL logins disabled). The app connects with its
    existing **user-assigned managed identity** `id-kilian-<env>`:
    `Server=tcp:<server>.database.windows.net;Database=kilian;Authentication=Active Directory Managed Identity;User Id=<identity client id>;Encrypt=True`.
    The connection string contains no secret and is passed as the environment variable
    `ConnectionStrings__Kilian`.
  - The managed identity is the server's **Entra administrator**, so the app can create its schema at
    startup (R2) and no manual `CREATE USER … FROM EXTERNAL PROVIDER` step is needed. The maintainer gets
    access for incident response by temporarily setting themselves as administrator (documented in
    [quickstart.md](./quickstart.md)).
  - **Network**: public endpoint with minimum TLS 1.2 and the firewall rule "Allow Azure services"
    (Container Apps consumption has no fixed outbound IP). Entra-only authentication means a reachable
    endpoint is still useless without a token for this identity.
  - **Locally, in CI and self-hosted**: SQL authentication against the SQL Server container with a
    throwaway password generated per run (never committed, never logged). Self-hosting will need a real
    password then; that is a later decision.
- **Rationale**: Principle IV: no stored credential in Azure, no Key Vault needed.
- **Accepted trade-off**: the app identity has full rights on its own database server, which hosts only
  kilian's database. A separate least-privilege database user would need either an Entra group managed
  in Bicep or a manual T-SQL step per environment.
- **Alternatives considered**: *Private endpoint + VNet-integrated Container Apps environment*: ≈ €7/month
  per environment for the endpoint plus a VNet; not justified for this data. *SQL login with password in
  Key Vault*: a secret to rotate, which the managed identity avoids.

## R4. Optimistic concurrency with ETags (constitution "Concurrency")

- **Decision**:
  - `Vendor.RowVersion` is a SQL Server `rowversion` column, configured as EF Core concurrency token.
  - **ETag** = the rowversion as 16 hex characters in quotes, a strong validator, e.g. `"00000000000007D1"`.
  - `GET /api/vendors/{id}` and every successful write return the `ETag` header. List items carry the
    same value in an `etag` property, so actions from the list (deactivate, reactivate, delete) can send
    it too (spec edge case "list that is out of date").
  - Changing requests (`PUT /api/vendors/{id}`, `PUT /api/vendors/{id}/active`, `DELETE /api/vendors/{id}`)
    **require** `If-Match` with exactly one strong ETag:
    - missing (or `*`, which would bypass the check) → **428**;
    - vendor does not exist (never existed or was deleted) → **404**, checked first;
    - ETag does not match → **412**;
    - EF Core's `DbUpdateConcurrencyException` (someone saved between the read and the write) → **412**,
      or **404** if the row is gone.
  - The 412 body is a plain ProblemDetails; the frontend then re-reads the vendor (`GET`) and shows the
    German "changed in the meantime" message with the current values.
- **Rationale**: Implements the constitution rule exactly, with the database as the single arbiter.
- **Alternatives considered**: *Returning the current vendor inside the 412 body*: saves one request,
  but makes the error contract vendor-specific; the extra GET happens only on a real conflict.

## R5. Name uniqueness, normalisation and sorting

- **Decision**:
  - The API trims leading and trailing white space before validation and storage.
  - `Name` is `nvarchar(100)` with the explicit column collation **`Latin1_General_100_CI_AS`**
    (case-insensitive, accent-sensitive), plus a **unique index** on it. "Dekowelt GmbH" and
    "DEKOWELT GMBH" collide; "Müller" and "Muller" do not.
  - Before saving, the API checks for an existing name (to answer with a field error); the unique index is
    the backstop for simultaneous saves. A unique-key violation (SQL errors 2601/2627) is mapped to the
    same **409** `name: duplicate` response.
  - Renaming a vendor to a different capitalisation of its own name is allowed: the pre-check excludes
    the vendor's own id, and the unique index only compares the row with other rows.
  - The list is sorted by `Name` in the database, using the same collation, which sorts German names
    case-insensitively (FR-018).
- **Rationale**: Uniqueness is enforced where races cannot slip through (FR-006), without a second
  "normalised name" column to keep in sync.
- **Alternatives considered**: *A `NormalizedName` column (`ToUpperInvariant`) with a unique index*: works
  on any database, but duplicates data and needs care to stay in sync; the explicit collation is enough as
  long as the datastore is SQL Server.

## R6. Calculation factor representation

- **Decision**:
  - Stored as `decimal(3,2)`; in C# `decimal`; in JSON a number (`2.5`, `9.99`).
  - Valid when `1.00 ≤ value ≤ 9.99` and `value * 100` is a whole number. `2.555`, `0.8`, `10` and `25`
    are refused with field error codes (`outOfRange`, `tooManyDecimals`).
  - The frontend accepts `,` or `.` as decimal separator, rejects anything else (`abc`, `1.000,5`) before
    sending, and displays the value with `Intl.NumberFormat("de-DE", { minimumFractionDigits: 2,
    maximumFractionDigits: 2 })`, e.g. "2,50".
  - JSON parsing on the server uses `decimal`, so no binary floating-point rounding happens there.
- **Rationale**: Exact decimal storage; the range check and the scale check map 1:1 to FR-007.

## R7. Vendor history

- **Decision**:
  - Table `VendorHistoryEntries`, written in the **same `SaveChanges` transaction** as the vendor change,
    so an entry exists if and only if the action succeeded (SC-002b).
  - **One entry per request**: an action that changes several attributes (e.g. name and factor in one
    `PUT`) writes a single `Changed` entry whose `changes` array lists every changed attribute. Entries
    are never split per field, so the UI can show one row per action (FR-012e).
  - `VendorId` is a plain column with an index, **no foreign key**, so entries outlive the vendor's
    deletion (FR-012d).
  - The changed attributes are stored as a JSON array in one `nvarchar(max)` column `Changes`, with each
    value in its natural JSON type: `[{ "field": "calculationFactor", "old": 2.5, "new": 2.8 }]`,
    `[{ "field": "isActive", "old": true, "new": false }]`. The API returns the array as is.
  - Event kinds: `Created`, `Changed`, `Deactivated`, `Reactivated`, `Deleted`, a `byte`-backed C# enum
    stored as `tinyint` (EF Core's default enum mapping). The API names them in English
    (`"event": "Deactivated"`); German wording exists only in the UI.
    - `Created` lists all attributes with `old: null`; `Deleted` lists all with `new: null`.
    - A `PUT` that changes nothing (same name and factor) writes no entry and still returns 200.
    - Setting `isActive` to the value the vendor already has writes no entry and returns 200 (nothing
      happened).
  - The actor is stored as `ActorId` (Entra `oid`) and `ActorName` (display name at that time).
  - Append-only: the application has no code path that updates or deletes entries, and no endpoint
    exposes them for writing.
  - **Reading**: `GET /api/vendors/{id}/history` (permission `vendors.manage`, Admin only) returns
    all entries of the vendor, newest first, also for a deleted vendor; 404 only when no entry exists for
    the id. No paging: a vendor collects a few dozen entries at most (spec assumption); the query is
    bounded by the `(VendorId, OccurredAt, Id)` index.
  - **Created / last changed on the plain read** (FR-012g): `GET /api/vendors/{id}` always returns
    `created.at` and `lastChanged.at`, and adds `created.by` / `lastChanged.by` only when the caller holds
    `vendors.manage` (Admin). Both come from one indexed query for the vendor's oldest and newest entry.
    The schema stays the same for every caller; `by` is simply optional. The list (`GET /api/vendors`)
    does not carry these fields, so it stays a single query with no history lookup.
  - Time comes from an injected `TimeProvider` (UTC `datetimeoffset`), so tests are deterministic.
- **Privacy** (Principle IV): `ActorId` and `ActorName` are personal data. Purpose: traceability of
  business data changes. Retention: as long as the vendor records are kept. Anonymisation when an employee
  leaves is a later feature (spec assumption). The API exposes only the display name, never the `oid`,
  and only to Admins: the history endpoint is Admin-only, and on `GET /api/vendors/{id}` the `by`
  fields are left out for Users. Users see only when a vendor was created and changed, not by whom.
- **Alternatives considered**:
  - *SQL Server temporal tables*: automatic history, but it records rows, not who did what, and deleting
    the vendor would need special handling to keep the actor.
  - *One column per attribute (old/new)*: rigid as attributes are added later.
  - *A generic audit interceptor for all entities*: speculative abstraction (Principle II); revisit when a
    second entity needs history.

## R8. Deletion and the future article rule

- **Decision**:
  - In this feature `DELETE /api/vendors/{id}` deletes any vendor (no articles exist yet), after the
    `If-Match` check, and writes a `Deleted` history entry in the same transaction.
  - The article feature will add an `Articles.VendorId` foreign key **with `ON DELETE NO ACTION`**, plus a
    count check inside the delete transaction that returns **409** with `articleCount`. The foreign key
    guarantees the race in the spec ("an article never ends up referring to a deleted vendor"): whichever
    transaction commits first wins and the other fails.
  - Nothing for articles is built now (YAGNI); the 409 response is documented in the contract as
    "added by the article feature".
- **Rationale**: FR-009's behaviour is fully defined, but the code that checks for articles can only exist
  once articles do.

## R9. API shape and error contract

- **Decision**: Endpoints under `/api/vendors` with two new permissions
  (see [contracts/openapi.yaml](./contracts/openapi.yaml)):
  - **`vendors.view`**, granted to **User and Admin** (added to `UserGrants`): `GET /api/vendors` and
    `GET /api/vendors/{id}`. Users read vendors through the API only; they get no screen (FR-002). Actor
    names are included for Admins only (FR-012g).
  - **`vendors.manage`**, **Admin only**: every change and `GET /api/vendors/{id}/history`. One
    permission for "manage vendors and see who did what" is enough; a separate history permission would
    have the same holders (Principle II).

  Operations:
  - `GET /api/vendors` returns **all** vendors (active and deactivated), sorted by name. The client hides
    deactivated ones while the toggle is off. With well under 500 small rows this is one request, and the
    toggle needs no round trip (SC-005).
  - `POST /api/vendors` → 201 with `Location` and `ETag`.
  - `GET /api/vendors/{id}` → the vendor with `ETag`, plus `created` and `lastChanged` (`at` always,
    `by` for Admins only; R7).
  - `GET /api/vendors/{id}/history` → the vendor's history entries, newest first (R7).
  - `PUT /api/vendors/{id}` changes name and factor; `PUT /api/vendors/{id}/active` with
    `{ "isActive": false | true }` deactivates or reactivates; `DELETE /api/vendors/{id}` → 204.
  - **Status is a boolean** everywhere outside the UI: `bit` column `IsActive`, JSON `isActive`. "Aktiv" /
    "Deaktiviert" exist only in `de.ts`.
  - **Validation errors** are `400` ValidationProblem with **error codes**, not prose, so the frontend
    maps them to German texts: `name: required | tooLong | invalidCharacters`,
    `calculationFactor: required | outOfRange | tooManyDecimals`, `isActive: required`. Control
    characters (line breaks, tabs) in names are refused (Principle IV input validation).
  - **Duplicate name**: `409` ProblemDetails with `errors: { name: ["duplicate"] }`, same shape as a field
    error so the form shows it at the name field.
  - Bodies are read by hand as JSON (same pattern as `POST /api/client-errors`, so a wrong content type is
    415 instead of a route mismatch), limited to 16 KB, unknown properties ignored.
- **Rationale**: Error codes keep German text in one place (`de.ts`) and keep API names English (FR-021).

## R10. Frontend

- **Decision**:
  - **Route** `/admin/lieferanten` (permission `vendors.manage`), title "Lieferanten – kilian". The Admin
    section's sidebar gets its first entry, a link "Lieferanten" (`aria-current="page"` when active).
    Section sidebars become data in `sections.ts` (a list of links per section).
  - **List**: a semantic `<table>` on desktop; on phones the same rows are laid out as stacked cards via
    CSS (no second component), so name, factor, status and actions fit 360 px without horizontal scrolling
    (FR-022). Long names wrap (`overflow-wrap: anywhere`).
  - **Status**: deactivated rows show the text "Deaktiviert" in a badge (not colour alone, FR-019).
  - **Toggle**: a native checkbox (`role="switch"`, drawn as a switch above the table since the 2026-10-28 UI refinements) "Deaktivierte anzeigen", off on every visit (state in the component, not
    in the URL or storage).
  - **Add/Edit**: one form component in a native modal `<dialog>` (the shell's existing pattern), with
    `<label>`s, `aria-invalid`, `aria-describedby` error texts at the field, and focus moved to the first
    invalid field. The edit dialog loads `GET /api/vendors/{id}` (current values, ETag, created and last
    changed with names) and keeps entered values on errors (FR-014).
  - **History in the edit dialog** (FR-012e): "Erstellt am … von …" and "Zuletzt geändert am …, … von …"
    come from `GET /api/vendors/{id}` and are always visible. Below them a native `<details>`/`<summary>`
    "Verlauf" (collapsed by default) loads `GET /api/vendors/{id}/history` the **first time it is
    opened**, so a plain edit costs one request. It lists entries newest first as an `<ol>`, **one row
    per entry**: date and time, Admin, the event in German ("Angelegt", "Geändert", "Deaktiviert",
    "Reaktiviert"), then all changes of that action together, e.g. "Name: Papierhaus → PapierHaus,
    Kalkulation: 2,50 → 2,80". On narrow screens the changes wrap within the row instead of becoming
    separate rows. `<details>` is keyboard-accessible and announces its state without extra ARIA.
  - **Delete**: a confirmation `<dialog role="alertdialog">` naming the vendor and stating it cannot be
    undone; focus starts on "Abbrechen".
  - **Confirmations**: a polite live region (`role="status"`) shows short German messages (FR-015).
  - **Data loading**: a small `useVendors` hook; after every successful write the list is re-fetched, so
    server-side sorting and other Admins' changes show up. No data-fetching library.
  - **API client**: the existing wrapper gains `send(method, path, { body, etag })` that sets
    `Content-Type`, `If-Match`, reads the `ETag` header, and throws typed errors: `ValidationError`
    (field → codes, from 400/409), `PreconditionFailedError` (412), `NotFoundError` (404), plus the
    existing `ApiError`/`NetworkError`.
  - Types come from the regenerated `schema.d.ts` (001 R16).
- **Rationale**: Native elements give keyboard and screen-reader behaviour for free (WCAG 2.1 AA, FR-022);
  no new frontend dependency (Principle II).
- **Alternatives considered**: *A form library (React Hook Form)* and *TanStack Query*: useful at scale,
  unnecessary for one form and one list. *Separate edit route `/admin/lieferanten/:id`*: bookmarkable
  edits are not required; the dialog keeps the list in context.

## R11. Observability

- **Decision**:
  - Structured log per successful vendor action: `"Vendor {VendorId} {Event}"` (the user `oid` is already
    in the request scope). Vendor names are business data and are not logged.
  - SQL dependency calls are traced by the Azure Monitor OpenTelemetry distro, which includes SqlClient
    instrumentation. The OTLP path (self-hosting only, not used today) gets SQL instrumentation when
    self-hosting is built (YAGNI).
  - **The database is not part of `/health/ready`**: the readiness probe runs every 10 s and would keep
    the dev database from ever pausing (and burn its free allowance). Database failures surface as 5xx and
    failed dependencies, which the existing prod alert "HTTP 5xx > 5 in 5 min" already covers. A failed
    migration stops the replica at startup, which the existing "container restarts" alert covers.
- **Rationale**: Principle III without extra alerts or cost.

## R12. Testing

- **Decision**:
  - **Unit tests** (xUnit): name and factor validation (all edge cases from the spec), history diff
    (created/changed/no-op/deactivated/deleted, typed JSON values), ETag formatting and `If-Match` parsing.
  - **Integration tests** (xUnit + `WebApplicationFactory` + real JWTs, as in 001) against a **real SQL
    Server**: the factory reads a server connection string from `KILIAN_TEST_SQL`, creates a uniquely
    named database per test class, applies the migrations, and drops it afterwards. Tests **fail** (not
    skip) when the variable is missing, so CI can never silently pass without them.
    - CI: a `mcr.microsoft.com/mssql/server:2022-latest` **service container** in the backend job.
    - Locally: the same image via Podman on a shared network with the SDK container (see
      [quickstart.md](./quickstart.md)); `CLAUDE.md`'s backend test command is updated accordingly.
    - Covered: the 401/403 matrix for every vendor endpoint (anonymous, no role, User, Admin; Users
      may read vendors but get 403 for changes and history), every validation rule, duplicate names including a parallel-insert race, 428/412/404 for every changing
      endpoint, history entries for every successful and none for refused actions (checked through the
      history endpoint, including after deletion), persistence across a
      new factory instance (restart), and the generated OpenAPI document against the contract.
  - **Component tests** (Vitest + Testing Library + `vitest-axe`): list, toggle, empty states, form
    validation and factor parsing, conflict handling, delete confirmation, history section (collapsed by
    default, German event and change texts).
  - **E2E** (Playwright, against the container image with test auth): US1–US4 journeys at 360 px and
    1280 px with axe scans. The CI E2E step starts a SQL Server container next to the app container.
  - The OpenAPI contract test loads the contracts of **all** features (`specs/*/contracts/openapi.yaml`)
    and merges their `paths` and `components.schemas` before comparing.
- **Rationale**: The uniqueness collation, `rowversion` and transactions are SQL Server behaviour; an
  in-memory provider or SQLite would test something else (Principle I: tests must test the real thing).
- **Alternatives considered**: *Testcontainers*: starts SQL Server from the tests, but inside the
  Podman-run SDK container it would need the host's container socket; a connection string from the
  environment works the same in CI and locally. *EF Core InMemory / SQLite*: no collation, no rowversion,
  different SQL; rejected.
- **Note**: the SQL Server image is x86-64 only. On Apple-silicon Macs it runs under Rosetta emulation in
  the Podman machine (enabled by default in Podman 5 with the `applehv` provider).
