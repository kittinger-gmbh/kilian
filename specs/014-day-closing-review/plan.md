# Implementation Plan: Day closing review (merged overview and closing)

**Branch**: `claude/day-closing-interface-improvements-53d5d2` | **Date**: 2026-12-02 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/014-day-closing-review/spec.md`

## Summary

One screen replaces "Übersicht" and "Tagesabschluss": a **review** of the day (figures, tax table, collapsible sections
Einlagen / Entnahmen / Kartenzahlungen / Belege, all collapsed) and, on "Tag abschließen", a **count** step whose denomination
count is a modal dialog (first field focused, Tab skips −/+, Enter advances). The old overview address redirects; closed days
are shown on the same screen read-only.

Technical approach (details in [research.md](./research.md)):

- **Frontend-led** (R1): the screen is `DayClosingPage` (route `/kassa/:id/tagesabschluss`, optional `?datum`); the overview
  components are folded into it and `RegisterOverviewPage` is deleted. Reuse `Collapsible` (guideline 3k), the existing
  `DenominationCount`, `NumberPad`, `ConfirmDialog`-style native `<dialog>`.
- **One small API addition** (R2): `GET …/overview` gets an optional `group` query (`receipts` | `cashMovements`) that filters the
  transaction list and `totalCount`; without it nothing changes. No new stored data, no migration.
- **Step is screen state** (R3): review/count is component state; closed days have no count step.
- **Redirect** (R4): `/kassa/:id/uebersicht` → `/kassa/:id/tagesabschluss` keeping the query.

## Technical Context

**Language/Version**: C# / .NET 10 (backend); TypeScript 5 strict, React 19 (frontend)

**Primary Dependencies**: no new packages

**Storage**: none new (reads existing register, day and transaction tables)

**Testing**: Vitest + Testing Library + axe (frontend), xUnit integration tests (backend), Playwright e2e

**Target Platform**: Web, desktop and touch phones from 360 px

**Project Type**: Web application (backend + frontend)

**Performance Goals**: review visible within 1 s on a day with 100 receipts (3 small requests)

**Constraints**: touch sizes of 010 FR-045; German texts in `de.ts`; no horizontal scrolling at 360 px

**Scale/Scope**: one screen reworked, one route redirected, one query parameter added

## Constitution Check

- **Test-first**: new behaviour (sections, step flow, dialog focus/Tab/Enter, redirect, `group` filter) gets tests before code.
- **Simplicity**: reuses `Collapsible`, `DenominationCount`, existing overview data; the only API change is an optional filter.
- **Security/privacy**: same permission (`pos.sell`) and same data as before; no new data leaves the server.
- **Cost**: three small reads instead of two screens' reads; no new infrastructure.
- **Design system**: follows kittinger/kilian layers and guideline 3k (collapsible), 3p (Kassa); deviation recorded: count in a
  dialog with Tab skipping −/+ (added to the guidelines in the implementing change).

No violations; Complexity Tracking not needed.

## Project Structure

```text
specs/014-day-closing-review/
├── spec.md  plan.md  research.md  data-model.md  quickstart.md  tasks.md
├── contracts/ui-routes.md
└── checklists/requirements.md

backend/src/Kilian.Api/Pos/OverviewEndpoints.cs      # `group` filter
backend/src/Kilian.Api/openapi.json                  # query parameter
backend/tests/Kilian.Api.IntegrationTests/Pos/OverviewEndpointTests.cs

frontend/src/sections/pos/DayClosingPage.tsx         # review + count
frontend/src/sections/pos/DenominationDialog.tsx     # dialog (new)
frontend/src/sections/pos/DenominationCount.tsx      # tabIndex −1 on steps, Enter advances
frontend/src/sections/pos/RegisterOverviewPage.tsx   # removed
frontend/src/routes.tsx, shell/sections.ts, i18n/de.ts, usePosApi.ts, SalePage.tsx, TransactionDetailsPage.tsx, DayClosingsPage.tsx
frontend/tests/unit/pos/*, frontend/tests/e2e/pos-*.spec.ts
.specify/memory/design-guidelines.md, specs/010-*, specs/013-* (amendments)
```

**Structure Decision**: existing web-application layout; no new projects.
