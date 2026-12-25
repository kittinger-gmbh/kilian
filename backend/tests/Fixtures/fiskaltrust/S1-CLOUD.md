# Spike S1: fiskaltrust CloudCashBox sandbox capture

Purpose: record how the fiskaltrust PosSystem API v2 sandbox really answers (receipts, replay,
lookup, late signing, journals, latency), so that the provisional fixtures in this folder can be
replaced (task T007). The script is `s1_cloud_capture.py` in this folder. It runs in a throwaway
Python container and writes into `recorded/`.

## Prerequisites

1. A sandbox account at https://portal-sandbox.fiskaltrust.at.
2. Order a CloudCashBox for Austria via Rollout Management. Do NOT add the Carefree bundle and do
   NOT add the FinanzOnline notification entitlement.
3. Obtain the values the script needs:
   - cashbox id (`FISKALTRUST_CASHBOX_ID`)
   - access token (`FISKALTRUST_ACCESS_TOKEN`)
   - POS system id (`FISKALTRUST_POSSYSTEM_ID`)
   - queue id 1 (`FISKALTRUST_QUEUE_1`), and queue id 2 if the cashbox has one
     (`FISKALTRUST_QUEUE_2`, optional; needed only for `--include-yearly`)
4. Podman machine running (`podman machine start` if needed). Pull the image once:
   `podman pull docker.io/library/python:3`.

Never write these values into a file, a shell history or a chat. The script redacts them from every
saved file, but the values must still not leave your machine.

## Run it (on the Mac, zsh)

Enter the values in the shell. `read -s` hides the input and nothing is written to disk:

```zsh
cd /Users/benedikt/Code/kilian/.claude/worktrees/011-fiscalization
read -s "FISKALTRUST_CASHBOX_ID?Cashbox id: "; echo
read -s "FISKALTRUST_ACCESS_TOKEN?Access token: "; echo
read -s "FISKALTRUST_POSSYSTEM_ID?POS system id: "; echo
read -s "FISKALTRUST_QUEUE_1?Queue 1 id: "; echo
read -s "FISKALTRUST_QUEUE_2?Queue 2 id (Enter to skip): "; echo
export FISKALTRUST_CASHBOX_ID FISKALTRUST_ACCESS_TOKEN FISKALTRUST_POSSYSTEM_ID FISKALTRUST_QUEUE_1 FISKALTRUST_QUEUE_2
```

Bash users: replace each `read -s "NAME?prompt"` with `read -s -p "prompt" NAME; echo`.

Then run the capture. `-e NAME` without a value passes the variable from the shell, so the values
never appear on the command line:

```zsh
podman run --rm \
  -e FISKALTRUST_CASHBOX_ID -e FISKALTRUST_ACCESS_TOKEN -e FISKALTRUST_POSSYSTEM_ID \
  -e FISKALTRUST_QUEUE_1 -e FISKALTRUST_QUEUE_2 \
  -v "$PWD/backend/tests/Fixtures/fiskaltrust":/work -w /work \
  docker.io/library/python:3 python s1_cloud_capture.py --include-yearly
```

Options:

- `--include-yearly`: also sends the yearly receipt on queue 2 (skipped when queue 2 is empty).
- `--include-stop`: also sends the stop receipt. It ends the queue for good. Only add it for a
  sandbox queue you no longer need. It runs last, after all other steps.
- `--dry-run`: prints the planned requests with secrets redacted, sends nothing, writes nothing.
- `--base-url URL`: overrides `https://possystem-api-sandbox.fiskaltrust.eu/v2`.

Clean up afterwards:

```zsh
unset FISKALTRUST_CASHBOX_ID FISKALTRUST_ACCESS_TOKEN FISKALTRUST_POSSYSTEM_ID FISKALTRUST_QUEUE_1 FISKALTRUST_QUEUE_2
git status
```

Check that `git status` shows only `recorded/` as new. If a secret appears in `recorded/`, do not
send it. Tell the maintainer and delete the folder.

## What to send back

1. The whole `backend/tests/Fixtures/fiskaltrust/recorded/` folder (one `*.request.json` and
   `*.response.json` per case, plus `S1-summary.json`).
2. The console output of the run (it contains only redacted values).
3. Any notes on steps that failed, with the HTTP status.

The script exits with code 1 if the echo fails. Then send the echo response and the console output
only, and stop there.

## Open points from README.md that the run answers

The README lists the unverified fixture points. The run answers these:

- Receipt cases and flags: start, sale, return, void, deposit, withdrawal, card, split, null,
  monthly, yearly and stop all accepted with the documented `ftReceiptCase` values (README
  "Cases"). Check the status codes and the `ftState` values in `S1-summary.json`.
- Unsure 1 and 2 (charge item return and void flags `0002` and `0001`): the sale-return and
  cancellation responses show the `ftChargeItemCase` values and the `VATAmount` the service
  computed.
- Unsure 3 (lookup flag `0x8000`, found and not found): see the `lookup-found` and
  `lookup-not-found` entries, their HTTP status (200, 400, 404?) and the `ftState` returned for
  unknown references (expected `0x4154_2000_EEEE_EEEE`).
- Unsure 4 (late flag `0x0001`): the `late-sale` entry shows `ftState`; check whether bit `0x08`
  is set on the response itself.
- Unsure 5 (cancellation amounts): the `cancellation` and `cancellation-card` responses show the
  QR sums and the cash and card pay item echo.
- Unsure 6 (card pay item `0x...0002` accepted): the `sale-card` entry.
- Unsure 7 (deposit and withdrawal, VAT rate 0, QR sums): the `deposit` and `withdrawal` responses.
- Unsure 8 (text signatures, format `0x01`, type `0x4154_2000_0000_0003`, start and stop QR items):
  check the `start`, `monthly`, `null` and `stop` signature items.
- Unsure 9 (device failure): NOT TESTABLE from the client side. The summary says so. To capture it,
  fiskaltrust support has to put a sandbox queue into a failure state. Then record one sale and one
  null receipt by hand and save them as `device-failed-sale.response.json` and
  `device-failed-null.response.json` in `recorded/`.
- Unsure 10 (QR format): the `_R1-` prefix, the five sum fields, the Base64 lengths and the
  `ft{n}#{n}` identification in `receipt_identification`.
- Unsure 11 (`ftState` of a normal response): the `ft_state_hex` column in the summary. Real queues
  may add `0x10`, `0x20` or `0x80`.
- Unsure 12 (response body shape): compare the saved responses with the fixtures. Note the extra
  fields such as `ftChargeLines`, `ftPayLines`, `ftStateData`.
- Unsure 13 (journal shapes): the `journal-status` and `journal-dep7` responses. The request body
  (`From`, `To`, `ftJournalType` with the DEP-7 type `0x4154_2000_0000_1002`) is itself a guess, and
  the endpoint may need query parameters instead. Record the status code and the body either way.
- Unsure 14 (conflict and replay statuses): `replay-200` (expected 200) and `conflict-409` (expected
  409). Record the real status and body.
- Unsure 15 (request fields): the request files show what was sent. The run tests `ftCashBoxID`,
  `cbTerminalID`, `ProductNumber` in charge items and the absence of `ftPayItemID`.

Also check the latency column in the summary (the spike asks for latency per request).

## Known assumptions in the script (check on the first run)

- Endpoint paths under the base URL: `POST /echo`, `POST /sign` (receipts), `POST /journal`.
  The queue is selected by `ftQueueID` in the body.
- Authentication: no bearer token. Every request carries `x-cashbox-id`, `x-cashbox-accesstoken`
  and `x-possystem-id`. Every call, echo and journal included, also carries `x-operation-id` (a fresh UUID, or the same UUID
  on replays). The constants are `HEADER_CASHBOX_ID`, `HEADER_ACCESS_TOKEN`, `HEADER_POSSYSTEM_ID`
  and `HEADER_OPERATION_ID`, set in `build_headers`. The saved request files record these headers
  with the cashbox id, token and POS system id redacted.
  If the sandbox answers 401 or 403, check these header names first.
- The journal request body. The script sends `ftJournalType`, `ftCashBoxID`, `ftQueueID` and, for
  DEP-7, `From` and `To` (UTC day start to now). If the response is a 400 that names the missing
  field, record it and note the field.
