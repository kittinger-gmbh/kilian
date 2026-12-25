# Contract: Outbound SumUp calls

**Feature**: [spec.md](../spec.md) | **Research**: [research.md](../research.md) R1, R4, R7, R8, R10, R11

`ISumUpClient` is the only code that talks to SumUp. Base URL `https://api.sumup.com`, header
`Authorization: Bearer {SumUp:ApiKey}`, JSON, 10 s timeout per call, no automatic retry except for `GET`s on 429/5xx (one retry
after 1 s). `{mc}` = `SumUp:MerchantCode`. Amounts: euros in KILIAN, `{ "currency": "EUR", "value": cents, "minor_unit": 2 }` at
SumUp; `MinorUnits.ToCents` refuses anything with more than two decimals.

## Calls

| Operation | Request | Used by | Success → KILIAN |
|---|---|---|---|
| `PairReader` | `POST /v0.1/merchants/{mc}/readers` `{ pairing_code, name }` | add terminal | 201 `id`, `device.identifier`, `device.model` → `CardTerminals` |
| `RenameReader` | `PATCH /v0.1/merchants/{mc}/readers/{rid}` `{ name }` | rename terminal | 200 |
| `DeleteReader` | `DELETE /v0.1/merchants/{mc}/readers/{rid}` | remove terminal | 200; 404 also counts as removed |
| `SetMenuLock` | `PATCH /v0.1/merchants/{mc}/readers/{rid}/settings` `{ menu_lock: { enabled: true, passcode: "dddd" } }` | pairing (once) and the Admin actions "Menüsperre erneut versuchen"/"Menüsperre aktivieren", "PIN neu erzeugen" | 2xx → lock active with that PIN and support `supported`; the 422 answers below set support (R17) |
| `GetStatus` | `GET /v0.1/merchants/{mc}/readers/{rid}/status` | status (cached 10 s), progress during payment | `status` ONLINE/OFFLINE, `state`, `battery_level`, `connection_type`, `firmware_version`, `last_activity` |
| `CreateCheckout` | `POST /v0.1/merchants/{mc}/readers/{rid}/checkout` `{ total_amount, description: "KILIAN {register} #{cardPaymentId}", affiliate: { app_id, key, foreign_transaction_id: cardPaymentId } }` — no `return_url`, no `tip_rates`, `payment_type` omitted (card) | start | 201 `data.checkout_id`, `data.client_transaction_id` |
| `GetCheckout` | `GET /v0.1/merchants/{mc}/readers/{rid}/checkout/{checkout_id}` | poll (≤ every 2 s per payment), timeout window, sweeper | `data.status` pending/successful/failed/cancelled; `payment_failure_reason` logged only |
| `Terminate` | `POST /v0.1/merchants/{mc}/readers/{rid}/terminate` | abort, timeout | 202 (no confirmation; the outcome comes from `GetCheckout`) |
| `FindTransaction` | `GET /v2.1/merchants/{mc}/transactions?client_transaction_id={ctid}` | on success (store `id`, `transaction_code`, and since feature 012 `card.type` and `card.last_4_digits` for the receipt; a missing, empty or malformed value is stored as null, never logged); refund resume (`status`) | `id`, `transaction_code`, `status`, `amount`, `timestamp`, `card.type`, `card.last_4_digits` |
| `Refund` | `POST /v1.0/merchants/{mc}/payments/{transaction id}/refunds` with empty body (full refund) | cancellation | 201 |

Mapping of reader `state` to `Progress`: `WAITING_FOR_CARD` → `waitingForCard`, `WAITING_FOR_PIN` → `waitingForPin`,
`WAITING_FOR_SIGNATURE` → `waitingForSignature`, `SELECTING_TIP` → `waitingForCard` (tips are off), anything else while running →
`processing`. `UPDATING_FIRMWARE` → terminal status `busy`.


**Menu lock support** (R17): the answer to `SetMenuLock` is the only source. 2xx → `supported`; 422 `UNSUPPORTED_FIRMWARE_VERSION` /
`UNSUPPORTED_DEVICE_MODEL` → `unsupported`; every other failure proves nothing (support unchanged, error stored). `GetStatus` is never
read for support: `firmware_version` is display only, there is no capability field, option or version comparison, and status reads never send a lock request.

## Polling cadence

| Situation | Who | Interval |
|---|---|---|
| Payment `running` | browser → KILIAN | 1 s |
| Payment `running` / `timingOut` | KILIAN → SumUp `GetCheckout` (+ `GetStatus` for progress) | at most every 2 s per payment |
| Screen gone | sweeper → SumUp | every 5 s for active payments |
| Payment `unclear` | sweeper → SumUp | every 30 s |
| Pending refund older than 30 s | sweeper | every 30 s |
| Terminal status on payment screen / tiles / admin list | browser → KILIAN → SumUp (cache 10 s) | 10 s / on load / 15 s |

## Error mapping

SumUp texts (`detail`, `message`, `failure_reason`, `payment_failure_reason`) are logged and never returned.

**Response shapes (checked against developer.sumup.com/api on 2026-11-29, after the first dev run with Virtual Solo):** reader
endpoints answer errors as `{"errors":{"type":"READER_OFFLINE","detail":"…"}}` (an object with `type`, not an array) or as
problem+json (`type` URI, `title`, `status`, `detail`); refunds use an `errors` array with `code`; transactions use
`{"error_code":"NOT_FOUND"}`. `GET …/readers/{id}/status` wraps its fields in `data` and `battery_level` is a percentage.
`GET /v2.1/merchants/{mc}/transactions?client_transaction_id=…` returns the transaction object itself, and 404 when there is
none. Every failure logs `SumUpError {Operation} {StatusCode} {SumUpCode}` with SumUp's code (never its text).

| SumUp response | Operation(s) | KILIAN code |
|---|---|---|
| 404 "no pending reader for the pairing code", 409 "not in a pending state", 400 validation | `PairReader` | `pairingCodeInvalid` |
| 422 `READER_OFFLINE` / problem type `reader-offline` | `CreateCheckout`, `Terminate`, `SetMenuLock` | `terminalOffline` |
| `READER_BUSY` (any 4xx carrying it) | `CreateCheckout` | `terminalBusy` |
| `PAYMENT_METHOD_NOT_ALLOWED`, `INVALID_AFFILIATE_KEY` | `CreateCheckout` | `configuration` |
| 422 `UNSUPPORTED_FIRMWARE_VERSION` | `SetMenuLock` | `unsupportedFirmware` → `MenuLockSupport = unsupported`; no error stored, no payment block |
| 422 `UNSUPPORTED_DEVICE_MODEL` | `SetMenuLock` | `unsupportedModel` → same |
| 422 `READER_ACTION_FAILED`, or any other 422 (SumUp documents only `READER_OFFLINE` for this endpoint) | `SetMenuLock` | `actionFailed` |
| 504 `READER_ACTION_TIMEOUT` | `SetMenuLock` | `timeout` |
| 404 `NOT_FOUND` | `FindTransaction` | no transaction (not an error) |
| 404 reader not found | any reader call | `terminalOffline` + log Warning "reader unpaired at SumUp" (Admin sees "Am Terminal nicht mehr gekoppelt" on the details page) |
| `GetCheckout` `status = failed` | payment | `declined` (or `aborted`/`timedOut` by context); never more specific (lost/stolen guidance) |
| `GetCheckout` `status = cancelled` | payment | `aborted` / `timedOut` |
| 403 "not allowed to make a refund" | `Refund` | `refundNotAllowed` |
| 409 "not refundable in its current state" | `Refund` | `FindTransaction`: `REFUNDED` → treat as succeeded; else `notRefundable` |
| 401, 403 (other) | any | `configuration` (log Error, alert) |
| 429, 5xx, timeout, network error, unparsable body | any | `serviceUnavailable` |

## Test double

`FakeSumUpClient` (test auth only) keeps readers in memory: `pairingCode` `TEST0001`… pairs, others → `pairingCodeInvalid`; per reader
`status`, `state`, `menuLockSupport` (`supported` | `unsupported`, default `supported`; only affects the answer to `SetMenuLock`: `unsupported` → 422 `UNSUPPORTED_FIRMWARE_VERSION`, so a test can flip it to simulate a firmware update before "Menüsperre erneut versuchen", SC-009; `failNext` makes the PATCH fail with `READER_ACTION_FAILED` or `READER_OFFLINE` to test unknown/error states; `firmware` is a plain display string and `old` no longer matters), and checkout outcome by amount: whole euros → `successful` after 2 s
(fake clock); `11,00` → `failed`; `42,55` → `failed`; `0,99` → stays `pending` (unclear path); `terminate` turns a pending checkout
`cancelled` unless the test marked it `processing`. Refunds succeed unless the original amount is `13,00` (`refundNotAllowed`).
E2E controls it through `/api/test/sumup/readers/{readerId}` (`PUT` status/state, `POST complete|fail|processing`), mapped only with
test auth.
