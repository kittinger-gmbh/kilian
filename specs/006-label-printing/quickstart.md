# Quickstart & Validation: Label Printing

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Contracts**: [openapi.yaml](./contracts/openapi.yaml), [connector.md](./contracts/connector.md), [ui-routes.md](./contracts/ui-routes.md)

This guide proves the feature end to end:

- automated suites in Podman, which need no printer;
- the printer spike;
- the one-time shop setup;
- manual scenarios with the real Dymo LabelWriter 450 and the shop's scanners.

Commands follow [CLAUDE.md](../../CLAUDE.md). Nothing is installed on the host.

## Automated checks

Start SQL Server once per session (see CLAUDE.md, with `azure-sql-edge` on Apple silicon). Then run:

```bash
podman run --rm --network kilian-net -e KILIAN_TEST_SQL="Server=kilian-sql,1433;User Id=sa;Password=$KILIAN_SQL_PASSWORD;TrustServerCertificate=True" -v "$PWD":/work -v kilian-nuget:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 dotnet test backend
```

Expected: all green, including the following.

- `Kilian.Api.UnitTests/Labels`:
  - price vectors ("€ 9,90", "€ 1.234,50", "€ 99.999,99");
  - EAN-13 and EAN-8 module patterns (GS1 examples);
  - golden 300 × 300 px PBM images for "4006381333931 / 9,90", "96385074 / 1.234,50" and "2100000000012 / 99.999,99",
    with nothing drawn outside the 1 mm safe area;
  - the decoder reads every golden image back to its EAN;
  - job document: format block, one entry per item in order, copies, gzip;
- `Kilian.Api.IntegrationTests/Articles`:
  - first EAN becomes main; a further EAN keeps the main; `mainEan` switch writes "mainEan" history;
  - removing the main picks the earliest added; removing the last leaves none;
  - the filtered index refuses a second main;
  - the migration backfill on seeded legacy rows (SC-005).
- `Kilian.Api.IntegrationTests/Labels`:
  - auth matrix: no token 401; no role 403; a user token on connector endpoints 403; a connector token on user
    endpoints 403;
  - `noEan`, `articleNotFound`, `jobIdReused`, count and items limits; `failed` / `printerOffline` without a relay;
  - `sent` / `failed` / `unknown` / `notReached` with `FakeTimeProvider`;
  - duplicate `jobId` returns the first outcome; a second fetch gets 410; expiry racing a fetch;
  - two parallel jobs both complete (SC-006);
  - purge after 24 h; no history entry and no stock change after printing (FR-017).
- `Kilian.LabelConnector.Tests`:
  - de-duplication of doorbells; strict one-at-a-time processing;
  - printer status → reason mapping, with no fetch on a bad status;
  - no result after a mid-stream error;
  - `Lw450Encoder` output byte for byte against committed streams for the golden PBM files (header, `copies` × label,
    form feeds); a format mismatch (dpi, size) is refused as `failed` / `printerError`;
  - back-off and re-negotiate after close.

Then the migration check from CLAUDE.md (`dotnet ef migrations has-pending-model-changes`) must report no pending
changes.

Frontend:

```bash
podman run --rm -v "$PWD":/work -v kilian-node-modules:/work/frontend/node_modules -w /work/frontend docker.io/library/node:24 sh -c "npm ci && npm test && npm run lint"
```

Expected: the component and axe tests for `LabelPrintDialog`, `BulkLabelPrintDialog`, the EAN list field (one EAN,
several EANs, remove main), the details action and its hints, and the delivery line buttons (labels with counts, the
disabled states, prefill and rounding, the >50 path), plus `formatLabelPrice` with the same vectors as the backend.

E2E against the locally built image (`podman build -t kilian:ci .`, container setup from the CI `image-e2e` job).
The E2E mode sets `LabelPrinting__Relay=Test`, so the in-process fake connector records decoded labels at
`GET /api/test/label-jobs`.

- `labels-us1-details.spec.ts`: print 3 labels for "Stumpenkerze rot", and the fake connector holds 3 labels with
  EAN "4006381333931" and "€ 9,90". Invalid counts are refused. With `POST /api/test/label-printer {state:"offline"}`, the
  dialog stays open with "… Der Etikettendrucker ist nicht erreichbar …".
- `labels-us2-main-ean.spec.ts`: add a custom EAN, switch the main EAN, save; check the history line and that the
  printed label carries the custom EAN; remove it, and the first EAN is main again.
- `labels-us3-delivery.spec.ts`:
  - 6 + 18 gives 24 labels at once, and the button's name says "24 Etiketten …";
  - 2,5 opens the dialog prefilled with 3;
  - 60 opens the dialog with the limit message;
  - an article without EAN gets disabled buttons and the hint;
  - a finalized delivery: "Alle Etiketten drucken", one line set to 0, one job in line order, and the confirmation
    names labels and articles.

Each runs at 360 and 1280 px, keyboard only, with axe.

## Printer spike (first implementation task, research R5)

You need the LW450 on the print server with an S0929120 roll, and the connector built from the branch. Until the
identity is set up, the connector can run in console mode with `--file <document.json>`: it encodes a job document
with its printer profile, writes it to the queue, and skips KILIAN.

1. Generate a calibration document with the unit-test helper (`dotnet test --filter LabelCalibration` writes
   `artifacts/labels/calibration.json`). It has a 300 × 300 px image with a frame at the image edges, the 1 mm safe area
   and a 10-px ruler on both axes, followed by the three golden labels.
2. Print it on the print server:

   ```powershell
   .\Kilian.LabelConnector.exe --file calibration.json
   ```

3. Measure:
   - the frame offset from the label edge, giving `Printer:DotTab` and `Printer:TopOffsetLines`;
   - the label pitch, giving `Printer:LabelLines`;
   - whether one form feed lands on the next label;
   - whether the safe area is printed completely. If the printer's margins reach into it, widen the margin in
     `LabelFormat` and regenerate the golden files.
4. Scan the three labels with every shop scanner: each must read on the first attempt. Check that the price is legible
   at arm's length.
5. Write the measured values as defaults into the connector's `appsettings.json` (section `Printer`), and note them in
   the PR. KILIAN's configuration does not change.

## Shop setup (once per environment with a printer)

1. **Infrastructure**: set `deployLabelRelay = true` in `infra/env/<env>.bicepparam`, then run
   `az deployment group what-if` and deploy through the pipeline. Check the outputs:
   - the Web PubSub endpoint is set as `LabelPrinting__WebPubSubEndpoint` on the Container App;
   - the app identity has "Web PubSub Service Owner".
2. **Connector on the print server** (administrator PowerShell, artifact `kilian-label-connector-win-x64.zip` from
   CI):

   ```powershell
   .\install.ps1 -KilianBaseUrl https://<host> -TenantId <tenant> -KilianClientId <kilian client id> -PrinterName "DYMO LabelWriter 450"
   ```

   It creates the certificate, writes `kilian-label-connector.cer`, and prints the thumbprint. The service is created
   but not started, because the identity does not exist yet.
3. **Identity** (maintainer, Entra Application Administrator), passing the certificate:

   ```bash
   az deployment group create -g rg-kilian-<env> -f infra/identity.bicep -p environmentName=<env> appHost=<host> selfClientId=<kilian client id> labelConnectorCertificate="$(cat kilian-label-connector.cer)"
   ```

   Output: `labelConnectorClientId`. Enter it into the connector's `appsettings.json` (`Connector:ClientId`) and start
   the service with `Start-Service KilianLabelConnector`.
4. **Check**:
   - The Event Log (source "KILIAN Label Connector") shows "Connected".
   - In Application Insights, `GET /api/label-connector/negotiate` returned 200.
   - Print one label from the article details page on a shop PC, and one from a phone on mobile data: both come out
     of the shop printer.
5. **Note** the certificate expiry date (2 years) in the operations notes. Renew with `install.ps1 -RenewCertificate`
   (research R7).

## Manual validation scenarios (shop, real printer)

| # | Scenario | Expected |
|---|---|---|
| M1 | Story 1 independent test: "Stumpenkerze rot" (EAN 4006381333931, VK 9,90), 3 labels | 3 labels, each scanning as 4006381333931, "€ 9,90" below; status bar "3 Etiketten für „Stumpenkerze rot“ gedruckt."; first label within 10 s (SC-003); under 15 s from opening the page (SC-001) |
| M2 | Story 2 independent test: create the article, add a custom EAN, switch main, print | The label shows 2100000…; the history line "Haupt-EAN: … → …" |
| M3 | Story 3 independent test: delivery "Dekowelt", Laden 6 + Lager Keller 18, "24 Etiketten für Liefermenge drucken" | 24 labels, no dialog (SC-002) |
| M4 | SC-004 run: 50 labels across an EAN-13, an EAN-8 and a custom EAN, in one bulk job | All 50 scan on the first attempt with each shop scanner; the labels come out in line order |
| M5 | Double-click "Drucken", and two devices printing at once | Exactly the requested numbers; jobs not interleaved (SC-006) |
| M6 | Pause the queue on the print server, then print | "… Der Drucker ist angehalten."; nothing printed after resuming |
| M7 | Stop the service, then print | "… Der Etikettendrucker ist nicht erreichbar …" at once |
| M8 | Pull the network cable of the print server while a 50-label job spools | "Unklar, ob die Etiketten gedruckt wurden …"; after reconnecting, the service logs "Connected" again and the next print works |
| M9 | Reconnect the shop router (new public IP) | The connector reconnects; printing works again within about 1 minute |
| M10 | No browser print dialog appears in any scenario, on PC, tablet and phone (SC-007) | — |

Record the M1, M4 and M8 results, with the scanner models and timings, in the PR description.
