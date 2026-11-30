import { freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";
import { formatAccountLabel } from "../../src/sections/admin/proceedsAccounts/accountNumber";
import { seedTaxRate } from "./seedTaxRate";

// US6 of feature 004: the "Aktive Artikel" columns of vendors and categories (parents show the sum),
// and the refusals of vendor delete, category delete and adding a subcategory beneath a leaf while
// articles still reference it. Refusals count all articles, active or not.
// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// The database persists across tests: the vendor, the categories, the tax rate and account behind
// them are seeded through the API with random names, and everything is deleted again at the end.

const VENDORS = "/admin/lieferanten";
const CATEGORIES = "/admin/kategorien";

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
  /** The account as the category dialog lists it, "{number} – {name}". */
  accountLabel: string;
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
    accountLabel: formatAccountLabel(accountNumber, accountName),
    rateId: rate.id,
  };
}

/** An article of the vendor in the given category, created through the API by Admin. */
async function createArticle(
  request: APIRequestContext,
  headers: Record<string, string>,
  vendorId: string,
  categoryId: string,
  name: string,
): Promise<string> {
  const created = await create(request, headers, "/api/articles", {
    name,
    vendorId,
    categoryId,
    buyingPrice: 3.98,
    sellingPrice: 10,
    eans: [],
    generateCustomEan: false,
  });
  return created.id;
}

/** Deactivates an article with If-Match from its current ETag. */
async function deactivateArticle(
  request: APIRequestContext,
  headers: Record<string, string>,
  id: string,
) {
  const current = await request.get(`/api/articles/${id}`, { headers });
  const response = await request.put(`/api/articles/${id}/active`, {
    headers: { ...headers, "If-Match": current.headers()["etag"] ?? "" },
    data: { isActive: false },
  });
  expect(response.status(), "deactivate the article").toBe(200);
}

/** Deletes the articles of the vendor (the vendor and the categories cannot go while they exist). */
async function deleteArticles(request: APIRequestContext, vendorId: string) {
  const headers = await adminHeaders(request);
  const articles = (await (
    await request.get(`/api/articles?vendorId=${vendorId}&status=all`, { headers })
  ).json()) as { items: { id: string }[] };
  for (const article of articles.items) {
    await remove(request, headers, `/api/articles/${article.id}`);
  }
}

/** Deletes everything the seed and the test created, articles first. */
async function cleanUp(request: APIRequestContext, seeded: Seed) {
  const headers = await adminHeaders(request);
  await deleteArticles(request, seeded.vendorId);
  await remove(request, headers, `/api/categories/${seeded.leafId}`);
  await remove(request, headers, `/api/categories/${seeded.parentId}`);
  await remove(request, headers, `/api/vendors/${seeded.vendorId}`);
  await remove(request, headers, `/api/proceeds-accounts/${seeded.accountId}`);
  await remove(request, headers, `/api/tax-rates/${seeded.rateId}`);
}

test.describe("Articles US6: active article counts and refusals while articles exist", () => {
  test("counts follow the articles (parents sum); delete and add-subcategory are refused with the count", async ({
    page,
    request,
  }) => {
    const tag = random();
    const seeded = await seed(request, tag);
    const headers = await adminHeaders(request);
    // A top-level leaf of its own, so that a subcategory can be added beneath it.
    const soloName = `Solo ${tag}`;
    const solo = await create(request, headers, "/api/categories", {
      name: soloName,
      proceedsAccountId: seeded.accountId,
    });
    try {
      // The leaf gets three articles, one of them deactivated; the solo leaf gets one.
      const first = await createArticle(
        request,
        headers,
        seeded.vendorId,
        seeded.leafId,
        "Stumpenkerze rot",
      );
      await createArticle(request, headers, seeded.vendorId, seeded.leafId, "Stumpenkerze blau");
      const third = await createArticle(
        request,
        headers,
        seeded.vendorId,
        seeded.leafId,
        "Stumpenkerze grün",
      );
      await deactivateArticle(request, headers, third);
      await createArticle(request, headers, seeded.vendorId, solo.id, "Solo Artikel");

      // Vendors: three active articles (the deactivated one is not counted).
      await signInAs(page, "admin", VENDORS);
      const vendorRow = page.getByRole("row", { name: new RegExp(seeded.vendorName) });
      // The phone shows the rows as cards and hides the header row visually.
      const header = page.getByRole("columnheader", { name: t("vendors.column.activeArticles") });
      if ((page.viewportSize()?.width ?? 0) < 768) await expect(header).toBeAttached();
      else await expect(header).toBeVisible();
      await expect(vendorRow.getByRole("cell").nth(1)).toHaveText("3");
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // Categories: the leaf counts its active articles, the parent shows the sum of its leaves.
      await signInAs(page, "admin", CATEGORIES);
      const countOf = (id: string) => page.locator(`#category-row-${id}`).getByRole("cell").nth(1);
      await expect(countOf(seeded.leafId)).toHaveText("2");
      await expect(countOf(seeded.parentId)).toHaveText("2");
      await expect(countOf(solo.id)).toHaveText("1");
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // Deactivating an article lowers the counts.
      await deactivateArticle(request, headers, first);
      await page.reload();
      await expect(countOf(seeded.leafId)).toHaveText("1");
      await expect(countOf(seeded.parentId)).toHaveText("1");

      // Deleting the leaf is refused; all three articles count, the deactivated one too.
      await page
        .getByRole("button", {
          name: t("categories.action.delete.label", { name: seeded.categoryName }),
        })
        .click();
      const confirm = page.getByRole("alertdialog", { name: t("categories.delete.title") });
      await confirm.getByRole("button", { name: t("categories.delete.confirm") }).click();
      await expect(page.getByRole("alert")).toContainText(
        t("categories.hasArticles.delete", { name: seeded.categoryName, count: 3 }),
      );
      await expect(countOf(seeded.leafId)).toBeVisible();
      await expectNoAxeViolations(page);

      // Adding a subcategory beneath the solo leaf (one article) is refused; the dialog closes.
      await page
        .getByRole("button", { name: t("categories.action.addSub.label", { name: soloName }) })
        .click();
      const form = page.getByRole("dialog", {
        name: t("categories.form.addSubTitle", { parent: soloName }),
      });
      await expect(form).toBeVisible();
      await choose(
        form.getByRole("combobox", { name: t("categories.form.account") }),
        seeded.accountLabel,
      );
      await form.getByRole("textbox", { name: t("categories.form.name") }).fill(`Unter ${tag}`);
      await form.getByRole("button", { name: t("categories.form.save") }).click();
      await expect(page.getByRole("alert")).toContainText(
        t("categories.hasArticles.addSub", { name: soloName, count: 1 }),
      );
      await expect(form).toBeHidden();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // Deleting the vendor is refused with all four of its articles; the vendor keeps its count.
      await signInAs(page, "admin", VENDORS);
      await page
        .getByRole("button", {
          name: t("vendors.action.delete.label", { name: seeded.vendorName }),
        })
        .click();
      const vendorConfirm = page.getByRole("alertdialog", { name: t("vendors.delete.title") });
      await vendorConfirm.getByRole("button", { name: t("vendors.delete.confirm") }).click();
      await expect(page.getByRole("alert")).toContainText(
        t("vendors.hasArticles", { name: seeded.vendorName, count: 4 }),
      );
      await expect(vendorRow.getByRole("cell").nth(1)).toHaveText("2");
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);
    } finally {
      await deleteArticles(request, seeded.vendorId);
      await remove(request, headers, `/api/categories/${solo.id}`);
      await cleanUp(request, seeded);
    }
  });
});
