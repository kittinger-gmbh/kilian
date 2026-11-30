import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";

// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// The database of the E2E container persists across tests, so the vendor name is unique per run.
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

/** On the phone the sidebar links are sub-entries of Admin in the burger menu. */
async function openVendorsFromSidebar(page: Page) {
  if (isPhone(page)) {
    await page.getByRole("button", { name: t("menu.open") }).click();
  }
  await sidebarOrMenu(page)
    .getByRole("link", { name: t("nav.admin.vendors") })
    .click();
  await expect(page.getByRole("heading", { level: 1, name: t("vendors.title") })).toBeVisible();
}

const dialog = (page: Page) => page.getByRole("dialog", { name: t("vendors.form.addTitle") });

test.describe("Vendors US1: add and list", () => {
  test("an Admin finds Lieferanten in the sidebar and opens the list", async ({ page }) => {
    await signInAs(page, "admin", "/admin");
    await openVendorsFromSidebar(page);

    await expect.poll(() => new URL(page.url()).pathname).toBe("/admin/lieferanten");
    const add = page.getByRole("button", { name: t("vendors.add") });
    await expect(add).toBeVisible();
    await expect(add).toHaveAttribute("title", t("vendors.add"));
    // Icon button in the toolbar row above the table: at least 44 x 44 px, after the search field
    // and the switch, right edge level with the row action buttons.
    const box = await add.boundingBox();
    expect(box?.width).toBeGreaterThanOrEqual(44);
    expect(box?.height).toBeGreaterThanOrEqual(44);
    const search = await page.getByRole("searchbox").boundingBox();
    const switchBox = await page
      .getByRole("switch", { name: t("vendors.showInactive") })
      .boundingBox();
    // A fresh database shows the empty message instead of a table; the add test checks the layout
    // against the table once a vendor exists.
    const tableLocator = page.getByRole("table");
    const table = (await tableLocator.count()) > 0 ? await tableLocator.boundingBox() : null;
    if (box && search && switchBox && table) {
      expect(box.y + box.height).toBeLessThanOrEqual(table.y);
      expect(box.x + box.width).toBeLessThanOrEqual(table.x + table.width);
      expect(switchBox.x + switchBox.width).toBeLessThanOrEqual(box.x + 1);
      expect(search.y).toBeLessThanOrEqual(box.y + box.height);
    }
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("adds a vendor, shows factor 2,50 and still lists it after a reload", async ({ page }) => {
    const name = `Dekowelt GmbH ${Date.now()}-${test.info().project.name}`;
    await signInAs(page, "admin", "/admin/lieferanten");
    await expect(page.getByRole("heading", { level: 1, name: t("vendors.title") })).toBeVisible();

    // Either the empty message (fresh database) or the list is shown; both offer the add button.
    await expect(
      page.getByText(t("vendors.empty")).or(page.getByRole("table", { name: t("vendors.title") })),
    ).toBeVisible();

    await page.getByRole("button", { name: t("vendors.add") }).click();
    await expect(dialog(page)).toBeVisible();
    await expect(dialog(page).getByRole("textbox", { name: t("vendors.form.name") })).toBeFocused();
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);

    await dialog(page)
      .getByRole("textbox", { name: t("vendors.form.name") })
      .fill(name);
    await dialog(page)
      .getByRole("textbox", { name: t("vendors.form.factor") })
      .fill("2,5");
    await dialog(page)
      .getByRole("button", { name: t("vendors.form.save") })
      .click();

    await expect(dialog(page)).toBeHidden();
    await expect(page.getByRole("status")).toContainText(t("vendors.created", { name }));
    const row = page.getByRole("row", { name: new RegExp(name) });
    await expect(row).toContainText("2,50");

    // The icon add button sits in the toolbar row above the table.
    const addBox = await page.getByRole("button", { name: t("vendors.add") }).boundingBox();
    const listBox = await page.getByRole("table").boundingBox();
    expect(addBox!.y + addBox!.height).toBeLessThanOrEqual(listBox!.y);
    expect(addBox!.x + addBox!.width).toBeLessThanOrEqual(listBox!.x + listBox!.width);
    await expect(page.getByText(t("vendors.empty"))).toHaveCount(0);

    // The confirmation sits in the status bar fixed at the bottom of the viewport.
    const viewportHeight = page.viewportSize()?.height ?? 0;
    const bar = (await page.getByText(t("vendors.created", { name })).boundingBox())!;
    expect(bar.y + bar.height).toBeGreaterThan(viewportHeight - 100);
    expect(bar.y + bar.height).toBeLessThanOrEqual(viewportHeight);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // Row actions are icon buttons of at least 44x44 px, named after the vendor, with a tooltip.
    for (const key of [
      "vendors.action.edit.label",
      "vendors.action.deactivate.label",
      "vendors.action.delete.label",
    ] as const) {
      const label = t(key, { name });
      const button = page.getByRole("button", { name: label });
      await expect(button).toHaveAttribute("title", label);
      const box = (await button.boundingBox())!;
      expect(box.width).toBeGreaterThanOrEqual(44);
      expect(box.height).toBeGreaterThanOrEqual(44);
    }
    // The close button dismisses the message.
    await page.getByRole("button", { name: t("common.statusBar.close") }).click();
    await expect(page.getByText(t("vendors.created", { name }))).toHaveCount(0);

    // Name search: case-insensitive, name only, "no results" message; the switch sits above the table.
    const search = page.getByRole("searchbox", { name: t("vendors.search.label") });
    await search.fill(name.toUpperCase());
    await expect(row).toBeVisible();
    await search.fill("2,50");
    await expect(page.getByText(t("vendors.noResults"))).toBeVisible();
    await expect(row).toHaveCount(0);
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);
    await search.fill(name.slice(0, 12));
    await expect(row).toBeVisible();
    const switchBox = (await page
      .getByRole("switch", { name: t("vendors.showInactive") })
      .boundingBox())!;
    const tableBox = (await page.getByRole("table", { name: t("vendors.title") }).boundingBox())!;
    expect(switchBox.y + switchBox.height).toBeLessThanOrEqual(tableBox.y);
    await search.fill("");

    await page.reload();
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expect(page.getByRole("row", { name: new RegExp(name) })).toContainText("2,50");
  });

  test("refuses invalid input with German messages at the fields", async ({ page }) => {
    await signInAs(page, "admin", "/admin/lieferanten");
    await page.getByRole("button", { name: t("vendors.add") }).click();

    const nameField = dialog(page).getByRole("textbox", { name: t("vendors.form.name") });
    const factorField = dialog(page).getByRole("textbox", { name: t("vendors.form.factor") });
    const saveButton = dialog(page).getByRole("button", { name: t("vendors.form.save") });

    await factorField.fill("0,8");
    await saveButton.click();
    await expect(nameField).toHaveAttribute("aria-invalid", "true");
    await expect(factorField).toHaveAttribute("aria-invalid", "true");
    await expect(nameField).toBeFocused();
    await expect(dialog(page).getByText(t("vendors.error.name.required"))).toBeVisible();
    await expect(dialog(page).getByText(t("vendors.error.factor.outOfRange"))).toBeVisible();
    await expect(factorField).toHaveValue("0,8");
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);

    await nameField.fill("Ungültiger Faktor GmbH");
    await factorField.fill("abc");
    await saveButton.click();
    await expect(factorField).toBeFocused();
    await expect(dialog(page).getByText(t("vendors.error.factor.required"))).toBeVisible();
    await expect(dialog(page)).toBeVisible();

    await dialog(page)
      .getByRole("button", { name: t("vendors.form.cancel") })
      .click();
    await expect(dialog(page)).toBeHidden();
    await expect(page.getByRole("row", { name: /Ungültiger Faktor GmbH/ })).toHaveCount(0);
  });

  test("refuses a duplicate name ignoring capitalisation", async ({ page }) => {
    const name = `Papierhaus ${Date.now()}-${test.info().project.name}`;
    await signInAs(page, "admin", "/admin/lieferanten");

    for (const [entered, expectDuplicate] of [
      [name, false],
      [` ${name.toLowerCase()} `, true],
    ] as const) {
      await page.getByRole("button", { name: t("vendors.add") }).click();
      await dialog(page)
        .getByRole("textbox", { name: t("vendors.form.name") })
        .fill(entered);
      await dialog(page)
        .getByRole("textbox", { name: t("vendors.form.factor") })
        .fill("1,5");
      await dialog(page)
        .getByRole("button", { name: t("vendors.form.save") })
        .click();
      if (expectDuplicate) {
        await expect(dialog(page).getByText(t("vendors.error.name.duplicate"))).toBeVisible();
        await expect(
          dialog(page).getByRole("textbox", { name: t("vendors.form.name") }),
        ).toHaveAttribute("aria-invalid", "true");
        await dialog(page)
          .getByRole("button", { name: t("vendors.form.cancel") })
          .click();
      } else {
        await expect(dialog(page)).toBeHidden();
      }
    }
    await expect(page.getByRole("row", { name: new RegExp(name, "i") })).toHaveCount(1);
  });

  test("a User gets Kein Zugriff on /admin/lieferanten and no vendor request is sent", async ({
    page,
  }) => {
    const vendorRequests: string[] = [];
    page.on("request", (request) => {
      if (new URL(request.url()).pathname.startsWith("/api/vendors")) {
        vendorRequests.push(request.url());
      }
    });

    await signInAs(page, "user", "/admin/lieferanten");

    await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toBeVisible();
    await expect(page.getByText(t("error.forbidden.body"))).toBeVisible();
    await expect(page.getByRole("button", { name: t("vendors.add") })).toHaveCount(0);
    await expectNoAxeViolations(page);
    expect(vendorRequests).toEqual([]);
  });
});
