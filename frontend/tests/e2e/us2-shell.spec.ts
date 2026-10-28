import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

import { de, t } from "../../src/i18n/de";

// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800; see playwright.config.ts). Texts come from src/i18n/de.ts.
const ADMIN_NAME = "Test Admin";
const SECTIONS = [
  { path: "/start", label: t("nav.start") },
  { path: "/artikelverwaltung", label: t("nav.articles") },
  { path: "/admin", label: t("nav.admin") },
] as const;

const isPhone = (page: Page) => (page.viewportSize()?.width ?? 0) < 768;

const mainNav = (page: Page) => page.getByRole("navigation", { name: t("nav.label") });
const sidebar = (page: Page) => page.getByRole("complementary", { name: t("sidebar.label") });

const burger = (page: Page) => page.getByRole("button", { name: t("menu.open") });
const header = (page: Page) => page.getByRole("banner");
const menu = (page: Page) => page.getByRole("dialog", { name: t("menu.label") });

async function signInAs(page: Page, path: string) {
  await page.goto(`${path}?as=admin`);
  await expect(page.getByText(de.loading)).toHaveCount(0);
  await expect(isPhone(page) ? burger(page) : mainNav(page)).toBeVisible();
}

/** The version the server reports; CI builds carry a -pr… suffix, so it is read, not hard-coded. */
async function releaseVersion(page: Page): Promise<string> {
  const response = await page.request.get("/app-config.json");
  return ((await response.json()) as { releaseVersion: string }).releaseVersion;
}

async function expectPath(page: Page, path: string) {
  await expect.poll(() => new URL(page.url()).pathname).toBe(path);
}

/** Phone: opens the burger menu. Desktop: the tab strip is always there. */
async function openMenu(page: Page) {
  if (isPhone(page)) {
    await burger(page).click();
    await expect(menu(page)).toBeVisible();
  }
}

/** Navigates through the tab strip (desktop) or the burger menu (phone, which closes again). */
async function goToSection(page: Page, label: string) {
  await openMenu(page);
  await mainNav(page).getByRole("link", { name: label }).click();
  if (isPhone(page)) {
    await expect(menu(page)).toBeHidden();
  }
}

async function expectActiveSection(page: Page, label: string) {
  if (isPhone(page)) {
    await expect(header(page).locator(":scope > span")).toHaveText(label);
  } else {
    await expect(mainNav(page).locator('[aria-current="page"]')).toHaveCount(1);
    await expect(mainNav(page).getByRole("link", { name: label })).toHaveAttribute(
      "aria-current",
      "page",
    );
  }
  await expect(page).toHaveTitle(`${label} – kilian`);
}

async function expectNoHorizontalScroll(page: Page) {
  const fits = await page.evaluate(
    () => document.documentElement.scrollWidth <= document.documentElement.clientWidth,
  );
  expect(fits).toBe(true);
}

async function expectNoAxeViolations(page: Page) {
  const results = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"])
    .analyze();
  expect(results.violations).toEqual([]);
}

/** Every visible line of text must be one of the German strings of de.ts (or the user's name). */
async function expectOnlyGermanTexts(page: Page) {
  const version = await releaseVersion(page);
  const allowed = new Set<string>([
    t("app.version", { version }),
    ...Object.values(de).map((text) => text.replace(/\{\w+\}/g, "").trim()),
    t("user.signedInAs", { name: ADMIN_NAME }),
    t("start.welcome", { name: ADMIN_NAME }),
    ADMIN_NAME,
  ]);
  const lines = (await page.locator("body").innerText())
    .split("\n")
    .map((line) => line.trim())
    .filter((line) => line.length > 0);
  const unknown = lines.filter((line) => !allowed.has(line));
  expect(unknown).toEqual([]);
}

test.describe("US2 shell", () => {
  test("desktop shows the three section tabs with the active one marked", async ({ page }) => {
    test.skip(isPhone(page), "desktop only");
    await signInAs(page, "/start");

    await expect(mainNav(page).getByRole("link")).toHaveText(SECTIONS.map((s) => s.label));
    await expect(burger(page)).toHaveCount(0);
    await expectActiveSection(page, t("nav.start"));

    for (const { path, label } of SECTIONS) {
      await goToSection(page, label);
      await expectPath(page, path);
      await expectActiveSection(page, label);
    }
  });

  test("phone shows the current section name and a burger instead of the tabs", async ({
    page,
  }) => {
    test.skip(!isPhone(page), "phone only");
    await signInAs(page, "/start");

    await expect(mainNav(page)).toHaveCount(0);
    await expect(page.getByRole("button", { name: "Benutzermenü" })).toHaveCount(0);
    await expectActiveSection(page, t("nav.start"));

    await openMenu(page);
    await expect(mainNav(page).getByRole("link")).toHaveText(SECTIONS.map((s) => s.label));
    await expect(mainNav(page).locator('[aria-current="page"]')).toHaveText(t("nav.start"));
    await expect(menu(page).getByText(t("user.signedInAs", { name: ADMIN_NAME }))).toBeVisible();

    // Esc closes the menu and focus returns to the burger.
    await page.keyboard.press("Escape");
    await expect(menu(page)).toBeHidden();
    await expect(burger(page)).toBeFocused();

    for (const { path, label } of SECTIONS) {
      await goToSection(page, label);
      await expectPath(page, path);
      await expectActiveSection(page, label);
    }
  });

  test("desktop shows the version in the bottom-right corner", async ({ page }) => {
    test.skip(isPhone(page), "desktop only");
    await signInAs(page, "/start");

    const label = page.getByText(t("app.version", { version: await releaseVersion(page) }));
    await expect(label).toBeVisible();
    const box = (await label.boundingBox())!;
    const viewport = page.viewportSize()!;
    expect(box.x).toBeGreaterThan(viewport.width / 2);
    expect(box.y).toBeGreaterThan(viewport.height / 2);
  });

  test("phone shows the version at the bottom of the burger menu, below sign-out", async ({
    page,
  }) => {
    test.skip(!isPhone(page), "phone only");
    await signInAs(page, "/start");
    await expect(page.getByText(/^Version /)).toHaveCount(0);

    await openMenu(page);
    const label = menu(page).getByText(t("app.version", { version: await releaseVersion(page) }));
    await expect(label).toBeVisible();
    const signOut = (await menu(page).getByRole("button", { name: t("auth.signOut") }).boundingBox())!;
    expect((await label.boundingBox())!.y).toBeGreaterThan(signOut.y + signOut.height - 1);
  });

  test("/ redirects to Start, which greets the user by name", async ({ page }) => {
    await page.goto("/?as=admin");
    await expectPath(page, "/start");
    await expect(page.getByText(t("start.welcome", { name: ADMIN_NAME }))).toBeVisible();
  });

  test("sidebar is visible on desktop; on the phone its button is hidden while there are no actions", async ({
    page,
  }) => {
    await signInAs(page, "/start");

    if (!isPhone(page)) {
      await expect(sidebar(page)).toBeVisible();
    } else {
      await expect(sidebar(page)).toHaveCount(0);
    }
    await expect(page.getByRole("button", { name: t("sidebar.open") })).toHaveCount(0);
  });

  test("sign-out is reachable in every section without horizontal scrolling", async ({ page }) => {
    await signInAs(page, "/start");

    for (const { label } of SECTIONS) {
      await goToSection(page, label);
      await expectActiveSection(page, label);
      await expectNoHorizontalScroll(page);

      await openMenu(page);
      await expect(page.getByRole("button", { name: t("auth.signOut") })).toBeVisible();
      await expectNoHorizontalScroll(page);
      if (isPhone(page)) {
        await page.keyboard.press("Escape");
        await expect(menu(page)).toBeHidden();
      }
    }
  });

  test("back, forward and reload keep the section", async ({ page }) => {
    await signInAs(page, "/start");

    await goToSection(page, t("nav.articles"));
    await expectPath(page, "/artikelverwaltung");
    await goToSection(page, t("nav.admin"));
    await expectPath(page, "/admin");

    await page.goBack();
    await expectPath(page, "/artikelverwaltung");
    await expectActiveSection(page, t("nav.articles"));

    await page.goBack();
    await expectPath(page, "/start");
    await expectActiveSection(page, t("nav.start"));

    await page.goForward();
    await expectPath(page, "/artikelverwaltung");
    await expectActiveSection(page, t("nav.articles"));

    await page.reload();
    await expect(isPhone(page) ? burger(page) : mainNav(page)).toBeVisible();
    await expectPath(page, "/artikelverwaltung");
    await expectActiveSection(page, t("nav.articles"));
  });

  test("switching sections makes no network request and is fast", async ({ page }) => {
    await signInAs(page, "/start");

    const requests: string[] = [];
    page.on("request", (request) => requests.push(request.url()));

    const started = Date.now();
    await goToSection(page, t("nav.articles"));
    await expectActiveSection(page, t("nav.articles"));
    await goToSection(page, t("nav.admin"));
    await expectActiveSection(page, t("nav.admin"));
    expect(Date.now() - started).toBeLessThan(2000);
    expect(requests).toEqual([]);
  });

  test("an unknown path shows the not-found page with a link to Start", async ({ page }) => {
    await signInAs(page, "/gibt-es-nicht");

    await expect(page.getByRole("heading", { name: t("error.notFound.title") })).toBeVisible();
    await expect(page.getByText(t("error.notFound.body"))).toBeVisible();
    await page.getByRole("link", { name: t("error.backToStart") }).click();
    await expectPath(page, "/start");
  });

  test("all visible text is from the German list", async ({ page }) => {
    await signInAs(page, "/start");

    for (const { label } of SECTIONS) {
      await goToSection(page, label);
      await expectActiveSection(page, label);
      await expectOnlyGermanTexts(page);
    }
    // The open phone menu (links, user menu, close button) shows German texts only, too.
    await openMenu(page);
    await expectOnlyGermanTexts(page);
    if (isPhone(page)) {
      await page.keyboard.press("Escape");
    }

    await page.goto("/gibt-es-nicht");
    await expect(page.getByRole("heading", { name: t("error.notFound.title") })).toBeVisible();
    await expectOnlyGermanTexts(page);
  });

  test("every screen has zero WCAG 2.1 AA violations", async ({ page }) => {
    await signInAs(page, "/start");

    for (const { label } of SECTIONS) {
      await goToSection(page, label);
      await expectActiveSection(page, label);
      await expectNoAxeViolations(page);
    }

    // Phone: also with the burger menu open.
    if (isPhone(page)) {
      await openMenu(page);
      await expectNoAxeViolations(page);
      await page.keyboard.press("Escape");
    }

    await page.goto("/gibt-es-nicht");
    await expect(page.getByRole("heading", { name: t("error.notFound.title") })).toBeVisible();
    await expectNoAxeViolations(page);
  });
});
