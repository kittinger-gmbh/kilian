import { freeAccountNumber } from "./support/accounts";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { seedTaxRate } from "./seedTaxRate";

// Feature 008: sorting of the article list. 60 articles with different selling prices are seeded through the API; the
// sort buttons beside the filters are used like a person would. Runs against the container in environment E2E with the
// test-auth adapter, once per project (phone 360x740, desktop 1280x800). Every name carries a random tag and the list is
// narrowed to it with `q`, because the database persists across tests.

const ROUTE = "/artikelverwaltung/artikel";
const COUNT = 60;

const random = () => Math.random().toString(36).slice(2, 7);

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

/** The price of article `index`: unique within 1..60, in a different order than the names. */
const priceOf = (index: number) => ((index * 7) % 61) + 0.5;
const nameOf = (tag: string, index: number) => `Kerze ${tag} ${String(index).padStart(3, "0")}`;

async function seed(request: APIRequestContext, tag: string) {
  const headers = await adminHeaders(request);
  const rate = await seedTaxRate(request, headers);
  let account: { id: string } | undefined;
  for (let attempt = 0; attempt < 30 && !account; attempt++) {
    const accountNumber = await freeAccountNumber(request, headers);
    const response = await request.post("/api/proceeds-accounts", {
      headers,
      data: { accountNumber, name: `E2E Erlöse Sort ${accountNumber}-${tag}`, taxRateId: rate.id },
    });
    if (response.status() === 201) account = (await response.json()) as { id: string };
    else expect(response.status(), "/api/proceeds-accounts").toBe(409);
  }
  if (!account) throw new Error("no free account number");
  const vendor = await create(request, headers, "/api/vendors", {
    name: `Dekowelt ${tag}`,
    calculationFactor: 2.5,
  });
  const parent = await create(request, headers, "/api/categories", {
    name: `Weihnachten ${tag}`,
    proceedsAccountId: account.id,
  });
  const leaf = await create(request, headers, "/api/categories", {
    name: "Kerzen",
    proceedsAccountId: account.id,
    parentId: parent.id,
  });
  for (let index = 1; index <= COUNT; index++) {
    await create(request, headers, "/api/articles", {
      name: nameOf(tag, index),
      vendorId: vendor.id,
      categoryId: leaf.id,
      buyingPrice: 2.5,
      sellingPrice: priceOf(index),
      eans: [],
      generateCustomEan: false,
    });
  }
}

/** One name link per article, in the table (desktop) and in the cards (phone) alike. */
const rows = (page: Page, tag: string) =>
  page.getByRole("link", { name: new RegExp(`^Kerze ${tag} \\d{3}$`) });

/** On a phone the filters sit behind the "Filter" disclosure; opens it when it is closed. */
async function openFilters(page: Page) {
  const toggle = page.getByRole("button", { name: /^Filter( \(\d+\))?$/ });
  if ((await toggle.count()) > 0 && (await toggle.getAttribute("aria-expanded")) === "false") {
    await toggle.click();
  }
}

const sortButton = (page: Page, column: string) =>
  page.getByRole("button", {
    name: new RegExp(
      `^(Nach ${column} (auf|ab)steigend sortieren|Sortierung nach ${column} aufheben)$`,
    ),
  });

test.describe("Articles: sorting the list (feature 008)", () => {
  test("a User sorts by price across pages, replaces the sort, and a reload keeps it", async ({
    page,
    request,
  }) => {
    const tag = random();
    await seed(request, tag);
    const indexes = Array.from({ length: COUNT }, (_, i) => i + 1);
    const byPrice = [...indexes].sort((a, b) => priceOf(a) - priceOf(b));

    await page.goto(`${ROUTE}?as=user&q=${tag}`);
    await expect(rows(page, tag).first()).toBeVisible();
    await expect(rows(page, tag).first()).toHaveText(nameOf(tag, 1));
    await openFilters(page);

    // Ascending: the cheapest of all 60 articles comes first, not just of the visible page.
    await sortButton(page, "VK brutto").click();
    await expect(rows(page, tag).first()).toHaveText(nameOf(tag, byPrice[0]!));
    await expect(page).toHaveURL(/sort=sellingPrice/);
    await expect(page).toHaveURL(/dir=asc/);

    // Descending.
    await sortButton(page, "VK brutto").click();
    await expect(rows(page, tag).first()).toHaveText(nameOf(tag, byPrice[COUNT - 1]!));
    await expect(page).toHaveURL(/dir=desc/);

    // The reload keeps the sort and the page.
    await page
      .getByRole("navigation", { name: t("pagination.label") })
      .getByRole("button", { name: t("pagination.next") })
      .click();
    await expect(page).toHaveURL(/page=2/);
    await page.reload();
    await expect(rows(page, tag).first()).toHaveText(nameOf(tag, byPrice[COUNT - 1 - 50]!));
    await expect(page).toHaveURL(/sort=sellingPrice/);

    // Another column replaces the sort and starts on page 1.
    await openFilters(page);
    await sortButton(page, "Lieferant").click();
    await expect(page).toHaveURL(/sort=vendor/);
    await expect(page).not.toHaveURL(/sort=sellingPrice/);
    await expect(page).not.toHaveURL(/page=2/);

    // Off again: the name order and an address without sort.
    await sortButton(page, "Lieferant").click();
    await sortButton(page, "Lieferant").click();
    await expect(page).not.toHaveURL(/sort=/);
    await expect(rows(page, tag).first()).toHaveText(nameOf(tag, 1));
  });
});
