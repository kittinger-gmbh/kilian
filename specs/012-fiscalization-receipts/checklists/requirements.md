# Specification Quality Checklist: Fiscalization and Receipts

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-11-21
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

- Named products (fiskaltrust, A-Trust, Star TSP143, Windows, BMF Belegcheck app) are maintainer decisions or legal tools, not implementation choices; hosting, protocol and connector design are left to `/speckit-plan`.
- Cash drawer clarified on 2026-11-21: out of scope.
- To verify in the plan: whether a receipt printed by KILIAN while the middleware cannot be reached, and signed later, meets the RKSV (Assumptions, FR-017).
- 2026-11-27: printer section rebuilt on feature 011 (specs/011-printer-selection). Middleware connection clarified (option A, FR-047 to FR-049).
- 2026-11-30: aligned with feature 013 (card payments, SumUp Solo): card and split sales and card refunds are signed and printed (FR-036 to FR-039), receipts list payment parts without card data (FR-032), fiscal checks run before the card amount is sent (FR-037), server-finalized card sales print without an open screen (FR-038). Re-validated: 16/16 items pass, no clarification markers. The derived answers are listed under "Session 2026-11-30" for `/speckit-clarify` to revisit.
- 2026-12-02: after the rebase onto main (feature 014 day closing review, 013 change #91), maintainer decisions applied: special receipts only in the "Fiskalisierung" tab (FR-004), reprints from the review (FR-028), deposits and withdrawals printed on request (FR-027), optional unsigned day report with denominations (FR-029), unprinted receipts surfaced on tile and sales screen (FR-038). Re-validated: 16/16 items pass, no clarification markers.
- 2026-12-04: switched from the self-hosted fiskaltrust Middleware 1.x and the connector relay to fiskaltrust's cloud cashbox (bare cashbox, no Carefree, no FinanzOnline notification), maintainer decision. FR-007, FR-008, FR-017, FR-019 reworded; FR-046 to FR-049 replaced by the read-only "fiskaltrust-Verbindung" status; SC-008, edge cases, entities, assumptions and the changes to feature 011 updated; clarification session 2026-12-04 added. Unconfirmed points (availability for Austria, SCU, latency, journal, price per queue) are marked for spike S1, not as clarification markers. Re-validated: 16/16 items pass, no clarification markers.
