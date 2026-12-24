import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";

// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user|norole`.
const isPhone = (page: Page) => (page.viewportSize()?.width ?? 0) < 768;

const mainNav = (page: Page) => page.getByRole("navigation", { name: t("nav.label") });
const burger = (page: Page) => page.getByRole("button", { name: t("menu.open") });

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** Phone: tabs live in the burger menu. Desktop: the tab strip is always there. */
async function openMenu(page: Page) {
  if (isPhone(page)) {
    await burger(page).click();
  }
  await expect(mainNav(page)).toBeVisible();
}

/** The phone menu lists the entries of the active section below it: on the Start page the stock entries (feature 005). */
const START_ENTRIES = ["Lieferung erfassen", "Umlagern", "Korrektur", "Lagerbewegungen"];

async function expectTabs(page: Page, labels: string[]) {
  await openMenu(page);
  const onStart = isPhone(page) && new URL(page.url()).pathname === "/start";
  const expected = onStart
    ? labels.flatMap((label) => (label === t("nav.start") ? [label, ...START_ENTRIES] : [label]))
    : labels;
  await expect(mainNav(page).getByRole("link")).toHaveText(expected);
}

async function expectNoAxeViolations(page: Page) {
  const results = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"])
    .analyze();
  expect(results.violations).toEqual([]);
}

async function expectForbidden(page: Page) {
  await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toBeVisible();
  await expect(page.getByText(t("error.forbidden.body"))).toBeVisible();
}

test.describe("US3 roles", () => {
  test("admin sees all three tabs and every section", async ({ page }) => {
    await signInAs(page, "admin", "/start");
    await expectTabs(page, [
      t("nav.start"),
      t("nav.pos"),
      t("nav.articles"),
      t("nav.customers"),
      t("nav.inventory"),
      t("nav.admin"),
    ]);

    for (const path of ["/artikel", "/admin"]) {
      await page.goto(path);
      await expect(page.getByText(t("loading"))).toHaveCount(0);
      await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toHaveCount(0);
      await expect.poll(() => new URL(page.url()).pathname).toBe(path);
    }
  });

  test("user sees the Start and Artikel tabs and the greeting", async ({ page }) => {
    await signInAs(page, "user", "/start");
    await expectTabs(page, [
      t("nav.start"),
      t("nav.pos"),
      t("nav.articles"),
      t("nav.customers"),
      t("nav.inventory"),
    ]);
    await expect(page.getByText(t("start.welcome", { name: "Test User" }))).toBeVisible();
  });

  test('user gets "Kein Zugriff" on /admin inside the shell', async ({ page }) => {
    await signInAs(page, "user", "/admin");
    await expectForbidden(page);
    await expectTabs(page, [
      t("nav.start"),
      t("nav.pos"),
      t("nav.articles"),
      t("nav.customers"),
      t("nav.inventory"),
    ]);
  });

  test("user sees the article list on /artikel", async ({ page }) => {
    await signInAs(page, "user", "/artikel");
    await expect.poll(() => new URL(page.url()).pathname).toBe("/artikel");
    await expect(page.getByRole("heading", { name: t("articles.list.title") })).toBeVisible();
    await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toHaveCount(0);
    // On the phone the burger menu lists the sub-entries of the current section below its tab.
    await expectTabs(
      page,
      isPhone(page)
        ? [
            t("nav.start"),
            t("nav.pos"),
            t("nav.articles"),
            t("nav.articles.list"),
            t("nav.articles.new"),
            t("nav.articles.search"),
            t("nav.customers"),
            t("nav.inventory"),
          ]
        : [t("nav.start"), t("nav.pos"), t("nav.articles"), t("nav.customers"), t("nav.inventory")],
    );
  });

  test("an account without a role sees only 'Konto nicht freigeschaltet'", async ({ page }) => {
    await signInAs(page, "norole", "/start");

    await expect(page.getByRole("heading", { name: t("error.notEnabled.title") })).toBeVisible();
    await expect(page.getByText(t("error.notEnabled.body"))).toBeVisible();
    await expect(page.getByRole("navigation")).toHaveCount(0);
    await expect(page.getByRole("link")).toHaveCount(0);
    await expect(page.getByRole("button", { name: t("auth.signOut") })).toBeVisible();

    // No section is reachable, whichever path is requested.
    for (const path of ["/admin", "/artikel"]) {
      await page.goto(path);
      await expect(page.getByRole("heading", { name: t("error.notEnabled.title") })).toBeVisible();
      await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toHaveCount(0);
    }
  });

  test("an unknown path shows 'Seite nicht gefunden'", async ({ page }) => {
    await signInAs(page, "user", "/gibt-es-nicht");
    await expect(page.getByRole("heading", { name: t("error.notFound.title") })).toBeVisible();
  });

  test("the three error pages have zero WCAG 2.1 AA violations", async ({ page }) => {
    await signInAs(page, "user", "/admin");
    await expectForbidden(page);
    await expectNoAxeViolations(page);

    await page.goto("/gibt-es-nicht");
    await expect(page.getByRole("heading", { name: t("error.notFound.title") })).toBeVisible();
    await expectNoAxeViolations(page);

    // A fresh page: the adapter keeps the persona in sessionStorage, so a new one needs a new tab.
    const noRole = await page.context().newPage();
    await signInAs(noRole, "norole", "/start");
    await expect(noRole.getByRole("heading", { name: t("error.notEnabled.title") })).toBeVisible();
    await expectNoAxeViolations(noRole);
  });

  test("/api/me reports the role and permissions from the token", async ({ request }) => {
    const expected = {
      admin: {
        role: "Admin",
        permissions: [
          "sections.start.view",
          "sections.articles.view",
          "sections.admin.view",
          "vendors.view",
          "vendors.manage",
          "taxRates.view",
          "taxRates.manage",
          "proceedsAccounts.view",
          "proceedsAccounts.manage",
          "categories.view",
          "categories.manage",
          "articles.view",
          "articles.edit",
          "articles.delete",
          "stockLocations.view",
          "stockLocations.manage",
          "movementReasons.view",
          "movementReasons.manage",
          "stockMovements.view",
          "stockMovements.edit",
          "labels.print",
          "inventory.count",
          "inventory.manage",
          "inventory.view",
          "sections.inventory.view",
          "sections.pos.view",
          "pos.sell",
          "registers.view",
          "registers.manage",
          "printers.view",
          "printers.queue.clear",
          "printers.manage",
          "cardTerminals.view",
          "cardTerminals.manage",
          "cardTerminals.pin.view",
          "sections.customers.view",
          "customers.view",
          "customers.edit",
          "customers.manage",
          "discountLevels.view",
          "discountLevels.manage",
          "companyProfile.manage",
          "fiscal.manage",
        ],
      },
      user: {
        role: "User",
        permissions: [
          "sections.start.view",
          "sections.articles.view",
          "articles.view",
          "articles.edit",
          "vendors.view",
          "taxRates.view",
          "proceedsAccounts.view",
          "categories.view",
          "stockLocations.view",
          "movementReasons.view",
          "stockMovements.view",
          "stockMovements.edit",
          "labels.print",
          "inventory.count",
          "inventory.view",
          "sections.inventory.view",
          "sections.pos.view",
          "pos.sell",
          "registers.view",
          "printers.view",
          "printers.queue.clear",
          "cardTerminals.view",
          "sections.customers.view",
          "customers.view",
          "customers.edit",
          "discountLevels.view",
        ],
      },
      norole: { role: null, permissions: [] },
    };

    for (const [persona, want] of Object.entries(expected)) {
      const token = (await (await request.get(`/test-auth/token?as=${persona}`)).json()) as {
        accessToken: string;
      };
      const response = await request.get("/api/me", {
        headers: { Authorization: `Bearer ${token.accessToken}` },
      });
      expect(response.status(), persona).toBe(200);
      const me = await response.json();
      expect(me.role, persona).toBe(want.role);
      expect([...me.permissions].sort(), persona).toEqual([...want.permissions].sort());
    }
  });
});
