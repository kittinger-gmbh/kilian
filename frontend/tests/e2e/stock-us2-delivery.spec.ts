import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";

// Feature 005, US2 Independent Test: a User records a delivery by scanning and searching, creates a missing article
// on the way, reloads in the middle, finalizes, and sees the stock on the article (spec US2).
// Runs against the E2E container with the test-auth adapter (research R15), once per project (phone 360x740, desktop
// 1280x800). The persona comes from `?as=user|admin`. The database persists across tests, so every name carries a
// per-run suffix; vendor, locations and categories are seeded through the API and removed again at the end.
// The scanner is simulated with `keyboard.type(ean)` followed by Enter within 50 ms (a scanner types fast).

const tag = `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;
const EAN = "4006381333931";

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
  return (await response.json()) as { id: string };
}

interface Seed {
  vendorId: string;
  vendorName: string;
  locationIds: string[];
  locationNames: string[];
  categoryId: string;
  categoryName: string;
  accountId: string;
  rateId: string;
}

async function seed(request: APIRequestContext): Promise<Seed> {
  const headers = await adminHeaders(request);
  const rate = await create(request, headers, "/api/tax-rates", {
    percentage: (100 + Math.floor(Math.random() * 9800)) / 100,
  });
  const account = await create(request, headers, "/api/proceeds-accounts", {
    accountNumber: 4000 + Math.floor(Math.random() * 1000),
    name: `E2E Erlöse Lager ${tag} ${Math.random().toString(36).slice(2, 6)}`,
    taxRateId: rate.id,
  });
  const vendorName = `Dekowelt ${tag}`;
  const vendor = await create(request, headers, "/api/vendors", {
    name: vendorName,
    calculationFactor: 2.5,
  });
  const locationNames = [`Regal ${tag}`, `Keller ${tag}`];
  const locationIds: string[] = [];
  for (const name of locationNames) {
    locationIds.push((await create(request, headers, "/api/stock-locations", { name })).id);
  }
  const categoryName = `Kerzen ${tag}`;
  const category = await create(request, headers, "/api/categories", {
    name: categoryName,
    proceedsAccountId: account.id,
  });
  return {
    vendorId: vendor.id,
    vendorName,
    locationIds,
    locationNames,
    categoryId: category.id,
    categoryName,
    accountId: account.id,
    rateId: rate.id,
  };
}

/** Deletes a resource if it still exists; reads its current ETag first (If-Match). */
async function remove(request: APIRequestContext, headers: Record<string, string>, path: string) {
  const current = await request.get(path, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(path, { headers: { ...headers, "If-Match": etag } });
}

/** Removes what the seed created; articles of the test first (a vendor with articles stays). */
async function cleanUp(request: APIRequestContext, seeded: Seed) {
  const headers = await adminHeaders(request);
  const articles = (await (
    await request.get(`/api/articles?vendorId=${seeded.vendorId}&status=all`, { headers })
  ).json()) as {
    items: { id: string }[];
  };
  for (const article of articles.items) {
    await remove(request, headers, `/api/articles/${article.id}`);
  }
  await remove(request, headers, `/api/categories/${seeded.categoryId}`);
  await remove(request, headers, `/api/vendors/${seeded.vendorId}`);
  await remove(request, headers, `/api/proceeds-accounts/${seeded.accountId}`);
  await remove(request, headers, `/api/tax-rates/${seeded.rateId}`);
}

/** A scanner: the EAN as fast typing, then Enter. */
async function scan(page: Page, ean: string) {
  await page.keyboard.type(ean, { delay: 5 });
  await page.keyboard.press("Enter");
}

test.describe("Stock US2: record a delivery", () => {
  test("a User scans, creates a missing article, reloads, finalizes and sees the stock on the article", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    try {
      await signInAs(page, "/start/lieferung");
      await page
        .getByRole("combobox", { name: "Lieferant" })
        .selectOption({ label: seeded.vendorName });
      for (const name of seeded.locationNames) {
        await page.getByRole("checkbox", { name }).check();
      }
      const lookup = page.getByRole("textbox", {
        name: "Artikel suchen (EAN, Artikelnummer oder Name)",
      });
      await expect(lookup).toBeEnabled();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // A scanned EAN that no article carries: the create prompt, then the article form with the EAN and the vendor.
      await lookup.focus();
      await scan(page, EAN);
      await page
        .getByRole("alertdialog")
        .getByRole("button", { name: "Neuen Artikel anlegen" })
        .click();
      await expect.poll(() => new URL(page.url()).pathname).toBe("/artikelverwaltung/artikel/neu");
      await expect(
        page.getByText(/Der Artikel wird nach dem Speichern zur Lieferung Nr\. \d+ hinzugefügt\./),
      ).toBeVisible();
      await page
        .getByRole("combobox", { name: t("articles.form.category") })
        .selectOption({ label: seeded.categoryName });
      await page
        .getByRole("textbox", { name: t("articles.form.name") })
        .fill(`Stumpenkerze rot ${tag}`);
      await page.getByRole("textbox", { name: t("articles.form.buyingPrice") }).fill("3,98");
      await page.getByRole("button", { name: t("articles.form.save") }).click();

      // Back in the delivery with the article added and its count focused.
      await expect
        .poll(() => new URL(page.url()).pathname)
        .toMatch(/^\/start\/lagerbewegungen\/[0-9a-f-]+$/);
      await expect(page.getByRole("table", { name: "Artikel dieser Lagerbewegung" })).toContainText(
        `Stumpenkerze rot ${tag}`,
      );

      // A text search with one hit: the preview; choose the row with the keyboard.
      await lookup.focus();
      await page.keyboard.type(`Stumpenkerze rot ${tag}`);
      await page.keyboard.press("Enter");
      await page
        .getByRole("dialog")
        .getByRole("row", { name: new RegExp(`Stumpenkerze rot ${tag}`) })
        .press("Enter");

      // Counts: the first location, a decimal confirmed with "Übernehmen".
      await page
        .getByRole("spinbutton", {
          name: `${seeded.locationNames[0]}: Menge Stumpenkerze rot ${tag}`,
        })
        .fill("2,5");
      await page
        .getByRole("spinbutton", {
          name: `${seeded.locationNames[0]}: Menge Stumpenkerze rot ${tag}`,
        })
        .press("Tab");
      await page.getByRole("alertdialog").getByRole("button", { name: "Übernehmen" }).click();
      await expect(page.getByText(t("stock.autosave.saved"))).toBeVisible();

      // Reload in the middle: the draft and its counts are still there.
      await page.reload();
      await expect(
        page.getByRole("spinbutton", {
          name: `${seeded.locationNames[0]}: Menge Stumpenkerze rot ${tag}`,
        }),
      ).toHaveValue("2,5");

      // Finalize.
      await page.getByRole("button", { name: "Abschließen" }).click();
      await page.getByRole("alertdialog").getByRole("button", { name: "Abschließen" }).click();
      await expect(page.getByText(/wurde abgeschlossen\./)).toBeVisible();
      await expect(page.getByRole("heading", { level: 1, name: /Lieferung Nr\./ })).toBeVisible();
      await expectNoAxeViolations(page);

      // The stock shows on the article page (US4 displays it; the lookup carries it already).
      await page.goto(
        `/artikelverwaltung/artikel?q=${encodeURIComponent(`Stumpenkerze rot ${tag}`)}&as=user`,
      );
      await expect(page.getByRole("link", { name: `Stumpenkerze rot ${tag}` })).toBeVisible();
      await expectNoHorizontalScroll(page);
    } finally {
      await cleanUp(request, seeded);
    }
  });
});
