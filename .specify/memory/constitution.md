<!--
Sync Impact Report
- Version change: 1.3.0 → 1.4.0 (MINOR: the backend stays on .NET LTS releases, ".NET release
  line" bullet)
- Modified sections: Technology & Platform Constraints
- Added sections: none
- Removed sections: none
- Templates: plan-template.md, spec-template.md, tasks-template.md ✅ no change needed
- Migration: Microsoft.Extensions.Hosting.WindowsServices and dotnet-ef went back from 11.0.0 to
  10.0.x; .github/dependabot.yml ignores the .NET 11 packages and images
- Earlier: 1.2.0 → 1.3.0 (MINOR: the UI Design Guidelines section names the design system);
  1.1.0 → 1.2.0 (MINOR: new section, UI Design Guidelines); 1.0.0 → 1.1.0 (MINOR: API
  concurrency constraint, "Concurrency" bullet)
- Follow-up TODOs: none
-->

# Kilian Constitution

## Core Principles

### I. Test-First (NON-NEGOTIABLE)

- Every behavior change MUST start with a failing test that describes it; implementation follows
  only once that test is observed to fail (Red → Green → Refactor).
- Backend (.NET) code MUST have unit tests for domain logic and integration tests for every API
  endpoint, persistence boundary, and external Azure service integration.
- Frontend (React) code MUST have component tests for user-visible behavior; critical user journeys
  defined in a feature spec MUST have at least one end-to-end test.
- Bug fixes MUST include a regression test that reproduces the bug before the fix.
- Tests MUST be deterministic; flaky tests are treated as defects and fixed or quarantined with a
  tracked issue before merge.

**Rationale**: As a solo-developed project, the test suite is the only reviewer that never gets
tired. Writing the test first keeps scope tied to the spec and makes refactoring safe.

### II. Simplicity & YAGNI

- Each feature MUST be implemented with the simplest design that satisfies its spec; speculative
  abstractions, extension points, and configuration for unrequested scenarios are prohibited.
- New projects, services, layers, or third-party dependencies MUST be justified in the feature's
  `plan.md` (Complexity Tracking) with the simpler alternative that was rejected and why.
- Prefer platform and framework built-ins (ASP.NET Core, React, Azure managed services) over custom
  infrastructure or additional libraries.
- Dead code, unused dependencies, and unused feature flags MUST be removed once identified.

**Rationale**: Every extra moving part costs maintenance time, attack surface, and hosting money.
Complexity is accepted only when it pays for itself today.

### III. Observability

- The backend MUST emit structured logs (key/value, not interpolated strings) with a correlation
  ID propagated from the frontend request through all downstream calls.
- Production telemetry MUST flow to Azure Monitor / Application Insights (via OpenTelemetry or the
  official SDK), including request traces, dependency calls, and unhandled exceptions.
- Frontend errors MUST be captured and reported with enough context (route, release version,
  correlation ID) to reproduce them.
- Every deployed service MUST expose health/readiness endpoints, and key failure modes MUST have
  alerts defined.
- Logs and telemetry MUST NOT contain secrets, tokens, or personal data (see Principle IV).

**Rationale**: Without a team to ask, production issues must be diagnosable from telemetry alone.

### IV. Security & Privacy by Default

- All input crossing a trust boundary (HTTP requests, queue messages, uploaded files) MUST be
  validated server-side; the frontend is never trusted.
- Authentication and authorization MUST use a managed identity provider (e.g., Microsoft Entra ID /
  Entra External ID); custom credential storage is prohibited. Authorization MUST be enforced on
  the backend for every endpoint, deny-by-default.
- Secrets MUST live in Azure Key Vault or be replaced by Managed Identity; secrets MUST NOT be
  committed to the repository, CI logs, or client bundles.
- Personal data MUST be minimized: collect only what a spec requires, document its purpose and
  retention, and support deletion. GDPR obligations apply.
- All traffic MUST use HTTPS/TLS; security headers (CSP, HSTS, etc.) MUST be configured for the
  frontend.
- Dependencies MUST be scanned for known vulnerabilities; High/Critical findings block merge
  unless a documented, time-boxed exception exists.

**Rationale**: Security and privacy failures are the most expensive to fix after the fact and can
be fatal to user trust; defaults must make the safe path the easy path.

### V. Runtime Cost-Effectiveness

- Azure resources MUST be chosen at the smallest tier/SKU that meets the spec's stated performance
  and availability goals; consumption-based or scale-to-zero offerings are preferred where latency
  requirements allow.
- Every feature plan that adds or changes Azure resources MUST include an estimated monthly cost
  and the cost driver (requests, storage, compute time, egress).
- Resources MUST be provisioned via Infrastructure as Code (Bicep) with cost-relevant
  settings (SKU, autoscale limits, retention periods) explicit and reviewable.
- An Azure budget with alerts MUST be configured for each environment; non-production
  environments MUST be shut down or scaled to zero when idle.
- Code MUST avoid wasteful patterns that inflate runtime cost: unbounded queries, N+1 data access,
  chatty frontend/backend calls, missing caching for hot read paths, and excessive log volume.

**Rationale**: For a solo-funded project, hosting cost is a hard constraint; it is far cheaper to
design for cost than to retrofit it.

## Technology & Platform Constraints

- **Frontend**: React with TypeScript (strict mode). Linting and formatting are enforced in CI.
- **Backend**: .NET (current LTS release) with ASP.NET Core; nullable reference types enabled and
  warnings treated as errors.
- **.NET release line**: The backend MUST stay on LTS releases and skip STS releases (currently
  .NET 10; .NET 11 is skipped; the next upgrade is .NET 12). The SDK (`global.json`), the SDK and
  runtime images, the `Microsoft.AspNetCore.*`, `Microsoft.Extensions.*` and
  `Microsoft.EntityFrameworkCore*` packages and the `dotnet-ef` tool MUST share one major version
  and move to the next LTS together in one pull request. Patch and minor updates within that major
  version are taken as they come. Dependabot ignores the skipped STS major version.
- **Hosting**: Microsoft Azure. All infrastructure is defined as code in Bicep and deployed through the
  pipeline; manual portal changes to production are prohibited except for documented incident
  response, which MUST be back-ported to IaC.
- **API contract**: The backend API MUST be described by an OpenAPI document; frontend clients
  SHOULD be generated from or validated against it.
- **Concurrency**: Every API request that changes or deletes an existing resource MUST use
  optimistic concurrency via HTTP ETags. Reads of a single resource return its `ETag`; changing
  requests MUST send it in `If-Match`. A stale `ETag` is refused with `412 Precondition Failed`, a
  missing `If-Match` with `428 Precondition Required`, and nothing is changed. The frontend MUST
  tell the person in German that the data was changed in the meantime and show the current state.
  Last-write-wins is not permitted.
- **Dependencies**: Pinned via lock files (`package-lock.json`/`pnpm-lock.yaml`, NuGet lock files
  or central package management). Automated update tooling (e.g., Dependabot/Renovate) MUST be
  enabled.
- Introducing a new language, framework, datastore, or Azure service category requires
  justification per Principle II.

## UI Design Guidelines

- All user interface work MUST follow the design system in `.specify/memory/design-system/`:
  `kittinger.md` (the company layer: brand, tokens, typography, spacing, motion, states, components,
  language, accessibility) and `kilian.md` (the product layer: context, shell, colour mapping, page
  patterns, glossary, named exceptions). `.specify/memory/design-guidelines.md` is the pattern
  reference that describes every implemented page and component in detail. Order of precedence:
  `kittinger.md`, `kilian.md`, `design-guidelines.md`. The vendor management page is the reference
  implementation.
- A deviation MUST be justified in the plan's Complexity Tracking; a lasting change is made by
  amending the affected file in the same pull request as the code it changes. A lasting exception
  to the company layer is named in `kilian.md` (section 8).
- The design system MUST NOT relax Principle II; it adds the accessibility baseline (WCAG 2.2 AA,
  colour never the only cue) for every screen.

## Development Workflow & Quality Gates

This project is maintained by a single developer but follows team-grade practices.

**Enforcement model**: The repository is private on a free GitHub plan, where branch protection,
rulesets, and GitHub secret scanning are unavailable. The rules below are therefore enforced by
this constitution, not by the platform. They bind the maintainer and every automated agent
(including AI coding assistants) equally; the absence of a technical block is never permission to
bypass a rule. If the plan or visibility changes, these rules MUST also be configured as platform
branch protection.

- **Protected `main`**: Direct pushes to `main` are prohibited. All changes land via pull request,
  including the maintainer's own. Work happens on a short-lived branch (`<type>/<short-name>`,
  e.g. `feat/…`, `fix/…`, `docs/…`), never on `main`.
- **No history rewriting on `main`**: Force-pushes to `main`, deleting `main`, and rewriting
  published commits on `main` are prohibited.
- **Merge preconditions**: A PR MAY be merged only when all CI gates are green, every review
  comment is resolved, and the branch is up to date with `main`. Merging with failing or skipped
  gates is prohibited. Until CI exists for a gate, the PR description MUST state that gate's
  result from a local run.
- **Agents**: Automated agents MUST NOT push to `main`, merge PRs, or force-push any branch without
  an explicit instruction from the maintainer for that specific action.
- **Feature flow**: Non-trivial work follows Spec Kit: `/speckit-specify` → `/speckit-plan` →
  `/speckit-tasks` → `/speckit-implement`. Plans MUST include a Constitution Check against this
  document.
- **CI gates (all MUST pass before merge)**:
  - Build of frontend and backend
  - Full automated test suite (unit, integration, component; E2E for affected journeys)
  - Linting, formatting, and static analysis (including .NET analyzers)
  - Dependency vulnerability scanning (e.g., `npm audit`, `dotnet list package --vulnerable`,
    GitHub Dependabot alerts)
  - Secret scanning and SAST run in CI (e.g., gitleaks, Semgrep, .NET security analyzers), since
    GitHub-native secret scanning and code scanning are unavailable on this plan
  - IaC validation (Bicep lint/build and `az deployment what-if`)
- **Review**: Each PR MUST be self-reviewed against a checklist covering the five principles;
  automated review tooling SHOULD be used as a second reviewer.
- **Commits**: Conventional Commits format; PRs are squash-merged with a descriptive title.
- **Deployment**: Deployments to Azure happen only from the pipeline, from `main`, after all gates
  pass. Production deployments MUST be reversible (rollback or redeploy of previous version).

## Governance

- This constitution supersedes all other practices and conventions in this repository. Where a
  feature spec or plan conflicts with it, the constitution wins unless amended.
- **Amendments**: Proposed via pull request that edits this file, includes a Sync Impact Report,
  updates the version below, and describes any migration needed for existing code.
- **Versioning**: Semantic versioning applies to this document.
  - MAJOR: removal or backward-incompatible redefinition of a principle or gate.
  - MINOR: new principle or section, or materially expanded guidance.
  - PATCH: clarifications, wording, and typo fixes.
- **Compliance**: Every `plan.md` MUST pass the Constitution Check before implementation begins;
  any violation (including a deviation from the UI design guidelines) MUST be recorded in
  Complexity Tracking with justification. Every PR review MUST confirm compliance. The constitution SHOULD be reviewed for relevance at least every six months.

**Version**: 1.4.0 | **Ratified**: 2026-10-26 | **Last Amended**: 2026-11-30
