import { freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { seedTaxRate } from "./seedTaxRate";

// Feature 005, US7 Independent Test (spec US7): a User sees the open count on the start tile, opens the movement list, finds
// a finalized delivery, reverts it with "Stornieren" (a "Storno" correction draft, shown as "Storno zu Lieferung vom …"),
// finalizes the revert, and the stock returns to 0; the original then reads "Storniert durch" and is marked "storniert" in the
// list. Movements have no number: they are named by type and creation time, rows are found by the seeded vendor. Runs against the E2E container (test-auth, research R15), once per project (phone 360x740, desktop 1280x800), with
// axe and the horizontal-overflow check. The persona comes from `?as=user`. Set-up and clean-up go through the API as Admin.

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
  categoryId: string;
  accountId: string;
  rateId: string;
  locationId: string;
  locationName: string;
  articleId: string;
  articleName: string;
  /** The finalized delivery of ten pieces into the location. */
  deliveryId: string;
  vendorName: string;
}

async function seed(request: APIRequestContext): Promise<Seed> {
  const headers = await adminHeaders(request);
  const rate = await seedTaxRate(request, headers);
  const account = await createAccount(
    request,
    headers,
    rate.id,
    `E2E Erlöse Storno ${tag} ${Math.random().toString(36).slice(2, 6)}`,
  );
  const vendorName = `Dekowelt Storno ${tag}`;
  const vendor = await create(request, headers, "/api/vendors", {
    name: vendorName,
    calculationFactor: 2.5,
  });
  const category = await create(request, headers, "/api/categories", {
    name: `Kerzen Storno ${tag}`,
    proceedsAccountId: account.id,
  });
  const locationName = `Regal Storno ${tag}`;
  const location = await create(request, headers, "/api/stock-locations", { name: locationName });
  const articleName = `Stumpenkerze Storno ${tag}`;
  const article = await create(request, headers, "/api/articles", {
    name: articleName,
    vendorId: vendor.id,
    categoryId: category.id,
    buyingPrice: 3.98,
    sellingPrice: 9.9,
    eans: [],
  });

  // Ten pieces into the location: a draft written through the API, then finalized.
  const movement = await create(request, headers, "/api/stock-movements", {
    type: "delivery",
    vendorId: vendor.id,
    locationIds: [location.id],
    lines: [],
  });
  const saved = await request.put(`/api/stock-movements/${movement.id}`, {
    headers: { ...headers, "If-Match": movement.etag ?? "" },
    data: {
      vendorId: vendor.id,
      locationIds: [location.id],
      lines: [
        {
          id: crypto.randomUUID(),
          articleId: article.id,
          counts: [{ locationId: location.id, quantity: 10 }],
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
    categoryId: category.id,
    accountId: account.id,
    rateId: rate.id,
    locationId: location.id,
    locationName,
    articleId: article.id,
    articleName,
    deliveryId: movement.id,
    vendorName,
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

/** The stock of the article at the location as the API reports it (ledger sums). */
async function stockAtLocation(
  request: APIRequestContext,
  articleId: string,
  locationName: string,
) {
  const headers = await adminHeaders(request);
  const response = await request.get(`/api/articles/${articleId}`, { headers });
  expect(response.status()).toBe(200);
  const body = (await response.json()) as {
    stock: { locations: { location: { name: string }; quantity: number }[] };
  };
  return body.stock.locations.find((row) => row.location.name === locationName)?.quantity ?? 0;
}

test.describe("Stock US7: review and revert movements", () => {
  test("the start tile counts the drafts, the list shows both sections, a delivery is reverted and the stock returns", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    try {
      // A draft that stays open, so the start tile has something to count.
      const headers = await adminHeaders(request);
      const draft = await create(request, headers, "/api/stock-movements", {
        type: "delivery",
        vendorId: seeded.vendorId,
        locationIds: [seeded.locationId],
        lines: [],
      });

      await signInAs(page, "/start");
      const tile = page.getByRole("main").getByRole("link", { name: /Lagerbewegungen/ });
      await expect(tile).toContainText(/\d+ offen/);
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // The list: the draft in "Offen", the delivery in "Abgeschlossen".
      await tile.click();
      await expect(page).toHaveURL(/\/start\/lagerbewegungen$/);
      await expect(page.getByRole("heading", { level: 1, name: "Lagerbewegungen" })).toBeVisible();
      // No status filter; the rows are found by the seeded vendor, never by a number (there is none).
      await expect(page.getByRole("combobox", { name: /^Status/ })).toHaveCount(0);
      const draftRow = page
        .getByRole("table", { name: /^Offen/ })
        .getByRole("row")
        .filter({ hasText: seeded.vendorName });
      const deliveryRow = page
        .getByRole("table", { name: "Abgeschlossen" })
        .getByRole("row")
        .filter({ hasText: seeded.vendorName });
      const dateLink = deliveryRow.getByRole("link", { name: /^\d{2}\.\d{2}\.\d{4} \d{2}:\d{2}$/ });
      await expect(dateLink).toBeVisible();
      // Row actions: a pencil for the draft, an eye for the finalized delivery, named by type and creation time.
      await expect(
        draftRow.getByRole("link", { name: /^Lieferung vom .+ bearbeiten$/ }),
      ).toBeVisible();
      await expect(
        deliveryRow.getByRole("link", { name: /^Lieferung vom .+ ansehen$/ }),
      ).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);
      await dateLink.click();

      // The finalized delivery: title by type and creation time with the badge, the data block, read-only lines and Stornieren.
      const heading = page.getByRole("heading", {
        level: 1,
        name: /^Lieferung vom \d{2}\.\d{2}\.\d{4}, \d{2}:\d{2}/,
      });
      await expect(heading).toBeVisible();
      await expect(heading).toContainText("Abgeschlossen");
      const title = /^(Lieferung vom \d{2}\.\d{2}\.\d{4}, \d{2}:\d{2})/.exec(
        (await heading.innerText()).replace(/\s+/g, " "),
      )![1]!;
      await page.getByRole("button", { name: "Stornieren" }).click();
      const confirm = page.getByRole("alertdialog", { name: "Lagerbewegung stornieren?" });
      await confirm.getByRole("button", { name: "Storno vorbereiten" }).click();

      // The revert draft: the title names the original, the reason is the fixed "Storno".
      await expect(
        page.getByRole("heading", {
          level: 1,
          name: new RegExp(`^Storno zu ${title}`),
        }),
      ).toBeVisible();
      await expect(page.getByRole("heading", { level: 1 })).toContainText("Offen");
      await expect(page.getByText("Storno", { exact: true }).first()).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // Finalize the revert: the stock at the location goes back to 0.
      await page.getByRole("button", { name: "Abschließen" }).click();
      await page
        .getByRole("alertdialog", { name: "Korrektur abschließen?" })
        .getByRole("button", { name: "Abschließen" })
        .click();
      await expect(page.getByText(/wurde abgeschlossen\.$/)).toBeVisible();
      expect(await stockAtLocation(request, seeded.articleId, seeded.locationName)).toBe(0);

      // The original now shows where it was reverted to, and no second revert is offered.
      await signInAs(page, `/start/lagerbewegungen/${seeded.deliveryId}`);
      await expect(page.getByText("Storniert durch")).toBeVisible();
      await expect(page.getByRole("heading", { level: 1 })).toContainText("Storniert");
      await expect(page.getByRole("button", { name: "Stornieren" })).toHaveCount(0);
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // The list marks it.
      await signInAs(page, "/start/lagerbewegungen");
      const revertedRow = page
        .getByRole("table", { name: "Abgeschlossen" })
        .getByRole("row")
        .filter({ hasText: seeded.vendorName });
      await expect(revertedRow.getByText("storniert")).toBeVisible();

      await remove(request, headers, `/api/stock-movements/${draft.id}`);
    } finally {
      await cleanUp(request, seeded);
    }
  });
});
