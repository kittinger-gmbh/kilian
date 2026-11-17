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
const editDialog = (page: Page) => page.getByRole("dialog", { name: t("vendors.form.editTitle") });
const rowOf = (page: Page, name: string) => page.getByRole("row", { name: new RegExp(name) });
const showInactive = (page: Page) => page.getByRole("switch", { name: t("vendors.showInactive") });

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

const deactivate = (page: Page, name: string) =>
  page.getByRole("button", { name: t("vendors.action.deactivate.label", { name }) });
const reactivate = (page: Page, name: string) =>
  page.getByRole("button", { name: t("vendors.action.reactivate.label", { name }) });

/** The row buttons only open the confirmation dialog; the change is sent on confirm. */
async function confirmChange(page: Page, kind: "deactivate" | "reactivate") {
  const dialog = page.getByRole("alertdialog", { name: t(`vendors.${kind}.title`) });
  await expect(dialog).toBeVisible();
  await dialog.getByRole("button", { name: t(`vendors.${kind}.confirm`) }).click();
  await expect(dialog).toHaveCount(0);
}

test.describe("Vendors US3: deactivate and reactivate", () => {
  test("deactivating removes the vendor from the list; the toggle shows it with the Deaktiviert badge", async ({
    page,
  }) => {
    const name = uniqueName("Papierhaus");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");
    await expect(showInactive(page)).not.toBeChecked();
    const headerCount = await page.getByRole("columnheader").count();
    expect(headerCount).toBe(4);

    await deactivate(page, name).click();
    const confirmDialog = page.getByRole("alertdialog", { name: t("vendors.deactivate.title") });
    await expect(confirmDialog).toContainText(t("vendors.deactivate.body", { name }));
    await expectNoAxeViolations(page);
    await confirmDialog.getByRole("button", { name: t("vendors.form.cancel") }).click();
    await expect(confirmDialog).toHaveCount(0);
    await expect(rowOf(page, name)).toBeVisible();
    await deactivate(page, name).click();
    await confirmChange(page, "deactivate");

    await expect(page.getByRole("status")).toContainText(t("vendors.deactivated", { name }));
    await expect(page.getByRole("dialog")).toHaveCount(0);
    await expect(rowOf(page, name)).toHaveCount(0);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await showInactive(page).check();
    await expect(rowOf(page, name)).toBeVisible();
    // The badge sits in the Name cell next to the name; there is no Status column and the
    // table keeps its four columns (Name, Faktor, Aktive Artikel, Aktionen) (on the phone the header row is visually hidden by design).
    const nameCell = rowOf(page, name).getByRole("rowheader");
    await expect(nameCell).toContainText(name);
    await expect(nameCell.getByText(t("vendors.status.inactive"))).toBeVisible();
    await expect(page.getByRole("columnheader")).toHaveCount(headerCount);
    await expect(page.getByRole("columnheader", { name: "Status" })).toHaveCount(0);
    await expect(reactivate(page, name)).toBeVisible();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await showInactive(page).uncheck();
    await expect(rowOf(page, name)).toHaveCount(0);

    // The toggle is off again after a reload.
    await showInactive(page).check();
    await page.reload();
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expect(showInactive(page)).not.toBeChecked();
  });

  test("reactivating keeps the vendor in the list after the toggle is switched off", async ({
    page,
  }) => {
    const name = uniqueName("Papierhaus");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");
    await deactivate(page, name).click();
    await confirmChange(page, "deactivate");
    await expect(rowOf(page, name)).toHaveCount(0);
    await showInactive(page).check();
    await expect(rowOf(page, name)).toContainText(t("vendors.status.inactive"));

    await reactivate(page, name).click();
    await confirmChange(page, "reactivate");

    await expect(page.getByRole("status")).toContainText(t("vendors.reactivated", { name }));
    await expect(rowOf(page, name)).not.toContainText(t("vendors.status.inactive"));
    await expect(deactivate(page, name)).toBeVisible();

    await showInactive(page).uncheck();
    await expect(rowOf(page, name)).toBeVisible();
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);
  });

  test("editing a deactivated vendor keeps it deactivated", async ({ page }) => {
    const name = uniqueName("Papierhaus");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");
    await deactivate(page, name).click();
    await confirmChange(page, "deactivate");
    await showInactive(page).check();
    await expect(rowOf(page, name)).toBeVisible();

    await page.getByRole("button", { name: t("vendors.action.edit.label", { name }) }).click();
    await expect(editDialog(page)).toBeVisible();
    await expect(editDialog(page).getByText(t("vendors.form.statusInactive"))).toBeVisible();
    await expectNoAxeViolations(page);
    await editDialog(page)
      .getByRole("textbox", { name: t("vendors.form.factor") })
      .fill("3,2");
    await editDialog(page)
      .getByRole("button", { name: t("vendors.form.save") })
      .click();
    await expect(editDialog(page)).toBeHidden();

    await expect(rowOf(page, name)).toContainText("3,20");
    await expect(rowOf(page, name)).toContainText(t("vendors.status.inactive"));
    await expect(reactivate(page, name)).toBeVisible();

    await showInactive(page).uncheck();
    await expect(rowOf(page, name)).toHaveCount(0);
  });

  test("a second browser context deactivating first leads to the conflict message", async ({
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
      await deactivate(otherPage, name).click();
      await confirmChange(otherPage, "deactivate");
      await expect(rowOf(otherPage, name)).toHaveCount(0);
    } finally {
      await other.close();
    }

    await deactivate(page, name).click();
    await confirmChange(page, "deactivate");

    await expect(page.getByRole("alert")).toContainText(t("vendors.conflict"));
    await expect(rowOf(page, name)).toHaveCount(0);
    await expectNoAxeViolations(page);
  });
});
