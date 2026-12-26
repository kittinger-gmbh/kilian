import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { freeClearingAccountNumbers } from "./freeMasterData";
import {
  clearingAccount,
  commissionArticle,
  commissionCategory,
  commissionCategoryId,
  posViewports,
} from "./posHelpers";
import { chooseSearchable } from "./searchableSelect";
import { seedTaxRate } from "./seedTaxRate";
import { adminHeaders, freeAccountNumber } from "./support/accounts";

// Feature 017, US1 (quickstart journey 1): an Admin creates a Verrechnungskonto and the subcategories of the built-in
// category, a User creates commission articles with and without a selling price. Runs at all three Kassa viewports.
// The database persists across tests and the built-in category is shared, so every name carries a tag, nothing is
// changed on "Kommissionsware" itself and what the tests create is deleted again at the end.

const random = () => Math.random().toString(36).slice(2, 7);

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

async function expectAccessible(page: Page) {
  // Wait for running animations (the status bar fades in) so axe never measures a half-transparent colour.
  await page.evaluate(async () => {
    while (document.getAnimations().length > 0) {
      await Promise.allSettled(document.getAnimations().map((a) => a.finished));
    }
  });
  const results = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"])
    .analyze();
  expect(results.violations).toEqual([]);
  const overflow = await page.evaluate(() =>
    Math.max(
      ...[document.documentElement, document.querySelector("main")].map((el) =>
        el ? el.scrollWidth - el.clientWidth : 0,
      ),
    ),
  );
  expect(overflow).toBeLessThanOrEqual(0);
}

async function create(
  request: APIRequestContext,
  headers: Record<string, string>,
  path: string,
  data: unknown,
): Promise<string> {
  const response = await request.post(path, { headers, data });
  expect(response.status(), path).toBe(201);
  return ((await response.json()) as { id: string }).id;
}

/** Deletes a resource if it still exists; reads its current ETag first (If-Match). */
async function remove(request: APIRequestContext, headers: Record<string, string>, path: string) {
  const current = await request.get(path, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(path, { headers: { ...headers, "If-Match": etag } });
}

/**
 * Deletes with the ETag read right before. The built-in category is shared: every subcategory that another test adds or
 * deletes changes its ETag, so a stale one (412) is read again. Any other answer is returned for the test to check.
 */
async function deleteWithCurrentEtag(
  request: APIRequestContext,
  headers: Record<string, string>,
  path: string,
) {
  for (let attempt = 1; ; attempt++) {
    const etag = (await request.get(path, { headers })).headers()["etag"]!;
    const response = await request.delete(path, { headers: { ...headers, "If-Match": etag } });
    if (response.status() !== 412 || attempt === 20) return response;
  }
}

interface Seed {
  headers: Record<string, string>;
  rateId: string;
  proceedsAccountId: string;
  proceedsLabel: string;
  vendorId: string;
  vendorName: string;
}

async function seed(request: APIRequestContext, tag: string): Promise<Seed> {
  const headers = await adminHeaders(request);
  const rate = await seedTaxRate(request, headers);
  const accountNumber = await freeAccountNumber(request, headers);
  const accountName = `E2E Erlöse Keramik ${tag}`;
  const proceedsAccountId = await create(request, headers, "/api/proceeds-accounts", {
    accountNumber,
    name: accountName,
    taxRateId: rate.id,
  });
  const vendorName = `E2E Atelier ${tag}`;
  const vendorId = await create(request, headers, "/api/vendors", {
    name: vendorName,
    calculationFactor: 2.5,
  });
  return {
    headers,
    rateId: rate.id,
    proceedsAccountId,
    proceedsLabel: `${accountNumber} – ${accountName}`,
    vendorId,
    vendorName,
  };
}

/** Articles first, then the subcategories of this run, the accounts, the vendor and the tax rate. */
async function cleanUp(request: APIRequestContext, seeded: Seed, tag: string) {
  const { headers } = seeded;
  const articles = (await (
    await request.get(`/api/articles?vendorId=${seeded.vendorId}&status=all`, { headers })
  ).json()) as { items: { id: string }[] };
  for (const article of articles.items) {
    await remove(request, headers, `/api/articles/${article.id}`);
  }
  const categories = (await (await request.get("/api/categories", { headers })).json()) as {
    id: string;
    name: string;
  }[];
  for (const category of categories.filter((c) => c.name.endsWith(tag))) {
    await remove(request, headers, `/api/categories/${category.id}`);
  }
  const accounts = (await (await request.get("/api/proceeds-accounts", { headers })).json()) as {
    id: string;
    name: string;
  }[];
  for (const account of accounts.filter((a) => a.name.endsWith(tag))) {
    await remove(request, headers, `/api/proceeds-accounts/${account.id}`);
  }
  await remove(request, headers, `/api/vendors/${seeded.vendorId}`);
  await remove(request, headers, `/api/tax-rates/${seeded.rateId}`);
}

const dialog = (page: Page) => page.getByRole("dialog");
const combobox = (scope: Page | Locator, label: string) =>
  scope.getByRole("combobox", { name: new RegExp(`^${label}`) });
const textbox = (page: Page, name: string) => page.getByRole("textbox", { name, exact: true });
const addSubName = t("categories.action.addSub.label", { name: "Kommissionsware" });

async function addSubcategory(page: Page, name: string, account: string) {
  await page.getByRole("button", { name: addSubName }).click();
  const form = dialog(page);
  await form.getByRole("textbox", { name: t("categories.form.name") }).fill(name);
  const select = combobox(form, t("categories.form.accountCommission"));
  // No account is preselected.
  await expect(select).toContainText(t("categories.form.accountChoose"));
  await chooseSearchable(select, account);
  await expectAccessible(page);
  await form.getByRole("button", { name: t("categories.form.save") }).click();
  await expect(dialog(page)).toHaveCount(0);
  await expect(page.getByRole("status").filter({ hasText: name })).toBeVisible();
}

async function save(page: Page, name: string) {
  await page.getByRole("button", { name: t("articles.form.save") }).click();
  await expect(page.getByRole("status")).toContainText(t("articles.created", { name }));
}

for (const [viewportName, viewport] of Object.entries(posViewports)) {
  test.describe(`Commission US1: set up (${viewportName})`, () => {
    test.use(viewport);

    test("account, subcategories and articles with and without a selling price", async ({
      page,
      request,
    }) => {
      test.slow();
      const tag = random();
      const seeded = await seed(request, tag);
      try {
        // The Verrechnungskonto has no tax rate.
        await signInAs(page, "admin", "/admin/konten");
        const [number] = await freeClearingAccountNumbers(page, 1);
        const accountName = `Verrechnung Karten ${tag}`;
        const accountLabel = `${number} – ${accountName}`;
        await page.getByRole("button", { name: t("proceedsAccounts.add") }).click();
        await dialog(page)
          .getByRole("textbox", { name: t("proceedsAccounts.form.number") })
          .fill(String(number));
        await expect(
          dialog(page).getByText(t("accounts.type.clearing"), { exact: true }),
        ).toBeVisible();
        await expect(combobox(dialog(page), t("accounts.form.taxRate"))).toHaveCount(0);
        await dialog(page)
          .getByRole("textbox", { name: t("proceedsAccounts.form.name") })
          .fill(accountName);
        await expectAccessible(page);
        await dialog(page)
          .getByRole("button", { name: t("proceedsAccounts.form.save") })
          .click();
        await expect(dialog(page)).toHaveCount(0);
        await page
          .getByRole("radio", { name: t("accounts.filter.clearing") })
          .check({ force: true });
        await expect(page.getByRole("row", { name: accountLabel })).toContainText(
          t("accounts.type.clearing"),
        );

        // "Kommissionsware" is fixed.
        await signInAs(page, "admin", "/admin/kategorien");
        const builtIn = page.locator(`#category-row-${commissionCategoryId}`);
        await expect(builtIn).toContainText(t("categories.builtIn"));
        for (const action of ["deactivate", "delete"] as const) {
          await expect(
            builtIn.getByRole("button", {
              name: t(`categories.action.${action}.label`, { name: "Kommissionsware" }),
            }),
          ).toHaveCount(0);
        }
        await expectAccessible(page);
        const refused = await deleteWithCurrentEtag(
          request,
          seeded.headers,
          `/api/categories/${commissionCategoryId}`,
        );
        expect(refused.status()).toBe(409);
        expect(((await refused.json()) as { code: string }).code).toBe("builtInCategory");

        await builtIn
          .getByRole("button", {
            name: t("categories.action.edit.label", { name: "Kommissionsware" }),
          })
          .click();
        await expect(dialog(page).getByRole("checkbox")).toBeVisible();
        await expect(dialog(page).getByRole("textbox")).toHaveCount(0);
        await expect(dialog(page).getByRole("combobox")).toHaveCount(0);
        await expectAccessible(page);
        await dialog(page)
          .getByRole("button", { name: t("common.cancel") })
          .click();

        const cards = `Karten ${tag}`;
        const pottery = `Keramik ${tag}`;
        await addSubcategory(page, cards, accountLabel);
        await addSubcategory(page, pottery, seeded.proceedsLabel);

        // A normal category gets no Verrechnungskonto, neither offered nor through the API.
        await page.getByRole("button", { name: t("categories.add") }).click();
        await combobox(dialog(page), t("categories.form.account")).click();
        await expect(page.getByRole("option", { name: seeded.proceedsLabel })).toBeVisible();
        await expect(page.getByRole("option", { name: accountLabel })).toHaveCount(0);
        await page.keyboard.press("Escape");
        await dialog(page)
          .getByRole("button", { name: t("common.cancel") })
          .click();
        const accounts = (await (
          await request.get("/api/proceeds-accounts", { headers: seeded.headers })
        ).json()) as { id: string; name: string }[];
        const wrong = await request.post("/api/categories", {
          headers: seeded.headers,
          data: {
            name: `Normal ${tag}`,
            proceedsAccountId: accounts.find((a) => a.name === accountName)!.id,
          },
        });
        expect(wrong.status()).toBe(409);
        expect(await wrong.json()).toMatchObject({
          errors: { proceedsAccountId: ["accountKind"] },
        });

        // A User creates the articles.
        await signInAs(page, "user", "/artikel/neu");
        const vendor = combobox(page, t("articles.form.vendor"));
        const category = combobox(page, t("articles.form.category"));
        await chooseSearchable(vendor, seeded.vendorName);
        await category.click();
        await page.keyboard.type("Kommissionsware");
        await expect(
          page.getByRole("option", { name: `Kommissionsware | ${cards}` }),
        ).toBeVisible();
        await expect(
          page.getByRole("option", { name: "Kommissionsware", exact: true }),
        ).toHaveCount(0);
        await page.keyboard.press("Escape");
        await chooseSearchable(category, `Kommissionsware | ${cards}`);

        const name = textbox(page, t("articles.form.name"));
        const buying = textbox(page, t("articles.form.buyingPrice.optional"));
        const selling = textbox(page, t("articles.form.sellingPrice.optional"));
        await expect(buying).toBeVisible();
        await expect(selling).toBeVisible();
        await expect(page.getByText(t("articles.form.sellingPrice.optionalHint"))).toBeVisible();
        await expect(textbox(page, t("articles.form.valuation"))).toHaveCount(0);
        await expectAccessible(page);

        await name.fill(`Karten 3,50 € ${tag}`);
        await selling.fill("3,50");
        await save(page, `Karten 3,50 € ${tag}`);
        // Vendor and category stay for the next one.
        await name.fill(`Karten, freier Preis ${tag}`);
        await expect(selling).toHaveValue("");
        await save(page, `Karten, freier Preis ${tag}`);
        await chooseSearchable(category, `Kommissionsware | ${pottery}`);
        await name.fill(`Schale ${tag}`);
        await selling.fill("12,00");
        await save(page, `Schale ${tag}`);

        // The list and the details say "freier Preis".
        await signInAs(page, "user", `/artikel?q=${tag}`);
        const row = page.getByRole("row", { name: new RegExp(`Karten, freier Preis ${tag}`) });
        await expect(row).toContainText(t("articles.price.free"));
        await expect(row).not.toContainText("0,00");
        await expectAccessible(page);
        await row.getByRole("link", { name: `Karten, freier Preis ${tag}`, exact: true }).click();
        const value = (term: string) =>
          page.locator("dt", { hasText: term }).locator("xpath=following-sibling::dd[1]");
        await expect(value(t("articles.form.sellingPrice"))).toHaveText(t("articles.price.free"));
        await expect(value(t("articles.form.buyingPrice"))).toHaveText("–");
        await expectAccessible(page);
      } finally {
        await cleanUp(request, seeded, tag);
      }
    });

    test("a stored price can be removed; only commission subcategories are offered", async ({
      page,
      request,
    }) => {
      const tag = random();
      const seeded = await seed(request, tag);
      try {
        const clearingId = await clearingAccount(request, seeded.headers, `Verrechnung ${tag}`);
        const categoryId = await commissionCategory(
          request,
          seeded.headers,
          clearingId,
          `Karten ${tag}`,
        );
        const articleName = `Karte mit Preis ${tag}`;
        const articleId = await commissionArticle(request, seeded.headers, {
          name: articleName,
          vendorId: seeded.vendorId,
          categoryId,
          sellingPrice: 3.5,
        });

        await signInAs(page, "user", `/artikel/${articleId}/bearbeiten`);
        const category = combobox(page, t("articles.form.category"));
        await category.click();
        await expect(
          page.getByRole("option", { name: `Kommissionsware | Karten ${tag}` }),
        ).toBeVisible();
        for (const option of await page.getByRole("option").allInnerTexts()) {
          expect(option).toContain("Kommissionsware | ");
        }
        await page.keyboard.press("Escape");
        const selling = textbox(page, t("articles.form.sellingPrice.optional"));
        await expect(selling).toHaveValue("3,50");
        await selling.fill("");
        await expectAccessible(page);
        await page.getByRole("button", { name: t("articles.form.save") }).click();

        await expect(page.getByRole("status")).toContainText(
          t("articles.saved", { name: articleName }),
        );
        await page.getByRole("button", { name: t("common.history.title") }).click();
        const changed = page
          .getByRole("listitem")
          .filter({ hasText: t("common.history.event.Changed") });
        await expect(changed).toContainText(/3,50\s€\s*→\s*freier Preis/);
        await expectAccessible(page);
      } finally {
        await cleanUp(request, seeded, tag);
      }
    });
  });
}
