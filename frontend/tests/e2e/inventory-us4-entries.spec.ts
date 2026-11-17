import { createTaxRate, freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

// Feature 007, US4 (spec US4; quickstart scenario 5; T047): an entry of an open run is edited (pencil, count dialog with
// the values) and deleted (bin, confirmation) by keyboard, the entries and the run list follow, and a second browser that
// changed the same entry gets the "changed in the meantime" message on its save. Runs against the E2E container with the
// test-auth adapter (research R15), once per project (phone 360x740, desktop 1280x800), so each check of axe and of the
// horizontal overflow runs at both widths. The persona comes from `?as=user|admin`. The location, vendor, category,
// articles, run and entries are seeded through the API with a per-run suffix. A run with entries cannot be deleted, so the
// run and the articles it counted stay behind (as in the other inventory specs); their names carry the suffix. The texts
// without a key are the binding German texts of contracts/ui-routes.md.

let suffix = newSuffix();
// Every test gets its own suffix: vendor, category, location and account names are unique in the database.
test.beforeEach(() => {
  suffix = newSuffix();
});

function newSuffix() {
  return `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;
}

/** `yyyy-MM-dd` of today, in the browser's time zone. */
function isoToday(): string {
  const date = new Date();
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/** `dd.MM.yyyy` of a `yyyy-MM-dd` day. */
const deDate = (iso: string) => iso.split("-").reverse().join(".");

/** A random EAN-13 with a valid check digit (the 400 prefix keeps it clear of custom EANs). */
function randomEan(): string {
  let body = "400";
  for (let i = 0; i < 9; i++) body += Math.floor(Math.random() * 10);
  const sum = [...body].reduce(
    (total, digit, index) => total + Number(digit) * (index % 2 ? 3 : 1),
    0,
  );
  return `${body}${(10 - (sum % 10)) % 10}`;
}

/** A price as the German list shows it, with the euro sign: "2,00 €" (the space may be a no-break space). */
const euro = (amount: string) => new RegExp(`${amount}\\s€`);

const CHANGED = "Diese Inventur wurde inzwischen geändert. Die aktuellen Werte werden angezeigt.";

async function signInAs(page: Page, path: string, persona: "admin" | "user" = "user") {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText("Wird geladen …")).toHaveCount(0);
}

async function expectNoAxeViolations(page: Page) {
  // Wait for running animations (the status bar fades in and the dialogs open) so axe never measures a half-transparent colour.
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

/** Set-up and clean-up only, as Admin, through the API. */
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

/** Deletes a resource if it still exists; reads its current ETag first (If-Match). Refusals are left as they are. */
async function remove(request: APIRequestContext, headers: Record<string, string>, path: string) {
  const current = await request.get(path, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(path, { headers: { ...headers, "If-Match": etag } });
}

interface Seed {
  locationId: string;
  runId?: string;
  articleIds: string[];
  categoryId?: string;
  vendorId?: string;
}

interface SeededArticle {
  id: string;
  name: string;
  ean: string;
}

test.describe("Inventory US4: entries", () => {
  const seeded: Seed[] = [];

  test.afterAll(async ({ request }) => {
    const headers = await adminHeaders(request);
    for (const seed of seeded) {
      if (seed.runId) await remove(request, headers, `/api/inventory-runs/${seed.runId}`);
      for (const articleId of seed.articleIds) {
        await remove(request, headers, `/api/articles/${articleId}`);
      }
      if (seed.categoryId) await remove(request, headers, `/api/categories/${seed.categoryId}`);
      if (seed.vendorId) await remove(request, headers, `/api/vendors/${seed.vendorId}`);
      await remove(request, headers, `/api/stock-locations/${seed.locationId}`);
    }
  });

  /**
   * An open run for a fresh location with one entry per article of `articles`: the article (EK netto in euro, its own
   * EAN), counted `quantity` times at its EK netto. The `key` becomes part of the name, so the rows can be told apart.
   */
  async function seedOpenRun(
    request: APIRequestContext,
    articles: { key: string; buyingPrice: number; quantity: number }[],
  ) {
    const headers = await adminHeaders(request);
    const rate = await createTaxRate(request, headers);
    // The proceeds account numbers are shared with parallel tests: retry on a clash.
    let account: { id: string } | undefined;
    for (let attempt = 0; attempt < 30 && !account; attempt++) {
      const accountNumber = await freeAccountNumber(request, headers);
      const response = await request.post("/api/proceeds-accounts", {
        headers,
        data: {
          accountNumber,
          name: `E2E Erlöse Eintraege ${accountNumber}-${suffix}`,
          taxRateId: rate.id,
        },
      });
      if (response.status() === 201) account = (await response.json()) as { id: string };
      else expect(response.status(), "/api/proceeds-accounts").toBe(409);
    }
    if (!account) throw new Error("no free account number");
    const vendor = await create(request, headers, "/api/vendors", {
      name: `E2E Lieferant Eintraege ${suffix}`,
      calculationFactor: 2.5,
    });
    const category = await create(request, headers, "/api/categories", {
      name: `E2E Kategorie Eintraege ${suffix}`,
      proceedsAccountId: account.id,
    });
    const locationName = `E2E Lager Eintraege ${suffix}`;
    const location = await create(request, headers, "/api/stock-locations", {
      name: locationName,
    });
    const seed: Seed = {
      locationId: location.id,
      articleIds: [],
      categoryId: category.id,
      vendorId: vendor.id,
    };
    seeded.push(seed);

    const run = await create(request, headers, "/api/inventory-runs", {
      locationId: location.id,
      inventoryDate: isoToday(),
    });
    seed.runId = run.id;

    const seededArticles: SeededArticle[] = [];
    for (const { key, buyingPrice, quantity } of articles) {
      const ean = randomEan();
      const name = `E2E ${key} ${suffix}`;
      const article = await create(request, headers, "/api/articles", {
        name,
        vendorId: vendor.id,
        categoryId: category.id,
        buyingPrice,
        sellingPrice: 10,
        eans: [ean],
        generateCustomEan: false,
      });
      seed.articleIds.push(article.id);
      seededArticles.push({ id: article.id, name, ean });
      await create(request, headers, `/api/inventory-runs/${run.id}/entries`, {
        id: crypto.randomUUID(),
        articleId: article.id,
        quantity,
        valuation: buyingPrice,
      });
    }
    return { runId: run.id, location: locationName, articles: seededArticles };
  }

  /** The entry rows of the table that show this article name. */
  const rowsOf = (page: Page, name: string) => page.getByRole("row").filter({ hasText: name });

  /** The "Anzahl" cell of the entry row of this article. */
  const quantityOf = (page: Page, name: string): Locator =>
    rowsOf(page, name).locator('td[data-label="Anzahl"]');

  test("an entry is edited and another deleted, by keyboard; the entries and the run list follow", async ({
    page,
    request,
  }) => {
    const { runId, location, articles } = await seedOpenRun(request, [
      { key: "Bearbeiten", buyingPrice: 4.2, quantity: 1 },
      { key: "Löschen", buyingPrice: 3, quantity: 2 },
    ]);
    const [edited, deleted] = articles as [SeededArticle, SeededArticle];

    await signInAs(page, `/inventur/${runId}`, "user");
    const field = page.getByRole("textbox", { name: "EAN scannen oder eingeben" });
    await expect(field).toBeFocused();
    await expect(quantityOf(page, edited.name)).toHaveText("1");

    // Edit: the pencil of the row opens the count dialog; the count is focused and selected, typing replaces it.
    await rowsOf(page, edited.name)
      .getByRole("button", { name: `Eintrag ${edited.name} bearbeiten` })
      .focus();
    await page.keyboard.press("Enter");
    const dialog = page.getByRole("dialog", { name: edited.name });
    await expect(dialog).toBeVisible();
    const count = dialog.getByRole("textbox", { name: "Anzahl" });
    await expect(count).toBeFocused();
    await expect(count).toHaveValue("1");
    await expect(dataOf(dialog, "Kalkulation")).toHaveText("2,50");
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);

    await page.keyboard.type("5");
    await page.keyboard.press("Enter");
    await expect(dialog).toBeHidden();
    await expect(field).toBeFocused();
    await expect(page.getByRole("status")).toContainText(`„${edited.name}“: 5 erfasst.`);
    await expect(quantityOf(page, edited.name)).toHaveText("5");

    // Delete: the bin of the row asks first; "Abbrechen" is focused, Tab moves to "Endgültig löschen".
    await rowsOf(page, deleted.name)
      .getByRole("button", { name: `Eintrag ${deleted.name} löschen` })
      .focus();
    await page.keyboard.press("Enter");
    const confirm = page.getByRole("alertdialog", {
      name: `Eintrag „${deleted.name}“ (2) löschen?`,
    });
    await expect(confirm).toBeVisible();
    await expect(confirm.getByRole("button", { name: "Abbrechen" })).toBeFocused();
    await expectNoAxeViolations(page);
    await page.keyboard.press("Tab");
    await expect(confirm.getByRole("button", { name: "Endgültig löschen" })).toBeFocused();
    await page.keyboard.press("Enter");
    await expect(confirm).toBeHidden();
    await expect(rowsOf(page, deleted.name)).toHaveCount(0);
    await expect(field).toBeFocused();
    await expect(page.getByRole("status")).toContainText(deleted.name);
    await expectNoHorizontalScroll(page);

    // The run list shows the counted articles (1, the deleted one is gone) and the value 5 × 4,20 € = 21,00 €.
    await signInAs(page, "/inventur", "user");
    const runRow = page
      .getByRole("row")
      .filter({ hasText: location })
      .filter({ hasText: deDate(isoToday()) });
    await expect(runRow).toContainText(euro("21,00"));
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("a second browser changed the same entry: the second save gets the changed message and the current values", async ({
    page,
    request,
  }) => {
    const { runId, articles } = await seedOpenRun(request, [
      { key: "Konflikt", buyingPrice: 4.2, quantity: 1 },
    ]);
    const [article] = articles as [SeededArticle];

    await signInAs(page, `/inventur/${runId}`, "user");
    await expect(quantityOf(page, article.name)).toHaveText("1");
    const field = page.getByRole("textbox", { name: "EAN scannen oder eingeben" });

    // The other browser reads the same run and changes the entry first.
    const other = await page.context().newPage();
    await signInAs(other, `/inventur/${runId}`, "user");
    await expect(quantityOf(other, article.name)).toHaveText("1");
    await rowsOf(other, article.name)
      .getByRole("button", { name: `Eintrag ${article.name} bearbeiten` })
      .focus();
    await other.keyboard.press("Enter");
    const otherCount = other
      .getByRole("dialog", { name: article.name })
      .getByRole("textbox", { name: "Anzahl" });
    await expect(otherCount).toBeFocused();
    await other.keyboard.type("3");
    await other.keyboard.press("Enter");
    await expect(quantityOf(other, article.name)).toHaveText("3");
    await other.close();

    // This browser still shows 1 and saves its change: the entry changed meanwhile.
    await rowsOf(page, article.name)
      .getByRole("button", { name: `Eintrag ${article.name} bearbeiten` })
      .focus();
    await page.keyboard.press("Enter");
    const dialog = page.getByRole("dialog", { name: article.name });
    await expect(dialog).toBeVisible();
    await page.keyboard.type("7");
    await page.keyboard.press("Enter");

    await expect(page.getByText(CHANGED)).toBeVisible();
    await expect(dialog).toBeHidden();
    await expect(quantityOf(page, article.name)).toHaveText("3");
    await expect(field).toBeFocused();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });
});

/** The value of a compact data list term in the count dialog ("Kalkulation" → "2,50"). */
function dataOf(dialog: Locator, term: string) {
  return dialog
    .locator("dt", { hasText: new RegExp(`^${term}$`) })
    .locator("xpath=following-sibling::dd[1]");
}
