import { createTaxRate, freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Feature 007, US2 Independent Test: a User counts by scanner in an open run with Automatikmodus (spec US2). The
// scanner is simulated with `keyboard.type(ean)` followed by Enter, without waits in between. Runs against the E2E
// container with the test-auth adapter (research R15), once per project (phone 360x740, desktop 1280x800). The persona
// comes from `?as=user|admin`. The location, vendor, category, articles and run are seeded through the API with a
// per-run suffix. A run with entries cannot be deleted, so the run and the articles it counted stay behind (as in the
// other inventory and stock specs); their names carry the suffix. The texts without a key are the binding German texts
// of contracts/ui-routes.md.

let suffix = newSuffix();
// Every test gets its own suffix: vendor, category, location and account names are unique in the database.
test.beforeEach(() => {
  suffix = newSuffix();
});

function newSuffix() {
  return `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;
}
const COUNT = 30;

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

/** The counted article number `index`, named so that the scan order is visible in the table. */
const articleName = (index: number) => `E2E Zählung ${String(index).padStart(2, "0")} ${suffix}`;

async function signInAs(page: Page, path: string, persona: "admin" | "user" = "user") {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText("Wird geladen …")).toHaveCount(0);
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

test.describe("Inventory US2: auto scan", () => {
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

  /** An open run for a fresh location, with COUNT articles of one vendor, each with its own EAN. */
  async function seedOpenRun(request: APIRequestContext) {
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
          name: `E2E Erlöse Zählung ${accountNumber}-${suffix}`,
          taxRateId: rate.id,
        },
      });
      if (response.status() === 201) account = (await response.json()) as { id: string };
      else expect(response.status(), "/api/proceeds-accounts").toBe(409);
    }
    if (!account) throw new Error("no free account number");
    const vendor = await create(request, headers, "/api/vendors", {
      name: `E2E Lieferant Zählung ${suffix}`,
      calculationFactor: 2.5,
    });
    const category = await create(request, headers, "/api/categories", {
      name: `E2E Kategorie Zählung ${suffix}`,
      proceedsAccountId: account.id,
    });
    const location = await create(request, headers, "/api/stock-locations", {
      name: `E2E Lager Zählung ${suffix}`,
    });
    const seed: Seed = {
      locationId: location.id,
      articleIds: [],
      categoryId: category.id,
      vendorId: vendor.id,
    };
    seeded.push(seed);

    const eans: string[] = [];
    for (let index = 0; index < COUNT; index++) {
      const ean = randomEan();
      eans.push(ean);
      const article = await create(request, headers, "/api/articles", {
        name: articleName(index),
        vendorId: vendor.id,
        categoryId: category.id,
        buyingPrice: 3.98,
        sellingPrice: 10,
        eans: [ean],
        generateCustomEan: false,
      });
      seed.articleIds.push(article.id);
    }

    const run = await create(request, headers, "/api/inventory-runs", {
      locationId: location.id,
      inventoryDate: isoToday(),
    });
    seed.runId = run.id;
    return { runId: run.id, eans };
  }

  /** The names of the listed entries over all pages, in table order (newest first). */
  async function listedNames(page: Page): Promise<string[]> {
    const names: string[] = [];
    const pagination = page.getByRole("navigation", { name: "Seitennavigation" });
    for (;;) {
      const rows = page.getByRole("row");
      const count = await rows.count();
      for (let i = 1; i < count; i++) {
        names.push((await rows.nth(i).getByRole("link").first().textContent()) ?? "");
      }
      const next = pagination.getByRole("button", { name: "Weiter" });
      if ((await next.count()) === 0 || (await next.isDisabled())) break;
      const current = Number(await pagination.locator('[aria-current="page"]').textContent());
      await Promise.all([
        page.waitForResponse((response) => response.url().includes("/entries?page=")),
        next.click(),
      ]);
      // The response arrives before the new rows render: read on only once the next page is the current one.
      await expect(pagination.locator('[aria-current="page"]')).toHaveText(String(current + 1));
    }
    return names;
  }

  test("a User enables auto mode and scans thirty known EANs without waiting: thirty rows in input order", async ({
    page,
    request,
  }) => {
    const { runId, eans } = await seedOpenRun(request);

    await signInAs(page, `/inventur/${runId}`, "user");
    // Keyboard only: the field has the focus on load; Tab to the checkbox, Space switches Automatikmodus on.
    const field = page.getByRole("textbox", { name: "EAN scannen oder eingeben" });
    const auto = page.getByRole("checkbox", { name: "Automatikmodus" });
    await expect(field).toBeFocused();
    await page.keyboard.press("Tab");
    await expect(auto).toBeFocused();
    await page.keyboard.press("Space");
    await expect(auto).toBeChecked();
    await page.keyboard.press("Shift+Tab");
    await expect(field).toBeFocused();

    for (const ean of eans) {
      await page.keyboard.type(ean);
      await page.keyboard.press("Enter");
    }

    await expect(page.getByText(`${COUNT} Einträge`, { exact: true })).toBeVisible({
      timeout: 30_000,
    });
    await expect(field).toHaveValue("");
    await expect(page.getByRole("status")).toContainText(`„${articleName(COUNT - 1)}“ +1`);

    // The table is newest first: read over both pages and reversed, the names are the scan order.
    const names = await listedNames(page);
    expect(names).toHaveLength(COUNT);
    expect(names.reverse()).toEqual(
      Array.from({ length: COUNT }, (_, index) => articleName(index)),
    );

    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("an unknown EAN shows the error message; after a reload auto mode is still on", async ({
    page,
    request,
  }) => {
    const { runId, eans } = await seedOpenRun(request);
    let unknown = randomEan();
    while (eans.includes(unknown)) unknown = randomEan();

    await signInAs(page, `/inventur/${runId}`, "user");
    const field = page.getByRole("textbox", { name: "EAN scannen oder eingeben" });
    await page.keyboard.press("Alt+KeyA");
    await expect(page.getByRole("checkbox", { name: "Automatikmodus" })).toBeChecked();

    await page.keyboard.type(unknown);
    await page.keyboard.press("Enter");

    await expect(page.getByRole("alert")).toContainText(
      `Kein Artikel mit der EAN ${unknown} gefunden.`,
    );
    await expect(field).toHaveValue("");

    await page.reload();
    await expect(page.getByText("Wird geladen …")).toHaveCount(0);
    await expect(page.getByRole("checkbox", { name: "Automatikmodus" })).toBeChecked();
    await expect(field).toBeFocused();

    await expectNoHorizontalScroll(page);
    await expectNoScrollPastContent(page);
    await expectNoAxeViolations(page);
  });
});
