# Tasks: Day closing review (merged overview and closing)

**Input**: [spec.md](./spec.md), [plan.md](./plan.md), [research.md](./research.md), [contracts/ui-routes.md](./contracts/ui-routes.md)

**Tests**: Test-first (constitution I). Model per task follows CLAUDE.md: Haiku by default, Sonnet where marked.

Format: `[ID] [P?] [Story] Description (model)`

## Phase 1: Foundational

- [x] T001 [US3] Denomination count: `−`/`+` `tabIndex={-1}`, Enter moves to next field, last Enter calls `onEnter` in `frontend/src/sections/pos/DenominationCount.tsx` (Haiku)
- [x] T002 [US3] `DenominationDialog` (native dialog, first field focus, Esc/"Fertig", focus return, sticky total) in `frontend/src/sections/pos/DenominationDialog.tsx` + css (Sonnet)
- [x] T003 [US3] Unit tests: focus on open, Tab skips steps, Enter advances / closes dialog in `frontend/tests/unit/pos/DayClosingPage.test.tsx` (Haiku)
- [x] T004 [US1] Card section collapsible, collapsed by default (`Collapsible`) and tests updated in `CardFigures.test.tsx` (Haiku)
- [x] T005 Backend test: overview `group=receipts|cashMovements` filters `transactions` and `totalCount`, invalid value → 400 in `backend/tests/.../Pos/OverviewEndpointTests.cs` (Haiku)
- [x] T006 Backend: `group` parameter in `OverviewEndpoints.cs`; `openapi.json` and `frontend/src/api/schema.d.ts` (Sonnet)
- [x] T007 Dropped: section titles carry count and total (research R6)
- [x] T008 [P] `usePosApi.getOverview` accepts `group` in `usePosApi.ts` (Haiku)

## Phase 2: US1 Review (P1)

- [x] T009 [US1] Tests: review shows figures, tax table, four collapsed sections with counts/totals; opening lists entries; receipts paged; axe in `DayClosingPage.test.tsx` (Haiku)
- [x] T010 [US1] Implement the review in `DayClosingPage.tsx` (move tax table, transactions table, figures from `RegisterOverviewPage.tsx`; sections Einlagen/Entnahmen/Kartenzahlungen/Belege) (Sonnet)
- [x] T011 [US1] German texts in `frontend/src/i18n/de.ts`

## Phase 3: US2 Review → count (P1)

- [x] T012 [US2] Tests: "Tag abschließen" opens count step, "Zurück zur Übersicht" keeps count, mismatch disables close, `lastNumberChanged` stays in count step (Haiku)
- [x] T013 [US2] Step state in `DayClosingPage.tsx` (Sonnet)

## Phase 4: US4 Closed days (P2)

- [x] T014 [US4] Tests: closed day read-only with closing record, no count; reopen only for today's latest closing and then count step (Haiku)
- [x] T015 [US4] Closed-day view and reopen in `DayClosingPage.tsx`; `?datum` and `page` in the address; closing record from the closings API (Sonnet)

## Phase 5: US5 Redirect and navigation (P3)

- [x] T016 [US5] Tests: `/kassa/:id/uebersicht?datum=…` redirects; sidebar has no "Übersicht" (Haiku)
- [x] T017 [US5] Redirect in `routes.tsx`; remove `RegisterOverviewPage.tsx` and its tests; remove sidebar entry in `shell/sections.ts`; point `SalePage`, `TransactionDetailsPage` back links and `DayClosingsPage` rows to the new screen (Haiku)

## Phase 6: Polish

- [x] T018 e2e: update `pos-us2-closing.spec.ts` (done for the dialog), overview e2e specs to the new screen (Haiku)
- [x] T019 Amend `specs/010-pos-checkout` (spec Story 2/3, FR-036/037/042, ui-routes) and `specs/013-card-payments-sumup` (Story 5, FR-033) with pointers to 014; update `.specify/memory/design-guidelines.md` (3p: dialog count, Tab order; 3k: heading meta) (Haiku)
- [ ] T020 Run frontend tests/lint/typecheck, backend tests, e2e in Podman; clean up Podman (Haiku)
