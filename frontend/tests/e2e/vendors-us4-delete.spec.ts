import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";

// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// The database of the E2E container persists across tests, so every vendor name is unique per run.

async function signInAsAdmin(page: Page) {
  await page.goto("/admin/lieferanten?as=admin");
  await expect(page.getByText(t("loading"))).toHaveCount(0);
  await expect(page.getByRole("heading", { level: 1, name: t("vendors.title") })).toBeVisible();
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

const addDialog = (page: Page) => page.getByRole("dialog", { name: t("vendors.form.addTitle") });
const deleteDialog = (page: Page) =>
  page.getByRole("alertdialog", { name: t("vendors.delete.title") });
const rowOf = (page: Page, name: string) => page.getByRole("row", { name: new RegExp(name) });
const showInactive = (page: Page) => page.getByRole("switch", { name: t("vendors.showInactive") });
const deleteButton = (page: Page, name: string) =>
  page.getByRole("button", { name: t("vendors.action.delete.label", { name }) });

function uniqueName(prefix: string) {
  return `${prefix} ${Date.now()}-${test.info().project.name}-${Math.floor(Math.random() * 1e6)}`;
}

async function addVendor(page: Page, name: string, factor: string) {
  await page.getByRole("button", { name: t("vendors.add") }).click();
  await addDialog(page)
    .getByRole("textbox", { name: t("vendors.form.name") })
    .fill(name);
  await addDialog(page)
    .getByRole("textbox", { name: t("vendors.form.factor") })
    .fill(factor);
  await addDialog(page)
    .getByRole("button", { name: t("vendors.form.save") })
    .click();
  await expect(addDialog(page)).toBeHidden();
  await expect(rowOf(page, name)).toBeVisible();
}

test.describe("Vendors US4: delete", () => {
  test("add, then delete with confirmation; the vendor is gone with and without the toggle", async ({
    page,
  }) => {
    const name = uniqueName("Papierhaus");
    const started = Date.now();
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");

    await deleteButton(page, name).click();
    const dialog = deleteDialog(page);
    await expect(dialog).toBeVisible();
    await expect(dialog).toContainText(name);
    await expect(dialog).toContainText(t("vendors.delete.body", { name }));
    await expect(dialog.getByRole("button", { name: t("vendors.form.cancel") })).toBeFocused();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await dialog.getByRole("button", { name: t("vendors.delete.confirm") }).click();

    await expect(dialog).toBeHidden();
    await expect(page.getByRole("status")).toContainText(t("vendors.deleted", { name }));
    await expect(rowOf(page, name)).toHaveCount(0);
    expect(Date.now() - started).toBeLessThan(15_000);

    await showInactive(page).check();
    await expect(rowOf(page, name)).toHaveCount(0);
    await showInactive(page).uncheck();
    await expect(rowOf(page, name)).toHaveCount(0);

    await page.reload();
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expect(rowOf(page, name)).toHaveCount(0);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("a deactivated vendor can be deleted and is gone with the toggle on", async ({ page }) => {
    const name = uniqueName("Papierhaus");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");
    await page
      .getByRole("button", { name: t("vendors.action.deactivate.label", { name }) })
      .click();
    await page
      .getByRole("alertdialog", { name: t("vendors.deactivate.title") })
      .getByRole("button", { name: t("vendors.deactivate.confirm") })
      .click();
    await showInactive(page).check();
    await expect(rowOf(page, name)).toContainText(t("vendors.status.inactive"));

    await deleteButton(page, name).click();
    await deleteDialog(page)
      .getByRole("button", { name: t("vendors.delete.confirm") })
      .click();

    await expect(page.getByRole("status")).toContainText(t("vendors.deleted", { name }));
    await expect(rowOf(page, name)).toHaveCount(0);
    await expectNoAxeViolations(page);
  });

  test("the name of a deleted vendor can be used again", async ({ page }) => {
    const name = uniqueName("Papierhaus");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");
    await deleteButton(page, name).click();
    await deleteDialog(page)
      .getByRole("button", { name: t("vendors.delete.confirm") })
      .click();
    await expect(rowOf(page, name)).toHaveCount(0);

    await addVendor(page, name, "3,1");

    await expect(rowOf(page, name)).toContainText("3,10");
    await expectNoAxeViolations(page);
  });

  test("cancelling keeps the vendor and returns focus to the Löschen button", async ({ page }) => {
    const name = uniqueName("Papierhaus");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");

    await deleteButton(page, name).click();
    await expect(deleteDialog(page)).toBeVisible();
    await deleteDialog(page)
      .getByRole("button", { name: t("vendors.form.cancel") })
      .click();

    await expect(deleteDialog(page)).toBeHidden();
    await expect(rowOf(page, name)).toBeVisible();
    await expect(deleteButton(page, name)).toBeFocused();
    await expect(page.getByRole("status")).not.toContainText(t("vendors.deleted", { name }));
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("a second browser context deleting first leads to the gone message", async ({
    page,
    browser,
  }) => {
    const name = uniqueName("Papierhaus");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");

    const other = await browser.newContext({ viewport: page.viewportSize() });
    try {
      const otherPage = await other.newPage();
      await signInAsAdmin(otherPage);
      await deleteButton(otherPage, name).click();
      await deleteDialog(otherPage)
        .getByRole("button", { name: t("vendors.delete.confirm") })
        .click();
      await expect(rowOf(otherPage, name)).toHaveCount(0);
    } finally {
      await other.close();
    }

    await deleteButton(page, name).click();
    await deleteDialog(page)
      .getByRole("button", { name: t("vendors.delete.confirm") })
      .click();

    await expect(page.getByRole("alert")).toContainText(t("vendors.gone"));
    await expect(rowOf(page, name)).toHaveCount(0);
    await expectNoAxeViolations(page);
  });
});
