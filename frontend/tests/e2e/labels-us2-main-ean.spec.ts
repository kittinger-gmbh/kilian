import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";
import { createTaxRate } from "./support/accounts";
import { ensureSharedDefaultPrinter, SHARED_PRINTER_NAME } from "./support/printers";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";

// US2 of feature 006 (label printing): the main EAN of an article. The main EAN is the one printed on
// labels. A User chooses it on the form (radio group with two or more EANs), the details page lists it first
// with the badge "Haupt-EAN", and the history names the change. Removing the main EAN makes the first
// remaining EAN main again. Once the custom EAN is main, one label printed from the details page carries it
// (checked at the fake connector's `GET /api/test/label-jobs`). Keyboard only, axe at every step; runs once per
// project (phone 360x740, desktop 1280x800).
// Runs against the container in environment E2E with the test-auth adapter (research R15). The persona
// comes from `?as=user`. EANs are unique across articles, so every run draws its own random EAN; everything
// is deleted again.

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

/** Activates a control with the keyboard only: focus it, then Enter. */
async function activate(page: Page, control: Locator) {
  await control.focus();
  await page.keyboard.press("Enter");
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
  // Feature 011: the labels print through the shared connected default printer (its recorded labels are read per EAN).
  await ensureSharedDefaultPrinter(request);
  const headers = await adminHeaders(request);
  const rate = await createTaxRate(request, headers);
  // The 1000 account numbers are shared with parallel tests and earlier runs: retry on a clash.
  let accountNumber = 0;
  let accountName = "";
  let account: { id: string } | undefined;
  for (let attempt = 0; attempt < 30 && !account; attempt++) {
    accountNumber = 4000 + Math.floor(Math.random() * 1000);
    accountName = `E2E Erlöse Etiketten ${accountNumber}-${tag}`;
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

/** The rows of the "EANs" group of the details page. */
const eanRows = (page: Page) =>
  page
    .locator("section")
    .filter({ has: page.getByRole("heading", { level: 2, name: t("articles.ean.label") }) })
    .getByRole("listitem");

/** The EANs of every label the fake connector recorded (`GET /api/test/label-jobs`, all jobs). */
async function recordedEans(
  request: APIRequestContext,
): Promise<{ ean: string; price: unknown }[]> {
  const headers = await adminHeaders(request);
  const response = await request.get("/api/test/label-jobs", { headers });
  expect(response.status(), "/api/test/label-jobs").toBe(200);
  const jobs = (await response.json()) as {
    jobs: { jobId: string; labels: { ean: string; price: unknown }[] }[];
  };
  return jobs.jobs.flatMap((job) => job.labels);
}

/** The EANs the server holds for the article, with their custom and main flags. */
async function eansOf(request: APIRequestContext, id: string) {
  const headers = await adminHeaders(request);
  const article = (await (await request.get(`/api/articles/${id}`, { headers })).json()) as {
    eans: { ean: string; isCustom: boolean; isMain: boolean }[];
  };
  return article.eans;
}

test.describe("Labels US2: the main EAN of an article", () => {
  test("a User chooses the main EAN, it is listed first with its badge and the history names it; removing it makes the first EAN main", async ({
    page,
    request,
  }) => {
    const tag = random();
    const seeded = await seed(request, tag);
    const name = `Stumpenkerze ${tag}`;
    const ownEan = randomEan();
    try {
      // Step 1: one EAN carries the badge and no radio button; a generated placeholder keeps the first EAN main.
      await signInAs(page, "user", "/artikelverwaltung/artikel/neu");
      await expect(
        page.getByRole("heading", { level: 1, name: t("articles.new.title") }),
      ).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      await choose(
        page.getByRole("combobox", { name: t("articles.form.vendor") }),
        seeded.vendorName,
      );
      await choose(
        page.getByRole("combobox", { name: t("articles.form.category") }),
        seeded.categoryName,
      );
      await page.getByRole("textbox", { name: t("articles.form.name") }).fill(name);
      await page.getByRole("textbox", { name: t("articles.form.buyingPrice") }).fill("3,98");

      const eanInput = page.getByRole("textbox", { name: t("articles.ean.label") });
      const generate = page.getByRole("button", { name: t("articles.ean.generate") });
      await eanInput.pressSequentially(ownEan);
      await eanInput.press("Enter");
      await expect(page.getByText(t("articles.ean.main.badge"), { exact: true })).toBeVisible();
      await expect(page.getByRole("radio")).toHaveCount(0);

      await activate(page, generate);
      await expect(page.getByText(t("articles.ean.pending"))).toBeVisible();
      await expect(page.getByText(t("articles.ean.main.badge"), { exact: true })).toBeVisible();
      await expect(page.getByRole("radio")).toHaveCount(0);
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      await activate(page, page.getByRole("button", { name: t("articles.form.save") }));
      await expect(page.getByRole("status")).toContainText(t("articles.created", { name }));

      // The server assigned the custom EAN on save; the first EAN is the main one.
      const id = await articleIdOf(request, seeded.vendorId, name);
      const created = await eansOf(request, id);
      const custom = created.find((ean) => ean.isCustom)!.ean;
      expect(created.find((ean) => ean.isMain)?.ean).toBe(ownEan);

      // Step 2: with two EANs the form shows the radio group; the user moves the main EAN to the custom one.
      await signInAs(page, "user", `/artikelverwaltung/artikel/${id}/bearbeiten`);
      await expect(
        page.getByRole("heading", { level: 1, name: t("articles.edit.title", { name }) }),
      ).toBeVisible();
      const group = page.getByRole("group", { name: t("articles.ean.main.legend") });
      await expect(group.getByRole("radio")).toHaveCount(2);
      const ownRadio = page.getByRole("radio", {
        name: t("articles.ean.main.radio", { ean: printed(ownEan) }),
      });
      const customRadio = page.getByRole("radio", {
        name: t("articles.ean.main.radio", { ean: printed(custom) }),
      });
      await expect(ownRadio).toBeChecked();
      // Keyboard only: focus the other radio and check it with Space.
      await customRadio.focus();
      await page.keyboard.press("Space");
      await expect(customRadio).toBeChecked();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      await activate(page, page.getByRole("button", { name: t("articles.form.save") }));
      await expect(
        page.getByRole("status").filter({ hasText: t("articles.saved", { name }) }),
      ).toBeVisible();

      // The details page lists the new main EAN first with the badge; the history names the change.
      await signInAs(page, "user", `/artikelverwaltung/artikel/${id}`);
      const rows = eanRows(page);
      await expect(rows.first()).toContainText(printed(custom));
      await expect(
        rows.first().getByText(t("articles.ean.main.badge"), { exact: true }),
      ).toBeVisible();
      await expect(rows.nth(1)).toContainText(printed(ownEan));
      await expect(
        rows.nth(1).getByText(t("articles.ean.main.badge"), { exact: true }),
      ).toHaveCount(0);

      await activate(page, page.getByRole("button", { name: t("common.history.title") }));
      await expect(
        page.getByText(
          `${t("articles.ean.main.label")}: ${printed(ownEan)} ${t("common.history.arrow")} ${printed(custom)}`,
          { exact: true },
        ),
      ).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // The main EAN is now the custom one: one label printed from the details page carries it.
      await activate(
        page,
        page.getByRole("button", { name: t("labels.details.action", { name }) }),
      );
      const dialog = page.getByRole("dialog", { name: t("labels.dialog.title") });
      await expect(
        dialog.getByText(t("labels.dialog.mainEan", { ean: printed(custom) })),
      ).toBeVisible();
      await activate(page, dialog.getByRole("button", { name: t("labels.print") }));
      await expect(dialog).toBeHidden();
      await expect(page.getByRole("status")).toContainText(
        t("labels.sentTo.one", { count: 1, name, printer: SHARED_PRINTER_NAME }),
      );
      const labels = (await recordedEans(request)).filter((label) => label.ean === custom);
      expect(labels).toHaveLength(1);
      expect(typeof labels[0]!.price).toBe("number");
      await expectNoAxeViolations(page);

      // Step 3: removing the main EAN (the custom one) makes the first remaining EAN main again.
      await signInAs(page, "user", `/artikelverwaltung/artikel/${id}/bearbeiten`);
      await expect(
        page.getByRole("heading", { level: 1, name: t("articles.edit.title", { name }) }),
      ).toBeVisible();
      await activate(
        page,
        page.getByRole("button", { name: t("articles.ean.remove", { ean: custom }) }),
      );
      await expect(
        page
          .getByRole("status")
          .filter({ hasText: t("articles.ean.main.changed", { ean: printed(ownEan) }) }),
      ).toBeVisible();
      // A single EAN left: no choice to make (no radios), it is the main EAN and carries the badge.
      await expect(page.getByRole("radio")).toHaveCount(0);
      await expect(
        page
          .getByRole("listitem")
          .filter({ hasText: printed(ownEan) })
          .getByText(t("articles.ean.main.badge"), { exact: true }),
      ).toBeVisible();
      await expectNoAxeViolations(page);

      await activate(page, page.getByRole("button", { name: t("articles.form.save") }));
      await expect(
        page.getByRole("status").filter({ hasText: t("articles.saved", { name }) }),
      ).toBeVisible();
      await signInAs(page, "user", `/artikelverwaltung/artikel/${id}`);
      const remaining = eanRows(page).filter({ hasText: printed(ownEan) });
      await expect(remaining).toHaveCount(1);
      await expect(
        remaining.getByText(t("articles.ean.main.badge"), { exact: true }),
      ).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);
    } finally {
      await cleanUp(request, seeded);
    }
  });
});
