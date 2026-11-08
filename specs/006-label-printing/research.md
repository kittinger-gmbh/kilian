# Research: Label Printing (Etikettendruck)

**Feature**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Date**: 2026-11-02

Each entry records a decision, why it was made, and what was rejected. Everything decided in
[001](../001-app-foundation/research.md) to [005](../005-stockkeeping/research.md) still applies (Azure SQL via EF Core,
startup migrations, rowversion ETags, the shared `HistoryEntries` table, error codes instead of prose, Entra ID with
code-defined permissions, shared frontend components). This file covers only what is new.

**In one line**: the article's EANs gain a stored **main flag and insertion order**; KILIAN **renders each label itself** as
a 1-bit image of the label format (25,4 × 25,4 mm at 300 dpi), knowing nothing about the printer model; a small **Windows
service in the shop** (the "connector") keeps an **outbound WebSocket to Azure Web PubSub (Free tier)**, is woken by a
doorbell message per job, **fetches the job's label images from KILIAN with its own Entra identity**, turns them into
LabelWriter 450 commands and writes them RAW to the Dymo queue of the shop's Windows print server. Any signed-in device can print, wherever it is. The browser makes **one request** per print and gets sent,
failed or unknown back.

Inputs from the maintainer (2026-11-02): the Dymo LW450 hangs on a **Windows print server**; the print path is the **cloud
relay** (option 2 of the spec's input, through a managed relay rather than through KILIAN itself).

---

## R1. How a print request reaches the printer

- **Decision**: An on-premises connector with an outbound connection to a managed relay:

  1. The browser sends `POST /api/label-prints` (R8). KILIAN validates, stores a short-lived job row (R9), and sends a
     doorbell message `{ "jobId": "…" }` to the connector through **Azure Web PubSub** (`sendToUser`, hub `labels`, user
     `label-connector`).
  2. The connector, which holds a WebSocket to Web PubSub, fetches the job with `GET /api/label-connector/jobs/{id}` and
     receives the job document: one 1-bit label image per article with its number of copies (R4).
  3. It encodes the images into printer commands (R5), writes them as one RAW spooler job to the Dymo queue (R6), and
     reports `sent` or `failed` with `POST /api/label-connector/jobs/{id}/result`.
  4. KILIAN, still answering the browser's request, sees the result in the job row and returns it (R9).

  The doorbell has no content beyond the job id. A forged or replayed doorbell therefore cannot print anything: the
  connector prints only what KILIAN hands it over an authenticated HTTPS request, and only once (R9).
- **Rationale**:
  - **FR-011, SC-007**: nothing runs in the user's browser except one API call, and no print dialog appears.
  - **FR-016a**: phones and tablets work too, and no device needs setup.
  - Nothing in the shop is reachable from outside: no port forwarding, no inbound firewall rule, no LAN certificate.
  - KILIAN keeps scaling to zero (`minReplicas: 0`), because the long-lived connection ends at Web PubSub, not at the
    Container App. The connector calls KILIAN only to negotiate (on start and after a lost connection) and while a job
    runs, when a user has woken the app anyway.
  - Validation, authorization and logging stay on the server (Principles III and IV).
- **Alternatives considered**:
  - *Automated browser printing* (Chrome `--kiosk-printing`, a browser extension, or the DYMO Connect web service on
    `https://127.0.0.1:41951`): each needs set-up per device, and none runs on phones or tablets. It breaks FR-016a.
  - *Browser → LAN connector directly* (KILIAN signs a print token and the browser posts it to the connector):
    - No Azure resource is needed.
    - But the connector needs a DNS name and a publicly trusted certificate on a private IP, renewed by DNS-01.
    - Chrome's Local Network Access asks every device for permission once.
    - Safari's behaviour is a moving target.
    - Server-side logging of the outcome would depend on the browser reporting back.

    The maintainer chose the cloud relay instead.
  - *Connector long-polls KILIAN*: no new service, but it keeps one replica awake 24/7. At 0.25 vCPU and 0.5 GiB that is
    about 650.000 vCPU-s and 1,3 M GiB-s a month, roughly €13/month after the free grant. That is more than the whole
    environment budget (€10).
  - *Azure Relay Hybrid Connections*: about €9/month per listener, plus inbound HTTP plumbing. Too expensive for one
    printer.
  - *Azure Service Bus Basic* (queue plus long receive): almost free per operation, but it needs a second channel for
    the result and a Service Bus credential or SAS key on the shop PC. Web PubSub Free is €0 and the connector already
    authenticates to KILIAN, so KILIAN can hand it a short-lived Web PubSub URL (R7) and no relay secret lives in the
    shop.
  - *Azure IoT Hub Free*: device identities and SDK weight out of proportion for a doorbell.

## R2. Azure Web PubSub configuration

- **Decision**:
  - One `Microsoft.SignalRService/webPubSub` resource per environment that has a connector, SKU **`Free_F1`**:
    1 unit, 20 concurrent connections, 20.000 messages a day, no SLA.
  - `disableLocalAuth: true`, so there are no access keys.
  - KILIAN's user-assigned managed identity gets the role **Web PubSub Service Owner** on it.
  - KILIAN uses the managed identity to call `generateToken` (client access URL, 60 minutes) and `sendToUser`, through
    `Azure.Messaging.WebPubSub` with `ManagedIdentityCredential` from `Azure.Identity`.
  - One hub, `labels`. The connector connects as user `label-connector` without a subprotocol (receive-only, plain text
    frames).
  - Bicep module `infra/modules/webpubsub.bicep`, switched by `param deployLabelRelay bool = false`, set `true` for
    prod. Dev deploys it only when a test connector is attached.
  - Region: the app's region when Web PubSub is offered there, otherwise `germanywestcentral`. The doorbell carries
    only a job id, no personal data.
- **Rationale**:
  - The connection runs only from the connector outwards, with a 60-minute token issued by KILIAN.
  - Free tier, €0.
  - The connection outlives the token. A new token is only needed when the connector reconnects.
  - At-most-once delivery is exactly what is wanted: a lost doorbell becomes a definite "failed" (R9), never a double
    print.
- **To verify while implementing**:
  - Free-tier availability in the target region, and whether the subscription allows a second Free instance. If not,
    only prod gets one, and dev uses the test relay (R12).
  - That `az deployment what-if` accepts `disableLocalAuth` on `Free_F1`.
- **Alternatives considered**:
  - *Access-key connection string in KILIAN's settings*: a secret outside Key Vault, avoided by the managed identity.
  - *A reliable subprotocol* (`json.reliable.webpubsub.azure.v1`): redelivery would risk a second print. At-most-once
    plus the expiry rule of R9 is safer.
  - *Upstream event handler* (connector messages → webhook to KILIAN): one more endpoint and configuration. The
    connector posts the result directly instead.

## R3. Main EAN storage and rules

- **Decision**: `ArticleEans` gains two columns:
  - `IsMain bit NOT NULL`, with a filtered unique index `UX_ArticleEans_OneMain (ArticleId) WHERE IsMain = 1`. At most
    one main EAN per article is enforced by the database.
  - `AddedOrder bigint NOT NULL`, defaulting to `NEXT VALUE FOR ArticleEanOrder` (a new sequence, no cache). "Earliest
    added" is the lowest value.

  The rule "exactly one when there are EANs" lives in one pure function, `MainEan.Resolve(...)`, applied on every
  create and update of an article. Integration tests check the invariant after each EAN operation and over all rows
  after the migration (SC-005). It is evaluated in this order:

  1. the requested `mainEan`, if it is in the new list;
  2. otherwise the current main EAN, if kept;
  3. otherwise the earliest added kept EAN;
  4. otherwise the first new EAN in list order. A generated custom EAN counts as last in the list.

  The response lists EANs main first, then by `AddedOrder` (FR-007). The form can therefore derive "earliest remaining"
  from the order it received, without a date field (FR-004).
- **Migration (FR-005)**, in SQL inside the migration:
  1. Add the sequence, and add the columns as nullable.
  2. For every EAN, find the earliest `HistoryEntries` row of its article whose `Changes` contains
     `{"field":"ean","new":{"ean":<ean>}}` (`OPENJSON`). That gives the order by `OccurredAt`, then by the position in
     the array.
  3. EANs without such an entry (imported or seeded data) come after these, by EAN.
  4. Number all rows in that order from the sequence, so new rows continue after them.
  5. Set `IsMain` on the lowest `AddedOrder` per article, make both columns `NOT NULL`, and create the index.

  The migration is additive, so the 005 image keeps running against it: the default fills `AddedOrder`, `IsMain`
  defaults to 0, and the index stays satisfied.
- **History (FR-006)**: one change `{field: "mainEan", old: "<ean>"|null, new: "<ean>"|null}` in the same entry as the
  EAN changes. The frontend label is "Haupt-EAN".
- **Alternatives considered**:
  - *`MainEan` column on `Articles` with an FK to `ArticleEans`*: the cascade cycle (article → EAN → article) and
    "delete EAN, then repoint" ordering problems in EF.
  - *Ordering by `Ean` instead of insertion*: contradicts FR-004.
  - *`datetimeoffset AddedAt`*: ties within one save. A sequence is strictly ordered.

## R4. Rendering the label (KILIAN, bound to the label format, not the printer)

- **Decision**: KILIAN renders each label as a **1-bit image of the label format** with its own code in
  `backend/src/Kilian.Api/Labels/`. It knows the label size and resolution, and nothing about the printer model or its
  command language. Turning the image into printer commands is the connector's job (R5). Maintainer decision
  2026-11-02, replacing a first draft in which KILIAN produced LW450 commands.
  - **Format** (`LabelFormat.S0929120`): 25,4 × 25,4 mm at **300 dpi**, so the image is **300 × 300 px**. 300 dpi is
    the LW450's resolution across the head, so one pixel is one dot and nothing is scaled on the way.
  - **Safe area**: the layout keeps a margin of 1,0 mm (12 px) on every side, so the printer's minimum margins cannot
    cut anything. The spike confirms it (R5).
  - **Image encoding**: binary PBM (`P4`): a short text header and 1 bit per pixel, 38 bytes per row, about 11,3 KB per
    label. It is written and read in a few lines each, with no imaging package.
  - **Barcode**:
    - Symbology by length: EAN-13 for 13 digits, including UPC-A stored with a leading 0 and custom EANs; EAN-8 for 8
      digits.
    - Module width is the largest whole number of pixels that fits the bars plus quiet zones into the safe area
      (276 px). EAN-13: 113 modules × 2 px = 226 px ≈ 19,1 mm. EAN-8: 81 modules × 3 px = 243 px ≈ 20,6 mm.
    - Whole pixels only, so bar widths never alternate by rounding. Because the connector does not scale (R5), they
      stay whole dots on paper. This is the main lever for SC-004.
    - Bar height ≈ 10 mm; guard bars 5 modules longer.
  - **Digits** under the bars in the usual EAN grouping ("4 006381 333931", "9638 5074"), about 2,2 mm high.
  - **Price** under the digits, about 4,5 mm em (glyphs about 4 mm high) and bold, centred: "€ 9,90" up to "€ 9.999,99" (`LabelPrice.Max`; a higher price is refused with 409 `priceTooHigh`). The width
    of the longest price is a unit test.
  - **Glyphs**: only `0–9`, `€`, `,`, `.` and space are needed. They are stored as bitmap glyph tables in
    `LabelGlyphs.cs` in two sizes. The tables are generated once from **DejaVu Sans / DejaVu Sans Bold** (Bitstream Vera
    licence, permissive, notice kept in the file) by the script `tools/labels/make_glyphs.py`, run in
    `docker.io/library/python:3` with Pillow inside the container. There is no runtime font, no `System.Drawing` and no
    new NuGet package.
  - **Price format** (`LabelPrice.Format`): "€ " + `de-DE` number with thousands separator and two decimals. The
    frontend has the same function (`formatLabelPrice`), and both are tested with the same vectors ("€ 9,90",
    "€ 1.234,50", "€ 99.999,99"), as with the EAN rules of 004.
- **Rationale**:
  - KILIAN depends only on the label format the spec fixes, not on the printer model. A different printer for the same
    labels changes only the connector.
  - Rendering in the cloud means a layout fix ships with KILIAN, with no reinstall in the shop.
  - Rendering is testable on Linux in CI, with golden PBM files and a test decoder that reads the bars back.
  - It gives exact control over module widths, which the driver path does not guarantee.
- **Alternatives considered**:
  - *KILIAN produces the LW450 command stream* (first draft): it ties the cloud app to the printer model and puts
    physical printer offsets into KILIAN's configuration.
  - *PNG instead of PBM*: it needs zlib and CRC code on both sides for no gain. The job document is gzip-compressed
    anyway (R5).
  - *`System.Drawing.Printing` / WPF printing in the connector*: Microsoft does not support either in a Windows
    service, and both are untestable on Linux.
  - *DYMO Connect SDK / label XML files*: needs DYMO Connect installed and running in a user session, and adds an SDK
    dependency.
  - *PDF and the Windows driver*: the Windows print server cannot spool PDF without a third-party renderer.
  - *A barcode/imaging NuGet package* (ZXing.Net, SkiaSharp, QuestPDF): EAN-13/8 encoding is about 60 lines and the
    glyph set is 14 characters. Principle II.
  - *Runtime TTF rasterising*: a font engine for 14 glyphs.

## R5. Job document and printer encoding (connector)

- **Job document** (KILIAN → connector, `GET …/jobs/{id}`): JSON with `Content-Encoding: gzip`:

  ```json
  { "format": { "widthMm": 25.4, "heightMm": 25.4, "dpi": 300 },
    "labels": [ { "copies": 3, "image": "<base64 PBM P4, 300 × 300>" } ] }
  ```

  - There is one entry per item, in request order (FR-021a). Each image is rendered once per article, however many
    copies it has.
  - Mostly-white 1-bit images compress well. A typical single-article job is about 2 KB on the wire, and 500 articles
    stay around 1 MB.
  - The response is compressed by the endpoint itself (`GZipStream`), not by a global response compression middleware,
    so nothing else changes.
- **Printer encoding** (`Lw450Encoder`, in the connector): turns the document into one LabelWriter 450 command stream:
  1. reset;
  2. bytes per line and dot tab, i.e. the horizontal offset of the 25,4 mm label on the 56-byte head;
  3. label length;
  4. 300 × 300 dpi print mode, so one image row is one printed line;
  5. then per label and copy: its rows as raster lines, in the compressed form where that is shorter, followed by a
     form feed.

  The encoder **never scales**. If the document's format does not match the printer profile (dpi other than 300, or a
  label wider than the head), the connector refuses the job: `failed` / `printerError`, with an Event Log error naming
  the mismatch. The stream is written to the spooler as it is produced, so memory stays bounded.
- **Printer profile** (connector `appsettings.json`, section `Printer`): `Model: "LW450"`, `DotTab`, `TopOffsetLines`,
  `LabelLines`. Placement is a property of the physical printer and roll, so it lives next to the printer, not in
  KILIAN. Command codes follow DYMO's *LabelWriter 450 Series Technical Reference*.
- **Printer spike** (the first implementation task), on the real LW450 with an S0929120 roll:
  - print a calibration image through the connector's `--file` mode;
  - fix `DotTab`, `TopOffsetLines` and `LabelLines`, and confirm the 1 mm safe area of R4;
  - scan EAN-13, EAN-8 and custom EANs with the shop's scanners.

  The values become the defaults in the connector's `appsettings.json`.
- **Rationale**:
  - RAW bytes bypass the driver's scaling.
  - Another printer for the same label format would need a second encoder, or a driver-based path, in the connector
    only. None is built now (Principle II), and the profile's `Model` is just the switch where it would go.
  - One spooler job per print request keeps jobs from two users apart (edge case "two Users print at the same time").
- **Alternatives considered**:
  - *Driver-based printing of the image* (GDI/WPF): unsupported in a Windows service (R4).
  - *300 × 600 dpi graphics mode*: finer vertical resolution, but every image row would have to be doubled. That is
    scaling, with no visible gain for bars, digits or price.

## R6. The connector (`Kilian.LabelConnector`)

- **Decision**: A .NET 10 worker in the repository (`backend/src/Kilian.LabelConnector`), installed as a **Windows
  service** on the shop's Windows print server.
  - **Account**: the virtual account `NT SERVICE\KilianLabelConnector`. The install script grants it read access to the
    certificate's private key.
  - **Loop**: negotiate (R7) → connect with `ClientWebSocket` (built in, keep-alive 30 s) → for each doorbell, enqueue
    the job id. A **single consumer** processes the jobs strictly one after another:
    1. ignore ids already seen (last 100);
    2. check the queue status;
    3. `GET` the job document;
    4. encode it (R5) and stream the commands into the spooler;
    5. report the result.

    After a lost connection it reconnects with exponential back-off (1 s to 60 s), negotiating again.
  - **Spooler** (`RawPrinter`, P/Invoke to `winspool.drv`): `OpenPrinter`, `GetPrinter` level 2 for the status,
    `StartDocPrinter` with datatype `RAW` and document name `KILIAN Etiketten {jobId}`, then `WritePrinter` in chunks,
    `EndDocPrinter` and `ClosePrinter`. Before writing, the status flags map to reasons: offline → `printerOffline`,
    paused → `printerPaused`, paper out → `paperOut`, error / jammed / door open → `printerError`. Any of these means
    `failed` with that reason, without fetching (`Pending → Failed`, R9). The LW450 reports paper-out only partly over USB; that limit is
    accepted by the spec's edge case.
  - **Outcomes**:
    - `sent` once `EndDocPrinter` succeeds, i.e. the job is spooled.
    - `failed` when the job was refused before anything was written.
    - When the spooler or the fetch fails mid-stream, the connector reports `failed` with `printerError` only if
      `WritePrinter` had not yet written any byte. Otherwise it reports nothing, and KILIAN reports `unknown` (R9).
  - **Configuration** in `appsettings.json` next to the exe: KILIAN base URL, tenant id, connector client id, KILIAN API
    scope (`api://<kilian client id>/.default`), certificate thumbprint (LocalMachine\My), printer queue name, and the
    printer profile of R5. There are no secrets in the file.
  - **Logs**: the Windows Event Log (`EventLog` provider) with job id, outcome, reason and byte count. There is no user
    data: the connector never learns who printed.
  - **Distribution**: CI publishes `win-x64`, self-contained, single file, as the workflow artifact
    `kilian-label-connector-win-x64.zip`, with `install.ps1` / `uninstall.ps1`. The install script:
    - creates the certificate if missing (`New-SelfSignedCertificate`, `KeyExportPolicy NonExportable`, 2 years, in
      LocalMachine\My);
    - prints its public part for the identity deployment (R7);
    - creates the service (`New-Service`, automatic start, restart on failure).
- **Testable on Linux**: the project targets `net10.0`, and its Windows-only calls sit behind `IRawPrinter` and
  `[SupportedOSPlatform("windows")]`. The job loop, de-duplication, back-off, status mapping and the `Lw450Encoder` (byte-exact
  streams for golden PBM inputs, format-mismatch refusal) run in `Kilian.LabelConnector.Tests` with a fake socket, a fake KILIAN and a fake printer. The real spooler is covered by the
  printer spike and the quickstart's manual run.
- **New packages**:
  - `Microsoft.Extensions.Hosting.WindowsServices`: the service host and Event Log, about 10 lines instead of a
    hand-written `ServiceBase`.
  - `Azure.Identity`: `ClientCertificateCredential`. The same package is also used by KILIAN for R2.
- **Alternatives considered**:
  - *A tray app in a logged-on user session*: it stops when nobody is logged on, or after an update reboot.
  - *A container on the print server*: Windows containers need Hyper-V or Server Core images and cannot reach the
    host's spooler easily.
  - *Running on a separate shop PC*: a service there does not see per-user printer connections to `\\server\queue`.
    The print server owns the queue locally.

## R7. Connector identity and negotiate

- **Decision**:
  - **Identity**:
    - A second Entra app registration `kilian-label-connector-<env>`, with a **certificate credential** (public key
      from `install.ps1`, passed to `infra/identity.bicep` as `labelConnectorCertificate`) and no client secret.
    - The kilian app registration gains the app role **`LabelConnector`** (`allowedMemberTypes: ['Application']`),
      assigned to the connector's service principal (`appRoleAssignedTo`).
    - `identity-fallback.sh` gets the same steps.
  - **Token**: the connector gets an app-only token by client credentials (`roles: ["LabelConnector"]`,
    `idtyp: "app"`, no `scp`).
  - **Validation**:
    - `AuthExtensions.OnTokenValidated` accepts either the user scope or that role on an app token.
    - The fallback policy still requires the user scope, so a connector token gets 403 on every user endpoint. The
      connector endpoints use the policy `LabelConnector` (the role on an app token), so a user token gets 403 there.
      This is deny by default both ways, and integration tests cover both directions.
  - **Negotiate**: `GET /api/label-connector/negotiate` returns `{ url }`, a Web PubSub client URL for user
    `label-connector`, valid 60 minutes.
- **Rationale**:
  - The constitution requires a managed identity provider and no custom credential storage. An on-premises machine
    cannot hold a managed identity without Azure Arc.
  - A non-exportable certificate key in the machine store is Entra's recommended credential for daemons, and it never
    leaves the shop PC.
  - Key Vault does not apply: the private key is created where it is used and is never stored elsewhere.
- **Certificate expiry**:
  - The certificate lasts 2 years. From 30 days before expiry, the connector writes an Event Log warning on every
    start and negotiate.
  - No new alert rule is added: a scheduled log alert costs about €1/month, against one event every two years. The
    quickstart records the renewal date instead.
  - Renewal: run `install.ps1 -RenewCertificate`, then deploy identity with the new key (both keys valid during the
    overlap).
- **Alternatives considered**:
  - *Azure Arc managed identity*: free, but it needs the Arc agent and onboarding on a shop machine, which is heavier
    than one certificate.
  - *A client secret in `appsettings.json`*: a plain-text secret on disk.
  - *A device code / user sign-in on the connector*: refresh tokens expire, and the service account has no user.

## R8. Print API for users

- **Decision**: One operation, `POST /api/label-prints`, with the body `{ jobId, items: [{ articleId, count }] }`.
  - Permission `labels.print`, granted to User and Admin (FR-016).
  - `jobId` is a UUID made by the client per confirmed action. It is the idempotency key: a repeated POST with the same
    id and the same items waits for and returns the first job's outcome, and never prints again. The same id with
    different items gives `409 jobIdReused`.
  - `items` has 1 to 500 entries (the 005 line limit). Each `count` is a whole number from 1 to 50 (FR-013). An article
    may appear only once. Body at most 64 KB.
  - **Checks in order**:
    1. validation → 400 with codes;
    2. each article exists → `404 articleNotFound` with `articleId`;
    3. has a main EAN → `409 noEan` with `articleId` (FR-012);
    4. relay configured and connector connected (`UserExists`) → answered as outcome `failed` / `printerOffline`
       without a job. A KILIAN without a relay (`LabelPrinting:Relay = None`) answers the same way.
  - **Answer**: 200 `{ outcome: "sent" | "failed" | "unknown", reason?, labelCount, articleCount }`. All three outcomes
    are 200: the request was processed, and the outcome is a fact about the printer, not an HTTP error. The frontend
    maps them to the German texts of FR-014.
  - No `If-Match`: printing changes no existing resource (constitution "Concurrency" applies to changes of existing
    resources). The values printed are those read in this request (FR-010). The dialog shows the values it read on
    opening, which the edge case accepts.
- **Rationale**: one request per print; the single and the bulk dialog share one endpoint, because a single print is
  one item. There is no separate "preview" endpoint: the dialog reads the article with `getArticle`. There is no status
  endpoint either: whether the printer is reachable is only known when printing, and that answer comes with the print
  request.
- **Alternatives considered**:
  - *`202` plus polling `GET /api/label-prints/{id}`*: more client code, and the job row would become a readable
    resource, which the spec does not want (FR-017).
  - *Per-movement endpoint* (`POST /api/stock-movements/{id}/labels`): the client already has the counts it shows in
    the dialog, and the counts may differ from the movement's.

## R9. Job lifecycle, exactly once, and the three outcomes

- **Decision**: Table `LabelPrintJobs` (operational state, not business data; [data-model.md](./data-model.md)), with
  status `Pending → Fetched → Sent | Failed`, and `Pending → Expired`. Every transition is a conditional
  `UPDATE … WHERE Status = @expected` (`ExecuteUpdateAsync`), so only one party ever wins.
  - **Snapshot**: at insert, each item stores the main EAN and price read in the request (FR-010). The fetch renders
    from the snapshot, so a change after the POST cannot slip in, and a removed EAN cannot break a running job.
  - **Fetch** (`GET …/jobs/{id}`, connector only): `Pending → Fetched`, then answers with the job document (R5). On any other status it
    answers `410 Gone` and nothing is printed. This is what makes a second fetch, from a duplicated doorbell or a
    reconnect, harmless.
  - **Result** (`POST …/jobs/{id}/result`): `Fetched → Sent | Failed`, or `Pending → Failed` when the connector refuses a job by printer status without fetching it (nothing can print then); otherwise 409.
  - **KILIAN's wait** in the user's request: it reads the row every 250 ms (a primary-key seek).
    - Still `Pending` after **5 s**: KILIAN tries `Pending → Expired`. If it wins, the outcome is `failed` /
      `notReached`; a late fetch gets 410, so a failure is never followed by a print.
    - `Fetched`, but no result by **20 s** after the request: `unknown`. The job may or may not print, and the German
      text tells the user to check the printer before printing again (edge case).
    - `Sent` or `Failed`: that outcome.

    The polling works across replicas (`maxReplicas: 2`), because the state lives in the database, not in memory.
  - **Purge**: every insert first deletes rows older than 24 h (`ExecuteDeleteAsync` on the `CreatedAt` index). This
    bounds retention of the actor id (Principle IV).
  - **Concurrency between users**: the connector processes one job at a time, and every job is one spooler document. Two
    parallel requests are both printed completely, one after the other (SC-006).
- **Rationale**:
  - FR-015 and SC-006 hold even when doorbells are duplicated, lost or late.
  - "Unknown" is reported only when it is genuinely unknown.
  - SC-003: at roughly 1 s for doorbell, fetch and spool, the first label prints well within 10 s.
- **Alternatives considered**:
  - *In-memory job registry*: breaks with two replicas.
  - *Storing the rendered images*: about 11 KB per article and row, for no gain over the snapshot.

## R10. Where printing is allowed from (FR-016a)

- **Decision**: From any signed-in device with `labels.print`, wherever it is. There is no location check.
- **Rationale**: the maintainer dropped the shop-network restriction on 2026-11-02 as unnecessary. Signing in is the
  access control; a label printed from outside the shop is harmless and comes out in the shop anyway.
- **Alternatives considered**: *Matching the device's public IP against the connector's*, from the first draft of this
  plan. It needed a presence table, `X-Forwarded-For` handling, a status endpoint and per-page hints, and it misjudged
  phones on mobile data in the shop.

## R11. Frontend

- **Decision**:
  - **Shared parts** in `frontend/src/sections/labels/`:
    - `useLabelPrint()`: `print(items)`, which creates the `jobId`, guards against a second call while one runs, and
      maps outcomes to `de.ts` texts.
    - `LabelPrintDialog`: the single quantity dialog of FR-018. It reads the article on open, shows name, formatted
      main EAN and `formatLabelPrice`, has the field "Anzahl Etiketten", and offers a prefill and a limit message as
      props.
    - `BulkLabelPrintDialog`: FR-021a.
    - `formatLabelPrice.ts`, and `labelTexts.ts` for outcome and reason messages.
  - **Article details** (`ArticleActionButtons`): the action "Etiketten drucken", or the hint when there is no EAN.
  - **Delivery editor** (`MovementLines`, deliveries only): two `RowActionButton`s per line, icons `printer` and
    `printerStack`, with accessible names and tooltips per FR-020. The line total comes from the editor state (FR-021).
    Without an EAN, the line shows the hint.
  - **Finalized delivery** (`MovementDetailsPage`): the action "Alle Etiketten drucken".
  - **EAN list field**: a radio group "Haupt-EAN" over the EANs when there are two or more; a "Haupt-EAN" badge when
    there is one. The order is main first, then the order added. A removed main moves the selection to the first
    remaining EAN.
  - **Lines and lookup** need `mainEan`: `LineArticle` and `LookupArticle` gain `mainEan` (string or null). There are
    no extra requests per line.
- **Design guidelines 1.9.0**, amended in the implementing PR:
  - 3f: main EAN radio and badge, list order.
  - 3a: the "Etiketten drucken" action and hint on details pages.
  - 3h: the print buttons in delivery lines, and the bulk action on the finalized movement page.
  - 5: the quantity and bulk print dialogs.
  - 6: two icons, `printer` and `printerStack` (a printer with stacked sheets).
- **Alternatives considered**: *A print queue page*: excluded by FR-017.

## R12. Testing without a printer or relay

- **Decision**:
  - `ILabelRelay` (`IsConnectorOnlineAsync`, `RingAsync(jobId)`, `ConnectUrlAsync`) has two implementations:
    `WebPubSubLabelRelay` and `TestLabelRelay`.
  - **Integration tests** use the test relay and play the connector themselves, with a connector test token from
    `TestAuth`. They call fetch and result to drive `sent`, `failed`, `unknown` and `expired`, use `FakeTimeProvider`
    for the 5 s and 20 s limits, and include parallel and duplicate requests.
  - **E2E**: the image in E2E mode (the existing test-auth switch) also sets `LabelPrinting__Relay=Test`. An in-process
    fake connector then fetches each job document, reads every image back to its EAN with the test decoder
    (`Hosting/TestAuth/EanImageDecoder`, compiled in but only reachable in E2E mode), and keeps the copies, the
    decoded EANs and the job snapshot (EAN, price, count). `GET /api/test/label-jobs` exposes them, so Playwright
    asserts the label count, the EANs and the price. The pixels of the price are covered by the golden tests, not by
    E2E.
  - `POST /api/test/label-printer {state}` makes the fake connector answer `offline`, `paused`, `noResult` (for
    `unknown`) or `ok`.
  - Both test endpoints exist only with the test-auth switch, and the CI guard that keeps test switches out of
    infrastructure also checks `LabelPrinting__Relay`.
- **Rationale**: Principle I (every endpoint and journey tested) without hardware in CI. The relay interface is the
  one seam needed for that.
