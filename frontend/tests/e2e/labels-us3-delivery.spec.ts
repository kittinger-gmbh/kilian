import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";
import { createTaxRate } from "./support/accounts";
import { ensureSharedDefaultPrinter, SHARED_PRINTER_NAME } from "./support/printers";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";

// US3 of feature 006 (label printing): labels from a delivery. In a draft delivery each line has two print buttons:
// "Etiketten drucken…" opens the quantity dialog, "Etiketten für Liefermenge drucken" prints a whole total of 1 to 50 at
// once. A decimal total or one above 50 opens the dialog instead; an article without a main EAN has both buttons disabled
// with a visible hint. A finalized delivery offers "Alle Etiketten drucken": one job in line order, a count of 0 skips a
// line. Keyboard only, axe at every step; runs once per project (phone 360x740, desktop 1280x800). The persona comes from
// `?as=user`. The printer is the fake connector of the E2E mode: its recorded labels are read at
// `GET /api/test/label-jobs`, and `POST /api/test/label-printer {state}` makes it answer `offline` or `ok`. Set-up and
// clean-up go through the API as Admin; every name and EAN carries a per-run suffix.

const tag = `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;

/** A valid EAN-13 of its own, so that the recorded labels of this run can be told apart from every other run. */
function ean13(): string {
  const body = `${Math.floor(Math.random() * 1e12)}`.padStart(12, "0");
  const sum = [...body].reduce(
    (total, digit, index) => total + Number(digit) * (index % 2 === 0 ? 1 : 3),
    0,
  );
  return body + ((10 - (sum % 10)) % 10);
}

const LOOKUP = "Artikel suchen (EAN, Herstellerartikelnummer oder Name)";
const CANDLE = "Stumpenkerze rot";
const PAPER = "Kerzenstummel weiß";
const PRINT_LINE = (name: string) => t("labels.line.printLabel", { name });
const PRINT_TOTAL = (count: number, name: string) =>
  t("labels.quick.title", { count, printer: SHARED_PRINTER_NAME, name });
const NO_EAN = t("labels.line.noEan");
const LIMIT = t("labels.dialog.error.limit");
const ROUNDED = t("labels.dialog.rounded", { total: "2,5", count: 3 });
const NOT_REACHABLE = "Der Etikettendrucker ist nicht erreichbar";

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

/** Activates a control with the keyboard only: focus it, then Enter. */
async function activate(page: Page, control: Locator) {
  await control.focus();
  await page.keyboard.press("Enter");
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
    data: { accountNumber: 4000 + Math.floor(Math.random() * 1000), name, taxRateId },
  });
  for (
    let attempt = 1;
    (response.status() === 400 || response.status() === 409) && attempt < 20;
    attempt++
  ) {
    response = await request.post("/api/proceeds-accounts", {
      headers,
      data: { accountNumber: 4000 + Math.floor(Math.random() * 1000), name, taxRateId },
    });
  }
  expect(response.status(), "/api/proceeds-accounts").toBe(201);
  return (await response.json()) as { id: string };
}

interface Seed {
  vendorId: string;
  vendorName: string;
  locationNames: string[];
  locationIds: string[];
  categoryId: string;
  categoryName: string;
  accountId: string;
  rateId: string;
}

/** One vendor, two locations and a category per test: a delivery of a finalized vendor cannot be deleted. */
async function seed(request: APIRequestContext): Promise<Seed> {
  // Feature 011: the labels print through the shared connected default printer (its recorded labels are read per EAN).
  await ensureSharedDefaultPrinter(request);
  const headers = await adminHeaders(request);
  const rate = await createTaxRate(request, headers);
  const run = Math.random().toString(36).slice(2, 6);
  const account = await createAccount(
    request,
    headers,
    rate.id,
    `E2E Erlöse Etiketten Lieferung ${tag} ${run}`,
  );
  const vendorName = `Dekowelt Etiketten ${tag} ${run}`;
  const vendor = await create(request, headers, "/api/vendors", {
    name: vendorName,
    calculationFactor: 2.5,
  });
  const locationNames = [`Regal ${tag} ${run}`, `Keller ${tag} ${run}`];
  const locationIds: string[] = [];
  for (const name of locationNames) {
    locationIds.push((await create(request, headers, "/api/stock-locations", { name })).id);
  }
  const categoryName = `Kerzen ${tag} ${run}`;
  const category = await create(request, headers, "/api/categories", {
    name: categoryName,
    proceedsAccountId: account.id,
  });
  return {
    vendorId: vendor.id,
    vendorName,
    locationNames,
    locationIds,
    categoryId: category.id,
    categoryName,
    accountId: account.id,
    rateId: rate.id,
  };
}

/** Creates an article through the API; `eans` may be empty for the no-EAN case. */
async function createArticle(
  request: APIRequestContext,
  headers: Record<string, string>,
  seeded: Seed,
  name: string,
  eans: string[],
) {
  return create(request, headers, "/api/articles", {
    name,
    vendorId: seeded.vendorId,
    categoryId: seeded.categoryId,
    buyingPrice: 3.98,
    sellingPrice: 9.9,
    eans,
    mainEan: eans[0] ?? null,
  });
}

/** Deletes a resource if it still exists; reads its current ETag first (If-Match). */
async function remove(request: APIRequestContext, headers: Record<string, string>, path: string) {
  const current = await request.get(path, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(path, { headers: { ...headers, "If-Match": etag } });
}

/** Removes what the seed created; articles first. A vendor in a finalized delivery stays (the API refuses it). */
async function cleanUp(request: APIRequestContext, seeded: Seed) {
  const headers = await adminHeaders(request);
  const articles = (await (
    await request.get(`/api/articles?vendorId=${seeded.vendorId}&status=all`, { headers })
  ).json()) as { items: { id: string }[] };
  for (const article of articles.items) {
    await remove(request, headers, `/api/articles/${article.id}`);
  }
  await remove(request, headers, `/api/categories/${seeded.categoryId}`);
  await remove(request, headers, `/api/vendors/${seeded.vendorId}`);
  await remove(request, headers, `/api/proceeds-accounts/${seeded.accountId}`);
  await remove(request, headers, `/api/tax-rates/${seeded.rateId}`);
}

/** Sets what the fake connector answers next (`offline` or `ok`). */
async function setPrinter(request: APIRequestContext, state: "offline" | "ok") {
  const headers = await adminHeaders(request);
  const response = await request.post("/api/test/label-printer", { headers, data: { state } });
  expect(response.status(), "/api/test/label-printer").toBe(200);
}

/** The jobs the fake connector recorded, in order; each job lists its labels with EAN and price. */
async function recordedJobs(request: APIRequestContext) {
  const headers = await adminHeaders(request);
  const response = await request.get("/api/test/label-jobs", { headers });
  expect(response.status(), "/api/test/label-jobs").toBe(200);
  return (
    (await response.json()) as {
      jobs: { jobId: string; labels: { ean: string; price: number }[] }[];
    }
  ).jobs;
}

/** The lines of the delivery: a table, on phones a list of cards (both labelled "Artikel dieser Lagerbewegung"). */
const lines = (page: Page) =>
  page
    .getByRole("table", { name: t("stock.lines.caption") })
    .or(page.getByRole("list", { name: t("stock.lines.caption") }));

/** The status bar's message with the given text; the editor's footer is a status as well, so the text picks it. */
const statusBar = (page: Page, text: string) =>
  page.getByRole("status").filter({ hasText: text }).first();

/** The count field of one location of one line. */
const countField = (page: Page, location: string, article: string) =>
  page.getByRole("spinbutton", { name: t("stock.lines.count", { location, article }) });

/** Opens a new delivery with the vendor and both locations; returns the article lookup. */
async function startDelivery(page: Page, seeded: Seed): Promise<Locator> {
  await signInAs(page, "/start/lieferung");
  await chooseSearchable(page.getByRole("combobox", { name: "Lieferant" }), seeded.vendorName);
  for (const name of seeded.locationNames) {
    await page.getByRole("checkbox", { name }).check();
  }
  const lookup = page.getByRole("textbox", { name: LOOKUP });
  await expect(lookup).toBeEnabled();
  return lookup;
}

/** Adds one article by its full name: a text search with one hit, the row chosen with the keyboard. */
async function addArticle(page: Page, lookup: Locator, name: string) {
  await lookup.fill(name);
  await lookup.press("Enter");
  await page
    .getByRole("dialog")
    .getByRole("row", { name: new RegExp(name) })
    .press("Enter");
  await expect(lines(page).getByText(name).first()).toBeVisible();
}

/** Finalizes the open delivery: the confirmation, then "Abschließen" in the alert dialog. */
async function finalizeDelivery(page: Page) {
  await activate(page, page.getByRole("button", { name: "Abschließen" }));
  await activate(page, page.getByRole("alertdialog").getByRole("button", { name: "Abschließen" }));
  await expect(page.getByText(/wurde abgeschlossen\./)).toBeVisible();
}

test.describe("Labels US3: print the labels of a delivery", () => {
  test("6 + 18 gives 24 labels at once, the button names the total, and the printer receives 24 labels", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    const headers = await adminHeaders(request);
    const ean = ean13();
    await createArticle(request, headers, seeded, `${CANDLE} ${tag}`, [ean]);
    try {
      const lookup = await startDelivery(page, seeded);
      await addArticle(page, lookup, `${CANDLE} ${tag}`);
      const name = `${CANDLE} ${tag}`;
      await countField(page, seeded.locationNames[0]!, name).fill("6");
      await countField(page, seeded.locationNames[1]!, name).fill("18");

      const once = page.getByRole("button", { name: new RegExp(`${PRINT_TOTAL(24, name)}$`) });
      await expect(once).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // Keyboard only: the second button prints at once, without a dialog.
      await activate(page, once);
      await expect(statusBar(page, t("labels.sent.other", { count: 24, name }))).toBeVisible();
      await expect(page.getByRole("dialog")).toHaveCount(0);
      await expect(countField(page, seeded.locationNames[0]!, name)).toHaveValue("6");
      await expect(countField(page, seeded.locationNames[1]!, name)).toHaveValue("18");

      const printed = (await recordedJobs(request))
        .flatMap((job) => job.labels)
        .filter((label) => label.ean === ean);
      expect(printed).toHaveLength(24);
      await expectNoAxeViolations(page);
    } finally {
      await cleanUp(request, seeded);
    }
  });

  test("a decimal total of 2,5 opens the dialog prefilled with 3 and the rounding hint, and prints nothing yet", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    const headers = await adminHeaders(request);
    const name = `${CANDLE} ${tag}`;
    await createArticle(request, headers, seeded, name, [ean13()]);
    try {
      const lookup = await startDelivery(page, seeded);
      await addArticle(page, lookup, name);
      const regal = countField(page, seeded.locationNames[0]!, name);
      await regal.fill("2,5");
      await regal.press("Tab");
      await activate(
        page,
        page.getByRole("alertdialog").getByRole("button", { name: "Übernehmen" }),
      );

      const rounded = page.getByRole("button", { name: new RegExp(`^${PRINT_TOTAL(3, name)}$`) });
      await activate(page, rounded);

      const dialog = page.getByRole("dialog", { name: t("labels.dialog.title") });
      await expect(dialog.getByRole("textbox", { name: t("labels.dialog.count") })).toHaveValue(
        "3",
      );
      await expect(dialog.getByText(ROUNDED)).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);
      await page.keyboard.press("Escape");
      await expect(dialog).toBeHidden();
    } finally {
      await cleanUp(request, seeded);
    }
  });

  test("a total of 60 opens the dialog with the limit message", async ({ page, request }) => {
    const seeded = await seed(request);
    const headers = await adminHeaders(request);
    const name = `${CANDLE} ${tag}`;
    await createArticle(request, headers, seeded, name, [ean13()]);
    try {
      const lookup = await startDelivery(page, seeded);
      await addArticle(page, lookup, name);
      await countField(page, seeded.locationNames[0]!, name).fill("40");
      await countField(page, seeded.locationNames[1]!, name).fill("20");

      await activate(
        page,
        page.getByRole("button", { name: new RegExp(`${PRINT_TOTAL(60, name)}$`) }),
      );

      const dialog = page.getByRole("dialog", { name: t("labels.dialog.title") });
      await expect(dialog.getByText(LIMIT)).toBeVisible();
      await expect(dialog.getByRole("textbox", { name: t("labels.dialog.count") })).toHaveValue(
        "60",
      );
      await expectNoAxeViolations(page);
    } finally {
      await cleanUp(request, seeded);
    }
  });

  test("an article without a main EAN has both buttons disabled with the visible hint", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    const headers = await adminHeaders(request);
    const name = `${PAPER} ${tag}`;
    await createArticle(request, headers, seeded, name, []);
    try {
      const lookup = await startDelivery(page, seeded);
      await addArticle(page, lookup, name);
      await countField(page, seeded.locationNames[0]!, name).fill("4");

      const first = page.getByRole("button", { name: PRINT_LINE(name) });
      const second = page.getByRole("button", { name: new RegExp(`${PRINT_TOTAL(4, name)}$`) });
      for (const button of [first, second]) {
        await expect(button).toHaveAttribute("aria-disabled", "true");
      }
      await expect(page.getByText(NO_EAN).first()).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // Enter on a disabled button opens nothing.
      await activate(page, first);
      await expect(page.getByRole("dialog", { name: t("labels.dialog.title") })).toHaveCount(0);
    } finally {
      await cleanUp(request, seeded);
    }
  });

  test("@printer-state a failed print reports the printer reason in the status bar and leaves the delivery and its counts unchanged", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    const headers = await adminHeaders(request);
    const name = `${CANDLE} ${tag}`;
    await createArticle(request, headers, seeded, name, [ean13()]);
    try {
      const lookup = await startDelivery(page, seeded);
      await addArticle(page, lookup, name);
      await countField(page, seeded.locationNames[0]!, name).fill("6");
      await countField(page, seeded.locationNames[1]!, name).fill("18");
      await expect(page.getByText(t("stock.autosave.saved"), { exact: true })).toBeVisible();

      await setPrinter(request, "offline");
      await activate(
        page,
        page.getByRole("button", { name: new RegExp(`${PRINT_TOTAL(24, name)}$`) }),
      );

      // Errors are announced as an alert (successes as a status).
      await expect(
        page
          .getByRole("alert")
          .filter({ hasText: `„${name}“: ${t("labels.failed", { reason: "" })}${NOT_REACHABLE}` }),
      ).toBeVisible();
      await expect(countField(page, seeded.locationNames[0]!, name)).toHaveValue("6");
      await expect(countField(page, seeded.locationNames[1]!, name)).toHaveValue("18");
      // Retry is possible: the buttons are available again.
      await expect(page.getByRole("button", { name: PRINT_LINE(name) })).not.toHaveAttribute(
        "aria-disabled",
        "true",
      );
      await expectNoAxeViolations(page);
    } finally {
      await setPrinter(request, "ok");
      await cleanUp(request, seeded);
    }
  });

  test("a finalized delivery prints all lines in one job in line order; a count of 0 skips its line", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    const headers = await adminHeaders(request);
    // Six lines with a line total each; the sixth is set to 0 in the dialog, so five articles carry 48 labels.
    const totals = [10, 10, 10, 10, 8, 5];
    const articles = [
      `Stumpen ${tag}`,
      `Stab ${tag}`,
      `Teelicht ${tag}`,
      `Kugel ${tag}`,
      `Tafel ${tag}`,
      `Schale ${tag}`,
    ];
    const eans = articles.map(() => ean13());
    for (let index = 0; index < articles.length; index++) {
      await createArticle(request, headers, seeded, articles[index]!, [eans[index]!]);
    }
    try {
      const lookup = await startDelivery(page, seeded);
      for (let index = 0; index < articles.length; index++) {
        await addArticle(page, lookup, articles[index]!);
        await countField(page, seeded.locationNames[0]!, articles[index]!).fill(
          String(totals[index]),
        );
      }
      await finalizeDelivery(page);
      await expectNoAxeViolations(page);

      // The finalized page: one action for all labels; the dialog lists the lines in line order.
      const printAll = page.getByRole("button", { name: t("labels.bulk.action") });
      // The button stays disabled until the printer list has loaded and shows a connected printer.
      await expect(printAll).toBeEnabled();
      await activate(page, printAll);
      const dialog = page.getByRole("dialog", { name: t("labels.bulk.title") });
      await expect(dialog).toBeVisible();
      for (const name of articles) {
        await expect(
          dialog.getByRole("textbox", { name: t("labels.bulk.field", { name }) }),
        ).toHaveValue(String(totals[articles.indexOf(name)]));
      }
      await dialog
        .getByRole("textbox", { name: t("labels.bulk.field", { name: articles[5]! }) })
        .fill("0");
      await expect(dialog.getByRole("status")).toContainText(
        t("labels.bulk.total", { labels: 48, articles: 5 }),
      );
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      await activate(page, dialog.getByRole("button", { name: t("labels.print") }));
      await expect(
        statusBar(
          page,
          t("labels.bulk.sentTo", { labels: 48, articles: 5, printer: SHARED_PRINTER_NAME }),
        ),
      ).toBeVisible();

      // One job holds the labels of this delivery, in line order; the skipped line has none.
      const expected = articles
        .slice(0, 5)
        .flatMap((_, index) => Array<string>(totals[index]!).fill(eans[index]!));
      const jobs = (await recordedJobs(request)).filter((job) =>
        job.labels.some((label) => eans.includes(label.ean)),
      );
      expect(jobs).toHaveLength(1);
      expect(jobs[0]!.labels.map((label) => label.ean)).toEqual(expected);
    } finally {
      await cleanUp(request, seeded);
    }
  });
});
