import { createTaxRate, freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

// Feature 007, US3 (spec US3; quickstart manual scenarios 3 and 4; T040). Manual counting in an open run: lookup by
// EAN or text, the count dialog with "Bewertung" and "Bewertung merken", the advanced search from a text input, and the
// valuation effects on the article page and on other entries. Everything after the sign-in is keyboard only. Runs against
// the E2E container with the test-auth adapter (research R15), once per project (phone 360x740, desktop 1280x800), so
// each check of axe and of the horizontal overflow runs at both widths. The persona comes from `?as=user|admin`. The
// location, vendor, category, articles and run are seeded through the API with a per-run suffix. A run with entries
// cannot be deleted, so the run and the articles it counted stay behind (as in the other inventory specs); their names
// carry the suffix. The texts without a key are the binding German texts of contracts/ui-routes.md.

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

test.describe("Inventory US3: manual count", () => {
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
   * An open run for a fresh location. Vendor Kalkulation 2,50; one article per entry of `articles` (name and EK netto
   * in euro, each with its own EAN). `articles` keys become part of the name, so the rows can be told apart.
   */
  async function seedOpenRun(
    request: APIRequestContext,
    articles: { key: string; buyingPrice: number }[],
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
          name: `E2E Erlöse Manuell ${accountNumber}-${suffix}`,
          taxRateId: rate.id,
        },
      });
      if (response.status() === 201) account = (await response.json()) as { id: string };
      else expect(response.status(), "/api/proceeds-accounts").toBe(409);
    }
    if (!account) throw new Error("no free account number");
    const vendor = await create(request, headers, "/api/vendors", {
      name: `E2E Lieferant Manuell ${suffix}`,
      calculationFactor: 2.5,
    });
    const category = await create(request, headers, "/api/categories", {
      name: `E2E Kategorie Manuell ${suffix}`,
      proceedsAccountId: account.id,
    });
    const location = await create(request, headers, "/api/stock-locations", {
      name: `E2E Lager Manuell ${suffix}`,
    });
    const seed: Seed = {
      locationId: location.id,
      articleIds: [],
      categoryId: category.id,
      vendorId: vendor.id,
    };
    seeded.push(seed);

    const seededArticles: SeededArticle[] = [];
    for (const { key, buyingPrice } of articles) {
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
    }

    const run = await create(request, headers, "/api/inventory-runs", {
      locationId: location.id,
      inventoryDate: isoToday(),
    });
    seed.runId = run.id;
    return { runId: run.id, articles: seededArticles };
  }

  /** The entry rows of the table that show this article name. */
  const rowsOf = (page: Page, name: string) => page.getByRole("row").filter({ hasText: name });

  /** The value of a compact data list term in the count dialog ("Kalkulation" → "2,50"). */
  const dataOf = (dialog: Locator, term: string) =>
    dialog
      .locator("dt", { hasText: new RegExp(`^${term}$`) })
      .locator("xpath=following-sibling::dd[1]");

  /** Types the EAN into the field the way a scanner does, then Enter (keyboard only). */
  async function scan(page: Page, ean: string) {
    // The scan field gets the focus back only after the previous dialog has closed; typing earlier would go nowhere.
    await expect(page.getByRole("textbox", { name: "EAN scannen oder eingeben" })).toBeFocused();
    await page.keyboard.type(ean);
    await page.keyboard.press("Enter");
  }

  test("a manual count with Bewertung merken; the article page shows the remembered valuation", async ({
    page,
    request,
  }) => {
    const { runId, articles } = await seedOpenRun(request, [{ key: "Manuell B", buyingPrice: 3 }]);
    const [article] = articles as [SeededArticle];
    const name = article.name;

    await signInAs(page, `/inventur/${runId}`, "user");
    const field = page.getByRole("textbox", { name: "EAN scannen oder eingeben" });
    await expect(field).toBeFocused();
    // Automatikmodus stays off: a scan opens the count dialog.
    await expect(page.getByRole("checkbox", { name: "Automatikmodus" })).not.toBeChecked();

    await scan(page, article.ean);
    const dialog = page.getByRole("dialog", { name });
    await expect(dialog).toBeVisible();
    await expect(dataOf(dialog, "Kalkulation")).toHaveText("2,50");
    await expect(dialog.getByRole("textbox", { name: "Anzahl" })).toBeFocused();
    const valuation = dialog.getByRole("textbox", { name: "Bewertung" });
    await expect(valuation).toHaveValue("3,00");
    await expect(dialog).toContainText("Aus EK netto");
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);

    // Anzahl 24, Tab to Bewertung 2,00, Tab to "Bewertung merken" (Space), Shift+Tab back and Enter saves.
    await page.keyboard.type("24");
    await page.keyboard.press("Tab");
    await expect(valuation).toBeFocused();
    await page.keyboard.type("2,00");
    await page.keyboard.press("Tab");
    const remember = dialog.getByRole("checkbox", { name: "Bewertung merken" });
    await expect(remember).toBeFocused();
    await page.keyboard.press("Space");
    await expect(remember).toBeChecked();
    await page.keyboard.press("Shift+Tab");
    await expect(valuation).toBeFocused();
    await page.keyboard.press("Enter");

    await expect(dialog).toBeHidden();
    await expect(field).toBeFocused();
    await expect(page.getByRole("status")).toContainText("Bewertung gespeichert");
    const row = rowsOf(page, name);
    await expect(row).toContainText("24");
    await expect(row).toContainText(euro("2,00"));

    // The article page: "Bewertung 2,00 €" in "Preise" and the history line "Bewertung:".
    await signInAs(page, `/artikelverwaltung/artikel/${article.id}`, "user");
    await expect(
      page.locator("dt", { hasText: /^Bewertung$/ }).locator("xpath=following-sibling::dd[1]"),
    ).toHaveText(euro("2,00"));
    await page.getByRole("button", { name: "Verlauf" }).click();
    await expect(page.getByText("Bewertung:", { exact: true })).toBeVisible();

    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("an adjusted entry keeps its value when another count remembers a valuation", async ({
    page,
    request,
  }) => {
    const { runId, articles } = await seedOpenRun(request, [
      { key: "Manuell A", buyingPrice: 3.98 },
      { key: "Manuell B", buyingPrice: 3 },
    ]);
    const [a, b] = articles as [SeededArticle, SeededArticle];

    await signInAs(page, `/inventur/${runId}`, "user");
    const field = page.getByRole("textbox", { name: "EAN scannen oder eingeben" });
    await expect(field).toBeFocused();

    // A: one count at the default valuation (EK netto 3,98 €).
    await scan(page, a.ean);
    await expect(page.getByRole("dialog").getByRole("textbox", { name: "Anzahl" })).toBeFocused();
    await page.keyboard.type("1");
    await page.keyboard.press("Enter");
    await expect(rowsOf(page, a.name)).toContainText(euro("3,98"));

    // B: one count with a changed valuation 1,00 € that is not remembered: the row is adjusted.
    await scan(page, b.ean);
    await expect(page.getByRole("dialog").getByRole("textbox", { name: "Anzahl" })).toBeFocused();
    await page.keyboard.type("1");
    await page.keyboard.press("Tab");
    await page.keyboard.type("1,00");
    await page.keyboard.press("Enter");
    await expect(rowsOf(page, b.name)).toContainText("angepasst");
    await expect(rowsOf(page, b.name)).toContainText(euro("1,00"));

    // A again: 2 pieces, valuation 1,80 € remembered. The non-adjusted A row takes 1,80 €, the adjusted B row keeps 1,00 €.
    await scan(page, a.ean);
    await expect(page.getByRole("dialog").getByRole("textbox", { name: "Anzahl" })).toBeFocused();
    await page.keyboard.type("2");
    await page.keyboard.press("Tab");
    await page.keyboard.type("1,80");
    await page.keyboard.press("Tab");
    await page.keyboard.press("Space");
    await page.keyboard.press("Shift+Tab");
    await page.keyboard.press("Enter");
    await expect(page.getByRole("status")).toContainText("Bewertung gespeichert");
    await expect(field).toBeFocused();

    const rowsA = rowsOf(page, a.name);
    await expect(rowsA.filter({ hasText: euro("1,80") })).toHaveCount(2);
    await expect(rowsA.filter({ hasText: "angepasst" })).toHaveCount(0);
    const rowB = rowsOf(page, b.name);
    await expect(rowB).toContainText("angepasst");
    await expect(rowB).toContainText(euro("1,00"));

    // B again: 2 pieces at the default valuation 3,00 €. B now has two valuations.
    await scan(page, b.ean);
    await expect(page.getByRole("dialog").getByRole("textbox", { name: "Anzahl" })).toBeFocused();
    await page.keyboard.type("2");
    await page.keyboard.press("Enter");
    await expect(field).toBeFocused();

    // The evaluation lists B once with two sub-rows: the default valuation (2 counted), then the adjusted one (1 counted).
    // The article row has no Wert value; its Gezählt cell is the bold sum of the counts (3). There is no sum row.
    await signInAs(page, `/inventur/${runId}/auswertung`, "user");
    const evaluationB = rowsOf(page, b.name);
    await expect(evaluationB).toHaveCount(3);
    await expect(evaluationB.nth(0).locator("td").nth(3)).toHaveText("");
    await expect(evaluationB.nth(0).locator("td").nth(5)).toHaveText("3");
    await expect(evaluationB.nth(0).locator("td").nth(5)).toHaveCSS("font-weight", "600");
    await expect(evaluationB.nth(1)).toContainText(euro("3,00"));
    await expect(evaluationB.nth(1)).toContainText("Bewertung 1 von 2");
    await expect(evaluationB.nth(2)).toContainText("angepasst");
    await expect(evaluationB.nth(2)).toContainText(euro("1,00"));
    await expect(evaluationB.nth(2)).toContainText("Bewertung 2 von 2");

    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("a text without a match opens the advanced search, picks the article and counts it, keyboard only", async ({
    page,
    request,
  }) => {
    const target = `E2E Kerzenhalter ${suffix}`;
    const unknown = `Unbekannt ${suffix}`;
    const { runId, articles } = await seedOpenRun(request, [
      { key: "Kerzenhalter", buyingPrice: 4 },
    ]);
    const [article] = articles as [SeededArticle];
    expect(article.name).toBe(target);

    await signInAs(page, `/inventur/${runId}`, "user");
    const field = page.getByRole("textbox", { name: "EAN scannen oder eingeben" });
    await expect(field).toBeFocused();

    // A text that matches nothing: the no-match dialog, with "Erweiterte Suche" focused.
    await page.keyboard.type(unknown);
    await page.keyboard.press("Enter");
    await expect(page.getByText(`Kein Artikel zu „${unknown}“ gefunden.`)).toBeVisible();
    await expect(page.getByRole("button", { name: "Erweiterte Suche" })).toBeFocused();
    await page.keyboard.press("Enter");

    // The advanced search with the name field focused; the criteria are replaced by the article's name.
    const search = page.getByRole("dialog", { name: "Artikel suchen" });
    await expect(search).toBeVisible();
    const nameField = search.getByRole("textbox", { name: "Name enthält" });
    await expect(nameField).toBeFocused();
    await page.keyboard.press("ControlOrMeta+a");
    await page.keyboard.type(target);
    await page.keyboard.press("Enter");
    await expect(search).toContainText("1 Artikel gefunden");
    await expect(search.getByRole("heading", { level: 2, name: "Ergebnis" })).toBeFocused();
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);

    // Enter on the focused result row picks the article: the count dialog opens for it.
    await search.getByRole("row").filter({ hasText: target }).focus();
    await page.keyboard.press("Enter");
    await expect(search).toBeHidden();
    const count = page.getByRole("dialog", { name: target });
    await expect(count).toBeVisible();
    await expect(count.getByRole("textbox", { name: "Anzahl" })).toBeFocused();
    await page.keyboard.type("2");
    await page.keyboard.press("Enter");

    await expect(count).toBeHidden();
    await expect(field).toBeFocused();
    await expect(rowsOf(page, target)).toContainText("2");
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });
});
