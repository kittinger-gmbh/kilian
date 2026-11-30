import { freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";
import { seedTaxRate } from "./seedTaxRate";

// US3 of feature 004: the article list. 120 articles from two vendors and one parent with two leaves are
// seeded through the API; the list is searched, filtered, paged, and left for a details page and back.
// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// The database persists across tests: nothing can be deleted yet (DELETE of articles comes with US4 and
// vendors with articles cannot be deleted), so the seed stays. Every name carries a random tag, and every
// assertion on counts filters by that tag (the search term `q`) or by one of the tagged vendors.
// The switch "Deaktivierte anzeigen" needs deactivated articles, which need the edit page (US4); it is
// covered by the unit tests until then.

const ROUTE = "/artikelverwaltung/artikel";
const COUNT = 120;
const PAGE_SIZE = 50;

async function openList(page: Page, query = "") {
  await page.goto(`${ROUTE}?as=user${query}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
  await expect(
    page.getByRole("heading", { level: 1, name: t("articles.list.title") }),
  ).toBeVisible();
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

const random = () => Math.random().toString(36).slice(2, 7);

// Set-up only, as Admin, through the API.
async function adminHeaders(request: APIRequestContext) {
  const token = (await (await request.get("/test-auth/token?as=admin")).json()) as {
    accessToken: string;
  };
  return { Authorization: `Bearer ${token.accessToken}` };
}

async function create(
  request: APIRequestContext,
  headers: Record<string, string>,
  path: string,
  data: unknown,
) {
  const response = await request.post(path, { headers, data });
  expect(response.status(), path).toBe(201);
  return (await response.json()) as { id: string };
}

/** The EAN-13 with the check digit for twelve digits. */
function ean13(body: string) {
  const sum = [...body].reduce(
    (total, digit, index) => total + Number(digit) * (index % 2 === 0 ? 1 : 3),
    0,
  );
  return body + ((10 - (sum % 10)) % 10);
}

interface Catalog {
  vendors: { id: string; name: string }[];
  leaves: { id: string; displayName: string }[];
}

/** Two vendors, a parent with two leaves; the tag keeps the names unique across runs. */
async function seedCatalog(request: APIRequestContext, tag: string): Promise<Catalog> {
  const headers = await adminHeaders(request);
  const rate = await seedTaxRate(request, headers);
  // The 1000 account numbers are shared with parallel tests and earlier runs: retry on a clash.
  let accountNumber = 0;
  let accountName = "";
  let account: { id: string } | undefined;
  for (let attempt = 0; attempt < 30 && !account; attempt++) {
    accountNumber = await freeAccountNumber(request, headers);
    accountName = `E2E Erlöse Liste ${accountNumber}-${tag}`;
    const response = await request.post("/api/proceeds-accounts", {
      headers,
      data: { accountNumber, name: accountName, taxRateId: rate.id },
    });
    if (response.status() === 201) account = (await response.json()) as { id: string };
    else expect(response.status(), "/api/proceeds-accounts").toBe(409);
  }
  if (!account) throw new Error("no free account number");
  const vendors = [];
  for (const name of [`Dekowelt ${tag}`, `Papierhaus ${tag}`]) {
    const vendor = await create(request, headers, "/api/vendors", { name, calculationFactor: 2.5 });
    vendors.push({ id: vendor.id, name });
  }
  const parentName = `Weihnachten ${tag}`;
  const parent = await create(request, headers, "/api/categories", {
    name: parentName,
    proceedsAccountId: account.id,
  });
  const leaves = [];
  for (const name of ["Kerzen", "Geschenkpapier"]) {
    const leaf = await create(request, headers, "/api/categories", {
      name,
      proceedsAccountId: account.id,
      parentId: parent.id,
    });
    leaves.push({ id: leaf.id, displayName: `${parentName} | ${name}` });
  }
  return { vendors, leaves };
}

/**
 * 120 articles, alternating between the two vendors (and their leaves). Names are "Kerze {tag} 001" to
 * "Kerze {tag} 120", so the list order is predictable. The EANs derive from the tag, so reruns do not
 * collide with earlier EANs.
 */
async function seedArticles(request: APIRequestContext, tag: string, catalog: Catalog) {
  const headers = await adminHeaders(request);
  const block = (parseInt(tag, 36) % 400000) * 200;
  const articles: { name: string; ean: string }[] = [];
  for (let index = 1; index <= COUNT; index++) {
    const slot = index % 2 === 0 ? 0 : 1;
    const name = `Kerze ${tag} ${String(index).padStart(3, "0")}`;
    const ean = ean13(`4006${String(block + index).padStart(8, "0")}`);
    await create(request, headers, "/api/articles", {
      name,
      vendorId: catalog.vendors[slot]!.id,
      categoryId: catalog.leaves[slot]!.id,
      buyingPrice: 2.5,
      sellingPrice: 4.99,
      eans: [ean],
      generateCustomEan: false,
    });
    articles.push({ name, ean });
  }
  return articles;
}

const countLine = (page: Page) => page.getByRole("status").filter({ hasText: "Artikel" });
// One name link per article, in the table (desktop) and in the cards (phone) alike.
const rows = (page: Page, tag: string) =>
  page.getByRole("link", { name: new RegExp(`^Kerze ${tag} \\d{3}$`) });
/** On a phone the quick filters sit behind the "Filter" disclosure; opens it when it is closed. */
async function openFilters(page: Page) {
  const toggle = page.getByRole("button", { name: /^Filter( \(\d+\))?$/ });
  if ((await toggle.count()) > 0 && (await toggle.getAttribute("aria-expanded")) === "false") {
    await toggle.click();
  }
}
const pager = (page: Page) => page.getByRole("navigation", { name: t("pagination.label") });
const search = (page: Page) => page.getByRole("searchbox", { name: "Artikel suchen" });

test.describe("Articles US3: list, search, filters, paging and return from details", () => {
  test("a User searches by name and EAN, filters by vendor, pages and returns from a details page", async ({
    page,
    request,
  }) => {
    const tag = random();
    const catalog = await seedCatalog(request, tag);
    const articles = await seedArticles(request, tag, catalog);
    const desktop = test.info().project.name === "desktop";

    // The whole set of the tag: 120 articles over three pages.
    await openList(page, `&q=${tag}`);
    await expect(countLine(page)).toContainText(/120 (von \d+ )?Artikel/);
    await expect(countLine(page)).toContainText("Seite 1 von 3");
    await expect(rows(page, tag)).toHaveCount(PAGE_SIZE);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // Paging: the next and back buttons, the last page holds the remaining 20.
    await pager(page)
      .getByRole("button", { name: t("pagination.next") })
      .click();
    await expect(countLine(page)).toContainText("Seite 2 von 3");
    await pager(page)
      .getByRole("button", { name: t("pagination.next") })
      .click();
    await expect(countLine(page)).toContainText("Seite 3 von 3");
    await expect(rows(page, tag)).toHaveCount(COUNT - 2 * PAGE_SIZE);
    await expect(pager(page).getByRole("button", { name: t("pagination.next") })).toBeDisabled();
    await pager(page)
      .getByRole("button", { name: t("pagination.previous") })
      .click();
    await expect(countLine(page)).toContainText("Seite 2 von 3");

    // Quick filter by vendor: every second article, 60 over two pages. Back to all vendors.
    await openFilters(page);
    await chooseSearchable(
      page.getByRole("combobox", { name: "Lieferant" }),
      catalog.vendors[0]!.name,
    );
    await expect(countLine(page)).toContainText(/60 (von \d+ )?Artikel/);
    await expect(countLine(page)).toContainText("Seite 1 von 2");
    await chooseSearchable(page.getByRole("combobox", { name: "Lieferant" }), "Alle Lieferanten");
    await expect(countLine(page)).toContainText(/120 (von \d+ )?Artikel/);

    // Search by name: one article.
    await search(page).fill(`Kerze ${tag} 042`);
    await expect(countLine(page)).toContainText(/(^|\s)1 (von \d+ )?Artikel/);
    await expect(rows(page, tag)).toHaveCount(1);
    await expect(page.getByRole("link", { name: `Kerze ${tag} 042`, exact: true })).toBeVisible();

    // Search by EAN (13 digits, exact match): one article.
    const eanOf17 = articles[16]!.ean;
    await search(page).fill(eanOf17);
    await expect(rows(page, tag)).toHaveCount(1);
    await expect(page.getByRole("link", { name: articles[16]!.name, exact: true })).toBeVisible();

    // The address keeps the search through a reload.
    await page.reload();
    await expect(search(page)).toHaveValue(eanOf17);
    await expect(rows(page, tag)).toHaveCount(1);

    // Details, then "Zurück": the search comes back with the list.
    await page.getByRole("link", { name: articles[16]!.name, exact: true }).click();
    await expect(page.getByRole("heading", { level: 1, name: articles[16]!.name })).toBeVisible();
    await page.getByRole("link", { name: t("common.back") }).click();
    await expect(search(page)).toHaveValue(eanOf17);
    await expect(rows(page, tag)).toHaveCount(1);

    // Back to the tag, page 2, a details page from there and "Zurück": the page comes back.
    await search(page).fill(tag);
    await expect(countLine(page)).toContainText("Seite 1 von 3");
    await pager(page)
      .getByRole("button", { name: t("pagination.next") })
      .click();
    await expect(countLine(page)).toContainText("Seite 2 von 3");
    const firstOnPage = `Kerze ${tag} 051`;
    await page.getByRole("link", { name: firstOnPage, exact: true }).click();
    await expect(page.getByRole("heading", { level: 1, name: firstOnPage })).toBeVisible();
    await page.getByRole("link", { name: t("common.back") }).click();
    await expect(countLine(page)).toContainText("Seite 2 von 3");
    await expect(page).toHaveURL(/page=2/);

    // Reset: every criterion goes, the search field empties.
    await openFilters(page);
    await page.getByRole("button", { name: "Filter zurücksetzen" }).click();
    await expect(search(page)).toHaveValue("");
    await expect(page).not.toHaveURL(/q=/);

    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    if (desktop) {
      // The column widths of the contract (rem at the default 16 px): Lieferant 10.5, Kategorie 11.5, VK brutto 9.5 (the
      // "von" and "bis" filters stacked), Bestand 9.5 (each with a 32 px sort button, feature 008), Aktionen 11 for three buttons
      // (Users with the print action). Four buttons (Admins who can print) wrap in two rows below 1280 px.
      // There is no column "Hersteller-Nr.": the number is the second line of the Lieferant cell.
      const width = async (name: string) =>
        (await page.getByRole("columnheader", { name, exact: true }).boundingBox())?.width ?? 0;
      await expect(
        page.getByRole("columnheader", { name: t("articles.column.manufacturerNumber") }),
      ).toHaveCount(0);
      expect(await width("Lieferant")).toBeCloseTo(10.5 * 16, -1);
      expect(await width("Kategorie")).toBeCloseTo(11.5 * 16, -1);
      expect(await width("VK brutto")).toBeCloseTo(9.5 * 16, -1);
      expect(await width("Bestand")).toBeCloseTo(9.5 * 16, -1);
      expect(await width("Aktionen")).toBeCloseTo(11 * 16, -1);
      // This list is read as a User: 62 rem of content less 52 rem of fixed columns leaves 10 rem for the name.
      expect(await width("Name")).toBeGreaterThanOrEqual(9.5 * 16);

      // The price range is one field as wide as the cell less the sort button; a click opens a popover with "von" and "bis".
      const price = await page.getByRole("button", { name: /^Filter VK/ }).boundingBox();
      expect(price?.width ?? 0).toBeCloseTo(9.5 * 16 - 24 - 36, -1);

      // The column filters stand in the header row, directly under their column (cell padding 12 px), with the sort
      // button (32 px and a 4 px gap) after them.
      for (const name of ["Lieferant", "Kategorie"]) {
        const header = await page.getByRole("columnheader", { name, exact: true }).boundingBox();
        const control = await page.getByRole("combobox", { name }).boundingBox();
        expect(Math.abs((control?.x ?? 0) - ((header?.x ?? 0) + 12))).toBeLessThan(2);
        expect(control?.width ?? 0).toBeCloseTo((header?.width ?? 0) - 24 - 36, -1);
      }
    }
  });
});
