import { freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";
import { formatForDisplay } from "../../src/sections/articles/ean";
import { seedTaxRate } from "./seedTaxRate";

// US4 of feature 004: edit an article, deactivate and reactivate it, and delete it (Admin only). A User
// edits name, prices and EANs in one save and the history gets one entry; a second browser context
// saves in between and the first save meets a conflict (412). An Admin deletes an article and its EAN
// is free again: a User assigns it to another article.
// Runs against the container in environment E2E with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`.
// The database persists across tests: the vendor, the category and the tax rate and account behind
// the articles are seeded through the API with random names, and everything is deleted again at the end.

const LIST = "/artikelverwaltung/artikel";

async function signInAs(page: Page, persona: string, path: string) {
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
    accountName = `E2E Erlöse Status ${accountNumber}-${tag}`;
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

/** An article of the seeded vendor and category, created through the API by Admin. */
async function seedArticle(
  request: APIRequestContext,
  seeded: Seed,
  name: string,
  ean: string,
): Promise<string> {
  const headers = await adminHeaders(request);
  const created = await create(request, headers, "/api/articles", {
    name,
    vendorId: seeded.vendorId,
    categoryId: seeded.leafId,
    buyingPrice: 3.98,
    sellingPrice: 10,
    eans: [ean],
    generateCustomEan: false,
  });
  return created.id;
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

/** Opens the edit page of the article through the list, found by its name (a search for the tag). */
async function openEditFromList(page: Page, name: string, tag: string) {
  await page.goto(`${LIST}?as=user&q=${tag}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
  await page.getByRole("link", { name: `${name} bearbeiten` }).click();
  await expect(page.getByRole("heading", { level: 1, name: `${name} bearbeiten` })).toBeVisible();
}

test.describe("Articles US4: edit, deactivate, reactivate and delete", () => {
  test("a User edits name, prices and removes an EAN in one save; one history entry; status changes", async ({
    page,
    request,
  }) => {
    const tag = random();
    const seeded = await seed(request, tag);
    const ean = randomEan();
    const name = `Stumpenkerze ${tag}`;
    const renamed = `Stumpenkerze dunkel ${tag}`;
    try {
      await seedArticle(request, seeded, name, ean);
      await signInAs(page, "user", LIST);
      await openEditFromList(page, name, tag);
      await expect(page.getByText(formatForDisplay(ean))).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // The form starts with the stored values; the selling price is not touched by the buying price.
      const vendor = page.getByRole("combobox", { name: t("articles.form.vendor") });
      const category = page.getByRole("combobox", { name: t("articles.form.category") });
      const nameField = page.getByRole("textbox", { name: t("articles.form.name") });
      const buying = page.getByRole("textbox", { name: t("articles.form.buyingPrice") });
      const selling = page.getByRole("textbox", { name: t("articles.form.sellingPrice") });
      await expect(vendor).toContainText(seeded.vendorName);
      await expect(category).toContainText(seeded.categoryName);
      await expect(buying).toHaveValue("3,98");
      await expect(selling).toHaveValue("10,00");

      await nameField.fill(renamed);
      await buying.fill("4,10");
      await expect(selling).toHaveValue("10,00");
      await selling.fill("12,90");
      await page.getByRole("button", { name: /^EAN .* entfernen$/ }).click();
      await expect(page.getByText(t("articles.ean.empty"))).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      await page.getByRole("button", { name: t("articles.form.save") }).click();

      // The details page confirms the save and shows one "Geändert" entry with the removed EAN.
      await expect(page.getByText(t("articles.saved", { name: renamed }))).toBeVisible();
      await expect(page.getByRole("heading", { level: 1, name: renamed })).toBeVisible();
      // The history is collapsed on opening.
      await page.getByRole("button", { name: t("common.history.title") }).click();
      await expect(page.getByText(t("common.history.event.Changed"), { exact: true })).toHaveCount(
        1,
      );
      await expect(page.getByText(/EAN entfernt: /)).toBeVisible();
      await expect(page.getByText(/12,90\s€/).first()).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // Deactivate, then reactivate from the header. A User has no delete action.
      await expect(page.getByRole("button", { name: `${renamed} löschen` })).toHaveCount(0);
      await page.getByRole("button", { name: `${renamed} deaktivieren` }).click();
      const deactivate = page.getByRole("alertdialog", { name: "Artikel deaktivieren?" });
      await expect(deactivate).toBeVisible();
      await deactivate.getByRole("button", { name: "Deaktivieren", exact: true }).click();
      await expect(page.getByText(t("common.status.inactive")).first()).toBeVisible();
      await expect(page.getByText(`Artikel „${renamed}“ wurde deaktiviert.`)).toBeVisible();
      await expectNoAxeViolations(page);

      await page.getByRole("button", { name: `${renamed} reaktivieren` }).click();
      const reactivate = page.getByRole("alertdialog", { name: "Artikel reaktivieren?" });
      await expect(reactivate).toBeVisible();
      await reactivate.getByRole("button", { name: "Reaktivieren", exact: true }).click();
      await expect(page.getByText(`Artikel „${renamed}“ wurde reaktiviert.`)).toBeVisible();
      await expect(page.getByRole("button", { name: `${renamed} deaktivieren` })).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);
    } finally {
      await cleanUp(request, seeded);
    }
  });

  test("a save meets a conflict when another editor saved in between (second browser context)", async ({
    page,
    browser,
    request,
  }) => {
    const tag = random();
    const seeded = await seed(request, tag);
    const name = `Stumpenkerze ${tag}`;
    try {
      const id = await seedArticle(request, seeded, name, randomEan());
      const editPath = `${LIST}/${id}/bearbeiten`;

      // This browser loads the edit page first ...
      await signInAs(page, "user", editPath);
      const nameField = page.getByRole("textbox", { name: t("articles.form.name") });
      await expect(nameField).toHaveValue(name);

      // ... then another editor saves a change in a second browser context.
      const other = await browser.newContext();
      try {
        const second = await other.newPage();
        await signInAs(second, "user", editPath);
        await second
          .getByRole("textbox", { name: t("articles.form.name") })
          .fill(`${name} von Kollegin`);
        await second.getByRole("button", { name: t("articles.form.save") }).click();
        await expect(
          second.getByText(t("articles.saved", { name: `${name} von Kollegin` })),
        ).toBeVisible();
      } finally {
        await other.close();
      }

      // This save is refused (412): the warning shows and the form takes the current values.
      await nameField.fill(`${name} aus diesem Fenster`);
      await page.getByRole("button", { name: t("articles.form.save") }).click();
      await expect(
        page.getByText(
          "Der Artikel wurde inzwischen geändert. Die aktuellen Werte werden angezeigt.",
        ),
      ).toBeVisible();
      await expect(nameField).toHaveValue(`${name} von Kollegin`);
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // The next save uses the new ETag and goes through.
      await page.getByRole("button", { name: t("articles.form.save") }).click();
      await expect(
        page.getByText(t("articles.saved", { name: `${name} von Kollegin` })),
      ).toBeVisible();
    } finally {
      await cleanUp(request, seeded);
    }
  });

  test("an Admin deletes an article from the list; its EAN is free and a User assigns it again", async ({
    page,
    request,
  }) => {
    const tag = random();
    const seeded = await seed(request, tag);
    const ean = randomEan();
    const name = `Stumpenkerze ${tag}`;
    const successor = `Kerze ${tag} neu`;
    try {
      await seedArticle(request, seeded, name, ean);

      await signInAs(page, "admin", `${LIST}?q=${tag}`);
      await expect(page.getByRole("link", { name, exact: true })).toBeVisible();
      await page.getByRole("button", { name: `${name} löschen` }).click();
      const dialog = page.getByRole("alertdialog", { name: "Artikel löschen?" });
      await expect(dialog).toBeVisible();
      await expect(dialog).toContainText(
        "Seine EANs werden frei. Das kann nicht rückgängig gemacht werden.",
      );
      await expect(dialog.getByRole("button", { name: t("articles.form.cancel") })).toBeFocused();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      await dialog.getByRole("button", { name: "Endgültig löschen" }).click();

      await expect(page.getByText(`Artikel „${name}“ wurde gelöscht.`)).toBeVisible();
      await expect(page.getByRole("link", { name, exact: true })).toHaveCount(0);
      await expectNoAxeViolations(page);

      // The EAN is free: a User creates another article with it.
      await signInAs(page, "user", `${LIST}/neu`);
      await choose(
        page.getByRole("combobox", { name: t("articles.form.vendor") }),
        seeded.vendorName,
      );
      await choose(
        page.getByRole("combobox", { name: t("articles.form.category") }),
        seeded.categoryName,
      );
      await page.getByRole("textbox", { name: t("articles.form.name") }).fill(successor);
      await page.getByRole("textbox", { name: t("articles.form.buyingPrice") }).fill("3,98");
      const eanField = page.getByRole("textbox", { name: t("articles.ean.label") });
      await eanField.fill(ean);
      await eanField.press("Enter");
      await expect(page.getByRole("button", { name: /^EAN .* entfernen$/ })).toBeVisible();
      await page.getByRole("button", { name: t("articles.form.save") }).click();

      await expect(page.getByRole("status")).toContainText(
        t("articles.created", { name: successor }),
      );
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);
    } finally {
      await cleanUp(request, seeded);
    }
  });
});
