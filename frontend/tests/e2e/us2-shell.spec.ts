import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";

import { de, t } from "../../src/i18n/de";

// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800; see playwright.config.ts). Texts come from src/i18n/de.ts.
const ADMIN_NAME = "Test Admin";
const SECTIONS = [
  { path: "/start", label: t("nav.start"), title: t("nav.start") },
  // The Kassa section (feature 010) follows Start for both roles.
  { path: "/kassa", label: t("nav.pos"), title: t("pos.select.title") },
  // The tab says "Artikel"; the section opens on the article list, whose title the
  // document title and the phone header show (ui-routes "Routes").
  {
    path: "/artikel",
    label: t("nav.articles"),
    title: t("articles.list.title"),
  },
  // The customer section (feature 015) follows Artikel.
  { path: "/kunden", label: t("nav.customers"), title: t("customers.list.title") },
  // The inventory section (feature 007) sits between Kunden and Admin.
  { path: "/inventur", label: t("nav.inventory"), title: t("inventory.list.title") },
  { path: "/admin", label: t("nav.admin"), title: t("nav.admin") },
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

/** `label` is the tab, `title` the page title (the same unless the section opens on a sub page). */
async function expectActiveSection(page: Page, label: string, title = label) {
  if (isPhone(page)) {
    await expect(header(page).locator(":scope > span")).toHaveText(title);
  } else {
    await expect(mainNav(page).locator('[aria-current="page"]')).toHaveCount(1);
    await expect(mainNav(page).getByRole("link", { name: label })).toHaveAttribute(
      "aria-current",
      "page",
    );
  }
  await expect(page).toHaveTitle(`${title} – KILIAN`);
}

/** The page and <main> (the scroll container from 768 px) must not overflow sideways. */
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

async function expectNoAxeViolations(page: Page) {
  const results = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"])
    .analyze();
  expect(results.violations).toEqual([]);
}

/** Every visible line of text must be one of the German strings of de.ts (or the user's name). */
async function expectOnlyGermanTexts(page: Page) {
  const allowed = new Set<string>([
    ...Object.values(de).map((text) => text.replace(/\{\w+\}/g, "").trim()),
    t("user.signedInAs", { name: ADMIN_NAME }),
    t("start.welcome", { name: ADMIN_NAME }),
    ADMIN_NAME,
    // The empty printer card shows the sentence and the set-up link inline, so they read as one line.
    `${t("printers.start.empty")} ${t("printers.start.setUp")}`,
    `${t("cardTerminals.start.empty")} ${t("cardTerminals.start.setUp")}`,
  ]);
  // Table rows and page buttons hold data that earlier specs seeded (article names, prices, page numbers), not UI text.
  const pagination = t("pagination.label");
  const text = await page.evaluate((paginationLabel) => {
    const body = document.body.cloneNode(true) as HTMLElement;
    body
      .querySelectorAll(`tbody, nav[aria-label="${paginationLabel}"]`)
      .forEach((data) => data.remove());
    // The register tiles of the Kassa selection show data of earlier specs: the name and the location (the first two lines).
    body
      .querySelectorAll('[role="group"] > div > button > span:nth-child(-n+2)')
      .forEach((data) => data.remove());
    // The printer and card terminal cards of the start page name the devices (data that earlier specs created).
    body
      .querySelectorAll(
        'a[href^="/drucker/"] > span:first-child, a[href^="/admin/kartenterminals/"] > span:first-child',
      )
      .forEach((data) => data.remove());
    document.body.after(body);
    const visible = body.innerText;
    body.remove();
    return visible;
  }, pagination);
  // Header cells come as one line separated by tabs.
  const lines = text
    .split(/[\n\t]/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0);
  // The release version is a SHA that differs per build: allow the version lines by pattern.
  const shortVersion = t("version.short", { version: "(?:[0-9a-f]{7}|dev)" });
  const fullVersion = t("version.full", { version: "(?:[0-9a-f]{40}|dev)" });
  const versionLine = new RegExp(`^(?:${shortVersion}|${fullVersion})$`);
  // The admin tiles show counts ("{count} aktiv") and so does the start tile of the movements ("{count} offen"),
  // with any number: other tests may hold drafts open at the same time.
  const countTexts = Object.entries(de)
    .filter(
      ([key]) =>
        key.startsWith("adminTiles.") ||
        key.startsWith("stock.tile.") ||
        key.startsWith("printers.tile.") ||
        key === "discountLevels.tileCount" ||
        key === "customers.retention.tileCount",
    )
    .map(([, text]) => text.replace("{count}", "\\d+"));
  // The article list counts its rows ("130 von 131 Artikeln · Seite 1 von 3"); its column filters are labelled
  // "Filter {column}" for screen readers.
  const number = (text: string) => text.replace(/\{\w+\}/g, "\\d+");
  const articleCount = `(?:${["articles.count.all", "articles.count.one", "articles.count.some"]
    .map((key) => number(de[key as keyof typeof de]))
    .join("|")})(?: · ${number(de["articles.count.page"])})?`;
  // The customer list counts its rows the same way ("93 Kunden", "1 Kunde", "38 von 120 Kunden").
  const customerCount = ["customers.count.all", "customers.count.one", "customers.list.count"]
    .map((key) => number(de[key as keyof typeof de]))
    .join("|");
  const filterLabel = t("filter.label", { name: ".+" });
  // The register tiles state the balance and the status of the day with an amount, a time or a date, and the card
  // terminals of the registers by name ("Karte: {name} – {status}"): parallel tests pair terminals with random names.
  const registerTexts = (
    ["pos.select.balance", "pos.status.open", "pos.status.closingMissing", "pos.card.tile"] as const
  ).map((key) => de[key].replace(/\{\w+\}/g, ".+"));
  const countLine = new RegExp(
    `^(?:${[...countTexts, ...registerTexts, articleCount, customerCount, filterLabel].join("|")})$`,
  );
  const unknown = lines.filter(
    (line) => !allowed.has(line) && !versionLine.test(line) && !countLine.test(line),
  );
  expect(unknown).toEqual([]);
}

test.describe("US2 shell", () => {
  test("desktop shows the section tabs with the active one marked", async ({ page }) => {
    test.skip(isPhone(page), "desktop only");
    await signInAs(page, "/start");

    await expect(mainNav(page).getByRole("link")).toHaveText(SECTIONS.map((s) => s.label));
    await expect(burger(page)).toHaveCount(0);
    await expectActiveSection(page, t("nav.start"));

    for (const { path, label, title } of SECTIONS) {
      await goToSection(page, label);
      await expectPath(page, path);
      await expectActiveSection(page, label, title);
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
    // The active section's entries follow it in the menu: on the Start page the stock entries (feature 005).
    const startEntries = ["Lieferung erfassen", "Umlagern", "Korrektur", "Lagerbewegungen"];
    await expect(mainNav(page).getByRole("link")).toHaveText(
      SECTIONS.flatMap((s) =>
        s.label === t("nav.start") ? [s.label, ...startEntries] : [s.label],
      ),
    );
    await expect(mainNav(page).locator('[aria-current="page"]')).toHaveText(t("nav.start"));
    await expect(menu(page).getByText(t("user.signedInAs", { name: ADMIN_NAME }))).toBeVisible();

    // Esc closes the menu and focus returns to the burger.
    await page.keyboard.press("Escape");
    await expect(menu(page)).toBeHidden();
    await expect(burger(page)).toBeFocused();

    for (const { path, label, title } of SECTIONS) {
      await goToSection(page, label);
      await expectPath(page, path);
      await expectActiveSection(page, label, title);
    }
  });

  test("/ redirects to Start, which greets the user by name", async ({ page }) => {
    await page.goto("/?as=admin");
    await expectPath(page, "/start");
    await expect(page.getByText(t("start.welcome", { name: ADMIN_NAME }))).toBeVisible();
  });

  test("desktop: scrolling the main content keeps the header and the sidebar in place", async ({
    page,
  }) => {
    test.skip(isPhone(page), "desktop only");
    await signInAs(page, "/artikel");

    // Make the page longer than the viewport whatever the list holds.
    await page.evaluate(() => {
      const spacer = document.createElement("div");
      spacer.style.height = "4000px";
      document.querySelector("main")!.appendChild(spacer);
    });
    const main = page.getByRole("main");
    const headerBefore = await header(page).boundingBox();
    const asideBefore = await sidebar(page).boundingBox();
    expect(headerBefore).not.toBeNull();
    expect(asideBefore).not.toBeNull();

    // Mouse wheel over the content scrolls <main> only.
    await main.hover();
    await page.mouse.wheel(0, 800);
    await expect.poll(() => main.evaluate((el) => el.scrollTop)).toBeGreaterThan(0);
    expect(await page.evaluate(() => window.scrollY)).toBe(0);
    expect(await header(page).boundingBox()).toEqual(headerBefore);
    expect(await sidebar(page).boundingBox()).toEqual(asideBefore);

    // Keyboard: clicking into the content focuses <main>, so Page Down scrolls it.
    await page.getByRole("heading", { level: 1 }).click();
    const before = await main.evaluate((el) => el.scrollTop);
    await page.keyboard.press("PageDown");
    await expect.poll(() => main.evaluate((el) => el.scrollTop)).toBeGreaterThan(before);
    expect(await header(page).boundingBox()).toEqual(headerBefore);
    expect(await sidebar(page).boundingBox()).toEqual(asideBefore);
  });

  test("phone: the header stays at the top and the page scrolls as before", async ({ page }) => {
    test.skip(!isPhone(page), "phone only");
    await signInAs(page, "/artikel");

    // Phone: the header is the top bar of the page and the page itself scrolls.
    expect((await header(page).boundingBox())?.y).toBe(0);
    await page.evaluate(() => {
      const spacer = document.createElement("div");
      spacer.style.height = "4000px";
      document.querySelector("main")!.appendChild(spacer);
    });
    await page.mouse.wheel(0, 800);
    await expect.poll(() => page.evaluate(() => window.scrollY)).toBeGreaterThan(0);
    await expectNoHorizontalScroll(page);
  });

  test("sidebar is visible on desktop and absent on the phone", async ({ page }) => {
    await signInAs(page, "/start");

    if (!isPhone(page)) {
      await expect(sidebar(page)).toBeVisible();
    } else {
      await expect(sidebar(page)).toHaveCount(0);
    }
  });

  test("sign-out is reachable in every section without horizontal scrolling", async ({ page }) => {
    await signInAs(page, "/start");

    for (const { label, title } of SECTIONS) {
      await goToSection(page, label);
      await expectActiveSection(page, label, title);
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
    await expectPath(page, "/artikel");
    await goToSection(page, t("nav.admin"));
    await expectPath(page, "/admin");

    await page.goBack();
    await expectPath(page, "/artikel");
    await expectActiveSection(page, t("nav.articles"), t("articles.list.title"));

    await page.goBack();
    await expectPath(page, "/start");
    await expectActiveSection(page, t("nav.start"));

    await page.goForward();
    await expectPath(page, "/artikel");
    await expectActiveSection(page, t("nav.articles"), t("articles.list.title"));

    await page.reload();
    await expect(isPhone(page) ? burger(page) : mainNav(page)).toBeVisible();
    await expectPath(page, "/artikel");
    await expectActiveSection(page, t("nav.articles"), t("articles.list.title"));
  });

  test("switching sections makes no shell network request and is fast", async ({ page }) => {
    await signInAs(page, "/start");

    const requests: string[] = [];
    page.on("request", (request) => requests.push(request.url()));

    const started = Date.now();
    await goToSection(page, t("nav.articles"));
    await expectActiveSection(page, t("nav.articles"), t("articles.list.title"));
    await goToSection(page, t("nav.start"));
    await expectActiveSection(page, t("nav.start"));
    // Admin is left out on purpose: its index tiles load their counts.
    expect(Date.now() - started).toBeLessThan(2000);
    // Switching itself loads nothing; only the article list fetches its own data (the list, the
    // vendor and category filters), the Start tiles their counts (open movements, locations), the printer and card terminal boxes their devices and the
    // test-auth adapter its tokens for those calls.
    const ownData =
      /\/api\/(articles|vendors|categories|stock-locations|stock-movements\/open-count|printers|card-terminals)(\?|$)|\/test-auth\/token\?/;
    expect(requests.filter((url) => !ownData.test(url))).toEqual([]);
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

    for (const { label, title } of SECTIONS) {
      await goToSection(page, label);
      await expectActiveSection(page, label, title);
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

    for (const { label, title } of SECTIONS) {
      await goToSection(page, label);
      await expectActiveSection(page, label, title);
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
