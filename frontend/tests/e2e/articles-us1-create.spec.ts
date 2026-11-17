import { freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";
import { seedTaxRate } from "./seedTaxRate";

// US1 of feature 004: create an article with a suggested selling price and open its details.
// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// The database persists across tests: the vendor, the category and the tax rate and account behind
// it are seeded through the API with random names, and everything is deleted again at the end.

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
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

/** Picks an option by its text once the options have been loaded into the select. */
async function choose(select: Locator, label: string) {
  await chooseSearchable(select, label);
}

const random = () => Math.random().toString(36).slice(2, 7);

// Set-up and clean-up only, as Admin, through the API.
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

/** Deletes a resource if it still exists; reads its current ETag first (If-Match). */
async function remove(request: APIRequestContext, headers: Record<string, string>, path: string) {
  const current = await request.get(path, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(path, { headers: { ...headers, "If-Match": etag } });
}

interface Seed {
  vendorId: string;
  vendorName: string;
  /** The display name of the leaf, "{parent} | Kerzen". */
  categoryName: string;
  parentId: string;
  leafId: string;
  accountId: string;
  rateId: string;
}

async function seed(request: APIRequestContext, tag: string): Promise<Seed> {
  const headers = await adminHeaders(request);
  const rate = await seedTaxRate(request, headers);
  // The 1000 account numbers are shared with parallel tests and earlier runs: retry on a clash.
  let accountNumber = 0;
  let accountName = "";
  let account: { id: string } | undefined;
  for (let attempt = 0; attempt < 30 && !account; attempt++) {
    accountNumber = await freeAccountNumber(request, headers);
    accountName = `E2E Erlöse Artikel ${accountNumber}-${tag}`;
    const response = await request.post("/api/proceeds-accounts", {
      headers,
      data: { accountNumber, name: accountName, taxRateId: rate.id },
    });
    if (response.status() === 201) account = (await response.json()) as { id: string };
    else expect(response.status(), "/api/proceeds-accounts").toBe(409);
  }
  if (!account) throw new Error("no free account number");
  const vendor = await create(request, headers, "/api/vendors", {
    name: `Dekowelt ${tag}`,
    calculationFactor: 2.5,
  });
  const parentName = `Weihnachten ${tag}`;
  const parent = await create(request, headers, "/api/categories", {
    name: parentName,
    proceedsAccountId: account.id,
  });
  const leaf = await create(request, headers, "/api/categories", {
    name: "Kerzen",
    proceedsAccountId: account.id,
    parentId: parent.id,
  });
  return {
    vendorId: vendor.id,
    vendorName: `Dekowelt ${tag}`,
    categoryName: `${parentName} | Kerzen`,
    parentId: parent.id,
    leafId: leaf.id,
    accountId: account.id,
    rateId: rate.id,
  };
}

/** Deletes everything the seed and the test created, articles first (a vendor with articles stays). */
async function cleanUp(request: APIRequestContext, seeded: Seed) {
  const headers = await adminHeaders(request);
  const articles = (await (
    await request.get(`/api/articles?vendorId=${seeded.vendorId}&status=all`, { headers })
  ).json()) as { items: { id: string }[] };
  for (const article of articles.items) {
    await remove(request, headers, `/api/articles/${article.id}`);
  }
  await remove(request, headers, `/api/categories/${seeded.leafId}`);
  await remove(request, headers, `/api/categories/${seeded.parentId}`);
  await remove(request, headers, `/api/vendors/${seeded.vendorId}`);
  await remove(request, headers, `/api/proceeds-accounts/${seeded.accountId}`);
  await remove(request, headers, `/api/tax-rates/${seeded.rateId}`);
}

async function articleIdOf(request: APIRequestContext, vendorId: string): Promise<string> {
  const headers = await adminHeaders(request);
  const page = (await (
    await request.get(`/api/articles?vendorId=${vendorId}`, { headers })
  ).json()) as { items: { id: string; name: string }[] };
  const article = page.items.find((item) => item.name === "Stumpenkerze rot");
  expect(article, "the created article").toBeTruthy();
  return article!.id;
}

test.describe("Articles US1: create with a suggested selling price", () => {
  test("a User creates Stumpenkerze rot, the selling price follows the suggestion, the details open", async ({
    page,
    request,
  }) => {
    const tag = random();
    const seeded = await seed(request, tag);
    try {
      await signInAs(page, "user", "/artikelverwaltung/artikel/neu");
      await expect(
        page.getByRole("heading", { level: 1, name: t("articles.new.title") }),
      ).toBeVisible();
      await expect(page).toHaveTitle(/Neuer Artikel – KILIAN/);
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      const vendor = page.getByRole("combobox", { name: t("articles.form.vendor") });
      const category = page.getByRole("combobox", { name: t("articles.form.category") });
      const name = page.getByRole("textbox", { name: t("articles.form.name") });
      const buying = page.getByRole("textbox", { name: t("articles.form.buyingPrice") });
      const manufacturer = page.getByRole("textbox", {
        name: t("articles.form.manufacturerNumber"),
      });
      const selling = page.getByRole("textbox", { name: t("articles.form.sellingPrice") });

      // The price fields wait for a vendor.
      await expect(buying).toBeDisabled();
      await expect(selling).toBeDisabled();
      await choose(vendor, seeded.vendorName);
      await choose(category, seeded.categoryName);
      await expect(buying).toBeEnabled();

      await name.fill("Stumpenkerze rot");
      await manufacturer.fill(` HK-${tag} `);
      await buying.fill("3,98");
      // 3,98 × 2,50 = 9,95, rounded up to 10,00.
      await expect(selling).toHaveValue("10,00");
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      await page.getByRole("button", { name: t("articles.form.save") }).click();
      await expect(page.getByRole("status")).toContainText(
        t("articles.created", { name: "Stumpenkerze rot" }),
      );
      await expect(name).toBeFocused();
      await expect(name).toHaveValue("");
      await expect(manufacturer).toHaveValue("");
      await expect(buying).toHaveValue("");
      await expect(selling).toHaveValue("");
      await expect(vendor).toContainText(seeded.vendorName);
      await expect(category).toContainText(seeded.categoryName);
      await expectNoAxeViolations(page);

      // The details page, opened by its address.
      const id = await articleIdOf(request, seeded.vendorId);
      await signInAs(page, "user", `/artikelverwaltung/artikel/${id}`);
      await expect(page.getByRole("heading", { level: 1, name: "Stumpenkerze rot" })).toBeVisible();
      await expect(page.getByRole("definition").filter({ hasText: /^3,98\s€$/ })).toBeVisible();
      await expect(page.getByRole("definition").filter({ hasText: /^10,00\s€$/ })).toBeVisible();
      await expect(page.getByRole("definition").filter({ hasText: `HK-${tag}` })).toBeVisible();
      await expect(
        page.getByRole("term").filter({ hasText: t("articles.details.manufacturerNumber") }),
      ).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // The same manufacturer number at the same vendor is refused at the field, with a link to the holder.
      await signInAs(page, "user", "/artikelverwaltung/artikel/neu");
      await choose(
        page.getByRole("combobox", { name: t("articles.form.vendor") }),
        seeded.vendorName,
      );
      await choose(
        page.getByRole("combobox", { name: t("articles.form.category") }),
        seeded.categoryName,
      );
      await page.getByRole("textbox", { name: t("articles.form.name") }).fill("Stumpenkerze blau");
      await page
        .getByRole("textbox", { name: t("articles.form.manufacturerNumber") })
        .fill(`hk-${tag}`);
      await page.getByRole("textbox", { name: t("articles.form.buyingPrice") }).fill("3,98");
      await page.getByRole("button", { name: t("articles.form.save") }).click();
      const refusal = page.getByText(/Die Herstellerartikelnummer ist beim Artikel/);
      await expect(refusal).toContainText("„Stumpenkerze rot“ bereits vergeben.");
      await expect(refusal.getByRole("link", { name: "Stumpenkerze rot" })).toHaveAttribute(
        "href",
        `/artikelverwaltung/artikel/${id}`,
      );
      await expectNoAxeViolations(page);
    } finally {
      await cleanUp(request, seeded);
    }
  });
});
