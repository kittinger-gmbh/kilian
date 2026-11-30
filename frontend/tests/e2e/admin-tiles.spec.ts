import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";

// Runs against the container in environment E2E with the test-auth adapter, once per project
// (phone 360x740, desktop 1280x800).
async function signInAsAdmin(page: Page) {
  await page.goto("/admin?as=admin");
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

test.describe("Admin index tiles", () => {
  test("show a tile per page with a count and open it without the menu", async ({ page }) => {
    await signInAsAdmin(page);
    const main = page.getByRole("main");

    for (const label of [
      t("nav.admin.vendors"),
      t("nav.admin.taxRates"),
      t("accounts.title"),
      t("nav.admin.registers"),
      t("nav.admin.categories"),
    ]) {
      await expect(main.getByRole("link", { name: new RegExp(`^${label}`) })).toBeVisible();
    }
    // The count depends on the data of the persistent E2E database.
    await expect(main.getByRole("link", { name: /^Lieferanten\s*\d+ aktiv$/ })).toBeVisible();

    // From 768 px the main element scrolls on its own, so its overflow counts too.
    const overflow = await page.evaluate(() =>
      Math.max(
        ...[document.documentElement, document.querySelector("main")].map((el) =>
          el ? el.scrollWidth - el.clientWidth : 0,
        ),
      ),
    );
    expect(overflow).toBeLessThanOrEqual(0);
    const results = await new AxeBuilder({ page })
      .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"])
      .analyze();
    expect(results.violations).toEqual([]);

    await main.getByRole("link", { name: new RegExp(`^${t("nav.admin.vendors")}`) }).click();
    await expect(page.getByRole("heading", { level: 1, name: t("vendors.title") })).toBeVisible();
  });
});
