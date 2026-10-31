---

description: "Task list for article management (Artikelverwaltung)"
---

# Tasks: Article Management (Artikelverwaltung)

**Input**: Design documents from `/specs/004-article-management/`

**Prerequisites**: [plan.md](./plan.md), [spec.md](./spec.md), [research.md](./research.md), [data-model.md](./data-model.md), [contracts/openapi.yaml](./contracts/openapi.yaml), [contracts/ui-routes.md](./contracts/ui-routes.md), [quickstart.md](./quickstart.md)

**Tests**: INCLUDED. Constitution Principle I (Test-First) and the plan require failing tests before implementation: backend unit tests, integration tests against a real SQL Server (including race tests), frontend component tests with axe, and one E2E journey per story.

**Organization**: Grouped by user story. Paths are relative to the repository root.

## Format: `- [ ] [ID] [P?] [Story] Description — Model: X`

- **[P]**: can run in parallel (different files, no dependency on an incomplete task)
- **[Story]**: US1–US6 (user story phases only)
- **Model**: the cheapest model that can do the task reliably. **Haiku is the default; Opus is not used for any task.**
  - **Haiku**: everything that is fully specified by this file and the design documents and has an existing file to copy the pattern from: unit tests, authorization matrices, entities, input/response records, history builders, pure helpers, texts, regenerating generated files, list columns, E2E journeys modelled on an existing spec.
  - **Sonnet**: only where design judgement or care with transactions, locking, races or a new UI pattern is needed: the EF model with computed column, filtered index and sequence; endpoint handlers with locked reads; the list query builder; race tests; the form page and the list page (which set new patterns); the final validation run.
  - If a Haiku task fails twice, rerun it with Sonnet. If a Sonnet task is stuck, split it or ask the maintainer; do not switch to Opus.

## Rules for every task

- Follow `CLAUDE.md`: **install nothing on the host**; run .NET, Node, `dotnet ef`, Playwright, Python and SQL Server in Podman (`--rm`, named volumes). Backend tests need `KILIAN_TEST_SQL` pointing at the `kilian-sql` container (on Apple silicon without Rosetta use `mcr.microsoft.com/azure-sql-edge:latest`). Check `git status` afterwards; never commit `bin/`, `obj/`, `node_modules/` or `dist/`.
- API names, stored data and identifiers are English; all UI text is German and lives in `frontend/src/i18n/de.ts` (FR-038). Errors are codes, never prose. German wording in [contracts/ui-routes.md](./contracts/ui-routes.md) is binding.
- UI work follows `.specify/memory/design-guidelines.md`; the vendor page is the reference implementation; reuse `frontend/src/components/` (`RowActionButton`, `StatusBar`, `Icons`, `ConfirmDialog`, `HistoryList`, `BackLink`, `ListToolbar`, `DetailsParts`, `decimal`, `formatStamp`, `useDetails`) before writing anything new.
- Backend code is written in the style of `backend/src/Kilian.Api/Categories/` and `Vendors/` (minimal API handlers, `Preconditions`, `JsonBody`, `SqlErrors`, `RowLocks`, `HistoryEndpoints`).
- Tests are written first and MUST fail for the right reason before the implementation task starts.
- Shared files touched by several stories (`backend/src/Kilian.Api/Program.cs`, `backend/src/Kilian.Api/Articles/ArticleEndpoints.cs`, `backend/src/Kilian.Api/openapi.json`, `frontend/src/api/schema.d.ts`, `frontend/src/routes.tsx`, `frontend/src/shell/sections.ts`, `frontend/src/i18n/de.ts`): only one task at a time may edit them, even across stories running in parallel.
- After any change to an API shape: regenerate `backend/src/Kilian.Api/openapi.json` by building the API, then `npm run api:generate` and `npm run api:check` in the Node container (as in features 002/003).

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Confirm a green baseline. No new packages, projects or infrastructure are needed (plan: "none new").

- [X] T001 Run the baseline from `CLAUDE.md`: start `kilian-sql` on `kilian-net`, run `dotnet test backend` with `KILIAN_TEST_SQL`, and `npm ci && npm test && npm run lint && npm run api:check` in `frontend/` in the Node 24 container; record any pre-existing failure in the PR description instead of fixing it here. Leave the SQL container running for later tasks. — Model: Haiku

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: Permissions, the two new tables and the sequence in one migration, the history entity type, the empty article route group, and the section shell (routes, sidebar) that every story builds on.

**⚠️ CRITICAL**: No user story work can begin until T002–T014 are complete.

### Tests first

- [X] T002 [P] Extend `backend/tests/Kilian.Api.UnitTests/Auth/PermissionTests.cs` with failing tests (research R1): `sections.articles.view`, `articles.view` and `articles.edit` are granted to **User and Admin** (`UserGrants`); `articles.delete` to **Admin only**; deny by default for no role; `Permissions.All` contains the three new constants. Extend the `GET /api/me` case in `backend/tests/Kilian.Api.IntegrationTests/Auth/RoleAuthorizationTests.cs` so Users list `sections.articles.view`, `articles.view`, `articles.edit` and not `articles.delete`. — Model: Haiku
- [X] T003 [P] Extend `backend/tests/Kilian.Api.IntegrationTests/Data/SchemaConstraintsTests.cs` with failing raw-SQL tests per [data-model.md](./data-model.md): `Articles.ArticleNumber` is assigned by the database on insert, ascending and unique; CHECK on `BuyingPrice` and `SellingPrice` "`> 0` and `≤ 99999.99`" (`0`, `-0.01`, `100000.00` refused; `0.01`, `99999.99` accepted); `Name` is `nvarchar(200)`; FKs `Articles.VendorId → Vendors` and `Articles.CategoryId → Categories` are NO ACTION (deleting a referenced vendor or category fails with error 547); `ArticleEans.Ean` is the PK (the same EAN on two articles fails with 2627); CHECK "8 or 13 digits" (`'1234567'`, `'40063813339310'`, `'40063813339A1'` refused); `IsCustom` is 1 exactly for 13-digit EANs starting `2100000`; the filtered unique index refuses a second custom EAN on the same article but allows custom EANs on two different articles; deleting an article deletes its `ArticleEans` rows (cascade); sequence `CustomEanNumbers` starts at 0, has max 99999 and does not cycle. — Model: Sonnet
- [X] T004 [P] Write failing Vitest tests `frontend/tests/unit/articles/articleRoutes.test.tsx` (pattern: `frontend/tests/unit/Sidebar.test.tsx`, `frontend/tests/unit/permissions.test.tsx`): a User sees the header tab "Artikelverwaltung"; `/artikelverwaltung` redirects (replace) to `/artikelverwaltung/artikel`; the sidebar shows "Artikelliste", "Neuer Artikel", "Erweiterte Suche" in this order, "Neuer Artikel" only with `articles.edit`; `aria-current="page"` on "Artikelliste" for `/artikelverwaltung/artikel/:id` and `/artikelverwaltung/artikel/:id/bearbeiten`; the phone menu lists the three as sub-entries; zero axe violations. — Model: Haiku

### Implementation (backend)

- [X] T005 Extend `backend/src/Kilian.Api/Auth/Permissions.cs` with `ArticlesView = "articles.view"`, `ArticlesEdit = "articles.edit"`, `ArticlesDelete = "articles.delete"`, add all three to `All`, add `ArticlesView` (the section, `sections.articles.view`), `ArticlesView` and `ArticlesEdit` to `UserGrants`, and register the policies like the existing ones, until T002 passes. — Model: Haiku
- [X] T006 [P] Add `Article = 4` to `HistoryEntityType` in `backend/src/Kilian.Api/History/HistoryEntry.cs` (append only, never renumber) and change the XML doc of `ActorId`/`ActorName` from "Admin" to "the person who acted". — Model: Haiku
- [X] T007 [P] Create the entities `backend/src/Kilian.Api/Articles/Article.cs` (`Id` Guid via `Guid.CreateVersion7()`, `ArticleNumber` int (database-generated), `Name` with `NameMaxLength = 200`, `VendorId` + navigation `Vendor`, `CategoryId` + navigation `Category`, `BuyingPrice` and `SellingPrice` decimal, `IsActive = true`, `RowVersion`, collection `Eans`) and `backend/src/Kilian.Api/Articles/ArticleEan.cs` (`Ean` string, `ArticleId`, `IsCustom` bool read-only (computed by the database)), styled like `backend/src/Kilian.Api/Vendors/Vendor.cs`. — Model: Haiku
- [X] T008 Configure `backend/src/Kilian.Api/Data/KilianDbContext.cs` exactly per [data-model.md](./data-model.md): sets `Articles`, `ArticleEans`; `Articles`: key `Id` (`ValueGeneratedNever`), `ArticleNumber` `int` identity (`UseIdentityColumn()`, `ValueGeneratedOnAdd`, `Metadata.SetAfterSaveBehavior(Ignore)`) with **unique index**, `Name` `nvarchar(200)` collation `NameCollation`, `BuyingPrice`/`SellingPrice` `HasPrecision(7, 2)` with CHECK constraints `CK_Articles_BuyingPrice` / `CK_Articles_SellingPrice` "`> 0 AND <= 99999.99`", `RowVersion` as row version, FKs `VendorId → Vendors` and `CategoryId → Categories` with `DeleteBehavior.NoAction`; indexes `(Name, ArticleNumber)` with `IncludeProperties(VendorId, CategoryId, BuyingPrice, SellingPrice, IsActive)`, `(VendorId, IsActive)`, `(CategoryId, IsActive)`. `ArticleEans`: key `Ean` `varchar(13)` (`IsUnicode(false)`, `HasMaxLength(13)`), CHECK `CK_ArticleEans_Ean` "`[Ean] NOT LIKE '%[^0-9]%' AND LEN([Ean]) IN (8, 13)`", `IsCustom` computed persisted `CASE WHEN LEN([Ean]) = 13 AND LEFT([Ean], 7) = '2100000' THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END`, FK `ArticleId → Articles` with `DeleteBehavior.Cascade`, index `(ArticleId)`, filtered unique index `(ArticleId)` named `UX_ArticleEans_OneCustom` with filter `[IsCustom] = 1`. Sequence `CustomEanNumbers` (`HasSequence<int>`, start 0, min 0, max 99999, increment 1, not cyclic). Depends on T006, T007. — Model: Sonnet
- [X] T009 Generate the migration `AddArticles` into `backend/src/Kilian.Api/Data/Migrations/` with `dotnet tool restore && dotnet ef migrations add AddArticles --project backend/src/Kilian.Api` in the SDK container (`kilian-nuget` volume); confirm it only adds (no drop or alter of existing tables), that the sequence has `NO CACHE` (add `.HasAnnotation` or a `migrationBuilder.Sql` only if EF cannot express it, and note why), and that `dotnet ef migrations has-pending-model-changes` is clean. T003 must pass. Depends on T008. — Model: Sonnet
- [X] T010 Create `backend/src/Kilian.Api/Articles/ArticleEndpoints.cs` with an empty `MapArticles()` route group `/api/articles` (style of `CategoryEndpoints.MapCategories`) and call it from `backend/src/Kilian.Api/Program.cs` next to `MapCategories()`. — Model: Haiku

### Implementation (frontend)

- [X] T011 [P] Add the permission names `articles.view`, `articles.edit`, `articles.delete` to the `Permission` type in `frontend/src/session/hasPermission.ts`, and the base texts to `frontend/src/i18n/de.ts`: `nav.articles.list` "Artikelliste", `nav.articles.new` "Neuer Artikel", `nav.articles.search` "Erweiterte Suche", plus the page titles of [contracts/ui-routes.md](./contracts/ui-routes.md#routes). — Model: Haiku
- [X] T012 Add the three sidebar `links` to the "Artikelverwaltung" section in `frontend/src/shell/sections.ts` (`/artikelverwaltung/artikel` `articles.view`, `/artikelverwaltung/artikel/neu` `articles.edit`, `/artikelverwaltung/suche` `articles.view`); in `frontend/src/routes.tsx` make `/artikelverwaltung` a `<Navigate replace>` to `/artikelverwaltung/artikel` and add the five routes of the UI contract with `RequirePermission` and `handle.title`, each rendering a placeholder `h1` page for now (`frontend/src/sections/articles/ArticleListPage.tsx`, `ArticleFormPage.tsx`, `ArticleDetailsPage.tsx`, `ArticleSearchPage.tsx`); delete `frontend/src/sections/articles/ArticlesPage.tsx`. Make the sidebar mark "Artikelliste" current on details and edit routes (extend the matching in `frontend/src/shell/SectionLinks.tsx` only if needed). Until T004 passes. Depends on T011. — Model: Haiku
- [X] T013 [P] Create `frontend/src/sections/articles/formatEuro.ts` (`Intl.NumberFormat("de-DE", { style: "currency", currency: "EUR" })`, e.g. `9.9` → "9,90 €") with tests `frontend/tests/unit/articles/formatEuro.test.ts` written first (0,1 → "0,10 €", 99999.99 → "99.999,99 €"). — Model: Haiku
- [X] T014 [P] Extend `frontend/src/api/client.ts` `ConflictError` with the `eanAssigned` details (`ean`, `article { id, articleNumber, name }`) and the codes `customRangeExhausted` and `hasArticles` (count), with failing tests first in `frontend/tests/unit/api/client.conflict.test.ts`. — Model: Haiku

**Checkpoint**: Foundation ready — schema migrated, permissions in place, section shell routes visible to Users.

---

## Phase 3: User Story 1 — Create an article with a suggested selling price (Priority: P1) 🎯 MVP

**Goal**: A User creates an article (vendor, category, name, buying price, suggested or own selling price) on "Neuer Artikel" and sees it on its details page.

**Independent Test**: With "Dekowelt" (factor 2,50) and leaf "Kerzen", as User open "Neuer Artikel", choose both, name "Stumpenkerze rot", EK "3,98" → VK 10,00, save; the details page shows number, vendor, category, prices, status, stamps and a `Created` history entry.

### Tests for User Story 1 (write first, must fail)

- [X] T015 [P] [US1] Unit tests `backend/tests/Kilian.Api.UnitTests/Articles/ArticleInputTests.cs` (pattern: `Categories/CategoryInputTests.cs`): `name` trimmed, `required` when empty/blank, `tooLong` above 200, `invalidCharacters` for control characters; `vendorId`/`categoryId` `required`; `buyingPrice`/`sellingPrice` `required`, `outOfRange` for `0`, negative and `100000`, `tooManyDecimals` for `3.985`, `0.01` and `99999.99` accepted; `eans` missing → treated as empty list; unknown properties ignored. — Model: Haiku
- [X] T016 [P] [US1] Unit tests `backend/tests/Kilian.Api.UnitTests/Articles/ArticleHistoryTests.cs` (pattern: `Categories/CategoryHistoryTests.cs`): `Created` lists `name`, `vendor {id, name}`, `category {id, displayName}`, `buyingPrice`, `sellingPrice`, `isActive` with `old: null` and one `ean` change `{ean, isCustom}` per initial EAN; JSON types kept (numbers as numbers). — Model: Haiku
- [X] T017 [P] [US1] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Articles/ArticleAuthorizationTests.cs` (pattern: `Categories/CategoryAuthorizationTests.cs`) for `POST /api/articles` and `GET /api/articles/{id}` × {anonymous → 401, no role → 403, User → allowed, Admin → allowed}; add helper `backend/tests/Kilian.Api.IntegrationTests/Articles/ArticleApi.cs` (pattern: `Categories/CategoryApi.cs`) that seeds a vendor, a parent with a leaf subcategory and an account through the existing APIs and creates articles. Later stories extend this file for their operations. — Model: Haiku
- [X] T018 [US1] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Articles/CreateArticleTests.cs`: 201 with `Location`, `ETag`, body `ArticleDetails` (`articleNumber` > 0 and ascending across two creates, `isActive: true`, `eans: []`, `created`/`lastChanged` **with `by` for Users too**); every field error code of the contract's `ArticleValidationProblem`; 409 `vendorId: notFound | inactive`; 409 `categoryId: notFound | inactive | notLeaf` (parent category); 415, 413 (16 KB), invalid JSON → `invalidBody`; one `Created` history entry via `GET /api/articles/{id}/history` (newest first, `by` = display name); refused requests write no entry; `GET /api/articles/{id}` unknown id → 404. — Model: Haiku
- [X] T019 [US1] Race tests `backend/tests/Kilian.Api.IntegrationTests/Articles/ArticleReferenceRaceTests.cs` (pattern: `Categories/CategoryRaceTests.cs`): run in parallel many times (a) create article ↔ deactivate its vendor, (b) create article ↔ deactivate its category, (c) create article in a leaf ↔ add a subcategory beneath that leaf (once US6 enforces `hasArticles`, mark the expectation accordingly: either the article exists and the subcategory is refused, or the subcategory exists and the article got `notLeaf`), (d) create article ↔ delete the vendor (FK). Assert one of the allowed outcomes only and never an article referencing an inactive vendor/category created after the deactivation. — Model: Sonnet
- [X] T020 [P] [US1] Vitest tests `frontend/tests/unit/articles/priceSuggestion.test.ts` (research R6): `suggest(buyingCents, factorHundredths)` returns cents; vectors 396 × 250 → 990, 398 × 250 → 1000, 123 × 250 → 310, 1 × 100 → 10, 9999999 × 999 → `{ exceedsMaximum: true }`; results always multiples of 10; no floating point used (pure integers in and out). — Model: Haiku
- [X] T021 [US1] Vitest + axe tests `frontend/tests/unit/articles/ArticleFormPage.create.test.tsx` (pattern: `frontend/tests/unit/vendors/VendorsPage.add.test.tsx`): field order vendor, category, name, EK, VK, EANs area; vendor `<select>` lists only active vendors by name; category `<select>` lists only active **leaf** categories by display name; EK/VK disabled with hint "Bitte zuerst einen Lieferanten wählen." until a vendor is chosen; VK pre-filled with the suggestion and follows EK changes until the User types in VK; afterwards EK changes leave VK alone and the hint "Vorschlag: … (EK × Kalkulation …)" plus "Vorschlag übernehmen" appear; hint "Der VK liegt unter dem EK." when VK < EK; above-maximum hint; client errors at fields with `aria-invalid`/`aria-describedby`, first invalid field focused; server 400/409 errors mapped to fields; "Wird gespeichert …" and repeated submits ignored; success → status bar "Artikel „{name}“ wurde angelegt.", form cleared except vendor and category, focus on name; zero axe violations. — Model: Haiku
- [X] T022 [P] [US1] Vitest + axe tests `frontend/tests/unit/articles/ArticleDetailsPage.test.tsx` (pattern: `frontend/tests/unit/vendors/VendorDetailsPage.test.tsx`): loading, 404 "gone" with back link, error + retry; `h1` name with "Deaktiviert" badge when inactive; data block Artikelnummer, Lieferant, Kategorie (links only with `vendors.manage` / `categories.manage`, else text; "(deaktiviert)" suffix), EK netto, VK brutto in euro format, Status, EANs ("Keine."); stamps with names; history under `h2` "Verlauf" with field labels from [ui-routes](./contracts/ui-routes.md#article-details-artikelverwaltungartikelid); document title "{name} – KILIAN"; zero axe violations. (Actions are added in US4.) — Model: Haiku
- [X] T023 [P] [US1] E2E `frontend/tests/e2e/articles-us1-create.spec.ts` (pattern: `frontend/tests/e2e/master-data-us3-categories.spec.ts`), `phone` and `desktop` projects: seed vendor "Dekowelt" 2,50 and "Weihnachten | Kerzen" through the API as Admin; as User create "Stumpenkerze rot" with EK 3,98 → VK 10,00; open its details page by URL; axe scan and horizontal-overflow check. — Model: Haiku

### Implementation for User Story 1

- [X] T024 [P] [US1] Create `backend/src/Kilian.Api/Articles/ArticleInput.cs` (`name`, `vendorId`, `categoryId`, `buyingPrice`, `sellingPrice`, `eans` (list, may be absent), `generateCustomEan` (default false); `Validate()` returning the field codes of [data-model.md](./data-model.md#validation-codes); EAN entries are validated in US2) until T015 passes. — Model: Haiku
- [X] T025 [P] [US1] Create `backend/src/Kilian.Api/Articles/ArticleHistory.cs` (tracked fields per research R8; `Created`, and stubs `Changed`/`Deleted` that US4 completes) until T016 passes. — Model: Haiku
- [X] T026 [P] [US1] Create `backend/src/Kilian.Api/Articles/ArticleResponse.cs` (`Article` schema: `id`, `articleNumber`, `name`, `vendor {id, name, isActive}`, `category {id, displayName, isActive}`, `buyingPrice`, `sellingPrice`, `isActive`, `etag`) and `backend/src/Kilian.Api/Articles/ArticleDetails.cs` (+ `eans [{ean, isCustom}]` custom first then ascending, `created`, `lastChanged`), as `Vendors/VendorResponse.cs` / `VendorDetails.cs`. — Model: Haiku
- [X] T027 [US1] Implement `POST /api/articles` (`createArticle`, `articles.edit`), `GET /api/articles/{id}` (`getArticle`, `articles.view`, stamps via `HistoryEndpoints.ReadStamps(showActor: true)`) and `GET /api/articles/{id}/history` (`getArticleHistory`, `articles.view`, shared handler with `HistoryEntityType.Article`) in `backend/src/Kilian.Api/Articles/ArticleEndpoints.cs`: inside one transaction read vendor and category with `RowLocks` (category: also check it has no subcategories → `notLeaf`), write the article and its `Created` history entry; OpenAPI metadata exactly as [contracts/openapi.yaml](./contracts/openapi.yaml) (operationIds, status codes, 16 KB limit, `JsonRequestBodyDocumentation`); structured log `"Article {Id} {Event}"` without names. Until T017, T018, T019 pass. Depends on T024–T026. — Model: Sonnet
- [X] T028 [US1] Regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts`; `npm run api:check` and the contract test in `backend/tests/Kilian.Api.IntegrationTests/Contract/OpenApiContractTests.cs` pass for the US1 operations. — Model: Haiku
- [X] T029 [P] [US1] Create `frontend/src/sections/articles/priceSuggestion.ts` until T020 passes. — Model: Haiku
- [X] T030 [US1] Add the US1 texts of [contracts/ui-routes.md](./contracts/ui-routes.md#article-form-neu-idbearbeiten) (form labels, hints, messages, success) to `frontend/src/i18n/de.ts` under `articles.*`. — Model: Haiku
- [X] T031 [US1] Implement `frontend/src/sections/articles/ArticleFormPage.tsx` (+ `ArticleFormPage.module.css`, max width 40 rem) in create mode: loads vendors and categories (existing list endpoints), field order and behaviour of research R10 and the UI contract, `sellingPriceTouched` logic, decimal parsing via `frontend/src/components/decimal.ts`, POST via the API client, status bar on success, error mapping; leave a slot for the EAN field (US2). Design it so edit mode (US4) only adds loading and `If-Match`. Until T021 passes. Depends on T029, T030. — Model: Sonnet
- [X] T032 [US1] Implement `frontend/src/sections/articles/ArticleDetailsPage.tsx` (read-only: data block, stamps, `HistoryList` with `frontend/src/sections/articles/articleHistory.ts` field labels; use `frontend/src/components/useDetails.ts` and `DetailsParts.tsx`) until T022 passes; then run T023 against the locally built image. — Model: Haiku

**Checkpoint**: Articles can be created and viewed; US1 independently testable.

---

## Phase 4: User Story 2 — Assign EANs to an article (Priority: P2)

**Goal**: EANs are validated (format, length, check digit, uniqueness), at most one custom EAN from `2100000`, generated at save time.

**Independent Test**: Add "4006381333931" (accepted), try "4006381333932", "12345" and the first EAN on a second article (all refused); generate a custom EAN (starts `2100000`, valid check digit); a second custom EAN is refused.

### Tests for User Story 2 (write first, must fail)

- [X] T033 [P] [US2] Unit tests `backend/tests/Kilian.Api.UnitTests/Articles/EanTests.cs` (research R3) with shared vectors (put them in a comment block that T036 copies verbatim): spaces and hyphens removed; non-digits → `invalidFormat`; lengths other than 8, 12, 13 → `invalidLength`; wrong check digit → `invalidCheckDigit`; valid "4006381333931", "96385074", a valid 12-digit UPC-A "036000291452" → "0036000291452"; `IsCustom` true exactly for 13 digits starting "2100000"; `BuildCustom(n)` for n = 0, 1, 99999 gives "2100000" + five digits + correct check digit. — Model: Haiku
- [X] T034 [US2] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Articles/ArticleEanTests.cs`: create with EANs → stored normalised, returned custom first then ascending; `eans[i]` codes `invalidFormat`, `invalidLength`, `invalidCheckDigit`, `duplicateInList`; more than 20 → `eans: tooMany`; two custom EANs or `generateCustomEan` with a custom EAN in the list → `eans: customLimit`; an EAN of another article → 409 `code: eanAssigned` with `ean` and `article {id, articleNumber, name}`; `generateCustomEan: true` → one EAN starting "2100000" with a valid check digit, history `ean` change with `isCustom: true`; a hand-entered custom EAN equal to the next sequence value is skipped by the generator; the sequence never repeats a number after the EAN is removed (direct DB delete is enough until US4) or the article deleted; exhausted sequence (set it to 99999 and consume it in the test database) → 409 `customRangeExhausted`. — Model: Haiku
- [X] T035 [US2] Race tests `backend/tests/Kilian.Api.IntegrationTests/Articles/ArticleEanRaceTests.cs`: two parallel creates with the same new EAN → exactly one 201 and one 409 `eanAssigned`, repeated 20 times; two parallel `generateCustomEan` creates → two different EANs. — Model: Sonnet
- [X] T036 [P] [US2] Vitest tests `frontend/tests/unit/articles/ean.test.ts` with the same vectors as T033 (copied verbatim) for `frontend/src/sections/articles/ean.ts` (`normalise`, `validate` → code, `isCustom`, `formatForDisplay` "4 006381 333931" / "9638 5074"). — Model: Haiku
- [X] T037 [US2] Vitest + axe tests `frontend/tests/unit/articles/EanListField.test.tsx`: label "EANs", input + "Hinzufügen"; Enter adds and never submits the surrounding form; each client error code shows its German message at the field; list shows grouped EANs, "Eigene EAN" badge, remove buttons "EAN {ean} entfernen" (44 × 44, focus returns to the input); "Keine EANs."; "Eigene EAN erzeugen" adds the placeholder "Eigene EAN wird beim Speichern vergeben" and is disabled with its hint while a custom EAN or the placeholder is listed; a server `eanAssigned` error shows "Die EAN {ean} gehört bereits zum Artikel „{name}“ (Nr. {number})." with a link; zero axe violations. — Model: Haiku
- [X] T038 [P] [US2] E2E `frontend/tests/e2e/articles-us2-eans.spec.ts`, `phone` and `desktop`: the Independent Test above through the form, including a scanner-like input ending in Enter; axe and overflow check. — Model: Haiku

### Implementation for User Story 2

- [X] T039 [P] [US2] Create `backend/src/Kilian.Api/Articles/Ean.cs` (normalise, check digit, `IsCustom`, `BuildCustom`) until T033 passes. — Model: Haiku
- [X] T040 [P] [US2] Create `backend/src/Kilian.Api/Articles/CustomEans.cs`: `NextAsync(db, ct)` inside the current transaction runs `SELECT NEXT VALUE FOR CustomEanNumbers`, builds the EAN with `Ean.BuildCustom`, skips values whose EAN already exists, and maps SQL error 11728 (sequence exhausted) to a `customRangeExhausted` outcome. — Model: Sonnet
- [X] T041 [US2] Extend `ArticleInput.Validate()` (EAN list: normalise, per-entry codes, `duplicateInList`, `tooMany` above 20, `customLimit`) and the create handler in `backend/src/Kilian.Api/Articles/ArticleEndpoints.cs`: pre-check EANs of other articles → 409 `eanAssigned` (ProblemDetails with `code`, `ean`, `article`); insert `ArticleEans`; `generateCustomEan` via `CustomEans`; map PK violation 2627 on `ArticleEans` (via `SqlErrors`) to `eanAssigned` by re-reading the owner; history `ean` changes. Until T034, T035 pass. Depends on T039, T040. — Model: Sonnet
- [X] T042 [US2] Regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts` (`ArticleRefusal`, `ArticleEan`); `npm run api:check` and the contract test pass. — Model: Haiku
- [X] T043 [P] [US2] Create `frontend/src/sections/articles/ean.ts` until T036 passes. — Model: Haiku
- [X] T044 [US2] Implement `frontend/src/sections/articles/EanListField.tsx` (+ CSS module), add its texts to `frontend/src/i18n/de.ts`, plug it into `ArticleFormPage.tsx` (sends `eans` and `generateCustomEan`), and show EANs on `ArticleDetailsPage.tsx`, until T037 passes; then run T038. Depends on T043. — Model: Haiku

**Checkpoint**: US1 + US2 work: articles with validated, unique EANs and one custom EAN.

---

## Phase 5: User Story 3 — Browse, filter and search the article list (Priority: P3)

**Goal**: "Artikelliste": server-paged table (50 per page) with search (name or EAN), quick filters, switch, counts, address state.

**Independent Test**: With 120 articles from two vendors and three categories (some deactivated), check the total, page 1 of 3, paging, each quick filter, search by name and EAN, the switch, "Filter zurücksetzen", and that "Zurück" from a details page restores filters and page.

### Tests for User Story 3 (write first, must fail)

- [X] T045 [P] [US3] Unit tests `backend/tests/Kilian.Api.UnitTests/Articles/ArticleQueryTests.cs` (research R4) for parsing the query string of `listArticles`: defaults (`status=active`, `page=1`); `q` trimmed, max 200; `name` split into words, more than 10 → `name: tooManyWords`; GUIDs for `vendorId`/`categoryId`; prices `invalidNumber`, `outOfRange`, from > to → `rangeReversed` on the `…From` field; `status` other than `active|inactive|all` → `invalidValue`; `page` < 1 or not a number → `invalidNumber`/`outOfRange`. (`ean`, `buyingPrice*` are added in US5.) — Model: Haiku
- [X] T046 [US3] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Articles/ListArticlesTests.cs`: seed 120 articles (helper in `ArticleApi.cs`, direct `DbContext` inserts for speed, with history-free rows allowed in tests); response shape `ArticlePage` (`pageSize` 50, `pageCount`, `matchCount`, `totalCount` = all articles any status); sort by name ignoring capitalisation then article number; `page` beyond last → last page; `q` matches name substring ignoring case and EAN digit substring, a 13-digit `q` matches exactly; `name` words in any order; `vendorId`; `categoryId` of a leaf and of a parent (includes subcategories); selling price range inclusive and open-ended; `status` active/inactive/all; combinations are AND; every 400 code of T045 end to end; `listArticles` added to `ArticleAuthorizationTests.cs` (User and Admin allowed). — Model: Haiku
- [X] T047 [P] [US3] Vitest tests `frontend/tests/unit/articles/articleQuery.test.ts` for `frontend/src/sections/articles/articleQuery.ts`: criteria ⇄ `URLSearchParams` round trip with the list keys of [ui-routes](./contracts/ui-routes.md#routes) (`q`, `name`, `vendorId`, `categoryId`, `sellingPriceFrom`, `sellingPriceTo`, `inactive=1`, `page`); invalid or unknown values dropped; mapping to API parameters (`inactive=1` → `status=all`, else `status=active`); a criteria change resets `page`. — Model: Haiku
- [X] T048 [P] [US3] Vitest + axe tests `frontend/tests/unit/articles/Pagination.test.tsx`: hidden for one page; "Zurück"/"Weiter" disabled at the ends; page numbers first, last, current ± 1 with "…"; `nav` `aria-label` "Seitennavigation"; `aria-current="page"`; 44 × 44 targets; keyboard operable. — Model: Haiku
- [X] T049 [US3] Vitest + axe tests `frontend/tests/unit/articles/ArticleListPage.test.tsx`: toolbar parts and order of the UI contract; debounced search (300 ms, fake timers) with the previous request aborted; quick filters (vendor and category selects include deactivated items marked "(deaktiviert)", category select includes parents); switch; "Filter zurücksetzen" only when a criterion is set; add link only with `articles.edit`; count line texts ("38 von 120 Artikeln", "120 Artikel", "1 Artikel") in a polite `role="status"`; table columns and widths, name link, badges, "(deaktiviert)" suffix for vendor/category; states (loading, error + retry, empty with link, no matches with reset, only deactivated); address state: changing filters updates the query string with `replace`, mounting with a query string restores it; paging moves focus to the count line; phone: "Filter (n)" disclosure with `aria-expanded`/`aria-controls`; zero axe violations. — Model: Haiku
- [X] T050 [P] [US3] Performance test `frontend/tests/unit/articles/ArticleListPage.performance.test.tsx` (pattern: `frontend/tests/unit/vendors/VendorsPage.performance.test.tsx`): rendering a full page of 50 rows and switching pages stays within the budget used there; typing a 10-character search sends exactly one request after the debounce. — Model: Haiku
- [X] T051 [P] [US3] E2E `frontend/tests/e2e/articles-us3-list.spec.ts`, `phone` and `desktop`: seed 120 articles through the API; the Independent Test above, including reload and "Zurück" from a details page; axe and overflow check. — Model: Haiku

### Implementation for User Story 3

- [X] T052 [US3] Create `backend/src/Kilian.Api/Articles/ArticleQuery.cs` (parsing until T045 passes) and `backend/src/Kilian.Api/Articles/ArticlePage.cs` (response record). — Model: Haiku
- [X] T053 [US3] Implement `GET /api/articles` (`listArticles`, `articles.view`) in `backend/src/Kilian.Api/Articles/ArticleEndpoints.cs` with the filter builder of research R4: `string.Contains` for name and words (EF escapes wildcards; collation CI), EAN conditions as `Any()` subqueries on `ArticleEans`, 13-digit `q` as equality, parent category expanded to its subcategory ids, `OrderBy(Name).ThenBy(ArticleNumber)`, `Skip/Take(50)` with page clamping, `matchCount` and `totalCount` as separate `CountAsync`, vendor name and category display name projected in the same query (no N+1); OpenAPI parameters as in the contract. Until T046 passes. — Model: Sonnet
- [X] T054 [US3] Regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts`; `npm run api:check` and the contract test pass. — Model: Haiku
- [X] T055 [P] [US3] Create `frontend/src/sections/articles/articleQuery.ts` until T047 passes. — Model: Haiku
- [X] T056 [P] [US3] Create `frontend/src/sections/articles/Pagination.tsx` (+ CSS module) until T048 passes. — Model: Haiku
- [X] T057 [US3] Create `frontend/src/sections/articles/useArticleList.ts` (query string ⇄ criteria via `useSearchParams`, `replace` while typing, 300 ms debounce, `AbortController`, returns page data, loading and error), `frontend/src/sections/articles/ArticleTable.tsx` (columns by prop: `list` | `search`) and `frontend/src/sections/articles/ArticleFilters.tsx` (quick filters + phone disclosure). Depends on T055. — Model: Sonnet
- [X] T058 [US3] Implement `frontend/src/sections/articles/ArticleListPage.tsx` (+ CSS module) with the toolbar (reuse `frontend/src/components/ListToolbar.tsx` where it fits), count line, `ArticleTable`, `Pagination`, states and texts (add to `frontend/src/i18n/de.ts`), until T049 and T050 pass; then run T051. Depends on T056, T057. — Model: Sonnet

**Checkpoint**: US1–US3 work: articles can be created and found among thousands.

---

## Phase 6: User Story 4 — View, edit, deactivate, reactivate and delete an article (Priority: P4)

**Goal**: Edit page (same form), status changes and Admin-only delete from the list row and the details page, with history and optimistic concurrency.

**Independent Test**: Open an article, change name, EK and VK in one save and remove an EAN → one history entry with four lines; deactivate and reactivate; as User no delete; as Admin delete → EAN becomes free.

### Tests for User Story 4 (write first, must fail)

- [X] T059 [P] [US4] Extend `backend/tests/Kilian.Api.UnitTests/Articles/ArticleHistoryTests.cs`: `Changed` lists only changed fields, EAN diff as one `ean` change per added (`old: null`) and removed (`new: null`) EAN; no-op → empty; `Deactivated`/`Reactivated` with `isActive`; `Deleted` all fields with `new: null`, EANs included. — Model: Haiku
- [X] T060 [US4] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Articles/UpdateArticleTests.cs`: `PUT /api/articles/{id}` 404 → 428 → 412 order; full replacement incl. EAN list (removed EANs freed); unchanged deactivated vendor/category kept, changed ones must be active (leaf) → 409 codes; no-op → 200, same ETag, no history; **EAN-only change bumps the ETag** (research R7); one `Changed` entry listing every changed field; `generateCustomEan` on update; all US1/US2 validation codes apply. — Model: Haiku
- [X] T061 [US4] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Articles/ArticleActiveAndDeleteTests.cs`: `PUT /api/articles/{id}/active` (`isActive` required, same status → 200 without history, 404/428/412), `Deactivated`/`Reactivated` entries; `DELETE /api/articles/{id}` → 204, its EANs can be assigned to another article, the custom EAN number is not generated again, history still readable (`Deleted` entry), 404/428/412; extend `ArticleAuthorizationTests.cs`: `PUT`, `PUT …/active` allowed for User and Admin, `DELETE` **403 for User**, 204 for Admin. — Model: Haiku
- [X] T062 [US4] Vitest + axe tests `frontend/tests/unit/articles/ArticleFormPage.edit.test.tsx` (pattern: `frontend/tests/unit/vendors/VendorFormDialog.edit.test.tsx`): loads the article (values, EANs, ETag); title "{name} bearbeiten"; back link; VK never changes automatically, suggestion and "Vorschlag übernehmen" shown; a current deactivated vendor/category listed selected with "(deaktiviert)"; save sends `If-Match`, navigates to the details page with "Artikel „{name}“ wurde gespeichert."; 412 → warning and reload with current values; 404 → list with "Der Artikel existiert nicht mehr."; zero axe violations. — Model: Haiku
- [X] T063 [P] [US4] Vitest + axe tests `frontend/tests/unit/articles/ArticleActions.test.tsx` covering the list rows and the details page header: edit (link to the edit page), deactivate/reactivate with `ConfirmDialog` texts of the UI contract and status bar messages, delete only with `articles.delete` (danger tone, "Endgültig löschen"; from details back to the list with the message); 412 → conflict warning and refresh; 404 → gone; focus handling as the vendor page; the actions column is 13 rem with delete and 9.5 rem without; zero axe violations. — Model: Haiku
- [X] T064 [P] [US4] E2E `frontend/tests/e2e/articles-us4-edit-status-delete.spec.ts`, `phone` and `desktop`: the Independent Test above, as User and as Admin; a second browser context for the 412 conflict on the edit page; axe and overflow check. — Model: Haiku

### Implementation for User Story 4

- [X] T065 [US4] Complete `Changed`/`Deactivated`/`Reactivated`/`Deleted` in `backend/src/Kilian.Api/Articles/ArticleHistory.cs` until T059 passes. — Model: Haiku
- [X] T066 [US4] Implement `PUT /api/articles/{id}` (`updateArticle`, `articles.edit`), `PUT /api/articles/{id}/active` (`setArticleActive`, `articles.edit`) and `DELETE /api/articles/{id}` (`deleteArticle`, `articles.delete`) in `backend/src/Kilian.Api/Articles/ArticleEndpoints.cs`: `Preconditions` order, locked reads only for changed references, EAN set replacement with the US2 rules, mark the article `Modified` whenever anything changes so the rowversion bumps, no-op detection, history in the same transaction, OpenAPI metadata per contract. Until T060, T061 pass. — Model: Sonnet
- [X] T067 [US4] Regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts`; `npm run api:check` and the contract test pass. — Model: Haiku
- [X] T068 [US4] Add edit mode to `frontend/src/sections/articles/ArticleFormPage.tsx` (load via `frontend/src/api/useResourceApi.ts`, `If-Match`, conflict/gone handling) and the texts to `frontend/src/i18n/de.ts`, until T062 passes. — Model: Haiku
- [X] T069 [US4] Add the row actions to `frontend/src/sections/articles/ArticleTable.tsx` (list mode only) and the header actions to `frontend/src/sections/articles/ArticleDetailsPage.tsx` with `RowActionButton` and `ConfirmDialog`, confirmation texts in `frontend/src/i18n/de.ts`, and the `ean` lines "EAN hinzugefügt: …" / "EAN entfernt: …" (+ " (eigene EAN)") in `frontend/src/sections/articles/articleHistory.ts`, until T063 passes; then run T064. — Model: Haiku

**Checkpoint**: US1–US4 work: full article maintenance.

---

## Phase 7: User Story 5 — Advanced search (Priority: P5)

**Goal**: "Erweiterte Suche": any combination of name words, vendor, category, selling and buying price ranges, EAN pattern with `?`, status; result table with count.

**Independent Test**: "rot kerze" finds "Stumpenkerze rot"; vendor + EK 2–5; category + "Deaktiviert"; EAN "400638?33393?" finds "4006381333931"; "von" > "bis" refused; back from a result restores the search.

### Tests for User Story 5 (write first, must fail)

- [X] T070 [P] [US5] Extend `backend/tests/Kilian.Api.UnitTests/Articles/ArticleQueryTests.cs`: `buyingPriceFrom`/`buyingPriceTo` with the same rules as selling price; `ean` pattern "only digits and `?`, 1–13 characters" else `ean: invalidPattern`. — Model: Haiku
- [X] T071 [US5] Extend `backend/tests/Kilian.Api.IntegrationTests/Articles/ListArticlesTests.cs`: buying price range; `ean=400638?33393?` finds "4006381333931" and not "4006381333932…"-like near misses; partial `ean=333931` finds every EAN containing it; `?` matches exactly one digit; combinations with name words, vendor, parent category and `status=inactive`. — Model: Haiku
- [X] T072 [US5] Vitest + axe tests `frontend/tests/unit/articles/ArticleSearchPage.test.tsx`: form fields, labels, hints and radio group "Alle/Aktiv/Deaktiviert" (default "Alle") of the UI contract; Enter submits; client validation messages; "Suchen" writes the criteria and `run=1` into the query string and shows `h2` "Ergebnis" with "{n} Artikel gefunden" / "Kein Artikel gefunden." and focus on the heading; result table columns Name, Lieferant, Kategorie, EK netto, VK brutto, Status (text), no actions; pagination; "Zurücksetzen" clears form and results; mounting with a query string restores and runs the search; zero axe violations. — Model: Haiku
- [X] T073 [P] [US5] E2E `frontend/tests/e2e/articles-us5-search.spec.ts`, `phone` and `desktop`: the Independent Test above; axe and overflow check. — Model: Haiku

### Implementation for User Story 5

- [X] T074 [US5] Add `buyingPriceFrom`, `buyingPriceTo` and `ean` to `backend/src/Kilian.Api/Articles/ArticleQuery.cs` and the filter builder in `ArticleEndpoints.cs` (`ean`: map `?` to `_` and use `EF.Functions.Like(e.Ean, "%" + pattern + "%")` on `ArticleEans`, only after validation guarantees digits and `?`), OpenAPI parameters per contract; regenerate `openapi.json` and `schema.d.ts`. Until T070, T071 pass. — Model: Haiku
- [X] T075 [US5] Implement `frontend/src/sections/articles/ArticleSearchPage.tsx` (+ CSS module, two-column grid from 768 px) reusing `useArticleList.ts` (search mode with `run=1`), `ArticleTable` (`search` columns) and `Pagination`; texts in `frontend/src/i18n/de.ts`. Until T072 passes; then run T073. — Model: Haiku

**Checkpoint**: US1–US5 work.

---

## Phase 8: User Story 6 — Active article counts for vendors and categories (Priority: P6)

**Goal**: "Aktive Artikel" columns and details items on vendors and categories; `hasArticles` refusals enforced.

**Independent Test**: With articles (some deactivated), the vendor and category lists show active counts (parents = sum); deactivating an article lowers the count; deleting a vendor or category with articles, or adding a subcategory beneath a leaf with articles, is refused with the count.

### Tests for User Story 6 (write first, must fail)

- [X] T076 [P] [US6] Integration tests `backend/tests/Kilian.Api.IntegrationTests/Articles/ArticleCountsTests.cs`: `GET /api/vendors` and `GET /api/vendors/{id}` carry `activeArticleCount` (12 active + 3 inactive → 12); `GET /api/categories` and `GET /api/categories/{id}` carry it, parent = sum of subcategories; deactivating an article lowers it. — Model: Haiku
- [X] T077 [P] [US6] Extend `backend/tests/Kilian.Api.IntegrationTests/Vendors/DeleteVendorTests.cs` and `backend/tests/Kilian.Api.IntegrationTests/Categories/CategoryTests.cs`: deleting a vendor or a category with articles (any status) → 409 `code: hasArticles` with `count`; adding a subcategory beneath a leaf with articles → 409 `hasArticles`; after deleting all articles the deletion succeeds. Update the expectation of case (c) in `ArticleReferenceRaceTests.cs` (T019) accordingly. — Model: Haiku
- [X] T078 [P] [US6] Extend `frontend/tests/unit/vendors/VendorsPage.delete.test.tsx`, a vendor list test, `frontend/tests/unit/vendors/VendorDetailsPage.test.tsx`, `frontend/tests/unit/categories/CategoriesPage.test.tsx` and `frontend/tests/unit/categories/CategoryDetailsPage.test.tsx`: column "Aktive Artikel" (8 rem, right-aligned, `tabular-nums`, `data-label` on cards) in the right position; details item "Aktive Artikel"; the three `hasArticles` messages of the UI contract (singular for 1); zero axe violations. — Model: Haiku
- [X] T079 [P] [US6] E2E `frontend/tests/e2e/articles-us6-counts.spec.ts`, `phone` and `desktop`: the Independent Test above as Admin; axe and overflow check. — Model: Haiku

### Implementation for User Story 6

- [X] T080 [US6] Add `activeArticleCount` to `backend/src/Kilian.Api/Vendors/VendorResponse.cs` / `VendorDetails.cs` and the vendor list/read queries in `VendorEndpoints.cs` (grouped subquery, no N+1); at the marked place in `DeleteVendor` count articles and refuse with 409 `MasterDataRefusal` `code: hasArticles`, `count`, and map FK error 547 to the same refusal; update `deleteVendor` OpenAPI metadata (+ 409) and add the 409 response to `specs/002-vendor-management/contracts/openapi.yaml`. Until the vendor parts of T076, T077 pass. — Model: Haiku
- [X] T081 [US6] Add `activeArticleCount` (parents: sum over subcategories) to `backend/src/Kilian.Api/Categories/CategoryResponse.cs` and the list/read queries in `CategoryEndpoints.cs`; at the two places marked "Article feature (research R12)" refuse with `hasArticles` (delete; add subcategory beneath a leaf, with the parent row read by `RowLocks` as already done), and map FK 547 on delete. Until the category parts of T076, T077 pass. — Model: Sonnet
- [X] T082 [US6] Regenerate `backend/src/Kilian.Api/openapi.json` and `frontend/src/api/schema.d.ts`; `npm run api:check` and the contract test (now merging 001–004, with the redefined `Vendor`, `Category`, `MasterDataRefusal`, `HistoryChange`, `HistoryEntry`, `Permission`) pass. — Model: Haiku
- [X] T083 [US6] Add the column and details item to `frontend/src/sections/admin/vendors/VendorList.tsx`, `VendorDetailsPage.tsx`, `frontend/src/sections/admin/categories/CategoryTree.tsx`, `CategoryDetailsPage.tsx`; handle `hasArticles` in the vendor delete and the category delete / add-subcategory flows (`frontend/src/api/useResourceApi.ts` result kind `hasArticles` with `count`); texts in `frontend/src/i18n/de.ts`. Until T078 passes; then run T079. — Model: Haiku

**Checkpoint**: All six stories work.

---

## Phase 9: Polish & Cross-Cutting Concerns

- [X] T084 [P] Amend `.specify/memory/design-guidelines.md` to 1.5.0 (research R11) with: server-paged list (count line, pagination, address state, filter toolbar and its phone disclosure), the form page (max width 40 rem, same field/error rules as the form dialog, used when a form needs its own address or a variable list), the EAN list field, euro formatting (`formatEuro`), and the "Aktive Artikel" column; add the changelog entry and the reference files under `frontend/src/sections/articles/`. — Model: Haiku
- [X] T085 [P] Review `frontend/src/sections/articles/` and the changed vendor/category files for user-facing strings outside `de.ts` and for English text; confirm every new unit and E2E test runs axe. — Model: Haiku
- [ ] T086 [P] Verify the personal-data and logging rules (Principles III/IV) with tests in `backend/tests/Kilian.Api.IntegrationTests/Articles/ArticlePrivacyAndLoggingTests.cs` (pattern: `Categories/NewKindsPrivacyAndLoggingTests.cs`): `ActorId` never serialized; one log line per action with `EanCount`/`Code`; no names or EANs in logs. — Model: Haiku
- [ ] T087 Performance check per [quickstart.md](./quickstart.md) scenario 10: write a throwaway Python script in the scratchpad (run in `docker.io/library/python:3`) that generates SQL for 50.000 articles over 20 vendors and 100 leaf categories with 100.000 EANs; load it into the local `kilian-sql` database; time the listed requests with `curl -w '%{time_total}'` in a container; record the numbers in the PR description; if a goal (SC-002 < 1 s, SC-003 < 200 ms, SC-006 < 2 s) is missed, inspect the query plan and adjust indexes or the query shape in a separate commit; drop the seeded rows afterwards. Do not commit the script or the data. — Model: Sonnet
- [ ] T088 Run the full validation from [quickstart.md](./quickstart.md) and `CLAUDE.md` "Before submitting a PR": backend tests with `KILIAN_TEST_SQL`, frontend `npm ci && npm test && npm run lint && npm run api:check`, `dotnet ef migrations has-pending-model-changes`, `podman build -t kilian:ci .`, Playwright E2E (all suites) with the matching `mcr.microsoft.com/playwright` image against the image as in the CI `image-e2e` job, and manual scenarios 1–12; fix failures. Afterwards `git status` shows no `bin/`, `obj/`, `node_modules/`, `dist/`; remove the containers, network and volumes you created. — Model: Sonnet

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: none.
- **Foundational (Phase 2)**: depends on T001; blocks every story. Internal order: T002–T004 (tests, parallel) → T005, T006, T007 (parallel) → T008 → T009 → T010; frontend T011 → T012; T013, T014 any time in Phase 2.
- **US1 (Phase 3)**: after Phase 2.
- **US2 (Phase 4)**: after US1's backend (T027) and form (T031), which it extends.
- **US3 (Phase 5)**: after Phase 2 and T027 (tests create articles through the API); independent of US2 except that EAN search tests need EANs: seed them directly in the database if US2 is not done yet.
- **US4 (Phase 6)**: after US1 (form, details) and US3 (row actions live in `ArticleTable`); its EAN parts after US2.
- **US5 (Phase 7)**: after US3 (query builder, `useArticleList`, `ArticleTable`, `Pagination`).
- **US6 (Phase 8)**: after T027 (articles exist); independent of US2–US5.
- **Polish (Phase 9)**: after all stories.

### User Story Dependencies

```text
Phase 2 ──► US1 (create, details) ──► US2 (EANs) ───────────────┐
                │                                               ├──► US4 (edit, status, delete)
                ├──► US3 (list) ──────────────────────────────── ┤
                │         └──► US5 (advanced search)
                └──► US6 (counts, hasArticles)
```

Each story stays independently testable: its tests seed vendors, categories and articles through the API or the `DbContext`.

### Within Each User Story

- Tests first and failing → inputs/history/responses/helpers → endpoint handlers → regenerate `openapi.json`/`schema.d.ts` → pure frontend helpers → components → page → E2E.

### Parallel Opportunities

- Phase 2: T002–T004 together; T005–T007 together; T013, T014 alongside.
- In each story, every [P] test task runs together, then the [P] building blocks (e.g. US1: T024, T025, T026, T029).
- After US1: US3 and US6 can run in parallel with US2 (different files), observing the shared-file rule (`ArticleEndpoints.cs`, `openapi.json`, `schema.d.ts`, `de.ts`, `routes.tsx` one task at a time).

---

## Parallel Example: User Story 1

```bash
# Tests together (Haiku: T015, T016, T017, T020, T022, T023; then T018, T021; Sonnet: T019):
Task: "Unit ArticleInputTests.cs"                 # Haiku
Task: "Unit ArticleHistoryTests.cs"               # Haiku
Task: "Integration ArticleAuthorizationTests.cs"  # Haiku
Task: "Vitest priceSuggestion.test.ts"            # Haiku
Task: "Vitest ArticleDetailsPage.test.tsx"        # Haiku
Task: "E2E articles-us1-create.spec.ts"           # Haiku

# Then the building blocks together (all Haiku):
Task: "ArticleInput.cs"  Task: "ArticleHistory.cs"  Task: "ArticleResponse.cs + ArticleDetails.cs"  Task: "priceSuggestion.ts"
```

## Parallel Example: User Story 3

```bash
Task: "Unit ArticleQueryTests.cs"            # Haiku
Task: "Vitest articleQuery.test.ts"          # Haiku
Task: "Vitest Pagination.test.tsx"           # Haiku
Task: "Vitest ArticleListPage.performance"   # Haiku
Task: "E2E articles-us3-list.spec.ts"        # Haiku
# then: ArticleQuery.cs, articleQuery.ts, Pagination.tsx (Haiku) → T053 list endpoint, T057 hook/table (Sonnet)
```

---

## Implementation Strategy

### MVP First (User Story 1 only)

1. Phase 1 (baseline) and Phase 2 (permissions, migration, section shell).
2. Phase 3: create and view articles with the price suggestion.
3. **Stop and validate** with the US1 Independent Test and quickstart scenarios 1–3.

### Incremental Delivery

1. Setup + Foundational → section visible to Users.
2. US1 create → validate → demo (MVP).
3. US2 EANs → validate (SC-004).
4. US3 list → validate (SC-002 shape; timing in T087).
5. US4 edit, status, delete → validate.
6. US5 advanced search → validate.
7. US6 counts and `hasArticles` → validate.
8. Polish: guidelines, privacy/logging, performance check, full quickstart run, then the PR.

### Model budget

- 88 tasks: **72 Haiku**, **16 Sonnet**, **0 Opus**.
- Sonnet only for: T003 (schema constraint tests), T008–T009 (EF model and migration), T019, T035 (race tests), T027, T041, T053, T066, T081 (handlers with transactions, locks or the query builder), T040 (sequence handling), T031, T057, T058 (form page, list hook and list page, which set new UI patterns), T087 (performance), T088 (final validation).

## Notes

- [P] tasks = different files, no dependencies on incomplete tasks.
- Commit after each task or logical group; stop at any checkpoint to validate the story on its own.
- The migration is additive; rollback by image alone stays possible (research R2).
