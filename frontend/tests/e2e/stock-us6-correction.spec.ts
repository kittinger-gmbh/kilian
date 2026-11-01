import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";

// Feature 005, US6 Independent Test: with 10 pieces in "Regal", a User starts a correction, picks the Admin-created reason
// "Bruch" and the location, enters the new count 8 (the change shows −2), adds a second line for "Keller" with the change
// +3, finalizes, and the stock reads Regal 8, Keller 3 (spec US6). Runs against the E2E container (test-auth, research R15),
// once per project (phone 360x740, desktop 1280x800). The persona comes from `?as=user`. Set-up and clean-up go through the
// API as Admin.

const tag = `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;

async function signInAs(page: Page, path: string, persona = "user") {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

async function expectNoAxeViolations(page: Page) {
  // Wait for running animations (the status bar fades in) so axe never measures a half-transparent colour.
  await page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished)));
  const results = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"])
    .analyze();
  expect(results.violations).toEqual([]);
}

async function expectNoHorizontalScroll(page: Page) {
  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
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
    data: { accountNumber: 4000 + Math.floor(Math.random() * 1000), name, taxRateId },
  });
  for (
    let attempt = 1;
    (response.status() === 400 || response.status() === 409) && attempt < 20;
    attempt++
  ) {
    response = await request.post("/api/proceeds-accounts", {
      headers,
      data: { accountNumber: 4000 + Math.floor(Math.random() * 1000), name, taxRateId },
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
  reasonId: string;
  reasonName: string;
  /** Index 0 is "Regal" (10 pieces), index 1 is "Keller" (empty). */
  locationIds: string[];
  locationNames: string[];
  articleId: string;
  articleName: string;
}

async function seed(request: APIRequestContext): Promise<Seed> {
  const headers = await adminHeaders(request);
  const rate = await create(request, headers, "/api/tax-rates", {
    percentage: (100 + Math.floor(Math.random() * 9800)) / 100,
  });
  const account = await createAccount(
    request,
    headers,
    rate.id,
    `E2E Erlöse Korrektur ${tag} ${Math.random().toString(36).slice(2, 6)}`,
  );
  const vendorName = `Dekowelt Korrektur ${tag}`;
  const vendor = await create(request, headers, "/api/vendors", {
    name: vendorName,
    calculationFactor: 2.5,
  });
  const category = await create(request, headers, "/api/categories", {
    name: `Kerzen Korrektur ${tag}`,
    proceedsAccountId: account.id,
  });
  const reasonName = `Bruch ${tag}`;
  const reason = await create(request, headers, "/api/movement-reasons", { name: reasonName });
  const locationNames = [`Regal ${tag}`, `Keller ${tag}`];
  const locationIds: string[] = [];
  for (const name of locationNames) {
    locationIds.push((await create(request, headers, "/api/stock-locations", { name })).id);
  }
  const articleName = `Stumpenkerze Korrektur ${tag}`;
  const article = await create(request, headers, "/api/articles", {
    name: articleName,
    vendorId: vendor.id,
    categoryId: category.id,
    buyingPrice: 3.98,
    sellingPrice: 9.9,
    eans: [],
  });

  // Ten pieces into "Regal", written through the draft API and finalized.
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
          counts: [{ locationId: locationIds[0], quantity: 10 }],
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
    reasonId: reason.id,
    reasonName,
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
  await remove(request, headers, `/api/movement-reasons/${seeded.reasonId}`);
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

test.describe("Stock US6: correct stock", () => {
  test("a User corrects two locations with a reason, sees the changes, finalizes and the stock follows", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    try {
      await signInAs(page, "/start/korrektur");
      await page
        .getByRole("combobox", { name: "Grund" })
        .selectOption({ label: seeded.reasonName });
      await page
        .getByRole("combobox", { name: "Lagerort" })
        .selectOption({ label: seeded.locationNames[0]! });
      const lookup = page.getByRole("textbox", {
        name: "Artikel suchen (EAN, Artikelnummer oder Name)",
      });
      await expect(lookup).toBeEnabled();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // The first line: the article from the preview (the stock at Regal is shown), the new count 8.
      await lookup.focus();
      await page.keyboard.type(seeded.articleName);
      await page.keyboard.press("Enter");
      await page
        .getByRole("dialog")
        .getByRole("row", { name: new RegExp(seeded.articleName) })
        .press("Enter");
      const newCount = page.getByRole("spinbutton", {
        name: `Neuer Bestand ${seeded.articleName}`,
      });
      await newCount.fill("8");
      await newCount.press("Tab");
      await expect(
        page.getByRole("spinbutton", { name: `Änderung ${seeded.articleName}` }),
      ).toHaveValue("−2");
      await expect(page.getByText(t("stock.autosave.saved"), { exact: true })).toBeVisible();

      // The second line: the same article at Keller (a line per location), the change +3.
      await page
        .getByRole("combobox", { name: "Lagerort" })
        .selectOption({ label: seeded.locationNames[1]! });
      await lookup.focus();
      await page.keyboard.type(seeded.articleName);
      await page.keyboard.press("Enter");
      await page
        .getByRole("dialog")
        .getByRole("row", { name: new RegExp(seeded.articleName) })
        .press("Enter");
      const change = page
        .getByRole("spinbutton", { name: `Änderung ${seeded.articleName}` })
        .last();
      await change.fill("3");
      await change.press("Tab");
      await expect(page.getByText(t("stock.autosave.saved"), { exact: true })).toBeVisible();

      // Reload in the middle: both lines are still there.
      await page.reload();
      // One line per location: a table row on desktop, a card on phones; both carry one "Neuer Bestand" field each.
      await expect(
        page.getByRole("spinbutton", { name: `Neuer Bestand ${seeded.articleName}` }),
      ).toHaveCount(2);

      // Finalize: the summary names the lines and the reason.
      await page.getByRole("button", { name: "Abschließen" }).click();
      const dialog = page.getByRole("alertdialog", { name: "Korrektur abschließen?" });
      await expect(dialog).toContainText(`2 Zeilen, Grund „${seeded.reasonName}“.`);
      await dialog.getByRole("button", { name: "Abschließen" }).click();
      await expect(page.getByText(/wurde abgeschlossen\./)).toBeVisible();
      await expect(page.getByRole("heading", { level: 1, name: /Korrektur Nr\./ })).toBeVisible();
      await expectNoAxeViolations(page);

      // Regal 8, Keller 3, total 11.
      const stock = await stockOf(request, seeded.articleId);
      expect(stock.stock.total).toBe(11);
      const byName = Object.fromEntries(
        stock.stock.locations.map((row) => [row.location.name, row.quantity]),
      );
      expect(byName[seeded.locationNames[0]!]).toBe(8);
      expect(byName[seeded.locationNames[1]!]).toBe(3);
      await expectNoHorizontalScroll(page);
    } finally {
      await cleanUp(request, seeded);
    }
  });
});
