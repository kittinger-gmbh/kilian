import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseRksvCategory } from "./support/fiscal";
import { chooseSearchable } from "./searchableSelect";
import { freeAccountNumbers, freeTaxRates } from "./freeMasterData";
import { formatPercentage } from "../../src/sections/admin/taxRates/formatPercentage";

// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// The database persists across tests: account numbers, names and tax rates are random per test, and
// the "no active tax rate" case stubs the tax rate list instead of changing shared data.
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

/** An account number 4000..4999 and a name that are very unlikely to exist already. */
async function uniqueAccount(page: Page) {
  const [number] = (await freeAccountNumbers(page, 1)) as [number];
  return { number, name: `E2E Erlöse ${number}-${Math.random().toString(36).slice(2, 7)}` };
}

const asInput = (value: number) => String(value).replace(".", ",");
const rateLabel = (value: number) => formatPercentage(value);
const accountLabel = (number: number, name: string) => `${number} – ${name}`;

// Tax rate page helpers.
const rateAddDialog = (page: Page) =>
  page.getByRole("dialog", { name: t("taxRates.form.addTitle") });
const rateAction = (page: Page, key: "deactivate" | "reactivate" | "delete", value: number) =>
  page.getByRole("button", { name: t(`taxRates.action.${key}.label`, { name: rateLabel(value) }) });

// Account page helpers.
const addDialog = (page: Page) =>
  page.getByRole("dialog", { name: t("proceedsAccounts.form.addTitle") });
const editDialog = (page: Page) =>
  page.getByRole("dialog", { name: t("proceedsAccounts.form.editTitle") });
const confirmDialog = (page: Page) => page.getByRole("alertdialog");
const numberField = (page: Page) =>
  addDialog(page).getByRole("textbox", { name: t("proceedsAccounts.form.number") });
const nameField = (dialog: Locator) =>
  dialog.getByRole("textbox", { name: t("proceedsAccounts.form.name") });
const rateSelect = (page: Page) =>
  addDialog(page).getByRole("combobox", { name: t("proceedsAccounts.form.taxRate") });
const saveButton = (dialog: Locator) =>
  dialog.getByRole("button", { name: t("proceedsAccounts.form.save") });
const accountRow = (page: Page, number: number) =>
  page.getByRole("row", { name: new RegExp(`^${number} –`) });
const accountAction = (
  page: Page,
  key: "edit" | "deactivate" | "reactivate" | "delete",
  number: number,
  name: string,
) =>
  page.getByRole("button", {
    name: t(`proceedsAccounts.action.${key}.label`, { name: accountLabel(number, name) }),
  });
const showInactive = (page: Page) => page.getByRole("switch", { name: t("common.showInactive") });
const addButton = (page: Page) => page.getByRole("button", { name: t("proceedsAccounts.add") });

/** On the phone the sidebar links are sub-entries of Admin in the burger menu. */
async function openFromSidebar(page: Page) {
  if (isPhone(page)) {
    await page.getByRole("button", { name: t("menu.open") }).click();
  }
  await sidebarOrMenu(page)
    .getByRole("link", { name: t("nav.admin.proceedsAccounts") })
    .click();
  await expect(
    page.getByRole("heading", { level: 1, name: t("proceedsAccounts.title") }),
  ).toBeVisible();
}

async function addRate(page: Page, value: number) {
  await page.getByRole("button", { name: t("taxRates.add") }).click();
  await rateAddDialog(page)
    .getByRole("textbox", { name: t("taxRates.form.percentage") })
    .fill(asInput(value));
  await chooseRksvCategory(rateAddDialog(page));
  await rateAddDialog(page)
    .getByRole("button", { name: t("taxRates.form.save") })
    .click();
  await expect(rateAddDialog(page)).toBeHidden();
}

async function selectRate(page: Page, value: number) {
  const select = rateSelect(page);
  const wanted = rateLabel(value).replace(NBSP, " ");
  await chooseSearchable(select, wanted);
}

async function addAccount(page: Page, number: number, name: string, rate: number) {
  await addButton(page).click();
  await numberField(page).fill(String(number));
  await nameField(addDialog(page)).fill(name);
  await selectRate(page, rate);
  await saveButton(addDialog(page)).click();
  await expect(addDialog(page)).toBeHidden();
  await expect(accountRow(page, number)).toBeVisible();
}

test.describe("Proceeds accounts US2: maintain proceeds accounts", () => {
  test("an Admin finds Konten in the sidebar and opens the list", async ({ page }) => {
    await signInAs(page, "admin", "/admin");
    await openFromSidebar(page);

    await expect.poll(() => new URL(page.url()).pathname).toBe("/admin/konten");
    await expect(page).toHaveTitle(/Konten – KILIAN/);
    const add = addButton(page);
    await expect(add).toHaveAttribute("title", t("proceedsAccounts.add"));
    const box = await add.boundingBox();
    expect(box?.width).toBeGreaterThanOrEqual(44);
    expect(box?.height).toBeGreaterThanOrEqual(44);
    await expect(page.getByRole("searchbox")).toHaveAttribute(
      "placeholder",
      t("proceedsAccounts.search.placeholder"),
    );
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("adds, renames, refuses bad and duplicate numbers, deactivates, reactivates and deletes", async ({
    page,
  }) => {
    // A long journey with axe scans: the account and category lists grow with every spec that leaves data behind, and an
    // axe scan of a list with hundreds of rows takes seconds, so the 30 s default is too tight on a loaded app instance.
    test.setTimeout(90_000);
    const [rate] = (await freeTaxRates(page, 1)) as [number];
    const { number, name } = await uniqueAccount(page);
    const renamed = `${name} neu`;

    await signInAs(page, "admin", "/admin/steuersaetze");
    await addRate(page, rate);

    await page.goto("/admin/konten?as=admin");
    await expect(page.getByText(t("loading"))).toHaveCount(0);

    // The add dialog: focus on the number, only a placeholder preselected.
    await addButton(page).click();
    await expect(numberField(page)).toBeFocused();
    // The tax rate and the type appear as soon as four digits of a 4xxx number are typed; an asset number takes none.
    await expect(rateSelect(page)).toHaveCount(0);
    await numberField(page).fill("2000");
    await expect(addDialog(page)).toContainText(t("accounts.type.asset"));
    await expect(rateSelect(page)).toHaveCount(0);
    await numberField(page).fill(String(number));
    await expect(addDialog(page)).toContainText(t("accounts.type.proceeds"));
    await expect(rateSelect(page)).toContainText(t("proceedsAccounts.form.taxRateChoose"));
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
    await addDialog(page)
      .getByRole("button", { name: t("common.cancel") })
      .click();

    await addAccount(page, number, name, rate);
    await expect(page.getByRole("status")).toContainText(
      t("proceedsAccounts.created", { name: accountLabel(number, name) }),
    );
    await expect(accountRow(page, number)).toContainText(rateLabel(rate).replace(NBSP, " "));
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // The row actions are 44 px icon buttons with a tooltip.
    for (const key of ["edit", "deactivate", "delete"] as const) {
      const button = accountAction(page, key, number, name);
      await expect(button).toHaveAttribute(
        "title",
        t(`proceedsAccounts.action.${key}.label`, { name: accountLabel(number, name) }),
      );
      const box = (await button.boundingBox())!;
      expect(box.width).toBeGreaterThanOrEqual(44);
      expect(box.height).toBeGreaterThanOrEqual(44);
    }

    // Number and tax rate cannot be changed; the name can.
    await accountAction(page, "edit", number, name).click();
    const edit = editDialog(page);
    await expect(nameField(edit)).toHaveValue(name);
    await expect(edit.getByRole("textbox")).toHaveCount(1);
    await expect(edit.getByRole("combobox")).toHaveCount(0);
    await expect(edit).toContainText(String(number));
    await expect(edit).toContainText(t("proceedsAccounts.form.readOnlyNote"));
    await expectNoAxeViolations(page);
    await nameField(edit).fill(renamed);
    await saveButton(edit).click();
    await expect(edit).toBeHidden();
    await expect(page.getByRole("status")).toContainText(
      t("proceedsAccounts.saved", { name: accountLabel(number, renamed) }),
    );
    await expect(accountRow(page, number)).toContainText(renamed);

    // The same number again, and numbers outside 4000-4999, are refused at the field.
    await addButton(page).click();
    await numberField(page).fill(String(number));
    await nameField(addDialog(page)).fill(`${renamed} zwei`);
    await selectRate(page, rate);
    await saveButton(addDialog(page)).click();
    await expect(
      addDialog(page).getByText(t("proceedsAccounts.error.number.duplicate")),
    ).toBeVisible();
    await expect(numberField(page)).toHaveAttribute("aria-invalid", "true");
    await expectNoAxeViolations(page);
    for (const bad of ["3999", "5000", "400", "40200", "abc"]) {
      await numberField(page).fill(bad);
      await saveButton(addDialog(page)).click();
      // Four digits outside both ranges get the range message, anything else the format message.
      const message = /^\d{4}$/.test(bad)
        ? t("accounts.range")
        : t("proceedsAccounts.error.number");
      await expect(addDialog(page).getByText(message, { exact: true })).toBeVisible();
      await expect(numberField(page)).toHaveAttribute("aria-invalid", "true");
      await expect(numberField(page)).toBeFocused();
    }
    // The same name in other capitalisation is refused at the name field.
    await numberField(page).fill(String(number === 4999 ? 4998 : number + 1));
    await nameField(addDialog(page)).fill(` ${renamed.toUpperCase()} `);
    await saveButton(addDialog(page)).click();
    await expect(
      addDialog(page).getByText(t("proceedsAccounts.error.name.duplicate")),
    ).toBeVisible();
    await expectNoHorizontalScroll(page);
    await addDialog(page)
      .getByRole("button", { name: t("common.cancel") })
      .click();

    // Deactivate: hidden until the switch is on, then reactivate.
    await accountAction(page, "deactivate", number, renamed).click();
    await expect(confirmDialog(page)).toContainText(t("proceedsAccounts.deactivate.body"));
    await expectNoAxeViolations(page);
    await confirmDialog(page)
      .getByRole("button", { name: t("proceedsAccounts.deactivate.confirm") })
      .click();
    await expect(accountRow(page, number)).toHaveCount(0);
    await showInactive(page).check();
    await expect(accountRow(page, number)).toContainText(t("common.status.inactive"));
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await accountAction(page, "reactivate", number, renamed).click();
    await expect(confirmDialog(page)).toContainText(t("proceedsAccounts.reactivate.body"));
    await confirmDialog(page)
      .getByRole("button", { name: t("proceedsAccounts.reactivate.confirm") })
      .click();
    await expect(page.getByRole("status")).toContainText(
      t("proceedsAccounts.reactivated", { name: accountLabel(number, renamed) }),
    );
    await showInactive(page).uncheck();

    // Delete it; the number is free again.
    await accountAction(page, "delete", number, renamed).click();
    await expect(confirmDialog(page)).toContainText(t("proceedsAccounts.delete.body"));
    await confirmDialog(page)
      .getByRole("button", { name: t("proceedsAccounts.delete.confirm") })
      .click();
    await expect(accountRow(page, number)).toHaveCount(0);
    await addAccount(page, number, name, rate);
    await accountAction(page, "delete", number, name).click();
    await confirmDialog(page)
      .getByRole("button", { name: t("proceedsAccounts.delete.confirm") })
      .click();
    await expect(accountRow(page, number)).toHaveCount(0);

    // Clean up the tax rate.
    await page.goto("/admin/steuersaetze?as=admin");
    await rateAction(page, "delete", rate).click();
    await confirmDialog(page)
      .getByRole("button", { name: t("taxRates.delete.confirm") })
      .click();
    await expect(rateAction(page, "delete", rate)).toHaveCount(0);
  });

  test("without an active tax rate a hint links to Steuersätze for Erlöskonten", async ({
    page,
  }) => {
    // Shared data stays untouched: the list is answered as if every rate were deactivated.
    await page.route("**/api/tax-rates", (route) => {
      if (route.request().method() !== "GET") return route.continue();
      return route.fulfill({ status: 200, contentType: "application/json", body: "[]" });
    });
    await signInAs(page, "admin", "/admin/konten");

    // Asset accounts need no tax rate, so adding stays possible; the hint shows with a 4xxx number.
    const add = addButton(page);
    await expect(add).not.toHaveAttribute("aria-disabled", "true");
    await add.click();
    await expect(addDialog(page)).toBeVisible();
    await expect(rateSelect(page)).toHaveCount(0);
    await numberField(page).fill("4000");
    await expect(rateSelect(page)).toBeVisible();
    await expect(addDialog(page).getByText(t("proceedsAccounts.needTaxRate"))).toBeVisible();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await addDialog(page)
      .getByRole("link", { name: t("proceedsAccounts.toTaxRates") })
      .click();
    await expect.poll(() => new URL(page.url()).pathname).toBe("/admin/steuersaetze");
    await expect(page.getByRole("heading", { level: 1, name: t("taxRates.title") })).toBeVisible();
  });

  test("reactivation is blocked while the tax rate is deactivated and the message links to the rate", async ({
    page,
  }) => {
    const [rate] = (await freeTaxRates(page, 1)) as [number];
    const { number, name } = await uniqueAccount(page);

    await signInAs(page, "admin", "/admin/steuersaetze");
    await addRate(page, rate);
    await page.goto("/admin/konten?as=admin");
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await addAccount(page, number, name, rate);

    // Deactivate the account, then its tax rate (the account keeps the rate).
    await accountAction(page, "deactivate", number, name).click();
    await confirmDialog(page)
      .getByRole("button", { name: t("proceedsAccounts.deactivate.confirm") })
      .click();
    await expect(accountRow(page, number)).toHaveCount(0);
    await page.goto("/admin/steuersaetze?as=admin");
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await rateAction(page, "deactivate", rate).click();
    await confirmDialog(page)
      .getByRole("button", { name: t("taxRates.deactivate.confirm") })
      .click();
    await expect(rateAction(page, "deactivate", rate)).toHaveCount(0);

    // The account list shows the rate with the badge; reactivating is refused.
    await page.goto("/admin/konten?as=admin");
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await showInactive(page).check();
    await expect(accountRow(page, number)).toContainText(t("common.status.inactive"));
    await accountAction(page, "reactivate", number, name).click();
    await confirmDialog(page)
      .getByRole("button", { name: t("proceedsAccounts.reactivate.confirm") })
      .click();

    const alert = page.getByRole("alert").filter({
      hasText: t("proceedsAccounts.reactivationBlocked.before").trim(),
    });
    await expect(alert).toBeVisible();
    await expect(accountRow(page, number)).toContainText(t("common.status.inactive"));
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // The message stays until closed and links to the tax rate.
    const link = alert.getByRole("link");
    await expect(link).toHaveText(rateLabel(rate).replace(NBSP, " "));
    await link.click();
    await expect
      .poll(() => new URL(page.url()).pathname)
      .toMatch(/^\/admin\/steuersaetze\/[0-9a-f-]{36}$/);
    // The link resolves to the rate's details page (US5), which shows the deactivated rate.
    await expect(page.getByRole("heading", { level: 1 })).toContainText(
      rateLabel(rate).replace(NBSP, " "),
    );
    await expect(page.getByRole("heading", { level: 1 })).toContainText(
      t("common.status.inactive"),
    );

    // Clean up: reactivate the rate, then delete the account and the rate.
    await page.goto("/admin/steuersaetze?as=admin");
    await showInactive(page).check();
    await rateAction(page, "reactivate", rate).click();
    await confirmDialog(page)
      .getByRole("button", { name: t("taxRates.reactivate.confirm") })
      .click();
    await expect(rateAction(page, "reactivate", rate)).toHaveCount(0);
    await page.goto("/admin/konten?as=admin");
    await showInactive(page).check();
    await accountAction(page, "delete", number, name).click();
    await confirmDialog(page)
      .getByRole("button", { name: t("proceedsAccounts.delete.confirm") })
      .click();
    await expect(accountRow(page, number)).toHaveCount(0);
    await page.goto("/admin/steuersaetze?as=admin");
    await rateAction(page, "delete", rate).click();
    await confirmDialog(page)
      .getByRole("button", { name: t("taxRates.delete.confirm") })
      .click();
  });

  test("a User gets Kein Zugriff on /admin/konten and no account request is sent", async ({
    page,
  }) => {
    const requests: string[] = [];
    page.on("request", (request) => {
      if (new URL(request.url()).pathname.startsWith("/api/proceeds-accounts")) {
        requests.push(request.url());
      }
    });

    await signInAs(page, "user", "/admin/konten");

    await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toBeVisible();
    await expect(addButton(page)).toHaveCount(0);
    await expectNoAxeViolations(page);
    expect(requests).toEqual([]);
  });
});
