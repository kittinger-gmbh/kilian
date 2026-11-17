import { freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";
import { seedTaxRate } from "./seedTaxRate";

// US5 of feature 004: "Erweiterte Suche". Catalog and articles are seeded through the API with a random
// tag (the same set-up as US3); the search is run through the form as a User. Runs against the container in
// environment E2E with the test-auth adapter (research R15), once per project (phone 360x740, desktop
// 1280x800). The persona comes from `?as=admin|user`.
// The database persists across tests: every name carries the tag, and every assertion on counts is limited
// to the tagged vendor, category or name, so earlier runs do not matter. Deactivation (for the status
// "Deaktiviert") goes through the API; the edit page is covered by US4.

const ROUTE = "/artikelverwaltung/suche";

async function openSearch(page: Page) {
  await page.goto(`${ROUTE}?as=user`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
  await expect(page.getByRole("heading", { level: 1, name: "Erweiterte Suche" })).toBeVisible();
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
  return (await response.json()) as { id: string; etag: string };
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
    accountName = `E2E Erlöse Suche ${accountNumber}-${tag}`;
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

interface Seeded {
  name: string;
  ean?: string;
}

/**
 * The search set, all carrying the tag:
 *  - "Stumpenkerze rot {tag}" (Dekowelt, Kerzen, EK 3,98): the name search "rot kerze {tag}" finds it;
 *  - "Stumpenkerze gold {tag}" (Dekowelt, Kerzen, EK 4,50), deactivated: vendor + EK 2–5 finds it with the
 *    first one, category + "Deaktiviert" finds it alone;
 *  - "Geschenkpapier rot {tag}" (Papierhaus, Geschenkpapier, EK 1,00): never matches the name search;
 *  - "Stumpenkerze lang {tag}" with an EAN: the pattern built from that EAN with two `?` finds it.
 */
async function seedArticles(request: APIRequestContext, tag: string, catalog: Catalog) {
  const headers = await adminHeaders(request);
  const block = (parseInt(tag, 36) % 400000) * 200;
  const ean = ean13(`4006${String(block + 1).padStart(8, "0")}`);

  await create(request, headers, "/api/articles", {
    name: `Stumpenkerze rot ${tag}`,
    vendorId: catalog.vendors[0]!.id,
    categoryId: catalog.leaves[0]!.id,
    buyingPrice: 3.98,
    sellingPrice: 9.9,
    eans: [],
    generateCustomEan: false,
  });
  const gold = await create(request, headers, "/api/articles", {
    name: `Stumpenkerze gold ${tag}`,
    vendorId: catalog.vendors[0]!.id,
    categoryId: catalog.leaves[0]!.id,
    buyingPrice: 4.5,
    sellingPrice: 9,
    eans: [],
    generateCustomEan: false,
  });
  const deactivated = await request.put(`/api/articles/${gold.id}/active`, {
    headers: { ...headers, "If-Match": gold.etag },
    data: { isActive: false },
  });
  expect(deactivated.status(), "deactivate").toBe(200);

  await create(request, headers, "/api/articles", {
    name: `Geschenkpapier rot ${tag}`,
    vendorId: catalog.vendors[1]!.id,
    categoryId: catalog.leaves[1]!.id,
    buyingPrice: 1,
    sellingPrice: 2,
    eans: [],
    generateCustomEan: false,
  });
  await create(request, headers, "/api/articles", {
    name: `Stumpenkerze lang ${tag}`,
    vendorId: catalog.vendors[1]!.id,
    categoryId: catalog.leaves[0]!.id,
    buyingPrice: 2,
    sellingPrice: 4,
    eans: [ean],
    generateCustomEan: false,
  });

  const seeded: Record<string, Seeded> = {
    rot: { name: `Stumpenkerze rot ${tag}` },
    gold: { name: `Stumpenkerze gold ${tag}` },
    lang: { name: `Stumpenkerze lang ${tag}`, ean },
  };
  return seeded;
}

/**
 * The EAN pattern of the search built from the seeded EAN: the 4th and the 12th digit are `?`. It is
 * unique to this run and matches the seeded EAN and nothing else of the tag.
 */
function eanPattern(ean: string) {
  return `${ean.slice(0, 4)}?${ean.slice(5, 11)}?${ean.slice(12)}`;
}

const countLine = (page: Page) => page.getByRole("status").filter({ hasText: "gefunden" });
const resultHeading = (page: Page) => page.getByRole("heading", { level: 2, name: "Ergebnis" });
const field = (page: Page, name: string) => page.getByRole("textbox", { name, exact: true });
const submit = (page: Page) => page.getByRole("button", { name: "Suchen", exact: true });
const reset = (page: Page) => page.getByRole("button", { name: "Zurücksetzen", exact: true });

test.describe("Articles US5: advanced search", () => {
  test("a User searches by name, vendor and price, category and status, EAN pattern, and returns from details", async ({
    page,
    request,
  }) => {
    const tag = random();
    const catalog = await seedCatalog(request, tag);
    const seeded = await seedArticles(request, tag, catalog);
    const lang = seeded.lang!;

    await openSearch(page);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // Name words in any order, contained in the name: "rot kerze {tag}" finds the first article only.
    await field(page, "Name enthält").fill(`rot kerze ${tag}`);
    await submit(page).click();
    await expect(countLine(page)).toContainText("1 Artikel gefunden");
    await expect(resultHeading(page)).toBeFocused();
    await expect(page.getByRole("link", { name: seeded.rot!.name, exact: true })).toBeVisible();
    await expect(page).toHaveURL(/run=1/);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // Vendor and selling price range: vendor plus EK 2 to 5 finds the first and the deactivated article.
    await reset(page).click();
    await expect(resultHeading(page)).toHaveCount(0);
    await chooseSearchable(
      page.getByRole("combobox", { name: "Lieferant" }),
      catalog.vendors[0]!.name,
    );
    await field(page, "EK von").fill("2");
    await field(page, "EK bis").fill("5");
    await submit(page).click();
    await expect(countLine(page)).toContainText("2 Artikel gefunden");
    await expect(page.getByRole("link", { name: seeded.rot!.name, exact: true })).toBeVisible();
    await expect(page.getByRole("link", { name: seeded.gold!.name, exact: true })).toBeVisible();

    // Category and status "Deaktiviert": only the deactivated article of the leaf.
    await reset(page).click();
    await chooseSearchable(
      page.getByRole("combobox", { name: "Kategorie" }),
      catalog.leaves[0]!.displayName,
    );
    await page.getByRole("radio", { name: "Deaktiviert" }).check();
    await submit(page).click();
    await expect(countLine(page)).toContainText("1 Artikel gefunden");
    await expect(page.getByRole("link", { name: seeded.gold!.name, exact: true })).toBeVisible();
    // On the phone the card cell is prefixed by its label ("Status Deaktiviert").
    await expect(page.getByRole("cell", { name: /^(Status )?Deaktiviert$/ })).toBeVisible();

    // EAN pattern with `?`: finds the seeded EAN and nothing else.
    await reset(page).click();
    await field(page, "EAN").fill(eanPattern(lang.ean!));
    await submit(page).click();
    await expect(countLine(page)).toContainText("1 Artikel gefunden");
    await expect(page.getByRole("link", { name: lang.name, exact: true })).toBeVisible();

    // Details, then "Zurück": the search and its result come back with the address.
    await page.getByRole("link", { name: lang.name, exact: true }).click();
    await expect(page.getByRole("heading", { level: 1, name: lang.name })).toBeVisible();
    await page.getByRole("link", { name: t("common.back") }).click();
    await expect(field(page, "EAN")).toHaveValue(eanPattern(lang.ean!));
    await expect(countLine(page)).toContainText("1 Artikel gefunden");
    await expect(page.getByRole("link", { name: lang.name, exact: true })).toBeVisible();

    // A reversed price range is refused at the field and nothing is searched.
    await reset(page).click();
    await field(page, "VK von").fill("10");
    await field(page, "VK bis").fill("2");
    await submit(page).click();
    await expect(page.getByText("„von“ darf nicht größer als „bis“ sein.")).toBeVisible();
    await expect(resultHeading(page)).toHaveCount(0);

    // An EAN with letters is refused at the field.
    await reset(page).click();
    await field(page, "EAN").fill("40063A");
    await submit(page).click();
    await expect(page.getByText("Nur Ziffern und ? erlaubt, höchstens 13 Zeichen.")).toBeVisible();

    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });
});
