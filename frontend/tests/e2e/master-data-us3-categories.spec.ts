import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatPercentage } from "../../src/sections/admin/taxRates/formatPercentage";

// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// The database persists across tests: tax rate, account numbers and category names are random per
// test, and everything the test creates is deleted again at the end.
const isPhone = (page: Page) => (page.viewportSize()?.width ?? 0) < 768;

/** The sidebar on desktop, the burger menu on the phone (the admin index tiles repeat these links). */
const sidebarOrMenu = (page: Page) =>
  isPhone(page)
    ? page.getByRole("dialog", { name: t("menu.label") })
    : page.getByRole("complementary", { name: t("sidebar.label") });
const NBSP = /\u00a0/g;

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

async function expectNoAxeViolations(page: Page) {
  // Wait for running animations (the status bar fades in) so axe never measures a half-transparent colour.
  await page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished)));
  const results = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"])
    .analyze();
  expect(results.violations).toEqual([]);
}

async function expectNoHorizontalScroll(page: Page) {
  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
  );
  expect(overflow).toBeLessThanOrEqual(0);
}

async function expectTouchTarget(locator: Locator) {
  const box = (await locator.boundingBox())!;
  expect(box.width).toBeGreaterThanOrEqual(44);
  expect(box.height).toBeGreaterThanOrEqual(44);
}

const random = () => Math.random().toString(36).slice(2, 7);

/** A rate in 0.01 .. 99.99 that is not 7,5 / 10 / 20 and is very unlikely to exist already. */
function uniqueRate(): number {
  let cents: number;
  do {
    cents = 1 + Math.floor(Math.random() * 9998);
  } while ([750, 1000, 2000].includes(cents));
  return cents / 100;
}

/** Two different account numbers 4000..4999 and unique names. */
function uniqueAccounts() {
  const first = 4000 + Math.floor(Math.random() * 999);
  const tag = random();
  return [
    { number: first, name: `E2E Konto A ${first}-${tag}` },
    { number: first + 1, name: `E2E Konto B ${first + 1}-${tag}` },
  ];
}

const accountLabel = (number: number, name: string) => `${number} – ${name}`;
const rateLabel = (value: number) => formatPercentage(value);

const confirmDialog = (page: Page) => page.getByRole("alertdialog");

// Tax rate and account helpers (set-up and clean-up only).
async function addRate(page: Page, value: number) {
  await page.goto("/admin/steuersaetze?as=admin");
  await expect(page.getByText(t("loading"))).toHaveCount(0);
  await page.getByRole("button", { name: t("taxRates.add") }).click();
  const dialog = page.getByRole("dialog", { name: t("taxRates.form.addTitle") });
  await dialog
    .getByRole("textbox", { name: t("taxRates.form.percentage") })
    .fill(String(value).replace(".", ","));
  await dialog.getByRole("button", { name: t("taxRates.form.save") }).click();
  await expect(dialog).toBeHidden();
}

async function addAccount(page: Page, number: number, name: string, rate: number) {
  await page.goto("/admin/erloeskonten?as=admin");
  await expect(page.getByText(t("loading"))).toHaveCount(0);
  await page.getByRole("button", { name: t("proceedsAccounts.add") }).click();
  const dialog = page.getByRole("dialog", { name: t("proceedsAccounts.form.addTitle") });
  await dialog
    .getByRole("textbox", { name: t("proceedsAccounts.form.number") })
    .fill(String(number));
  await dialog.getByRole("textbox", { name: t("proceedsAccounts.form.name") }).fill(name);
  const select = dialog.getByRole("combobox", { name: t("proceedsAccounts.form.taxRate") });
  const wanted = rateLabel(rate).replace(NBSP, " ");
  await expect
    .poll(() =>
      select.evaluate(
        (el, text) =>
          Array.from((el as HTMLSelectElement).options).some(
            (o) => (o.textContent ?? "").replace(/\u00a0/g, " ") === text,
          ),
        wanted,
      ),
    )
    .toBe(true);
  const value = await select.evaluate(
    (el, text) =>
      Array.from((el as HTMLSelectElement).options).find(
        (o) => (o.textContent ?? "").replace(/\u00a0/g, " ") === text,
      )?.value ?? "",
    wanted,
  );
  await select.selectOption(value);
  await dialog.getByRole("button", { name: t("proceedsAccounts.form.save") }).click();
  await expect(dialog).toBeHidden();
}

async function deleteAccount(page: Page, number: number, name: string) {
  await page.goto("/admin/erloeskonten?as=admin");
  await page
    .getByRole("button", {
      name: t("proceedsAccounts.action.delete.label", { name: accountLabel(number, name) }),
    })
    .click();
  await confirmDialog(page)
    .getByRole("button", { name: t("proceedsAccounts.delete.confirm") })
    .click();
  await expect(page.getByRole("row", { name: new RegExp(`^${number} –`) })).toHaveCount(0);
}

async function deleteRate(page: Page, value: number) {
  await page.goto("/admin/steuersaetze?as=admin");
  await page
    .getByRole("button", { name: t("taxRates.action.delete.label", { name: rateLabel(value) }) })
    .click();
  await confirmDialog(page)
    .getByRole("button", { name: t("taxRates.delete.confirm") })
    .click();
}

// Category page helpers.
const rowByName = (page: Page, name: string) =>
  page.locator("tbody tr").filter({ has: page.getByRole("link", { name, exact: true }) });
const addDialog = (page: Page) => page.getByRole("dialog", { name: t("categories.form.addTitle") });
const editDialog = (page: Page) =>
  page.getByRole("dialog", { name: t("categories.form.editTitle") });
const nameField = (dialog: Locator) =>
  dialog.getByRole("textbox", { name: t("categories.form.name") });
const accountSelect = (dialog: Locator) =>
  dialog.getByRole("combobox", { name: t("categories.form.account") });
const save = (dialog: Locator) => dialog.getByRole("button", { name: t("categories.form.save") });
const action = (page: Page, key: "edit" | "addSub" | "delete", displayName: string) =>
  page.getByRole("button", {
    name: t(`categories.action.${key}.label`, { name: displayName }),
  });
const toggle = (page: Page, name: string, expanded: boolean) =>
  page.getByRole("button", {
    name: t(expanded ? "categories.collapse" : "categories.expand", { name }),
  });

async function openCategories(page: Page) {
  await page.goto("/admin/kategorien?as=admin");
  await expect(page.getByText(t("loading"))).toHaveCount(0);
  await expect(page.getByRole("heading", { level: 1, name: t("categories.title") })).toBeVisible();
}

async function selectAccount(dialog: Locator, number: number, name: string) {
  const select = accountSelect(dialog);
  const wanted = accountLabel(number, name);
  await expect
    .poll(() =>
      select.evaluate(
        (el, text) =>
          Array.from((el as HTMLSelectElement).options).some((o) => o.textContent === text),
        wanted,
      ),
    )
    .toBe(true);
  await select.selectOption({ label: wanted });
}

async function addCategory(page: Page, name: string, number: number, accountName: string) {
  await page.getByRole("button", { name: t("categories.add") }).click();
  const dialog = addDialog(page);
  await nameField(dialog).fill(name);
  await selectAccount(dialog, number, accountName);
  await save(dialog).click();
  await expect(dialog).toBeHidden();
  await expect(rowByName(page, name)).toBeVisible();
}

test.describe("Categories US3: maintain categories in two levels", () => {
  test("an Admin finds Kategorien in the sidebar and opens the list", async ({ page }) => {
    await signInAs(page, "admin", "/admin");
    if (isPhone(page)) {
      await page.getByRole("button", { name: t("menu.open") }).click();
    }
    await sidebarOrMenu(page)
      .getByRole("link", { name: t("nav.admin.categories") })
      .click();
    await expect.poll(() => new URL(page.url()).pathname).toBe("/admin/kategorien");
    await expect(page).toHaveTitle(/Kategorien – KILIAN/);
    await expect(page.getByRole("searchbox")).toHaveAttribute(
      "placeholder",
      t("categories.search.placeholder"),
    );
    for (const key of ["categories.collapseAll", "categories.expandAll"] as const) {
      const button = page.getByRole("button", { name: t(key) });
      await expect(button).toHaveAttribute("title", t(key));
      await expectTouchTarget(button);
    }
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("builds the tree, renames, changes the account, collapses and refuses to delete a parent", async ({
    page,
  }) => {
    const rate = uniqueRate();
    const [a, b] = uniqueAccounts() as [
      { number: number; name: string },
      { number: number; name: string },
    ];
    const tag = random();
    const parent = `E2E Weihnachten ${tag}`;
    const kerzen = `Kerzen ${tag}`;
    const kugeln = `Kugeln ${tag}`;
    const papier = `E2E Geschenkpapier ${tag}`;
    const renamed = `Christbaumkugeln ${tag}`;
    const full = (name: string) => `${parent} | ${name}`;

    await addRate(page, rate);
    await addAccount(page, a.number, a.name, rate);
    await addAccount(page, b.number, b.name, rate);
    await openCategories(page);

    // Add dialog: only a placeholder preselected, name focused.
    await page.getByRole("button", { name: t("categories.add") }).click();
    await expect(nameField(addDialog(page))).toBeFocused();
    await expect(accountSelect(addDialog(page))).toHaveValue("");
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
    await addDialog(page)
      .getByRole("button", { name: t("common.cancel") })
      .click();

    await addCategory(page, parent, a.number, a.name);
    await expect(page.getByRole("status")).toContainText(t("categories.created", { name: parent }));
    await addCategory(page, papier, b.number, b.name);

    // Subcategory: the parent's account is preselected; the parent is shown as text.
    await action(page, "addSub", parent).click();
    const subDialog = page.getByRole("dialog", {
      name: t("categories.form.addSubTitle", { parent }),
    });
    await expect(subDialog).toContainText(t("categories.form.parent", { parent }));
    await expect.poll(() => accountSelect(subDialog).inputValue()).not.toBe("");
    await expect(accountSelect(subDialog).locator("option:checked")).toHaveText(
      accountLabel(a.number, a.name),
    );
    await expectNoAxeViolations(page);
    await nameField(subDialog).fill(kerzen);
    await save(subDialog).click();
    await expect(subDialog).toBeHidden();
    await expect(page.getByRole("status")).toContainText(
      t("categories.created", { name: full(kerzen) }),
    );

    await action(page, "addSub", parent).click();
    await expect.poll(() => accountSelect(subDialog).inputValue()).not.toBe("");
    await nameField(subDialog).fill(kugeln);
    await save(subDialog).click();
    await expect(subDialog).toBeHidden();

    // The tree: subcategories after their parent, indented, with the hidden parent text; only the
    // top-level rows can take subcategories and only parents are not selectable for articles.
    const parentRow = rowByName(page, parent);
    const kerzenRow = page.locator("tbody tr", {
      has: page.getByRole("link", { name: new RegExp(`^${kerzen}`) }),
    });
    await expect(kerzenRow).toHaveAttribute("data-parent", /.+/);
    await expect(
      page.getByRole("link", { name: new RegExp(`^${kerzen}\\s*, Unterkategorie von ${parent}$`) }),
    ).toBeVisible();
    await expect(parentRow).toContainText(t("categories.notSelectable"));
    await expect(rowByName(page, papier)).not.toContainText(t("categories.notSelectable"));
    await expect(kerzenRow).not.toContainText(t("categories.notSelectable"));
    await expect(action(page, "addSub", full(kerzen))).toHaveCount(0);
    await expect(action(page, "addSub", papier)).toBeVisible();
    // Desktop indents the name; on the phone the rows are cards and the card itself is indented
    // (the parent's toggle pushes its link further right than the child's link).
    const parentBox = (await (
      isPhone(page) ? parentRow : page.getByRole("link", { name: parent, exact: true })
    ).boundingBox())!;
    const childBox = (await (
      isPhone(page) ? kerzenRow : page.getByRole("link", { name: new RegExp(`^${kerzen}`) })
    ).boundingBox())!;
    expect(childBox.x).toBeGreaterThan(parentBox.x);
    await expectTouchTarget(toggle(page, parent, true));
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // Rename "Kugeln" and change its account; the parent is shown as read-only text.
    await action(page, "edit", full(kugeln)).click();
    const edit = editDialog(page);
    await expect(nameField(edit)).toHaveValue(kugeln);
    await expect(edit).toContainText(t("categories.form.parentReadOnly"));
    await expect(edit.getByRole("textbox")).toHaveCount(1);
    await expectNoAxeViolations(page);
    await nameField(edit).fill(renamed);
    await selectAccount(edit, b.number, b.name);
    await save(edit).click();
    await expect(edit).toBeHidden();
    await expect(page.getByRole("status")).toContainText(
      t("categories.saved", { name: full(renamed) }),
    );
    await expect(page.locator("tbody tr").filter({ hasText: renamed })).toContainText(
      accountLabel(b.number, b.name),
    );

    // Collapse and expand one parent, then all.
    await toggle(page, parent, true).click();
    await expect(page.getByRole("link", { name: new RegExp(`^${kerzen}`) })).toHaveCount(0);
    await expect(parentRow).toContainText(t("categories.collapsedChildren.other", { count: 2 }));
    await expect(toggle(page, parent, false)).toHaveAttribute("aria-expanded", "false");
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // A search hit inside the collapsed family shows it expanded.
    await page.getByRole("searchbox").fill(kerzen.toUpperCase());
    await expect(page.getByRole("link", { name: new RegExp(`^${kerzen}`) })).toBeVisible();
    await expect(toggle(page, parent, true)).toHaveAttribute("aria-expanded", "true");
    await expect(rowByName(page, papier)).toHaveCount(0);
    await expectNoHorizontalScroll(page);
    await page.getByRole("searchbox").fill("");
    await expect(page.getByRole("link", { name: new RegExp(`^${kerzen}`) })).toHaveCount(0);

    await page.getByRole("button", { name: t("categories.expandAll") }).click();
    await expect(page.getByRole("link", { name: new RegExp(`^${kerzen}`) })).toBeVisible();
    await page.getByRole("button", { name: t("categories.collapseAll") }).click();
    await expect(page.getByRole("link", { name: new RegExp(`^${kerzen}`) })).toHaveCount(0);
    await page.getByRole("button", { name: t("categories.expandAll") }).click();
    // Not stored: after a reload everything is expanded.
    await page.getByRole("button", { name: t("categories.collapseAll") }).click();
    await page.reload();
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expect(page.getByRole("link", { name: new RegExp(`^${kerzen}`) })).toBeVisible();

    // A parent with subcategories cannot be deleted; the message names the count.
    await action(page, "delete", parent).click();
    await expect(confirmDialog(page)).toContainText(t("categories.delete.body", { name: parent }));
    await expectNoAxeViolations(page);
    await confirmDialog(page)
      .getByRole("button", { name: t("categories.delete.confirm") })
      .click();
    await expect(
      page.getByRole("alert").filter({ hasText: t("categories.inUse.other", { count: 2 }) }),
    ).toBeVisible();
    await expect(parentRow).toBeVisible();
    await expectNoAxeViolations(page);

    // Clean up: subcategories first, then the parent and the other category, accounts and rate.
    for (const name of [full(kerzen), full(renamed)]) {
      await action(page, "delete", name).click();
      await confirmDialog(page)
        .getByRole("button", { name: t("categories.delete.confirm") })
        .click();
      await expect(action(page, "delete", name)).toHaveCount(0);
    }
    for (const name of [parent, papier]) {
      await action(page, "delete", name).click();
      await confirmDialog(page)
        .getByRole("button", { name: t("categories.delete.confirm") })
        .click();
      await expect(action(page, "delete", name)).toHaveCount(0);
    }
    await deleteAccount(page, a.number, a.name);
    await deleteAccount(page, b.number, b.name);
    await deleteRate(page, rate);
  });

  test("without an active account adding is disabled and a hint links to Erlöskonten", async ({
    page,
  }) => {
    // Shared data stays untouched: the account list is answered as if there were none.
    await page.route("**/api/proceeds-accounts", (route) => {
      if (route.request().method() !== "GET") return route.continue();
      return route.fulfill({ status: 200, contentType: "application/json", body: "[]" });
    });
    await signInAs(page, "admin", "/admin/kategorien");

    const add = page.getByRole("button", { name: t("categories.add") });
    await expect(add).toHaveAttribute("aria-disabled", "true");
    await expect(add).toHaveAttribute("title", t("categories.needAccount"));
    await expect(page.getByText(t("categories.needAccount")).first()).toBeVisible();
    await add.click({ force: true });
    await expect(page.getByRole("dialog")).toHaveCount(0);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await page.getByRole("link", { name: t("categories.toAccounts") }).click();
    await expect.poll(() => new URL(page.url()).pathname).toBe("/admin/erloeskonten");
  });

  test("a User gets Kein Zugriff on /admin/kategorien and no category request is sent", async ({
    page,
  }) => {
    const requests: string[] = [];
    page.on("request", (request) => {
      if (new URL(request.url()).pathname.startsWith("/api/categories")) {
        requests.push(request.url());
      }
    });

    await signInAs(page, "user", "/admin/kategorien");

    await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toBeVisible();
    await expect(page.getByRole("button", { name: t("categories.add") })).toHaveCount(0);
    await expectNoAxeViolations(page);
    expect(requests).toEqual([]);
  });
});
