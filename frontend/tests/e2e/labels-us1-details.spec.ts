import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";
import { createTaxRate } from "./support/accounts";
import { ensureSharedDefaultPrinter, SHARED_PRINTER_NAME } from "./support/printers";

import { t } from "../../src/i18n/de";

// US1 of feature 006 (label printing): a User prints the labels of one article from its details page. The quantity
// dialog reads the article (name, main EAN, price), refuses counts outside 1–50, sends the labels, and the status bar
// confirms them. The printer is the in-process fake connector of the E2E mode (`LabelPrinting__Relay=Test`): its
// decoded labels are read at `GET /api/test/label-jobs`, and `POST /api/test/label-printer {state}` makes it answer
// `offline`, `paused`, `noResult` or `ok`. Keyboard only, axe at every step; runs once per project (phone 360x740,
// desktop 1280x800). Set-up and clean-up go through the API as Admin. The phone and desktop projects run in parallel,
// so the article has an EAN of its own per run (a duplicate EAN would answer 409).

/** A valid EAN-13 of its own: the article's main EAN, and the EAN the recorded labels are asserted against. */
function ean13(): string {
  const body = `${Math.floor(Math.random() * 1e12)}`.padStart(12, "0");
  const sum = [...body].reduce(
    (total, digit, index) => total + Number(digit) * (index % 2 === 0 ? 1 : 3),
    0,
  );
  return body + ((10 - (sum % 10)) % 10);
}
const EAN = ean13();
/** The EAN as the details page shows it: 4 006381 333931. */
const EAN_DISPLAY = `${EAN[0]} ${EAN.slice(1, 7)} ${EAN.slice(7)}`;
const NAME = "Stumpenkerze rot";
const PRICE = "€ 9,90";
/** The label price as the fake connector records it (the snapshot price, a JSON number). */
const PRICE_NUMBER = 9.9;
const tag = `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;

const PRINT_ACTION = `Etiketten drucken für „${NAME}“`;
const NO_EAN = "Für Etiketten wird eine EAN benötigt.";
const NOT_REACHABLE = "Der Etikettendrucker ist nicht erreichbar";
const RANGE_ERROR = "Bitte geben Sie eine ganze Zahl von 1 bis 50 ein.";

/** One label as the fake connector records it (the fields the journey asserts). */
interface RecordedLabel {
  ean: string;
  price: number;
}
/** The shape `GET /api/test/label-jobs` answers with; the fake connector (T042) defines the real one. */
interface LabelJobs {
  jobs: { jobId: string; labels: RecordedLabel[] }[];
}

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

/** Deletes a resource if it still exists; reads its current ETag first (If-Match). */
async function remove(request: APIRequestContext, headers: Record<string, string>, path: string) {
  const current = await request.get(path, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(path, { headers: { ...headers, "If-Match": etag } });
}

interface Seed {
  vendorId: string;
  categoryId: string;
  accountId: string;
  rateId: string;
}

async function seed(request: APIRequestContext): Promise<Seed> {
  // Feature 011: the labels print through the shared connected default printer (its recorded labels are read per EAN).
  await ensureSharedDefaultPrinter(request);
  const headers = await adminHeaders(request);
  const rate = await createTaxRate(request, headers);
  // The account numbers are shared with parallel tests and earlier runs: draw again on a clash.
  let account: { id: string } | undefined;
  for (let attempt = 0; attempt < 30 && !account; attempt++) {
    const response = await request.post("/api/proceeds-accounts", {
      headers,
      data: {
        accountNumber: 4000 + Math.floor(Math.random() * 1000),
        name: `E2E Erlöse Etiketten ${tag} ${attempt}`,
        taxRateId: rate.id,
      },
    });
    if (response.status() === 201) account = (await response.json()) as { id: string };
    else expect(response.status(), "/api/proceeds-accounts").toBe(409);
  }
  if (!account) throw new Error("no free account number");
  const vendor = await create(request, headers, "/api/vendors", {
    name: `Dekowelt ${tag}`,
    calculationFactor: 2.5,
  });
  const category = await create(request, headers, "/api/categories", {
    name: `Kerzen ${tag}`,
    proceedsAccountId: account.id,
  });
  return {
    vendorId: vendor.id,
    categoryId: category.id,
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

/** Removes the articles of the test, then the seed; a vendor in use stays (the API refuses it). */
async function cleanUp(request: APIRequestContext, seeded: Seed, articleIds: string[]) {
  const headers = await adminHeaders(request);
  for (const id of articleIds) {
    await remove(request, headers, `/api/articles/${id}`);
  }
  await remove(request, headers, `/api/categories/${seeded.categoryId}`);
  await remove(request, headers, `/api/vendors/${seeded.vendorId}`);
  await remove(request, headers, `/api/proceeds-accounts/${seeded.accountId}`);
  await remove(request, headers, `/api/tax-rates/${seeded.rateId}`);
}

/** Sets what the fake connector answers next (`offline`, `paused`, `noResult` or `ok`). */
async function setPrinter(
  request: APIRequestContext,
  state: "offline" | "paused" | "noResult" | "ok",
) {
  const headers = await adminHeaders(request);
  const response = await request.post("/api/test/label-printer", { headers, data: { state } });
  expect(response.status(), "/api/test/label-printer").toBe(200);
}

/** The labels the fake connector recorded for one EAN, over all jobs. */
async function recordedLabels(request: APIRequestContext, ean: string): Promise<RecordedLabel[]> {
  const headers = await adminHeaders(request);
  const response = await request.get("/api/test/label-jobs", { headers });
  expect(response.status(), "/api/test/label-jobs").toBe(200);
  const jobs = (await response.json()) as LabelJobs;
  return jobs.jobs.flatMap((job) => job.labels).filter((label) => label.ean === ean);
}

/** The details page of one article. */
const detailsPath = (id: string) => `/artikelverwaltung/artikel/${id}`;

/** Focuses the print action and presses Enter: the keyboard journey to the dialog. */
async function openPrintDialogByKeyboard(page: Page) {
  const action = page.getByRole("button", { name: PRINT_ACTION });
  await action.focus();
  await page.keyboard.press("Enter");
  return page.getByRole("dialog", { name: t("labels.dialog.title") });
}

test.describe("Labels US1: print the labels of an article from its details page", () => {
  test("a User prints three labels by keyboard, the status bar confirms them and the printer receives them", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    const headers = await adminHeaders(request);
    const article = await createArticle(request, headers, seeded, NAME, [EAN]);
    try {
      await signInAs(page, detailsPath(article.id));
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // Keyboard only: Tab to the print action of the header, Enter opens the quantity dialog.
      const dialog = await openPrintDialogByKeyboard(page);
      const count = dialog.getByRole("textbox", { name: t("labels.dialog.count") });
      await expect(dialog.getByText(`Haupt-EAN: ${EAN_DISPLAY}`)).toBeVisible();
      await expect(dialog.getByText(`Preis auf dem Etikett: ${PRICE}`)).toBeVisible();
      await expect(count).toBeFocused();
      await expect(count).toHaveValue("1");
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // Invalid counts are refused at the field and the dialog stays open.
      for (const invalid of ["0", "51", "2,5"]) {
        await page.keyboard.press("ControlOrMeta+A");
        await page.keyboard.type(invalid);
        await page.keyboard.press("Enter");
        await expect(dialog.getByRole("alert")).toHaveText(RANGE_ERROR);
        await expect(count).toHaveAttribute("aria-invalid", "true");
        await expect(dialog).toBeVisible();
      }

      // A valid count: three labels, Enter confirms, the dialog closes and the status bar confirms.
      await page.keyboard.press("ControlOrMeta+A");
      await page.keyboard.type("3");
      await page.keyboard.press("Enter");
      await expect(dialog).toBeHidden();
      await expect(page.getByRole("status")).toContainText(
        `3 Etiketten für „Stumpenkerze rot“ auf „${SHARED_PRINTER_NAME}“ gedruckt.`,
      );
      await expect(page.getByRole("button", { name: PRINT_ACTION })).toBeFocused();

      // The fake connector holds the three labels with the EAN and the label price.
      const labels = await recordedLabels(request, EAN);
      expect(labels).toHaveLength(3);
      for (const label of labels) {
        expect(label.price).toBe(PRICE_NUMBER);
      }
      await expectNoAxeViolations(page);
    } finally {
      await cleanUp(request, seeded, [article.id]);
    }
  });

  test("@printer-state an offline printer keeps the dialog open with the reason, and an article without EAN shows the hint", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    const headers = await adminHeaders(request);
    const withEan = await createArticle(request, headers, seeded, NAME, [EAN]);
    const withoutEan = await createArticle(request, headers, seeded, `Ohne EAN ${tag}`, []);
    try {
      // The printer is offline: the dialog reports the reason and stays open with the count.
      await setPrinter(request, "offline");
      await signInAs(page, detailsPath(withEan.id));
      const dialog = await openPrintDialogByKeyboard(page);
      // "Drucken" stays disabled until the article is loaded, and Enter submits nothing before that.
      await expect(dialog.getByText(`Haupt-EAN: ${EAN_DISPLAY}`)).toBeVisible();
      await expect(dialog.getByRole("textbox", { name: t("labels.dialog.count") })).toBeFocused();
      await page.keyboard.press("ControlOrMeta+A");
      await page.keyboard.type("3");
      await page.keyboard.press("Enter");
      await expect(dialog.getByRole("alert")).toContainText(NOT_REACHABLE);
      await expect(dialog).toBeVisible();
      await expect(dialog.getByRole("textbox", { name: t("labels.dialog.count") })).toHaveValue(
        "3",
      );
      await expectNoAxeViolations(page);
      await page.keyboard.press("Escape");
      await expect(dialog).toBeHidden();
      await expect(page.getByRole("button", { name: PRINT_ACTION })).toBeFocused();
      await setPrinter(request, "ok");

      // An article without a main EAN: the action is disabled, the hint is shown and no dialog opens.
      await signInAs(page, detailsPath(withoutEan.id));
      const disabled = page.getByRole("button", {
        name: `Etiketten drucken für „Ohne EAN ${tag}“`,
      });
      await expect(disabled).toHaveAttribute("aria-disabled", "true");
      await expect(page.getByText(NO_EAN).first()).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);
      await disabled.focus();
      await page.keyboard.press("Enter");
      await expect(page.getByRole("dialog", { name: t("labels.dialog.title") })).toHaveCount(0);
    } finally {
      await setPrinter(request, "ok");
      await cleanUp(request, seeded, [withEan.id, withoutEan.id]);
    }
  });
});
