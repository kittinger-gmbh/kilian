import { freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";
import { seedTaxRate } from "./seedTaxRate";

// Feature 005, US5 Independent Test: with 5 pieces of an article in "Keller" and 0 in "Regal", a User starts a transfer,
// finds the article, enters 7 (refused at the field: only 5 there), enters 3, reloads, finalizes, and the stock reads
// Keller 2, Regal 3, total 5 (spec US5). Runs against the E2E container (test-auth, research R15), once per project (phone
// 360x740, desktop 1280x800). The persona comes from `?as=user`. Set-up and clean-up go through the API as Admin.

const tag = `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;

async function signInAs(page: Page, path: string, persona = "user") {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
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
  return (await response.json()) as { id: string; etag?: string };
}

/**
 * A proceeds account number is unique within 4000–4999, and every spec draws from that range: a number taken by an earlier
 * run or another spec is drawn again (409, duplicate number), up to 20 times.
 */
async function createAccount(
  request: APIRequestContext,
  headers: Record<string, string>,
  taxRateId: string,
  name: string,
) {
  let response = await request.post("/api/proceeds-accounts", {
    headers,
    data: { accountNumber: await freeAccountNumber(request, headers), name, taxRateId },
  });
  for (
    let attempt = 1;
    (response.status() === 400 || response.status() === 409) && attempt < 20;
    attempt++
  ) {
    response = await request.post("/api/proceeds-accounts", {
      headers,
      data: { accountNumber: await freeAccountNumber(request, headers), name, taxRateId },
    });
  }
  expect(response.status(), "/api/proceeds-accounts").toBe(201);
  return (await response.json()) as { id: string };
}

interface Seed {
  vendorId: string;
  vendorName: string;
  categoryId: string;
  accountId: string;
  rateId: string;
  /** Index 0 is "Keller" (the source, 5 pieces), index 1 is "Regal" (empty). */
  locationIds: string[];
  locationNames: string[];
  articleId: string;
  articleName: string;
}

async function seed(request: APIRequestContext): Promise<Seed> {
  const headers = await adminHeaders(request);
  const rate = await seedTaxRate(request, headers);
  const account = await createAccount(
    request,
    headers,
    rate.id,
    `E2E Erlöse Umlagern ${tag} ${Math.random().toString(36).slice(2, 6)}`,
  );
  const vendorName = `Dekowelt Umlagern ${tag}`;
  const vendor = await create(request, headers, "/api/vendors", {
    name: vendorName,
    calculationFactor: 2.5,
  });
  const category = await create(request, headers, "/api/categories", {
    name: `Kerzen Umlagern ${tag}`,
    proceedsAccountId: account.id,
  });
  const locationNames = [`Keller ${tag}`, `Regal ${tag}`];
  const locationIds: string[] = [];
  for (const name of locationNames) {
    locationIds.push((await create(request, headers, "/api/stock-locations", { name })).id);
  }
  const articleName = `Stumpenkerze Umlagern ${tag}`;
  const article = await create(request, headers, "/api/articles", {
    name: articleName,
    vendorId: vendor.id,
    categoryId: category.id,
    buyingPrice: 3.98,
    sellingPrice: 9.9,
    eans: [],
  });

  // Five pieces into "Keller", written through the draft API and finalized.
  const movement = await create(request, headers, "/api/stock-movements", {
    type: "delivery",
    vendorId: vendor.id,
    locationIds: [locationIds[0]],
    lines: [],
  });
  const saved = await request.put(`/api/stock-movements/${movement.id}`, {
    headers: { ...headers, "If-Match": movement.etag ?? "" },
    data: {
      vendorId: vendor.id,
      locationIds: [locationIds[0]],
      lines: [
        {
          id: crypto.randomUUID(),
          articleId: article.id,
          counts: [{ locationId: locationIds[0], quantity: 5 }],
        },
      ],
    },
  });
  expect(saved.status()).toBe(200);
  const finalized = await request.post(`/api/stock-movements/${movement.id}/finalize`, {
    headers: { ...headers, "If-Match": saved.headers()["etag"] ?? "" },
  });
  expect(finalized.status()).toBe(200);

  return {
    vendorId: vendor.id,
    vendorName,
    categoryId: category.id,
    accountId: account.id,
    rateId: rate.id,
    locationIds,
    locationNames,
    articleId: article.id,
    articleName,
  };
}

/** Deletes a resource if it still exists; reads its current ETag first (If-Match). */
async function remove(request: APIRequestContext, headers: Record<string, string>, path: string) {
  const current = await request.get(path, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(path, { headers: { ...headers, "If-Match": etag } });
}

/** Removes what can be removed; an article with stock movements and a vendor with deliveries stay (the API refuses them). */
async function cleanUp(request: APIRequestContext, seeded: Seed) {
  const headers = await adminHeaders(request);
  await remove(request, headers, `/api/articles/${seeded.articleId}`);
  await remove(request, headers, `/api/categories/${seeded.categoryId}`);
  await remove(request, headers, `/api/vendors/${seeded.vendorId}`);
  await remove(request, headers, `/api/proceeds-accounts/${seeded.accountId}`);
  await remove(request, headers, `/api/tax-rates/${seeded.rateId}`);
}

/** The stock of the article as the API reports it (ledger sums): per location and in total. */
async function stockOf(request: APIRequestContext, articleId: string) {
  const headers = await adminHeaders(request);
  const response = await request.get(`/api/articles/${articleId}`, { headers });
  expect(response.status()).toBe(200);
  return (await response.json()) as {
    stock: { total: number; locations: { location: { name: string }; quantity: number }[] };
  };
}

test.describe("Stock US5: transfer goods between locations", () => {
  test("a User moves 3 of 5 pieces from Keller to Regal, is refused for 7, reloads, finalizes and sees the stock", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    try {
      await signInAs(page, "/start/umlagern");
      await chooseSearchable(page.getByRole("combobox", { name: "Von" }), seeded.locationNames[0]!);
      await chooseSearchable(
        page.getByRole("combobox", { name: "Nach" }),
        seeded.locationNames[1]!,
      );
      const lookup = page.getByRole("textbox", {
        name: "Artikel suchen (EAN, Herstellerartikelnummer oder Name)",
      });
      await expect(lookup).toBeEnabled();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // A text search with one hit: the preview shows the stock at the source; choose the row with the keyboard.
      await lookup.focus();
      await page.keyboard.type(seeded.articleName);
      await page.keyboard.press("Enter");
      const preview = page.getByRole("dialog");
      await expect(preview.getByRole("gridcell", { name: "5", exact: true })).toBeVisible();
      await preview.getByRole("row", { name: new RegExp(seeded.articleName) }).press("Enter");

      // With a line listed, Von and Nach cannot change (change plan C12); removing the line unlocks them.
      const from = page.getByRole("combobox", { name: "Von" });
      const to = page.getByRole("combobox", { name: "Nach" });
      await expect(from).toBeDisabled();
      await expect(to).toBeDisabled();
      await expect(page.getByText(t("stock.header.locked"), { exact: true })).toHaveCount(2);
      await page.getByRole("button", { name: `${seeded.articleName} entfernen` }).click();
      await expect(from).toBeEnabled();
      await expect(to).toBeEnabled();
      await expect(page.getByText(t("stock.header.locked"), { exact: true })).toHaveCount(0);
      await lookup.focus();
      await page.keyboard.type(seeded.articleName);
      await page.keyboard.press("Enter");
      await preview.getByRole("row", { name: new RegExp(seeded.articleName) }).press("Enter");
      await expect(from).toBeDisabled();

      // Seven are refused at the field, the stock is named, and "Abschließen" stays disabled; three are fine.
      const count = page.getByRole("spinbutton", { name: `Menge ${seeded.articleName}` });
      const finalize = page.getByRole("button", { name: "Abschließen" });
      await count.fill("7");
      await count.press("Tab");
      await expect(page.getByText(`Nur 5 vorhanden.`)).toBeVisible();
      await expect(finalize).toBeDisabled();
      await count.fill("3");
      await count.press("Tab");
      await expect(finalize).toBeEnabled();
      await expect(page.getByText(t("stock.autosave.saved"), { exact: true })).toBeVisible();

      // Reload in the middle: the draft and its count are still there.
      await page.reload();
      await expect(
        page.getByRole("spinbutton", { name: `Menge ${seeded.articleName}` }),
      ).toHaveValue("3");

      // Finalize: the summary names the locations, the transfer is booked.
      await page.getByRole("button", { name: "Abschließen" }).click();
      const dialog = page.getByRole("alertdialog", { name: "Umlagerung abschließen?" });
      await expect(dialog).toContainText(
        `1 Artikel, insgesamt 3 Stück, von ${seeded.locationNames[0]} nach ${seeded.locationNames[1]}.`,
      );
      await dialog.getByRole("button", { name: "Abschließen" }).click();
      await expect(page.getByText(/wurde abgeschlossen\./)).toBeVisible();
      await expect(
        page.getByRole("heading", {
          level: 1,
          name: /^Umlagerung vom \d{2}\.\d{2}\.\d{4}, \d{2}:\d{2}/,
        }),
      ).toBeVisible();
      await expectNoAxeViolations(page);

      // Keller 2, Regal 3, the total unchanged at 5.
      const stock = await stockOf(request, seeded.articleId);
      expect(stock.stock.total).toBe(5);
      const byName = Object.fromEntries(
        stock.stock.locations.map((row) => [row.location.name, row.quantity]),
      );
      expect(byName[seeded.locationNames[0]!]).toBe(2);
      expect(byName[seeded.locationNames[1]!]).toBe(3);
      await expectNoHorizontalScroll(page);
    } finally {
      await cleanUp(request, seeded);
    }
  });
});
