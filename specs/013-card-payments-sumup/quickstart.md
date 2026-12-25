# Quickstart & Validation: Card Payments with SumUp Solo (Kartenzahlung)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md)

How to check that the feature works. Local setup (Podman network, SQL Server container, test auth) is as in
[002's quickstart](../002-vendor-management/quickstart.md#local-sql-server); per `CLAUDE.md` every tool runs in a container. With
test auth on, `FakeSumUpClient` and `InMemoryPinStore` replace SumUp and Key Vault ([contracts/sumup.md](./contracts/sumup.md#test-double)).
The migration `AddCardPayments` runs at startup.

Prerequisite data: as in [010's quickstart](../010-pos-checkout/quickstart.md) (registers "Kassa 1", "Kassa 2" on "Laden", articles,
tax rates), plus an opening deposit of 100,00 € on "Kassa 1".

## Automated checks

| Command (full invocations in `CLAUDE.md`) | Covers |
|---|---|
| `dotnet test backend` in the SDK container with `KILIAN_TEST_SQL` | Unit: `MenuPin` (range, deny list, differs from previous), lock attempt outcome mapping (2xx / 422 firmware or model / other failure keeps support), derived lock state, `MinorUnits`, `SumUpError` table, `CardPaymentStateMachine` (every transition of data-model, success wins), `DayFigures` with card/split/refund rows, SumUp client against fixtures. Integration: permission matrix (User 403 on `/api/card-terminals*`, PIN never in any User response), pairing + lock + failed lock + retry, pairing on firmware without support (422 → `unavailable`, no PIN, no error, payments work), pairing with a non-proving failure (`unknown` + error, payments work), "Menüsperre erneut versuchen" success / unsupported again / other failure, status reads never send a lock request or change support, support lost, activate/renew refused while unsupported (SC-009), renew PIN offline keeps old version, rename/deactivate/delete refusals, register assignment and history; start (all 010 refusals, card refusals, idempotent repeat), settle by poll and by sweeper (fake clock), declined, abort, abort-vs-success race, 60 s timeout → `timedOut`, pending → `unclear` → resolve, two registers on one terminal (one `terminalBusy`), closing/deactivation refused while running, sale recorded on the start day across midnight, card cancellation refund + crash-resume + `refundNotAllowed`, balance only moves by cash parts |
| `npm ci && npm test && npm run lint && npm run api:check` in the Node container | Payment step method control (hidden/disabled/busy), cash-part validation, panel states and texts, polling hooks with fake timers, resume on open, outcome banners, admin terminal pages (add dialog, PIN reveal/hide, renew confirm, lock warning), register form field, overview/closing card blocks; axe on every new screen and dialog |
| `dotnet test backend --filter Category=KeyVault` with `KILIAN_TEST_KEYVAULT` and `KILIAN_TEST_KEYVAULT_CERT` (Lowkey Vault emulator container on `kilian-net`, see [Local Key Vault emulator](#local-key-vault-emulator)) | `KeyVaultPinStore` against a real secrets API: versions, activation, delete |
| `dotnet ef migrations has-pending-model-changes` in the SDK container | Migration matches the model |
| E2E: `podman build -t kilian:ci .`, image + SQL Server on `kilian-net`, Playwright container | `card-us1…us6` at 360, 1024 (touch) and 1280 px with axe, overflow and 44/56 px checks, driving the fake through `/api/test/sumup/readers/{id}`; updated `pos-us1/us2/us3/us7` still pass |
| `az bicep build` / `what-if` (CI) | Key Vault module, role assignment, container app secret references |

## Manual validation scenarios (test auth, fake SumUp)

1. **Pair (US3)** as Admin: "Admin" → "Kartenterminals" → "Kartenterminal hinzufügen", name "Solo Theke", code `TEST0001` →
   details "Online", "Menüsperre: Aktiv". "PIN anzeigen" → 4 digits; history shows "PIN angezeigt". Code `WRONG123` → code message.
   Add "Solo Alt" with the fake's `menuLockSupport = unsupported` → 201, "Online", "Menüsperre nicht verfügbar" + explanation, no PIN, action "Menüsperre erneut versuchen"; a card sale on it works. Make the fake fail the next lock request (`failNext`) and add "Solo Test" → "Menüsperre: Unterstützung unbekannt" + reason, card sale works. On "Solo Alt" set the fake to `supported`, let status refreshes run (open details, payment screen polls) → nothing changes and the fake received no settings call; click "Menüsperre erneut versuchen" → "Menüsperre aktiv", PIN shown, history "Menüsperre aktiviert". Click it while the fake still answers unsupported → unchanged, no error.
2. **Assign (US3)**: "Kassa 1" and "Kassa 2" → Kartenterminal "Solo Theke". Selection tiles show "Karte: Solo Theke – Online".
   As User, `/admin/kartenterminals` → no access; `GET /api/card-terminals/{id}/pin` → 403.
3. **Card sale (US1)**: on "Kassa 1" sell 47,00 €, "Karte" → panel "Bitte Karte an das Terminal halten …"; fake `complete` →
   within 5 s "Verkauf … abgeschlossen (Karte)", empty basket, "Kassastand 100,00 €" unchanged.
4. **Declined (US1)**: sell 11,00 € by card → banner "Die Kartenzahlung wurde nicht durchgeführt …", basket and "Karte" back.
5. **Abort (US2)**: start a card payment, "Zahlung abbrechen" → "Die Kartenzahlung wurde abgebrochen."; set the fake to
   `processing` and abort → "… kann nicht mehr abgebrochen werden …", then `complete` → sale recorded.
6. **Timeout (spec FR-028)**: start, do nothing for 60 s → "Die Kartenzahlung hat zu lange gedauert …". Amount 0,99 € with the
   fake offline → "Ergebnis unklar"; after 5 min an Admin "Als fehlgeschlagen markieren" → reset.
7. **Shared terminal**: start on "Kassa 1", start on "Kassa 2" → "… gerade mit einer anderen Zahlung beschäftigt …".
8. **Reload (FR-026)**: start, reload the page → panel resumes with the basket; `complete` → confirmation.
9. **Split (US4)**: 47,30 €, "Bar + Karte", Bar-Anteil 20,00, Gegeben 50 → Rückgeld 30,00; "Rest mit Karte zahlen" → 27,30 € on
   the terminal; complete → "Kassastand" +20,00 only; details "Bar 20,00 € / Karte 27,30 €".
10. **Closing (US5)**: "Tagesabschluss" → section "Kartenzahlungen" lists 47,00 € and 27,30 €, "Summe Karte 74,30 €"; counting
    the cash only (opening + cash parts) closes the day. While a card payment runs, closing → "Auf dieser Kassa läuft gerade eine
    Kartenzahlung."
11. **Storno (US6)**: cancel the 47,00 € card sale → confirmation "47,00 € werden auf die Karte zurückerstattet." → cancellation
    "Karte −47,00 € (Erstattung)", Kassastand unchanged; cancel the split sale → 27,30 € refunded, 20,00 € paid out in cash. A sale
    of 13,00 € by card → Storno → refund message, nothing recorded.

## Local Key Vault emulator

`KeyVaultPinStoreTests` (`Category=KeyVault`) run the real `SecretClient` against [Lowkey Vault](https://github.com/nagyesta/lowkey-vault)
(`docker.io/nagyesta/lowkey-vault:7.4.0-ubi10-minimal`, multi-arch, tag pinned). The other community emulator tried
(`jamesgoulddev/azure-keyvault-emulator` 3.1.5) accepts `PATCH` on a secret version but ignores the tags, so activation cannot be tested
with it. Lowkey Vault answers for the host name `default.lowkey-vault` (hence the network alias) and, published on the host, for `localhost`.
It serves a fixed self-signed certificate; the test trusts exactly that certificate (read from the running container) and nothing else.

```bash
podman network create kilian-net 2>/dev/null || true
podman run -d --name kilian-kv --network kilian-net --network-alias default.lowkey-vault docker.io/nagyesta/lowkey-vault:7.4.0-ubi10-minimal
mkdir -p "$PWD/.kv" && podman run --rm --network kilian-net -v "$PWD/.kv":/out mcr.microsoft.com/dotnet/sdk:10.0 sh -c \
  "echo | openssl s_client -connect default.lowkey-vault:8443 -servername default.lowkey-vault 2>/dev/null | openssl x509 -out /out/lowkey.crt && chmod 644 /out/lowkey.crt"
podman run --rm --network kilian-net -v "$PWD/.kv":/kvcerts:ro \
  -e KILIAN_TEST_KEYVAULT=https://default.lowkey-vault:8443 -e KILIAN_TEST_KEYVAULT_CERT=/kvcerts/lowkey.crt \
  -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet test backend/tests/Kilian.Api.IntegrationTests --filter Category=KeyVault
podman rm -f kilian-kv; rm -rf "$PWD/.kv"
```

(Keep the certificate directory outside the checkout when possible; `.kv` must not be committed.) Without `KILIAN_TEST_KEYVAULT` the tests are
skipped locally; with `CI=true` they fail. CI starts the container in the `rest` shard of the backend job (`.github/workflows/ci.yml`,
address `https://localhost:8443`, certificate from `openssl s_client`).

## SumUp sandbox and real device (before go-live)

1. Create a SumUp **sandbox merchant** (developer.sumup.com → Terminal payments → Quickstart) and an API key and affiliate key
   (app id `at.kittinger.kilian`) for it.
2. Run the image locally with test auth **off** for SumUp only: set `SumUp__UseFake=false`, `SumUp__MerchantCode`,
   `SumUp__ApiKey`, `SumUp__AffiliateAppId`, `SumUp__AffiliateKey` as `podman run -e` values from the shell environment (never
   in files), and `CardTerminals__PinStore=InMemory`.
3. Open https://virtual-solo.sumup.com with the sandbox merchant, pair it in KILIAN; run scenarios 3–6 and 11 with SumUp's test
   amounts (10,00 € success; 11,00 € declined; 42,55 € wrong PIN; 42,91 € timeout). Check that no SumUp text appears in the UI.
4. With the production merchant in the deployed test environment: pair one real Solo on the shop WiFi, check that the device
   menu asks for the PIN, run one 1,00 € sale and its Storno.

## Azure setup (once per environment)

1. Deploy Bicep (creates Key Vault `kv-kilian-<env>` and grants the app identity "Key Vault Secrets Officer").
2. Operator adds secrets `sumup-api-key` and `sumup-affiliate-key` (`az keyvault secret set --vault-name … --name … --file -`
   from stdin, not on the command line); sets `SumUp__MerchantCode` in `infra/env/<env>.bicepparam`.
3. New revision starts; `GET /health/ready` reports `sumup: configured` (no call to SumUp).
4. Feature 012 (fiscalization): the operator likewise adds the fiskaltrust cloud cashbox secrets `fiskaltrust-cashbox-id` and
   `fiskaltrust-access-token` (`az keyvault secret set --vault-name … --name fiskaltrust-cashbox-id --file -` and the same for the
   access token, each from stdin), then sets `fiscalPosSystemId` and `fiscalEnabled = true` in `infra/env/<env>.bicepparam`
   (`fiscalBaseUrl` is the sandbox URL in dev, production in prod) and redeploys. No middleware is installed on the print server.

## Rollout and rollback

Menu locking (R17): no setting. Terminals work without lock and show "Menüsperre nicht verfügbar" or "Unterstützung unbekannt" while SumUp answers the lock request with "not supported" or fails. After a SumUp firmware update that adds menu locking, an Admin uses "Menüsperre erneut versuchen" per terminal; nothing is automatic.

- Migration is additive. Rolling back to the 011 image is safe until the first card sale; afterwards the old image ignores
  `CardAmount`, so its overview would show card sales' gross turnover from `Amount` (cash) only — fix forward instead.
- 012 runs in parallel: rebase the migration and the `HistoryEntityType`/permission values onto whichever lands first.
