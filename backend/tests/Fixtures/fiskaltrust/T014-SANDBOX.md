# T014: Verrechnung amounts in the fiskaltrust sandbox

`clearing_capture.py` sends an echo and two sales to the sandbox: 12,00 € at 20 % plus 7,00 € with
`0x4154_2000_0000_0067`, then 13,00 € plus 8,00 € with the fallback `0x4154_2000_0000_0017`. It reads
from each RKSV signature whether the Verrechnung amount is in the 0 % group (research R13).

**Done on 2026-12-27**: both values were signed in the 0 % group, the app uses `0x4154_2000_0000_0067` (research R13). The
answers are `clearing-*.json` in this folder.

**Queue:** the answers came from the same queue whichever queue id was entered, so the cashbox seems to decide it. That queue
must be started and not stopped. For a new sandbox cashbox add `--start` once: it sends a start receipt first, which cannot be
undone. The script never sends a stop receipt.

Enter the four values (`read -s` hides them and writes nothing to disk):

```zsh
cd /Users/benedikt/Code/kilian/.claude/worktrees/017-kommissionsware
read -s "FISKALTRUST_CASHBOX_ID?Cashbox id: "; echo
read -s "FISKALTRUST_ACCESS_TOKEN?Access token: "; echo
read -s "FISKALTRUST_POSSYSTEM_ID?POS system id: "; echo
read -s "FISKALTRUST_QUEUE_1?Queue 1 id: "; echo
export FISKALTRUST_CASHBOX_ID FISKALTRUST_ACCESS_TOKEN FISKALTRUST_POSSYSTEM_ID FISKALTRUST_QUEUE_1
```

Run it (add `--dry-run` at the end to see the requests without sending them):

```zsh
podman run --rm \
  -e FISKALTRUST_CASHBOX_ID -e FISKALTRUST_ACCESS_TOKEN -e FISKALTRUST_POSSYSTEM_ID -e FISKALTRUST_QUEUE_1 \
  -v "$PWD/backend/tests/Fixtures/fiskaltrust":/work -w /work \
  docker.io/library/python:3 python clearing_capture.py
```

Clean up:

```zsh
unset FISKALTRUST_CASHBOX_ID FISKALTRUST_ACCESS_TOKEN FISKALTRUST_POSSYSTEM_ID FISKALTRUST_QUEUE_1
git status --short backend/tests/Fixtures/fiskaltrust
```

## What the result means

The last lines ("Ergebnis", "Entscheidung") say which value to use:

- `…0067` accepted and its amount in the 0 % group: the app uses `…0067`.
- otherwise, `…0017` in the 0 % group: the app uses the fallback `…0017`.
- neither: the decision in R13 has to be revisited.
- "Kein vollständiges Urteil": nothing is decided. Fix the cause printed above and run it again.

## What to send back

Only the printed output and the redacted files
`backend/tests/Fixtures/fiskaltrust/recorded/clearing-*.json`. Never send the four values.
