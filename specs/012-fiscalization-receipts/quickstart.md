# Quickstart: Fiscalization and Receipts

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Contracts**: [openapi.yaml](./contracts/openapi.yaml),
[connector.md](./contracts/connector.md), [ui-routes.md](./contracts/ui-routes.md)

**Revised 2026-12-04**: the feature signs through fiskaltrust's **cloud cashbox** (research R26). No Windows machine, no
middleware install and no connector installation for fiscal purposes exist any more.

This guide proves the feature end to end in three stages:

1. **Automated**: CI and local Podman runs. No printer and no fiskaltrust are involved.
2. **Spikes S1 and S2** (research R19): the real fiskaltrust cloud sandbox (scripted, no Windows) and a real TSP143. Done once, before the tasks that
   depend on them; they produce the fixtures used in stage 1.
3. **Go-live checklist** (spec FR-053) in the shop.

## 1. Automated validation (local, Podman)

Run everything as described in `CLAUDE.md`: SQL Server container, backend tests, frontend tests and lint, and the
image e2e. The new suites are:

| Suite | Where | Proves |
|---|---|---|
| `Kilian.Api.UnitTests/Fiscal/*` | backend | request mapping per case (v2 fixtures, research R4), response parsing, outage state machine, due-period rule, `FiscalCloudClient` against a fake `HttpMessageHandler` (headers, timeouts, `401`/`403`/`429`/`5xx`, no secret in logs), options validation |
| `Kilian.Api.UnitTests/Receipts/*` | backend | golden receipt PBMs per type, QR round-trip, glyph fallback, logo limits |
| `Kilian.Api.IntegrationTests/Fiscal/*` | backend + SQL | pending rows, signing order and the claim under two replicas (`FiscalSigningWorkerTests`), result idempotency, 3 s outage path, late mode, automatic closing null receipt, monthly receipts, start/stop rules, the fiskaltrust status, permissions, SC-008 secret scan, and that no middleware endpoint or table remains |
| `Kilian.Api.IntegrationTests/Printers/*` (extended) | backend + SQL | TSP143 model and type, no default for a "Bondrucker" (`notLabelPrinter`), delete refused while a register uses it, receipt jobs routed only to their printer's installation, receipt printers never in label prints, register field `receiptPrinterId` validation and history |
| `Kilian.LabelConnector.Tests` (extended) | backend | `StarRasterEncoder` golden stream (from S2), model check (labels on TSP143 and receipts on LW450 refused), receipt queue entries from document names (the middleware role tests are removed, 2026-12-04) |
| `Kilian.Api.IntegrationTests/Fiscal/CardPayment*` (new 2026-11-30) | backend + SQL | card and split sales get one `FiscalReceipts` row with the card pay item (R22); fiscal refusals at card start before SumUp is called; due period receipts at start and at settle (month boundary with a fake clock); `CardSettled` records and signs despite `noReceiptPrinter`; refund cancellation signed only after the refund; failed refund signs nothing; stop receipt and queue change refused with `cardPaymentRunning`; card brand and last four stored and printed, never logged |
| `Kilian.Api.IntegrationTests/Receipts/ReceiptAutoPrint*` (new 2026-11-30) | backend + SQL | automatic print row per recording, claimed once across two workers, sweeper-settled card sale printed without a browser, settle from `unclear` not printed, `expired` after 2 minutes, `getReceiptPrint` |
| `frontend/tests/unit/{fiscal,printers,company,pos}` | frontend | tabs, guide steps, disabled cash actions, outage banner, logo conversion, label printer choice |
| `frontend/tests/e2e/fiscal-us1-receipt.spec.ts` | image e2e | US1: a cash sale prints its signed receipt; cancellation and cash movements behave as specified (feature 011's per-printer fake connector and the in-process `FakeFiscalCloud`, research R18) |
| `frontend/tests/e2e/fiscal-us1-card.spec.ts` | image e2e | US1: a card sale prints its receipt with the card line; the details show the card (013's `FakeSumUpClient`) |
| `frontend/tests/e2e/fiscal-us2-setup.spec.ts` | image e2e | US2: an unfiscalized register is refused; the set-up steps put it in operation; the start receipt prints |
| `frontend/tests/e2e/fiscal-us3-receipt-printers.spec.ts` | image e2e | US3: the Bondrucker is set up; two registers choose it; deletion is refused by name; label dialogs do not offer it |
| `frontend/tests/e2e/fiscal-us4-company.spec.ts` | image e2e | US4: company data and logo are saved and shown after a reload |
| `frontend/tests/e2e/fiscal-us5-null.spec.ts` | image e2e | US5: the null receipt waits for an empty basket; it prints from the sales screen and from the "Fiskalisierung" tab |
| `frontend/tests/e2e/fiscal-us6-outage.spec.ts` | image e2e | US6: a device outage prints the outage caption and the banner; the null receipt ends it |
| `frontend/tests/e2e/fiscal-us7-periods.spec.ts` | image e2e | US7: a DEP export downloads; a closed day and the stop receipt take the register out of operation |
| `frontend/tests/e2e/fiscal-us8-print-on-request.spec.ts` | image e2e | US8: a deposit prints only on "Beleg drucken"; a sale is copied from the review's "Belege" |
| `frontend/tests/e2e/fiscal-us8-reprint.spec.ts` | image e2e | US8: a failed first print is printed again from the details; the copy follows marked "BELEGKOPIE" |

**E2E fakes**: the image runs with `ASPNETCORE_ENVIRONMENT=E2E` and `Testing__EnableTestAuth=true`.

- **Printers** use feature 011's fake per printer (`POST /api/test/printers/{id}/fake`: connected, state, queue). It also
  records printed receipt pages, readable with `GET /api/test/printers/{id}/prints` (PBM pages, saved as PNG artifacts in
  the Playwright report).
- **Card payments** use 013's `FakeSumUpClient` (`/api/test/sumup/readers/{id}`); its transaction lookup returns a fixed
  card (`VISA`, `4242`) so the receipt's card line can be checked. The e2e journeys of 013 (`card-us*`) must stay green
  with fiscalized registers (their setup creates a start receipt).
- **Signing** uses `FakeFiscalCloud` (a fake `HttpMessageHandler` behind `FiscalCloudClient`, E2E host only), switched with `PUT /api/test/fiscal-cloud`:

  ```json
  { "mode": "ok" | "deviceFailed" | "unreachable" | "credentialsRejected" }
  ```

  The E2E host runs with fake fiskaltrust options (`Fiscal__Enabled=true`, fake cashbox id, token `FAKE-ACCESS-TOKEN-NEVER-LOGGED`, fake POS system id).

**Expected**:

- all suites are green;
- the golden PBMs are unchanged;
- no test output contains the configured fake cashbox token (`FAKE-ACCESS-TOKEN-NEVER-LOGGED`) (SC-008).

## 2. Spikes

### S1 – fiskaltrust cloud sandbox (no Windows machine; rewritten 2026-12-04)

The script and its full instructions already exist: `backend/tests/Fixtures/fiskaltrust/s1_cloud_capture.py` and
[`S1-CLOUD.md`](../../backend/tests/Fixtures/fiskaltrust/S1-CLOUD.md) (prerequisites, how to enter the credentials with
`read -s`, the Podman command, options `--dry-run`, `--include-yearly`, `--include-stop`, clean-up). Follow them; this
section only says what the spike must answer and what happens next.

Prerequisites: a sandbox cloud cashbox for Austria ordered in `portal-sandbox.fiskaltrust.at` through Rollout Management,
**without** the Carefree bundle and the FinanzOnline notification, with two queues, a POS system id, cashbox id and
access token (environment variables only, never files or chat).

1. Run the script in Podman against `https://possystem-api-sandbox.fiskaltrust.eu/v2`. It sends the provisional request
   fixtures (start, sale, return, cancellation, deposit, withdrawal, card, split, null, monthly, yearly, stop) and records
   every answer under `recorded/` with secrets redacted.
2. Read `recorded/S1-summary.json` and answer the open points of research R26: availability for Austria and the SCU used,
   latency p50/p95 against the 3 s budget, `200`/`201`/`409` replay, the lookup flag `0x8000` (found and not found), late signing,
   the burst-limit answer (status and `Retry-After`), how the Kassen-ID and SCU serial can be read before the start receipt, the
   DEP-7 journal over the cloud API, and whether the price is per cashbox or per queue.
3. Replace the provisional fixtures in `backend/tests/Fixtures/fiskaltrust/` by the anonymized recordings (no real cashbox id
   or token), and update research R3/R8/R9/R26 with the outcomes. The tests of T046/T047 then run against real answers.
4. **Device failure, outage and late signing** cannot be forced in the cloud sandbox as with the local middleware. Take them from
   the script's recordings if the sandbox offers them, otherwise from the documented shapes (research R6) and cover them with
   the fake handler. Record what could not be reproduced.
5. **Stage B, end to end** (after T120 to T127): run a dev KILIAN against the sandbox (`Fiscal__BaseUrl` the sandbox URL, the
   three values from the environment into the dev container, never into a file), put a test register into operation, sell
   (cash, card, split), cancel, deposit, close a day, and export. Check the fiscal status reads "Verbunden", receipt numbers have
   no gaps, and a stopped network (disconnect the container) gives outage receipts that are signed late. The BMF Belegcheck
   app is **not** meaningful here: sandbox signatures are not fiscally valid.
6. **If the DEP journal is not available over the cloud API**: record that in the PR; T125 then builds the portal fallback
   (research R9).

### S2 – Star TSP143 (shop counter computer)

**DEFERRED** to a follow-up after merge (the Star encoder is not in this PR; see `notes/pr-description.md`, "Not in this PR").

1. Install the Star TSP100 driver ("Star TSP143 (Theke)"), with the printer on USB and 80 mm paper.
2. `Kilian.LabelConnector.exe --file calibration.pbm --printer "Star TSP143 (Theke)" --model TSP143` (calibration image:
   576-px ruler, 1-px lines, text, QR, logo).
3. Check:
   - full width, no scaling;
   - cut after the image;
   - QR read by the BMF Belegcheck app;
   - umlauts and `€` legible.
4. Pull USB, open the cover or remove the paper, and print again. Record the spooler status flags the connector reports.
5. If the driver rejects RAW: install the queue with "Generic / Text Only" on the same USB port and repeat.
6. Save the byte stream as `Kilian.LabelConnector.Tests/Golden/calibration.star`.
7. Create the printer "Bondrucker Theke" (model TSP143) in a dev KILIAN, install it with `install.ps1 -PrinterId <id> -PrinterName "Star TSP143 (Theke)" -Model TSP143`, upload the certificate, and check the status values of step 4 appear in "Drucker" ("Kein Papier", "Fehler", "Ausgeschaltet").

## 3. Go-live checklist (shop, production)

Before the first live sale, with the maintainer present:

| # | Step | Expected |
|---|---|---|
| G1 | Clear the test data: `kilian-import --clear-test-data` (009), check the registers are empty | no transactions |
| G2 | fiskaltrust (2026-12-04): order the **bare cloud cashbox** (no Carefree, no FinanzOnline notification); put cashbox id and access token into the Key Vault secrets `fiskaltrust-cashbox-id` and `fiskaltrust-access-token`, set `fiscalEnabled`, the POS system id and the base URL in the infrastructure parameters, redeploy; on the print server uninstall any old fiskaltrust Middleware and `KilianFiscalMiddleware` service. Label printing still works | the status "fiskaltrust: Verbunden"; a label is printed (SC-009); no secret appears in any screen or log (SC-008) |
| G3 | In "Drucker", create each TSP143 (model "TSP143"), install its connector installation on the counter computer (`-Model TSP143`), upload the certificates | status "Bereit"; no "Standarddrucker" mark |
| G4 | "Firmendaten" complete, logo checked in the preview | preview matches the printout |
| G5 | Tax rates: every active rate has an RKSV category | no warning |
| G6 | Per register: assign the receipt printer, connect the queue, mark the FinanzOnline steps (SCU once, register), create the start receipt | start receipt printed |
| G7 | Check each start receipt with the BMF Belegcheck app and mark it checked | status "In Betrieb" |
| G8 | Sale with all tax rates, a discount and a return; then a cancellation, a deposit, a withdrawal and a null receipt | all receipts printed; BMF app verifies each QR (SC-002) |
| G8a | On a real SumUp Solo: a card sale, a split sale, and the cancellation of the card sale | each receipt shows the payment parts, the SumUp code and "{Marke} •••• {letzte 4}"; BMF app verifies each QR; the refund appears in SumUp |
| G8b | Card sale, then close the browser tab before the terminal reports success | the receipt prints anyway; reopening the register shows the sale and "Beleg gedruckt" (spec FR-038) |
| G8c | A deposit (nothing printed), then "Beleg drucken" in its confirmation; reprint a sale from the "Tagesabschluss" review's "Belege" | the deposit prints only on request; the sale prints "BELEGKOPIE" |
| G9 | Two registers on one shared printer: 10 alternating sales | 10 complete receipts, not mixed (SC-007) |
| G10 | Cut the shop's internet connection (not only the print server's), make one sale, restore it | outage receipt plus Zweitschrift; late-signed within 10 min; "Ausfall-Nacherfassung" null receipt printed (SC-003) |
| G11 | Printer paper out during a sale, then "Beleg drucken" | error with action; the original is printed after refilling |
| G12 | DEP export of the day, stored on the external medium | file downloaded |
| G12a | Close the day "Nach Stückelung" with "Tagesbericht drucken" ticked; next morning compare the report with the drawer | report shows the figures and every counted denomination, marked "Kein Beleg – nur zur Kontrolle" |
| G13 | Note the printers' certificate renewal dates, the fiskaltrust access token expiry (if any) and the yearly receipt check deadline (15 Feb) in the operations calendar | — |

Record the outcome of G1–G13 (with G8a–G8c, G12a) in the PR description of the go-live release.

## Troubleshooting

- **"fiskaltrust: Nicht erreichbar"**:
  1. Check the shop's internet connection and https://status.fiskaltrust.eu (if available).
  2. The Container App needs outbound HTTPS (port 443) only; check no network rule blocks `possystem-api.fiskaltrust.eu`.
  3. Receipts meanwhile print as outage receipts and are signed late once the status is "Verbunden" again.
- **"fiskaltrust: Zugangsdaten abgelehnt"** (HTTP 401/403): the Key Vault secret `fiskaltrust-access-token` or `fiskaltrust-cashbox-id` is wrong or revoked.
  Correct it in Key Vault and restart the revision (the secret reference is read at start). Receipts print as outage receipts meanwhile.
- **"fiskaltrust: Nicht eingerichtet"**: `fiscalEnabled`, a secret reference or a setting is missing in the infrastructure
  parameters; the app logs which option name is missing, never a value.
- **Receipts keep printing as outage receipts while the status shows "Verbunden"**: check the application log for `FiscalCloud`
  entries (HTTP status per operation, no bodies). A `429` means the burst limit; the catch-up paces itself.
- **Outage longer than 48 h**: report it in FinanzOnline ("Ausfall Signaturerstellungseinheit" or "Ausfall
  Registrierkasse", with start time and Kassen-ID), then mark it as reported in the tab.
