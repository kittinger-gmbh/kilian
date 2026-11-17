import { freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";
import { seedTaxRate } from "./seedTaxRate";

// Feature 005, US4 Independent Test: the stock of an article shows on its details page per location and in total, the
// article list carries the column "Bestand" and the quick filter, and the advanced search filters by stock and location
// (spec US4, ui-routes "Articles (changed)"); the collapsible section "Lagerbewegungen" of the details page lists the movements of the
// article, and an article with stock cannot be deactivated (change plan C8, C10).
// Runs against the E2E container with the test-auth adapter (research R15), once per project (phone 360x740, desktop
// 1280x800). The persona comes from `?as=user|admin`. Every name carries a per-run suffix; the seed is removed again at the end.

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

/** On a phone the quick filters sit behind the "Filter" disclosure; opens it when it is closed. */
async function openFilters(page: Page) {
  const toggle = page.getByRole("button", { name: /^Filter( \(\d+\))?$/ });
  if ((await toggle.count()) > 0 && (await toggle.getAttribute("aria-expanded")) === "false") {
    await toggle.click();
  }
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
  locationIds: string[];
  locationNames: string[];
  articleName: string;
  articleId: string;
  movementIds: string[];
}

/** A vendor, two locations and one article; then a finalized delivery of 2,5 at the first location (no UI needed). */
async function seed(request: APIRequestContext): Promise<Seed> {
  const headers = await adminHeaders(request);
  const rate = await seedTaxRate(request, headers);
  const account = await createAccount(
    request,
    headers,
    rate.id,
    `E2E Erlöse Bestand ${tag} ${Math.random().toString(36).slice(2, 6)}`,
  );
  // Vendors, locations and articles with finalized movements cannot be deleted, so every seed gets its own names.
  const run = Math.random().toString(36).slice(2, 6);
  const vendorName = `Dekowelt Bestand ${tag} ${run}`;
  const vendor = await create(request, headers, "/api/vendors", {
    name: vendorName,
    calculationFactor: 2.5,
  });
  const category = await create(request, headers, "/api/categories", {
    name: `Kerzen Bestand ${tag} ${run}`,
    proceedsAccountId: account.id,
  });
  const locationNames = [`Regal ${tag} ${run}`, `Keller ${tag} ${run}`];
  const locationIds: string[] = [];
  for (const name of locationNames) {
    locationIds.push((await create(request, headers, "/api/stock-locations", { name })).id);
  }
  const articleName = `Stumpenkerze Bestand ${tag} ${run}`;
  const article = await create(request, headers, "/api/articles", {
    name: articleName,
    vendorId: vendor.id,
    categoryId: category.id,
    buyingPrice: 3.98,
    sellingPrice: 9.9,
    eans: [],
  });

  // A delivery of 2,5 into the first location, written through the draft API and finalized.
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
          counts: [{ locationId: locationIds[0], quantity: 2.5 }],
        },
      ],
    },
  });
  expect(saved.status()).toBe(200);
  const etag = saved.headers()["etag"] ?? "";
  const finalized = await request.post(`/api/stock-movements/${movement.id}/finalize`, {
    headers: { ...headers, "If-Match": etag },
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
    articleName,
    articleId: article.id,
    movementIds: [movement.id],
  };
}

test.describe("Stock US4: stock on articles", () => {
  test("the stock shows on the article, in the list and in the search, and the filters work", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    // Details: the stock per location and the total.
    await signInAs(page, `/artikelverwaltung/artikel/${seeded.articleId}`);
    const section = page.getByRole("region", { name: t("articles.details.stock") });
    await expect(section.getByRole("table")).toContainText(seeded.locationNames[0] ?? "");
    await expect(section.getByRole("table")).toContainText("2,5");
    await expect(section.getByText(t("articles.details.stock.total"))).toBeVisible();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // The list: the column and the quick filter "Mit Bestand" / "Ohne Bestand".
    await signInAs(page, `/artikelverwaltung/artikel?q=${encodeURIComponent(seeded.articleName)}`);
    await expect(page.getByRole("link", { name: seeded.articleName, exact: true })).toBeVisible();
    await expect(page.getByRole("table")).toContainText("2,5");
    await openFilters(page);
    await chooseSearchable(
      page.getByRole("combobox", { name: t("articles.filter.stock") }),
      t("articles.filter.stock.noStock"),
    );
    await expect(page).toHaveURL(/stock=noStock/);
    await expect(page.getByRole("link", { name: seeded.articleName, exact: true })).toHaveCount(0);
    await expectNoHorizontalScroll(page);

    // The advanced search: stock "Mit Bestand" at the first location shows the figure per location.
    await signInAs(page, "/artikelverwaltung/suche");
    await page.getByRole("radio", { name: t("articles.filter.stock.inStock") }).check();
    await chooseSearchable(
      page.getByRole("combobox", { name: t("articles.search.location") }),
      seeded.locationNames[0] ?? "",
    );
    await page.getByRole("button", { name: t("articles.search.submit") }).click();
    const result = page.getByRole("table", { name: t("articles.search.caption") });
    await expect(result).toContainText(
      `${t("articles.column.stockAt", { location: seeded.locationNames[0] ?? "" })}`,
    );
    await expect(result.getByRole("link", { name: seeded.articleName, exact: true })).toBeVisible();
    await expectNoAxeViolations(page);
  });

  test("the movements of the article are listed on its details page and an article with stock cannot be deactivated", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    await signInAs(page, `/artikelverwaltung/artikel/${seeded.articleId}`);

    // The section is collapsed on opening and loads its rows on the first expansion.
    const toggle = page.getByRole("button", { name: t("stock.movements.title") });
    await expect(toggle).toHaveAttribute("aria-expanded", "false");
    await toggle.click();
    await expect(toggle).toHaveAttribute("aria-expanded", "true");
    const region = page.getByRole("region", { name: t("stock.movements.title") });
    await expect(region.getByText(t("stock.type.delivery"), { exact: true })).toBeVisible();
    await expect(region.getByText("+2,5", { exact: true })).toBeVisible();
    await expect(region.getByText(seeded.locationNames[0] ?? "", { exact: true })).toBeVisible();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // The history is collapsed too.
    await expect(page.getByRole("button", { name: t("common.history.title") })).toHaveAttribute(
      "aria-expanded",
      "false",
    );

    // Deactivating is refused while the article has stock; the article stays active.
    await page.getByRole("button", { name: `${seeded.articleName} deaktivieren` }).click();
    await page
      .getByRole("alertdialog", { name: "Artikel deaktivieren?" })
      .getByRole("button", { name: "Deaktivieren", exact: true })
      .click();
    await expect(
      page.getByText(t("articles.hasStock", { name: seeded.articleName, count: "2,5" })),
    ).toBeVisible();
    await expect(page.getByRole("alertdialog")).toHaveCount(0);
    await expect(
      page.getByRole("button", { name: `${seeded.articleName} deaktivieren` }),
    ).toBeVisible();
    await expectNoAxeViolations(page);

    // The row links to the movement.
    await region.getByRole("link", { name: /^Lieferung vom .* ansehen$/ }).click();
    await expect(page).toHaveURL(new RegExp(`/start/lagerbewegungen/${seeded.movementIds[0]}$`));
  });
});
