# Research: Point of Sale and Checkout (Kassa)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-11-11

Every decision below resolves an open point of the Technical Context. Format: decision, rationale, alternatives.

## R1 – Permissions

**Decision**: Four new permissions.

| Permission | Admin | User | Used by |
|---|---|---|---|
| `sections.pos.view` | ✓ | ✓ | "Kassa" section, selection page |
| `pos.sell` | ✓ | ✓ | sales, cancellations, deposits, withdrawals, day closing and reopening, overviews |
| `registers.view` | ✓ | ✓ | reading registers (selection page, overview) |
| `registers.manage` | ✓ | – | creating, editing, (de)activating, deleting registers, register history |

Accounts keep `proceedsAccounts.view` / `.manage` (R2). Reopening today's closing is `pos.sell` (clarification: both roles).

**Rationale**: Matches the per-kind view/manage pattern of 002–005 (`Permissions.cs`, deny by default). One `pos.sell` for
all register actions, because the spec gives both roles the same rights for all of them.

**Alternatives**: A permission per action (sell, cancel, close, reopen) – rejected (YAGNI; both roles get all of them).

## R2 – Asset accounts in the existing account table

**Decision**: Extend `ProceedsAccounts` in place. `AccountNumber` accepts 2000–2999 and 4000–4999; `TaxRateId` becomes
nullable; a `CHECK` enforces `(AccountNumber BETWEEN 2000 AND 2999 AND TaxRateId IS NULL) OR (AccountNumber BETWEEN 4000 AND
4999 AND TaxRateId IS NOT NULL)`. The API returns a computed `kind` (`asset` | `proceeds`) and accepts `?kind=` on the list.
Code names (`ProceedsAccount`, `/api/proceeds-accounts`, permissions) stay; the UI says "Konten" and the route moves to
`/admin/konten` (`/admin/erloeskonten[/:id]` redirects). The account reference used by categories (`CategoryRef.account`)
and registers carries `kind` so the frontend can filter.

**Rationale**: The user asked to identify the type by range rather than add accounts a second time. A rename of the entity,
table, endpoints and permissions touches ~60 files including the legacy import tool (`Kilian.Import`) for no user value;
the misleading English name is documented on the class. The `CHECK` makes the tax-rate rule impossible to break.

**Alternatives**: (a) Rename to `Account` / `/api/accounts` – rejected now, cost without benefit; can be done in a pure
refactoring PR later. (b) A second `AssetAccounts` table – rejected by the user. (c) Stored `Kind` column – rejected,
the type is derived from the number (FR-001).

## R3 – Register cash state separate from register master data

**Decision**: `Registers` holds master data (name, location, account, status, rowversion for the Admin ETag).
`RegisterStates` (1:1, created with the register) holds `Balance`, `LastNumber`, `TurnoverTotal`, `OpenDayId`. Every
cash transaction locks the `RegisterStates` row (`UPDLOCK, ROWLOCK`), reads and updates it, and commits.

**Rationale**: Sales happen every minute; if they changed the `Registers` row, an Admin's ETag would go stale constantly
and rename would fail with 412 for no reason. The single locked row serialises transactions per register, which gives
gap-free numbers (FR-031), a balance that never goes below 0 (FR-048) and a consistent turnover total (FR-033) without
SQL sequences (which leave gaps on rollback).

**Alternatives**: SQL `SEQUENCE` per register – rejected (gaps on rollback; one sequence object per register).
`MAX(Number)+1` with a unique index – rejected (retry loops under contention, balance still needs a lock).

## R4 – One transaction table for all kinds

**Decision**: `RegisterTransactions` with `Kind` (`Sale = 1`, `Cancellation = 2`, `Deposit = 3`, `Withdrawal = 4`),
`Number` (unique per register), `DayId`, `RecordedAt`, person, `Amount` (signed effect on the balance), `BalanceAfter`,
`TurnoverAfter` (sales and cancellations), and nullable sale fields (`DiscountKind`, `DiscountValue`, `DiscountAmount`,
`PaymentMethod`, `Given`, `Change`, `CancelsTransactionId` with a filtered unique index, `StockMovementId`, `Reason`).
Lines in `RegisterSaleLines`, totals per tax rate in `RegisterSaleTaxTotals`.

**Rationale**: One numbering sequence across kinds (FR-031) and one list in the overview; the gap-free rule is natural.
Cancellations use the same line table with negated values (FR-030b). Unique filtered index on `CancelsTransactionId`
guarantees "at most once" (FR-030d) even under races, as 005 does for reverts.

**Alternatives**: Separate tables per kind with a shared number table – rejected (joins for every list, numbering spread
over tables).

## R5 – Business days and closings

**Decision**: `RegisterDays` (`RegisterId`, `Date` unique per register, `OpenedAt`, `OpeningBalance`, `Status` Open/Closed).
A day row is created by the first transaction of a calendar date (`ShopClock`, Europe/Vienna, server time). `RegisterDayClosings`
(one row per close; `Counted`, `Expected`, `LastNumber` at closing, figures snapshot,
`ClosedAt`, person, `ReopenedAt`, `ReopenedBy`). `RegisterStates.OpenDayId` points at the day that is currently open, or
`NULL`.

Rules evaluated under the state lock for every transaction (FR-028, FR-043):

1. `OpenDayId` set and its date < today → `dayNotClosed {date}`.
2. Today's day exists and is closed → `dayClosed`.
3. Otherwise use today's day, creating it (with `OpeningBalance = Balance`) if missing.

Closing: the request carries `counted` and `expectedLastNumber` (the last transaction number the
closing screen saw). Under the state lock: `lastNumberChanged` (409, with current figures) if different; `countMismatch`
(409) if `counted ≠ Balance`. Denomination counts never reach the server: the closing screen sums them into `counted`
(frontend helper only). Reopen: only the day whose date is today and
that is closed and is the register's latest day (`notReopenable` otherwise); sets the closing's reopen stamp and the day back
to Open.

**Rationale**: The date is decided by the server clock, which settles the 23:59:58 edge case. Storing the figures on the
closing keeps "Tagesabschlüsse" cheap and immutable. `expectedLastNumber` detects a sale on a second device between opening
the screen and confirming (edge case), and is simpler than an ETag on a non-resource.

**Alternatives**: Deriving open/closed from closings only – rejected (every transaction would need an aggregate query).
ETag on a day resource – rejected (the day changes with every sale, which is exactly what we want to detect; a number is
clearer and shown to the user).

## R6 – Sale finalize: one locked transaction, idempotent by client id

**Decision**: `POST /api/registers/{id}/sales` with a client-generated `id` (UUIDv7, created when the payment screen opens)
and the basket (lines with `articleId`, `count`, `unitPrice` as shown, `lineDiscount`, optional `ean`; transaction discount;
`given`). In one transaction, inside the execution strategy (deadlock retry):

1. If a transaction with this id exists for the register → return `200` with it (repeat, FR-029); different register → 409.
2. Lock `Registers` row (read; inactive → `registerInactive`), lock `RegisterStates`; apply day rules (R5).
3. Lock the articles in id order (`LockIdsAsync<Article>`, as 005); deactivated → `articleInactive {name}`; deleted → `articleDeleted`.
4. Lock the location (as 005's finalizer: articles, then locations).
5. Load each article's category → account → tax rate; recompute everything server-side (R7); a `unitPrice` that differs from
   the stored `VK brutto` is accepted as sent (price shown when added, edge case) but must be > 0 and ≤ 99.999,99.
6. Check `given ≥ total` (if set, total > 0) and `Balance + total ≥ 0` (`insufficientCash {available}`).
7. Insert the transaction, lines, tax totals, the `StockMovement` (R8) and ledger rows; update state; commit → `201`.

Lock order (extends `RowLocks`): register → register state → articles → locations. Location deactivation (FR-009a)
locks the location and checks `Registers`; register edits lock the register, then the new location.

**Rationale**: Same proven pattern as `MovementFinalizer`; idempotency via a client id is how 005 lines work and avoids an
idempotency-key table. The client price is accepted because the spec freezes the price at the moment the line was added;
the server rejects nothing that the user could not fix.

**Alternatives**: Server-side basket drafts – rejected by clarification (baskets are not stored). Using the current price
always – rejected, contradicts the edge case. An `Idempotency-Key` header table – rejected (more moving parts).

## R7 – Money arithmetic and rounding

**Decision**: All amounts `decimal(9,2)`, counts `decimal(5,1)`. One shared pure module per side (backend
`PosMath`, frontend `posMath.ts`) with the same test vectors (JSON fixture shared by both test suites):

- line amount = round(count × unitPrice, 2, away from zero) (FR-017a);
- line total = line amount − sign(count) × lineDiscount;
- percentage discount = round(subtotal × p / 100, 2, away from zero);
- distribution (FR-021), largest-remainder method in whole cents: exact_i = discount × total_i / subtotal;
  share_i = floor(exact_i); the missing cents (discount − Σ share_i, fewer than the number of lines) go one each to the
  lines with the largest fraction exact_i − share_i (ties: first in basket order). Integer arithmetic only
  (fraction = discount × total_i mod subtotal), so both sides agree exactly; shares are never negative and never more than
  one cent off;
- tax per rate (FR-032): tax = round(gross × r / (100 + r), 2, away from zero); net = gross − tax;
- quick selects (FR-025): "Passend", then the note values 5, 10, 20, 50, 100 € that are greater than the total (read as
  note values, which matches the spec's example 47,30 € → 50 €, 100 €).

Vectors: [contracts/pos-math.json](./contracts/pos-math.json).

The server recomputes and stores; the client computes only for display. A mismatch is impossible to submit wrong because the
server ignores client totals.

**Rationale**: Identical results on screen and in the record; the shared fixture is the test-first hook.

**Alternatives**: Server computes on every basket change – rejected (chatty, latency on touch; constitution V).

## R8 – Stock movements for sales and cancellations

**Decision**: New `MovementType.Sale = 4`. A sale or cancellation creates one finalized `StockMovement` with `Type = Sale`,
`SourceLocationId` = location, `ReasonId` = fixed "Verkauf" (sale) or "Storno" (cancellation), `EffectiveAt` = `RecordedAt`,
one line per sale line with `Quantity` = count (sale) or −count (cancellation). Ledger delta = −`Quantity` at the location.
The movement list gains `type=sale`; movement details show a link to the register transaction (`registerTransaction`:
register id, name, number); `revertStockMovement` answers `409 notRevertable` for `Sale`. Inventory (007) sees these rows
through `EffectiveAt` as any other movement.

**Rationale**: Clarification: one listed movement per sale. Reusing the movement and ledger keeps one source of stock truth
(005 FR-012: "no other way to change stock").

**Alternatives**: Ledger rows without a movement – rejected (breaks the movement list and article movement history).

## R9 – Article lookup at the register

**Decision**: Reuse `GET /api/articles/lookup` (005) in `ean` mode for scans: the frontend first checks if the input (spaces
and hyphens removed) is a valid EAN with the existing `Ean` validator (`frontend` port). Valid → lookup; one active
article → add; deactivated → error; none → error with "Erweiterte Suche". Not a valid EAN → open `ArticleSearchDialog`
with a new `initial.q` (the input) that runs the search immediately, and a new `pickActiveOnly` prop that disables the pick
button for deactivated rows. Only a valid EAN is a direct hit; the dialog's text search stays as it is (no manufacturer-number
matching), and nothing is added without the User choosing a row, even for a single result.

The lookup's `LookupArticle` gains `sellingPrice` (`VK brutto`, nullable) so a scan needs one request; 005's contract is amended
with it (found during implementation). An article without a selling price cannot be added (error text names it).

**Rationale**: No new endpoint; scan path is one PK seek (005 R10), satisfying SC-001.

**Alternatives**: A POS-specific lookup endpoint – rejected (duplicate).

## R10 – Basket state, leave guard and remembered register

**Decision**: The basket lives in React state of the register page (`useReducer`), never persisted. Payment is a step of the
same page (no route change), so "Zurück" from payment keeps the basket. Leaving with lines: React Router `useBlocker` with
the design-guideline confirm dialog, plus `beforeunload` for reload/close. The last register id is stored in `localStorage`
(`kilian.pos.lastRegister`, try/catch).

**Rationale**: Clarifications (baskets forgotten; remembered per device).

## R11 – Touch layout and number pad

**Decision**: New guideline section 3p "Kassa" (design guidelines 1.14.0): primary targets 56 × 56 px, others ≥ 44 px, 8 px
gaps; total and change in 2.5 rem semibold tabular figures; two-column layout ≥ 1024 px (basket left, actions and total
right), stacked below with a sticky action bar. A `NumberPad` component (0–9, ",", "−" where allowed, backspace, "OK") opens
in a dialog for count, line discount, transaction discount, deposit/withdrawal amount and denomination counts; hardware
keyboards type into the same fields. Scan field: always present, refocused after each action, `inputmode="none"` on touch
devices so the soft keyboard does not cover the basket (a keyboard button toggles it).

**Rationale**: FR-045/046 and the guideline rule that new patterns are written into the guidelines in the implementing PR.

**Alternatives**: Native `inputmode="decimal"` only – rejected (soft keyboards cover half the screen on tablets; no "−").

## R12 – Routes and section

**Decision**: New top-level section "Kassa" (`/kassa`) in the shell next to Start, with the routes in
[ui-routes.md](./contracts/ui-routes.md). Admin: `/admin/kassen[/:id]`, `/admin/konten[/:id]`.

## R13 – History

**Decision**: `HistoryEntityType.Register = 9` for master data (created, changed, deactivated, reactivated, deleted) as
002–005. Transactions and closings are immutable records and carry their own stamps; reopening is a stamp on the closing.
No history entries for transactions.

## R14 – Retention and deletion guards

**Decision**: FK `NO ACTION` from lines to articles, from transactions to registers, from tax totals to tax rates, from lines
to accounts. Deleting an article, tax rate, account, location or register referenced by a transaction is refused with `409
inUse` (existing codes extended: `hasRegisterTransactions {count}`). Nothing in the app deletes transactions; Bicep keeps the
database's point-in-time backup as today.

**Rationale**: FR-034 (seven years, § 132 BAO); refusals reuse existing patterns.

## R15 – Fiscalization readiness (not built), checked against fiskaltrust.Middleware (Austria)

**Decision**: Nothing is built now. The design is checked against the fiskaltrust.Middleware for Austria (RKSV) so the later
integration needs no change to what this feature records. Sources: fiskaltrust docs for Austria, "Cash Register Integration",
"Data Structures", the `ftChargeItemCase` and `ftPayItemCase` reference tables, and the general "Failure Scenarios" and
"Receipt Case Definitions" pages (docs.fiskaltrust.eu, read 2026-11-11).

**Mapping of what we record to a fiskaltrust `ReceiptRequest`**

| fiskaltrust | From this feature |
|---|---|
| `ftCashBoxID` / queue | per register, configured later (a register → queue reference; see "Queue per register") |
| `cbTerminalID` | `Registers.Id` |
| `cbReceiptReference` (unique per queue) | `RegisterTransactions.Id` (client-generated UUID for every kind, R6); never the per-register `Number`, which repeats across registers |
| `x-operation-id` (idempotency key of the PosSystem API) | `RegisterTransactions.Id` as well, so a retry after a timeout returns the original result instead of signing twice |
| `cbReceiptMoment` | `RecordedAt` (UTC) |
| `ftReceiptCase` | sale → POS receipt `0001`; a sale containing return lines → refund flag on the lines; cancellation → void flag with `cbPreviousReceiptReference` = the original's `Id`; deposit / withdrawal → their own receipt (see below) |
| `cbChargeItems` | one per sale line: `Quantity` = `Count` (one decimal allowed), `Amount` = gross `LineTotal` (negative for returns, with the return flag), `Description` = `ArticleName`, `ProductNumber` = article number or `Ean`, VAT category from the stored `TaxRate`. Discounts may be sent either folded into `Amount` or as separate charge items with the discount flag and the same VAT; both give the same per-rate sums because `LineDiscount` and `DistributedDiscount` are stored per line |
| `cbPayItems` | cash (`PP=01`): `Given` (or `Total` when not entered); change as a second cash item with the `IsChange` flag and negative amount; the sum equals the sum of the charge items. A negative total is one negative cash item |
| Deposit / withdrawal | own receipt, no turnover: charge item type of service `A` (cash transfer, not taxable), positive to the till, negative from it; or pay item `PP=0C`. Matches FR-033 (deposits and withdrawals are not turnover) |
| VAT category | 20 → normal, 10 → discounted-1, 13 → discounted-2, 0 → zero, other → special. The mapping per `TaxRates` row (and whether 0 % means "zero" or "not taxable") is configured by the integration feature |

**Constraints for the integration feature (recorded now so v1 does not block them)**

1. **Sign outside the database transaction.** The earlier idea of signing inside `SaleRecorder`'s transaction is dropped:
   the execution strategy retries the whole transaction on deadlocks, which would sign twice, and an HTTP call while holding
   the register-state lock would stall every other device. Instead: finalize commits as designed (R6) with a fiscal status
   "pending"; a per-queue worker then signs pending transactions in `RecordedAt` order with `x-operation-id` = `Id` and
   stores the response (`ftReceiptIdentification`, `ftSignatures`, `ftState`). The receipt is printed after signing.
2. **Keep selling when fiskaltrust is down.** Austria allows it: the receipt is marked "Sicherheitseinrichtung ausgefallen",
   pending transactions are sent later with the late-signing flag in ascending `cbReceiptMoment` order, and a zero receipt
   ends the failure. The pending-status worker covers this without a separate path.
3. **Numbers and turnover.** The RKSV receipt number (`ftReceiptIdentification`) and the RKSV turnover counter are kept by
   the queue. The per-register `Number` and `TurnoverTotal` stay internal (gap-free sequence, overview) and are not shown as
   the fiscal number on receipts.
4. **Queue per register.** All input stations on one queue share one receipt chain and one cash register id in
   FinanzOnline. One queue per register is recommended: it keeps late signing in order (two registers on one queue could
   commit out of `RecordedAt` order) and keeps cancellations on the original's queue (`cbPreviousReceiptReference` only
   resolves within the same queue). Several registers on one queue remain possible; then the worker orders by `RecordedAt`
   across them. Moving a register to another queue later makes its older sales uncancellable by reference.
5. **Start, monthly, yearly and stop receipts.** The queue signs nothing before its start receipt; monthly (`2012`) and
   yearly (`2013`) receipts are due at period end (`ftState` flags `0x10`, `0x20`); the yearly one must be checked with the
   BMF app. The day closing (R5) is the natural place to send a due monthly or yearly receipt. The stop receipt (`4002`)
   is irreversible, so it must stay a separate, explicit admin action: deactivating a register here can be undone and must
   not send it.
6. **Sales recorded before go-live** have no signed original; their cancellation is sent as an unreferenced void.
7. **Immutability.** Everything sent is already immutable (no update or delete of transactions, copied article name and
   rate), which the signed chain requires.

**What this changes in v1**: only `RegisterTransactions.Id` is client-generated for every kind (deposits and withdrawals
already send an `id`, `CashMovementInput`), so it can serve as `cbReceiptReference` and `x-operation-id`. No fiscal
columns are added now; the integration adds the register → queue reference, the fiscal status and the response fields
with its own migration.

**Alternatives**: Signing inside the finalize transaction – rejected (double signing on retry, lock held during a network
call). Using the per-register number as `cbReceiptReference` – rejected (not unique when registers share a queue).
Reserving fiscal columns now – rejected (unused columns, the integration will know the exact shape).

## R15a – Performance

**Decision**: Indexes: `RegisterTransactions (RegisterId, Number)` unique; `(DayId, Number DESC)` include `Kind, Amount,
RecordedAt` for the day list; `RegisterDayClosings (RegisterId, ClosedAt DESC)`. Day figures computed by one grouped query over
the day's transactions and tax totals (a few hundred rows). Seeded run: 5.000 articles, 2 registers, 365 days × 150
transactions ≈ 55.000 transactions, 165.000 lines; finalize p95 < 500 ms, overview < 1 s on the Basic tier.
