# Feature Specification: Application Foundation (Sign-in, Roles, Navigation Shell)

**Feature Branch**: `feat/app-foundation`

**Created**: 2026-10-27

**Status**: Draft

**Input**: User description: "I want to build the foundation for kilian, a stock-keeping application for our small business focused on gifts and decoration. The web application should be responsive and possible to use on both web and mobile. Accessing the frontend requires a sign-in (no unauthenticated access) and so does the API. I want there to be two roles for now - Admin and User. The Admin should always have access to all functions while the user's access will be decided as features are added. For the design, I want a header bar with the main menu tabs and then a sidebar on the left for the actions within the different sections. The user interface needs to be in german, the API and DB terms should be kept english. For now, I want three sections: "Start", "Artikelverwaltung" and "Admin" all with empty sidebars."

## Clarifications

### Session 2026-10-27

- Q: Should Users see "Artikelverwaltung" now? → A: No. Users see only "Start" for now; each section opens to Users once a feature first grants them a function there.
- Q: Which logo file should the header use? → A: Superseded by "Which logo files are final?" below; an 8048 × 2474 px original was planned at first.
- Q: What colour should the header bar be? → A: Off-white header with dark-brown text; the active tab is marked in rust; the sidebar uses a slightly darker neutral tone.
- Q: What accessibility standard should the interface meet? → A: WCAG 2.1 AA.
- Q: How should the header be arranged on a phone? → A: One row, with an icon-only logo (the "K" tile) next to the tabs; this requires an icon version of the logo.
- Q: Which logo files are final? → A: `assets/logo/kilian-logo.png` (1562 × 362 px, ≈ 4.3 : 1, already trimmed) for the header and `assets/logo/kilian-icon.png` (287 × 287 px, square) for phones.
- Q: How large may the logo images delivered to the browser be? → A: The supplied files are source masters only; the browser receives copies scaled to at most twice their displayed size, together under 50 KB, and cached so they are not downloaded again on every visit.
- Q: May the application's static files be downloadable before sign-in? → A: Yes (confirmed again with the token decision below). Only content and data must be protected; the static code, styles and logo contain no data.
- Q: Must kilian stay movable to the business's own server later? → A: Yes. It must be possible to self-host the application later without rewriting it; it runs in Azure for now (research R6, R9).
- Q: Is a server-side session needed, and how fast must role changes apply? → A: No session; sign-in tokens and their claims are enough. Role changes may take effect only when the token is next renewed (about 90 minutes).

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Sign in before using kilian (Priority: P1)

An employee of the business opens kilian in a browser on a desktop computer or a phone. Because no part of the application is available without signing in, they are taken straight to a sign-in. After signing in successfully they land on the "Start" section. They can sign out again at any time.

**Why this priority**: Every later feature (articles, stock, admin functions) depends on knowing who the person is. Without sign-in, nothing else may be released, since there is no unauthenticated access to the application or its data.

**Independent Test**: Open the application while signed out, check that no content is shown before sign-in, sign in with a valid account, land on "Start", sign out, and check that the application is closed again.

**Acceptance Scenarios**:

1. **Given** a person who is not signed in, **When** they open any address of the application (including a direct link to a section), **Then** they are sent to the sign-in and see no application content.
2. **Given** a person with a valid account, **When** they sign in successfully, **Then** they reach the section they originally requested, or "Start" if none was requested.
3. **Given** a signed-in person, **When** they choose "Abmelden" (sign out), **Then** their session ends and opening the application again requires a new sign-in.
4. **Given** a client that is not signed in (for example, a direct call to the application's data interface without credentials), **When** it requests any data or action, **Then** the request is rejected and no data is returned.
5. **Given** a person whose session has expired, **When** they interact with the application, **Then** they are asked to sign in again and do not see data from the expired session's requests.

---

### User Story 2 - Navigate the application shell on desktop and mobile (Priority: P2)

A signed-in person sees a header bar with the main menu tabs "Start", "Artikelverwaltung" and "Admin" (as far as their role allows). Selecting a tab opens that section. Each section has a sidebar on the left that will hold that section's actions; for now all sidebars are empty. On a phone the same structure is usable without horizontal scrolling: the sidebar is out of the way by default and can be opened when needed. All visible text is in German.

**Why this priority**: The shell is the frame into which every future feature is placed. Once sign-in exists it delivers immediate value as the stable, consistent structure that later features extend.

**Independent Test**: Sign in as an Admin on a desktop browser and on a phone-sized screen, switch between all three sections, and check the header tabs, the active-tab highlighting, the (empty) sidebar per section, and that all labels are German.

**Acceptance Scenarios**:

1. **Given** a signed-in Admin on a desktop-sized screen, **When** the application loads, **Then** a header bar shows the tabs "Start", "Artikelverwaltung" and "Admin", the current tab is visibly highlighted, and a left sidebar for the current section is visible.
2. **Given** a signed-in person, **When** they select a different tab, **Then** that section opens, its tab is highlighted, and the sidebar shows the content belonging to that section (currently empty).
3. **Given** a signed-in person on a phone-sized screen (width of 360 px and up), **When** they use the application, **Then** the header is a single row showing the icon-only logo, the tabs, a sidebar control and a user menu (containing the name and sign-out); all tabs remain reachable, the page needs no horizontal scrolling, and the sidebar opens and closes via its control.
4. **Given** a signed-in person, **When** they look at any visible text (tabs, buttons, messages, page titles), **Then** it is in German.
5. **Given** a signed-in person, **When** they reload the page or use the browser's back/forward buttons, **Then** they remain in, or return to, the matching section.
6. **Given** a signed-in person, **When** they look at the header, **Then** they can see who is signed in and find the sign-out action.

---

### User Story 3 - Role-based access with Admin and User (Priority: P3)

Every person who can sign in has one of two roles: Admin or User. An Admin always has access to every section and every function in the application, including functions added later. A User only has access to what is explicitly granted to the User role. Sections and functions a person may not use are not offered to them, and attempts to reach them directly are refused, both in the interface and in the data interface.

**Why this priority**: The role model must exist before features that need permissions are added, but with empty sections its visible impact today is limited to the visibility of the "Admin" section.

**Independent Test**: Sign in once with an Admin account and once with a User account; check which tabs each sees, and check that a User who enters the address of the "Admin" section directly (or calls the data interface for an admin-only function) is refused.

**Acceptance Scenarios**:

1. **Given** a signed-in Admin, **When** they view the header, **Then** they see and can open "Start", "Artikelverwaltung" and "Admin".
2. **Given** a signed-in User, **When** they view the header, **Then** they see only "Start"; "Artikelverwaltung" and "Admin" are not shown.
3. **Given** a signed-in User, **When** they open the address of the "Admin" or "Artikelverwaltung" section directly, **Then** they see a German message that they lack permission ("Kein Zugriff") and no Admin content.
4. **Given** a signed-in User, **When** their client calls an admin-only function of the data interface, **Then** the request is refused as forbidden and no data is returned or changed.
5. **Given** a person who can authenticate but has no role assigned in kilian, **When** they sign in, **Then** they see a German message explaining that their account has not been enabled for kilian, and they cannot reach any section.
6. **Given** a person whose role has been changed (for example, from Admin to User), **When** they next sign in or their session is refreshed, **Then** their access reflects the new role.

---

### Edge Cases

- A person opens a link to a section they are not allowed to see: they get the "Kein Zugriff" message rather than an empty page or an error page.
- A person opens an address that does not exist in the application: they see a German "Seite nicht gefunden" page with a way back to "Start".
- Sign-in fails or is cancelled: the person stays outside the application and sees a German explanation with the option to try again.
- The session expires while a page is open: the next interaction leads to sign-in rather than showing stale data or a technical error.
- The connection to the server is lost: the person sees a German, non-technical error message instead of raw technical details.
- The screen is rotated or resized between phone and desktop width: the layout adapts without losing the current section.
- The logo image cannot be loaded: the header shows the text "kilian" in its place, and the layout does not shift.
- A section's sidebar has no actions yet: the sidebar is shown as an empty area (on mobile, its toggle may be hidden) without placeholder errors.
- A role is withdrawn while the person is signed in: at the latest when their session is refreshed, they lose access; the data interface enforces the current role on every request.

## Requirements *(mandatory)*

### Functional Requirements

**Sign-in and access**

- **FR-001**: The system MUST require sign-in before showing any application content or data. Before sign-in, a person sees at most a neutral loading indicator while being forwarded to sign-in. The application's static files (code, styles, logo) MAY be delivered without sign-in, as they contain no business or personal data.
- **FR-002**: The system MUST reject every request to its data interface that does not come from a signed-in person, without returning data.
- **FR-003**: The system MUST let signed-in people sign out, ending their session.
- **FR-004**: The system MUST return a person to the section they originally requested after successful sign-in, or to "Start" if none was requested.
- **FR-005**: The system MUST use the business's managed identity provider for sign-in and MUST NOT store passwords itself.
- **FR-006**: Only accounts that the business has explicitly enabled for kilian MUST be able to use it; there is no self-registration.

**Roles and permissions**

- **FR-007**: The system MUST support exactly two roles: Admin and User. Every enabled account MUST have exactly one of them.
- **FR-008**: An Admin MUST have access to all sections and functions, including any added in the future, without further configuration.
- **FR-009**: A User MUST have access only to sections and functions explicitly granted to the User role; anything not granted is denied (deny by default).
- **FR-010**: The system MUST enforce permissions in the data interface for every request, independently of what the interface shows.
- **FR-011**: The interface MUST hide tabs and actions that the signed-in person is not allowed to use.
- **FR-012**: The "Admin" section MUST be accessible to Admins only.
- **FR-013**: The "Start" section MUST be accessible to both Admins and Users.
- **FR-014**: In this feature, "Artikelverwaltung" MUST be accessible to Admins only. A section MUST become visible to Users only once a feature grants the User role at least one function in it.
- **FR-015**: A person who can authenticate but has no role in kilian MUST see an explanatory message and MUST NOT reach any section.

**Navigation shell and layout**

- **FR-016**: The interface MUST show a header bar with the main menu tabs "Start", "Artikelverwaltung" and "Admin" (subject to permissions), with the active tab visibly marked.
- **FR-017**: Each section MUST have a left sidebar reserved for that section's actions; in this feature all three sidebars are empty.
- **FR-018**: The header MUST show the name of the signed-in person and offer the sign-out action.
- **FR-019**: Each section MUST have its own address so it can be bookmarked, reloaded, and reached with the browser's back/forward buttons.
- **FR-020**: The layout MUST be usable on screens from 360 px wide (phones) up to large desktop monitors without horizontal page scrolling. On phone-sized screens the header MUST stay a single row containing the icon-only logo, the tabs, a sidebar control and a user menu with the signed-in name and sign-out; the sidebar MUST be hidden by default and open as a panel via that control. If the tabs do not fit, the tab strip alone MAY scroll sideways.
- **FR-021**: All interactive elements MUST be operable by touch on mobile devices and by mouse and keyboard on desktops.
- **FR-021a**: The interface MUST meet WCAG 2.1 level AA, including text contrast of at least 4.5 : 1 (3 : 1 for large text and interface elements), full keyboard operability with a visible focus indicator, and usability at 200 % zoom. This applies to all colour combinations, including any added colours.
- **FR-022**: The "Start" section MUST show a German welcome that addresses the signed-in person by name.
- **FR-023**: The system MUST show a German "Seite nicht gefunden" page for unknown addresses and a German "Kein Zugriff" page for forbidden ones.

**Language and naming**

- **FR-024**: All text shown to people (labels, messages, page titles, errors) MUST be in German.
- **FR-025**: All names in the data interface and in stored data (fields, operations, role identifiers such as `Admin` and `User`) MUST be in English.

**Branding**

- **FR-026**: The interface MUST use the brand colours from the logo as its primary palette: rust brown rgb(150, 68, 27), off-white rgb(248, 246, 245) and dark brown rgb(46, 29, 20). Additional colours (e.g. for success, warning, error, hover and disabled states) MAY be added where needed and MUST harmonise with this palette.
- **FR-027**: The company logo MUST appear in the upper-left corner of the header bar on every page shown after sign-in, scaled to fit the header height without distortion (original aspect ratio kept).
- **FR-028**: The header logo MUST be the supplied logo file `assets/logo/kilian-logo.png` (1562 × 362 px, aspect ratio ≈ 4.3 : 1), scaled down for display without cropping; it MUST stay sharp on high-density (retina) screens.
- **FR-028a**: On phone-sized screens the header MUST show the supplied icon `assets/logo/kilian-icon.png` (287 × 287 px, square) instead of the full logo, also sharp on high-density screens.
- **FR-028b**: The supplied logo files MUST serve only as source masters. The images delivered to the browser MUST be scaled to at most twice their displayed size (enough for high-density screens), MUST together be smaller than 50 KB, and MUST be cached by the browser so they are not downloaded again on every visit.
- **FR-029**: The header bar MUST have an off-white background with dark-brown text; the active tab MUST be marked in rust brown. The sidebar MUST use a neutral tone slightly darker than the header so the two areas are distinguishable. Rust brown is the accent colour for primary actions.

### Key Entities

- **User account**: A person who may use kilian. Identified through the managed identity provider; kilian keeps only what it needs to show who is signed in (display name and a stable identifier) and their role.
- **Role**: One of `Admin` or `User`. Determines which sections and functions a user account may access. Admin implicitly includes all permissions.
- **Section**: A main area of the application, reachable via a header tab: Start, Artikelverwaltung (article management), Admin. Each has a sidebar and a rule for which roles may access it.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: 100% of data requests tested without sign-in are refused, and no section, name or other application content is displayed to anyone not signed in.
- **SC-002**: 100% of tested attempts by a User to reach Admin-only sections or functions (via the interface or directly) are refused.
- **SC-003**: A returning employee can get from opening the application to the "Start" section in under 30 seconds, including sign-in.
- **SC-004**: Switching between sections takes under 1 second as perceived by the person on a typical office or mobile connection.
- **SC-005**: On screens from 360 px to 1920 px wide, all three sections and the sign-out action are reachable without horizontal scrolling.
- **SC-006**: A review of every screen and message in this feature finds zero English (or untranslated) user-facing text.
- **SC-007**: A first-time employee can find and open each section they are allowed to use without instruction on their first attempt.
- **SC-008**: An accessibility check of every screen in this feature finds zero WCAG 2.1 AA violations.
- **SC-009**: The logo images add less than 50 KB to the first page load and nothing to later page loads while cached.

## Assumptions

- The people using kilian are a small number of employees of the business (well under 50 accounts); no customer-facing access is planned.
- Accounts and their roles are enabled and managed by the business through the managed identity provider's administration for now; managing users from within the "Admin" section is a later feature.
- Sign-in uses the business's managed identity provider, in line with the project constitution: employees sign in with their existing Microsoft 365 work accounts (decided during planning, see research R1).
- Session duration and re-authentication follow the identity provider's standard defaults; role changes take effect within about 90 minutes (when the sign-in token is next renewed) or at the next sign-in.
- "Phone-sized" means narrower than 768 px; from 768 px up, the full logo and the full header are shown.
- The supplied logo files (254 KB and 69 KB) have more resolution than the header needs, so scaled-down copies for display can be made from them; no larger originals are needed.
- Only a light colour scheme is provided; a dark mode is out of scope for this feature.
- German is the only interface language; no language switch is needed.
- The application needs to work in current versions of the common desktop and mobile browsers (Chrome, Edge, Safari, Firefox); offline use is out of scope.
- No articles, stock levels, or other business data are part of this feature; it only establishes sign-in, roles, and the navigation shell.
- Access is not restricted to the shop network; kilian is reachable from anywhere, protected by sign-in.
- kilian runs in Azure for now, but it must remain possible to move it to the business's own server later without rewriting the application.
- Personal data stored is limited to what is needed to identify the signed-in person and their role.
