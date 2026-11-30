# Quickstart & Validation: Selectable Printers (Druckerverwaltung)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Connector**: [contracts/connector.md](./contracts/connector.md)

How to check that the feature works. Local setup (Podman network, SQL Server container, test auth) is as in
[002's quickstart](../002-vendor-management/quickstart.md#local-sql-server); every tool runs in a container (`CLAUDE.md`).
Locally `Printers:CredentialStore = Test` and `LabelPrinting:Relay = Test` replace Entra and Web PubSub; the fake connector
plays one installation per printer (`POST /api/test/printers/{id}/fake`).

Prerequisite data: articles "Stumpenkerze rot" (EAN 4006381333931, VK 9,90 €) and "Duftkerze" (no EAN); stock locations
"Laden" and "Lager Keller"; a delivery draft from "Dekowelt" with "Stumpenkerze rot" 6 + 18.

## Automated checks

| Command (full invocations in `CLAUDE.md`) | Covers |
|---|---|
| `dotnet test backend` in the SDK container with `KILIAN_TEST_SQL` | Unit: printer assertion validation, certificate checks (generated certificates), status and queue mapping, `keyCredentials` desired state, default rules. Integration: permission matrix incl. connector token both ways; CRUD, ETags 412/428, `duplicate`, `notChangeable`, `defaultPrinter`; two parallel creates → exactly one default; certificate upload codes; Graph failure → 503 and nothing changed; print with `printerId` (not found, not label, unavailable, routed only to its printer); another printer's job → 410; clear-queue round trip and 10 s `unknown` with fake time; refused assertion stores `RefusedAttemptAt`. Connector tests: two printers in one process never cross jobs; reports only on change; clearing removes only `KILIAN` jobs of the service account; jobs and commands serialized |
| `npm ci && npm test && npm run lint && npm run api:check` in the Node container | `usePrinters` (shared poll, pause when hidden), printer field (pre-selection, disabled options, no override by polls), quick-print state, list/details/printer page/start card, queue clear dialog, upload dialog codes; axe on every screen and dialog |
| `dotnet ef migrations has-pending-model-changes` in the SDK container | Migration `AddPrinters` matches the model |
| E2E: `podman build -t kilian:ci .`, image + SQL Server on `kilian-net`, Playwright container | `printers-us1…us5` at 360 and 1280 px with axe; the 006 label suites updated for the printer field still pass |

## Manual validation (local, fake connector)

As Admin unless stated.

1. **Setup (US1)**: "Admin" → tile "Drucker" → "Drucker anlegen" "Laden", LW450 → type "Etikettendrucker", status "Noch
   nicht eingerichtet", "Standarddrucker". Create "lager keller " → "Lager Keller" exists? no → created, not default. Create
   "laden" → "Dieser Name wird bereits verwendet.". The details page shows the install command; "Kopieren" works.
2. **Certificate (US1)**: generate a test certificate `CN=kilian-printer-<Laden id>` with `openssl req -x509 -newkey rsa:2048
   -nodes -days 365 -subj "/CN=kilian-printer-<id>" -outform DER -out laden.cer` (in a throwaway container), upload → "Zertifikat … gültig bis …"; upload the same file at "Lager Keller" →
   "Dieses Zertifikat gehört zu einem anderen Drucker."; set the fake for "Laden" connected/ready → "Bereit" within 15 s.
3. **Choosing (US2)** as User: article "Stumpenkerze rot" → "Etiketten drucken" → "Drucker" shows "Laden" pre-selected,
   "Lager Keller – Nicht verbunden" disabled. Connect the fake for "Lager Keller" with `noLabels` → selectable as "Lager
   Keller – Keine Etiketten"; print 3 there → the fake records the job for "Lager Keller" only; confirmation names it.
4. **Default and quick print (US3)**: delivery draft line → quick print tooltip "24 Etiketten auf „Laden“ drucken …" → 24
   labels on "Laden". Make "Lager Keller" default → next quick print goes there. Set "Lager Keller" fake to `switchedOff` →
   within 30 s the quick print is disabled with "Standarddrucker „Lager Keller“ ausgeschaltet."; "Etiketten drucken…" still
   works with "Laden". Disconnect all fakes → all print actions disabled, "Kein Etikettendrucker verbunden.".
5. **Maintain (US4)**: "Zugang entziehen" on "Laden" → "Noch nicht eingerichtet", the fake's next call gets 403 and the
   details page shows the refused-attempt warning; "Zertifikat hochladen" again → works. Delete the default while "Laden"
   exists → disabled with the hint; delete "Laden" → gone from dialogs.
6. **Status and queue (US5)** as User: start page card lists both printers with status; open "Lager Keller" → queue of the
   fake (2 jobs, 24 + 3 labels) → "Warteschlange leeren" → "2 Aufträge entfernt."; the queue is empty within 5 s. A fake
   foreign job is neither listed nor removed. The page shows no setup data or history.

## Entra and Graph

Once per environment, by the maintainer (Entra "Application Administrator" and "Privileged Role Administrator" for the
Graph app role assignment):

1. Deploy `infra/identity.bicep` (verified on dev):
   `az deployment group create -g rg-kilian-dev -n identity-011 -f infra/identity.bicep -p environmentName=dev appHost=kilian-dev.kittinger.at selfClientId=<kilian-dev client id> appIdentityPrincipalId=<principalId of id-kilian-dev>`
   (`appHost` is the custom domain when one is configured; `selfClientId` is required once the app registration exists).
   Registrations created by hand or by `identity-fallback.sh` need their `uniqueName` (`kilian-<env>`,
   `kilian-label-connector-<env>`) set first, otherwise the extension tries to create a new app and fails with
   `InvalidIdentifierUri` (see the header of `identity.bicep`). With the new parameter `appIdentityPrincipalId` (KILIAN's managed identity) it becomes an
   owner of `kilian-label-connector-<env>` and gets Graph `Application.ReadWrite.OwnedBy`. Note the output
   `labelConnectorObjectId` and pass it to `main.bicep` (`Printers__ConnectorApplicationObjectId`).
2. **Before prod**, in dev: add a printer and upload a certificate, then redeploy `identity.bicep` and check with
   `az ad app credential list --id <connector app id>` that the entry `kilian-printer-<id>` is still there (research R3
   risk). If it is gone, switch the connector registration to the fallback script for `keyCredentials`-free updates and
   record it in the PR.
3. Check `az ad app credential list` after each upload/withdraw: exactly one entry per printer with a certificate, named
   `kilian-printer-<id>`, no other entry (the 006 certificate disappears with the first write, FR-023).

## Shop rollout (real printers)

1. Before deploying: note the 006 placement values from `C:\Program Files\KILIAN Label Connector\appsettings.json`.
2. Deploy. Labels cannot be printed until step 5 (FR-023; announce the gap).
3. On the print server: `uninstall.ps1 -Legacy`, copy the new binaries.
4. In KILIAN: create "Laden" (LW450). Copy the install command, run it with `-PrinterName "DYMO LabelWriter 450"` and the
   noted placement values.
5. Upload `kilian-printer-<id>.cer` → status "Bereit" within 30 s → print 3 labels from an article → they come out.
6. Second printer (same or another computer): repeat 4–5 with its queue name; print on each from one dialog and check
   each job comes out of its own printer only (SC-002: 20 jobs spread across the printers).

## Printer status spike (first connector task, research R4/R5)

On the print server with the LW450, run the connector in console mode with state logging and record what Windows reports:

| Action | Expected status in KILIAN | Within |
|---|---|---|
| Pause the queue in Windows | Pausiert | 30 s |
| Remove the label roll and print | Keine Etiketten | 30 s |
| Switch the printer off | Ausgeschaltet | 30 s |
| Pull the USB cable | Ausgeschaltet | 30 s |
| Stop the service | Nicht verbunden | 60 s |
| Pull the network cable of the print server | Nicht verbunden | 60 s (else lower keep-alive to 15 s) |
| Two services on one computer, two printers | each job only on its own printer | — |

If the LW450 driver reports nothing when switched off, the mapping falls back to the `WORK_OFFLINE` attribute and job
errors (research R4); record the result in research.md.
