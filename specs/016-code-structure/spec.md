# Feature Specification: Code-structure cleanup

**Feature Branch**: `016-code-structure`

**Created**: 2026-12-12

**Status**: Draft

**Input**: User description: "Code-structure cleanup without behaviour change. Remove duplication and fix separation of concerns found in a code review of backend and frontend. No user-visible behaviour, API contract, route, German text, database schema or permission changes. Kilian is not split into modules."

## Overview

A code review found repeated blocks and mixed responsibilities in the backend (`backend/src/Kilian.Api`) and frontend (`frontend/src`). This feature removes them so that new features need less copied code and the largest files become reviewable. It is a pure refactor: nobody using Kilian can tell the difference. Specs 001–015 are historical records and stay unchanged.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Nothing changes for users (Priority: P1)

Staff and admins use Kilian after the cleanup exactly as before.

**Why this priority**: A refactor that changes behaviour has failed.

**Independent Test**: Run the complete existing test suites and the end-to-end suite against the built image; compare the generated API description before and after.

**Acceptance Scenarios**:

1. **Given** the cleaned-up code, **When** all backend, frontend, lint, typecheck and end-to-end tests run, **Then** all pass without test expectations being weakened.
2. **Given** the API description generated before and after, **When** compared, **Then** they are byte-identical.
3. **Given** the database model, **When** checked for pending model changes, **Then** none are reported and no migration exists.

---

### User Story 2 - Maintainers add or change master data without copying code (Priority: P2)

A maintainer who changes how change history, transactions, or concurrency-safe updates work edits one place instead of dozens.

**Why this priority**: This is the point of the cleanup, and the backend duplication carries the highest risk of drift.

**Independent Test**: Search the code for the old repeated patterns; each occurs only inside its shared helper. New helpers have their own unit tests, written first.

**Acceptance Scenarios**:

1. **Given** the backend, **When** searching for direct history-entry creation and for the raw transaction envelope, **Then** matches exist only in the shared helpers.
2. **Given** the simple master-data features, **When** their update, activate/deactivate and delete endpoints are read, **Then** they use one shared pipeline with the same status codes, ETag and error behaviour as before.
3. **Given** domain classes (sales, stock movements, inventory, card payments), **When** read, **Then** they return domain results, and only endpoints know HTTP.

---

### User Story 3 - Maintainers find and change UI code quickly (Priority: P2)

Shared UI utilities live in shared code, admin pages are built from common blocks, and the largest pages are split into reducers, hooks and sub-components.

**Why this priority**: Large mixed files slow every later change.

**Independent Test**: Import-cycle check shows no cycle between articles and stock; file-size listing shows the targeted files below the limit; rendered pages are unchanged in e2e tests.

**Acceptance Scenarios**:

1. **Given** the frontend, **When** shared utilities (euro and quantity formatting, pagination, EAN, decimal confirmation) are searched, **Then** they live in shared folders and no feature imports another feature for them.
2. **Given** routes, navigation and admin tiles, **When** a section is added, **Then** it is declared in one place.
3. **Given** the German texts, **When** split into per-section files, **Then** the merged text object and all keys are identical to before.

### Edge Cases

- A helper cannot reproduce a feature's special behaviour (lock order, extra validation): that feature keeps its own code and the plan records the exception.
- A split must not change the order of locks taken in a transaction.
- A file that does not reach the size goal after the split is recorded with the reason rather than split arbitrarily.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The system MUST behave identically for users: same screens, German texts, routes, permissions, API responses and status codes.
- **FR-002**: The generated API description MUST stay byte-identical; no database migration may be added.
- **FR-003**: Change-history entry creation MUST go through one shared helper in all features.
- **FR-004**: The retry-and-transaction envelope MUST be one shared helper; locks stay inside the work callback with unchanged order.
- **FR-005**: Simple master-data features MUST share one update / set-active / delete pipeline; features with lock chains migrate last and may keep special steps.
- **FR-006**: Domain classes MUST NOT return HTTP result types.
- **FR-007**: Endpoint files above about 700 lines MUST be split into endpoints (HTTP and API metadata only), a service (rules and transaction) and queries (read models).
- **FR-008**: The API-description extensions file and the database-context mappings MUST be split by concern or feature.
- **FR-009**: Shared frontend utilities MUST live in shared folders; the articles–stock import cycle MUST be gone; the generic resource result MUST carry a generic refusal with domain texts defined in the sections.
- **FR-010**: Admin pages MUST be built from a generic resource hook and list/details building blocks following the design system; the rendered UI MUST NOT change.
- **FR-011**: Large form dialogs MUST share one form-state and validation hook.
- **FR-012**: The largest pages (movement editor, article form, sale page, inventory capture, movement lines) MUST be split into reducers, hooks and sub-components.
- **FR-013**: Routes, navigation and admin tiles MUST come from one source; the German text file MUST be split per section while keeping the same typed text object and keys.
- **FR-014**: Every new shared helper MUST have unit tests written before its implementation.
- **FR-015**: Living docs (design guidelines, design-system product layer, README, CLAUDE.md) MUST be updated where names or paths change.

### Out of Scope

Splitting Kilian into modules, module manifests, cross-feature query interfaces, a data-fetching library, lazy routes, and moving test fakes out of the production assembly (image e2e needs them).

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: 100% of existing tests (backend, frontend, lint, typecheck, end-to-end against the built image) pass.
- **SC-002**: The API description is byte-identical and the pending-model-changes check is clean.
- **SC-003**: Repeated history-entry creation and transaction envelopes outside their helpers: 0 occurrences (from about 58 and 44).
- **SC-004**: No endpoint, mapping or text file listed in the review exceeds about 700 lines, except documented exceptions.
- **SC-005**: No import cycle between feature folders for shared utilities; routes, navigation and admin tiles are declared once.
- **SC-006**: Every new shared helper has its own unit tests.

## Assumptions

- Decisions taken with the maintainer: Haiku by default, Sonnet only for hard parts; four waves, each ending with a verification and a commit checkpoint.
- The migration order is pilot first (Vendors), then similar features by copying the pattern; features with lock chains (Categories, ProceedsAccounts, Registers) come last.
- Counts in the review (58 history sites, 44 transaction sites) are re-verified in the plan, including Customers, DiscountLevels and the day-closing changes merged since.
- The "about 700 lines" size goal is a guide, not a hard rule.
- Fiscalization (012) is unmerged and not touched.
