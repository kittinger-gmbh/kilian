import { createTaxRate, freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";
import { chooseSearchable } from "./searchableSelect";

// Feature 007, US6 (spec US6; quickstart scenarios 7, 8 and 8a; T064): close, reopen with the revaluation warning,
// close again, book the differences with the negative-stock warning, the movement list entry, the frozen evaluation,
// the missing reopen action and the "Negativer Bestand" filter of the article list. Runs against the E2E container
// with the test-auth adapter (research R15), once per project (phone 360x740, desktop 1280x800), so each axe check and
// horizontal overflow check runs at both widths. The persona comes from `?as=user|admin`. Everything is seeded through
// the API with a per-run suffix; runs with entries cannot be deleted, so runs and articles stay behind (as in the other
// inventory specs). The texts without a key are the binding German texts of contracts/ui-routes.md.
//
// Seed. Movements cannot be back-dated, so every finalized movement lies after the Stichzeitpunkt of a run dated the
// day before yesterday. The negative-stock warning needs a count below the stock at that cutoff, so the stock at the
// cutoff is seeded by an earlier run: "Laden" for a Stichtag ten days back counts 3 × D and is booked (the correction
// lies before the journey run's cutoff). The journey run ("Laden", the day before yesterday) counts A 3, D 2 and B 1.
// Today, after the close, a transfer of 3 × D from "Laden" to "Keller" is finalized: D at the cutoff is 3, the count 2
// makes −1 by the booking, the transfer makes −3 later, so the lowest stock is −1.

let suffix = newSuffix();
// Every test gets its own suffix: vendor, category, location and account names are unique in the database.
test.beforeEach(() => {
  suffix = newSuffix();
});

function newSuffix() {
  return `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;
}

/** The close button: "Inventur schließen" on the evaluation page; the run header names it "Schließen" (both accepted). */
const CLOSE = /^(Inventur )?schließen$/i;

/** `yyyy-MM-dd` of the day `days` days before today, in the browser's time zone. */
function isoDaysAgo(days: number): string {
  const date = new Date();
  date.setDate(date.getDate() - days);
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/** `dd.MM.yyyy` of a `yyyy-MM-dd` day. */
const deDate = (iso: string) => iso.split("-").reverse().join(".");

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

async function signInAs(page: Page, path: string, persona: "admin" | "user" = "user") {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText("Wird geladen …")).toHaveCount(0);
}

async function expectNoAxeViolations(page: Page) {
  // Wait for running animations (the status bar fades in and the dialogs open) so axe never measures a half-transparent colour.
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

/** Writes the draft's document and finalizes the movement (If-Match with the ETags as they come). */
async function finalize(
  request: APIRequestContext,
  headers: Record<string, string>,
  movement: { id: string; etag: string },
  document: unknown,
) {
  const saved = await request.put(`/api/stock-movements/${movement.id}`, {
    headers: { ...headers, "If-Match": movement.etag },
    data: document,
  });
  expect(saved.status(), "draft").toBe(200);
  const finalized = await request.post(`/api/stock-movements/${movement.id}/finalize`, {
    headers: { ...headers, "If-Match": saved.headers()["etag"] ?? "" },
  });
  expect(finalized.status(), "finalize").toBe(200);
}

interface SeededArticle {
  id: string;
  name: string;
  ean: string;
}

interface Journey {
  locationIds: { laden: string; keller: string };
  laden: string;
  keller: string;
  runId: string;
  inventoryDate: string;
  a: SeededArticle;
  b: SeededArticle;
  d: SeededArticle;
  vendorId: string;
  categoryId: string;
}

test.describe("Inventory US6: close, reopen, book", () => {
  test("the journey from close to the booked result, the movement list and the negative stock filter", async ({
    page,
    request,
  }) => {
    const headers = await adminHeaders(request);

    // ---- Seed --------------------------------------------------------------------------------------------------
    const rate = await createTaxRate(request, headers);
    // The proceeds account numbers are shared with parallel tests: retry on a clash.
    let account: { id: string } | undefined;
    for (let attempt = 0; attempt < 30 && !account; attempt++) {
      const accountNumber = await freeAccountNumber(request, headers);
      const response = await request.post("/api/proceeds-accounts", {
        headers,
        data: {
          accountNumber,
          name: `E2E Erlöse Journey ${accountNumber}-${suffix}`,
          taxRateId: rate.id,
        },
      });
      if (response.status() === 201) account = (await response.json()) as { id: string };
      else expect(response.status(), "/api/proceeds-accounts").toBe(409);
    }
    if (!account) throw new Error("no free account number");
    const vendor = await create(request, headers, "/api/vendors", {
      name: `E2E Lieferant Journey ${suffix}`,
      calculationFactor: 2.5,
    });
    const category = await create(request, headers, "/api/categories", {
      name: `E2E Kategorie Journey ${suffix}`,
      proceedsAccountId: account.id,
    });
    const laden = await create(request, headers, "/api/stock-locations", {
      name: `E2E Laden Journey ${suffix}`,
    });
    const keller = await create(request, headers, "/api/stock-locations", {
      name: `E2E Keller Journey ${suffix}`,
    });

    const articles: SeededArticle[] = [];
    for (const [key, buyingPrice] of [
      ["A", 4.2],
      ["B", 3],
      ["D", 2],
    ] as const) {
      const name = `E2E Journey ${key} ${suffix}`;
      const ean = randomEan();
      const article = await create(request, headers, "/api/articles", {
        name,
        vendorId: vendor.id,
        categoryId: category.id,
        buyingPrice,
        sellingPrice: 10,
        eans: [ean],
        generateCustomEan: false,
      });
      articles.push({ id: article.id, name, ean });
    }
    const [a, b, d] = articles as [SeededArticle, SeededArticle, SeededArticle];
    const journeyNames = {
      laden: `E2E Laden Journey ${suffix}`,
      keller: `E2E Keller Journey ${suffix}`,
    };

    // Stock at the cutoff: an earlier run for "Laden" (ten days back) counts 3 × D and is closed and booked through the API.
    const earlierDate = isoDaysAgo(10);
    const earlier = await create(request, headers, "/api/inventory-runs", {
      locationId: laden.id,
      inventoryDate: earlierDate,
    });
    await create(request, headers, `/api/inventory-runs/${earlier.id}/entries`, {
      id: crypto.randomUUID(),
      articleId: d.id,
      quantity: 3,
      valuation: 2,
    });
    const earlierClosed = await request.post(`/api/inventory-runs/${earlier.id}/close`, {
      headers: { ...headers, "If-Match": earlier.etag },
    });
    expect(earlierClosed.status(), "close earlier run").toBe(200);
    const earlierPreview = (await (
      await request.get(`/api/inventory-runs/${earlier.id}/booking-preview`, { headers })
    ).json()) as { articleCount: number; valueChange: number };
    const earlierBooked = await request.post(`/api/inventory-runs/${earlier.id}/book`, {
      headers: { ...headers, "If-Match": earlierClosed.headers()["etag"] ?? "" },
      data: {
        expectedArticleCount: earlierPreview.articleCount,
        expectedValueChange: earlierPreview.valueChange,
      },
    });
    expect(earlierBooked.status(), "book earlier run").toBe(200);

    // The journey run: A 3 (no stock), D 2 (stock 3 at the cutoff), B 1 (no stock).
    const inventoryDate = isoDaysAgo(2);
    const run = await create(request, headers, "/api/inventory-runs", {
      locationId: laden.id,
      inventoryDate,
    });
    for (const [article, quantity, valuation] of [
      [a, 3, 4.2],
      [b, 1, 3],
      [d, 2, 2],
    ] as const) {
      await create(request, headers, `/api/inventory-runs/${run.id}/entries`, {
        id: crypto.randomUUID(),
        articleId: article.id,
        quantity,
        valuation,
      });
    }
    const journey: Journey = {
      locationIds: { laden: laden.id, keller: keller.id },
      laden: journeyNames.laden,
      keller: journeyNames.keller,
      runId: run.id,
      inventoryDate,
      a,
      b,
      d,
      vendorId: vendor.id,
      categoryId: category.id,
    };
    const runName = `Inventur ${journey.laden} zum ${deDate(inventoryDate)}`;
    // The time is the browser's local clock (formatTime): 23:59 in Berlin, 22:59 in a UTC browser. Only the date is fixed.
    const cutoffLink = new RegExp(
      `^Zur Korrektur vom ${deDate(inventoryDate).replace(/\./g, "\\.")}, \\d{2}:\\d{2}$`,
    );
    const evaluationPath = `/inventur/${journey.runId}/auswertung`;

    // ---- Scenario 7a: close as Admin ----------------------------------------------------------------------------
    await test.step("close the run as Admin", async () => {
      await signInAs(page, evaluationPath, "admin");
      await expect(page.getByRole("heading", { level: 1, name: runName })).toBeVisible();
      await page.getByRole("button", { name: CLOSE }).click();
      const dialog = page.getByRole("alertdialog");
      await expect(dialog.getByText(`${runName} schließen?`)).toBeVisible();
      await expect(dialog).toContainText(
        "Danach kann nicht mehr gezählt werden, bis die Inventur wieder geöffnet wird.",
      );
      await dialog.getByRole("button", { name: "Schließen", exact: true }).click();
      await expect(page.getByText(`${runName} geschlossen.`)).toBeVisible();
      await expect(page.getByText("Geschlossen", { exact: true })).toBeVisible();
    });

    // After closing: a transfer of 3 × D out of "Laden" is finalized (after the cutoff, so the counts stay).
    await test.step("finalize a transfer out of Laden after the close", async () => {
      const transfer = await create(request, headers, "/api/stock-movements", {
        type: "transfer",
        lines: [],
      });
      await finalize(request, headers, transfer, {
        sourceLocationId: laden.id,
        destinationLocationId: keller.id,
        lines: [{ id: crypto.randomUUID(), articleId: d.id, quantity: 3 }],
      });
    });

    // ---- Scenario 7b: reopen with the revaluation warning -------------------------------------------------------
    await test.step("change B's Bewertung while closed (as the article form would)", async () => {
      const current = await request.get(`/api/articles/${b.id}`, { headers });
      const etag = current.headers()["etag"] ?? "";
      const saved = await request.put(`/api/articles/${b.id}`, {
        headers: { ...headers, "If-Match": etag },
        data: {
          name: b.name,
          vendorId: journey.vendorId,
          categoryId: journey.categoryId,
          buyingPrice: 3,
          sellingPrice: 10,
          eans: [b.ean],
          valuation: 2.5,
        },
      });
      expect(saved.status(), "article valuation").toBe(200);
    });

    await test.step("reopen shows the revaluation warning and the entry changes", async () => {
      await signInAs(page, evaluationPath, "admin");
      await page.getByRole("button", { name: "Wieder öffnen" }).click();
      const dialog = page.getByRole("alertdialog");
      await expect(
        dialog.getByText(
          "Beim Wiederöffnen werden die Bewertungen folgender Artikel aktualisiert:",
        ),
      ).toBeVisible();
      await expect(
        dialog.getByText(new RegExp(`${b.name}: 3,00\\s€ → 2,50\\s€ \\(1 Eintrag\\)`)),
      ).toBeVisible();
      await dialog.getByRole("button", { name: "Wieder öffnen" }).click();
      await expect(page.getByText(`${runName} wieder geöffnet.`)).toBeVisible();
      await expect(page.getByText("Offen", { exact: true })).toBeVisible();
      await expect(page.getByRole("button", { name: CLOSE })).toBeEnabled();
    });

    // ---- Scenario 7c: close again; the next reopen has nothing to revalue ----------------------------------------
    await test.step("close again and cancel a reopen without a warning", async () => {
      await page.getByRole("button", { name: CLOSE }).click();
      await page
        .getByRole("alertdialog")
        .getByRole("button", { name: "Schließen", exact: true })
        .click();
      await expect(page.getByText(`${runName} geschlossen.`)).toBeVisible();

      await page.getByRole("button", { name: "Wieder öffnen" }).click();
      const dialog = page.getByRole("alertdialog");
      await expect(dialog.getByText("Beim Wiederöffnen werden die Bewertungen")).toHaveCount(0);
      await dialog.getByRole("button", { name: "Abbrechen" }).click();
      await expect(page.getByRole("alertdialog")).toHaveCount(0);
    });

    // ---- Scenario 8: book -------------------------------------------------------------------------------------
    await test.step("book the differences with the count and the negative-stock warning", async () => {
      await page.getByRole("button", { name: "Differenzen ausbuchen" }).click();
      const dialog = page.getByRole("alertdialog");
      // A +3 × 4,20 €, D −1 × 2,00 €, B +1 × 2,50 €: three articles, +13,10 €.
      await expect(
        dialog.getByText("3 Artikel werden korrigiert. Der Bestandswert ändert sich um +13,10 €."),
      ).toBeVisible();
      await expect(
        dialog.getByText("Danach kann die Inventur nicht mehr geöffnet werden."),
      ).toBeVisible();
      await expect(
        dialog.getByText(
          `Bei folgenden Artikeln wird der Bestand in „${journey.laden}“ durch spätere Bewegungen negativ:`,
        ),
      ).toBeVisible();
      await expect(dialog.getByText(`${d.name}: niedrigster Bestand −1`)).toBeVisible();
      await expectNoAxeViolations(page);
      await expectNoHorizontalScroll(page);

      await dialog.getByRole("button", { name: "Differenzen ausbuchen" }).click();
      await expect(page.getByText("Differenzen ausgebucht: 3 Artikel korrigiert.")).toBeVisible();
      await expect(page.getByText("Ausgebucht", { exact: true })).toBeVisible();
    });

    // ---- Scenario 8, the booked page: frozen columns, no reopen action -----------------------------------------
    const correctionLink = page.getByRole("link", { name: cutoffLink });
    await expect(correctionLink).toBeVisible();
    const correctionHref = await correctionLink.getAttribute("href");
    expect(correctionHref, "correction link").toBeTruthy();

    await test.step("the booked evaluation is frozen and has the booking columns", async () => {
      await signInAs(page, evaluationPath, "admin");
      await expect(page.getByRole("heading", { level: 1, name: runName })).toBeVisible();
      const columns = (await page.locator("table thead th").allTextContents()).map((text) =>
        text.trim(),
      );
      expect(columns).toEqual(expect.arrayContaining(["Bestand alt", "Bestand neu", "Korrektur"]));
      await expect(page.getByRole("button", { name: "Wieder öffnen" })).toHaveCount(0);
      await expect(page.getByRole("button", { name: "Differenzen ausbuchen" })).toHaveCount(0);
      await expect(page.getByRole("button", { name: CLOSE })).toHaveCount(0);

      // Renaming and revaluing A after the booking changes nothing in the frozen result.
      const current = await request.get(`/api/articles/${a.id}`, { headers });
      const renamed = await request.put(`/api/articles/${a.id}`, {
        headers: { ...headers, "If-Match": current.headers()["etag"] ?? "" },
        data: {
          name: `${a.name} umbenannt`,
          vendorId: journey.vendorId,
          categoryId: journey.categoryId,
          buyingPrice: 4.2,
          sellingPrice: 10,
          eans: [a.ean],
          valuation: 9.99,
        },
      });
      expect(renamed.status(), "rename A").toBe(200);
      await page.reload();
      await expect(page.getByText("Wird geladen …")).toHaveCount(0);

      const rowOf = (name: string): Locator =>
        page.locator("table tbody tr").filter({ hasText: name });
      await expect(rowOf(a.name)).toBeVisible();
      await expect(page.getByText(`${a.name} umbenannt`)).toHaveCount(0);
      await expect(rowOf(a.name)).toContainText("4,20");
      await expect(rowOf(d.name)).toContainText("−1");
      await expect(rowOf(b.name)).toContainText("+1");
      await expectNoAxeViolations(page);
      await expectNoHorizontalScroll(page);
    });

    await test.step("the API refuses a reopen of the booked run", async () => {
      const current = await request.get(`/api/inventory-runs/${journey.runId}`, { headers });
      const refused = await request.post(`/api/inventory-runs/${journey.runId}/reopen`, {
        headers: { ...headers, "If-Match": current.headers()["etag"] ?? "" },
      });
      expect(refused.status()).toBe(409);
      expect(await refused.json()).toMatchObject({ code: "booked" });
    });

    // ---- Scenario 8: the movement list entry ------------------------------------------------------------------
    await test.step("the movement list names the booking Korrektur vom {Stichzeitpunkt}", async () => {
      // Filtered to the journey's location: the list holds only this test's movements.
      await page.goto(`/start/lagerbewegungen?from=location:${journey.locationIds.laden}&as=admin`);
      await expect(page.getByText("Wird geladen …")).toHaveCount(0);
      const entry = page.getByRole("link", {
        name: new RegExp(
          `^Korrektur vom ${deDate(inventoryDate).replace(/\./g, "\\.")}, \\d{2}:\\d{2} ansehen$`,
        ),
      });
      await expect(entry).toBeVisible();
      expect(await entry.getAttribute("href")).toBe(correctionHref);
      const row = page.locator("tr").filter({ has: entry });
      await expect(row).toContainText("Korrektur");
      await expect(row).toContainText("Inventur");
      await expectNoAxeViolations(page);
      await expectNoHorizontalScroll(page);
    });

    // ---- Scenario 8a: negative stock filter ---------------------------------------------------------------------
    await test.step("a correction of D at Keller to 0 makes D's total negative", async () => {
      const reason = await create(request, headers, "/api/movement-reasons", {
        name: `E2E Bruch Journey ${suffix}`,
      });
      const correction = await create(request, headers, "/api/stock-movements", {
        type: "correction",
        lines: [],
      });
      await finalize(request, headers, correction, {
        reasonId: reason.id,
        locationIds: [journey.locationIds.keller],
        lines: [
          {
            id: crypto.randomUUID(),
            articleId: d.id,
            locationId: journey.locationIds.keller,
            // The transfer put 3 × D into Keller; "new count 0" is the signed change −3 against that base stock.
            quantity: -3,
            enteredAs: "newCount",
            baseStock: 3,
          },
        ],
      });
    });

    await test.step("the article list filters Negativer Bestand and resets it", async () => {
      await signInAs(page, "/artikelverwaltung/artikel", "admin");
      const toggle = page.getByRole("button", { name: "Filter", exact: true });
      if (await toggle.isVisible()) await toggle.click();
      const stock = page.getByRole("combobox", { name: /^(Filter )?Bestand( |$)/ });

      await chooseSearchable(stock, "Negativer Bestand");
      await expect(page).toHaveURL(/stock=negative/);
      await expect(page.locator("table tbody tr").filter({ hasText: d.name })).toBeVisible();
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // D is neither "Mit Bestand" nor "Ohne Bestand".
      await chooseSearchable(stock, "Mit Bestand");
      await expect(page.locator("table tbody tr").filter({ hasText: d.name })).toHaveCount(0);
      await chooseSearchable(stock, "Ohne Bestand");
      await expect(page.locator("table tbody tr").filter({ hasText: d.name })).toHaveCount(0);

      // The filter row stays open on phones once it has been opened above.
      await page.getByRole("button", { name: "Filter zurücksetzen" }).click();
      await expect(page).not.toHaveURL(/stock=/);
    });
  });
});
