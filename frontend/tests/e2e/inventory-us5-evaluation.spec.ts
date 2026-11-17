import { createTaxRate, freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

// Feature 007, US5 (spec US5; quickstart scenario 6; T054): the evaluation of a run. The run is dated the day before
// yesterday; the delivery into "Laden" and the transfer "Laden" → "Keller" are finalized today, so both lie after the
// Stichzeitpunkt and the stock at it stays 0 (a movement after the cutoff is left out). The rows, the values, the view
// toggle by keyboard and the filters in the address are checked. Runs against the E2E container with the test-auth
// adapter (research R15), once per project (phone 360x740, desktop 1280x800), so each check of axe and of the horizontal
// overflow runs at both widths. The persona comes from `?as=user|admin`. Everything is seeded through the API with a
// per-run suffix. A run with entries cannot be deleted, so the run and the articles stay behind (as in the other inventory
// specs); their names carry the suffix. The texts without a key are the binding German texts of contracts/ui-routes.md.

let suffix = newSuffix();
// Every test gets its own suffix: vendor, category, location and account names are unique in the database.
test.beforeEach(() => {
  suffix = newSuffix();
});

function newSuffix() {
  return `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;
}

/** `yyyy-MM-dd` of the day `days` days before today, in the browser's time zone. */
function isoDaysAgo(days: number): string {
  const date = new Date();
  date.setDate(date.getDate() - days);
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

/** The page cannot scroll beyond its last content element (no reserved empty strip below it). */
async function expectNoScrollPastContent(page: Page) {
  const slack = await page.evaluate(() => {
    const main = document.querySelector("main");
    const scroller =
      main && getComputedStyle(main).overflowY === "auto" ? main : document.scrollingElement;
    if (!main || !scroller) {
      return 0;
    }
    const top = scroller === main ? main.getBoundingClientRect().top - main.scrollTop : 0;
    const offset = scroller === main ? 0 : window.scrollY;
    let bottom = 0;
    for (const el of main.querySelectorAll("*")) {
      const r = el.getBoundingClientRect();
      if (r.height > 0 && getComputedStyle(el).position !== "fixed" && !el.closest("table")) {
        bottom = Math.max(bottom, r.bottom - top + offset);
      }
    }
    const end = bottom + parseFloat(getComputedStyle(main).paddingBottom);
    return scroller.scrollHeight - Math.max(end, scroller.clientHeight);
  });
  expect(slack).toBeLessThanOrEqual(1);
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

/** Writes the draft's document and finalizes the movement (If-Match with the ETags as they come). */
async function finalize(
  request: APIRequestContext,
  headers: Record<string, string>,
  movement: { id: string; etag: string },
  document: unknown,
) {
  const saved = await request.put(`/api/stock-movements/${movement.id}`, {
    headers: { ...headers, "If-Match": movement.etag },
    data: document,
  });
  expect(saved.status(), "draft").toBe(200);
  const finalized = await request.post(`/api/stock-movements/${movement.id}/finalize`, {
    headers: { ...headers, "If-Match": saved.headers()["etag"] ?? "" },
  });
  expect(finalized.status(), "finalize").toBe(200);
}

interface Seed {
  locationIds: string[];
  runId?: string;
  articleIds: string[];
  categoryId?: string;
  vendorId?: string;
}

interface SeededArticle {
  id: string;
  name: string;
}

test.describe("Inventory US5: evaluation", () => {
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
      for (const locationId of seed.locationIds) {
        await remove(request, headers, `/api/stock-locations/${locationId}`);
      }
    }
  });

  /**
   * A vendor (Kalkulation 2,50), the locations "Laden" and "Keller", and two articles A (EK netto 4,20 €) and B (3,00 €).
   * Today: a delivery of 10 × A into "Laden" and a transfer of 2 × A from "Laden" to "Keller", both finalized after the
   * Stichzeitpunkt of the run. The run for "Laden" is dated the day before yesterday; it counts 3 × A and 1 × B.
   */
  async function seedEvaluation(request: APIRequestContext) {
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
          name: `E2E Erlöse Auswertung ${accountNumber}-${suffix}`,
          taxRateId: rate.id,
        },
      });
      if (response.status() === 201) account = (await response.json()) as { id: string };
      else expect(response.status(), "/api/proceeds-accounts").toBe(409);
    }
    if (!account) throw new Error("no free account number");
    const vendor = await create(request, headers, "/api/vendors", {
      name: `E2E Lieferant Auswertung ${suffix}`,
      calculationFactor: 2.5,
    });
    const category = await create(request, headers, "/api/categories", {
      name: `E2E Kategorie Auswertung ${suffix}`,
      proceedsAccountId: account.id,
    });
    const laden = await create(request, headers, "/api/stock-locations", {
      name: `E2E Laden Auswertung ${suffix}`,
    });
    const keller = await create(request, headers, "/api/stock-locations", {
      name: `E2E Keller Auswertung ${suffix}`,
    });
    const seed: Seed = {
      locationIds: [laden.id, keller.id],
      articleIds: [],
      categoryId: category.id,
      vendorId: vendor.id,
    };
    seeded.push(seed);

    const articles: SeededArticle[] = [];
    for (const [key, buyingPrice] of [
      ["A", 4.2],
      ["B", 3],
    ] as const) {
      const name = `E2E Auswertung ${key} ${suffix}`;
      const article = await create(request, headers, "/api/articles", {
        name,
        vendorId: vendor.id,
        categoryId: category.id,
        buyingPrice,
        sellingPrice: 10,
        eans: [randomEan()],
        generateCustomEan: false,
      });
      seed.articleIds.push(article.id);
      articles.push({ id: article.id, name });
    }
    const [a, b] = articles as [SeededArticle, SeededArticle];

    // Finalized today, after the cutoff of the run (the server stamps the effective time).
    const delivery = await create(request, headers, "/api/stock-movements", {
      type: "delivery",
      lines: [],
    });
    await finalize(request, headers, delivery, {
      vendorId: vendor.id,
      locationIds: [laden.id],
      lines: [
        {
          id: crypto.randomUUID(),
          articleId: a.id,
          counts: [{ locationId: laden.id, quantity: 10 }],
        },
      ],
    });
    const transfer = await create(request, headers, "/api/stock-movements", {
      type: "transfer",
      lines: [],
    });
    await finalize(request, headers, transfer, {
      sourceLocationId: laden.id,
      destinationLocationId: keller.id,
      lines: [{ id: crypto.randomUUID(), articleId: a.id, quantity: 2 }],
    });

    const inventoryDate = isoDaysAgo(2);
    const run = await create(request, headers, "/api/inventory-runs", {
      locationId: laden.id,
      inventoryDate,
    });
    seed.runId = run.id;
    for (const [article, quantity, buyingPrice] of [
      [a, 3, 4.2],
      [b, 1, 3],
    ] as const) {
      await create(request, headers, `/api/inventory-runs/${run.id}/entries`, {
        id: crypto.randomUUID(),
        articleId: article.id,
        quantity,
        valuation: buyingPrice,
      });
    }
    return { runId: run.id, inventoryDate, a, b };
  }

  /** The table row of this article. */
  const rowOf = (page: Page, name: string): Locator =>
    page.locator("table tbody tr").filter({ hasText: name });

  /** The text of the cell under the column `header` in the row of the article ("Bestand", "Gezählt", …). */
  async function cellOf(page: Page, name: string, header: string): Promise<string> {
    const headers = (await page.locator("table thead th").allTextContents()).map((text) =>
      text.trim(),
    );
    const index = headers.indexOf(header);
    expect(index, `column ${header}`).toBeGreaterThanOrEqual(0);
    const text = await rowOf(page, name).locator("td, th").nth(index).textContent();
    return (text ?? "").replace(/\s+/g, " ").trim();
  }

  /** The filter disclosure of the phones ("Filter"); on wider screens the filters are always shown. */
  async function openFilters(page: Page) {
    const toggle = page.getByRole("button", { name: /^Filter( \(\d+\))?$/ });
    if (await toggle.isVisible()) {
      await toggle.click();
    }
  }

  test("the rows show the counts against the stock at the Stichzeitpunkt, which leaves out the movements after it", async ({
    page,
    request,
  }) => {
    const { runId, inventoryDate, a, b } = await seedEvaluation(request);

    await signInAs(page, `/inventur/${runId}/auswertung`, "user");
    await expect(
      page.getByRole("heading", {
        level: 1,
        name: `Inventur E2E Laden Auswertung ${suffix} zum ${deDate(inventoryDate)}`,
      }),
    ).toBeVisible();
    await expect(page.getByText(`Bestand zum ${deDate(inventoryDate)}, 23:59:59`)).toBeVisible();
    await expect(page.getByText("2 von 2 Artikeln", { exact: true })).toBeVisible();

    // A: the delivery (+10) and the transfer (−2) are finalized after the cutoff: stock 0, not 10 and not −2.
    await expect(rowOf(page, a.name)).toBeVisible();
    expect(await cellOf(page, a.name, "Bestand")).toBe("0");
    expect(await cellOf(page, a.name, "Gezählt")).toBe("3");
    expect(await cellOf(page, a.name, "Differenz")).toBe("+3");
    // "Wert" is the unit value (contracts/ui-routes.md), here the buying price 4,20 € EK netto.
    expect(await cellOf(page, a.name, "Wert")).toMatch(euro("4,20"));
    expect(await cellOf(page, a.name, "Wert")).toContain("EK netto");

    // B: no stock, counted 1, valued at EK netto 3,00 €.
    expect(await cellOf(page, b.name, "Bestand")).toBe("0");
    expect(await cellOf(page, b.name, "Gezählt")).toBe("1");
    expect(await cellOf(page, b.name, "Differenz")).toBe("+1");
    expect(await cellOf(page, b.name, "Wert")).toMatch(euro("3,00"));

    // The user sees the evaluation only: no close, booking or reopen actions.
    await expect(page.getByRole("button", { name: "Inventur schließen" })).toHaveCount(0);
    await expect(page.getByRole("button", { name: "Differenzen ausbuchen" })).toHaveCount(0);

    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);
    await expectNoScrollPastContent(page);
  });

  test("the view toggles by keyboard and the address carries it", async ({ page, request }) => {
    const { runId, a, b } = await seedEvaluation(request);

    await signInAs(page, `/inventur/${runId}/auswertung`, "user");
    await expect(rowOf(page, a.name)).toBeVisible();

    // The checked segment is entered with Tab; the arrow keys move and select.
    const all = page.getByRole("radio", { name: "Alle anzeigen" });
    await all.focus();
    await expect(all).toHaveAttribute("aria-checked", "true");

    await page.keyboard.press("ArrowRight");
    await expect(page.getByRole("radio", { name: "Nur Differenzen anzeigen" })).toHaveAttribute(
      "aria-checked",
      "true",
    );
    await expect(page.getByRole("radio", { name: "Nur Differenzen anzeigen" })).toBeFocused();
    await expect(page).toHaveURL(/view=differences/);
    // Both rows differ from their stock (+3 and +1): both stay.
    await expect(page.getByText("2 von 2 Artikeln", { exact: true })).toBeVisible();
    await expect(rowOf(page, a.name)).toBeVisible();
    await expect(rowOf(page, b.name)).toBeVisible();

    // "Nur Fehlende anzeigen" keeps only the articles counted at 0; every article of this run was counted.
    await page.keyboard.press("ArrowRight");
    await expect(page.getByRole("radio", { name: "Nur Fehlende anzeigen" })).toHaveAttribute(
      "aria-checked",
      "true",
    );
    await expect(page).toHaveURL(/view=missing/);
    await expect(page.getByText("0 von 2 Artikeln", { exact: true })).toBeVisible();
    await expect(page.getByText("Keine Artikel für diese Auswahl.")).toBeVisible();
    await expect(rowOf(page, a.name)).toHaveCount(0);
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);

    // Back to "Alle anzeigen" with Home: the default view is left out of the address.
    await page.keyboard.press("Home");
    await expect(all).toHaveAttribute("aria-checked", "true");
    await expect(all).toBeFocused();
    await expect(page).not.toHaveURL(/view=/);
    await expect(page.getByText("2 von 2 Artikeln", { exact: true })).toBeVisible();
    await expectNoHorizontalScroll(page);
  });

  test("the article filter is written to the address, survives a reload and is reset", async ({
    page,
    request,
  }) => {
    const { runId, a, b } = await seedEvaluation(request);

    await signInAs(page, `/inventur/${runId}/auswertung`, "user");
    await expect(rowOf(page, a.name)).toBeVisible();
    await openFilters(page);

    // The article filter matches the name, ignoring capitalisation (the name carries the run's suffix).
    await page
      .getByRole("textbox", { name: /^(Filter )?Artikel$/ })
      .fill(`e2e auswertung a ${suffix}`);
    await expect(page).toHaveURL(/article=/);
    await expect(page.getByText("1 von 2 Artikeln", { exact: true })).toBeVisible();
    await expect(rowOf(page, a.name)).toBeVisible();
    await expect(rowOf(page, b.name)).toHaveCount(0);
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);

    // Reload: the filter is read back from the address.
    await page.reload();
    await expect(page.getByText("Wird geladen …")).toHaveCount(0);
    await expect(page.getByText("1 von 2 Artikeln", { exact: true })).toBeVisible();

    // "Filter zurücksetzen" clears the filters; the view stays.
    await openFilters(page);
    await page.getByRole("button", { name: "Filter zurücksetzen" }).click();
    await expect(page).not.toHaveURL(/article=/);
    await expect(page.getByText("2 von 2 Artikeln", { exact: true })).toBeVisible();
    await expect(rowOf(page, b.name)).toBeVisible();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });
});
