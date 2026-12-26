# Feature Specification: Tax Rates, Proceeds Accounts and Categories (Steuersätze, Erlöskonten, Kategorien)

**Feature Branch**: `claude/speckit-specify-796d70`

**Created**: 2026-10-28

**Status**: Draft

**Input**: User description: "The next feature is about categories and proceeds accounts. As well as taxes. So from an implementation side, very similar to vendors, in terms of layout and structure and so on. So let's start at taxes. There can be multiple tax amounts, which are expressed in percent, which is sales tax in this case. So a tax rate can be created. It cannot be changed. It cannot be updated. It can be deleted if nothing references it anymore. A tax category does not have any names, descriptions, or anything. It's just a percentage that can be selected further down the line. The next thing we have is proceeds accounts. A proceeds account is a four-digit number that has to start with four. So anything between 4,000 and 4,999 is valid. It has a name in addition, and it also has a tax rate assigned. In this case, the number is not editable. The name can change. The tax rate can also not change. So the name is the only thing that can change. And finally, we have categories. So each category has a name and references a proceeds account. Categories can be nested up to one level deep. So a category can have a parent. It can have a child or multiple childs, but not both. If a category is a parent, then it is not available for selection for articles down the line. Articles can only be assigned to a leaf category. On categories, the name can change. The proceeds account can not."

**Note on the input**: The dictated description repeated itself and its first pass said that a category's proceeds account "can as well" change, while the final pass said it "can not". The amendment below settles this: it can be changed.

**Amendment (2026-10-28, after review of the first draft)**:

- Tax rates, proceeds accounts and categories can be deactivated and reactivated. Deactivating a parent category automatically deactivates all of its subcategories; reactivating a subcategory automatically reactivates its parent. The confirmation tells the Admin about these effects.
- Parent categories can be collapsed in the list; buttons above the list collapse or expand all of them, using common icons.
- Relationships on details pages are links (for example from a category to its proceeds account), and every details page has a back button.
- A category's proceeds account can be changed.
- Categories have a display name, "parent name | child name", which the data interface returns and the details page uses as title.
- Tax rates get a details page as well, without an edit function.

## Clarifications

### Session 2026-10-28

- Q: Does a category that has subcategories still need its own proceeds account? → A: Yes, every category has one, including parents. It stays valid when the parent becomes a leaf again, and it is the default for new subcategories.
- Q: Is a new subcategory's proceeds account pre-filled with the parent's account? → A: Yes, if the parent's account is active. The Admin can change it before saving.
- Q: Can a category be moved (its parent changed, or promoted or demoted)? → A: No. The parent is fixed at creation, and a misplaced category is deleted and re-created.
- Q: When a deactivated parent is reactivated, what happens to its deactivated subcategories? → A: They stay deactivated and are reactivated one by one.
- Q: Can a proceeds account whose tax rate is deactivated, or a category whose proceeds account is deactivated, be reactivated? → A: No, it is refused. The tax rate or account must be reactivated first. A deactivated category can instead be given an active account first.

## User Scenarios & Testing _(mandatory)_

The three kinds of master data build on each other: a proceeds account needs a tax rate, and a category needs a proceeds account. The stories are therefore ordered along that chain. All screens follow vendor management ("Lieferanten"): a list in the "Admin" section with a toolbar above the table (search field, "Deaktivierte anzeigen" switch, add button), icon row actions, banded rows, confirmations before deactivating, reactivating and deleting, messages in the status bar at the bottom of the screen, and a details page per item.

### User Story 1 - Maintain tax rates (Priority: P1)

An Admin opens the "Admin" section and chooses "Steuersätze" in the sidebar. They see the sales tax rates the business uses (for example 20 %, 13 % and 10 %). They add a rate by entering a percentage. A rate has no name or description; it is only a percentage. A rate cannot be edited: if a wrong value was entered, the Admin deletes it and adds the correct one, which is possible as long as nothing uses the rate. A rate that is no longer used for new accounts is deactivated instead.

**Why this priority**: Proceeds accounts cannot be created without a tax rate, so tax rates are the foundation of the whole chain and deliver the first usable slice.

**Independent Test**: Sign in as an Admin, open "Steuersätze", add 20 % and 10 %, reload, check both are listed; deactivate 10 % and check it is hidden until "Deaktivierte anzeigen" is switched on; delete it; try to add 20 % again and check it is refused.

**Acceptance Scenarios**:

1. **Given** a signed-in Admin, **When** they open the "Admin" section, **Then** the sidebar offers "Steuersätze", and choosing it shows the list of tax rates.
2. **Given** no tax rates exist yet, **When** the Admin opens "Steuersätze", **Then** they see a German message that no tax rates exist yet and the action to add one.
3. **Given** the Admin is adding a tax rate, **When** they enter "20" and save, **Then** the rate appears in the list as "20 %", active, and a German confirmation is shown.
4. **Given** the Admin is adding a tax rate, **When** they enter "7,5" or "7.5", **Then** the rate is saved and shown as "7,5 %".
5. **Given** the rate 20 % exists (active or deactivated), **When** the Admin adds "20" or "20,00" again, **Then** it is refused with a German message that this tax rate already exists.
6. **Given** the Admin is adding a tax rate, **When** they enter a negative number, a value above 100, more than two decimal places, or something that is not a number, **Then** nothing is saved and a German message explains the problem.
7. **Given** a tax rate exists, **When** the Admin looks at its row or its details page, **Then** there is no edit action; only deactivate (or reactivate) and delete are offered.
8. **Given** an active tax rate used by 3 proceeds accounts, **When** the Admin deactivates it, **Then** the confirmation explains that the rate can no longer be chosen for new proceeds accounts and that the 3 accounts using it keep it unchanged; after confirming, the rate is deactivated.
9. **Given** a tax rate that no proceeds account uses, **When** the Admin chooses "Löschen" and confirms, **Then** the rate is removed and a German confirmation is shown; cancelling the confirmation changes nothing.
10. **Given** a tax rate used by at least one proceeds account, **When** the Admin tries to delete it, **Then** it is not deleted and a German message says how many proceeds accounts still use it and that it can be deactivated instead.

---

### User Story 2 - Maintain proceeds accounts (Priority: P2)

An Admin chooses "Erlöskonten" in the "Admin" sidebar. They see the proceeds accounts, each with its four-digit account number, its name and its tax rate. They add an account by entering a number between 4000 and 4999, a name, and choosing one of the active tax rates. Afterwards only the name can be changed; the number and the tax rate are fixed. An account can be deactivated, so that it can no longer be assigned to categories, and deleted while no category uses it.

**Why this priority**: Categories cannot be created without a proceeds account; accounts tie revenue to the right tax rate for bookkeeping.

**Independent Test**: With tax rates in place, add account 4020 "Erlöse 20 %" with 20 %, rename it, check that number and tax rate cannot be changed, try to add 4020 again and 3999 and 5000, deactivate and reactivate it, and delete it.

**Acceptance Scenarios**:

1. **Given** at least one active tax rate exists, **When** the Admin adds account number "4020", name "Erlöse Handelswaren 20 %" and tax rate 20 %, **Then** the account appears in the list, active, and a German confirmation is shown.
2. **Given** no active tax rate exists, **When** the Admin opens "Erlöskonten", **Then** adding an account is not possible and a German hint says that an active tax rate is needed first, with a link to "Steuersätze".
3. **Given** the Admin is adding an account, **When** they open the tax rate selection, **Then** only active tax rates are offered.
4. **Given** the Admin is adding an account, **When** they enter a number outside 4000–4999 (for example "3999", "5000", "400", "40200") or something that is not a whole number, **Then** nothing is saved and a German message says that the number must be a four-digit number from 4000 to 4999.
5. **Given** account 4020 exists (active or deactivated), **When** the Admin adds another account with number 4020, **Then** it is refused with a German message that this account number already exists.
6. **Given** an account named "Erlöse 20 %" exists, **When** the Admin adds or renames another account to "erlöse 20 %" or " Erlöse 20 % ", **Then** it is refused with a German message that an account with this name already exists.
7. **Given** an existing account, **When** the Admin edits it, **Then** only the name can be changed; number and tax rate are shown but cannot be changed, and saving a new name updates the list with a German confirmation.
8. **Given** an active account used by 5 categories, **When** the Admin deactivates it, **Then** the confirmation explains that the account can no longer be assigned to categories and that the 5 categories using it keep it unchanged; after confirming, the account is deactivated.
9. **Given** an account that no category uses, **When** the Admin deletes it and confirms, **Then** it is removed; its number and name are free to be used again.
10. **Given** an account used by at least one category, **When** the Admin tries to delete it, **Then** it is not deleted and a German message says how many categories still use it and that it can be deactivated instead.
11. **Given** a deactivated account whose tax rate is also deactivated, **When** the Admin tries to reactivate the account, **Then** it is refused with a German message that the tax rate (for example "10 %") must be reactivated first, with a link to it.

---

### User Story 3 - Maintain categories in two levels (Priority: P3)

An Admin chooses "Kategorien" in the "Admin" sidebar. They see the categories as a two-level tree: top-level categories with their subcategories indented beneath them. Each category shows its name and its proceeds account. The Admin adds a top-level category by entering a name and choosing a proceeds account, or adds a subcategory beneath a top-level category. A subcategory cannot itself have subcategories. A category that has subcategories is only a grouping: later, articles can only be assigned to categories without subcategories ("leaf" categories). Afterwards the name and the proceeds account of a category can be changed; its place in the tree cannot. Parent categories can be collapsed individually, or all at once.

**Why this priority**: Categories are what articles will be filed under later; they depend on proceeds accounts (Story 2), which depend on tax rates (Story 1).

**Independent Test**: With accounts in place, add the top-level category "Weihnachten", add the subcategories "Kerzen" and "Kugeln" beneath it, add the top-level category "Geschenkpapier" without subcategories; check that "Kerzen" offers no "add subcategory" action, rename "Kugeln", change its proceeds account, collapse and expand "Weihnachten" and use "collapse all" and "expand all", and check which categories are marked as selectable for articles.

**Acceptance Scenarios**:

1. **Given** at least one active proceeds account exists, **When** the Admin adds the category "Weihnachten" with account 4020, **Then** it appears in the list as a top-level category, active, and a German confirmation is shown.
2. **Given** no active proceeds account exists, **When** the Admin opens "Kategorien", **Then** adding a category is not possible and a German hint says that an active proceeds account is needed first, with a link to "Erlöskonten".
3. **Given** the active top-level category "Weihnachten", **When** the Admin chooses "Unterkategorie hinzufügen" on it, **Then** the proceeds account is pre-filled with the account of "Weihnachten" (if that account is active) and can be changed; after entering "Kerzen" and saving, "Kerzen" is shown indented beneath "Weihnachten".
4. **Given** "Kerzen" is a subcategory, **When** the Admin looks at its row, **Then** there is no "Unterkategorie hinzufügen" action; a request through the data interface to add a category beneath "Kerzen" is refused.
5. **Given** "Weihnachten" has subcategories and "Geschenkpapier" has none, **When** the Admin views the list, **Then** "Weihnachten" is visibly marked (by text, not colour alone) as a grouping that cannot be chosen for articles, while "Kerzen" and "Geschenkpapier" are not.
6. **Given** "Weihnachten" already has the subcategory "Kerzen", **When** the Admin adds or renames another subcategory of "Weihnachten" to "kerzen", **Then** it is refused with a German message that this category already exists there; a subcategory "Kerzen" beneath "Ostern" is allowed.
7. **Given** the subcategory "Kerzen" with account 4020, **When** the Admin edits it, changes the name to "Duftkerzen" and the account to 4010, and saves, **Then** both changes are saved; the parent category is shown but cannot be changed.
8. **Given** the Admin is choosing a proceeds account for a category, **When** the selection opens, **Then** only active accounts are offered; a category whose current account was deactivated in the meantime keeps showing it and can be saved with it unchanged.
9. **Given** the list shows "Weihnachten" with its subcategories, **When** the Admin collapses "Weihnachten", **Then** its subcategories are hidden and a count of them stays visible on the parent row; expanding shows them again.
10. **Given** several parent categories, **When** the Admin uses "Alle einklappen" ("Alle ausklappen") in the toolbar, **Then** every parent category is collapsed (expanded). Both buttons are icon buttons with common collapse/expand icons, German accessible names and tooltips.
11. **Given** some parent categories are collapsed, **When** the Admin searches for "Kerzen", **Then** the matching subcategory is shown together with its parent, which is expanded for the search.
12. **Given** a category without subcategories (and, once articles exist, without articles), **When** the Admin deletes it and confirms, **Then** it is removed; if it was the last subcategory of its parent, the parent becomes a leaf category again and is selectable for articles.
13. **Given** a category with subcategories, **When** the Admin tries to delete it, **Then** it is not deleted and a German message says how many subcategories it still has.
14. **Given** a leaf category with articles assigned (possible once articles exist), **When** the Admin tries to add a subcategory beneath it or delete it, **Then** the action is refused with a German message that the category still has articles, and how many.

---

### User Story 4 - Deactivate and reactivate categories (Priority: P4)

The business stops selling a group of goods, for example "Ostern" after the season, and the Admin deactivates it, so that it can no longer be chosen for new articles. Because a subcategory belongs to its parent, deactivating a parent also deactivates all of its subcategories, and reactivating a subcategory also reactivates its parent. The confirmation spells out these effects before anything changes.

**Why this priority**: It matters once articles exist; today it keeps the lists tidy. Tax rates and accounts are deactivated in Stories 1 and 2; categories need their own story because of the parent/child rules.

**Independent Test**: Deactivate "Weihnachten" with three subcategories and check that the confirmation names all three and that all four are deactivated afterwards; reactivate "Kerzen" and check that the confirmation says "Weihnachten" will be reactivated too and that "Kugeln" stays deactivated.

**Acceptance Scenarios**:

1. **Given** the active parent "Weihnachten" with the active subcategories "Kerzen", "Kugeln" and "Sterne", **When** the Admin chooses "Deaktivieren", **Then** the confirmation states that "Weihnachten" and its 3 subcategories "Kerzen", "Kugeln" and "Sterne" will be deactivated and can no longer be chosen for new articles, and that existing articles stay unchanged.
2. **Given** that confirmation, **When** the Admin confirms, **Then** the parent and all of its subcategories are deactivated together, and the German confirmation in the status bar names how many categories were deactivated; when cancelling, nothing changes.
3. **Given** the deactivated parent "Weihnachten" with the deactivated subcategory "Kerzen", **When** the Admin chooses "Reaktivieren" on "Kerzen", **Then** the confirmation states that the parent "Weihnachten" will be reactivated as well; after confirming, both are active.
4. **Given** that reactivation, **When** it is done, **Then** the other subcategories of "Weihnachten" ("Kugeln", "Sterne") stay deactivated.
5. **Given** the deactivated parent "Weihnachten", **When** the Admin reactivates "Weihnachten" itself, **Then** the confirmation states that its subcategories stay deactivated and can be reactivated individually; after confirming, only "Weihnachten" is active.
6. **Given** an active parent with an active subcategory, **When** the Admin deactivates only the subcategory, **Then** only the subcategory is deactivated; the parent stays active.
7. **Given** the deactivated top-level category "Ostern", **When** the Admin wants to add a subcategory beneath it, **Then** the action is not offered, with a German hint that "Ostern" must be reactivated first; a request through the data interface is refused.
8. **Given** a deactivated category whose proceeds account is deactivated, **When** the Admin tries to reactivate it, **Then** it is refused with a German message that the account must be reactivated first, or the category given an active account. The same applies when a subcategory's reactivation would reactivate a parent whose account is deactivated.
9. **Given** "Deaktivierte anzeigen" is off, **When** the Admin views the category list, **Then** deactivated categories (and, with a deactivated parent, all its subcategories) are hidden; when switched on, they are shown and marked "Deaktiviert" as text.

---

### User Story 5 - Look at an item and follow its relationships (Priority: P5)

As with vendors, an Admin clicks a tax rate, the number or name of a proceeds account, or the name of a category, and gets its details page with its data, when and by whom it was created and last changed, its full history, and the same actions as in the list. Every related item on a details page is a link: a category links to its proceeds account and to its parent or subcategories, an account links to its tax rate and lists the categories using it, a tax rate lists the accounts using it. A back button returns to the page the Admin came from.

**Why this priority**: It presents data that Stories 1 to 4 already record; the lists remain sufficient for maintaining the data.

**Independent Test**: Open the subcategory "Weihnachten | Kerzen", follow its proceeds account, follow the account's tax rate, then use the back button twice and arrive at "Weihnachten | Kerzen" again; open the tax rate details page and check there is no edit action.

**Acceptance Scenarios**:

1. **Given** the list of tax rates, **When** the Admin activates a rate's link, **Then** its details page opens at its own address, showing the percentage as title (with "Deaktiviert" next to it when deactivated), status, created and last changed (date, time, by whom), the proceeds accounts using it (as links), and the history expanded, newest first. It offers deactivate (or reactivate) and delete, but no edit action.
2. **Given** the list of proceeds accounts, **When** the Admin activates an account's link, **Then** its details page shows number and name as title, status, tax rate (as a link to the rate's details page), the categories using it (by display name, as links), created and last changed, and the history, with edit, deactivate (or reactivate) and delete actions.
3. **Given** the subcategory "Kerzen" beneath "Weihnachten", **When** its details page opens, **Then** its title is "Weihnachten | Kerzen", and it shows status, proceeds account (as a link), parent (as a link), whether it can be chosen for articles, created and last changed, and the history. A parent category's page lists its subcategories as links instead.
4. **Given** the Admin went from a category's details page to its proceeds account's details page, **When** they choose the back button, **Then** they return to the category's details page; when a details page was opened directly (bookmark, reload, new tab), the back button leads to the list of that kind of item.
5. **Given** a details page whose item was deleted in the meantime, **When** it is opened, **Then** a German message says that it no longer exists and the back button is offered.
6. **Given** a User, **When** they open any of these addresses, **Then** they see the "Kein Zugriff" page and no data is requested.

---

### Edge Cases

- A tax rate is entered as "20", "20,0", "20,00" or "20.0": all are the same rate, 20 %, and only one may exist. Rates are displayed with a decimal comma and without trailing zeros ("20 %", "7,5 %").
- A tax rate of 0 % is valid (for tax-exempt revenue); 100 % is the highest accepted value.
- An Admin tries to delete or deactivate a tax rate at the same moment another Admin creates a proceeds account with it: either the account is created first and the deletion is refused (the deactivation succeeds), or the rate is deleted or deactivated first and creating the account fails with a German message; an account never refers to a deleted rate, and a new account never gets a deactivated rate. The same holds for accounts and categories, and for adding a subcategory to a category that is being deleted or deactivated.
- An Admin tries to add a subcategory beneath a subcategory, through an outdated screen or directly through the data interface: it is refused, so the two-level limit can never be broken. Because a category's parent is fixed at creation, an existing category can never be moved into a third level.
- An active subcategory never has a deactivated parent: every action that would cause this is either extended (deactivating a parent deactivates its subcategories, reactivating a subcategory reactivates its parent) or refused (adding a subcategory beneath a deactivated parent).
- A parent whose subcategories are all deactivated is still a parent, not a leaf, and cannot be chosen for articles; it becomes a leaf only when its last subcategory is deleted.
- Deactivating a parent while one of its subcategories is already deactivated: the confirmation counts and names only the subcategories that will change; the already deactivated one stays as it is.
- An account number is typed with spaces or a leading "+" ("4 020"): it is refused; only four digits are accepted.
- The proceeds account of a subcategory differs from its parent's: this is allowed; each category has its own account, and changing a parent's account does not change its subcategories' accounts.
- A parent category's proceeds account is never used for articles (articles are only assigned to leaf categories), but it is still required, kept and shown.
- A category is renamed: its display name and the display names of all its subcategories change with it ("Weihnachten | Kerzen" becomes "Advent | Kerzen").
- A deactivated tax rate, account or category can still be edited (where editing is allowed), deleted (where nothing refers to it) and viewed on its details page.
- Two Admins edit, deactivate, reactivate or delete the same item at the same time: the second action is refused with the German "changed in the meantime" message and the current values are shown, as for vendors.
- An item is deleted while another Admin is editing it or looking at an outdated list: the action is refused with a German message that it no longer exists, and the list is refreshed.
- Names are 1 to 100 characters after removing leading and trailing spaces; longer names are refused; long names and display names wrap and do not break the layout on phones.
- The category tree is used on a phone (360 px wide): the indentation of subcategories and the collapse controls stay visible and usable, nothing scrolls horizontally, and all actions remain usable.
- The collapsed or expanded state is not remembered between visits; all parent categories are expanded each time the list is opened.
- A User reads tax rates, accounts or categories through the data interface: allowed, including deactivated ones and category display names; every change, deactivation, reactivation, deletion or history request is refused as forbidden.

## Requirements _(mandatory)_

### Functional Requirements

**Access and navigation**

- **FR-001**: The "Admin" section's sidebar MUST offer "Steuersätze", "Erlöskonten" and "Kategorien" in addition to "Lieferanten", each with its own address (bookmarkable, reloadable, reachable with back/forward).
- **FR-002**: The screens and every change, deactivation, reactivation, deletion and history request MUST be available to Admins only. Users MUST be able to read tax rates, proceeds accounts and categories (all and single) through the data interface, for later features such as articles; every other request from a User MUST be refused.

**Tax rates**

- **FR-003**: A tax rate MUST consist only of a percentage (sales tax), from 0 to 100 inclusive, with at most two decimal places, and a status. It has no name or description.
- **FR-004**: Tax rates MUST be unique by value, active and deactivated alike; values that are numerically equal (for example "20" and "20,00") MUST count as the same rate.
- **FR-005**: Admins MUST be able to add, deactivate, reactivate and delete tax rates. The percentage MUST NOT be changeable after creation, neither through the interface nor through the data interface; there is no edit action.
- **FR-006**: A tax rate MUST be deletable only while nothing refers to it (in this feature: no proceeds account; later features that refer to tax rates extend this check). Otherwise the deletion MUST be refused with a German message stating how many proceeds accounts still use it and pointing to deactivation.
- **FR-007**: The tax rate list MUST be sorted by value, highest first, and show each rate with a decimal comma, without trailing zeros, followed by " %".

**Proceeds accounts**

- **FR-008** *(amended by 017: a Verrechnungskonto, account numbers 3000 to 3999, has no tax rate; FR-037, FR-038)*: A proceeds account MUST have an account number, a name, exactly one tax rate and a status.
- **FR-009** *(amended by 017: 3000 to 3999 are Verrechnungskonten, see 017 FR-037)*: The account number MUST be a whole number from 4000 to 4999 inclusive, entered as exactly four digits, and MUST be unique among all proceeds accounts. It MUST NOT be changeable after creation and is the account's visible identity.
- **FR-010**: The name MUST be 1 to 100 characters after removing leading and trailing spaces, and MUST be unique among proceeds accounts, ignoring capitalisation and leading/trailing spaces.
- **FR-011** *(amended by 017: not for a Verrechnungskonto, which has no tax rate; FR-038)*: The tax rate MUST be chosen from active tax rates when the account is created and MUST NOT be changeable afterwards. The name is the only attribute of a proceeds account that can be edited.
- **FR-012** *(amended by 017: a Verrechnungskonto also only while no recorded sale refers to it; FR-040)*: A proceeds account MUST be deletable only while no category refers to it; otherwise the deletion MUST be refused with a German message stating how many categories still use it and pointing to deactivation.
- **FR-013**: The proceeds account list MUST show number, name and tax rate, sorted by number ascending, with a search field filtering by number or name.

**Categories**

- **FR-014** *(amended by 017: the built-in category "Kommissionsware" has no account, FR-002; its subcategories have a proceeds account or a Verrechnungskonto, FR-003)*: A category MUST have a name, exactly one proceeds account and a status, and MAY have a parent category.
- **FR-015**: Categories MUST form at most two levels: a category with a parent (a subcategory) MUST NOT have subcategories itself, and a category with subcategories MUST NOT have a parent. A top-level category MAY have any number of subcategories.
- **FR-016**: The parent category MUST be chosen when the category is created (or the category is created at the top level) and MUST NOT be changeable afterwards. Name and proceeds account MUST be editable. A proceeds account MUST be chosen from active accounts when creating a category or changing its account; a category whose current account is deactivated MAY be saved with that account unchanged. When a subcategory is added, its account MUST be pre-filled with the parent's account if that account is active; the Admin MAY choose another one.
- **FR-017**: Category names MUST be 1 to 100 characters after removing leading and trailing spaces, and MUST be unique among categories with the same parent (top-level categories among each other), ignoring capitalisation and leading/trailing spaces.
- **FR-018**: Every category MUST have a display name: for a top-level category its name, for a subcategory "{parent name} | {name}" (for example "Weihnachten | Kerzen"). The data interface MUST return it with every category, and it MUST always reflect the current names. The details page title, the browser tab title, confirmations and links to categories MUST use it.
- **FR-019** *(amended by 017: "Kommissionsware" is never assignable to articles, FR-005)*: A category without subcategories is a leaf category. Only active leaf categories MUST be offered for assigning articles in later features; a category with subcategories (of any status) MUST NOT be assignable. Whether a category is a leaf follows automatically from whether it currently has subcategories.
- **FR-020** *(amended by 017: "Kommissionsware" is never deletable, FR-001)*: A category MUST be deletable only while it has no subcategories and (once articles exist) no articles; otherwise the deletion MUST be refused with a German message stating how many subcategories or articles it still has.
- **FR-021**: Adding a subcategory MUST be refused beneath a subcategory, beneath a deactivated category, and (once articles exist) beneath a leaf category that has articles, each with a German message, so that an article never ends up in a category with subcategories.
- **FR-022**: The category list MUST be shown as a tree: top-level categories sorted alphabetically (ignoring capitalisation), each followed by its subcategories sorted alphabetically and visibly indented. Each row shows the name and the proceeds account (number and name), and categories with subcategories are marked by text, not colour alone, as not selectable for articles. A top-level category's row MUST offer "Unterkategorie hinzufügen"; a subcategory's row MUST NOT.
- **FR-023**: Each parent category MUST be collapsible and expandable individually by a control on its row (keyboard accessible, announcing its state), and the toolbar MUST offer "Alle einklappen" and "Alle ausklappen" as icon buttons with commonly used collapse/expand icons, German accessible names and tooltips. A collapsed parent shows how many subcategories it hides. All parents are expanded when the list is opened; the state is not remembered between visits.
- **FR-024**: A search field MUST filter the category list by name; a matching subcategory is shown together with its parent, which is expanded while the search is active.

**Status (active / deactivated)**

- **FR-025**: Tax rates, proceeds accounts and categories MUST each be either active or deactivated, stored and exchanged as a yes/no value; the interface shows "Aktiv" or "Deaktiviert". New items MUST be active. Admins MUST be able to deactivate and reactivate them; this changes only the status (and, for categories, the related categories per FR-028).
- **FR-026**: A deactivated tax rate MUST NOT be offered or accepted for new proceeds accounts; a deactivated proceeds account MUST NOT be offered or accepted when creating a category or changing a category's account; a deactivated category MUST NOT be offered for new articles in later features. Existing references stay unchanged when an item is deactivated.
- **FR-027**: Each list MUST provide a switch "Deaktivierte anzeigen", off whenever the list is opened, which hides deactivated items while off and shows them marked "Deaktiviert" (text, not colour alone) next to their name while on, without changing the table's columns.
- **FR-028** *(amended by 017: "Kommissionsware" is always active and is never deactivated, FR-001)*: Deactivating a parent category MUST deactivate it and all of its active subcategories in one action. Reactivating a subcategory whose parent is deactivated MUST reactivate the parent in the same action. Reactivating a parent MUST NOT reactivate its subcategories. Deactivating a subcategory MUST NOT affect its parent. An active subcategory MUST never have a deactivated parent.
- **FR-028a**: Reactivating MUST be refused, with a German message that names the blocking item and links to it, when that item is deactivated: a proceeds account whose tax rate is deactivated, or a category whose proceeds account is deactivated. This includes a parent that would be reactivated together with its subcategory. Reactivation never reactivates a tax rate or an account. A deactivated category MAY be edited first to give it an active account.
- **FR-029**: Deactivating and reactivating MUST each ask for confirmation first, naming the item and stating the effect in German: for tax rates and accounts, that it can (no longer) be chosen for new proceeds accounts or categories and how many existing ones keep it unchanged; for categories, that it can (no longer) be chosen for new articles, plus, where they apply, the subcategories that will be deactivated with it (number and names), the parent that will be reactivated with it (name), or that its subcategories stay deactivated. The change MUST be sent only after the Admin confirms; cancelling changes nothing. The status bar confirmation MUST state how many items changed.

**Details pages**

- **FR-030**: Tax rates, proceeds accounts and categories MUST each have a details page at its own address, laid out as for vendors: the item as title (percentage; number and name; category display name) with the "Deaktiviert" marker when deactivated, its data, when and by whom it was created and last changed, and its full history, expanded, newest first. The page offers the same actions as the list row; the tax rate page offers no edit action.
- **FR-031**: Related items on details pages MUST be links to their details pages: a tax rate lists the proceeds accounts using it; a proceeds account shows its tax rate and lists the categories using it (by display name); a category shows its proceeds account and its parent, or lists its subcategories. Lists of related items show the related item's status.
- **FR-032**: Every details page MUST have a back button ("Zurück") that returns to the page the Admin came from (list or another details page), and leads to the list of that kind of item when the page was opened directly. The browser's back and forward buttons MUST behave the same way.

**Common rules (as for vendors)**

- **FR-033**: All three kinds of data MUST be stored permanently and have a system-assigned identifier that never changes and is never reused; it is not shown to people.
- **FR-034**: The system MUST check every reference and status rule at the moment of the change in the data interface: an account can only be created with an existing, active tax rate, a category only with an existing, active account and an existing, active top-level parent, and a referenced item can never be deleted, even when both happen at the same time.
- **FR-035**: Every change, deactivation, reactivation and deletion of an existing item MUST apply only to the item as the Admin last saw it; if it was changed or deleted in the meantime, the action MUST be refused without changing anything and the interface MUST show the German "changed in the meantime" (or "no longer exists") message with the current state.
- **FR-036**: The system MUST record exactly one history entry per affected item for every successful creation, change, deactivation, reactivation and deletion of a tax rate, proceeds account or category, stating what happened, when, by which Admin, and the old and new values of every changed attribute; a cascaded status change (FR-028) creates an entry for each category it changes, marked as caused by the action on the related category. History entries MUST NOT be changeable or deletable and MUST be kept when the item is deleted. Refused actions create no entries. The data interface MUST provide the history to Admins only.
- **FR-037**: Every deletion MUST be confirmed first, naming the item (for example "20 %", "4020 – Erlöse 20 %", "Weihnachten | Kerzen") and stating that deleting cannot be undone. Cancelling changes nothing.
- **FR-038**: The system MUST validate all input in the data interface independently of the interface and refuse invalid input without saving any part of it; the interface MUST show a German message at the affected field and keep the entered values.
- **FR-039**: The interface MUST accept decimal values with either a decimal comma or a decimal point.
- **FR-040**: Lists, toolbars (search field, "Deaktivierte anzeigen" switch, and the add icon button at the right end), icon row actions (at least 44 × 44 px, German accessible names and tooltips), banded rows, empty-state messages and the status bar for confirmations and errors MUST follow the patterns established by vendor management and the design guidelines.
- **FR-041**: All text shown to people MUST be in German; names in the data interface and in stored data MUST be in English (for example `TaxRate`, `percentage`, `ProceedsAccount`, `accountNumber`, `Category`, `parentId`, `displayName`, `isActive`).
- **FR-042**: All screens MUST be usable from 360 px wide without horizontal page scrolling and meet WCAG 2.1 AA.

### Key Entities

- **Tax rate (Steuersatz)**: A sales tax percentage (0–100, at most two decimal places), unique by value, and an active/deactivated status. No name or description. The percentage never changes after creation; deletable only while unreferenced. Referred to by proceeds accounts (and possibly by later features).
- **Proceeds account (Erlöskonto)**: A revenue account in the bookkeeping sense. Attributes: account number (4000–4999, unique, fixed), name (unique ignoring capitalisation, editable), tax rate (fixed), active/deactivated status. Referred to by categories.
- **Category (Kategorie)**: A grouping for articles. Attributes: name (unique among siblings, editable), proceeds account (editable), optional parent (a top-level category, fixed), active/deactivated status, and a derived display name ("parent | name" for subcategories). At most two levels; an active subcategory always has an active parent. A category without subcategories is a leaf and is the only kind that articles can be assigned to in a later feature.
- **History entry**: One recorded event (created, changed, deactivated, reactivated, deleted) of a tax rate, proceeds account or category, with date and time, the Admin (identifier and display name at that time), old/new values, and, for cascaded status changes, the category whose action caused it. Only ever added; outlives the item.

## Success Criteria _(mandatory)_

### Measurable Outcomes

- **SC-001**: Starting from an empty system, an Admin can set up one tax rate, one proceeds account using it, and a top-level category with one subcategory in under 3 minutes.
- **SC-002**: 100% of tested attempts to break a rule are refused, both through the interface and directly through the data interface: changing a tax rate's percentage, changing an account number or an account's tax rate, changing a category's parent, an account number outside 4000–4999, duplicate tax rates, account numbers or names, a third category level, using a deactivated tax rate, account or parent for a new or changed item, reactivating an item whose tax rate or account is deactivated, and deleting any item that is still referenced.
- **SC-003**: In 100% of tested cases, no active subcategory has a deactivated parent after any sequence of deactivations and reactivations, and every confirmation names exactly the categories that the action then changes.
- **SC-004**: 100% of tested successful actions produce exactly one correct history entry per affected item, and 100% of refused actions produce none.
- **SC-005**: 100% of tested change, status, deletion and history requests by a User, and of all requests by someone not signed in, are refused without returning or changing data; 100% of tested read requests by a User succeed and return category display names.
- **SC-006**: Starting from any category's details page, an Admin can reach its proceeds account and that account's tax rate and return to the category with the back button in under 15 seconds.
- **SC-007**: With 50 tax rates, 200 proceeds accounts and 500 categories, each list opens, and its search, "Deaktivierte anzeigen" switch and collapse/expand all take effect, in under 1 second as perceived by the Admin on a typical office or mobile connection.
- **SC-008**: An Admin who has used vendor management can find, add, deactivate and delete a tax rate, account and category without instruction on their first attempt.
- **SC-009**: An accessibility check of the new screens finds zero WCAG 2.1 AA violations, and a review finds zero English user-facing text.

## Assumptions

- This feature builds on vendor management (`specs/002-vendor-management`, branch `feat/vendor-management`), which introduces permanent storage, the history pattern, the status bar, details pages, the "changed in the meantime" handling (constitution 1.1.0, "Concurrency") and the design guidelines. That work must be merged before this feature is planned in detail.
- "Tax" means sales tax (Umsatzsteuer); the business operates under Austrian rates (for example 20 %, 13 %, 10 %, 0 %), but any rate from 0 to 100 % with two decimal places is accepted. No validity periods are tracked: when a statutory rate changes, a new rate and new accounts are created, and the old ones are deactivated.
- Proceeds account numbers follow the Austrian chart of accounts, where class 4 holds operating revenue; hence 4000–4999. Exporting to or synchronising with accounting software is out of scope.
- Proceeds account names are unique so that accounts cannot be confused in selection lists; the number remains the primary identity.
- Each category, including a subcategory, has its own proceeds account; a subcategory does not inherit its parent's account, and changing a parent's account leaves its subcategories unchanged.
- Changing a category's proceeds account affects only what is booked from then on; what happens to past sales is for later features (sales, accounting) to decide.
- A category's parent cannot be changed (no moving categories between parents, no promoting or demoting). Correcting a misplaced category means deleting and re-creating it, which is possible while it has no articles.
- Category names only need to be unique among siblings, so the same subcategory name (for example "Kerzen") may appear under different parents; display names are therefore unique. The separator " | " is not forbidden in names.
- Deactivating a tax rate does not deactivate the proceeds accounts using it, and deactivating an account does not deactivate the categories using it; only the parent/child rule for categories cascades. In the other direction, a deactivated tax rate or account blocks reactivating the items that use it (FR-028a).
- Articles do not exist yet, so in this feature no category has articles; the rules about articles (only active leaf categories, no deleting or adding subcategories to a category with articles) are defined here and must be enforced by the article feature.
- The numbers of items stay small (well under the volumes in SC-007), so lists are filtered, collapsed and expanded on the client and need no paging.
- The only personal data is the Admin recorded in history entries, handled as for vendors.
