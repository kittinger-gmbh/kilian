import { createTaxRate, freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";

// Feature 007, US7 Independent Test: a User counts and receives goods with the phone camera (spec US7). Runs in the
// "camera" project only (playwright.config.ts): Chromium plays the fixture clip fixtures/ean13.y4m, a 10-frame EAN-13
// of 4006381333931, as its camera, and the camera permission is granted. The E2E container with the test-auth adapter
// (research R15) is used; the persona comes from `?as=user|admin`.
//
// The clip carries one fixed EAN, so the article with that EAN is seeded once for the whole file (serial tests) and
// is not removed: entries reference it, and the E2E database must start fresh (a new E2E container) for a new run.
// Everything else (location, run, vendor-scoped names) carries a per-run suffix.

const tag = `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;
const CAMERA_EAN = "4006381333931";
// The fixed EAN exists once per database: after a worker restart beforeAll finds the article of the earlier run and reuses it.
let ARTICLE = `E2E Kamera ${tag}`;

async function signInAs(page: Page, path: string, persona: "admin" | "user" = "user") {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

async function expectNoAxeViolations(page: Page) {
  // Wait for running animations (the status bar fades in, the dialog opens) so axe never measures a half-transparent colour.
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
  return (await response.json()) as { id: string; etag: string };
}

interface Shared {
  vendorName: string;
  categoryId: string;
  articleId: string;
}

/** Vendor, category and the article that the fixture clip shows; created once per file. */
async function seedShared(request: APIRequestContext): Promise<Shared> {
  const headers = await adminHeaders(request);
  const existing = await request.get(`/api/articles?q=${CAMERA_EAN}`, { headers });
  expect(existing.status(), "article lookup").toBe(200);
  const found = (
    (await existing.json()) as {
      items: { id: string; name: string; vendor: { name: string }; category: { id: string } }[];
    }
  ).items[0];
  if (found) {
    ARTICLE = found.name;
    return { vendorName: found.vendor.name, categoryId: found.category.id, articleId: found.id };
  }
  const rate = await createTaxRate(request, headers);
  // The proceeds account numbers are shared with parallel tests: retry on a clash.
  let account: { id: string } | undefined;
  for (let attempt = 0; attempt < 30 && !account; attempt++) {
    const accountNumber = await freeAccountNumber(request, headers);
    const response = await request.post("/api/proceeds-accounts", {
      headers,
      data: {
        accountNumber,
        name: `E2E Erlöse Kamera ${accountNumber}-${tag}`,
        taxRateId: rate.id,
      },
    });
    if (response.status() === 201) account = (await response.json()) as { id: string };
    else expect(response.status(), "/api/proceeds-accounts").toBe(409);
  }
  if (!account) throw new Error("no free account number");
  const vendorName = `E2E Lieferant Kamera ${tag}`;
  const vendor = await create(request, headers, "/api/vendors", {
    name: vendorName,
    calculationFactor: 2.5,
  });
  const category = await create(request, headers, "/api/categories", {
    name: `E2E Kategorie Kamera ${tag}`,
    proceedsAccountId: account.id,
  });
  const article = await create(request, headers, "/api/articles", {
    name: ARTICLE,
    vendorId: vendor.id,
    categoryId: category.id,
    buyingPrice: 3.98,
    sellingPrice: 10,
    eans: [CAMERA_EAN],
    generateCustomEan: false,
  });
  return { vendorName, categoryId: category.id, articleId: article.id };
}

/** A fresh stock location; returns its id and name. */
async function seedLocation(request: APIRequestContext, name: string) {
  const headers = await adminHeaders(request);
  const locationName = `E2E Lager Kamera ${name} ${tag}`;
  const location = await create(request, headers, "/api/stock-locations", { name: locationName });
  return { id: location.id, name: locationName };
}

/** A fresh location with an open run (one run per location and day). */
async function seedRun(request: APIRequestContext, name: string) {
  const headers = await adminHeaders(request);
  const location = await seedLocation(request, name);
  const pad = (n: number) => String(n).padStart(2, "0");
  const now = new Date();
  const inventoryDate = `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
  const run = await create(request, headers, "/api/inventory-runs", {
    locationId: location.id,
    inventoryDate,
  });
  return { runId: run.id, locationName: location.name };
}

/** Opens the camera from the EAN field of an open run. */
async function openCamera(page: Page) {
  await page.getByRole("button", { name: "Mit Kamera scannen" }).click();
  await expect(page.getByRole("dialog", { name: "Kamera-Scanner" })).toBeVisible();
}

test.describe("Inventory US7: camera scan", () => {
  // The fixed EAN exists once per database and beforeAll creates the shared article: one worker runs the whole file.
  test.describe.configure({ mode: "serial" });
  let shared: Shared;

  test.beforeAll(async ({ request }) => {
    shared = await seedShared(request);
  });

  test("Automatikmodus: the camera adds the article once and stays open with the message on top", async ({
    page,
    request,
  }) => {
    const { runId } = await seedRun(request, "Auto");

    await signInAs(page, `/inventur/${runId}`, "user");
    await page.getByRole("checkbox", { name: "Automatikmodus" }).check();
    await openCamera(page);

    // The fake clip holds the code in view; the continuous rule counts it once.
    await expect(page.getByRole("status")).toContainText(`„${ARTICLE}“ +1`, { timeout: 30_000 });
    const dialog = page.getByRole("dialog", { name: "Kamera-Scanner" });
    await expect(dialog).toBeVisible();
    await expect(page.getByRole("row").filter({ hasText: ARTICLE })).toHaveCount(1);

    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    await dialog.getByRole("button", { name: "Kamera schließen" }).click();
    await expect(dialog).toHaveCount(0);
  });

  test("manual mode: the camera closes for the count dialog and opens again after saving", async ({
    page,
    request,
  }) => {
    const { runId } = await seedRun(request, "Manuell");

    await signInAs(page, `/inventur/${runId}`, "user");
    await openCamera(page);

    await expect(page.getByRole("heading", { level: 2, name: ARTICLE })).toBeVisible({
      timeout: 30_000,
    });
    await expect(page.getByRole("dialog", { name: "Kamera-Scanner" })).toHaveCount(0);

    await page.getByRole("textbox", { name: "Anzahl" }).fill("2");
    await page.getByRole("button", { name: "Speichern" }).click();

    await expect(page.getByRole("dialog", { name: "Kamera-Scanner" })).toBeVisible();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);

    // The clip keeps showing the same barcode, so the reopened camera reads it again and the count dialog returns.
    await expect(page.getByRole("heading", { level: 2, name: ARTICLE })).toBeVisible({
      timeout: 30_000,
    });
  });

  test("a delivery: the camera adds the line and focuses its count", async ({ page, request }) => {
    const location = (await seedLocation(request, "Lieferung")).name;
    await signInAs(page, "/start/lieferung");
    await chooseSearchable(page.getByRole("combobox", { name: "Lieferant" }), shared.vendorName);
    await page.getByRole("checkbox", { name: location }).check();

    const lookup = page.getByRole("textbox", {
      name: "Artikel suchen (EAN, Herstellerartikelnummer oder Name)",
    });
    await expect(lookup).toBeEnabled();
    await openCamera(page);

    await expect(page.getByRole("dialog", { name: "Kamera-Scanner" })).toHaveCount(0, {
      timeout: 30_000,
    });
    await expect(
      page.getByRole("spinbutton", { name: `${location}: Menge ${ARTICLE}` }),
    ).toBeFocused();
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test.describe("without camera permission", () => {
    test("a refused camera explains it in German and the field keeps working", async ({
      page,
      request,
    }) => {
      // --use-fake-ui-for-media-stream grants every request, so the refusal is simulated as the browser reports it.
      await page.addInitScript(() => {
        navigator.mediaDevices.getUserMedia = () =>
          Promise.reject(new DOMException("Permission denied", "NotAllowedError"));
      });
      const { runId } = await seedRun(request, "Verweigert");

      await signInAs(page, `/inventur/${runId}`, "user");
      await page.getByRole("button", { name: "Mit Kamera scannen" }).click();

      await expect(page.getByRole("alert").filter({ hasText: "Kamerazugriff" })).toHaveText(
        "Kein Kamerazugriff. Bitte den Zugriff in den Browsereinstellungen erlauben.",
      );
      const field = page.getByRole("textbox", { name: "EAN scannen oder eingeben" });
      await field.focus();
      await page.keyboard.type(CAMERA_EAN);
      await page.keyboard.press("Enter");
      await expect(page.getByRole("heading", { level: 2, name: ARTICLE })).toBeVisible();

      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);
    });
  });
});
