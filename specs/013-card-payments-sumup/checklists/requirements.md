# Specification Quality Checklist: Card Payments with SumUp Solo (Kartenzahlung)

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-11-28
**Feature**: [spec.md](../spec.md)

## Content Quality

- [x] No implementation details (languages, frameworks, APIs)
- [x] Focused on user value and business needs
- [x] Written for non-technical stakeholders
- [x] All mandatory sections completed

## Requirement Completeness

- [x] No [NEEDS CLARIFICATION] markers remain
- [x] Requirements are testable and unambiguous
- [x] Success criteria are measurable
- [x] Success criteria are technology-agnostic (no implementation details)
- [x] All acceptance scenarios are defined
- [x] Edge cases are identified
- [x] Scope is clearly bounded
- [x] Dependencies and assumptions identified

## Feature Readiness

- [x] All functional requirements have clear acceptance criteria
- [x] User scenarios cover primary flows
- [x] Feature meets measurable outcomes defined in Success Criteria
- [x] No implementation details leak into specification

## Notes

- Resolved 2026-11-28: Q1 card always pays exactly the open amount (FR-019); Q2 card part of a cancellation refunded automatically through SumUp (FR-036); payment timeout 60 seconds (FR-028, replaces the drafted 3 minutes and 15 minutes).
- SumUp is named because it is the product the user chose, not as an implementation choice; how KILIAN talks to SumUp (endpoints, notifications, keys) is left to the plan. SumUp facts used for the spec (pairing code valid 5 minutes, 4-digit menu-lock passcode, Solo-only menu lock from recent firmware, abort only while waiting for card/PIN, one pending checkout per reader, generic decline message) come from developer.sumup.com, read 2026-11-28.
- "Ergebnis unklar" after the timeout remains only when SumUp cannot tell the outcome; an Admin resolves it (FR-028).
- Amended 2026-12-01 (user decisions): menu locking depends on firmware support because the SumUp firmware with it is not released yet (FR-004, FR-005, FR-008, FR-011, FR-016, FR-040, SC-009; Story 3 scenarios 5, 5a, 5b). Support is learned only from SumUp's answer to the lock request (pairing, "Menüsperre erneut versuchen"); a failed attempt without proof leaves support unknown (not blocked); unsupported and unknown never block payments; no automatic locking and no support check on status refreshes. No [NEEDS CLARIFICATION] markers; all items above re-checked and still pass.
