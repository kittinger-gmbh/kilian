import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseRksvCategory } from "./support/fiscal";
import { chooseSearchable } from "./searchableSelect";
import { freeAccountNumbers, freeTaxRates } from "./freeMasterData";
import { formatPercentage } from "../../src/sections/admin/taxRates/formatPercentage";

// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// The database persists across tests: tax rate, account numbers and category names are random per
// test, and everything the test creates is deleted again at the end.
const NBSP = /\u00a0/g;

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

async function expectNoAxeViolations(page: Page) {
  // Wait for running animations (the status bar fades in) so axe never measures a half-transparent colour.
  // A transition that is reversed or cancelled (a hover that ends under the opening dialog) rejects `finished`; only the settling matters.
  await page.evaluate(async () => {
    while (document.getAnimations().length > 0) {
      await Promise.allSettled(document.getAnimations().map((a) => a.finished));
    }
  });
  const results = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"])
    .analyze();
  expect(results.violations).toEqual([]);
}

async function expectNoHorizontalScroll(page: Page) {
  const overflow = await page.evaluate(() =>
    Math.max(
      ...[document.documentElement, document.querySelector("main")].map((el) =>
        el ? el.scrollWidth - el.clientWidth : 0,
      ),
    ),
  );
  expect(overflow).toBeLessThanOrEqual(0);
}

async function expectTouchTarget(locator: Locator) {
  const box = (await locator.boundingBox())!;
  expect(box.width).toBeGreaterThanOrEqual(44);
  expect(box.height).toBeGreaterThanOrEqual(44);
}

const random = () => Math.random().toString(36).slice(2, 7);

/** Two consecutive account numbers 4000..4999 that are still free, and unique names. */
async function uniqueAccounts(page: Page) {
  const [first] = (await freeAccountNumbers(page, 2)) as [number, number];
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
  await chooseRksvCategory(dialog);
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
  await chooseSearchable(select, wanted);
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
const nameField = (dialog: Locator) =>
  dialog.getByRole("textbox", { name: t("categories.form.name") });
const accountSelect = (dialog: Locator) =>
  dialog.getByRole("combobox", { name: t("categories.form.account") });
const save = (dialog: Locator) => dialog.getByRole("button", { name: t("categories.form.save") });
const action = (page: Page, key: "edit" | "addSub" | "delete", displayName: string) =>
  page.getByRole("button", {
    name: t(`categories.action.${key}.label`, { name: displayName }),
  });

async function openCategories(page: Page) {
  await page.goto("/admin/kategorien?as=admin");
  await expect(page.getByText(t("loading"))).toHaveCount(0);
  await expect(page.getByRole("heading", { level: 1, name: t("categories.title") })).toBeVisible();
}

async function selectAccount(dialog: Locator, number: number, name: string) {
  const select = accountSelect(dialog);
  const wanted = accountLabel(number, name);
  await chooseSearchable(select, wanted);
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

/** Subcategory links carry hidden parent text, so they are matched by prefix. */
const subRow = (page: Page, name: string) =>
  page
    .locator("tbody tr")
    .filter({ has: page.getByRole("link", { name: new RegExp(`^${name}`) }) });
const act = (page: Page, key: "deactivate" | "reactivate", displayName: string) =>
  page.getByRole("button", { name: t(`categories.action.${key}.label`, { name: displayName }) });
const inactiveSwitch = (page: Page) => page.getByRole("switch", { name: t("common.showInactive") });

/** Sets up one rate, one account and (in the page) a parent with three subcategories. */
async function setUp(page: Page) {
  const [rate] = (await freeTaxRates(page, 1)) as [number];
  const [a] = (await uniqueAccounts(page)) as [{ number: number; name: string }, unknown];
  const tag = random();
  const parent = `E2E Weihnachten ${tag}`;
  const subs = [`Kerzen ${tag}`, `Kugeln ${tag}`, `Sterne ${tag}`];
  await addRate(page, rate);
  await addAccount(page, a.number, a.name, rate);
  await openCategories(page);
  await addCategory(page, parent, a.number, a.name);
  for (const sub of subs) {
    await action(page, "addSub", parent).click();
    const dialog = page.getByRole("dialog", {
      name: t("categories.form.addSubTitle", { parent }),
    });
    await expect(accountSelect(dialog)).not.toHaveText(t("categories.form.accountChoose"));
    await nameField(dialog).fill(sub);
    await save(dialog).click();
    await expect(dialog).toBeHidden();
  }
  return { rate, a, parent, subs, full: (sub: string) => `${parent} | ${sub}` };
}

/** Deletes the family (subcategories first), then account and rate. */
async function tearDown(
  page: Page,
  s: { rate: number; a: { number: number; name: string }; parent: string },
  subNames: string[],
) {
  await openCategories(page);
  await inactiveSwitch(page).check();
  for (const name of [...subNames.map((n) => `${s.parent} | ${n}`), s.parent]) {
    await action(page, "delete", name).click();
    await confirmDialog(page)
      .getByRole("button", { name: t("categories.delete.confirm") })
      .click();
    await expect(action(page, "delete", name)).toHaveCount(0);
  }
  await deleteAccount(page, s.a.number, s.a.name);
  await deleteRate(page, s.rate);
}

test.describe("Categories US4: deactivate and reactivate with cascades", () => {
  test("deactivating a parent takes its subcategories along, reactivating one brings the parent back", async ({
    page,
  }) => {
    // A long journey with axe scans: the account and category lists grow with every spec that leaves data behind, and an
    // axe scan of a list with hundreds of rows takes seconds, so the 30 s default is too tight on a loaded app instance.
    test.setTimeout(90_000);
    const s = await setUp(page);
    const [kerzen, kugeln, sterne] = s.subs as [string, string, string];

    // The confirmation names all three subcategories.
    await act(page, "deactivate", s.parent).click();
    await expect(confirmDialog(page)).toContainText(
      `„${s.parent}“ und ihre 3 Unterkategorien „${kerzen}“, „${kugeln}“ und „${sterne}“ werden deaktiviert`,
    );
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
    // Cancel changes nothing.
    await confirmDialog(page)
      .getByRole("button", { name: t("common.cancel") })
      .click();
    await expect(rowByName(page, s.parent)).toBeVisible();

    await act(page, "deactivate", s.parent).click();
    await confirmDialog(page)
      .getByRole("button", { name: t("categories.deactivate.confirm") })
      .click();
    await expect(page.getByRole("status")).toContainText(
      t("categories.deactivated.other", { count: 4 }),
    );
    await expect(rowByName(page, s.parent)).toHaveCount(0);
    await expectNoAxeViolations(page);

    // All four are deactivated and shown with the switch; adding below the parent is unavailable.
    await inactiveSwitch(page).check();
    for (const row of [s.parent, kerzen, kugeln, sterne]) {
      await expect(row === s.parent ? rowByName(page, row) : subRow(page, row)).toContainText(
        t("common.status.inactive"),
      );
    }
    const addSub = action(page, "addSub", s.parent);
    await expect(addSub).toHaveAttribute("aria-disabled", "true");
    await expect(addSub).toHaveAttribute(
      "title",
      t("categories.action.addSub.disabled", { name: s.parent }),
    );
    await addSub.click({ force: true });
    await expect(page.getByRole("dialog")).toHaveCount(0);
    await expectTouchTarget(addSub);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // Reactivating "Kerzen" reactivates the parent; the other subcategories stay deactivated.
    await act(page, "reactivate", s.full(kerzen)).click();
    await expect(confirmDialog(page)).toContainText(
      `„${s.full(kerzen)}“ und die übergeordnete Kategorie „${s.parent}“ werden reaktiviert`,
    );
    await expectNoAxeViolations(page);
    await confirmDialog(page)
      .getByRole("button", { name: t("categories.reactivate.confirm") })
      .click();
    await expect(page.getByRole("status")).toContainText(
      t("categories.reactivated.other", { count: 2 }),
    );
    await expect(rowByName(page, s.parent)).not.toContainText(t("common.status.inactive"));
    await expect(subRow(page, kerzen)).not.toContainText(t("common.status.inactive"));
    await expect(subRow(page, kugeln)).toContainText(t("common.status.inactive"));
    await expect(subRow(page, sterne)).toContainText(t("common.status.inactive"));
    await expect(action(page, "addSub", s.parent)).not.toHaveAttribute("aria-disabled", "true");
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await tearDown(page, s, s.subs);
  });

  test("a subcategory added in another browser context makes the deactivation fail, then the confirmation names it", async ({
    page,
    browser,
  }) => {
    // A long journey with axe scans: the account and category lists grow with every spec that leaves data behind, and an
    // axe scan of a list with hundreds of rows takes seconds, so the 30 s default is too tight on a loaded app instance.
    test.setTimeout(90_000);
    const s = await setUp(page);
    const extra = `Engel ${random()}`;

    // The first context has the family loaded; the second one adds a subcategory.
    const other = await browser.newContext({ viewport: page.viewportSize() });
    try {
      const otherPage = await other.newPage();
      await signInAs(otherPage, "admin", "/admin/kategorien");
      await action(otherPage, "addSub", s.parent).click();
      const dialog = otherPage.getByRole("dialog", {
        name: t("categories.form.addSubTitle", { parent: s.parent }),
      });
      await expect(accountSelect(dialog)).not.toHaveText(t("categories.form.accountChoose"));
      await nameField(dialog).fill(extra);
      await save(dialog).click();
      await expect(dialog).toBeHidden();
      await expect(subRow(otherPage, extra)).toBeVisible();
    } finally {
      await other.close();
    }

    await act(page, "deactivate", s.parent).click();
    await expect(confirmDialog(page)).not.toContainText(extra);
    await confirmDialog(page)
      .getByRole("button", { name: t("categories.deactivate.confirm") })
      .click();
    await expect(page.getByRole("alert")).toContainText(t("categories.conflict"));
    await expect(confirmDialog(page)).toHaveCount(0);
    // Nothing was deactivated.
    await expect(rowByName(page, s.parent)).not.toContainText(t("common.status.inactive"));
    await expectNoAxeViolations(page);

    // After the refresh the confirmation names the new subcategory too.
    await act(page, "deactivate", s.parent).click();
    await expect(confirmDialog(page)).toContainText(extra);
    await expect(confirmDialog(page)).toContainText("ihre 4 Unterkategorien");
    await expectNoAxeViolations(page);
    await confirmDialog(page)
      .getByRole("button", { name: t("common.cancel") })
      .click();

    await tearDown(page, s, [...s.subs, extra]);
  });
});
