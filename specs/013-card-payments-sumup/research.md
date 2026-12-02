# Research: Card Payments with SumUp Solo (Kartenzahlung)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

SumUp facts are from developer.sumup.com, read 2026-11-28: Cloud API overview (`/terminal-payments/cloud-api`), Readers API
(`/api/readers/*`: create, update, delete, status, settings, create/get checkout, terminate), Transactions (`/api/transactions/get`,
`/api/transactions/refund`), errors (`/tools/errors`), API keys (`/tools/authorization/api-keys`), affiliate keys, webhooks
(`/online-payments/webhooks`) and testing (`/terminal-payments/testing`). The outbound contract is in
[contracts/sumup.md](./contracts/sumup.md).

## R1 – Connection: SumUp Cloud API from the backend

**Decision**: KILIAN's backend calls SumUp's Cloud API (Readers API) over HTTPS with a typed `HttpClient` (`SumUpClient` behind
`ISumUpClient`). The Solo is on WiFi and paired to the merchant account; the browser never talks to SumUp or the terminal.

**Rationale**: The spec asks for WiFi instead of Bluetooth (FR-002). The Cloud API is SumUp's only WiFi path for Solo: pairing with a
code, checkout, terminate, status and menu-lock settings are all REST calls. Both sides only need internet access. Running it
server-side keeps the API key off the client (Constitution IV) and lets one terminal serve several registers.

**Alternatives considered**: SumUp payment switch / native SDKs over Bluetooth (rejected: Bluetooth, needs a native app on each
register device); SumUp's .NET SDK (rejected: a handful of endpoints, plain `HttpClient` + records is less to maintain, Principle II);
calling SumUp from the browser (rejected: exposes the key).

## R2 – Credentials and configuration

**Decision**: One merchant account. Configuration `SumUp`:
`MerchantCode`, `AffiliateAppId` (`at.kittinger.kilian`), `BaseUrl` (`https://api.sumup.com`), `ApiKey` and `AffiliateKey`. The API
key and the affiliate key are Container Apps secrets that reference **Azure Key Vault** secrets (`sumup-api-key`,
`sumup-affiliate-key`) through the app's user-assigned managed identity; Merchant code and app id are plain app settings. The
operator creates the API key (me.sumup.com → Developers → API Keys) and the affiliate key (bound to the app id) once.

**Rationale**: API keys "grant broad access to the merchant account", have no documented scopes or expiry and are shown once:
they are secrets and the constitution requires Key Vault (IV). OAuth with client credentials for the merchant's own account is not
documented; SumUp recommends OAuth only for integrations other merchants authorize. The affiliate key is mandatory for Cloud API
checkouts but not an authorization; keeping it in Key Vault too costs nothing. Rotation: replace the Key Vault secret version and
restart the revision. `SumUp:UseFake` (default: on when test auth is on) and `CardTerminals:PinStore` (`KeyVault` | `InMemory`) select the test doubles, so the image can be run against SumUp's sandbox locally; readiness reports `sumup: configured` when merchant code and keys are present (no SumUp call).

**Alternatives considered**: Container Apps secret with a literal value (rejected: Constitution IV names Key Vault); a settings page
for the key (rejected: FR-038, keys never shown in the UI).

## R3 – Menu PIN: generation and storage

**Decision**: The PIN is 4 digits from `RandomNumberGenerator.GetInt32(0, 10000)`, formatted `D4`, rejecting a short deny list
(`0000`, `1234`, all-same digits, ascending/descending runs) and the terminal's previous PIN. It is stored as a **Key Vault secret**
`card-terminal-pin-<terminalId>`; the database keeps only the Key Vault **version id** that is active on the device
(`CardTerminals.PinVersion`). Sequence for pairing, "Menüsperre aktivieren" and "PIN neu erzeugen":

**Amended 2026-12-01 (FR-040)**: the sequence runs at pairing (always, once) and on "Menüsperre erneut versuchen"/"Menüsperre aktivieren"
(Admin). SumUp's answer to the PATCH is the only source of the support state (R17): 2xx → `supported`; 422
`UNSUPPORTED_FIRMWARE_VERSION`/`UNSUPPORTED_DEVICE_MODEL` → `unsupported` (no error stored, the pending PIN version is discarded);
any other failure → support unchanged, error stored.

1. Write the new PIN as a new secret version (tag `state=pending`).
2. `PATCH …/readers/{id}/settings` `{ menu_lock: { enabled: true, passcode } }`.
3. On 2xx: set `PinVersion` to the new version, `MenuLockActive = true`, history event; tag the version `state=active`.
4. On failure: keep the old `PinVersion` (old PIN stays valid), store the failure code (`readerOffline`, `unsupportedFirmware`,
   `unsupportedModel`, `actionFailed`, `timeout`), no history event except "lock failed" for pairing.

"PIN anzeigen" (Admin only, `cardTerminals.pin.view`) reads the version `PinVersion` and writes a history event `pinViewed`.
Removing a terminal deletes the secret (Key Vault soft delete keeps it 7 days, then purges).

**Rationale**: Encrypted at rest and access-controlled by Key Vault without an application crypto key ring (FR-004); the PIN never
touches SQL, logs or non-Admin responses (FR-006, SC-008). Writing the PIN before the device guarantees KILIAN always knows the
PIN the device has. The deny list avoids guessable PINs within a 4-digit space SumUp imposes.

**Alternatives considered**: ASP.NET Data Protection in SQL (rejected: needs a key ring persisted and protected, more moving
parts); SQL Always Encrypted (rejected: needs a column master key in Key Vault anyway and driver configuration); storing a hash
(rejected: the Admin must be able to read it).

Tests and E2E use `InMemoryPinStore` (selected when test auth is on, like `TestPrinterCredentials` in 011).

## R4 – Learning the result: polling, no webhook

**Decision**: KILIAN polls. While a card payment is active, the payment screen calls `GET /api/pos/registers/{id}/card-payment`
every 1 s; the server answers from the database and, at most every 2 s per payment (`LastCheckedAt`), asks SumUp
`GET …/readers/{reader}/checkout/{checkout_id}` and `GET …/readers/{reader}/status` (for the progress state). A hosted
`CardPaymentSweeper` (every 5 s, only does work while active payments exist) settles payments whose screen is gone. No
`return_url` is sent.

**Rationale**: The SumUp webhook carries no signature; SumUp says to "always verify … by calling a relevant SumUp API". It would
need an anonymous public endpoint only to trigger the same lookup the poll already does (Principle II, smaller attack surface).
Polling at 2 s meets FR-022 (≤ 5 s) and SC-002. The Container App's scale-down cooldown (300 s) is longer than the 60 s timeout
plus settling, so the sweeper runs while it matters; if the app scaled to zero with an unclear payment, the next request resumes it.
Two replicas: every state change happens under a row lock on the card payment with a status precondition, so double settling is
impossible.

**Alternatives considered**: Webhook `return_url` (rejected above; can be added later as a doorbell without changing the model);
server push to the browser via Web PubSub (rejected: 1 s polling for at most ~60 s per sale is cheap and simpler).

## R5 – The pending sale lives on the server

**Decision**: Starting a card payment (`POST /api/pos/registers/{id}/card-payment`) carries the full sale request of feature 010
(`SaleInput` with its client id) plus `cashPart` and `given`. The server:

1. Validates like `recordSale` (`SaleDocument`, discount) and runs every refusal of 010 FR-028 **without writing** (new
   `SaleRecorder.CheckAsync`, the read-only half of `RecordAsync`), plus the card checks (R8).
2. Inserts a `CardPayments` row (status `starting`) with the request as JSON, the amount (= total − cash part), terminal and
   register; filtered unique indexes allow one active payment per register and per terminal (R9).
3. Calls SumUp create checkout **outside** the database transaction with `client`-side idempotency by its own id; stores
   `checkout_id` and status `running`, or the mapped failure.
4. On success the sale is recorded with `SaleRecorder.RecordAsync(…, mode: CardSettled)` using the stored request: same id
   (idempotent, 010 R6), payment parts, and **no refusal except idempotency** (FR-025): an article deactivated meanwhile or a
   closed/missing day cannot reject money already taken. It is recorded on the business day that was open when the payment
   started (`CardPayments.DayId`, that day cannot be closed meanwhile, R9); when none was open, `DayId` stays `null` (a start
   never begins a day, so a refused start leaves nothing behind) and the settled sale begins or uses today's day.

**Rationale**: FR-026 (success finalizes even if the screen is gone) needs the basket on the server for the life of the payment; this
is the one, bounded exception to 010 FR-023. Checking first and recording unconditionally afterwards is FR-025. Reusing the 010
recorder keeps numbering, stock, tax totals and turnover identical to cash sales.

**Alternatives considered**: Record the sale first and void it on failure (rejected: gaps or counter-entries in the gap-free journal,
010 FR-031); keep the basket only in the browser (rejected: a reload during a successful payment would lose the sale).

**Spec refinement**: the midnight edge case now reads "recorded on the business day that was open when the payment started" (spec
updated with this plan).

## R6 – Payment parts in the journal

**Decision**: No new table. `RegisterTransactions` keeps `Amount` as the **signed effect on the cash balance** (its existing
meaning) and gains `CardAmount decimal(9,2) NULL` and `CardPaymentId uniqueidentifier NULL` (FK, unique). `Total` stays the sale
total. `PaymentMethod` gains `Card = 2` and `CashAndCard = 3`. CHECK: for sales and cancellations `Total = Amount + ISNULL(CardAmount, 0)`;
`CardAmount` only on sales and cancellations; `Given`/`Change` refer to the cash part. Existing rows are unchanged (cash only,
`CardAmount` NULL).

`DayFigures`: `GrossTurnover` switches from `Sum(Amount)` to `Sum(Total)` for sales and cancellations (identical for old rows); new
`CashTurnover`, `CardTurnover`, `CardCount`, and `CardPayments` (list). `ExpectedBalance = opening + Sum(Amount)` is unchanged and
thus excludes card amounts (FR-032). Closings store the extended snapshot; old snapshots without card fields read as 0.

**Rationale**: The spec allows at most one card part per sale (Q1), so two columns describe the parts completely; a parts table
would be speculative (Principle II). Keeping `Amount` = cash effect means the balance, the "never below 0" rule and the closing stay
untouched.

**Alternatives considered**: `RegisterPayments` table with n parts (rejected: YAGNI); reinterpreting `Amount` as the total
(rejected: touches every balance computation).

## R7 – Cancellation refunds the card through SumUp

**Decision**: On payment success KILIAN stores SumUp's transaction `id` and `transaction_code` (looked up with
`GET /v2.1/merchants/{mc}/transactions?client_transaction_id=…`). `cancelSale` for a sale with a card part:

1. Runs the 010 cancellation checks (cash part against the balance only).
2. Inserts `CardRefunds` (status `pending`, unique per original transaction) with the cancellation's client id.
3. Calls `POST /v1.0/merchants/{mc}/payments/{txn}/refunds` without body (full refund) **outside** the database transaction.
4. 201 → status `succeeded`, then records the cancellation (010 recorder) with `CardAmount = −card part` and `CardRefundId`; any
   error → status `failed` with the mapped code, nothing recorded, 409 `cardRefundFailed` (FR-036).

A repeated request with the same cancellation id resumes: `succeeded` → record; `pending` (crash between 3 and 4) → look up the
SumUp transaction: `status = REFUNDED` → `succeeded`, else call the refund again (a second full refund is refused by SumUp with 409
"not refundable", which is then read as already refunded after the lookup). The sweeper resumes `pending` refunds older than 30 s.

**Rationale**: The refund must happen before the cancellation is recorded (no Storno without money back), but a crash must not
leave money refunded without a record; the persisted intent plus the lookup makes it recoverable and idempotent. API keys may
refund (scope `payments`/`refunds.write`); the merchant account needs refund permission (403 otherwise → `refundNotAllowed`,
spec assumption).

**Alternatives considered**: Refund after recording (rejected: a failed refund would leave a Storno without money back);
partial refunds (not needed: cancellations are whole, 010 FR-030a).

## R8 – Terminal status and availability

**Decision**: `CardTerminalStatusService` returns the effective status per terminal: `inactive`, `lockInactive` (only when `MenuLockSupport = supported` and the lock is not active, R17), `busyUnclear` (an `unclear` payment on the terminal, any register), `busy` (an active
card payment, or SumUp `state` ≠ `IDLE`), `offline` (SumUp `status = OFFLINE`, or SumUp unreachable/429/5xx), `online`. SumUp
status is cached 10 s per terminal in memory (per replica). Responses: register selection tiles and register details include the
terminal summary; the sales page polls `GET /api/pos/registers/{id}/card-terminal` at once and then every 10 s from the first article in the basket on (FR-011 ≤ 30 s, SC-006); a SumUp outage (`serviceUnavailable`) keeps the last good reader status for up to 30 s instead of showing `offline`.
"Karte" is enabled for `online` and `busy` (FR: a busy shared terminal stays choosable; starting is refused with `terminalBusy`).
Payment progress (`waitingForCard`, `waitingForPin`, `waitingForSignature`) comes from the same status call during a payment.

**Rationale**: With 1–3 terminals and a 10 s cache, SumUp sees at most a few calls per minute; no rate limit is documented beyond
429 handling. Treating "SumUp unreachable" as offline keeps cash sales working (spec edge case).

## R9 – Concurrency and locks

**Decision**:
- `CardPayments` filtered unique indexes: `(RegisterId) WHERE Status IN (starting, running, timingOut, unclear)` and
  `(TerminalId) WHERE …same`. A second start gets the unique violation → 409 `cardPaymentRunning` (same register) or
  `terminalBusy` (other register on the shared terminal). SumUp's own `READER_BUSY` maps to `terminalBusy` too. Because `unclear` is in the filter, an unclear payment blocks the shared terminal for every register (spec FR-020, clarified 2026-11-29); its status is `busyUnclear`.
- State transitions use `UPDATE … WHERE Id = @id AND Status = @expected` (or `UPDLOCK` read) so poll, sweeper and abort racing
  on two replicas apply one transition; success always wins over abort/timeout (FR-027).
- ETag of a card payment (constitution "Concurrency"): `W/"<hash of Id, Status, AbortRequestedAt>"`, computed, not a rowversion, so the 1 s polling (progress, `LastCheckedAt`) does not invalidate it. `DELETE …/card-payment` and `POST …/resolve` require `If-Match`; the status-guarded `UPDATE` stays as the second line of defence.
- Lock order for settling: register → state → card payment → articles → location (010 order with the card payment after state).
- Day closing, "Tag wieder öffnen" and register deactivation are refused with 409 `cardPaymentRunning` while the register has an
  active card payment; terminal deactivation and removal likewise (FR-013, FR-014).

## R10 – Timeout of 60 seconds and unclear outcomes

**Decision**: `Deadline = StartedAt + 60 s` (server time, `TimeProvider`). When a poll or the sweeper sees the deadline passed and
the payment still `running`: status `timingOut`, call `terminate` (errors ignored), then query the checkout every 2 s for up to 20 s:
`successful` → settle as success; `failed`/`cancelled` → `timedOut` (message "hat zu lange gedauert"); still `pending` or SumUp
unreachable after 20 s → `unclear`. `unclear` is checked by the sweeper every 30 s until SumUp answers; an Admin can resolve it after
5 minutes (`POST …/card-payments/{id}/resolve`), which first queries SumUp once more and records the sale if SumUp says successful.
An abort (`DELETE …/card-payment`) calls `terminate` and keeps status `running` until SumUp reports `failed`/`cancelled` → `aborted`;
if the checkout is no longer terminable (no confirmation documented), the next status shows the device not waiting for card/PIN and
the API returns `abortNotPossible` (FR-027). Abort and resolve send the `If-Match` of the last `GET …/card-payment`; a stale one is 412 and the screen simply keeps polling (constitution "Concurrency").

`CardPayments:TimeoutSeconds` (default 60) may be changed **only when test auth is on** (E2E uses 5 s); in production the value is fixed at 60 s and a configured value is ignored with a startup warning.

**Rationale**: Implements the clarified 60 s timeout while never resetting the screen before SumUp confirms the outcome (no double
charge). SumUp itself auto-cancels a checkout at `valid_until`; KILIAN's own deadline keeps the behaviour independent of SumUp's.

## R11 – Error mapping

**Decision**: `SumUpError` maps every SumUp response to a KILIAN code; the frontend maps the code to the German text of FR-030.
SumUp `failure_reason`/`payment_failure_reason` and response texts are logged (Debug for payment reasons, Warning for API errors)
and never returned. Table in [contracts/sumup.md](./contracts/sumup.md#error-mapping). `401`/`403` on any call are configuration
errors: logged as Error and raise the existing "server errors" alert.

**Rationale**: SumUp: "failure_reason is free text … must not be shown to customers"; lost/stolen declines must look like any decline.

## R12 – Permissions

**Decision**: New constants: `cardTerminals.view` (User, Admin: summary on register tiles and payment screen, never the PIN),
`cardTerminals.manage` (Admin: CRUD, assign, lock, renew PIN, resolve unclear payments), `cardTerminals.pin.view` (Admin). Card
payments and card refunds use the existing `pos.sell`. Register assignment is part of `registers.manage`.

## R13 – Testing without hardware

**Decision**:
- **Unit**: PIN generator, status mapping, error mapping, `DayFigures` with card parts, card payment state machine (pure
  transition function), amount conversion (euros ↔ minor units).
- **SumUpClient contract tests**: `HttpMessageHandler` stub replaying the documented JSON of every endpoint and error.
- **Integration**: `FakeSumUpClient` (registered when test auth is on) with a scriptable reader per terminal: online/offline, busy,
  outcome by amount like SumUp's sandbox (amount ending in `,00` → success; `11,00` → declined, `42,55` → wrong PIN, `42,91` →
  timeout, `0,99` → stays pending for the unclear path), refund outcomes. Fake `TimeProvider` drives the 60 s deadline and the sweeper.
- **Key Vault (Constitution I, external Azure service integration)**: `KeyVaultPinStoreTests` run the real `SecretClient` against a
  Key Vault emulator container on `kilian-net` (community image that implements the secrets REST API, version pinned in the task;
  endpoint in `KILIAN_TEST_KEYVAULT`, TLS trusted only inside the test). They cover write pending → activate → read by version,
  renew keeps the old version readable until activation, delete. If no emulator supports `SecretClient`, the fallback is a dedicated
  test vault reached from CI with OIDC; the choice is recorded in the PR.
- **E2E**: same fake in the image; test endpoints `/api/test/sumup/readers/{id}` (set status/state, complete, fail) only with test auth.
- **Manual**: real sandbox merchant with SumUp's Virtual Solo, then one real Solo ([quickstart](./quickstart.md)).

**Rationale**: Deterministic CI (Constitution I) and the same flows SumUp's sandbox documents.

## R14 – Observability

**Decision**: Structured logs `CardTerminalChanged {TerminalId} {Action} UserOid`, `CardTerminalLock {TerminalId} {Outcome} {Code}`,
`CardPaymentStarted/Settled {CardPaymentId} {RegisterId} {TerminalId} {Amount} {Status} {DurationMs}`, `CardRefund {RefundId}
{Outcome} {Code}`, `SumUpCall {Operation} {StatusCode} {ErrorCode} {DurationMs}` (HTTP client also traced as dependency). No PIN,
key, card data or SumUp free text above Debug. New alert: more than 3 `unclear` payments or any `401/403` from SumUp in 15 min.

## R15 – Cost

**Decision**: New resource: Azure Key Vault Standard (RBAC). Operations: ~1 read per app start per secret plus PIN reads/writes by
Admins → well below 10.000 operations/month → **< €0.05/month**. SumUp calls are free (transaction fees are SumUp's, outside Azure).
Polling runs only during card payments, while the app is awake for the sale anyway: no measurable compute change. Egress to SumUp:
a few KB per payment.

## R16 – Fiscalization readiness

**Decision**: No change in scope (010 R15). The RKSV receipt will list payment methods; `PaymentMethod`, `Amount` (cash) and
`CardAmount` give that per sale. Card sales count towards the turnover counter like cash sales (010 FR-033: `TurnoverAfter` uses
`Total`).

## R17 – Menu lock depends on firmware support (FR-040)

*Amended twice on user decisions: no firmware-version comparison, no status-response field, no automatic lock. Support is learned only
from SumUp's answer to the menu lock PATCH.*

**Context**: The implemented `AddCardPayments` migration has `CardTerminals.MenuLockActive/MenuLockError/PinVersion`; pairing always runs
`MenuLockService.SetLockAsync`; any failed lock (also `unsupportedFirmware`) makes the effective status `lockInactive`, and
`CardPaymentService` refuses with `menuLockInactive`. SumUp has not released the firmware with menu locking, so today every
terminal would be blocked.

**Decision**:

1. **Support state**: new column `CardTerminals.MenuLockSupport varchar(12)` = `supported` | `unsupported` | `unknown` (default
   `unknown`): the result of the last lock attempt that proved something. `MenuLockActive`, `MenuLockError`, `PinVersion` stay.
2. **Rules per attempt** (pairing, and the Admin action "Menüsperre erneut versuchen" for `unsupported`/`unknown`, "Menüsperre
   aktivieren" for `supported`, both `POST …/menu-lock`):

   | SumUp answer to the PATCH | Support | Lock | Error | PIN |
   |---|---|---|---|---|
   | 2xx | `supported` | active | cleared | stored (R3) |
   | 422 `UNSUPPORTED_FIRMWARE_VERSION` / `UNSUPPORTED_DEVICE_MODEL` | `unsupported` | unchanged (a lock that was active stays) | cleared | none kept (pending version discarded) |
   | any other failure (offline, timeout, other 422, 5xx, network) | **unchanged** (`unknown` if never proven) | unchanged | stored (`readerOffline`, `actionFailed`, `timeout`, `serviceUnavailable`, `configuration`) | none kept unless a lock was already active |

3. **Derived lock state** (API `menuLock.state`, never stored): `supported` + active → `active`; `supported` + not active → `inactive`;
   `unsupported` → `unavailable`; `unknown` → `unknown`. **Blocking rule for card payments** (FR-005): only `inactive` blocks
   (`lockInactive`, `menuLockInactive`). Chosen rule for a failed first attempt: a failure that does not prove (un)support must not claim
   `unsupported` and must not block, so support stays `unknown` with the error stored and the action "Menüsperre erneut versuchen"; this
   keeps FR-040 (an unanswered question never blocks payments). `inactive` therefore needs earlier proof (a 2xx) and then a lock that
   is not active; with no status-based detection that is a defensive rule (for example a backfilled terminal), not a normal path.
4. **No status-read involvement**: `CardTerminalStatusService` and every status read never touch `MenuLockSupport`, never send a lock
   request and never write a PIN. No `ReadMenuLockSupport`, no `menu_lock_supported`, no `firmware_version` check, no
   `CardTerminals:MenuLockMinFirmware`, no reconciler, no claim/throttle column, no "System" history actor. `firmware_version` is only
   displayed on the details page.
5. **No automatic repetition**: after a firmware update nothing happens until an Admin uses "Menüsperre erneut versuchen"; no hint
   banner, list hint or payment-screen suffix exists for it.
6. **Responses and UI**: `menuLock.state` (`active|inactive|unavailable|unknown`) is added; `active` stays (`state = active`).
   `menuLock.error` is set while the last attempt failed without proof (states `unknown` and `inactive`). `POST …/menu-lock` serves
   both actions and answers 200 with the new `menuLock`; it is refused only for a deactivated/unknown terminal. "PIN neu erzeugen" is
   refused (409 `menuLockUnavailable`) unless the lock is active (`supported`); "PIN anzeigen" works whenever a PIN exists (409
   `pinUnavailable` otherwise). Texts in [ui-routes.md](./contracts/ui-routes.md).
7. **Pairing never fails because of the lock**: the terminal is always created; `unsupported`/`unknown` terminals have no PIN and
   work for card payments.
8. **History**: `menuLockActivated` on success, `menuLockFailed` (code) on a non-proving failure (existing events). The "not supported"
   answer is not a failure and writes no event (the state is visible on the page). No new event.

**Rationale**: The spec forbids guessing support; the PATCH answer is the only authoritative signal SumUp documents (422 firmware /
model), and the code already maps it. No new SumUp call, no new option, no race: only an Admin or the pairing sends the request.

**Alternatives considered**: Firmware version vs. configured minimum (rejected by the user); a status-response field (rejected: SumUp
documents none); automatic repetition on status reads or a timer (rejected: user decision, scale-to-zero); recording a failed first
attempt as `supported`-and-inactive (rejected: would block payments on an unproven claim); recording it as `unsupported` (rejected:
a transient failure would hide the retry reason).
