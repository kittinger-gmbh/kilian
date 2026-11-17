import { freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";
import { seedTaxRate } from "./seedTaxRate";

// US2 of feature 004: EANs of an article. A User adds EANs through the form (typed or scanned, Enter
// adds), a refused check digit or length and an EAN another article carries are shown at the field, one
// custom EAN can be generated, and the details page shows the EANs as printed.
// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// EANs are unique across articles, so every run draws its own random EAN; everything is deleted again.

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

/** The EAN as the details page and the list field print it: "4 006381 333931". */
const printed = (ean: string) => `${ean.slice(0, 1)} ${ean.slice(1, 7)} ${ean.slice(7)}`;

// Set-up and clean-up only, as Admin, through the API.
async function adminHeaders(request: APIRequestContext) {
  const token = (await (await request.get("/test-auth/token?as=admin")).json()) as {
    accessToken: string;
  };
  return { Authorization: `Bearer ${token.accessToken}` };
}

async function create<T = { id: string }>(
  request: APIRequestContext,
  headers: Record<string, string>,
  path: string,
  data: unknown,
) {
  const response = await request.post(path, { headers, data });
  expect(response.status(), path).toBe(201);
  return (await response.json()) as T & { id: string };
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
  leafId: string;
  parentId: string;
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
    leafId: leaf.id,
    parentId: parent.id,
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

async function articleIdOf(
  request: APIRequestContext,
  vendorId: string,
  name: string,
): Promise<string> {
  const headers = await adminHeaders(request);
  const page = (await (
    await request.get(`/api/articles?vendorId=${vendorId}`, { headers })
  ).json()) as { items: { id: string; name: string }[] };
  const article = page.items.find((item) => item.name === name);
  expect(article, "the created article").toBeTruthy();
  return article!.id;
}

test.describe("Articles US2: EANs of an article", () => {
  test("a User adds EANs, a refused EAN is shown at the field, a custom EAN is generated", async ({
    page,
    request,
  }) => {
    const tag = random();
    const seeded = await seed(request, tag);
    const headers = await adminHeaders(request);
    // A second article that already carries the EAN the User is going to type.
    const taken = randomEan();
    const owner = await create<{ id: string }>(request, headers, "/api/articles", {
      name: `Kerzen Vorlage ${tag}`,
      vendorId: seeded.vendorId,
      categoryId: seeded.leafId,
      buyingPrice: 3.98,
      sellingPrice: 10,
      eans: [taken],
      generateCustomEan: false,
    });
    const ownEan = randomEan();
    try {
      await signInAs(page, "user", "/artikelverwaltung/artikel/neu");
      await expect(
        page.getByRole("heading", { level: 1, name: t("articles.new.title") }),
      ).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      const vendor = page.getByRole("combobox", { name: t("articles.form.vendor") });
      const category = page.getByRole("combobox", { name: t("articles.form.category") });
      const name = page.getByRole("textbox", { name: t("articles.form.name") });
      const buying = page.getByRole("textbox", { name: t("articles.form.buyingPrice") });
      const eanInput = page.getByRole("textbox", { name: t("articles.ean.label") });
      const add = page.getByRole("button", { name: t("articles.ean.add") });
      const generate = page.getByRole("button", { name: t("articles.ean.generate") });

      await choose(vendor, seeded.vendorName);
      await choose(category, seeded.categoryName);
      await name.fill("Stumpenkerze rot");
      await buying.fill("3,98");

      // A check digit and a length the EAN rules refuse, each shown at the field.
      await eanInput.pressSequentially("4006381333932");
      await eanInput.press("Enter");
      await expect(
        page.getByRole("alert").filter({ hasText: t("articles.ean.error.checkDigit") }),
      ).toBeVisible();
      await eanInput.fill("12345");
      await eanInput.press("Enter");
      await expect(
        page.getByRole("alert").filter({ hasText: t("articles.ean.error.length") }),
      ).toBeVisible();
      await expectNoAxeViolations(page);

      // A scanner-like input: the digits, then Enter adds the EAN and does not submit the form.
      await eanInput.fill("");
      await eanInput.pressSequentially(ownEan);
      await eanInput.press("Enter");
      await expect(page.getByRole("listitem").filter({ hasText: printed(ownEan) })).toBeVisible();
      await expect(eanInput).toHaveValue("");

      // The button adds the placeholder for the custom EAN; a second one is refused by the hint.
      await generate.click();
      await expect(page.getByText(t("articles.ean.pending"))).toBeVisible();
      await expect(generate).toBeDisabled();
      await expect(page.getByText(t("articles.ean.generate.hasCustom"))).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      await page.getByRole("button", { name: t("articles.form.save") }).click();
      await expect(page.getByRole("status")).toContainText(
        t("articles.created", { name: "Stumpenkerze rot" }),
      );

      // The details page shows the EANs as printed; the custom one carries its badge.
      const id = await articleIdOf(request, seeded.vendorId, "Stumpenkerze rot");
      await signInAs(page, "user", `/artikelverwaltung/artikel/${id}`);
      await expect(page.getByRole("listitem").filter({ hasText: printed(ownEan) })).toBeVisible();
      const customEan = page.getByRole("listitem").filter({ hasText: /^2 100000 \d{6}/ });
      await expect(customEan).toBeVisible();
      await expect(customEan.getByText(t("articles.ean.custom"), { exact: true })).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // An EAN another article carries is refused on save, with the link to that article.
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
      await page.getByRole("textbox", { name: t("articles.form.buyingPrice") }).fill("3,98");
      await eanInput.pressSequentially(taken);
      await add.click();
      await page.getByRole("button", { name: t("articles.form.save") }).click();
      const refusal = page.getByRole("alert").filter({ hasText: `Kerzen Vorlage ${tag}` });
      await expect(refusal).toContainText(
        t("articles.ean.error.assigned", {
          ean: taken,
          name: `Kerzen Vorlage ${tag}`,
        }),
      );
      await expect(refusal.getByRole("link", { name: `Kerzen Vorlage ${tag}` })).toHaveAttribute(
        "href",
        new RegExp(`/artikelverwaltung/artikel/${owner.id}$`),
      );
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // The placeholder stands for the one custom EAN, so a custom EAN typed by hand is refused.
      await generate.click();
      await eanInput.pressSequentially("2100000000005");
      await add.click();
      await expect(
        page.getByRole("alert").filter({ hasText: t("articles.ean.error.customLimit") }),
      ).toBeVisible();
    } finally {
      await cleanUp(request, seeded);
    }
  });
});
