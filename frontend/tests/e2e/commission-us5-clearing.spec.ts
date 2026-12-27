import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import {
  clearingAccount,
  commissionArticle,
  commissionCategory,
  ean13,
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  pairCardTerminal,
  posViewports,
  seedPosData,
  type PosSeed,
} from "./posHelpers";

// Feature 017, US5 (quickstart journey 5): a candle of 12,00 € (20 %) and a card of 5,00 € on a Verrechnungskonto. Sold in
// cash, then again with a 10 % discount, split between cash and card, and cancelled. The receipt data, the transaction
// details and "Tagesabschluss" agree to the cent. Every test has its own register, so the day figures are its sales only.
// The receipts are signed by the fake fiskaltrust cloud of the E2E host. The receipt itself is an image; its rows are
// covered by the renderer tests, here it must be signed and rendered. Runs at all three Kassa viewports.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");
/** The whole text of an element is this amount. */
const amount = (value: number) => new RegExp(`^${money(value)}$`);

const LABEL = t("pos.clearing.label");
const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });
const basketLines = (page: Page) => page.getByTestId("basket-line");

async function scan(page: Page, ean: string) {
  await scanField(page).fill(ean);
  await scanField(page).press("Enter");
}

interface Figures {
  openingBalance: number;
  grossTurnover: number;
  clearingTotal: number | null;
  cashTurnover: number;
  cardTurnover: number;
  expectedBalance: number;
  taxTotals: { taxRate: number; gross: number }[];
}

async function overview(request: APIRequestContext, seed: PosSeed) {
  const response = await request.get(`/api/pos/registers/${seed.registerId}/overview?page=1`, {
    headers: seed.headers,
  });
  expect(response.status(), "overview").toBe(200);
  return (await response.json()) as {
    balance: number;
    day: { figures: Figures } | null;
    transactions: { id: string; number: number; kind: string }[];
  };
}

interface Details {
  total: number;
  clearingTotal: number | null;
  taxTotals: { taxRate: number; gross: number }[];
  lines: { lineTotal: number; taxRate: number | null }[];
}

/** The transaction as the server recorded it: the gross amounts of the tax table and the clearing amount give the total. */
async function details(request: APIRequestContext, seed: PosSeed, id: string): Promise<Details> {
  const response = await request.get(`/api/pos/registers/${seed.registerId}/transactions/${id}`, {
    headers: seed.headers,
  });
  expect(response.status(), "transaction").toBe(200);
  const body = (await response.json()) as Details;
  const taxed = body.taxTotals.reduce((sum, row) => sum + row.gross, 0);
  expect(taxed + (body.clearingTotal ?? 0)).toBeCloseTo(body.total, 2);
  return body;
}

/** The receipt of the transaction is rendered (an image; see the head of the file). */
async function expectReceipt(request: APIRequestContext, seed: PosSeed, id: string) {
  const response = await request.get(
    `/api/pos/registers/${seed.registerId}/transactions/${id}/receipt`,
    { headers: seed.headers },
  );
  expect(response.status(), "receipt").toBe(200);
  expect(response.headers()["content-type"]).toContain("image/png");
}

/** The details page: "ohne USt" on the line, the taxed rows and the Verrechnung row without net and tax, signed. */
async function expectDetailsPage(
  page: Page,
  seed: PosSeed,
  id: string,
  expected: { taxed: number; clearing: number; total: number },
) {
  await page.goto(`/kassa/${seed.registerId}/buchungen/${id}?as=user`);
  const lines = page.getByRole("table", { name: t("pos.sale.basket") });
  await expect(lines.locator("tbody tr").nth(1)).toContainText(t("pos.clearing.noRate"));
  const rows = page.getByRole("table", { name: t("pos.details.taxTable") }).locator("tbody tr");
  await expect(rows).toHaveCount(2);
  await expect(rows.nth(0).locator("td").nth(1)).toHaveText(amount(expected.taxed));
  await expect(rows.nth(1).locator("td")).toHaveText([LABEL, amount(expected.clearing), "–", "–"]);
  await expect(
    page.locator("dt", { hasText: amountTerm() }).locator("xpath=following-sibling::dd[1]"),
  ).toHaveText(amount(expected.total));
  await expect(page.getByText(t("receipts.signature.signed"), { exact: true })).toBeVisible();
}

/** The term "Summe" of the totals list, not "Zwischensumme". */
const amountTerm = () => new RegExp(`^${t("pos.totals.total")}$`);

/** "Tagesabschluss" shows the day as the server computed it: calculation, tax table and the footer of "Belege". */
async function expectDayScreen(
  page: Page,
  seed: PosSeed,
  expected: { turnover: number; clearing: number; card: number; balance: number },
) {
  await page.goto(`/kassa/${seed.registerId}/tagesabschluss?as=user`);
  const calculation = page.getByRole("table", { name: t("pos.closing.calc.title") });
  const row = (label: string) => calculation.getByRole("row").filter({ hasText: label });
  await expect(row(LABEL).locator("td").last()).toHaveText(amount(expected.clearing));
  await expect(row(t("pos.closing.calc.cashTurnover")).locator("td").last()).toHaveText(
    amount(expected.turnover + expected.clearing - expected.card),
  );
  await expect(row(t("pos.closing.calc.expected")).locator("td").last()).toHaveText(
    amount(expected.balance),
  );

  await page.getByRole("button", { name: t("pos.overview.taxTable") }).click();
  const taxRows = page.getByRole("table", { name: t("pos.overview.taxTable") }).locator("tbody tr");
  await expect(taxRows).toHaveCount(2);
  await expect(taxRows.nth(0).locator("td").nth(1)).toHaveText(amount(expected.turnover));
  await expect(taxRows.nth(1).locator("td")).toHaveText([
    LABEL,
    amount(expected.clearing),
    "–",
    "–",
  ]);

  await page.getByRole("button", { name: new RegExp(`^${t("pos.closing.receipts")}`) }).click();
  const footer = page.getByRole("table", { name: t("pos.closing.receipts") }).locator("tfoot td");
  await expect(footer.first()).toHaveText(amount(expected.turnover + expected.clearing));
}

/** A terminal for the register, so a sale can be split between cash and card; returns the fake reader's id. */
async function assignTerminal(request: APIRequestContext, seed: PosSeed, tag: string) {
  const terminal = await pairCardTerminal(
    request,
    seed.headers,
    `Solo Verrechnung ${tag}`,
    () => `TEST${String(1000 + Math.floor(Math.random() * 8999))}`,
  );
  const path = `/api/registers/${seed.registerId}`;
  const register = (await (await request.get(path, { headers: seed.headers })).json()) as {
    name: string;
    etag: string;
    location: { id: string };
    account: { id: string };
    receiptPrinter: { id: string } | null;
  };
  const updated = await request.put(path, {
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
  test.describe(`Commission US5: Verrechnungskonto (${viewportName})`, () => {
    test.use(config);

    test("journey 5: receipt, details and Tagesabschluss agree to the cent", async ({
      page,
      request,
    }) => {
      test.slow();
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const readerId = await assignTerminal(request, seed, tag);
      const accountId = await clearingAccount(request, seed.headers, `Verrechnung ${tag}`);
      const categoryId = await commissionCategory(
        request,
        seed.headers,
        accountId,
        `Karten ${tag}`,
      );
      const block = (parseInt(tag, 36) % 400000) * 10;
      const candleEan = ean13(`4008${String(block).padStart(8, "0")}`);
      const cardEan = ean13(`4008${String(block + 1).padStart(8, "0")}`);
      const candle = await request.post("/api/articles", {
        headers: seed.headers,
        data: {
          name: `Kerze zu zwölf ${tag}`,
          vendorId: seed.vendorId,
          categoryId: seed.categoryId,
          buyingPrice: 2.5,
          sellingPrice: 12,
          eans: [candleEan],
          generateCustomEan: false,
        },
      });
      expect(candle.status(), "create candle").toBe(201);
      await commissionArticle(request, seed.headers, {
        name: `Karte ${tag}`,
        vendorId: seed.vendorId,
        categoryId,
        sellingPrice: 5,
        ean: cardEan,
      });
      const start = (await overview(request, seed)).balance;

      const fillBasket = async () => {
        await page.goto(`/kassa/${seed.registerId}?as=user`);
        await expect(scanField(page)).toBeFocused();
        await scan(page, candleEan);
        await expect(basketLines(page)).toHaveCount(1);
        await scan(page, cardEan);
        await expect(basketLines(page)).toHaveCount(2);
      };
      const done = (value: number, suffix = "") =>
        expect(
          page.getByText(new RegExp(`Verkauf \\d+ über ${money(value)} abgeschlossen${suffix}\\.`)),
        ).toBeVisible({ timeout: 15_000 });

      // 17,00 € in cash: the balance rises by 17,00 €, the turnover by 12,00 € only.
      await fillBasket();
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await page.getByRole("button", { name: t("pos.pay.exact") }).click();
      await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
      await done(17);

      const afterCash = await overview(request, seed);
      expect(afterCash.balance - start).toBeCloseTo(17, 2);
      expect(afterCash.day!.figures).toMatchObject({ grossTurnover: 12, clearingTotal: 5 });
      expect(afterCash.day!.figures.taxTotals).toMatchObject([{ taxRate: 20, gross: 12 }]);
      const cashSale = afterCash.transactions[0]!.id;
      const cashDetails = await details(request, seed, cashSale);
      expect(cashDetails).toMatchObject({ total: 17, clearingTotal: 5 });
      expect(cashDetails.lines.map((line) => line.taxRate)).toEqual([20, null]);
      await expectDetailsPage(page, seed, cashSale, { taxed: 12, clearing: 5, total: 17 });
      await expectReceipt(request, seed, cashSale);
      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);

      // The same with 10 % off, 5,00 € in cash and 10,30 € by card.
      await fillBasket();
      await page.getByRole("button", { name: t("pos.action.transactionDiscount") }).click();
      const discount = page.getByRole("dialog", { name: t("pos.discount.title") });
      await discount.getByRole("radio", { name: t("pos.discount.percent") }).click();
      await discount.getByRole("button", { name: /^Prozent/ }).click();
      for (const key of ["1", "0"]) {
        await page.getByRole("button", { name: key, exact: true }).click();
      }
      await page.getByRole("button", { name: t("numberPad.ok"), exact: true }).click();
      await discount.getByRole("button", { name: t("pos.discount.apply") }).click();
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await page.getByRole("radio", { name: t("pos.pay.split"), exact: true }).click();
      await page.getByRole("button", { name: /^Bar-Anteil/ }).click();
      const pad = page.getByRole("dialog", { name: t("pos.pay.cashPart") });
      await pad.getByRole("button", { name: "5", exact: true }).click();
      await pad.getByRole("button", { name: t("numberPad.ok"), exact: true }).click();
      await page.getByRole("button", { name: t("pos.pay.splitStart") }).click();
      await expect(
        page.getByText(t("pos.card.progress.waitingForCard"), { exact: false }),
      ).toBeVisible({ timeout: 15_000 });
      // 409: the fake reader already completed the checkout by itself.
      const completed = await request.post(`/api/test/sumup/readers/${readerId}/complete`);
      expect([204, 409], "complete checkout").toContain(completed.status());
      await done(15.3, " \\(Bar \\+ Karte\\)");

      const afterSplit = await overview(request, seed);
      expect(afterSplit.balance - start).toBeCloseTo(22, 2);
      expect(afterSplit.day!.figures).toMatchObject({
        grossTurnover: 22.8,
        clearingTotal: 9.5,
        cashTurnover: 22,
        cardTurnover: 10.3,
      });
      const splitSale = afterSplit.transactions[0]!.id;
      expect(await details(request, seed, splitSale)).toMatchObject({
        total: 15.3,
        clearingTotal: 4.5,
      });
      await expectDetailsPage(page, seed, splitSale, { taxed: 10.8, clearing: 4.5, total: 15.3 });
      await expectReceipt(request, seed, splitSale);
      await expectDayScreen(page, seed, {
        turnover: 22.8,
        clearing: 9.5,
        card: 10.3,
        balance: afterSplit.day!.figures.openingBalance + 22,
      });

      // Cancelling the second sale reverses both amounts in their own rows.
      await page.goto(`/kassa/${seed.registerId}/buchungen/${splitSale}?as=user`);
      await page.getByRole("button", { name: t("pos.cancel.action"), exact: true }).click();
      await page
        .getByRole("alertdialog", { name: /Verkauf \d+ stornieren\?/ })
        .getByRole("button", { name: t("pos.cancel.confirm"), exact: true })
        .click();
      await expect(page.getByText(t("pos.tx.cancelled"))).toBeVisible({ timeout: 15_000 });

      const after = await overview(request, seed);
      expect(after.balance - start).toBeCloseTo(17, 2);
      expect(after.day!.figures).toMatchObject({
        grossTurnover: 12,
        clearingTotal: 5,
        cardTurnover: 0,
        expectedBalance: after.day!.figures.openingBalance + 17,
      });
      const cancellation = after.transactions[0]!;
      expect(cancellation.kind).toBe("cancellation");
      expect(await details(request, seed, cancellation.id)).toMatchObject({
        total: -15.3,
        clearingTotal: -4.5,
      });
      await expectDetailsPage(page, seed, cancellation.id, {
        taxed: -10.8,
        clearing: -4.5,
        total: -15.3,
      });
      await expectReceipt(request, seed, cancellation.id);
      await expectDayScreen(page, seed, {
        turnover: 12,
        clearing: 5,
        card: 0,
        balance: after.day!.figures.openingBalance + 17,
      });
      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });
  });
}
