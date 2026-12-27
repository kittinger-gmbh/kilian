# Research: Fiscalization and Receipts

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-11-21, revised 2026-11-27 (R2, R12–R14,
R17, R18, R20, R21: built on feature 011), revised 2026-11-30 (R4, R7, R10, R12, R21 and new R22–R24: card payments of
feature 013 and the state of main), revised 2026-12-02 (R7, R21, R23, new R25: feature 014 and the maintainer's print decisions), revised 2026-12-04 (new R26: the fiskaltrust cloud cashbox replaces the self-hosted middleware; R1, R2, R3 superseded; R6, R9, R13, R14, R17–R21 adjusted)

Everything decided in [001](../001-app-foundation/research.md)–[011](../011-printer-selection/research.md) still applies:

- Azure SQL via EF Core, startup migrations, rowversion ETags;
- `HistoryEntries`, error codes instead of prose, code-defined permissions;
- the connector pattern of [006 R1–R9](../006-label-printing/research.md) as extended by
  [011 R1–R10](../011-printer-selection/research.md): one Entra registration with one certificate per device, the
  per-call assertion, Web PubSub user per device, status and queue reports, one Windows service per installation;
- the fiscal constraints of [010 R15](../010-pos-checkout/research.md);
- feature [013](../013-card-payments-sumup/research.md): the server-held pending sale (R5), payment parts as
  `Amount` (cash effect) plus `CardAmount` on `RegisterTransactions` (R6), refunds before the cancellation is recorded
  (R7), the card payment state machine and its locks (R9, R10). **Where 013 decided something, it wins** (maintainer
  instruction 2026-11-30); R22–R24 say how this feature fits in.

This file covers only what is new.

> **Revision 2026-12-04**: the maintainer switched from the self-hosted fiskaltrust Middleware 1.x to fiskaltrust's
> **cloud cashbox** ("Please adapt to use the cloud cashbox instead of the local install"; bare cashbox only). **R26**
> is the current decision. R1, R2 and R3 and the middleware parts of R13 and R14 are **superseded** and kept below as
> history; read them with "middleware" = the cloud cashbox only where R6, R9, R18–R21 say so.

**In one line (the original design, 2026-11-21 to 2026-12-03; since 2026-12-04 see R26, which replaces the relay by direct
HTTPS calls from KILIAN to fiskaltrust's cloud cashbox)**: the fiskaltrust Middleware 1.x runs on the shop's **Windows print server**, next to a **middleware
installation** of the connector (its own device, R13). KILIAN keeps every transaction **pending** after it is recorded and
rings the middleware installation. It **pulls pending sign requests per queue in order**, posts them to the local
middleware and returns the responses, which KILIAN stores. KILIAN then **renders the receipt itself** as a 1-bit image,
576 dots wide, and sends it as a print job to the register's **Bondrucker**: a feature 011 printer of the new model
TSP143 (R12). That printer's installation, on the counter computer, encodes the image as **Star Graphic raster commands**
and writes it RAW to the TSP143 queue. If no signature arrives within 3 s, the receipt is printed as an outage receipt,
twice, and the transaction is signed late.

Sources read on 2026-11-21:

- fiskaltrust docs (docs.fiskaltrust.eu): Austria overview, cash-register-integration, data-structures, reference tables
  (ftReceiptCase, ftChargeItemCase, ftPayItemCase, ftState, ftJournalType, ftSignatureFormat), general failure scenarios,
  cash drawer movements, communication, components, architecture, operation modes, desktop launcher, supported
  environments, exports, PosSystem API reference and introduction, the v0 → v2 migration guide;
- the `fiskaltrust/middleware-launcher` README (EUPL-1.2);
- RKSV §§ 3, 7, 10, 11, 17 (jusline.at, as of 21.11.2026);
- the WKO OÖ page "Prüfung Jahresbeleg";
- Star Micronics' TSP100 emulation article.

The Star command manuals (PDF) could not be read; the encoding is therefore fixed by spike S2.

---

## R1. Where the middleware runs

> **Superseded by R26 (cloud cashbox, 2026-12-04).** The middleware no longer runs in the shop. Kept as history.

- **Decision**: fiskaltrust **Middleware 1.x** (desktop launcher `fiskaltrust.exe`, .NET Framework ≥ 4.8) runs as a Windows
  service on the shop's existing **print server**, where the label connector already runs.
  - **One cashbox** for the shop, with **one queue per register** (one queue = one cash register in the RKSV sense, with
    its own Kassen-ID, receipt chain and DEP).
  - **One SCU**: A-Trust cloud signature (`fiskaltrust.SignatureCloud` / a.sign RK HSM), configured once and used by all
    queues. The maintainer configures cashbox, queues, SCU and the REST helper (R3) in the fiskaltrust portal
    (portal.fiskaltrust.at).
  - KILIAN never talks to the middleware directly; the connector on the print server relays (R2).
- **Rationale**:
  - The maintainer's decision (spec Clarifications, revised). The Launcher 2.0 README says only the German and Italian
    markets can use it; the architecture page says "Austria and France continue to use Middleware version 1.2".
  - On Windows, 1.x is the setup fiskaltrust mainly supports for Austria. On Linux it would need Mono plus a REST helper.
  - The print server is always on and already holds a KILIAN-authenticated connector with an outbound relay, so no inbound
    port and no new Azure resource are needed.
  - The SCU is a cloud HSM, so the middleware's only hardware dependency is internet access, which the shop needs anyway.
- **Consequences**:
  - If the print server is off, nothing can be signed. Selling continues with outage receipts (R6).
  - The middleware's SQLite queue database lives on the print server, about 8–10 KB per receipt. KILIAN keeps its own copy
    of every response (R5) and exports the DEP (R9), so losing the print server never loses data KILIAN has received.
  - The fiskaltrust "Helipad" helper uploads the queue data to fiskaltrust (the default).
- **Later**: when Launcher 2.0 supports Austria, only the connector's local endpoint changes. The PosSystem API v2 is the
  same locally and in the cloud (R3).
- **Alternatives considered**:
  - *fiskaltrust CloudCashbox* (`possystem-api.fiskaltrust.eu/v2`): nothing to host, but the maintainer prefers the
    self-hosted middleware.
  - *Self-hosting 1.x in Azure* under Mono: an always-on Container App (~€13+/month), persistent storage for SQLite, and a
    combination fiskaltrust does not mainly support.
  - *Middleware on each counter computer*: one launcher per register means one cashbox each, more installs, and
    signing depends on every terminal.

## R2. Signing path: KILIAN → connector → middleware

> **Superseded by R26 (2026-12-04).** An in-process `FiscalSigningWorker` calls the cloud cashbox directly; the `next`/`result` logic stays, the relay, doorbells and connector hop go. Kept as history.

- **Decision**: a **pull per queue**, woken by a doorbell.
  1. Every recorded transaction gets a `FiscalReceipts` row with status `Pending` in the same database transaction (R5).
     After the commit, KILIAN sends the doorbell `{ "kind": "sign", "queueId": "…" }` to the middleware installation's
     Web PubSub user `middleware-<id>` (R13).
  2. The middleware installation runs one worker per queue. On a doorbell, on start, after a reconnect, and on its own
     retry timer while work is unfinished (R6), it calls `POST /api/fiscal-connector/queues/{queueId}/next`. KILIAN
     answers with the oldest pending request of that queue (the exact JSON body to send, and the `x-operation-id`), or
     `204`.
  3. The installation posts the body unchanged to the local middleware (R3) with the cashbox headers from its own
     configuration. It returns the middleware's response body and HTTP status unchanged with
     `POST /api/fiscal-connector/requests/{operationId}/result`.
  4. KILIAN validates and stores the response (R5) and marks the row signed. Then it either answers `next` again with the
     following request, or ends with `204`. The connector repeats until `204`.
- **Rationale**:
  - **Ordering**: fiskaltrust requires late-signed receipts to arrive in ascending `cbReceiptMoment` order, and the chain
    follows arrival order. Only one request per queue is ever in flight, and KILIAN always hands out the oldest pending
    one, so the order is the per-register `Number` order (010 FR-031).
  - **Catch-up after an outage** needs no scheduler in KILIAN. The app scales to zero, so a KILIAN-side worker would run
    only while a user keeps it awake. The connector drives the catch-up and wakes KILIAN while doing so.
  - **The connector holds no fiscal logic.** KILIAN builds every request (case codes, items, amounts) and interprets every
    response, so all mapping is unit-tested on Linux and the connector stays a pipe.
  - The same identity, relay and job pattern as the printer installations are reused (006 R1, R2; 011 R1, R2, R5).
- **Latency**: two relay hops plus one local HTTP call. The middleware answers in about 0.3–1 s with the cloud SCU, and the
  Web PubSub doorbell takes < 100 ms. So the 3 s budget of FR-021 holds in normal operation (verified in spike S1).
- **Alternatives considered**:
  - *KILIAN pushes complete requests in the doorbell*: Web PubSub messages are fire-and-forget, and ordering and retries
    would need acknowledgements anyway.
  - *The connector polls KILIAN every minute*: keeps the app awake 24/7 (006 R1 cost argument).
  - *A tunnel or Azure Relay to the middleware port*: €9/month per listener, and it would expose the middleware's API to
    the cloud.

## R3. Local interface to the middleware

> **Superseded by R26 (2026-12-04).** The PosSystem API v2 is now called in the cloud (`possystem-api.fiskaltrust.eu/v2`); no LocalPosSystemApi helper, no v0 fallback, credentials in Key Vault instead of DPAPI. Kept as history.

> **Recorded by spike S1 on the cloud sandbox (2026-12-09, T118)**, so the idempotency facts below now hold for the cloud API: `POST /echo` answers **201**; `POST /sign` answers **201** on first send, **200** on a replay of the same `x-operation-id` with an identical body (same response body, 134 ms), and **409** for the same id with a changed body (problem body, `detail` "The operation body does not match the stored operation.", 123 ms). The queue is chosen by `ftQueueID` in the body (two queues on one cashbox worked). Every request carried `x-operation-id`, also `echo` and `journal`. Fixtures: `backend/tests/Fixtures/fiskaltrust/`.

- **Decision**: the **PosSystem API v2**, served locally by the helper package
  **`fiskaltrust.Middleware.Helper.LocalPosSystemApi`**, which the maintainer adds to the cashbox in the portal.
  - Endpoints: `POST {base}/v2/echo`, `POST {base}/v2/sign`, `POST {base}/v2/journal`.
  - Headers: `x-cashbox-id`, `x-cashbox-accesstoken`, `x-possystem-id`, and `x-operation-id` (a UUID per operation).
  - Idempotency: the same `x-operation-id` with the same body returns the stored result (`200` replay, `201` new). The
    same id with a different body returns `409`. A repeated in-flight request blocks until the first one finishes.
  - The `base` URL is configured in the connector (`Fiscal:BaseUrl`, for example `http://localhost:1500/kilian`).
  - The queue is selected in the request body by `ftQueueID` (one helper per cashbox). If the helper instead exposes one
    URL per queue, the connector's `Fiscal:Queues` map (`queueId → url`) is used. Both are supported; spike S1 decides the
    default.
  - The x-possystem-id is a POS system registered by the maintainer in the portal, set in the connector configuration.
- **Fallback**: if the helper does not run with the Austrian 1.x queue (spike S1), use the **v0 REST helper**
  (`http://[url]/json/v1/[echo|sign|journal]`) and the v0 cases of the migration guide (R4, column "v0"). The fallback
  costs one mapping table in KILIAN, selected by the middleware installation's reported API version. v0 has no `x-operation-id`:
  idempotency then relies on the ReceiptRequest flag (R5).
- **Rationale**:
  - v2 is the documented target: the Austria overview marks v0 WCF/REST as deprecated in favour of v2.
  - v2 matches the cloud API, so moving to CloudCashbox or Launcher 2.0 later changes only the URL.
  - Its `x-operation-id` gives safe retries.
- **Credentials**: `x-cashbox-id` and `x-cashbox-accesstoken` live only in the connector configuration, protected by DPAPI
  (machine scope). `install.ps1 -ConfigureFiscal` prompts for them. KILIAN never sees them (spec FR-008).

## R4. Mapping KILIAN transactions to receipt requests

Built by `FiscalRequestBuilder` (pure, unit-tested with a JSON fixture per case). Values are v2 (`0x4154_2000_gggg_txcc`).
The v0 column comes from the migration guide and is used only by the fallback (R3).

| KILIAN | ftReceiptCase v2 | v0 | Items |
|---|---|---|---|
| Sale (positive or mixed) | `0x4154_2000_0000_0001` | `0x4154_0000_0000_0001` | one charge item per line, cash pay item(s) |
| Sale with return lines | same case; return lines carry the charge-item return flag `0002` | same, no v0 flag | negative quantity and amount |
| Cancellation | `0x4154_2000_0004_0001` (IsVoid), `cbPreviousReceiptReference` = original transaction id | void flag `…0004_0000` | original lines negated, charge items with IsVoid `0001` |
| Deposit | `0x4154_2000_0000_0002` (payment transfer) | `0x4154_0000_0000_000A` | charge item `0x4154_2000_0000_00A8` (cash transfer, not taxable) `+amount`; cash pay item `+amount` |
| Withdrawal | `0x4154_2000_0000_0002` | `0x4154_0000_0000_000B` | charge item `…00A8` `−amount`; cash pay item `−amount` |
| Start receipt | `0x4154_2000_0000_4001` | `…0003` | none |
| Null receipt (test, end of outage) | `0x4154_2000_0000_2000` | `…0002` | none (empty arrays) |
| Monthly receipt | `0x4154_2000_0000_2012` | `…0005` | none |
| Yearly receipt | `0x4154_2000_0000_2013` | `…0006` | none |
| Stop receipt | `0x4154_2000_0000_4002` | `…0004` | none |
| Late signing | the case above with gggg `0001` | `…0001_0000` | as the original |

**Charge items**:

- `Quantity` = count;
- `Amount` = gross line total after line discount and distributed transaction discount (010 R15: per-rate sums identical);
- `Description` = copied article name;
- `ProductNumber` = article number;
- `VATRate` = stored percentage;
- `ftChargeItemCase` = `0x4154_2000_0000_001V`: service type 1 (delivery of goods); V from the tax rate's RKSV category
  (R16): normal 3, reduced-1 1, reduced-2 2, zero 7, special 4.
- The discount is folded into `Amount`; separate discount items are not used. The receipt shows the discount in KILIAN's
  own layout (R10).

**Pay items**:

- cash `0x4154_2000_0000_0001` with `Amount` = `Given` (or the cash part `Amount` when nothing was entered), only when
  the transaction has a cash part (`PaymentMethod` cash or cashAndCard, 013 R6);
- change `0x4154_2000_0020_0001` (IsChange) with `−Change`;
- card (013): one pay item `0x4154_2000_0000_0002` (non-cash) with `Amount` = `CardAmount` and `Description` = "Karte"
  (R22). A cancellation of a card sale carries the negated `CardAmount`;
- a negative total gives one negative cash item (013: payouts are cash only).

**Common fields**:

- `ftCashBoxID` (revised 2026-12-04): the frozen body keeps the placeholder `00000000-0000-0000-0000-000000000000`; the `FiscalCloudClient` replaces it by the cashbox id from the configuration (Key Vault) when sending, so the database never holds the cashbox id (R26, FR-008); `ftQueueID` = the register's queue
  id;
- `cbTerminalID` = register id; `cbReceiptReference` = transaction id; `cbReceiptMoment` = `RecordedAt` (UTC); `cbUser` =
  not sent (data minimization).

**Open for spike S1** (2026-12-02, from the provisional fixtures in `backend/tests/Fixtures/fiskaltrust/README.md`):
the Austrian receipt-case flags read from the docs list `0002` as *training* and `0100` as *return* at receipt level; the
charge-item flag table could not be read. The builder keeps `0002` on return charge items until S1 confirms or replaces
it. The README lists 14 further points for S1 to check (lookup flag `8000`, text signature format/type, QR field
numbering of the certificate serial, monthly/yearly due bits, journal shapes).

**Validation**:

- `sum(charge items) = sum(pay items)` (`Given − Change + CardAmount = Total`), checked before storing the request;
- the builder refuses a sale line without RKSV category (`missingRksvCategory`); FR-016 prevents this from the start
  receipt on.

## R5. Fiscal receipt lifecycle, ordering and idempotency

- **Decision**: one row per transaction in **`FiscalReceipts`** (data-model), keyed by `TransactionId`.
  - **Recorded with the transaction**: the sale, cancellation, cash movement and special-receipt recorders insert the row
    in their existing database transaction. It holds `Status = Pending`, the complete request JSON (`RequestBody`), the
    `OperationId` (= transaction id) and `QueueId`. The request is frozen here and never rebuilt. The same body is
    therefore resent on every retry, as v2's `409` rule requires.
  - **Order**: `next` returns the pending row of the queue with the smallest `Number` whose `Status = Pending`. While a row
    is handed out (`HandedOutAt` within the last 30 s), `next` returns the same row. The connector does not overlap, but a
    retry after a lost answer must get the same request.
  - **Result**: a conditional update `WHERE Status = Pending AND OperationId = @op`. KILIAN parses the response:
    - `ftReceiptIdentification` (Belegnummer);
    - `ftCashBoxIdentification` (Kassen-ID; it must equal the register's stored Kassen-ID once known, else the result is
      refused and logged as an error);
    - `ftState`;
    - `ftSignatures`, of which it keeps all and extracts the QR item (`ftSignatureFormat 0x03`, type `0x4154…0001`);
    - `ftReceiptMoment`.

    It stores `ResponseBody` verbatim, sets `Status` to `Signed` / `SignedLate` / `DeviceFailed` (R6), and updates the
    register's fiscal state (`RegisterFiscalStates`) in the same transaction.
  - **Immutability**: once not pending, a row is never changed except for the check stamps of start and yearly receipts
    (R8). There is no delete.
- **Retries**:
  - A connector that lost KILIAN's answer to `result` posts it again; the second post matches no row and answers `200`
    (already stored, same body hash) or `409` (different body).
  - A connector that lost the middleware's answer resends the same request with the same `x-operation-id` and gets the
    stored response back (`200` replay).
- **Why a separate table**: `RegisterTransactions` stays immutable (010 FR-030). Signing results arrive later and once,
  which a 1:1 insert-then-complete row expresses without touching the journal.
- **Alternatives considered**:
  - *Columns on `RegisterTransactions`*: breaks its immutability and its use as the ETag-free journal.
  - *Rebuilding the request at send time*: a changed company setting or tax category would change the body between
    retries (`409`).

## R6. Outages

> **Revised 2026-12-04**: "middleware" below means the fiskaltrust cloud cashbox, and "the connector" means the in-process `FiscalSigningWorker` (R26). The rules, flags and receipts are unchanged. "Middleware unreachable" is now **fiskaltrust not reachable**: no network route, timeout, TLS failure or HTTP 5xx; an HTTP 401/403 (credentials rejected) is treated the same way for signing and additionally shown in the status (R26). HTTP 429 (burst limit) is a back-off case, not an outage by itself; the 3 s mark still applies to the waiting receipt.

Two kinds, both recorded in **`FiscalOutages`** (one open outage per register at a time).

1. **Signature device failed** (the middleware answers, SCU unreachable):
   - The response has `ftState & 0x02` and a QR signature item with caption `Sicherheitseinrichtung ausgefallen`, whose
     data holds the failed-signature value.
   - The row becomes `DeviceFailed`, the outage opens with `Kind = DeviceFailed`, and the receipt prints the returned
     item unchanged (spec FR-017). fiskaltrust's queue runs a circuit breaker and makes no further SCU calls until a zero
     receipt.
   - **End**: a null receipt (spec FR-019, user-triggered or before a day closing). Its response contains no `0x02`, plus
     a text signature `Sammelbeleg` with `von … bis …`. It closes the outage (`EndedByTransactionId`). A null receipt still
     answered with `0x02` leaves the outage open.
   - GEN-FS recommends ending manually rather than in a loop, which is why there is no automatic retry timer for this kind.
2. **fiskaltrust not reachable** (was: middleware unreachable; no route to the cloud cashbox, no answer in time, or credentials rejected):
   - Detection: no result within **3 s** of recording, measured by the request that waits for the receipt (R12), or the
     worker's cloud call failing (connect or response timeout 10 s, no 2 s local timeout any more).
   - The row stays `Pending` and gets `OutageReceiptAt` (printed as outage receipt). An outage with
     `Kind = MiddlewareUnreachable` opens if none is open.
   - The receipt is rendered with "Sicherheitseinrichtung ausgefallen" in place of the QR, with all other content, and is
     printed **twice**: the customer copy, and one marked "ZWEITSCHRIFT – aufbewahren" (fiskaltrust GEN-FS: the POS
     prints its own receipt and a copy and keeps the copy; RKSV § 17 Abs 5).
   - **Catch-up**, worker-driven (R26): the `FiscalSigningWorker` retries with back-off 30 s → 5 min while rows are
     pending (a recovery poll that runs only while pending rows exist), pacing itself below fiskaltrust's burst limit. For each pending row it first resends the **original** request (same operation id):
     - If the middleware answers `200` (it had signed it before the timeout), the stored response is the real signature
       and the row becomes `Signed`. The printed outage receipt stays as it is, and later copies show the signature.
     - If the middleware answers `201`, it signed it now. Those rows had `OutageReceiptAt` set, so KILIAN must not accept
       an in-time signature for them. To prevent that, KILIAN hands out outage rows in **late mode**: once
       `OutageReceiptAt` is set, `next` returns a second request built with the late-signing flag (gggg `0001`), the
       original `cbReceiptMoment`, and the operation id `UUIDv5(transactionId, "late")`.
     - Before the late request, KILIAN asks the middleware once with the ReceiptRequest flag (gggg `8000`, operation id
       `UUIDv5(transactionId, "lookup")`) whether the original reached it. If it did, the stored response wins (`Signed`,
       request `lookup`), and no late request is sent.
   - When all outage rows are signed, KILIAN creates the closing **null receipt** automatically. Its text signature is
     `Ausfall-Nacherfassung`. The outage ends.
   - Spike S1 verifies the lookup answer, both when the receipt is found and when it is not.
3. **48 hours**:
   - KILIAN computes `now − StartedAt > 48 h` for an open outage. The queue also reports `0x04`, which KILIAN stores, but
     the time rule works even without responses.
   - The warning of spec FR-020 shows until "Ausfall gemeldet" is recorded on the outage.
- **Alternatives considered**:
  - *Blocking sales during an outage*: forbidden by the spec and unnecessary under § 17 RKSV.
  - *Sending the late request directly*: risks signing twice when the original did arrive.

## R7. Special receipts and the transaction-type rule

- **Decision**: special receipts are **`RegisterTransactions`** with new kinds:
  - `Start = 5`, `Null = 6`, `Monthly = 7`, `Yearly = 8`, `Stop = 9`;
  - `Amount = 0`, no lines, `DayId = NULL` (new: `DayId` nullable only for kinds 5–9, by `CHECK`);
  - the next `Number` under the state lock, `BalanceAfter` = the current balance.

  They do not touch `OpenDayId`, so they neither open nor require a business day (spec FR-004). Since 2026-12-02 they are
  listed only in the register's "Fiskalisierung" tab (`GET /api/registers/{id}/fiscal/special-receipts`), not in the day
  closing review of feature 014 (research R25). Day figures ignore them.
- **Transaction-type rule** (spec FR-001, FR-002):
  - The database already allows lines only for kinds 1–2 (010 `CHECK`s), and the endpoints are separate per kind. The data
    interface therefore cannot mix types.
  - The cash movement and special-receipt endpoints take no `lines`; any extra property is refused by the strict JSON
    reader (`unknownProperty`), as in 010 `JsonBody`.
  - The frontend disables "Einlage", "Entnahme" and "Nullbeleg" while `basket.lines.length > 0` and ignores scans while
    one of their dialogs is open (`useScan` paused).
- **Due monthly and yearly receipts**:
  - The rule is calendar-based. Before recording any transaction or closing of a register in operation, KILIAN checks
    `LastPeriodReceiptMonth` (in `RegisterFiscalStates`). If it is earlier than the previous calendar month (Vienna), it
    records the missing monthly receipts first, one per month, in the same locked transaction; December's is the yearly
    receipt.
  - **At a day closing on the last calendar day of a month**, the closing also records the receipt for the current month.
  - **Card payments (013, R22)**: the check runs when a card payment starts (before the amount is sent) and again when
    the settled sale is recorded. A payment started at 23:59 on 30 November and settled at 00:01 is recorded on
    1 December, so the November receipt is recorded first and the sale follows it, although the sale counts on the
    business day of 30 November (013 R5).
  - This follows § 3 Z 16 and the WKO guidance (yearly receipt by 31 December, checked by 15 February).
  - The queue's `ftState` monthly or yearly due bits (documented as `0x200`/`0x400` on the ftState page but `0x10`/`0x20`
    in data-structures) are stored for diagnostics and not relied on.
- **Start receipt**: allowed once (unique filtered index on kind 5 per register). It requires:
  - a connected queue;
  - a receipt printer;
  - complete company data;
  - an RKSV category on every active tax rate;
  - and the "Signaturerstellungseinheit registriert" step.
- **Stop receipt**:
  - allowed once, with no open day, typed confirmation (the register name);
  - sets the register inactive and `FiscalStatus = Stopped`;
  - after it, every transaction is refused (`registerStopped`), and the register can no longer be reactivated (409).

## R8. FinanzOnline guide and status values

> **Revised 2026-12-04 (R26)**: the connection check is a direct cloud call. How the Kassen-ID can be read **before** the start receipt (a journal, the echo, or only the portal) is open until spike S1; if the cloud API does not reveal it, the connect form gains a "Kassen-ID" field (copied from the portal, checked against the format and against the first response, a mismatch refuses the result) and the guide's FinanzOnline step 2 uses it.

> **S1 result (2026-12-09, T118).** What the recorded data shows, and what it does not:
> - **Shown**: the status journal (`POST /journal`, `ftJournalType 0x4154_2000_0000_1000`) answers **200** with `QueueATList` (one entry per queue) and `SignaturCreationUnitATList`. `QueueATList[0].CashBoxIdentification` is `fiskaltrust2` (the Kassen-ID), next to `ftCashNumerator`, `ftCashTotalizer`, `LastSignatureHash`, `LastSignatureZDA` (`AT100`), `LastSignatureCertificateSerialNumber` and the failure counters. `EncryptionKeyBase64` is in the same entry, in clear: KILIAN must never store or log the journal body (the fixture has it redacted). Every `sign` response, the start receipt's included, carries `ftCashBoxIdentification` `fiskaltrust2`, equal to the journal value. The echo (`201`) returns only the message, no Kassen-ID.
> - **Not shown**: whether `CashBoxIdentification` is already filled **before** the start receipt. The script sent the journal only after the start receipt and 20 other receipts, so the capture cannot say. The same holds for the certificate serial: after signing it is in `LastSignatureCertificateSerialNumber` (and in QR field 11); the SCU entry of the journal had `SN`, `ZDA` and `CertificateBase64` all `null` even after signing, so the SCU list is no source for it.
> - **The start receipt does not carry a QR item** in the sandbox. Its response has one text item `Decision 32` ("Sign: False Counter:False"), `ftStateData.AT.Exception` `A1` and no serial. The first QR code, and with it the serial in field 11, comes with the first signed receipt (the sale, the null receipt). So "the certificate serial from the start receipt's QR data" above is wrong for the sandbox; read it from the first receipt that has a QR item, or from `LastSignatureCertificateSerialNumber` of the journal. Whether the production cloud start receipt differs is unknown.
> - **Consequence**: the Kassen-ID is read reliably after the start receipt (journal and every response). Whether the connect form needs a "Kassen-ID" field depends on one more check: call the status journal on a **fresh queue before any receipt** and see whether `CashBoxIdentification` is there. The connection check reads `QueueATList[].CashBoxIdentification` of the entry whose `ftQueueATId` is the entered queue (corrected 2026-12-27: it had read a top-level `ftCashBoxIdentification`, which the cloud does not send). If the journal is empty before the start receipt, the "Kassen-ID" field of the note above is needed.

- **Decision**: KILIAN reads the values the guide shows from the middleware and stores them on the register.
  - **Kassen-ID** (`ftCashBoxIdentification`): from the connection check (R3 echo, then the journal "Status Information
    QueueAT", `ftJournalType 0x4154_2000_0000_1000`) and confirmed by every response.
  - **Certificate serial number**: field 11 of the start receipt's QR data (`_R1-…_<Zertifikat-Seriennummer>_…`). Before
    that, it comes from the status journal if it is reported there; the guide then shows "erscheint nach dem Startbeleg".
  - **AES key**: not read. The guide points to the fiskaltrust portal (spec FR-009).
- **Steps** are stamps (`…At`, `…ById`, `…ByName`):
  - on `FiscalSettings`, for the shared SCU;
  - on `Registers`, for cash register registration and deregistration;
  - on the start receipt's and yearly receipts' `FiscalReceipts` rows, for the BMF app checks.

  Marking a step is idempotent and recorded in history.
- **Deadlines shown** (info texts, not enforced):
  - start receipt check right after registration;
  - yearly receipt check by 15 February of the following year;
  - outage report after 48 h.
- Spike S1 confirms which values the status journal contains.

## R9. DEP export

> **Revised 2026-12-04 (R26).** KILIAN calls the cloud journal endpoint itself (`POST {base}/journal`, DEP-7 journal type probably `0x4154_2000_0000_1002`, **unconfirmed**) and streams the gzip into `FiscalExports.Content`; there is no `export` doorbell or connector upload. **Conditional**: spike S1 (T118) checks whether the cloud API serves the DEP. The OpenAPI reference lists only `GET /journal/OperationItem/{Id}`, and the documented route is the export in the fiskaltrust portal. **If S1 shows the cloud API cannot serve it**, T125 builds the fallback instead: the tab's "DEP-Export" section links to the fiskaltrust portal export, explains the steps, and offers "Als exportiert markieren" (a `FiscalExports` record with period, person and status `ExternalPortal`, no content), which also resets the quarterly reminder. Spec FR-053 and Story 7 scenario 4 then read "offered as a download from the portal". The original text below describes the relay version.

> **S1 result (2026-12-09, T118): the cloud API does not serve the DEP-7 journal in the sandbox.** `POST /journal` with `ftJournalType 0x4154_2000_0000_1002`, `ftQueueID`, `ftCashBoxID` and `From`/`To` (ISO 8601 UTC) answered **HTTP 500** `{"type":"https://tools.ietf.org/html/rfc9110","title":"Error","status":500,"detail":"Unhandled error while processing request."}` on all three variants (today on queue 1, the last 7 days on queue 1, the last 7 days on queue 2), within 104 to 188 ms. The status journal (`…1000`) on the same cashbox, headers and queue answers 200, so credentials and the endpoint work. **Outcome: T125 implements variant B, the portal fallback**, until fiskaltrust confirms the DEP-7 call. Open question for fiskaltrust support: "Does `POST /v2/journal` on the CloudCashBox (Austria) serve the DEP-7 export, with which `ftJournalType` and which request fields (`From`/`To` format, queue), and does it need an additional product or entitlement? Our call with `ftJournalType 0x4154200000001002` answers 500 'Unhandled error while processing request' in the sandbox, while `0x4154200000001000` answers 200." If they confirm a working call, variant A becomes a later change.

- **Decision**: "DEP exportieren" asks the middleware installation for the queue's journal.
  - The request is `POST /v2/journal` with the RKSV DEP-7 journal type; the value is confirmed in spike S1 (v0
    `ftJournalType` for AT DEP export), and the journal is filtered by period.
  - The connector streams it gzip-compressed to `PUT /api/fiscal-connector/exports/{exportId}/content`.
  - KILIAN stores it in **`FiscalExports.Content`** (`varbinary(max)`, gzip): about 3 MB for a quarter of 150
    receipts/day.
  - The browser downloads it once ready (poll `GET …/exports/{id}`, then `GET …/exports/{id}/content`, file
    `DEP7_{Kassen-ID}_{from}_{to}.json`).
  - Content is removed 7 days after creation; the export record stays (spec FR-052).
- **Reminder**: the last export with `Status = Ready` is older than 92 days → reminder in the tab and on the admin tile
  (§ 7 Abs 3 RKSV, quarterly external backup).
- **Rationale**:
  - The middleware holds the authoritative DEP.
  - The fiskaltrust portal export needs a PosArchive product, which the maintainer does not plan.
  - KILIAN's own `FiscalReceipts` copy is a second, independent record but not in DEP-7 format.
- **Alternative considered**: *building DEP-7 from KILIAN's stored responses*: possible (all fields are in the QR data),
  but it duplicates the middleware's job and risks format errors. Kept as a fallback if the journal call fails in spike S1.

## R10. Receipt rendering (KILIAN, printer-independent)

- **Decision**: KILIAN renders each receipt as a **1-bit image 576 px wide** (72 mm printable at 203 dpi, 80 mm paper), as
  006 renders labels (006 R4).
  - **Text**: a bundled bitmap font, **Spleen 12×24** (BSD-2), regular and bold, Latin-1 plus `€`. That gives 48 columns,
    and the double-height variant is used for the total. Characters outside the font print as `?` (spec edge case).
  - **Layout**, top to bottom:
    1. logo;
    2. company name (bold), address, UID, contact lines, header text;
    3. receipt title;
    4. register name and Kassen-ID;
    5. Belegnummer, date and time;
    6. lines: name (wrapped), then `count × unit price`, the amount right-aligned, and the tax marker `A/B/C/D/E`;
    7. line discounts;
    8. subtotal, transaction discount, **total** (double height);
    9. payment parts (013): "Bar {Betrag}" with "Gegeben" and "Rückgeld"; "Karte {Betrag}" with the SumUp transaction
       code and "{Marke} •••• {letzte 4}" when known; on a card cancellation "Karte −{Betrag} (Erstattung)" with the
       original's code and card; a negative total as "Auszahlung" (cash only);
    10. tax table: marker, rate, net, tax, gross;
    11. signature block (QR and caption, or failure text) — between the pay block and the footer, as fiskaltrust asks;
    12. text signatures returned by the middleware (`Startbeleg`, `Monatsbeleg …`, `Sammelbeleg …`);
    13. footer text.
  - Copies have "BELEGKOPIE" in a bordered band at the top and the bottom; Zweitschriften have "ZWEITSCHRIFT – aufbewahren".
  - **QR**: the RKSV string from the signature item, encoded with **`Net.Codecrete.QrCodeGenerator`** (MIT, managed, no
    native code). It uses error correction level M and a module size of 4 dots (0,5 mm). That gives about 37 mm for
    typical RKSV data (version 9–10, 53–57 modules), centered.
  - **Logo**: stored already as a 1-bit bitmap, at most 576 × 200 px, ≙ 72 × 25 mm (R15).
- **Snapshot**: the rendering inputs are the transaction and lines, the `FiscalReceipts` response, and the
  **`CompanyProfileVersions`** row referenced by the fiscal row (R15). The register name is copied into `FiscalReceipts`.
  Any copy reproduces the original byte for byte, apart from the copy band (spec FR-024).
- **Output**: one PBM per receipt (`P4`), gzip in the job document. Golden PBM files per receipt type in
  `Kilian.Api.UnitTests/Receipts/Golden`.
- **Rationale**:
  - The printer stays a dumb raster sink, as with labels, so the TSP143 generation (II, III or IV) does not matter.
  - Umlauts and `€` do not depend on printer code pages.
  - Golden tests run on Linux.
  - A bitmap font avoids a rendering library: no SkiaSharp native assets in the container, and no ImageSharp licence
    question.
- **Alternatives considered**:
  - *StarLine/ESC-POS text mode with printer fonts*: smaller jobs and sharper text, but code pages for `€` and umlauts
    differ by model and emulation, the QR command needs model support, and output could not be golden-tested in KILIAN.
  - *SkiaSharp*: native library and TrueType rendering, more than this needs.
  - *QRCoder*: also fine; Codecrete is smaller and has no `System.Drawing` paths.

## R11. Star TSP143 encoding (connector)

- **Decision**: a new **`StarRasterEncoder`** in the connector turns the PBM into one Star Graphic mode stream:
  1. initialize;
  2. enter raster mode;
  3. set page length 0 (continuous);
  4. one raster transfer per line (`b n1 n2` + 72 bytes);
  5. feed to the cutter;
  6. the cut command;
  7. exit raster mode.
  - The stream is written RAW through the existing `IRawPrinter` (winspool) to the printer's Windows queue, as for the LW450.
  - Paper width 576 dots; an image wider than 576 is refused (`failed` / `printerError`).
- **Exact bytes**: fixed by **spike S2** with the shop's TSP143 and Star's "StarPRNT / Star Graphic Mode Command
  Specifications". The spike prints a calibration PBM through the connector's `--file` mode (006 R5), records the byte
  stream as golden output, and confirms:
  - the RAW datatype through the Star TSP100 driver queue;
  - the cut;
  - umlauts as pixels;
  - QR scan with the BMF app;
  - the spooler status flags for offline and paper out.
- **Fallback** if the Star driver does not pass RAW data: install the printer with the Windows "Generic / Text Only" driver
  on the USB port (RAW passes unchanged). The spike checks this as well.
- **Rationale**:
  - The TSP100 series includes graphic-only models (TSP143/TSP143II futurePRNT). Raster is the one mode every generation
    supports.
  - The emulation article shows TSP100III also has StarLine and ESC/POS, which raster does not need.

## R12. Receipt printers on feature 011's printer management

- **Decision**: no print stations, and no printer admin of this feature's own. Receipt printers are feature 011 printers
  ([011 research](../011-printer-selection/research.md) R1–R10), with these additions:
  - **Model and type**: `PrinterModel` gains **`TSP143 = 1`**, and `PrinterType` gains **`Receipt`** ("Bondrucker").
    `PrinterModels.TypeOf(TSP143) = Receipt`. Feature 011's default logic already filters by type: `labelModels` in
    create and delete, so a TSP143 never becomes or blocks the default. "Set default" gains the check `notLabelPrinter`
    (409) for a receipt printer, and the database gets `CHECK (IsDefault = 0 OR Model = 0)` (data-model).
  - **Status texts**: the reported status `noLabels` stays one value. The frontend shows it as "Kein Papier" for type
    `Receipt` and "Keine Etiketten" for `Label` (one text map keyed by type). The TSP143 status mapping is the 011 R4
    table, confirmed in spike S2 (paper out, cover open → `error` with message, USB pulled → `switchedOff`).
  - **Jobs**: feature 011's `LabelPrintJobs` becomes **`PrintJobs`**, with:
    - `Kind`: `Labels 0` (existing rows), `Receipt 1`;
    - `Document`, the gzip job document for receipts;
    - the same lifecycle, timeouts and per-printer routing (011 R7: fetch and result only from the installation whose
      assertion names `PrinterId`, else 410).
  - **Doorbell and endpoints** are unchanged: the doorbell goes to `printer-<id>`, and the connector uses
    `GET /api/printer-connector/jobs/{id}` / `POST …/result`. The job document gains `kind` and, for receipts, `pages`
    (PBM) and `documentName`.
  - **Queue entries**: the spooler document name becomes `KILIAN <jobId> <labelCount>` for labels, as in 011, and
    `KILIAN <jobId> B <Belegnummer> <Kassa>` for receipts. The connector parses either form. `QueueEntry` gains `receipt`
    (`"Beleg ft1A3#42 – Kassa 1"`) next to `labelCount`; exactly one is set. Clearing the queue (011 R6) works unchanged.
  - **Model check in the connector**: each installation's configuration names its printer model (`Printer:Model`,
    `LW450` or `TSP143`, written by `install.ps1 -Model`). A job whose kind does not fit the model fails with
    `printerError` (format mismatch, as in 006).
- **Register field** (spec FR-043):
  - `Registers.ReceiptPrinterId uniqueidentifier NULL`, FK → `Printers` `NO ACTION`.
  - Validation: the printer exists (`printerNotFound`) and has type `Receipt` (`notReceiptPrinter`). Its status does not
    matter (an unavailable printer can be chosen).
  - The change is recorded in the register's history (`receiptPrinter`, old and new name), with the register ETag.
  - **Deleting** a printer named by a register → 409 `usedByRegisters { names }`. The FK blocks it as a backstop; the check
    runs under feature 011's `printers` application lock, and the register update takes the same lock in shared mode, so
    a delete cannot slip between check and commit.
- **Receipt orchestration** (revised 2026-11-30, R23): the automatic print is started **by the server**, not by the
  browser, because feature 013 finalizes card sales without a screen (013 R5, spec FR-038).
  - The recording transaction inserts an automatic `ReceiptPrints` row (`Queued`); after the commit the in-process
    `ReceiptAutoPrinter` waits ≤ 3 s for the signature, renders (original, or outage original + Zweitschrift), inserts
    `PrintJobs` (`Receipt`), rings `printer-<id>`, and records the outcome (5 s fetch, 20 s result).
  - The browser only follows the outcome (`GET …/receipt-prints/{printId}`).
  - "Beleg drucken" stays `POST /api/pos/registers/{id}/transactions/{tid}/receipt-prints` with a client `printId`.
- **Availability** (spec FR-022a, FR-045):
  - The register list and the sales screen get `printerReady` = the 011 effective status of the register's printer is
    `ready`.
  - A receipt print to an unavailable printer (011 FR-020a) fails at once with `printerUnavailable` and the status, without
    a job row, and is offered again by "Beleg drucken".
- **Shared printers**: each installation already processes jobs strictly one after the other (011 single worker loop),
  so receipts of several registers on one printer never interleave (spec FR-025, SC-007).
- **Labels**: unchanged. `POST /api/label-prints` already refuses a non-label printer (`notLabelPrinter`, 011 R7), and the
  label dialogs list only label printers. A test asserts that a TSP143 is never offered (SC-009).
- **Alternatives considered**:
  - *A separate `ReceiptPrintJobs` table and connector endpoint*: duplicates 011's job lifecycle, routing and tests for
    one column of difference.
  - *Receipt printers outside "Drucker"*: two places to set up printers.

## R13. The middleware connection (spec FR-046 to FR-049)

> **Superseded by R26 (2026-12-04).** There is no middleware device, certificate, assertion audience, Entra key credential, Web PubSub user or page any more; a read-only status replaces it (R26). Removed by tasks T128 and T131–T133. Kept as history.

- **Decision**: the middleware connection is a **device of its own**, built on the same mechanics as a feature 011 printer
  device but not a printer.
  - **Data**: a single row `MiddlewareConnections` (fixed id, created by the migration) with the same certificate columns
    as `Printers` (`CertificateDer`, `CertificateThumbprint`, `CertificateNotAfter`, `CertificateUploadedAt`,
    `RowVersion`). A state row `MiddlewareConnectionStates` (`MiddlewareStatus`, `ReportedAt`, `RefusedAttemptAt`) is kept
    apart from the ETag, as with `PrinterStates`.
  - **Entra**: the certificate is one more `keyCredentials` entry on the shared connector app registration (011 R1), with
    `displayName = kilian-middleware-<id>`. Feature 011's desired-state writer (`PrinterKeyCredentials`, 011 R3) is
    extended to emit the printers' entries plus this one, under the same `printers` application lock. Otherwise a printer
    write would delete the middleware entry, and the reverse.
  - **Assertion**: every call carries `Kilian-Device-Assertion`, the same JWS as 011 R2 with these claims:
    - `sub` = the middleware connection id;
    - `aud` = `<KilianBaseUrl>/api/fiscal-connector`;
    - `x5t` = the stored thumbprint;
    - the same ±60 s and 120 s limits.

    The 011 assertion validator is generalized to take the expected audience and the certificate lookup. A printer's
    assertion has the audience `/api/printer-connector` and is refused on fiscal endpoints, and the reverse (spec FR-049).
  - **Certificate**: `install.ps1 -Middleware -MiddlewareId <id>` creates the certificate
    (`CN=kilian-middleware-<id>`, non-exportable, 2 years) and the service `KilianFiscalMiddleware` with its own virtual
    account and its configuration in `C:\ProgramData\KILIAN\Middleware\appsettings.json` (011 R9 pattern). The upload
    checks of 011 R10 apply, with the subject `CN=kilian-middleware-<this id>`.
  - **Web PubSub**: user `middleware-<id>`. Doorbells `sign`, `probe` and `export` go there. Presence works as in 011 R5:
    no connection → "Nicht verbunden". `CloseUserConnectionsAsync` runs on renew, withdraw and delete.
  - **Status** (spec FR-048): computed like 011's effective status:
    - `notSetUp` when there is no certificate;
    - `notConnected` when there is no Web PubSub connection;
    - else `connected`, with `MiddlewareStatus`, which the installation reports with
      `PUT /api/fiscal-connector/state { middleware: reachable | unreachable, api: v2 | v0, queues: [..] }` after each
      (re)connect and whenever the echo result changes. The installation echoes every 5 min while idle, which is local and
      costs KILIAN nothing.
  - **Endpoints**: admin side `GET /api/fiscal/middleware-connection`, `PUT …/certificate`, `DELETE …/certificate`,
    `GET …/history`. Connector side `/api/fiscal-connector/*` (contracts).
- **Rationale**: the spec answer A. It is the same security model as printers: no secret, immediate revocation through
  the per-call assertion, one Entra registration and no extra Graph permission. Printers and the relay cannot act for each
  other.
- **Alternatives considered**:
  - *The label printer's installation relays*: breaks 011's one-installation-per-printer rule, and renewing that printer
    would cut off signing (spec option B).
  - *A pseudo-printer*: it would appear in printer lists and dialogs (option C).

## R14. Connector program and configuration

> **Middleware parts superseded by R26 (2026-12-04).** The connector stays one program with the printer role only; `Connector:Role`, the "Middleware installation" bullet group, `Fiscal:*` configuration, DPAPI `fiscal.secrets` and the fiscal logs are removed (T134, T135). The printer installation part below is unchanged.

- **One program**: `Kilian.LabelConnector`, as on main, without the rename of the earlier plan. One installation is
  either a **printer installation** (011, now also for the TSP143) or the **middleware installation**, chosen by
  `Connector:Role = Printer | Middleware` in its configuration.
- **Printer installation**: feature 011 configuration plus `Printer:Model`. The `Lw450Encoder` serves `LW450`, and the
  new `StarRasterEncoder` (R11) serves `TSP143`. The job document's `kind` must match.
- **Middleware installation**:
  - `Fiscal:BaseUrl`, `Fiscal:Api` (`v2`/`v0`), `Fiscal:PosSystemId`, `Fiscal:TimeoutSeconds` (2), optional
    `Fiscal:Queues`;
  - the cashbox id and access token DPAPI-encrypted in `fiscal.secrets` next to its configuration (R3), written by
    `install.ps1 -Middleware -ConfigureFiscal`;
  - one fiscal worker per queue (R2), plus probe and export handlers.
- **The renaming of the earlier plan is dropped**: it would conflict with 011's service names, install paths and
  `uninstall.ps1 -Legacy`. A later cleanup may rename the project if wanted.
- **Logs**: Windows Event Log, shared source, every entry naming the printer or middleware id, as in 011. No receipt
  contents, amounts or credentials.

## R15. Company data and logo

- **Decision**:
  - **`CompanyProfile`** is a single row (id fixed) with name, street, postal code, town, country (default "Österreich"),
    UID, phone, e-mail, website, header and footer text, and logo (`LogoPbm varbinary`, width, height).
  - Every save writes a new immutable **`CompanyProfileVersions`** row. `FiscalReceipts.CompanyProfileVersionId` refers
    to the version current at recording (R10 snapshot).
  - History entity type `companyProfile`.
- **Logo conversion in the browser**:
  - The Admin picks a PNG, JPEG or SVG (≤ 2 MB). A canvas scales it to fit 576 × 200 px and converts to grey. Then it
    applies a threshold (default 50 %, slider in the dialog) with Floyd–Steinberg dithering optional (switch, default off
    for logos).
  - It shows the result in the receipt preview and uploads the 1-bit image as PBM (`image/x-portable-bitmap`, ≤ 15 KB).
  - The server validates the header, width ≤ 576, height ≤ 200 and the byte count.
- **Validation**:
  - name 1–100 characters, ≤ 2 lines;
  - street, postal code (4 digits for Austria, else 3–10) and town are required;
  - UID `^ATU\d{8}$` when the country is Austria (other EU formats accepted as free text, 2 letters + 2–12
    characters);
  - e-mail format;
  - header and footer text ≤ 200 characters, ≤ 4 lines.
- **Rationale**: no server-side image decoding library (Principle II). The preview matches the printed result exactly,
  because both use the same 1-bit image.

## R16. Tax rate RKSV category

- `TaxRates` gains `RksvCategory tinyint NULL` (`Normal = 1`, `Reduced1 = 2`, `Reduced2 = 3`, `Zero = 4`, `Special = 5`).
- The migration sets 20 → Normal, 10 → Reduced1, 13 → Reduced2 and 0 → Zero. Other rates stay unset. The admin tax rate
  form gains the field (required for active rates once any register is in operation).
- The tax marker on receipts follows the category (A = Normal, B = Reduced1, C = Reduced2, D = Zero, E = Special), as
  printed in the legend of the tax table.

## R17. Permissions

| Permission | Admin | User | Used by |
|---|---|---|---|
| `fiscal.manage` (new) | ✓ | – | "Fiskalisierung" tab, start and stop receipt, step stamps, outage report, DEP export |
| `printers.view` / `printers.manage` (new) | ✓ | – | "Drucker" admin section |
| `companyProfile.manage` (new) | ✓ | – | "Firmendaten" |
| `pos.sell` (existing) | ✓ | ✓ | null receipt, end-of-outage null receipt, receipt prints, receipt print reads |

The connector app role `LabelConnector` (011) is used by `/api/printer-connector/...` with the printer assertion only. (Until 2026-12-04 it was also used by `/api/fiscal-connector/...` with the middleware assertion, R13; those endpoints are removed, R26.) It is
deny-by-default, as in 006. The new read-only fiskaltrust status (R26) needs `fiscal.manage`.

## R18. Testing

- **Unit** (xUnit):
  - `FiscalRequestBuilder` against JSON fixtures per case, v2 and v0 (R4);
  - the response parser (signed, device failed, late, zero with `Sammelbeleg`, mismatching Kassen-ID);
  - the due-period rule (R7);
  - the outage state machine (R6);
  - the receipt layout as golden PBMs per type (sale with two rates and discounts, return, cancellation,
    deposit/withdrawal, start/null/monthly/yearly/stop, outage receipt and Zweitschrift, copy, long names, 100 lines,
    missing glyph);
  - the QR content round-trip (decode the rendered QR with a test-only decoder, `ZXing.Net`, test project only);
  - company profile validation and PBM checks.
- **Connector tests** (`Kilian.LabelConnector.Tests`; revised 2026-12-04):
  - `StarRasterEncoder` byte-exact golden streams (from spike S2);
  - the fiscal worker, DPAPI and middleware assertion tests are **removed** with the middleware role (T134). Their
    ordering, retry, replay and timeout cases move to the backend: `FiscalCloudClientTests` and
    `FiscalSigningWorkerTests` against a fake `HttpMessageHandler` (`200`/`201`/`409`/`401`/`403`/`429`/`5xx`, timeouts,
    `ftState` scenarios), plus a second-replica claim race (T119, T122).
- **Integration** (real SQL Server):
  - recorders insert pending rows;
  - `next` order and hand-out under two concurrent connectors;
  - result idempotency;
  - 3 s outage path and late-mode requests;
  - automatic closing null receipt;
  - monthly receipts on period change and at the closing of the last day;
  - start and stop rules;
  - assertion checks: only the printer assertion remains (expired, wrong printer, user token → 403); the cross-audience cases are removed with the middleware connection;
  - a receipt job fetched by another printer's installation → 410 (011 R7); a receipt printer refused in label prints; deleting a printer used by a register → 409;
  - the default printer never becomes a receipt printer (`notLabelPrinter` on "set default");
  - credentials never present (SC-008: grep stored rows and logs for the configured fake token).
- **E2E** (Playwright, image; revised 2026-12-04):
  - Feature 011's per-printer fake connector (`POST /api/test/printers/{id}/fake`, 011 R12) also serves receipt printers and records printed receipt pages; an in-process
    **`FakeFiscalCloud`** (an `HttpMessageHandler` behind `FiscalCloudClient`, E2E fence as 006, replaces `TestMiddleware` and `FakeMiddlewareConnector`) signs
    with a deterministic fake (Kassen-ID `KILIAN-TEST-1`, counter-based Belegnummer, fake QR data in RKSV syntax) and is switched by `PUT /api/test/fiscal-cloud` to
    `ok`, `deviceFailed`, `unreachable`, `credentialsRejected`; the printer fake is switched as before (`printerOffline`, `paperOut`).
  - The tests read the rendered receipts back as PBM and PNG artifacts.
  - Scenarios: one per user story, the 360 px layout of the new admin pages, and axe checks.
- **Sandbox, manual** (quickstart; revised 2026-12-04):
  - a fiskaltrust **cloud sandbox** cashbox (`possystem-api-sandbox.fiskaltrust.eu/v2`), no Windows machine;
  - the Python capture script `backend/tests/Fixtures/fiskaltrust/s1_cloud_capture.py` (credentials from environment
    variables) sends every receipt case and records the answers, then a dev KILIAN is run against the sandbox for the end-to-end stage;
  - sandbox signatures are **not fiscally valid**, so the BMF Belegcheck app is not meaningful there; QR checks happen
    in the go-live checklist against the production cashbox.

  This is spike S1, and it is repeated before go-live.
- **Go-live checklist**: spec FR-053, in [quickstart.md](./quickstart.md).

## R19. Spikes (before the dependent tasks)

| Spike | Question | Output |
|---|---|---|
| S1 fiskaltrust (rewritten 2026-12-04) | **Cloud sandbox** cashbox: availability for AT, which SCU, auth and headers, `x-operation-id` replay (`200`/`201`/`409`), queue selection by `ftQueueID`, ReceiptRequest lookup (found and not found), late-signing response, zero receipt texts, how the Kassen-ID can be read before the start receipt, DEP-7 journal over the cloud API, burst-limit response (429?), latency p50/p95 against the 3 s budget | Recorded request and response fixtures for the fake cloud handler; the open points of R26; the R8 and R9 values |
| S2 Star TSP143 | Raster bytes, RAW through the driver, cut, status flags, QR scan | Golden encoder stream, printer setup in the quickstart |

If S1 shows that the cloud cashbox is not available for Austria or cannot meet the budget, the maintainer decides again between the self-hosted middleware (R1–R3, history) and a different provider; nothing else of the spec changes.

## R20. Cost

- **No new Azure resource**.
- **Web PubSub Free**:
  - connections: one per printer installation (1–3 label, 1–3 receipt printers); the middleware installation is gone (2026-12-04), within the 20-connection limit (011 R5);
  - messages: per sale one print doorbell only (no fiscal doorbells any more), about 450 a day at three registers, within the
    20.000-a-day limit.
- **SQL storage**:
  - `FiscalReceipts` request plus response is about 3 KB per transaction, about 55.000 a year, so about 165 MB a year;
  - receipt print jobs are deleted after 24 h;
  - DEP exports are kept 7 days.

  This stays within Basic's 2 GB for several years. Moving to the S0 tier (€13/month) is planned in about year 5.
- **fiskaltrust** (revised 2026-12-04): the CloudCashBox subscription ≈ €74 a year (≈ €6/month; whether extra queues cost more is unconfirmed) and the A-Trust certificate are the maintainer's, outside Azure. Not ordered: Carefree, the FinanzOnline notification entitlement.
- **Key Vault**: two more secrets in the existing vault (013): no new resource, a few cents a year.
- **Alert**: one scheduled log alert for outages that stay open more than 4 h (plan, Principle III), ≈ €1/month. This
  revises 006 R7's "no alert for a rare event": an unreported outage has legal consequences after 48 h.
- **Total added Azure cost**: ≈ €1/month (alert); plus the fiskaltrust subscription ≈ €6/month outside Azure.

## R21. Frontend

- **Routes**: [contracts/ui-routes.md](./contracts/ui-routes.md).
- **New pages**:
  - `/admin/firmendaten` (form page with live receipt preview, logo dialog);
  - ~~`/admin/kassen/middleware`~~ removed 2026-12-04; instead a read-only "fiskaltrust-Verbindung" status line in the Fiskalisierung tab header and on the register list (R26);
  - no printer pages of their own: feature 011 pages show TSP143 printers (model list, "Kein Papier", receipt queue entries); the register form gains "Bondrucker";
  - register details tabs "Stammdaten" and "Fiskalisierung" (links with `aria-current`, as guideline 3l).
- **Kassa changes**:
  - disabled cash actions with a hint;
  - "Nullbeleg";
  - outage and printer banners, using `StatusBar` warning plus a permanent inline banner;
  - receipt outcome in the finalize confirmation;
  - "Beleg drucken" in transaction details;
  - fiscal status on tiles.
- **Receipt preview**: a `ReceiptPreview` component draws the server-rendered PBM. `GET …/receipt-preview` returns a PNG
  converted from the PBM for the company page and the transaction details. Golden screenshots are not needed.
- **No new dependency**: the logo conversion uses canvas.
- **Card payments (013)**: after a card success the payment step shows the same receipt status line as a cash sale,
  read from the card payment response (`transactionId`, `receiptPrint`), R23.

## R22. Card payments of feature 013 (new 2026-11-30)

- **RKSV**: card payments are cash turnover ("Barumsatz", § 131b Abs. 1 Z 5 BAO). Every sale is signed with its full
  `Total`; the queue's turnover counter does not depend on pay item cases.
- **Pay item**: `0x4154_2000_0000_0002` (non-cash) for every card part.
  - SumUp reports the brand (`VISA`, `MASTERCARD`, `MAESTRO` …) but not whether the card is a debit or a credit card, so
    the debit (`…0004`) and credit (`…0005`) cases would be a guess.
  - The pay item case does not enter the RKSV signature (only per-rate sums and the counter do).
  - Spike S1 records a card and a split fixture and confirms the case is accepted. The v0 value is fixed in S1 only if
    the v0 fallback is needed.
- **Where fiscalization hooks into 013** (013 wins; no second path):
  - `SaleRecorder.CheckAsync` (013's read-only check before the amount is sent) gains `FiscalGate.Check`: `notFiscalized`,
    `startReceiptMissing`, `registerStopped`, `noReceiptPrinter`. A refusal is a 409 at card start, like every 010 code.
  - `CardPaymentService.StartAsync` records due period receipts (R7) in their own locked transaction before inserting the
    `CardPayments` row. This is the only write before the amount is sent, and it is what the next transaction would do
    anyway.
  - `SaleRecorder.RecordAsync(…, CardSettled)` runs `FiscalGate` in **no-refusal mode**: it still records due period
    receipts and inserts the `FiscalReceipts` row, but a code that would refuse is logged
    (`FiscalGate bypassed {RegisterId} {Code}`) instead (spec FR-037, 013 FR-025). In practice only `noReceiptPrinter`
    can occur, because the other states cannot change while a payment runs (next bullet).
  - The cancellation with a refund (013 R7) records through the existing cancel path after the refund succeeded, so the
    void is signed like any cancellation; a failed refund records nothing and so signs nothing (FR-039).
  - **Guards**: the stop receipt and a queue change are refused with 013's `cardPaymentRunning` while the register has an
    active card payment (013 R9 filter). 013 already refuses closing and register deactivation.
- **Card data on the receipt** (spec clarification; maintainer decision that amends 013's "Personal data" assumption):
  - 013's `SumUpTransaction` (from `FindTransaction`, called on success) gains `card.type` and `card.last_4_digits`;
    `CardPayments` gains `CardType varchar(20) NULL` and `CardLast4 char(4) NULL` (digits only, `CHECK`).
  - Missing values print nothing (Virtual Solo, older payments). The quickstart verifies the fields in the SumUp sandbox;
    if SumUp does not return them, the line is simply absent and nothing else changes.
  - Only brand and last four digits, never more (PCI DSS allows displaying them). They are not logged (013 FR-015 holds).
  - SumUp's refund has no reference of its own in 013 (`CardRefunds` stores none), so the cancellation receipt shows the
    original's `TransactionCode` and card.
- **Late-confirmed payments** (spec clarification B, FR-038): when the settled payment's status was `Unclear` before
  `Succeeded` (also through the Admin's resolve, which re-checks SumUp first), the recorder is called with
  `autoPrint: false`. No automatic `ReceiptPrints` row is written; the transaction counts as not printed and the
  register's `receiptsNotPrinted` shows it. `TimingOut → Succeeded` (≤ 20 s) still prints.
- **Alternatives considered**:
  - *A fiscal hook in `CardPaymentService` instead of the recorder*: two places that create fiscal rows, while the
    recorder is where every 010 transaction is already signed.
  - *Debit or credit pay items by brand*: wrong for debit Visa and Mastercard cards.
  - *Signing the pending sale at card start*: the RKSV signs recorded receipts; a failed payment would leave a signed
    receipt without a sale.

## R23. Automatic receipt print, started by the server (new 2026-11-30)

- **Decision**: every recording that must print (sale, cancellation, special receipts; since 2026-12-02 **not** deposits
  and withdrawals, which print on request, spec FR-027) inserts one
  `ReceiptPrints` row with `Automatic = 1`, `Variant = Original`, `Outcome = Queued`, `JobId = NULL` in its own
  transaction. After the commit the recorder's caller signals the in-process **`ReceiptAutoPrinter`** (a
  `BackgroundService` with a channel).
  - It claims a row with `UPDATE … SET Outcome = Pending WHERE Id = @id AND Outcome = Queued` (first writer wins across
    replicas), waits ≤ 3 s from `RecordedAt` for the signature, and then follows `ReceiptPrintService` as before
    (original, or outage original + Zweitschrift as a second row).
  - **Recovery**: while queued rows exist it also polls every 5 s (one indexed query; it idles otherwise, so
    scale-to-zero is unaffected, like 013's sweeper). A queued row older than 2 minutes is not printed any more: it
    becomes `Failed` with reason `expired`, so no stale receipt comes out at the counter after a restart; the transaction
    counts as not printed and "Beleg drucken" is offered.
  - **Browser**: finalize, cancel and special receipt responses carry `receiptPrint {id, outcome}` (cash movements carry
    `null`; their "Beleg drucken" uses `printReceipt`). 013's
    card payment response carries `transactionId` and `receiptPrint` once succeeded. The status bar polls
    `GET /api/pos/registers/{id}/receipt-prints/{printId}` every 500 ms for up to 25 s. Unprinted receipts are surfaced by
    `RegisterFiscalSummary.receiptsNotPrinted` on the tile and the sales screen, not by 013's "just-ended card payment"
    view, which main limits to the tab that followed the payment (#91, 2026-12-02).
- **Rationale**: 013 finalizes card sales in the poll request or in its sweeper, with no screen guaranteed
  (013 FR-026). A browser-started print would never happen then. One server path for every transaction keeps SC-001
  and avoids two orchestrations.
- **Alternatives considered**:
  - *Browser-started print plus a server fallback for card sales*: two paths, and a race between them on reload.
  - *Printing inside the recording transaction*: the print waits up to 3 s for the signature, which must not hold locks
    (010 R15).

## R24. State of main on 2026-11-30 and what it changes for the built parts (new)

The branch is based on `6bfaffa` (feature 011). Main has since merged feature 013, printer and connector fixes,
automatic connector releases and the .NET LTS rule (constitution 1.4.0). The implemented phases 1–4 are rebased onto it
first. Conflicts and their resolution (main wins):

| Area | Main | Resolution for 012 |
|---|---|---|
| Migration | `AddCardPayments`, `CardPaymentDayOptional` (29 Nov), after `6bfaffa` | `Fiscalization` is regenerated after them (new timestamp), not merged by hand. Both features replace `CK_RegisterTransactions_Amount` and `CK_RegisterTransactions_SaleColumns`; the 012 versions are built on 013's text (data-model) |
| History enum | `HistoryEntityType.CardTerminal = 11` | `MiddlewareConnection = 12`, `CompanyProfile = 13` (no data yet) |
| Permissions | `cardTerminals.*` | `fiscal.manage` and `companyProfile.manage` added after them; the permission lists in tests merged |
| Registers | `CardTerminalId`; `cardTerminal` in input, response and history; deactivation refused while a payment runs | `ReceiptPrinterId` added next to it; one register `PUT` with both fields; both refs in the response |
| `RegisterTransactions` | `CardAmount`, `CardPaymentId`, `CardRefundId`, `PaymentMethod` 2 and 3; `DayFigures` sums `Total` of kinds 1–2 | special receipts (kinds 5–9) stay outside `DayFigures`; their `PaymentMethod` stays NULL |
| Connector | CNG key, PEM certificate export, bare Base64 accepted on upload; automatic releases on merge | `-Model` and `-Middleware` go on top of main's `install.ps1`; the middleware certificate uses the same `PrinterCertificate.Parse`; the PR title (`feat(fiscal): …`) yields a minor connector release |
| .NET | constitution 1.4.0: stay on 10.x; packages at 10.0.15 | no 11.x package; `ProtectedData` stays on a 10.0.x version |
| Design | guidelines gain "3r Kartenzahlung"; glossary gains card terms | 012's additions take the next section letters and version after main's |
| `alerts.bicep`, `TestAuthEndpoints`, `de.ts`, `routes.tsx`, `AdminPage` | 013 additions | merged side by side |
| Key Vault (013) | new | not used: 012 still keeps no secret in Azure |

## R25. Prints on request and the day report (new 2026-12-02)

Maintainer decisions after feature 014 (spec Session 2026-12-02); 014's screen and API stay as they are, this feature adds
to them.

- **Special receipts in the tab only**: `GET /api/registers/{id}/fiscal/special-receipts?from&to` (`fiscal.manage`, newest
  first, pages of 50) returns kind, number, time, receipt number, signature and print status. The "Fiskalisierung" tab
  shows them in a table "Sonderbelege" with "Beleg drucken". 014's `group=receipts` filter stays sales and cancellations.
- **Reprint from the review**: the review rows of 014 (`getRegisterOverview` with `group=receipts|cashMovements`) gain
  `print` (`ReceiptPrintSummary`), so each row shows "Beleg drucken" or "Belegkopie drucken" and calls the existing
  `printReceipt` with a new `printId`. No new endpoint.
- **Deposits and withdrawals**: recorded and signed as before; no automatic `ReceiptPrints` row (R23). The dialog's
  confirmation, the details and the review rows call `printReceipt`. The 3 s outage mark is set by that print only;
  an unprinted cash movement stays `Pending` and is signed normally once the middleware answers (no late flag, as no
  receipt was issued without a signature). If it is printed during an outage, the outage branch applies (R6).
- **Day report** (spec FR-029):
  - `closeDay` (010) gains two optional body fields: `printReport` (boolean, default false) and `denominations`
    (`[{ value, count }]`, the euro values of 010's denomination list, counts 0–9999). When `denominations` is sent, its sum
    must equal `counted` (400 `denominations: sumMismatch`); unknown values → 400 `denominations: invalidValue`.
  - `RegisterDayClosings` gains `Denominations nvarchar(1000) NULL` (JSON, only the non-zero counts), stored in the
    closing transaction.
  - After the commit, when `printReport` is true, `DayReportService` renders the report with the receipt renderer
    (`ReceiptLayout` gains a `DayReport` kind: header with the closing's time and `ClosedByName`, figures from the
    closing's stored `DayFigures` snapshot, denominations) and sends it as a `Receipt` print job (document name `KILIAN <jobId> T <Datum> <Kassa>`, queue entry
    "Tagesbericht {Datum} – {Kassa}"). It is not signed and inserts no `ReceiptPrints` row (that table is the receipt
    record of 7 years); the outcome is logged (`DayReportPrint {RegisterId} {Date} {Outcome} {Reason}`) and returned.
  - The `closeDay` response gains `dayReport: PrintOutcome | null`; the closing waits for the outcome like a label print
    (≤ 5 s fetch, ≤ 20 s result) only when `printReport` is true. A failed or unavailable printer never undoes the closing.
  - Reprint: `POST /api/pos/registers/{id}/closings/{date}/day-report-prints` (`pos.sell`) prints the stored report of a
    closed day again; the review of a closed day shows "Tagesbericht drucken".
  - The person: the report prints the name stored with the closing (010's closing stamp), as the maintainer asked
    (2026-12-02); receipts still name nobody.
  - Reprint actions in lists (review rows, "Sonderbelege") are quiet icon buttons (`RowActionButton`, `PrinterIcon` for
    the original, `PrinterStackIcon` for a copy) with accessible name and tooltip "Beleg {Nr} drucken" / "Belegkopie {Nr}
    drucken" (kilian.md row tools, kittinger.md icon-only buttons). The transaction details keep text buttons.
  - The checkbox "Tagesbericht drucken" is off by default on every closing (no stored preference).
- **Card announcements** (#91 on main): 013 announces a finished card payment only in the tab that followed it, so this
  feature surfaces unprinted receipts with `receiptsNotPrinted` (tile and sales screen, linking to the review's "Belege").
- **Alternatives considered**:
  - *Special receipts as a fifth review section*: rejected by the maintainer; Users do not need them.
  - *Day report as a signed null receipt with text*: it would enter the receipt chain and the DEP for no legal reason.
  - *Denominations only in the browser for the print*: a reprint of a closed day would lose them.

## R26. fiskaltrust CloudCashBox (new 2026-12-04, supersedes R1, R2, R3 and the middleware parts of R13 and R14)

- **Decision** (maintainer, 2026-12-04: "Please adapt to use the cloud cashbox instead of the local install", "only use the
  cashbox, not the full package that also includes automatic interaction with the fiscal authority for special receipts"):
  KILIAN's backend signs through **fiskaltrust's cloud cashbox** ("fiskaltrust.CloudCashBox"), the fully hosted middleware
  on Azure, over HTTPS. Only the bare cashbox is ordered: **not** the "Carefree" bundle and **not** the `AT_FON_NOTIFICATION`
  entitlement. KILIAN still never talks to FinanzOnline, and the manual FinanzOnline duties (registration, start and
  yearly receipt checks, outage report, DEP storage) stay with the Admin, as specified.
- **Sources** (read 2026-12-04): docs.fiskaltrust.eu `/apis/pos-system-api` (PosSystem API v2 reference, OpenAPI),
  `…/possystem-api/introduction`, `…/possystem-api/migration-guide-v0-v2`; the fiskaltrust documentation for the Austrian
  failure scenarios used in R6; the portal pages for the sandbox (`portal-sandbox.fiskaltrust.at`, cashbox ordered through
  Rollout Management).
- **Documented facts**:
  - **Endpoints**: production `https://possystem-api.fiskaltrust.eu/v2`, sandbox
    `https://possystem-api-sandbox.fiskaltrust.eu/v2`: `POST /echo`, `POST /sign` (also `/pay`, `/issue`), `/journal`. The
    legacy v0 AT hosts `signaturcloud(-sandbox).fiskaltrust.at` are deprecated and **not used**.
  - **Request format**: the same PosSystem API v2 request format as the local middleware, so `FiscalRequestBuilder` and
    `FiscalResponseParser` (R4, R5) are unchanged. The queue is chosen by `ftQueueID` in the body.
  - **Headers on every request**: `x-cashbox-id`, `x-cashbox-accesstoken`, `x-possystem-id`, `x-operation-id` (a UUID).
  - **Idempotency**: `200` replay versus `201` new for the same `x-operation-id`. The introduction page also describes a
    `409` for the same id with a different body; the OpenAPI document does not list it. **Confirmed by S1** (see below).
  - **Flags** as designed: late signing `0x0001`, ReceiptRequest lookup `0x8000`, `ftState` `0x02` SCU out of service, `0x08`
    late mode. Outages longer than 48 hours must be reported (manual here, because Carefree is not used).
  - **Journal**: the OpenAPI document shows only `GET /journal/OperationItem/{Id}`. The status journal (`0x4154_2000_0000_1000`)
    works over `POST /journal`; a DEP-7 call with `0x4154_2000_0000_1002` answered **500** in S1 (see R9); the documented route
    is the export in the fiskaltrust portal.
  - **Limits and retention**: burst limit about 30 receipts a minute; outbound HTTPS on port 443 only, no fixed IP
    addresses; digital receipts are kept 3 months at fiskaltrust (KILIAN keeps its own copy 7 years, R5).
  - **Rate limit** (documented 2026-12-25): the fiskaltrust cloud answers HTTP 429, possibly with `Retry-After`. Its burst limit has **not
    been measured** (the "about 30 a minute" above is the documented figure). The signing worker paces calls at 2.2 s or more and backs off
    30 s, 1, 2 and 5 minutes on 429, a longer `Retry-After` wins (`FiscalSigningWorker`). The go-live checklist in the README mentions it.
  - **Cost**: about €74 a year.
  - **Sandbox**: signatures are **not fiscally valid**, so the BMF Belegcheck app is not meaningful there.
- **Answered by spike S1 on the sandbox** (T118, recorded 2026-12-09 with `s1_cloud_capture.py`; `backend/tests/Fixtures/fiskaltrust/S1-summary.json`):
  - **Availability and SCU**: the sandbox cashbox for Austria signs (RKSV QR code `_R1-AT100_…`, certificate serial field 11). The status journal names the SCU `https://signing-sandbox.fiskaltrust.at/sandbox`. The production SCU and general availability of the production cloud cashbox were **not tested** (sandbox signatures are not fiscally valid).
  - **Latency** against the 3 s budget of FR-021: 13 fresh `sign` calls (HTTP 201, normal receipts) took p50 **713 ms**, p95 **about 1.1 s** (interpolated; with 13 samples this is practically the maximum), min 342 ms, max 1200 ms. Echo 805 ms, replay 134 ms, 409 123 ms, lookup 572 ms (found) and 717 ms (not found), status journal 130 ms. All well under 3 s. The calls came from one machine one after another, so this says nothing about concurrent load.
  - **Replay and conflict**: first send **201**, same `x-operation-id` with an identical body **200** (same response body), same id with a changed body **409** (`detail` "The operation body does not match the stored operation."). `FiscalCloudClient` and the result logic pass `200`, `201` and `409` unchanged, as built.
  - **Lookup `0x8000`** (flag `0x8000` in the high half of `ftReceiptCase`, `0x4154_2000_8000_0001`) on an existing sale: **201** with the stored response of the sale, the same receipt identification. On an **unknown reference: HTTP 400** with a problem body, `detail` ` Empty response from Middleware.` (no `ftState`, no receipt). So "not found" is a 400. `FiscalRequestService.LookupNotFoundStatuses = [200, 400, 404]` accepts the status, **but** `FiscalResponseParser.Parse` throws `invalidResponse` for a body without `ftState`, and the service only closes the lookup as not found on an `errorState` exception: a real 400 therefore lands in the generic refusal branch and the receipt stays pending (see the follow-up under "S1 follow-ups").
  - **Late signing `0x0001`**: **201**; `ftState` `0x4154_2000_0000_0008`. But that is also the `ftState` of every receipt from start to the card cancellation in the same run, so the low bits do not mark a late receipt; the request flag decides `SignedLate` (as `FiscalResponseParser` does). The sandbox queue showed `UsedFailedCount 1` (moment of the late receipt) in the status journal afterwards.
  - **Kassen-ID before the start receipt**: unanswered (see R8). **Journal DEP-7**: 500 (see R9).
  - **Not measured**: the burst-limit answer (`429`, `Retry-After`; the script did not provoke it), a device failure (cannot be provoked in the sandbox; the device-failure fixtures stay provisional), and price per cashbox or queue. The price stays as documented here: about EUR 74 a year (the maintainer states the same).
- **S1 follow-ups**:
  - Fix `FiscalRequestService`/`FiscalResponseParser` so that a lookup answered with HTTP 400, 404 or 200 and a body without a usable `ftState` (the recorded problem body) is "not found" and closes like the `errorState` case. Until then the lookup of a receipt that was never signed does not close. (Not changed in the fixture task; `backend/src` was out of scope.)
  - Provoke and record the `429` answer later (a short burst on the sandbox) or accept the designed back-off without a recorded sample.
  - Ask fiskaltrust support the DEP-7 question of R9, and check the status journal on a fresh queue before the start receipt (R8).
- **Design**:
  - **Client**: `FiscalCloudClient` (typed `HttpClient`) sends the frozen body with the four headers, replaces the cashbox
    placeholder (R4), and returns the HTTP status and body unchanged. Timeouts: connect 3 s, whole call 10 s. Typed errors:
    `NotConfigured`, `Unreachable` (network, TLS, timeout, 5xx), `CredentialsRejected` (401, 403), `RateLimited` (429, with
    `Retry-After`), `Conflict` (409), `BadRequest`. Nothing but the operation name, HTTP status and duration is logged.
  - **Worker**: the in-process `FiscalSigningWorker` (hosted service) replaces the connector's fiscal worker and R2's pull.
    - It is signalled after each recording commit and works **one queue strictly sequentially, oldest pending row first**, with
      the existing `next` (normal, lookup, late; R5, R6) and `result` logic called directly, no HTTP hop.
    - **One worker per queue across replicas**: the head request is claimed with a conditional update on its `FiscalRequests`
      row (`HandedOutAt` as a 30-second lease, longer than the 10-second call). The loser skips the queue. A lease that
      expires during a slow call at worst sends the same body again with the same `x-operation-id`, which fiskaltrust
      answers as a replay (`200`), and `result` stores it once by its conditional update.
    - **Scale to zero**: no timer while idle. A recovery poll (15 s) runs only while `RegisterFiscalStates.PendingCount > 0` for
      some register, like 013's sweeper and the `ReceiptAutoPrinter`.
    - **Unreachable or rate limited**: the row stays pending, back-off 30 s → 1 min → 2 min → 5 min (reset on success),
      `Retry-After` wins when longer. While more than one request is pending, sign calls are paced at least 2,2 s apart
      (below about 30 a minute).
  - **Status** (spec FR-047, FR-048): a computed value. `notConfigured` when any of cashbox id, access token, POS system id
    or base URL is missing; otherwise the stored **last echo result** (`FiscalConnectionStates`, one row: time, outcome `ok`
    / `unreachable` / `credentialsRejected`, HTTP status; no secret) from `POST /echo`. The echo runs when the status is
    requested with refresh (at most once a minute), in the queue probe, and after a failed signing; there is no idle timer.
  - **Queue connection** (FR-007): echo, then what S1 shows identifies the queue and Kassen-ID (R8). It replaces
    `FiscalProbes` and the `probe` doorbell, so the table is removed.
  - **Credentials** (FR-008): Key Vault secrets `fiskaltrust-cashbox-id` and `fiskaltrust-access-token`, read through Container
    Apps secret references into `Fiscal__CashBoxId` and `Fiscal__AccessToken`; `Fiscal__PosSystemId` and `Fiscal__BaseUrl` are
    plain settings; the whole group is behind a `fiscalEnabled` flag in the infrastructure code (a revision that references a
    missing Key Vault secret does not start, as for 013's SumUp keys). Options validation fails at start when signing is
    enabled and a value is missing, the base URL is not `https`, or its host is not under `fiskaltrust.eu`/`fiskaltrust.at`.
    Nothing in the database, the API, the UI, history, exports or logs holds a value.
  - **Removed**: the middleware connection page and its API, `MiddlewareConnections`, `MiddlewareConnectionStates`,
    `FiscalProbes`, the middleware certificate and its Entra `keyCredentials` entry, the device assertion's fiscal audience,
    the relay doorbells `sign`, `probe`, `export`, the connector's `Fiscal/` folder, `install.ps1 -Middleware`,
    `-ConfigureFiscal`, `uninstall.ps1 -Middleware`, DPAPI `fiscal.secrets`, the `ProtectedData` package pin, `TestMiddleware`
    and `FakeMiddlewareConnector`.
  - **Printing is unchanged**: receipts are rendered by KILIAN and printed through feature 011's printer connectors (R10–R12).
- **Rationale**: nothing fiscal in the shop (no Windows service, no print-server dependency, no DPAPI secrets, no extra
  certificate), fewer moving parts and one fewer Entra credential; the request format is the one already built; a
  cloud outage is handled by the outage design that exists for an unreachable middleware (R6).
- **Consequences**: signing now depends on the shop's internet and on fiskaltrust, but no longer on the print server;
  the cloud cashbox has a burst limit that the catch-up respects; costs about €74 a year; KILIAN's copy of every response
  stays the seven-year record because fiskaltrust keeps digital receipts only 3 months.
- **Alternatives considered**:
  - *Keep the self-hosted middleware* (R1–R3): rejected by the maintainer decision.
  - *The Carefree bundle with the FinanzOnline notification*: rejected by the maintainer; more cost and it would make
    KILIAN depend on fiskaltrust's reporting to the authority.
  - *A separate worker app*: an always-on container; the hosted service in the existing app is enough at 1–3 registers.
  - *One long-held database lock per queue instead of a lease*: would hold a lock across an HTTP call (010 R15).
