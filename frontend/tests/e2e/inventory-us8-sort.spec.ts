import { createTaxRate, freeAccountNumber } from "./support/accounts";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

// Feature 008: sorting of the evaluation ("Auswertung") of an Inventur run. A run of the day before yesterday for a fresh
// location counts three articles ("Zebra", "Ärmel", "Anker") with different quantities; there is no stock, so the
// difference equals the count. The sort buttons beside the filters are used like a person would. Runs against the E2E
// container with the test-auth adapter, once per project (phone 360x740, desktop 1280x800). Everything is seeded through
// the API with a per-test suffix; a run with entries cannot be deleted, so it stays behind like in the other inventory specs.

const newSuffix = () => `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;

function isoDaysAgo(days: number): string {
  const date = new Date();
  date.setDate(date.getDate() - days);
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

function randomEan(): string {
  let body = "400";
  for (let i = 0; i < 9; i++) body += Math.floor(Math.random() * 10);
  const sum = [...body].reduce(
    (total, digit, index) => total + Number(digit) * (index % 2 ? 3 : 1),
    0,
  );
  return `${body}${(10 - (sum % 10)) % 10}`;
}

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

/** A run with three counted articles: Zebra 3, Ärmel 1, Anker 5 (names end with the suffix). */
async function seed(request: APIRequestContext, suffix: string) {
  const headers = await adminHeaders(request);
  const rate = await createTaxRate(request, headers);
  let account: { id: string } | undefined;
  for (let attempt = 0; attempt < 30 && !account; attempt++) {
    const accountNumber = await freeAccountNumber(request, headers);
    const response = await request.post("/api/proceeds-accounts", {
      headers,
      data: {
        accountNumber,
        name: `E2E Erlöse Sort ${accountNumber}-${suffix}`,
        taxRateId: rate.id,
      },
    });
    if (response.status() === 201) account = (await response.json()) as { id: string };
    else expect(response.status(), "/api/proceeds-accounts").toBe(409);
  }
  if (!account) throw new Error("no free account number");
  const vendor = await create(request, headers, "/api/vendors", {
    name: `E2E Lieferant Sortierung ${suffix}`,
    calculationFactor: 2.5,
  });
  const category = await create(request, headers, "/api/categories", {
    name: `E2E Kategorie Sortierung ${suffix}`,
    proceedsAccountId: account.id,
  });
  const location = await create(request, headers, "/api/stock-locations", {
    name: `E2E Laden Sortierung ${suffix}`,
  });
  const run = await create(request, headers, "/api/inventory-runs", {
    locationId: location.id,
    inventoryDate: isoDaysAgo(2),
  });
  for (const [name, quantity] of [
    ["Zebra", 3],
    ["Ärmel", 1],
    ["Anker", 5],
  ] as const) {
    const article = await create(request, headers, "/api/articles", {
      name: `${name} ${suffix}`,
      vendorId: vendor.id,
      categoryId: category.id,
      buyingPrice: 4.2,
      sellingPrice: 10,
      eans: [randomEan()],
      generateCustomEan: false,
    });
    await create(request, headers, `/api/inventory-runs/${run.id}/entries`, {
      id: crypto.randomUUID(),
      articleId: article.id,
      quantity,
      valuation: 4.2,
    });
  }
  return run.id;
}

/** The names of the table rows in order (the rows hold the article names of this test only). */
async function order(page: Page, suffix: string) {
  const rows = await page.locator("table tbody tr").allTextContents();
  return rows
    .map((text) => new RegExp(`(Zebra|Ärmel|Anker) ${suffix}`).exec(text)?.[1])
    .filter((name): name is string => name !== undefined);
}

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

test.describe("Inventory: sorting the evaluation (feature 008)", () => {
  test("sorts by article and difference, keeps the sort with the view and after a reload", async ({
    page,
    request,
  }) => {
    const suffix = newSuffix();
    const runId = await seed(request, suffix);

    await page.goto(`/inventur/${runId}/auswertung?as=user`);
    await expect(page.getByText(`Anker ${suffix}`)).toBeVisible();
    // Default order: vendor (all the same), then article name ignoring capitalisation.
    expect(await order(page, suffix)).toEqual(["Anker", "Zebra", "Ärmel"]);
    await openFilters(page);

    // Article: German rules, "Ärmel" stands between "Anker" and "Zebra".
    await sortButton(page, "Artikel").click();
    await expect(page).toHaveURL(/sort=article/);
    await expect.poll(() => order(page, suffix)).toEqual(["Anker", "Ärmel", "Zebra"]);
    await sortButton(page, "Artikel").click();
    await expect(page).toHaveURL(/dir=desc/);
    await expect.poll(() => order(page, suffix)).toEqual(["Zebra", "Ärmel", "Anker"]);

    // Difference ascending: the smallest count first (there is no stock, so the difference is the count).
    await sortButton(page, "Differenz").click();
    await expect(page).toHaveURL(/sort=difference/);
    await expect(page).not.toHaveURL(/sort=article/);
    await expect.poll(() => order(page, suffix)).toEqual(["Ärmel", "Zebra", "Anker"]);

    // The view keeps the sort.
    await page.getByRole("radio", { name: "Nur Differenzen anzeigen" }).click();
    await expect(page).toHaveURL(/view=differences/);
    await expect(page).toHaveURL(/sort=difference/);
    await expect.poll(() => order(page, suffix)).toEqual(["Ärmel", "Zebra", "Anker"]);

    // A reload keeps it too; a third activation switches the sort off (back to vendor, article name).
    await page.reload();
    await expect.poll(() => order(page, suffix)).toEqual(["Ärmel", "Zebra", "Anker"]);
    await openFilters(page);
    await sortButton(page, "Differenz").click();
    await sortButton(page, "Differenz").click();
    await expect(page).not.toHaveURL(/sort=/);
    await expect.poll(() => order(page, suffix)).toEqual(["Anker", "Zebra", "Ärmel"]);
  });
});
