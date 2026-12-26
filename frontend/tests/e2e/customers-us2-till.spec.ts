import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import { CARD_PREFIX } from "../../src/sections/customers/cardNumber";
import {
  posViewports,
  seedCustomer,
  seedDiscountLevel,
  setCustomerActive,
  type SeededCustomer,
} from "./fixtures/customers";
import {
  ean13,
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  expectTouchTargets,
  pairCardTerminal,
  seedPosData,
  type PosSeed,
} from "./posHelpers";
import { watchStatusBar } from "./support/statusBar";

// Quickstart journeys 2 (till, US2), 4a (category flag at the till) and 4b (the day's "Rabatte") of specs/015-customer-management,
// tasks T083. Runs at 360 px (touch), 1024 px (touch) and 1280 px with axe, overflow and touch-target checks. Customers are
// seeded through the API as Admin; the till is driven through the UI, with a keyboard-wedge scan for the card numbers. Names
// carry a random tag: the database persists across runs.
//
// Not observed here: the lock of the customer bar during a card payment (FR-027). The payment step replaces the basket view
// while the card runs, so the bar is not on screen; the reducer lock is covered by the unit tests.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

/** Article EANs of one spec: offsets 2 to 9 of the tag's block (the POS seed uses 0 and 1). */
const articleBlock = (tag: string) => (parseInt(tag, 36) % 400000) * 10;

type Article = { name: string; ean: string; price: number };

interface Till {
  seed: PosSeed;
  tag: string;
  level: { id: string; name: string; percent: number };
  anna: SeededCustomer;
  hundred: Article;
  cent: Article;
  excluded: Article;
  eligible: Article;
  pending: Article;
}

async function createArticle(
  request: APIRequestContext,
  seed: PosSeed,
  name: string,
  offset: number,
  sellingPrice: number,
  categoryId: string,
  tag: string,
): Promise<Article> {
  const ean = ean13(`4006${String(articleBlock(tag) + offset).padStart(8, "0")}`);
  const response = await request.post("/api/articles", {
    headers: seed.headers,
    data: {
      name,
      vendorId: seed.vendorId,
      categoryId,
      buyingPrice: 0.05,
      sellingPrice,
      eans: [ean],
      generateCustomEan: false,
    },
  });
  expect(response.status(), `create article ${name}`).toBe(201);
  return { name, ean, price: sellingPrice };
}

/** Seeds the POS data, a level of 10 %, Anna with that level and the articles of this spec. */
async function seedTill(request: APIRequestContext, tag: string): Promise<Till> {
  const seed = await seedPosData(request, tag);
  const level = await seedDiscountLevel(request, tag, 10);
  const anna = await seedCustomer(request, tag, { discountLevelId: level.id });
  expect(anna.cardNumber, "generated card number").toMatch(new RegExp(`^${CARD_PREFIX}`));

  // A category the till does not give the customer default to (journey 4a, US3 scenario 6).
  const excludedCategory = await request.post("/api/categories", {
    headers: seed.headers,
    data: {
      name: `E2E Ohne Kundenrabatt ${tag}`,
      proceedsAccountId: seed.proceedsAccountId,
      noCustomerDiscount: true,
    },
  });
  expect(excludedCategory.status(), "create the excluded category").toBe(201);
  const excludedCategoryId = ((await excludedCategory.json()) as { id: string }).id;

  return {
    seed,
    tag,
    level,
    anna,
    hundred: await createArticle(request, seed, `E2E Hundert ${tag}`, 2, 100, seed.categoryId, tag),
    cent: await createArticle(request, seed, `E2E Zehntel ${tag}`, 3, 0.1, seed.categoryId, tag),
    excluded: await createArticle(
      request,
      seed,
      `E2E Ohne Rabatt ${tag}`,
      4,
      50,
      excludedCategoryId,
      tag,
    ),
    eligible: await createArticle(
      request,
      seed,
      `E2E Mit Rabatt ${tag}`,
      5,
      50,
      seed.categoryId,
      tag,
    ),
    pending: await createArticle(request, seed, `E2E Karte ${tag}`, 6, 1.1, seed.categoryId, tag),
  };
}

async function signInAs(page: Page, path: string) {
  await page.goto(`${path}?as=user`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });

/** Types a scan or a text and presses Enter, as the scanner does. */
async function scan(page: Page, input: string) {
  await scanField(page).fill(input);
  await scanField(page).press("Enter");
}

const basketLines = (page: Page) => page.getByTestId("basket-line");
const line = (page: Page, article: Article) => basketLines(page).filter({ hasText: article.name });

/** A figure of the receipt page: the term and its definition are separate elements. */
const receiptFigure = (page: Page, term: RegExp) =>
  page.locator("dt", { hasText: term }).locator("xpath=following-sibling::dd[1]");

/** The totals block: the term and its definition are separate elements. */
const totals = (page: Page) => page.getByRole("region", { name: t("pos.sale.sticky") });
const figure = (page: Page, term: RegExp) =>
  totals(page).locator("dt", { hasText: term }).locator("xpath=following-sibling::dd[1]");
const expectTotal = (page: Page, amount: number) =>
  expect(figure(page, /^Summe$/)).toHaveText(new RegExp(`^${money(amount)}$`));

/** Opens the register of the seed on the sales screen (the selection of the register as in US1). */
async function openRegister(page: Page, seed: PosSeed) {
  await signInAs(page, "/kassa");
  await page.getByRole("button", { name: new RegExp(`^${seed.registerName}`) }).click();
  await page.getByRole("button", { name: t("pos.select.open") }).click();
  await expect(scanField(page)).toBeFocused();
}

/** Searches the customer dialog for `term` and picks the row whose name matches `name`. */
async function pickFromSearch(page: Page, term: string, name: string) {
  const dialog = page.getByRole("dialog", { name: t("pos.customer.search") });
  await dialog.getByRole("textbox", { name: t("pos.customer.field") }).fill(term);
  await dialog.getByRole("button", { name: new RegExp(name) }).click();
}

/** "Kunde wechseln": search, pick, then the replacement is confirmed. */
async function replaceCustomer(page: Page, term: string, name: string) {
  await page.getByRole("button", { name: t("pos.customer.change") }).click();
  await pickFromSearch(page, term, name);
  await page.getByRole("button", { name: t("pos.customer.replace.confirm"), exact: true }).click();
}

/** Opens the line discount dialog of an article's line. */
async function openLineDiscount(page: Page, article: Article) {
  await page
    .getByRole("button", { name: t("pos.line.discountLabel", { name: article.name }) })
    .click();
  return page.getByRole("dialog", { name: t("pos.line.discountDialog") });
}

/** Types a whole number on the number pad of a discount dialog and confirms it with OK. */
async function typeOnPad(page: Page, value: number) {
  for (const digit of String(value)) {
    await page.getByRole("button", { name: digit, exact: true }).click();
  }
  await page.getByRole("button", { name: t("numberPad.ok"), exact: true }).click();
}

/** A line discount in "Betrag" (amount) or "Prozent" (percent). */
async function setLineDiscount(page: Page, article: Article, mode: "€" | "%", value: number) {
  const dialog = await openLineDiscount(page, article);
  await dialog.getByRole("radio", { name: mode, exact: true }).click();
  await dialog.getByRole("button", { name: /^(€|%) / }).click();
  await typeOnPad(page, value);
  await dialog.getByRole("button", { name: t("pos.discount.apply") }).click();
}

/** The transaction discount of the sale ("Rabatt auf Verkauf") in "Betrag" or "Prozent". */
async function setTransactionDiscount(page: Page, mode: "Betrag" | "Prozent", value: number) {
  await page.getByRole("button", { name: t("pos.action.transactionDiscount") }).click();
  const dialog = page.getByRole("dialog", { name: t("pos.discount.title") });
  await dialog.getByRole("radio", { name: mode, exact: true }).click();
  await dialog.getByRole("button", { name: /eingeben$/ }).click();
  await typeOnPad(page, value);
  await dialog.getByRole("button", { name: t("pos.discount.apply") }).click();
}

/** Cash payment with the exact amount; returns the sale number of the success text. */
async function finalizeCash(page: Page, amount: number): Promise<string> {
  await page.getByRole("button", { name: t("pos.action.pay") }).click();
  await page.getByRole("button", { name: t("pos.pay.exact") }).click();
  const status = await watchStatusBar(page);
  await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
  const success = await status.expectMessage(
    new RegExp(`Verkauf \\d+ über ${money(amount)} abgeschlossen\\.`),
  );
  return success.match(/Verkauf (\d+)/)?.[1] ?? "";
}

/** The receipt of the newest sale of the register, opened from the day's list. */
async function openNewestReceipt(page: Page, seed: PosSeed) {
  await signInAs(page, `/kassa/${seed.registerId}/uebersicht`);
  await page.getByRole("button", { name: /^Belege/ }).click();
  await page.locator('a[href*="/buchungen/"]').first().click();
}

/** A card number of the customer range that no customer has: the EAN check digit of 2147391 and five digits. */
function unissuedCardNumber(): string {
  const digits = String(10000 + Math.floor(Math.random() * 89999));
  return ean13(`${CARD_PREFIX}${digits}`);
}

/** Pairs a fake SumUp reader and assigns it to the register (feature 013). */
async function assignTerminal(
  request: APIRequestContext,
  seed: PosSeed,
  tag: string,
): Promise<string> {
  const terminal = await pairCardTerminal(
    request,
    seed.headers,
    `Solo Kasse ${tag}`,
    () => `TEST${String(1000 + Math.floor(Math.random() * 8999))}`,
  );
  const register = (await (
    await request.get(`/api/registers/${seed.registerId}`, { headers: seed.headers })
  ).json()) as {
    name: string;
    etag: string;
    location: { id: string };
    account: { id: string };
    receiptPrinter: { id: string } | null;
  };
  const updated = await request.put(`/api/registers/${seed.registerId}`, {
    headers: { ...seed.headers, "If-Match": register.etag },
    data: {
      name: register.name,
      locationId: register.location.id,
      accountId: register.account.id,
      receiptPrinterId: register.receiptPrinter?.id ?? null,
      cardTerminalId: terminal.id,
    },
  });
  expect(updated.status(), "assign terminal").toBe(200);
  return `rdr_fake_${terminal.code}`;
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US2 customer at the till at ${viewportName}`, () => {
    test.use(config);

    test("journey 2: default, 15 % override, removal survives a count change and two re-links", async ({
      page,
      request,
    }) => {
      test.setTimeout(120_000);
      const till = await seedTill(request, Math.random().toString(36).slice(2, 8));
      const { hundred, anna, tag } = till;
      const berta = await seedCustomer(request, `${tag}b`, { firstName: `Berta ${tag}` });

      await openRegister(page, till.seed);
      await scan(page, hundred.ean);
      await scan(page, anna.cardNumber!);
      await expect(page.getByRole("region", { name: t("pos.customer.bar") })).toContainText(
        anna.displayName,
      );
      await expect(line(page, hundred)).toContainText(
        t("pos.line.customerDiscount", { percent: "10" }),
      );
      await expectTotal(page, 90);
      await expect(figure(page, /^davon Kundenrabatt$/)).toHaveText(new RegExp(`^−${money(10)}$`));

      // The line discount of 15 % replaces the customer default: 85,00 €.
      await setLineDiscount(page, hundred, "%", 15);
      await expectTotal(page, 85);
      await expect(line(page, hundred)).not.toContainText(
        t("pos.line.customerDiscount", { percent: "10" }),
      );

      // Removing the line discount leaves the line without a discount, also after a count change and a replacement.
      const dialog = await openLineDiscount(page, hundred);
      await dialog.getByRole("button", { name: t("pos.line.removeDiscount") }).click();
      await page.getByRole("button", { name: `${hundred.name}: eine Einheit mehr` }).click();
      await page.getByRole("button", { name: `${hundred.name}: eine Einheit weniger` }).click();
      await expectTotal(page, 100);

      await replaceCustomer(page, tag, berta.displayName);
      await expect(page.getByRole("region", { name: t("pos.customer.bar") })).toContainText(
        berta.displayName,
      );
      await expectTotal(page, 100);

      await replaceCustomer(page, tag, anna.displayName);
      await expect(page.getByRole("region", { name: t("pos.customer.bar") })).toContainText(
        anna.displayName,
      );
      await expectTotal(page, 100);

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });

    test("journey 2: a whole-sale discount of 5 % and then 5,00 € on the customer's basket", async ({
      page,
      request,
    }) => {
      test.setTimeout(120_000);
      const till = await seedTill(request, Math.random().toString(36).slice(2, 8));
      const { hundred, anna } = till;

      await openRegister(page, till.seed);
      await scan(page, anna.cardNumber!);
      await scan(page, hundred.ean);
      await expectTotal(page, 90);

      // 5 % of 90,00 € is 4,50 €: 85,50 €. Then 5,00 € instead: 85,00 €.
      await setTransactionDiscount(page, "Prozent", 5);
      await expectTotal(page, 85.5);
      await setTransactionDiscount(page, "Betrag", 5);
      await expectTotal(page, 85);

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });

    test("journeys 2 and 4b: the sale with the customer's default is recorded, the day's Rabatte and the cancellation show Anna", async ({
      page,
      request,
    }) => {
      test.setTimeout(150_000);
      const till = await seedTill(request, Math.random().toString(36).slice(2, 8));
      const { hundred, anna } = till;

      await openRegister(page, till.seed);
      await scan(page, anna.cardNumber!);
      await scan(page, hundred.ean);
      await expectTotal(page, 90);
      await finalizeCash(page, 90);

      // The receipt shows the customer and the customer discount.
      await openNewestReceipt(page, till.seed);
      await expect(
        page.getByText(t("pos.details.customer", { name: anna.displayName })),
      ).toBeVisible();
      await expect(receiptFigure(page, /^davon Kundenrabatt$/)).toHaveText(
        new RegExp(`${money(10)}`),
      );

      // Journey 4b: the day's list counts the customer discount in "Rabatte".
      await signInAs(page, `/kassa/${till.seed.registerId}/uebersicht`);
      await page.getByRole("button", { name: /^Belege/ }).click();
      const row = page.locator('a[href*="/buchungen/"]').first().locator("xpath=ancestor::tr");
      await expect(row.locator(`[data-label="${t("pos.overview.discounts")}"]`)).toContainText(
        new RegExp(money(10)),
      );

      // Journey 2: cancelling the sale links the cancellation to the same customer.
      await page.locator('a[href*="/buchungen/"]').first().click();
      await page.getByRole("button", { name: t("pos.cancel.action"), exact: true }).click();
      await page
        .getByRole("alertdialog", { name: /Verkauf \d+ stornieren\?/ })
        .getByRole("button", { name: t("pos.cancel.confirm"), exact: true })
        .click();
      await expect(page.getByText(t("pos.tx.cancelled"))).toBeVisible();
      await page.getByRole("link", { name: /^Storno \d+$/ }).click();
      await expect(page.getByRole("heading", { level: 1, name: /^Storno \d+$/ })).toBeVisible();
      await expect(
        page.getByText(t("pos.details.customer", { name: anna.displayName })),
      ).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });

    test("journey 2: the excluded category gets no default; 5 % whole-sale on 50 € excluded and 50 € eligible is 90,25 €", async ({
      page,
      request,
    }) => {
      test.setTimeout(120_000);
      const till = await seedTill(request, Math.random().toString(36).slice(2, 8));
      const { excluded, eligible, anna } = till;

      await openRegister(page, till.seed);
      await scan(page, anna.cardNumber!);
      await scan(page, excluded.ean);
      await scan(page, eligible.ean);

      await expect(line(page, excluded)).toContainText(t("pos.line.noCustomerDiscount"));
      await expect(line(page, eligible)).toContainText(
        t("pos.line.customerDiscount", { percent: "10" }),
      );
      // 50,00 € + (50,00 € − 10 %) = 95,00 €; then 5 % of the sale: 90,25 €.
      await expectTotal(page, 95);
      await setTransactionDiscount(page, "Prozent", 5);
      await expectTotal(page, 90.25);
      await finalizeCash(page, 90.25);

      await openNewestReceipt(page, till.seed);
      await expect(
        page.getByText(t("pos.details.customer", { name: anna.displayName })),
      ).toBeVisible();
      await expect(receiptFigure(page, /^davon Kundenrabatt$/)).toHaveText(
        new RegExp(`^−${money(5)}$`),
      );

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });

    test("journey 2: an excluded article picked in the advanced search gets no customer default", async ({
      page,
      request,
    }) => {
      test.setTimeout(120_000);
      const till = await seedTill(request, Math.random().toString(36).slice(2, 8));
      const { excluded, anna } = till;

      await openRegister(page, till.seed);
      await scan(page, anna.cardNumber!);
      await expect(page.getByRole("region", { name: t("pos.customer.bar") })).toContainText(
        anna.displayName,
      );

      // The search answer carries the eligibility of the article: the till must not add the 10 % default to the pick.
      await page.getByRole("button", { name: t("pos.search.advanced"), exact: true }).click();
      const dialog = page.getByRole("dialog", { name: t("articles.search.dialog.title") });
      await dialog.getByRole("textbox", { name: t("articles.search.name") }).fill(excluded.name);
      await dialog.getByRole("button", { name: t("articles.search.submit"), exact: true }).click();
      const row = dialog.getByRole("row", { name: new RegExp(excluded.name) });
      await expect(row).toBeVisible();
      await row
        .getByRole("button", { name: t("articles.search.dialog.pick"), exact: true })
        .click();

      await expect(line(page, excluded)).toContainText(t("pos.line.noCustomerDiscount"));
      await expect(line(page, excluded)).not.toContainText(
        t("pos.line.customerDiscount", { percent: "10" }),
      );
      await expectTotal(page, 50);
    });

    test("journey 2: a 1 % line discount on 0,10 € is stored as 0,00 € with its percent", async ({
      page,
      request,
    }) => {
      test.setTimeout(120_000);
      const till = await seedTill(request, Math.random().toString(36).slice(2, 8));
      const { cent } = till;

      await openRegister(page, till.seed);
      await scan(page, cent.ean);
      await setLineDiscount(page, cent, "%", 1);
      await expectTotal(page, 0.1);
      await finalizeCash(page, 0.1);

      await openNewestReceipt(page, till.seed);
      await expect(page.getByText(/Rabatt 1\s%/).filter({ visible: true })).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });

    test("journey 2: Kunde suchen picks a customer; an unknown card and a deactivated card are refused", async ({
      page,
      request,
    }) => {
      test.setTimeout(120_000);
      const till = await seedTill(request, Math.random().toString(36).slice(2, 8));
      const { anna, tag } = till;

      await openRegister(page, till.seed);
      await page.getByRole("button", { name: t("pos.customer.search") }).click();
      await pickFromSearch(page, tag, anna.displayName);
      await expect(page.getByRole("region", { name: t("pos.customer.bar") })).toContainText(
        anna.displayName,
      );

      const unknown = unissuedCardNumber();
      await scan(page, unknown);
      await expect(page.getByText(t("pos.scan.unknownCard", { number: unknown }))).toBeVisible();

      // Journey 5: a deactivated customer's card is refused with the customer's name (FR-042).
      await setCustomerActive(request, anna.id, false);
      await scan(page, anna.cardNumber!);
      await expect(
        page.getByText(t("pos.scan.customerInactive", { name: anna.displayName })),
      ).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });

    test("journey 2: a card sale of 0,99 € with the customer's default is paid by card and recorded", async ({
      page,
      request,
    }) => {
      test.setTimeout(150_000);
      const till = await seedTill(request, Math.random().toString(36).slice(2, 8));
      const { pending, anna, tag } = till;
      const readerId = await assignTerminal(request, till.seed, tag);

      await openRegister(page, till.seed);
      await scan(page, anna.cardNumber!);
      await scan(page, pending.ean);
      // 1,10 € less the 10 % default: 0,99 €.
      await expectTotal(page, 0.99);

      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await page.getByRole("radio", { name: t("pos.pay.card"), exact: true }).click();
      await page.getByRole("button", { name: t("pos.pay.cardStart") }).click();

      // The fake reader keeps 0,99 € pending until it is completed.
      await expect
        .poll(
          async () => (await request.post(`/api/test/sumup/readers/${readerId}/complete`)).status(),
          { timeout: 30_000 },
        )
        .toBe(204);
      // Feature 012: the sale's text is shown while its receipt prints; once the print is done the status bar says "Beleg … gedruckt".
      await expect(
        page.getByText(
          new RegExp(
            `Verkauf \\d+ über ${money(0.99)} abgeschlossen \\(Karte\\)\\.|^Beleg \\S+ gedruckt\\.`,
          ),
        ),
      ).toBeVisible({ timeout: 30_000 });

      await openNewestReceipt(page, till.seed);
      await expect(
        page.getByText(t("pos.details.customer", { name: anna.displayName })),
      ).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });
  });
}
