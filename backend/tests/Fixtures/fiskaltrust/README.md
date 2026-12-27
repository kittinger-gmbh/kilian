Fixtures for `FiscalRequestBuilderTests` (T046) and `FiscalResponseParserTests` (T047), fiskaltrust PosSystem API v2
(`POST /v2/sign`, `/echo`, `/journal`). **Recorded on 2026-12-09 by spike S1 (T118) against the fiskaltrust cloud sandbox**
(`https://possystem-api-sandbox.fiskaltrust.eu/v2`) with `s1_cloud_capture.py` (how to run it: `S1-CLOUD.md`). A few cases could
not be recorded and stay provisional; they are listed below.

## What the files are

- `{case}.request.json`: the request **body** that was sent. The recorded headers (`x-cashbox-id`, `x-cashbox-accesstoken`,
  `x-possystem-id`, `x-operation-id`) are not kept: the first three are secrets and the fourth is random.
- `{case}.response.json`: the response **body** exactly as received. The HTTP status is not part of the file; it is in
  `S1-summary.json` (per case: status, latency in ms, `ftState`, receipt identification).
- Anonymization: cashbox, queue and POS system ids are placeholders (`ftCashBoxID` `00000000-0000-0000-0000-000000000000`,
  queue 1 `…0000000000a1`, queue 2 `…0000000000a2`, the signature creation unit in the status journal `…0000000000b1`),
  the access token and POS system id are never in a file, and `EncryptionKeyBase64` of the status journal is
  `<REDACTED-ENCRYPTION-KEY>`. The Kassen-ID `fiskaltrust2` is the sandbox cashbox name, not a secret. Receipt references,
  queue item ids, moments, signatures and the certificate serial are real sandbox values (sandbox signatures are not
  fiscally valid). **The responses carry the queue id `…a2` even for requests sent to queue `…a1`** (the sandbox queue ids
  were mapped to placeholders independently), so do not compare the two.
- Request values that change per run (`cbReceiptReference`, `cbReceiptMoment`, `cbPreviousReceiptReference`) are random in the
  recorded requests. `FiscalFixtures.AssertJsonEqual` therefore compares only their presence.
- Numbers: hex values are JSON numbers (uint64 as decimal), as the API sends them, e.g. `0x4154_2000_0000_0001` is
  `4707422694881099777`. Compare numbers, not strings.

## Recorded (HTTP status in brackets)

| Case | Result |
|---|---|
| echo | 201, body `{"Message":"Hello fiskaltrust!"}` |
| start | 201. No QR item: one text item `Decision 32` ("Sign: False Counter:False"), `ftStateData.AT.Exception` `A1`; `ftCashBoxIdentification` `fiskaltrust2` is already present |
| sale, sale-return, sale-card, sale-split | 201; QR item (`_R1-AT100_fiskaltrust2_ft…`), plus text items `Decision n`, `Counter Add`, `S A N D B O X` |
| cancellation, cancellation-card | 201, void flag, `cbPreviousReceiptReference`, negative amounts accepted |
| deposit, withdrawal | 201; **no QR item**, only `Decision n` ("Sign: False Counter:False") |
| null, monthly, yearly | 201; QR item (`0,00` sums), `Zero-Receipt`, `Counter Add`, sandbox marker, and for monthly/yearly a text item `Monatsbeleg #1` / `Jahresbeleg` (data `66.40`, decimal point); yearly also an FON signature-check text item (format 8). `null` carries `Ausfall-Nacherfassung` ("von … bis …") (probably because the late-sale step had just put the queue into its failure-replay state; the files do not say) |
| replay-200 | same operation id and body as `sale`: **200**, identical response |
| conflict-409 | same operation id, changed body: **409**, problem body ("The operation body does not match the stored operation.") |
| lookup-found | flag `0x8000` on the sale: **201**, the stored response of the sale |
| lookup-not-found | flag `0x8000`, unknown reference: **400**, problem body (`detail` "Empty response from Middleware."), no `ftState` |
| late-sale | flag `0x0001`: 201; `ftState` `0x…08` (see below) |
| clearing-start, clearing-0067, clearing-0017 | recorded on 2026-12-27 (T014 of feature 017, `clearing_capture.py --start`, new queue, Kassen-ID `fiskaltrust1`): 201, `ftState` `0x…00`, QR item on all three, also on the start receipt. Both Verrechnung amounts are in the 0 % group |
| journal-status | 200; `QueueATList` (`CashBoxIdentification`, `LastSignature…`, counters), `SignaturCreationUnitATList` |
| journal-dep7, journal-dep7-7days, journal-dep7-queue2 | **500** on all three variants, body "Unhandled error while processing request." |

Facts the files show that the earlier assumptions got wrong:

- `ftState` is `0x…08` on every receipt from start to cancellation-card (late mode), and `0x…00` on null, monthly, yearly. So `0x08`
  does not mark the late receipt; the request flag decides `SignedLate` (as `FiscalResponseParser` already does).
- The certificate serial is field 11 of the QR code (counting the five sums as separate fields), confirmed.
- ZDA in the QR prefix is `AT100` (`_R1-AT100_`), not `AT1`.
- Responses carry extra text signatures on every receipt (decision, counter, sandbox marker). Deposit and withdrawal have no QR item.
- `ftReceiptIdentification` of start, deposit and withdrawal has an empty counter (`ftD#`, `ft11#`).
- Not-found on lookup is an HTTP 400 problem body, not an error state `0x…EEEE_EEEE`.

## Not recorded, still provisional

Written from the documentation on 2026-12-02 and kept because tests use them (Kassen-ID `KILIAN-TEST-1`, invented values):

- `stop` (the script ran without `--include-stop`; it ends the queue)
- `device-failed-sale`, `device-failed-null` (a device failure cannot be provoked in the sandbox)
- `null-sammelbeleg`, `null-ausfall-nacherfassung` (no Sammelbeleg was recorded; the recorded `null` answered with `Ausfall-Nacherfassung`)

Not measured at all: the burst-limit answer (`429`, `Retry-After`; not provoked), and the price.

## Request fields confirmed by the sandbox

`ftCashBoxID` and `ftQueueID` in the body, `cbTerminalID` (a GUID), `ProductNumber` in charge items, charge item flags (return
`0002`, void `0001`), pay item cases (cash `…0001`, card `…0002`, change `…0020_0001`), `…00A8` for deposits and withdrawals with
VAT 0, receipt case flags late `0x0001` and lookup `0x8000`: all were accepted. The sandbox does not say whether the
amounts are *right* (it signs what it gets), so these confirm acceptance only.

## Files

`s1_cloud_capture.py` (the capture script), `S1-CLOUD.md` (how to run it), `S1-summary.json` (statuses and latencies of the run).
