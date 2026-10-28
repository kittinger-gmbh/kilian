# Specification Quality Checklist: Tax Rates, Proceeds Accounts and Categories

**Purpose**: Validate specification completeness and quality before proceeding to planning
**Created**: 2026-10-28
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

- FR-032 names English identifiers for stored data (`TaxRate`, `accountNumber`, …). This follows the project rule from the foundation and vendor specs that the data interface uses English names. It is a naming constraint, not a technology choice.
- The dictated input contradicted itself on whether a category's proceeds account can change. The 2026-10-28 amendment settles it: the account can be changed.
- Revalidated after the 2026-10-28 amendment, which added status with cascading for categories, collapsible parents, navigable relationships and a back button, editable category accounts, category display names, and a details page for tax rates. All items still pass.
- Decisions made as documented assumptions instead of clarification markers. Each is worth confirming in `/speckit-clarify`:
  - Each subcategory has its own proceeds account and does not inherit its parent's.
  - A category's parent is fixed at creation, so categories cannot be moved.
  - Category names are unique among siblings only.
  - Proceeds account names are unique.
  - Tax rates range from 0 to 100 % with two decimal places.
  - Reactivating a parent leaves its subcategories deactivated.
  - No subcategory can be added beneath a deactivated parent.
  - Deactivating a tax rate or account does not cascade to the items using it.
  - Parent categories are all expanded when the list opens.
  - The back button follows the navigation path. When a details page was opened directly, it falls back to the list.
- Dependency: builds on `feat/vendor-management` (not yet merged into `main`). The spec directory uses number 003 because 002 is taken on that branch.
