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
const nameOf = (dialog: ReturnType<typeof editDialog>) =>
  dialog.getByRole("textbox", { name: t("vendors.form.name") });
const factorOf = (dialog: ReturnType<typeof editDialog>) =>
  dialog.getByRole("textbox", { name: t("vendors.form.factor") });
const saveIn = (dialog: ReturnType<typeof editDialog>) =>
  dialog.getByRole("button", { name: t("vendors.form.save") });
const cancelIn = (dialog: ReturnType<typeof editDialog>) =>
  dialog.getByRole("button", { name: t("vendors.form.cancel") });

function uniqueName(prefix: string) {
  return `${prefix} ${Date.now()}-${test.info().project.name}-${Math.floor(Math.random() * 1e6)}`;
}

async function addVendor(page: Page, name: string, factor: string) {
  await page.getByRole("button", { name: t("vendors.add") }).click();
  await nameOf(addDialog(page)).fill(name);
  await factorOf(addDialog(page)).fill(factor);
  await saveIn(addDialog(page)).click();
  await expect(addDialog(page)).toBeHidden();
  await expect(page.getByRole("row", { name: new RegExp(name) })).toBeVisible();
}

async function openEdit(page: Page, name: string) {
  await page.getByRole("button", { name: t("vendors.action.edit.label", { name }) }).click();
  await expect(editDialog(page)).toBeVisible();
  await expect(nameOf(editDialog(page))).toHaveValue(name);
}

/** Opens the details page of the vendor and returns the history entries, newest first. */
async function openHistory(page: Page, name: string) {
  await page.getByRole("link", { name }).click();
  await expect(page.getByRole("heading", { level: 1, name })).toBeVisible();
  const rows = page.getByRole("main").locator("ol > li");
  await expect(rows.first()).toBeVisible();
  return rows;
}

test.describe("Vendors US2: edit", () => {
  test("changes the factor 2,50 -> 2,80 and shows it in the list and after a reload", async ({
    page,
  }) => {
    const name = uniqueName("Papierhaus");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");

    await openEdit(page, name);
    await expect(factorOf(editDialog(page))).toHaveValue("2,50");
    await expect(nameOf(editDialog(page))).toBeFocused();
    // Created/last changed are on the details page only.
    await expect(editDialog(page).getByText(/Erstellt am|Zuletzt geändert/)).toHaveCount(0);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await factorOf(editDialog(page)).fill("2,8");
    await saveIn(editDialog(page)).click();

    await expect(editDialog(page)).toBeHidden();
    await expect(page.getByRole("status")).toContainText(t("vendors.saved", { name }));
    await expect(page.getByRole("row", { name: new RegExp(name) })).toContainText("2,80");
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await page.reload();
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expect(page.getByRole("row", { name: new RegExp(name) })).toContainText("2,80");
  });

  test("refuses a rename to another vendor's name and keeps the dialog and values", async ({
    page,
  }) => {
    const first = uniqueName("Dekowelt");
    const second = uniqueName("Papierhaus");
    await signInAsAdmin(page);
    await addVendor(page, first, "1,5");
    await addVendor(page, second, "2");

    await openEdit(page, second);
    await nameOf(editDialog(page)).fill(first.toUpperCase());
    await saveIn(editDialog(page)).click();

    await expect(editDialog(page).getByText(t("vendors.error.name.duplicate"))).toBeVisible();
    await expect(nameOf(editDialog(page))).toHaveAttribute("aria-invalid", "true");
    await expect(nameOf(editDialog(page))).toBeFocused();
    await expect(nameOf(editDialog(page))).toHaveValue(first.toUpperCase());
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);

    await cancelIn(editDialog(page)).click();
    await expect(page.getByRole("row", { name: new RegExp(second) })).toBeVisible();
  });

  test("allows a rename that only changes the capitalisation of its own name", async ({ page }) => {
    const name = uniqueName("Papierhaus");
    const renamed = name.replace("Papierhaus", "PAPIERHAUS");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");

    await openEdit(page, name);
    await nameOf(editDialog(page)).fill(renamed);
    await saveIn(editDialog(page)).click();

    await expect(editDialog(page)).toBeHidden();
    await expect(page.getByRole("row", { name: new RegExp(renamed) })).toBeVisible();
  });

  test("cancel keeps the stored values", async ({ page }) => {
    const name = uniqueName("Papierhaus");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");

    await openEdit(page, name);
    await nameOf(editDialog(page)).fill("Nicht gespeichert");
    await factorOf(editDialog(page)).fill("9");
    await cancelIn(editDialog(page)).click();

    await expect(editDialog(page)).toBeHidden();
    await expect(page.getByRole("row", { name: new RegExp(name) })).toContainText("2,50");
    await expect(page.getByText("Nicht gespeichert")).toHaveCount(0);
    await expect(
      page.getByRole("button", { name: t("vendors.action.edit.label", { name }) }),
    ).toBeFocused();

    await openEdit(page, name);
    await expect(factorOf(editDialog(page))).toHaveValue("2,50");
  });

  test("a second browser context saving with a stale version is refused with the conflict message", async ({
    page,
    browser,
  }) => {
    const name = uniqueName("Papierhaus");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");
    await openEdit(page, name);

    const other = await browser.newContext({ viewport: page.viewportSize() });
    try {
      const otherPage = await other.newPage();
      await signInAsAdmin(otherPage);
      await openEdit(otherPage, name);
      await factorOf(editDialog(otherPage)).fill("3,1");
      await saveIn(editDialog(otherPage)).click();
      await expect(editDialog(otherPage)).toBeHidden();
    } finally {
      await other.close();
    }

    await factorOf(editDialog(page)).fill("2,8");
    await saveIn(editDialog(page)).click();

    await expect(editDialog(page).getByText(t("vendors.conflict"))).toBeVisible();
    await expect(editDialog(page)).toBeVisible();
    await expect(factorOf(editDialog(page))).toHaveValue("3,10");
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);

    await factorOf(editDialog(page)).fill("2,8");
    await saveIn(editDialog(page)).click();
    await expect(editDialog(page)).toBeHidden();
    await expect(page.getByRole("row", { name: new RegExp(name) })).toContainText("2,80");
  });

  test("the history on the details page lists every event with one entry per action and one line per changed field", async ({
    page,
  }) => {
    const name = uniqueName("Papierhaus");
    const renamed = `${name} neu`;
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");

    // 1) factor only
    await openEdit(page, name);
    await factorOf(editDialog(page)).fill("2,8");
    await saveIn(editDialog(page)).click();
    await expect(editDialog(page)).toBeHidden();

    // 2) name and factor together
    await openEdit(page, name);
    await nameOf(editDialog(page)).fill(renamed);
    await factorOf(editDialog(page)).fill("3");
    await saveIn(editDialog(page)).click();
    await expect(editDialog(page)).toBeHidden();

    // The edit dialog shows neither history nor created/last changed any more.
    await openEdit(page, renamed);
    await expect(editDialog(page).locator("details")).toHaveCount(0);
    await expect(editDialog(page).getByText(t("common.history.title"))).toHaveCount(0);
    await expect(editDialog(page).getByText(/Erstellt am|Zuletzt geändert/)).toHaveCount(0);
    await cancelIn(editDialog(page)).click();

    const rows = await openHistory(page, renamed);
    await expect(rows).toHaveCount(3);
    // One line per changed field inside the same entry: header line first, then Name, Kalkulation.
    await expect(rows.nth(0).locator("> *")).toHaveText([
      /\d{2}\.\d{2}\.\d{4}, \d{2}:\d{2} · Geändert von /,
      `Name: ${name} → ${renamed}`,
      "Kalkulation: 2,80 → 3,00",
    ]);
    await expect(rows.nth(1).locator("> *")).toHaveText([
      /· Geändert von /,
      "Kalkulation: 2,50 → 2,80",
    ]);
    await expect(rows.nth(2).locator("> *")).toHaveText([
      /· Angelegt von /,
      `Name: ${name}`,
      "Kalkulation: 2,50",
      `Status: ${t("vendors.status.active")}`,
    ]);
    await expect(rows.nth(2)).not.toContainText("→");
    await expect(rows.nth(0)).toContainText(/\d{2}\.\d{2}\.\d{4}, \d{2}:\d{2}/);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });
});
