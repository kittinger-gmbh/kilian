import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatPercentage } from "../../src/sections/admin/taxRates/formatPercentage";

// US5: details pages of tax rates, accounts and categories.
// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// The database persists across tests: tax rate, account numbers and category names are random per
// test, and everything the test creates is deleted again at the end.
const NBSP = /\u00a0/g;
const isPhone = (page: Page) => (page.viewportSize()?.width ?? 0) < 768;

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

const inactiveSwitch = (page: Page) => page.getByRole("switch", { name: t("common.showInactive") });

/** Sets up one rate, one account and (in the page) a parent with three subcategories. */
async function setUp(page: Page) {
  const rate = uniqueRate();
  const [a] = uniqueAccounts() as [{ number: number; name: string }, unknown];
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
    await expect.poll(() => accountSelect(dialog).inputValue()).not.toBe("");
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

test.describe("Master data US5: details pages", () => {
  test("the three details pages link to each other and show fields, related items and history", async ({
    page,
  }) => {
    const s = await setUp(page);
    const label = accountLabel(s.a.number, s.a.name);
    const rate = rateLabel(s.rate).replace(NBSP, " ");

    // Tax rate: name link in the list, related account, history, no edit action.
    await page.goto("/admin/steuersaetze?as=admin");
    await page.getByRole("link", { name: rate, exact: true }).click();
    await expect
      .poll(() => new URL(page.url()).pathname)
      .toMatch(/^\/admin\/steuersaetze\/[0-9a-f-]{36}$/);
    await expect(page.getByRole("heading", { level: 1 })).toHaveText(rate);
    await expect(page).toHaveTitle(`${rate} – KILIAN`);
    await expect(page.getByRole("link", { name: t("common.back") })).toBeVisible();
    await expect(page.getByRole("button", { name: /bearbeiten/i })).toHaveCount(0);
    // The sidebar is a closed dialog on the phone.
    if (!isPhone(page)) {
      await expect(page.getByRole("link", { name: t("nav.admin.taxRates") })).toHaveAttribute(
        "aria-current",
        "page",
      );
    }
    const related = page
      .getByRole("heading", { level: 2, name: t("taxRates.related.heading") })
      .locator("xpath=..");
    await expect(related.getByRole("link", { name: label })).toBeVisible();
    await expect(page.getByRole("main").locator("ol > li").first()).toContainText(
      t("common.history.event.Created"),
    );
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // Account: reached through the related link; tax rate link and category list.
    await related.getByRole("link", { name: label }).click();
    await expect(page.getByRole("heading", { level: 1 })).toHaveText(label);
    await expect(page.getByRole("link", { name: rate, exact: true })).toBeVisible();
    // The sidebar is a closed dialog on the phone.
    if (!isPhone(page)) {
      await expect(
        page.getByRole("link", { name: t("nav.admin.proceedsAccounts") }),
      ).toHaveAttribute("aria-current", "page");
    }
    const categories = page
      .getByRole("heading", { level: 2, name: t("proceedsAccounts.related.heading") })
      .locator("xpath=..");
    await expect(categories.getByRole("link", { name: s.parent, exact: true })).toBeVisible();
    await expect(categories.getByRole("link", { name: s.full(s.subs[0]!) })).toBeVisible();
    await expect(page.getByRole("button", { name: /bearbeiten/i })).toBeVisible();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // Parent category: subcategories, not selectable.
    await categories.getByRole("link", { name: s.parent, exact: true }).click();
    await expect(page.getByRole("heading", { level: 1 })).toHaveText(s.parent);
    await expect(page).toHaveTitle(`${s.parent} – KILIAN`);
    await expect(page.getByRole("main")).toContainText(t("categories.details.selectable.no"));
    const subs = page
      .getByRole("heading", { level: 2, name: t("categories.related.heading") })
      .locator("xpath=..");
    for (const sub of s.subs) {
      await expect(subs.getByRole("link", { name: s.full(sub) })).toBeVisible();
    }
    await expectNoAxeViolations(page);

    // Subcategory: parent link, account link, selectable.
    await subs.getByRole("link", { name: s.full(s.subs[0]!) }).click();
    await expect(page.getByRole("heading", { level: 1 })).toHaveText(s.full(s.subs[0]!));
    await expect(page.getByRole("link", { name: s.parent, exact: true })).toBeVisible();
    await expect(page.getByRole("link", { name: label })).toBeVisible();
    await expect(page.getByRole("main")).toContainText(t("categories.details.selectable.yes"));
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await tearDown(page, s, s.subs);
  });

  test("a details URL opened directly leads back to the list; an item deleted elsewhere is gone", async ({
    page,
    context,
  }) => {
    const s = await setUp(page);
    await openCategories(page);
    await page.getByRole("link", { name: s.parent, exact: true }).click();
    await expect(page.getByRole("heading", { level: 1 })).toHaveText(s.parent);
    const url = page.url();

    // New tab: "Zurück" has no history to go back to and opens the list.
    const second = await context.newPage();
    await second.goto(url);
    await expect(second.getByRole("heading", { level: 1 })).toHaveText(s.parent);
    await second.getByRole("link", { name: t("common.back") }).click();
    await expect(
      second.getByRole("heading", { level: 1, name: t("categories.title") }),
    ).toBeVisible();
    await second.goto(url);
    await expect(second.getByRole("heading", { level: 1 })).toHaveText(s.parent);

    // Delete the subcategories and the parent in the first tab; the second tab reloads to "gone".
    await tearDown(page, s, s.subs);
    await second.reload();
    await expect(second.getByText(t("categories.details.gone"))).toBeVisible();
    await expect(second.getByRole("link", { name: t("common.back") })).toBeVisible();
    await expectNoAxeViolations(second);
    await second.close();
  });

  test("a User sees Kein Zugriff on every details URL and no data request is sent", async ({
    page,
  }) => {
    const requests: string[] = [];
    page.on("request", (request) => {
      if (
        new URL(request.url()).pathname.startsWith("/api/") &&
        !request.url().includes("/api/me")
      ) {
        requests.push(request.url());
      }
    });
    const zero = "00000000-0000-0000-0000-000000000000";
    for (const path of ["steuersaetze", "erloeskonten", "kategorien"]) {
      await signInAs(page, "user", `/admin/${path}/${zero}`);
      await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toBeVisible();
    }
    await expectNoAxeViolations(page);
    expect(requests.filter((url) => /tax-rates|proceeds-accounts|categories/.test(url))).toEqual(
      [],
    );
  });
});
