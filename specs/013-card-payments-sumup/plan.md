# Implementation Plan: Card Payments with SumUp Solo (Kartenzahlung)

**Branch**: `claude/card-payments-sumup-5acc85` | **Date**: 2026-11-28 (amended 2026-12-01: menu lock only with firmware support, FR-040) | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/013-card-payments-sumup/spec.md`

## Summary

Registers (feature 010) can take card payments on SumUp Solo terminals connected over WiFi. Admins pair terminals in
"Admin → Kartenterminals" with the pairing code from the device; KILIAN tries once to turn on the terminal's menu lock with a random 4-digit PIN that only Admins can read (no released firmware has it yet: SumUp answers "not supported", and such terminals work without a lock; an Admin can retry later, R17). A register has at most one terminal; a terminal can serve several registers. At the payment screen
"Karte" sends the open amount (after an optional cash part) to the terminal, follows it, finalizes the sale on success, resets on
failure, can abort, and times out after 60 s. Cancelling a card sale refunds the card through SumUp. Card amounts never touch the
cash balance; overview and day closing show them separately.

Technical approach (research):

- **Server-side Cloud API** (R1): typed `HttpClient` to SumUp's Readers/Transactions API; API key and affiliate key in **Key Vault**
  via Container Apps secret references (R2); merchant code as app setting.
- **PIN in Key Vault** (R3): one secret per terminal, DB stores only the active version id; PIN written before the device lock.
- **Polling, no webhook** (R4): the payment screen polls KILIAN every 1 s; KILIAN asks SumUp at most every 2 s per payment; a
  hosted sweeper settles payments whose screen is gone. Status/progress from the reader status endpoint, cached 10 s (R8).
- **Menu lock only with firmware support** (R17, FR-040): new `MenuLockSupport` (`supported`/`unsupported`/`unknown`) per terminal, the
  result of the last menu lock PATCH only (2xx supported, 422 firmware/model unsupported, other failure: unchanged, error stored). No
  status-read check, no firmware comparison, no automatic lock. Unsupported/unknown never block payments; only "proven supported but
  lock not active" does. Admin action "Menüsperre erneut versuchen" on `unsupported`/`unknown`.
- **Pending sale on the server** (R5): `CardPayments` row holds the sale request while the payment runs; all 010 refusals are
  checked before sending, the sale is recorded unconditionally on success with the existing recorder and the same client id.
- **Journal** (R6): `RegisterTransactions.Amount` stays the cash effect; new `CardAmount` + `CardPaymentId`; `PaymentMethod`
  `card`, `cashAndCard`; day figures gain cash/card split; expected balance unchanged.
- **Refunds** (R7): persisted refund intent → SumUp full refund → cancellation recorded; resumable and idempotent.
- **Concurrency** (R9): filtered unique indexes (one active payment per register and per terminal), status-guarded transitions,
  closing/deactivation refused while a payment runs. **Timeout** 60 s → terminate → confirm with SumUp → reset, or "unclear" (R10).

## Technical Context

**Language/Version**: C# / .NET 10 (backend); TypeScript 5 strict, React 19 (frontend)

**Primary Dependencies**: ASP.NET Core minimal APIs, EF Core (SQL Server), `Azure.Identity`; new: `Azure.Security.KeyVault.Secrets`
(PIN store, R3; the API keys come in as Container Apps secret references and need no package). SumUp via plain `HttpClient` (no SDK).
Frontend: no new package.

**Storage**: Azure SQL: new tables `CardTerminals` (incl. `MenuLockSupport`: migration `AddMenuLockSupport` on top of `AddCardPayments`, which is already implemented), `CardPayments`, `CardRefunds`; `Registers.CardTerminalId`;
`RegisterTransactions.CardAmount`, `.CardPaymentId`, `.CardRefundId`; history type `CardTerminal`. Azure Key Vault: SumUp secrets and
one PIN secret per terminal.

**Testing**: xUnit unit + integration (SQL Server container, fake `TimeProvider`, `FakeSumUpClient`, `InMemoryPinStore`), `KeyVaultPinStore` integration tests against a Key Vault emulator container (`KILIAN_TEST_KEYVAULT`), SumUp
client contract tests with recorded JSON, Vitest + Testing Library + axe, Playwright E2E against the built image with the fake
SumUp; manual sandbox run with SumUp's Virtual Solo and one real Solo.

**Target Platform**: Azure Container Apps (Linux, 0–2 replicas), browsers from 360 px incl. touch; SumUp Solo on WiFi (menu lock only where SumUp accepts the lock request, R17).

**Project Type**: web application (backend + frontend).

**Performance Goals**: amount on terminal ≤ 5 s (SC-001), result shown and sale finalized ≤ 5 s after the terminal reports it
(SC-002, FR-022), terminal status change visible ≤ 30 s (SC-006); `GET …/card-payment` p95 < 200 ms without a SumUp call, < 1 s with one.

**Constraints**: no secret outside Key Vault; no PIN in SQL/logs/non-Admin responses (SC-008); no SumUp call inside a database
transaction (010 R15, constraint 1); a successful card payment is recorded exactly once (SC-004); the app stays scale-to-zero capable
(no permanent polling, sweeper idles without active payments); SumUp `failure_reason` never shown.

**Scale/Scope**: 1–3 terminals, 1–4 registers, a few hundred card payments a month; 2 new admin pages, payment step extended,
overview/closing/transaction details extended, register edit extended.

## Constitution Check

*GATE: passed before Phase 0, re-checked after Phase 1.*

| Principle | Evidence | Status |
|---|---|---|
| **I. Test-First** | <ul><li>Each story starts with failing tests: unit (menu lock attempt outcome mapping (2xx / 422 firmware / other) and lock state derivation, PIN generator and deny list, status and error mapping, state machine transitions, minor-unit conversion, `DayFigures` with card parts), SumUp client contract tests, integration (every endpoint with auth matrix, `KeyVaultPinStore` against the Key Vault emulator container (external Azure service integration), ETags, start/settle/fail/abort/timeout/unclear with fake clock, idempotent settle, refund resume after crash, closing refused while running), component + axe tests, E2E per story at 360/1024/1280 px.</li><li>Menu lock firmware (R17), with the fake's controllable support flag: pair on `unsupported` (201, `unavailable`, no PIN kept, payments work); pair with a non-proving failure (`unknown` + error, payments work); pair on `supported` (lock + PIN); "Menüsperre erneut versuchen" from `unsupported`/`unknown` (2xx → active + PIN; unsupported again → no error; other failure → error, support unchanged); no status read ever calls `SetMenuLock` or changes support; `inactive` (proven support, lock not active, e.g. backfilled) refuses `menuLockInactive`; "PIN neu erzeugen" refused unless active; frontend states + axe; E2E.</li><li>Race tests: two registers start on one terminal (one 201, one 409 `terminalBusy`); abort vs success (success wins); poll vs sweeper on settle (one sale); closing vs start; double cancel of a card sale (one refund).</li></ul> | ✅ |
| **II. Simplicity & YAGNI** | <ul><li>No new project; no SumUp SDK; polling instead of webhook and push (R4); two columns instead of a payment-parts table (R6); one card part per sale (Q1); full refunds only.</li><li>One new package (`Azure.Security.KeyVault.Secrets`) and one new Azure service (Key Vault) — required by Constitution IV for the first real secrets; see Complexity Tracking.</li></ul> | ✅ (justified) |
| **III. Observability** | <ul><li>Structured logs per R14 with correlation id; SumUp calls traced as dependencies; `CardPayments` and `CardRefunds` rows are the audit trail of every attempt (FR-031).</li><li>New alert: SumUp `401/403`, or > 3 unclear payments in 15 min.</li></ul> | ✅ |
| **IV. Security & Privacy** | <ul><li>Deny by default: `cardTerminals.view` (User, Admin), `cardTerminals.manage`, `cardTerminals.pin.view` (Admin); card payments under `pos.sell`. PIN endpoint Admin-only, tested with User token (403) and response scans for the PIN in every endpoint (SC-008).</li><li>Secrets: SumUp API key and affiliate key in Key Vault via managed identity; PIN in Key Vault; nothing in SQL, repo, logs or bundle.</li><li>No inbound endpoint for SumUp (no webhook) → no new anonymous surface.</li><li>Inputs validated server-side: pairing code (8–9 alphanumerics), names, amounts (cash part 0 ≤ x < total, two decimals), SumUp responses parsed defensively.</li><li>No card data stored; only SumUp references, amount, time (spec Personal data).</li></ul> | ✅ |
| **V. Cost-Effectiveness** | <ul><li>Key Vault Standard: **< €0.05/month** (R15). No other new resource.</li><li>Polling only during payments; sweeper idles otherwise; SumUp status cached 10 s.</li></ul> | ✅ |
| **Platform constraints** | <ul><li>.NET 10 / TS strict; nullable, warnings as errors.</li><li>OpenAPI: [contracts/openapi.yaml](./contracts/openapi.yaml) merged with 001–011 (012 merged first if it lands first); TS types regenerated.</li><li>ETags: `CardTerminals` (`PUT`, `DELETE`, `…/active`, `…/menu-lock`, `…/pin`) and register assignment (existing register `PUT`). Card payments: start is idempotent by sale id; `GET …/card-payment` returns a computed ETag (id, status, abort request), abort and resolve require `If-Match` (428/412) and are status-guarded as a second line (research R9).</li><li>Bicep: new `modules/keyvault.bicep`, role assignment, container app secrets and settings.</li></ul> | ✅ |
| **UI Design Guidelines** | <ul><li>Admin list/details follow the vendor page; dialogs, history, status in text + icon.</li><li>New patterns: card payment panel (progress, abort, large amount), PIN reveal, payment parts on the payment step: documented as design-guidelines section "3r Kartenzahlung" and glossary terms in `kilian.md` in the PR (FR-039).</li><li>Touch sizes of 010 FR-045; German texts in [ui-routes.md](./contracts/ui-routes.md); WCAG 2.2 AA; 360 px; live region for payment progress.</li></ul> | ✅ |
| **Workflow gates** | <ul><li>Short-lived branch and PR; all suites incl. E2E against the locally built image before the PR (`CLAUDE.md`).</li><li>Migration additive (new tables and nullable columns; one CHECK added `WITH CHECK` holds for old rows); rollback to the 011 image works while no card sale exists; after that the old image would show card sales with a wrong gross turnover only (documented in quickstart).</li><li>Parallel feature 012: migration and `HistoryEntityType`/permission constants rebased onto whichever lands first.</li></ul> | ✅ |

Post-design re-check: no violations beyond the two justified items below.

## Project Structure

### Documentation (this feature)

```text
specs/013-card-payments-sumup/
├── plan.md              # this file
├── research.md          # R1–R16
├── data-model.md        # tables, columns, state machine, codes
├── quickstart.md        # automated checks, manual scenarios, sandbox + Virtual Solo, Azure setup, rollout
├── contracts/
│   ├── openapi.yaml     # card terminal admin, register card terminal, card payment, resolve; changed sale/cancel/figures
│   ├── sumup.md         # outbound SumUp calls, amounts, polling cadence, error mapping
│   └── ui-routes.md     # routes, German texts, payment step states, admin pages
├── checklists/requirements.md
└── tasks.md             # /speckit-tasks
```

### Source Code (repository root)

```text
infra/
├── modules/keyvault.bicep           # new: Standard, RBAC, soft delete 7 d, purge protection on; secrets created by the operator
├── main.bicep                       # + keyvault module, role "Key Vault Secrets Officer" for the app identity
├── modules/containerapp.bicep       # + secrets (keyVaultUrl, identity) sumup-api-key, sumup-affiliate-key; env SumUp__*, CardTerminals__KeyVaultUri
└── modules/alerts.bicep             # + SumUp auth failure / unclear payments alert
backend/src/Kilian.Api/
├── Program.cs                       # + AddCardPayments(testAuth), MapCardTerminals(), card payment endpoints via MapPos
├── Auth/Permissions.cs              # + cardTerminals.view (User), cardTerminals.manage, cardTerminals.pin.view
├── Data/KilianDbContext.cs, Migrations/<ts>_AddCardPayments.cs
├── History/HistoryEntry.cs          # + HistoryEntityType.CardTerminal
├── SumUp/                           # new: outbound integration only
│   ├── SumUpOptions.cs              # MerchantCode, ApiKey, AffiliateAppId, AffiliateKey, BaseUrl
│   ├── ISumUpClient.cs, SumUpClient.cs   # pair, rename, delete, status, settings, checkout, get checkout, terminate, find transaction, refund
│   ├── SumUpModels.cs               # request/response records
│   ├── SumUpError.cs                # response → KILIAN code (R11)
│   └── MinorUnits.cs                # euros ↔ cents
├── CardTerminals/                   # new: master data (Admin)
│   ├── CardTerminal.cs, CardTerminalInput.cs, CardTerminalResponse.cs, CardTerminalHistory.cs
│   ├── CardTerminalEndpoints.cs     # /api/card-terminals CRUD, active, menu-lock, pin (GET reveal, POST renew)
│   ├── MenuLockSupport.cs           # enum + attempt outcome mapping in `MenuLockService` (R17)
│   ├── CardTerminalStatusService.cs # effective status, 10 s cache (R8)
│   ├── MenuPin.cs                   # generator + deny list (R3)
│   └── IPinStore.cs, KeyVaultPinStore.cs, InMemoryPinStore.cs
├── Pos/
│   ├── CardPayment.cs, CardRefund.cs            # entities + status enums
│   ├── CardPaymentStateMachine.cs               # pure transitions (R9, R10)
│   ├── CardPaymentEndpoints.cs                  # start, current, abort, resolve; card-terminal summary
│   ├── CardPaymentService.cs                    # start (check, insert, SumUp), refresh (poll SumUp), settle, timeout
│   ├── CardPaymentSweeper.cs                    # BackgroundService, 5 s, only with active payments/pending refunds
│   ├── SaleRecorder.cs                          # + CheckAsync (read-only half), CardSettled mode, card refund path in cancel
│   ├── SaleDocument.cs                          # + cashPart validation for card starts
│   ├── RegisterTransaction.cs                   # + CardAmount, CardPaymentId, CardRefundId; PaymentMethod.Card/CashAndCard
│   ├── DayFigures.cs                            # gross from Total; cash/card split; card list
│   ├── DayClosingEndpoints.cs, RegisterTransactionResponse.cs, OverviewEndpoints.cs  # card figures, payment parts, refusal while running
│   └── PosRefusal.cs                            # + card codes (data-model)
├── Registers/                       # + CardTerminalId (assign), terminal summary in responses, history field, deactivate refused while running
└── Hosting/TestAuth/FakeSumUpClient.cs, TestAuthEndpoints.cs   # scriptable readers, /api/test/sumup/readers/{id}
backend/tests/
├── Kilian.Api.UnitTests/CardTerminals/, Pos/CardPayment*, SumUp/   # generator, mappings, state machine, figures
├── Kilian.Api.UnitTests/SumUp/Fixtures/*.json                      # documented responses (contract tests)
└── Kilian.Api.IntegrationTests/CardTerminals/, Pos/CardPayments*/  # endpoints, auth matrix, races, timeout, refunds
frontend/src/
├── routes.tsx                       # + /admin/kartenterminals, /admin/kartenterminals/:id
├── sections/admin/AdminPage.tsx     # + tile "Kartenterminals"
├── sections/admin/cardTerminals/    # CardTerminalsPage, CardTerminalList, CardTerminalDetailsPage, AddCardTerminalDialog, PinReveal, cardTerminalHistory.ts
├── sections/admin/registers/        # register form: + "Kartenterminal" select
├── sections/pos/PaymentStep.tsx     # + method choice, cash part, CardPaymentPanel
├── sections/pos/CardPaymentPanel.tsx, useCardPayment.ts, useCardTerminal.ts, cardMessages.ts
├── sections/pos/SalePage.tsx        # resume an active card payment on open (FR-026)
├── sections/pos/RegisterSelectionPage.tsx, RegisterOverviewPage.tsx, DayClosingPage.tsx, TransactionDetailsPage.tsx  # card figures, terminal on tile
├── i18n/de.ts, api/schema.d.ts
frontend/tests/
├── unit/…                           # payment step states, panel, hooks, admin pages, axe
└── e2e/card-us{1..6}-*.spec.ts      # + updated pos-us1/us2/us3/us7 where figures changed
.specify/memory/design-guidelines.md # + 3r Kartenzahlung
.specify/memory/design-system/kilian.md  # + glossary Kartenterminal, Kartenzahlung, Menüsperre, Menü-PIN, Kartenerstattung
```

**Structure Decision**: the existing web application layout (`backend/`, `frontend/`, `infra/`). SumUp access is isolated in a
`SumUp` folder (outbound client only); terminal master data is a `CardTerminals` folder (as `Printers`); payment flow lives in `Pos`
next to the recorder it extends.

## Complexity Tracking

| Violation | Why Needed | Simpler Alternative Rejected Because |
|-----------|------------|-------------------------------------|
| New Azure service: Key Vault | First real secrets (SumUp API key, affiliate key) and the menu PINs; Constitution IV requires Key Vault | Container Apps secret with literal values violates IV; storing PINs encrypted in SQL needs its own key management |
| New package `Azure.Security.KeyVault.Secrets` | Read/write PIN secrets with the managed identity | Raw Key Vault REST calls would re-implement auth, retries and paging that the official client provides |
| Server-held pending sale (exception to 010 FR-023) | A successful card payment must finalize even if the screen is reloaded or lost (FR-026) | Browser-only basket loses a paid sale on reload |
