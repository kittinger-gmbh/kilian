# Research: Selectable Printers (Druckerverwaltung)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-11-27

This feature builds on feature 006 ([research](../006-label-printing/research.md)). Everything not named here stays as decided
there: label rendering in KILIAN (R4), the job document and LW450 encoding in the connector (R5), Web PubSub as a doorbell
only (R1, R2), the job state machine with the 5 s fetch and 20 s result limits (R9), and the fake connector for E2E (R12).

## R1. One app registration, one certificate per printer

- **Decision**:
  - The existing connector app registration (`kilian-label-connector-<env>`, 006 R7) becomes the one registration for all
    printers. It keeps the app role `LabelConnector` and its role assignment.
  - Each printer's device is **one certificate credential** (`keyCredentials` entry) on that registration, with
    `displayName = kilian-printer-<printerId>` and `customKeyIdentifier` = the certificate's SHA-1 thumbprint. This is the
    "name in Entra" that identifies the printer (maintainer decision, 2026-11-27).
  - The certificate is created by `install.ps1` on the connector computer with subject `CN=kilian-printer-<printerId>` and a
    non-exportable key, valid 2 years. The Admin uploads the public part (`.cer`) on the printer's details page.
  - KILIAN writes the whole `keyCredentials` collection from its own database (desired state): one entry per printer with a
    certificate. A write therefore also removes stale entries, including the certificate of the 006 installation (FR-023).
- **Rationale**:
  - Constitution IV: authentication stays with Entra, no secret exists anywhere (only public keys are uploaded and stored),
    the private key never leaves the shop computer. Same credential model as 006 R7, moved from Bicep to the admin UI.
  - One registration avoids KILIAN creating app registrations and service principals and assigning app roles, which needs
    `AppRoleAssignment.ReadWrite.All` (tenant-wide privilege escalation risk).
- **Alternatives considered**:
  - *One app registration per printer, created by KILIAN*: clean token-level separation, but needs role assignment rights or
    an API without role checks; rejected by the maintainer.
  - *One-time pairing code*: KILIAN would hold a short-lived hashed secret, and the connector would need an anonymous
    endpoint; rejected by the maintainer.
  - *A KILIAN-issued device secret*: custom credential storage, forbidden by Constitution IV.

## R2. Proving the printer: the printer assertion

- **Problem**: an Entra client-credentials token does not say which of the registration's certificates signed the client
  assertion. With one registration, the token proves "a registered printer certificate", not "which printer".
- **Decision**: every connector call carries, next to the Entra bearer token, a **printer assertion** in the header
  `Kilian-Printer-Assertion`: a compact JWS (RS256) signed with the same certificate key.
  - Header: `alg: RS256`, `typ: JWT`, `x5t: <base64url SHA-1 thumbprint>`.
  - Claims: `sub` = printer id, `aud` = `<KilianBaseUrl>/api/printer-connector`, `iat`, `exp` (at most 120 s after `iat`).
  - KILIAN looks up the printer by `sub`, compares `x5t` with the stored thumbprint, verifies the signature with the stored
    public certificate, checks `aud`, `exp` and `iat` (±60 s clock skew) and the certificate's validity period.
  - A failed check answers 403 `printerAssertionInvalid` and, when `sub` names an existing printer, stores the time as
    `RefusedAttemptAt` (FR-011 warning). No replay cache: a replay needs a valid Entra token, which needs a registered key.
- **Rationale**: immediate revocation. An Entra token lives 60 to 90 minutes and cannot be revoked; the assertion is checked
  against KILIAN's database on every call, so removing or replacing a certificate takes effect at once (SC-006, 10 s).
  Together with R5 (closing the Web PubSub connections) nothing reaches the old installation any more.
- **Alternatives considered**:
  - *mTLS to the Container App*: needs client certificate mode on the ingress for all traffic and custom validation; heavier.
  - *Printer id in a plain header*: any installation of any printer could claim any printer (violates FR-009).
- **Library**: `Microsoft.IdentityModel.JsonWebTokens` comes with
  `Microsoft.AspNetCore.Authentication.JwtBearer` (already referenced); no new package. The connector signs with `System.Security.Cryptography` (RSA from the certificate) and
  writes the three base64url parts itself (about 30 lines), so it gains no package either.

## R3. KILIAN writes Entra through Microsoft Graph

- **Decision**:
  - KILIAN's user-assigned managed identity gets the Graph application permission **`Application.ReadWrite.OwnedBy`** and
    is made an **owner** of the connector app registration (both in `infra/identity.bicep`, deployed by the maintainer).
    `OwnedBy` lets it change only applications it owns: the connector registration and nothing else.
  - A small `GraphPrinterCredentials` class sends `PATCH https://graph.microsoft.com/v1.0/applications/{objectId}` with the
    full `keyCredentials` list (type `AsymmetricX509Cert`, usage `Verify`, `key` = DER, `displayName`, `startDateTime`,
    `endDateTime`). Token by `DefaultAzureCredential` for `https://graph.microsoft.com/.default`, plain `HttpClient`.
  - The connector registration's object id reaches the app as `Printers__ConnectorApplicationObjectId` (output of
    `identity.bicep`, parameter of `main.bicep`).
  - `identity.bicep` no longer declares `keyCredentials` on the connector registration and drops the parameter
    `labelConnectorCertificate`, so a redeploy does not overwrite KILIAN's entries. **Risk**: the Graph Bicep extension
    must leave an omitted collection unchanged; verified with `what-if` and a redeploy in dev before prod
    ([quickstart](./quickstart.md#entra-and-graph)). The fallback script gets the same change.
- **Serialization**: every printer write runs in one transaction that first takes the application lock `printers`
  (`sp_getapplock`, exclusive, transaction owner). The Graph PATCH happens inside the transaction, after the database
  change and before the commit; when Graph fails, the transaction is rolled back and the request answers 503
  `identityProviderUnavailable` with a German message. Writes are rare (Admin actions), so holding the lock for one Graph
  call (about 300 ms) is acceptable.
- **Consistency**: if the commit fails after a successful PATCH, Entra holds one entry too many or too few; the next printer
  write corrects it (desired state). KILIAN's own assertion check (R2) is authoritative in the meantime, so an extra Entra
  entry grants nothing.
- **No package**: the Graph SDK is not added; one PATCH with `HttpClient` is simpler (Principle II).
- **Test**: `Printers:CredentialStore = Test` (only with the E2E/test switch) keeps the list in memory; integration tests
  assert the desired list.

## R4. Status and queue reporting (connector to KILIAN)

- **Decision**:
  - The connector reads the local queue every **2 s** (`GetPrinter` level 2 and `EnumJobs` level 1, local and cheap) and
    sends `PUT /api/printer-connector/state` **only when something changed** and once after every (re)connect. The body
    has the status, the printer's message and the queue snapshot.
  - Status mapping, first match wins: `Offline` or `NotAvailable` or `ServerUnknown` → `switchedOff`; `Paused` → `paused`;
    `PaperOut` or `PaperProblem` → `noLabels`; `Error`, `PaperJam`, `DoorOpen`, `UserIntervention` → `error`; else `ready`.
    The Dymo spike (quickstart) confirms what Windows reports when the LW450 is unplugged or switched off; if it reports
    nothing, the connector also treats "the USB port is gone" (`PRINTER_ATTRIBUTE_WORK_OFFLINE` set) as `switchedOff`.
  - Queue: jobs of the configured print queue whose document name starts with `KILIAN ` and whose user is the service
    account, oldest first; state `printing` (`JOB_STATUS_PRINTING`), `error` (`ERROR`, `OFFLINE`, `PAPEROUT`, `BLOCKED_DEVQ`,
    `USER_INTERVENTION`), else `waiting`. The document name is `KILIAN <jobId> <labelCount>` so the label count survives a
    connector restart. At most 50 entries are sent (the rest counted in `more`).
  - KILIAN stores the last report in `PrinterStates` (one row per printer, separate from `Printers` so reports do not change
    the Admin's ETag, as `RegisterState` in feature 010).
- **Why no heartbeat**: a report every 60 s would keep the scale-to-zero Container App awake around the clock (Constitution V).
  Presence comes from Web PubSub instead (R5). Reports only happen when a printer changes or prints, when the app is
  usually awake anyway.
- **Alternatives considered**: spooler change notifications (`FindFirstPrinterChangeNotification`): no polling, but more
  P/Invoke and threading for no visible gain at 2 s; a heartbeat (cost, see above).

## R5. Presence ("Nicht verbunden") and per-printer routing

- **Decision**:
  - Each installation connects to Web PubSub as user **`printer-<printerId>`** (negotiate answers the URL for the asserted
    printer only). Doorbells and commands go to that user (`SendToUser`), so a job reaches only its printer's
    installation (FR-009).
  - Presence: `UserExists("printer-<id>")`, cached for 5 s per printer in `IMemoryCache`. A printer is "Nicht verbunden" when
    no connection exists, whatever its last report said.
  - Lost connections: the connector's WebSocket keep-alive is 30 s (006); Web PubSub drops a connection that misses pings.
    The spike measures the time from pulling the network cable to "Nicht verbunden"; target ≤ 60 s (FR-004b). If it is
    longer, the connector's keep-alive is lowered to 15 s.
  - Revoke, replace or delete: KILIAN calls `CloseUserConnectionsAsync("printer-<id>")` after the commit, so the old
    installation is cut off at once; its reconnect fails at negotiate (R2).
  - Duplicate installations with the same printer id but an unregistered certificate never pass negotiate.
- **Web PubSub tier**: Free_F1 (20 concurrent connections, 20.000 messages/day) still fits: one connection per printer, only
  doorbells and commands as messages. Above about 15 printers the Standard tier would be needed; the shop has 1–3.

## R6. Clearing the queue (KILIAN to connector)

- **Decision**:
  - `POST /api/printers/{id}/queue/clear` (permission `printers.queue.clear`, Users and Admins) checks presence, stores a
    `PrinterCommands` row (`Pending`, actor, 24 h retention like jobs), rings `printer-<id>` with
    `{"commandId":"…","command":"clearQueue"}` and waits up to **10 s**, polling the row every 250 ms (same pattern as jobs).
  - The connector handles commands in the **same single worker loop as jobs**, so a clearing never interleaves with a job
    being handed to the spooler (spec edge case). It deletes each matching spooler job (`SetJob` … `JOB_CONTROL_DELETE`; the
    service account owns its documents, so no extra Windows right is needed), then posts
    `POST /api/printer-connector/commands/{id}/result` with `removedJobs` and `removedLabels`, then a fresh state report.
  - Outcomes for the User: `done` (with counts), `failed` (connector reported an error), `unknown` (no result in 10 s).
  - Log line `PrinterQueueCleared {PrinterId} {Outcome} {RemovedJobs} {RemovedLabels} UserOid={UserOid}` (FR-004d).
- **Alternatives considered**: putting the clear request into the state report path (connector polls KILIAN): needs polling
  from the shop and wakes the app; the doorbell already exists.

## R7. Printing to a selected printer

- **Decision**:
  - `POST /api/label-prints` gains the required field `printerId`. Checks in this order, after the 006 body validation:
    printer exists (404 `printerNotFound`), is a label printer (409 `notLabelPrinter`), is available (409
    `printerUnavailable` with `printerStatus`: not connected, not set up, or `switchedOff`). Then the 006 article checks.
  - `LabelPrintJobs` gains `PrinterId`; fetch and result accept a job only from the installation of that printer (else 410,
    as for an unknown job, so other printers' jobs are not revealed).
  - A job whose printer is deleted while it waits ends as in 006 (`Expired` → `notReached`, or `unknown`); it never moves.
  - The failure reason `printerOffline` from the spooler now reads "ausgeschaltet" in German; reasons are otherwise unchanged.
- **Default**: `Printers.IsDefault`, at most one row with `1` (filtered unique index), always exactly one label printer when
  any exist (enforced under the `printers` lock: first printer becomes default; delete of the default refused while others
  exist; "set default" clears and sets in one transaction).
- **Quick print**: the frontend uses the default printer from `GET /api/printers`; it sends its id explicitly. There is no
  server-side "default" shortcut, so a reassignment between page load and click is visible in the confirmation (FR-019).

## R8. Live updates in the browser

- **Decision**: polling `GET /api/printers` (and `GET /api/printers/{id}` for the queue) with a new hook `usePrinters`,
  paused while the tab is hidden (`document.visibilityState`):
  - printer page and admin details page: every **5 s** (queue, FR-004c 10 s);
  - start page card, admin list, open print dialogs: every **15 s**;
  - article details and delivery editor (availability of print actions): every **30 s**.
  One shared poll per page via a small store, so twenty delivery lines do not poll twenty times.
- **Cost**: polling keeps the app awake while a page is visible. In shop hours the app is mostly awake through sales anyway;
  the added idle time is billed at the idle rate. Estimate: under €3/month (plan, Constitution V).
- **Alternatives considered**: Web PubSub push to browsers (no polling, wakes nothing): needs a browser negotiate, a second
  hub and client code; more moving parts than the gain justifies today. Can replace the hook later without API changes.

## R9. Several installations on one computer

- **Decision**:
  - One copy of the binaries in `C:\Program Files\KILIAN Label Connector\`. Per printer one Windows service
    `KilianPrinter_<printerId:N>` (display name `KILIAN Drucker-Connector – <queue name>`), virtual account
    `NT SERVICE\KilianPrinter_<id>`, its configuration in `C:\ProgramData\KILIAN\Printers\<printerId>\appsettings.json`,
    passed as `--config <path>`. The Event Log source stays shared; every entry names the printer id.
  - `install.ps1 -PrinterId <id> -PrinterName "<queue>"` creates or reuses the certificate `CN=kilian-printer-<id>`, grants
    that service's account read access to its key only, writes `kilian-printer-<id>.cer`, and prints the next step
    ("Zertifikat in KILIAN hochladen"). `uninstall.ps1 -PrinterId <id>` removes one service.
  - The details page shows the full install command with all values filled in (tenant id, connector client id, KILIAN scope,
    base URL, printer id); only the queue name and placement values are left to the Admin.
  - The 006 service `KilianLabelConnector` is removed by `uninstall.ps1 -Legacy` (FR-023, quickstart).
- **Connector configuration** gains `Connector:PrinterId`; `PrinterName` stays the local queue. The 006 printer profile
  (`Printer` section) is unchanged per installation.

## R10. Certificate upload checks

- Accept `.cer`/`.crt`/`.pem` up to 16 KB, DER or PEM, parsed with `X509CertificateLoader` (.NET 9+).
- Refuse with 400 and a code each: `certificateInvalid` (not parseable, not RSA ≥ 2048 bit, or has a private key part),
  `certificateExpired` (`NotAfter` past, or `NotBefore` more than 5 minutes in the future), `certificateWrongPrinter`
  (subject is not `CN=kilian-printer-<this id>`), `certificateTooLong` (valid for more than 3 years),
  `certificateInUse` (thumbprint belongs to another printer, 409).
- Stored: DER bytes (public), SHA-1 thumbprint (for `x5t` and Entra `customKeyIdentifier`), `NotAfter`. A public certificate
  is not a credential secret; the credential lives in Entra and on the shop computer.
- Warning from 30 days before `NotAfter` in the list and details page (and on the printer page for Users); the connector keeps
  its 006 Event Log warning.

## R11. Permissions and routes

- New permissions in `Permissions.cs`:
  - `printers.view` (User, Admin): list, printer page, status, queue.
  - `printers.queue.clear` (User, Admin): clear a queue.
  - `printers.manage` (Admin): create, rename, default, certificate upload/remove, delete, setup data, history.
- `labels.print` is unchanged; the print dialogs read printers with `printers.view`, which every printing role has.
- Frontend routes: `/admin/drucker` (list), `/admin/drucker/:id` (details, Admin), `/drucker/:id` (printer page, Users and
  Admins). The admin section's sidebar and index gain "Drucker".
- History: `HistoryEntityType.Printer = 10`, fields `name`, `isDefault`, `certificate` (expiry date as text, or `null` when
  removed). Status changes and queue clearing are not recorded there (FR-005a). Entries are deleted with the printer.

## R12. Testing

- **Unit**: printer assertion validation (valid, wrong `x5t`, wrong `sub`, expired, wrong `aud`, bad signature, expired
  certificate), certificate upload checks with generated certificates, status mapping table, queue filter and document-name
  parsing, `keyCredentials` desired-state builder, default rules.
- **Integration** (SQL Server container): every printer endpoint with the auth matrix (Admin, User, connector token both ways),
  ETags and 412/428, the `printers` lock under two parallel creates (exactly one default), delete rules, printing with
  `printerId` (not found, wrong type, unavailable, routed only to its printer's installation), fetch of another printer's
  job → 410, clear-queue round trip with fake time, refused assertion stores `RefusedAttemptAt`.
- **Connector tests** (Linux, fakes): two workers with two printer ids in one process never cross jobs; state reports only
  on change; clearing removes only `KILIAN` jobs of the service account; commands and jobs serialized.
- **E2E**: the fake connector (006 R12) becomes per printer: `POST /api/test/printers/{id}/fake` sets connected/state/queue;
  one journey per story at 360 and 1280 px.
- **Manual** (quickstart): Dymo status spike (switched off, unplugged, paper out), two services on one computer, presence
  latency after pulling the cable, Graph Bicep redeploy keeps the certificate entries.
