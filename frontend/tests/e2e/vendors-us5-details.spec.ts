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
  await expect(page.getByRole("link", { name })).toBeVisible();
}

/** Renames and changes the factor in one save, which creates one entry with two changed fields. */
async function editNameAndFactor(page: Page, name: string, renamed: string, factor: string) {
  await page.getByRole("button", { name: t("vendors.action.edit.label", { name }) }).click();
  await expect(editDialog(page)).toBeVisible();
  await editDialog(page)
    .getByRole("textbox", { name: t("vendors.form.name") })
    .fill(renamed);
  await editDialog(page)
    .getByRole("textbox", { name: t("vendors.form.factor") })
    .fill(factor);
  await editDialog(page)
    .getByRole("button", { name: t("vendors.form.save") })
    .click();
  await expect(editDialog(page)).toBeHidden();
  await expect(page.getByRole("link", { name: renamed })).toBeVisible();
}

test.describe("Vendors US5: details page", () => {
  test("opens from the name link, shows the fields and one history line per changed field", async ({
    page,
  }) => {
    const name = uniqueName("Dekowelt");
    const renamed = `${name} neu`;
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");
    await editNameAndFactor(page, name, renamed, "2,8");

    await page.getByRole("link", { name: renamed }).click();
    await expect(page).toHaveURL(/\/admin\/lieferanten\/[0-9a-f-]{36}$/);
    await expect(page.getByRole("heading", { level: 1, name: renamed })).toBeVisible();
    await expect(page).toHaveTitle(`${renamed} – KILIAN`);

    // Data block, then the created/last-changed group (no heading, between two lines); the name is only the heading.
    const dd = (term: string) =>
      page.locator("dl > div").filter({ has: page.getByText(term, { exact: true }) });
    await expect(dd(t("vendors.column.factor"))).toContainText("2,80");
    await expect(dd(t("vendors.details.status"))).toContainText(t("vendors.status.active"));
    await expect(page.getByRole("main").locator("dd").filter({ hasText: renamed })).toHaveCount(0);
    const stamps = page.getByRole("group", { name: t("vendors.details.stamps") });
    await expect(stamps).toBeVisible();
    await expect(stamps.getByRole("heading")).toHaveCount(0);
    await expect(stamps).toHaveCSS("border-top-width", "1px");
    await expect(stamps).toHaveCSS("border-bottom-width", "1px");
    await expect(dd(t("vendors.details.created"))).toContainText(
      /\d{2}\.\d{2}\.\d{4}, \d{2}:\d{2} von /,
    );
    await expect(dd(t("vendors.details.lastChanged"))).toContainText(
      /\d{2}\.\d{2}\.\d{4}, \d{2}:\d{2} von /,
    );

    // History is expanded: no <details>, newest entry first, one line per changed field.
    await expect(
      page.getByRole("heading", { level: 2, name: t("common.history.title") }),
    ).toBeVisible();
    await expect(page.locator("details")).toHaveCount(0);
    const entries = page.getByRole("main").locator("ol > li");
    await expect(entries).toHaveCount(2);
    await expect(entries.nth(0).locator("> *")).toHaveText([
      /\d{2}\.\d{2}\.\d{4}, \d{2}:\d{2} · Geändert von /,
      `Name: ${name} → ${renamed}`,
      "Kalkulation: 2,50 → 2,80",
    ]);
    await expect(entries.nth(1).locator("> *")).toHaveText([
      /· Angelegt von /,
      `Name: ${name}`,
      "Kalkulation: 2,50",
      `Status: ${t("vendors.status.active")}`,
    ]);

    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // Back link, then browser back/forward.
    await page.getByRole("link", { name: t("common.back") }).click();
    await expect.poll(() => new URL(page.url()).pathname).toBe("/admin/lieferanten");
    await expect(page.getByRole("heading", { level: 1, name: t("vendors.title") })).toBeVisible();
    // The back link stepped back in the history, so forward leads to the details page again.
    await page.goForward();
    await expect(page.getByRole("heading", { level: 1, name: renamed })).toBeVisible();
  });

  test("survives a reload of the direct URL and shows the deactivated state in text", async ({
    page,
  }) => {
    const name = uniqueName("Bastelbude");
    await signInAsAdmin(page);
    await addVendor(page, name, "3");
    await page
      .getByRole("button", { name: t("vendors.action.deactivate.label", { name }) })
      .click();
    await page
      .getByRole("alertdialog")
      .getByRole("button", { name: t("vendors.deactivate.confirm") })
      .click();
    await expect(page.getByRole("link", { name })).toHaveCount(0);
    await page.getByRole("switch", { name: t("vendors.showInactive") }).check();
    await page.getByRole("link", { name }).click();
    await expect(page.getByRole("heading", { level: 1 })).toContainText(name);

    await page.reload();
    const h1 = page.getByRole("heading", { level: 1 });
    await expect(h1).toContainText(name);
    await expect(h1).toContainText(t("vendors.status.inactive"));
    await expect(
      page
        .locator("dl > div")
        .filter({ has: page.getByText(t("vendors.details.status"), { exact: true }) })
        .locator("dd"),
    ).toHaveText(t("vendors.status.inactive"));
    const entries = page.getByRole("main").locator("ol > li");
    await expect(entries.first().locator("> *")).toHaveText([
      /· Deaktiviert von /,
      `Status: ${t("vendors.status.active")} → ${t("vendors.status.inactive")}`,
    ]);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("deactivates and reactivates from the details page with confirmation", async ({ page }) => {
    const name = uniqueName("Farbenfroh");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");
    await page.getByRole("link", { name }).click();
    await expect(page.getByRole("heading", { level: 1, name })).toBeVisible();

    await page
      .getByRole("button", { name: t("vendors.action.deactivate.label", { name }) })
      .click();
    const dialog = page.getByRole("alertdialog");
    await expect(dialog).toBeVisible();
    await dialog.getByRole("button", { name: t("vendors.deactivate.confirm") }).click();
    await expect(page.getByText(t("vendors.deactivated", { name }))).toBeVisible();
    await expect(page.getByRole("heading", { level: 1 })).toContainText(
      t("vendors.status.inactive"),
    );
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await page
      .getByRole("button", { name: t("vendors.action.reactivate.label", { name }) })
      .click();
    await page
      .getByRole("alertdialog")
      .getByRole("button", { name: t("vendors.reactivate.confirm") })
      .click();
    await expect(page.getByText(t("vendors.reactivated", { name }))).toBeVisible();
    await expect(page.getByRole("heading", { level: 1 })).not.toContainText(
      t("vendors.status.inactive"),
    );
    // Both changes are in the history, newest first.
    const entries = page.getByRole("main").locator("ol > li");
    await expect(entries).toHaveCount(3);
    await expect(entries.nth(0)).toContainText(t("common.history.event.Reactivated"));
    await expect(entries.nth(1)).toContainText(t("common.history.event.Deactivated"));
  });

  test("edits from the details page and refreshes the page", async ({ page }) => {
    const name = uniqueName("Stoffwelt");
    const renamed = `${name} neu`;
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");
    await page.getByRole("link", { name }).click();

    await page.getByRole("button", { name: t("vendors.action.edit.label", { name }) }).click();
    const dialog = page.getByRole("dialog", { name: t("vendors.form.editTitle") });
    await dialog.getByRole("textbox", { name: t("vendors.form.name") }).fill(renamed);
    await dialog.getByRole("textbox", { name: t("vendors.form.factor") }).fill("3");
    await dialog.getByRole("button", { name: t("vendors.form.save") }).click();
    await expect(dialog).toBeHidden();

    await expect(page.getByRole("heading", { level: 1, name: renamed })).toBeVisible();
    await expect(page.getByText(t("vendors.saved", { name: renamed }))).toBeVisible();
    await expect(page.getByRole("main").locator("dd").first()).toHaveText("3,00");
    const entries = page.getByRole("main").locator("ol > li");
    await expect(entries.first().locator("> *")).toHaveText([
      /· Geändert von /,
      `Name: ${name} → ${renamed}`,
      "Kalkulation: 2,50 → 3,00",
    ]);
  });

  test("deletes from the details page with confirmation and returns to the list", async ({
    page,
  }) => {
    const name = uniqueName("Weg");
    await signInAsAdmin(page);
    await addVendor(page, name, "2,5");
    await page.getByRole("link", { name }).click();

    await page.getByRole("button", { name: t("vendors.action.delete.label", { name }) }).click();
    const dialog = page.getByRole("alertdialog");
    await dialog.getByRole("button", { name: t("vendors.form.cancel") }).click();
    await expect(page.getByRole("heading", { level: 1, name })).toBeVisible();

    await page.getByRole("button", { name: t("vendors.action.delete.label", { name }) }).click();
    await page
      .getByRole("alertdialog")
      .getByRole("button", { name: t("vendors.delete.confirm") })
      .click();
    await expect(page).toHaveURL(/\/admin\/lieferanten$/);
    await expect(page.getByText(t("vendors.deleted", { name }))).toBeVisible();
    await expect(page.getByRole("link", { name })).toHaveCount(0);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("shows the gone message for an unknown vendor and Users get no access", async ({ page }) => {
    await page.goto("/admin/lieferanten/00000000-0000-0000-0000-00000000dead?as=admin");
    await expect(page.getByText(t("vendors.details.gone"))).toBeVisible();
    await expect(page.getByRole("link", { name: t("common.back") })).toBeVisible();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await page.goto("/admin/lieferanten/00000000-0000-0000-0000-00000000dead?as=user");
    await expect(page.getByText(t("error.forbidden.title"))).toBeVisible();
  });
});
