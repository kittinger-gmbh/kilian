import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseRksvCategory } from "./support/fiscal";
import { freeTaxRates } from "./freeMasterData";
import { formatPercentage } from "../../src/sections/admin/taxRates/formatPercentage";

// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// The database persists across tests, so every rate is a random value with two decimals.
const isPhone = (page: Page) => (page.viewportSize()?.width ?? 0) < 768;

/** The sidebar on desktop, the burger menu on the phone (the admin index tiles repeat these links). */
const sidebarOrMenu = (page: Page) =>
  isPhone(page)
    ? page.getByRole("dialog", { name: t("menu.label") })
    : page.getByRole("complementary", { name: t("sidebar.label") });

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

/** The German input text for a rate, e.g. 12.5 -> "12,5". */
const asInput = (value: number) => String(value).replace(".", ",");
const label = (value: number) => formatPercentage(value);
const addDialog = (page: Page) => page.getByRole("dialog", { name: t("taxRates.form.addTitle") });
const confirmDialog = (page: Page) => page.getByRole("alertdialog");
const rowOf = (page: Page, value: number) =>
  page.getByRole("row", { name: new RegExp(`^${label(value).replace("\u00a0", "\\s")}\\s`) });
const showInactive = (page: Page) => page.getByRole("switch", { name: t("common.showInactive") });
const action = (page: Page, key: "deactivate" | "reactivate" | "delete", value: number) =>
  page.getByRole("button", { name: t(`taxRates.action.${key}.label`, { name: label(value) }) });
const field = (page: Page) =>
  addDialog(page).getByRole("textbox", { name: t("taxRates.form.percentage") });

/** On the phone the sidebar links are sub-entries of Admin in the burger menu. */
async function openFromSidebar(page: Page) {
  if (isPhone(page)) {
    await page.getByRole("button", { name: t("menu.open") }).click();
  }
  await sidebarOrMenu(page)
    .getByRole("link", { name: t("nav.admin.taxRates") })
    .click();
  await expect(page.getByRole("heading", { level: 1, name: t("taxRates.title") })).toBeVisible();
}

async function addRate(page: Page, value: number) {
  await page.getByRole("button", { name: t("taxRates.add") }).click();
  await field(page).fill(asInput(value));
  // Feature 012: the RKSV category is required once a register is in operation.
  await chooseRksvCategory(addDialog(page));
  await addDialog(page)
    .getByRole("button", { name: t("taxRates.form.save") })
    .click();
  await expect(addDialog(page)).toBeHidden();
  await expect(rowOf(page, value)).toBeVisible();
}

test.describe("Tax rates US1: maintain tax rates", () => {
  test("an Admin finds Steuersätze in the sidebar and opens the list", async ({ page }) => {
    await signInAs(page, "admin", "/admin");
    await openFromSidebar(page);

    await expect.poll(() => new URL(page.url()).pathname).toBe("/admin/steuersaetze");
    await expect(page).toHaveTitle(/Steuersätze – KILIAN/);
    const add = page.getByRole("button", { name: t("taxRates.add") });
    await expect(add).toHaveAttribute("title", t("taxRates.add"));
    const box = await add.boundingBox();
    expect(box?.width).toBeGreaterThanOrEqual(44);
    expect(box?.height).toBeGreaterThanOrEqual(44);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("adds two rates, deactivates and deletes one, refuses a duplicate", async ({ page }) => {
    const [keep, other] = (await freeTaxRates(page, 2)) as [number, number];
    await signInAs(page, "admin", "/admin/steuersaetze");

    await page.getByRole("button", { name: t("taxRates.add") }).click();
    await expect(field(page)).toBeFocused();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
    await addDialog(page)
      .getByRole("button", { name: t("common.cancel") })
      .click();

    await addRate(page, keep);
    await expect(page.getByRole("status")).toContainText(
      t("taxRates.created", { name: label(keep) }).replace("\u00a0", " "),
    );
    await addRate(page, other);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // No edit action exists; the row actions are 44 px icon buttons with a tooltip.
    await expect(page.getByRole("button", { name: /bearbeiten/i })).toHaveCount(0);
    for (const key of ["deactivate", "delete"] as const) {
      const button = action(page, key, other);
      await expect(button).toHaveAttribute(
        "title",
        t(`taxRates.action.${key}.label`, { name: label(other) }),
      );
      const box = (await button.boundingBox())!;
      expect(box.width).toBeGreaterThanOrEqual(44);
      expect(box.height).toBeGreaterThanOrEqual(44);
    }

    await page.reload();
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expect(rowOf(page, keep)).toBeVisible();
    await expect(rowOf(page, other)).toBeVisible();

    // Deactivate: hidden until the switch is on.
    await action(page, "deactivate", other).click();
    await expect(confirmDialog(page)).toContainText(t("taxRates.deactivate.body"));
    await expectNoAxeViolations(page);
    await confirmDialog(page)
      .getByRole("button", { name: t("taxRates.deactivate.confirm") })
      .click();
    await expect(rowOf(page, other)).toHaveCount(0);
    await showInactive(page).check();
    await expect(rowOf(page, other)).toContainText(t("common.status.inactive"));
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // Delete it (deactivated rows can be deleted).
    await action(page, "delete", other).click();
    await expect(confirmDialog(page)).toContainText(t("taxRates.delete.body"));
    await confirmDialog(page)
      .getByRole("button", { name: t("taxRates.delete.confirm") })
      .click();
    await expect(rowOf(page, other)).toHaveCount(0);
    await showInactive(page).uncheck();

    // The kept rate cannot be added a second time.
    await page.getByRole("button", { name: t("taxRates.add") }).click();
    await field(page).fill(asInput(keep));
    await chooseRksvCategory(addDialog(page));
    await addDialog(page)
      .getByRole("button", { name: t("taxRates.form.save") })
      .click();
    await expect(addDialog(page).getByText(t("taxRates.error.percentage.duplicate"))).toBeVisible();
    await expect(field(page)).toHaveAttribute("aria-invalid", "true");
    await expectNoAxeViolations(page);
  });

  test("refuses invalid input with German messages at the field", async ({ page }) => {
    await signInAs(page, "admin", "/admin/steuersaetze");
    await page.getByRole("button", { name: t("taxRates.add") }).click();

    for (const [input, key] of [
      ["-1", "taxRates.error.percentage.format"],
      ["101", "taxRates.error.percentage.outOfRange"],
      ["7,555", "taxRates.error.percentage.tooManyDecimals"],
      ["abc", "taxRates.error.percentage.format"],
    ] as const) {
      await field(page).fill(input);
      await addDialog(page)
        .getByRole("button", { name: t("taxRates.form.save") })
        .click();
      await expect(addDialog(page).getByText(t(key))).toBeVisible();
      await expect(field(page)).toHaveAttribute("aria-invalid", "true");
      await expect(field(page)).toHaveValue(input);
      await expect(field(page)).toBeFocused();
    }
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);
    await expect(addDialog(page)).toBeVisible();
  });

  test("a User gets Kein Zugriff on /admin/steuersaetze and no tax-rate request is sent", async ({
    page,
  }) => {
    const requests: string[] = [];
    page.on("request", (request) => {
      if (new URL(request.url()).pathname.startsWith("/api/tax-rates")) {
        requests.push(request.url());
      }
    });

    await signInAs(page, "user", "/admin/steuersaetze");

    await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toBeVisible();
    await expect(page.getByText(t("error.forbidden.body"))).toBeVisible();
    await expect(page.getByRole("button", { name: t("taxRates.add") })).toHaveCount(0);
    await expectNoAxeViolations(page);
    expect(requests).toEqual([]);
  });
});
