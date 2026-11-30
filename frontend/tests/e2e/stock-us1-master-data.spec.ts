import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";

// Feature 005, US1 Independent Test: an Admin maintains locations and movement reasons (spec US1).
// Runs against the E2E container with the test-auth adapter (research R15), once per project (phone 360x740,
// desktop 1280x800). The persona comes from `?as=admin`. The database persists across tests, so every name
// carries a per-run suffix. The texts that have no key yet are the binding German texts of contracts/ui-routes.md.
const isPhone = (page: Page) => (page.viewportSize()?.width ?? 0) < 768;
const suffix = `${Date.now()}`;

async function signInAs(page: Page, path: string) {
  await page.goto(`${path}?as=admin`);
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

/** The sidebar on desktop, the burger menu on the phone (the admin index tiles repeat these links). */
const sidebarOrMenu = (page: Page) =>
  isPhone(page)
    ? page.getByRole("dialog", { name: t("menu.label") })
    : page.getByRole("complementary", { name: t("sidebar.label") });

/** On the phone the sidebar links are sub-entries of Admin in the burger menu. */
async function openFromSidebar(page: Page, link: string, heading: string) {
  if (isPhone(page)) {
    await page.getByRole("button", { name: t("menu.open") }).click();
  }
  await sidebarOrMenu(page).getByRole("link", { name: link }).click();
  await expect(page.getByRole("heading", { level: 1, name: heading })).toBeVisible();
}

test.describe("Stock US1: locations and movement reasons", () => {
  test("the admin tiles and sidebar lead to Lagerorte and Bewegungsgründe", async ({ page }) => {
    await signInAs(page, "/admin");

    // The tiles of the page content (the sidebar repeats the same links without counts).
    const locations = page.getByRole("main").getByRole("link", { name: /Lagerorte/ });
    const reasons = page.getByRole("main").getByRole("link", { name: /Bewegungsgründe/ });
    await expect(locations).toBeVisible();
    await expect(reasons).toBeVisible();
    await expect(locations).toContainText("aktiv");
    await expect(reasons).toContainText("aktiv");
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await locations.click();
    await expect.poll(() => new URL(page.url()).pathname).toBe("/admin/lagerorte");
    await page.goBack();
    await openFromSidebar(page, "Bewegungsgründe", "Bewegungsgründe");
    await expect.poll(() => new URL(page.url()).pathname).toBe("/admin/bewegungsgruende");
  });

  test("an Admin adds, refuses a duplicate, renames, deactivates, reactivates and deletes a location", async ({
    page,
  }) => {
    const name = `Laden ${suffix}`;
    await signInAs(page, "/admin/lagerorte");
    await expect(page.getByRole("heading", { level: 1, name: "Lagerorte" })).toBeVisible();

    // Add (the trimmed name is stored) and check the dialog layout and accessibility.
    await page.getByRole("button", { name: "Neuer Lagerort" }).click();
    const dialog = page.getByRole("dialog", { name: "Neuer Lagerort" });
    await expect(dialog).toBeVisible();
    await expect(dialog.getByRole("textbox", { name: "Name" })).toBeFocused();
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);
    await dialog.getByRole("textbox", { name: "Name" }).fill(`  ${name}  `);
    await dialog.getByRole("button", { name: "Speichern" }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByRole("status")).toContainText(name);

    // A name that differs only in capitalisation and spaces is refused in the dialog.
    await page.getByRole("button", { name: "Neuer Lagerort" }).click();
    await dialog.getByRole("textbox", { name: "Name" }).fill(`${name.toLowerCase()} `);
    await dialog.getByRole("button", { name: "Speichern" }).click();
    await expect(
      dialog.getByText(`Es gibt bereits einen Lagerort „${name.toLowerCase()}“.`),
    ).toBeVisible();
    await dialog.getByRole("button", { name: "Abbrechen" }).click();
    await expect(dialog).toBeHidden();

    // Rename.
    await page.getByRole("button", { name: `${name} bearbeiten` }).click();
    await expect(page.getByRole("dialog", { name: "Lagerort bearbeiten" })).toBeVisible();
    const renamed = `${name} neu`;
    await page.getByRole("textbox", { name: "Name" }).fill(renamed);
    await page.getByRole("button", { name: "Speichern" }).click();
    await expect(page.getByRole("status")).toContainText(renamed);

    // Deactivate, then reactivate; the switch shows deactivated locations.
    await page.getByRole("button", { name: `${renamed} deaktivieren` }).click();
    await page
      .getByRole("alertdialog", { name: "Lagerort deaktivieren?" })
      .getByRole("button", { name: "Deaktivieren" })
      .click();
    await expect(page.getByRole("status")).toContainText(renamed);
    await page.getByRole("switch", { name: "Deaktivierte anzeigen" }).click();
    await expect(page.getByRole("row", { name: new RegExp(renamed) })).toContainText("Deaktiviert");
    await page.getByRole("button", { name: `${renamed} reaktivieren` }).click();
    await page
      .getByRole("alertdialog", { name: "Lagerort reaktivieren?" })
      .getByRole("button", { name: "Reaktivieren" })
      .click();
    await expect(page.getByRole("row", { name: new RegExp(renamed) })).not.toContainText(
      "Deaktiviert",
    );

    // Delete an unused location.
    await page.getByRole("button", { name: `${renamed} löschen` }).click();
    await page
      .getByRole("alertdialog", { name: "Lagerort löschen?" })
      .getByRole("button", { name: "Endgültig löschen" })
      .click();
    await expect(page.getByRole("status")).toContainText(renamed);
    await expect(page.getByRole("row", { name: new RegExp(renamed) })).toHaveCount(0);

    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("the four fixed reasons are active, marked Fest and have no actions; an Admin reason can be added and deleted", async ({
    page,
  }) => {
    const reason = `Bruch ${suffix}`;
    await signInAs(page, "/admin/bewegungsgruende");
    await expect(page.getByRole("heading", { level: 1, name: "Bewegungsgründe" })).toBeVisible();

    for (const name of ["Einkauf", "Verkauf", "Umlagerung", "Storno"]) {
      const row = page.getByRole("row", { name: new RegExp(name) });
      await expect(row).toContainText("Fest");
      await expect(row).toContainText("Wird vom System verwaltet.");
      await expect(row.getByRole("button")).toHaveCount(0);
    }

    await page.getByRole("button", { name: "Neuer Bewegungsgrund" }).click();
    const dialog = page.getByRole("dialog", { name: "Neuer Bewegungsgrund" });
    await dialog.getByRole("textbox", { name: "Name" }).fill(reason);
    // "Erlaubt bei Korrekturen": both directions are preselected; broken articles can only be decreased.
    await expect(dialog.getByRole("radio", { name: "Erhöhen und verringern (+/−)" })).toBeChecked();
    await dialog.getByRole("radio", { name: "Nur verringern (−)" }).check();
    await dialog.getByRole("button", { name: "Speichern" }).click();
    await expect(page.getByRole("status")).toContainText(reason);
    await expect(page.getByRole("row", { name: new RegExp(reason) })).toContainText(
      "Nur verringern (−)",
    );

    // The setting can be changed later and shows on the details page and in the history.
    await page.getByRole("button", { name: `${reason} bearbeiten` }).click();
    const editDialog = page.getByRole("dialog", { name: "Bewegungsgrund bearbeiten" });
    await expect(editDialog.getByRole("radio", { name: "Nur verringern (−)" })).toBeChecked();
    await editDialog.getByRole("radio", { name: "Nur erhöhen (+)" }).check();
    await editDialog.getByRole("button", { name: "Speichern" }).click();
    await expect(page.getByRole("row", { name: new RegExp(reason) })).toContainText(
      "Nur erhöhen (+)",
    );
    await page.getByRole("link", { name: reason }).click();
    await expect(page.getByText("Erlaubt bei Korrekturen").first()).toBeVisible();
    await expect(page.getByText("Nur erhöhen (+)").first()).toBeVisible();
    await page.goBack();

    await page.getByRole("button", { name: `${reason} löschen` }).click();
    await page
      .getByRole("alertdialog", { name: "Bewegungsgrund löschen?" })
      .getByRole("button", { name: "Endgültig löschen" })
      .click();
    await expect(page.getByRole("row", { name: new RegExp(reason) })).toHaveCount(0);

    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });
});
