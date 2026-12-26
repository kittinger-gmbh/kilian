import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import {
  ean13,
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  pairCardTerminal,
  posViewports,
  seedPosData,
  type PosSeed,
} from "./posHelpers";
import { ensureReceiptPrinter } from "./support/fiscal";
import { watchStatusBar } from "./support/statusBar";

// Feature 012 (fiscalization and receipts), US1 with card payments (specs/012-fiscalization-receipts/tasks.md T083), on the
// 013 fake SumUp reader (`/api/test/sumup/...`; the reader of a pairing code is `rdr_fake_{code}`). A whole-euro card sale
// succeeds by itself 2 s after the checkout; 27,30 € (the card part of a split sale) and 0,99 € stay pending until the test
// completes them. Receipts are checked on the shared receipt printer: the fake records each print with the document name
// "KILIAN {jobId} B {Belegnummer} {Kassa}", so the prints of a run are found by the register name.
//
// Covered: a card sale prints its receipt and the details show the card ("Visa •••• 4242"); a split sale prints once; the
// cancellation of a card sale prints its Storno receipt after the refund; a card payment completed after the page was left
// prints anyway. Not covered here: the payment left `unclear` (it needs a timed-out checkout that the fake answers later);
// the "Belegkopie" of a card sale (T105 covers the copy path).

const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");
const WITHIN_MS = 5_000;

async function signInAs(page: Page, path: string, persona: string) {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });
const basketLines = (page: Page) => page.getByTestId("basket-line");
const cardSegment = (page: Page) =>
  page.getByRole("radio", { name: t("pos.pay.card"), exact: true });
const splitSegment = (page: Page) =>
  page.getByRole("radio", { name: t("pos.pay.split"), exact: true });
const cashPartButton = (page: Page) => page.getByRole("button", { name: /^Bar-Anteil/ });
const givenButton = (page: Page) => page.getByRole("button", { name: /^Gegeben/ });
const restButton = (page: Page) => page.getByRole("button", { name: t("pos.pay.splitStart") });
const startButton = (page: Page) => page.getByRole("button", { name: t("pos.pay.cardStart") });

async function scan(page: Page, input: string) {
  await scanField(page).fill(input);
  await scanField(page).press("Enter");
}

/** Types a whole-euro amount into the number pad that `button` opens, then confirms with OK. */
async function enterAmount(page: Page, button: Locator, title: string, digits: string) {
  await button.click();
  const pad = page.getByRole("dialog", { name: title });
  for (const digit of digits) {
    await pad.getByRole("button", { name: digit, exact: true }).click();
  }
  await pad.getByRole("button", { name: t("numberPad.ok") }).click();
}

function pairingCode(): string {
  return `TEST${String(1000 + Math.floor(Math.random() * 8999))}`;
}

/** Pairs a terminal through the API and assigns it to the seeded register; returns the fake reader's id. */
async function assignTerminal(request: APIRequestContext, seed: PosSeed, tag: string) {
  const terminalName = `Solo Karte ${tag}`;
  const terminal = await pairCardTerminal(request, seed.headers, terminalName, pairingCode);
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
  return { terminalName, readerId: `rdr_fake_${terminal.code}` };
}

/** An article with the given selling price; the EAN carries the tag and the offset. */
async function articleWithPrice(
  request: APIRequestContext,
  seed: PosSeed,
  tag: string,
  offset: number,
  sellingPrice: number,
): Promise<{ name: string; ean: string }> {
  const name = `Karte Beleg ${tag} ${formatEuro(sellingPrice)}`;
  const block = (parseInt(tag, 36) % 400000) * 10;
  const ean = ean13(`4006${String(block + offset).padStart(8, "0")}`);
  const response = await request.post("/api/articles", {
    headers: seed.headers,
    data: {
      name,
      vendorId: seed.vendorId,
      categoryId: seed.categoryId,
      buyingPrice: 2.5,
      sellingPrice,
      eans: [ean],
      generateCustomEan: false,
    },
  });
  expect(response.status(), "create article").toBe(201);
  return { name, ean };
}

async function completeCheckout(request: APIRequestContext, readerId: string) {
  const response = await request.post(`/api/test/sumup/readers/${readerId}/complete`);
  expect([204, 409], "complete checkout").toContain(response.status());
}

/** The documents the fake printer recorded for this register (its document name ends with the register name). */
async function printsOf(
  request: APIRequestContext,
  printerId: string,
  registerName: string,
): Promise<string[]> {
  const body = (await (await request.get(`/api/test/printers/${printerId}/prints`)).json()) as {
    prints: { documentName: string }[];
  };
  return body.prints
    .map((print) => print.documentName)
    .filter((name) => name.endsWith(` ${registerName}`) && !/ B ft1#1 /.test(name));
}

async function transactionIdByNumber(
  request: APIRequestContext,
  seed: PosSeed,
  number: number,
): Promise<string> {
  const response = await request.get(`/api/pos/registers/${seed.registerId}/overview?page=1`, {
    headers: seed.headers,
  });
  const body = (await response.json()) as { transactions: { id: string; number: number }[] };
  const found = body.transactions.find((transaction) => transaction.number === number);
  if (!found) throw new Error(`transaction ${number} is not in the overview`);
  return found.id;
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US1 card receipts at ${viewportName}`, () => {
    test.use(config);

    test("a card sale prints its receipt and the details show the card", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const printerId = await ensureReceiptPrinter(request, seed.headers);
      await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 2, 12);

      await signInAs(page, `/kassa/${seed.registerId}`, "user");
      await expect(scanField(page)).toBeFocused();
      await scan(page, article.ean);
      await expect(basketLines(page)).toHaveCount(1);
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await cardSegment(page).click();
      const status = await watchStatusBar(page);
      await startButton(page).click();

      // Whole euros succeed by themselves; the sale and its print follow. The sale line is taken from the status bar's record:
      // the print outcome replaces it within moments.
      const sold = await status.expectMessage(
        new RegExp(`^Verkauf (\\d+) über ${money(12)} abgeschlossen \\(Karte\\)\\.`),
        { timeout: 15_000 },
      );
      const saleNumber = Number(sold.match(/Verkauf (\d+)/)![1]);
      const printed = page.getByText(/^Beleg .+ gedruckt\.$/);
      await expect(printed).toBeVisible({ timeout: 20_000 });
      const receiptNumber = (await printed.innerText())
        .replace(/^Beleg /, "")
        .replace(/ gedruckt\.$/, "");

      await expect
        .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
        .toHaveLength(1);

      // The details: card data of the fake reader and the signed receipt.
      const id = await transactionIdByNumber(request, seed, saleNumber);
      await signInAs(page, `/kassa/${seed.registerId}/buchungen/${id}`, "user");
      await expect(page.getByText(t("receipts.signature.signed"), { exact: true })).toBeVisible();
      await expect(page.getByText(receiptNumber, { exact: true })).toBeVisible();
      await expect(page.getByText("Visa •••• 4242", { exact: true })).toBeVisible();
      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });

    test("a split sale of 47,30 € (20 € cash, the rest by card) prints one receipt", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const printerId = await ensureReceiptPrinter(request, seed.headers);
      const { readerId } = await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 3, 47.3);

      await signInAs(page, `/kassa/${seed.registerId}`, "user");
      await scan(page, article.ean);
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await splitSegment(page).click();
      await enterAmount(page, cashPartButton(page), t("pos.pay.cashPart"), "20");
      await enterAmount(page, givenButton(page), t("pos.pay.given"), "50");
      await restButton(page).click();
      await expect(
        page.getByText(t("pos.card.progress.waitingForCard"), { exact: false }),
      ).toBeVisible({
        timeout: WITHIN_MS,
      });
      const status = await watchStatusBar(page);
      await completeCheckout(request, readerId);
      await status.expectMessage(
        new RegExp(`Verkauf \\d+ über ${money(47.3)} abgeschlossen \\(Bar \\+ Karte\\)\\.`),
        { timeout: WITHIN_MS },
      );
      await expect(page.getByText(/^Beleg .+ gedruckt\.$/)).toBeVisible({ timeout: 20_000 });

      await expect
        .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
        .toHaveLength(1);
      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });

    test("cancelling a card sale prints the Storno receipt after the refund", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const printerId = await ensureReceiptPrinter(request, seed.headers);
      await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 4, 12);

      await signInAs(page, `/kassa/${seed.registerId}`, "user");
      await scan(page, article.ean);
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await cardSegment(page).click();
      const status = await watchStatusBar(page);
      await startButton(page).click();
      const sold = await status.expectMessage(
        new RegExp(`^Verkauf (\\d+) über ${money(12)} abgeschlossen \\(Karte\\)`),
        { timeout: 15_000 },
      );
      const saleNumber = Number(sold.match(/Verkauf (\d+)/)![1]);
      await expect
        .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
        .toHaveLength(1);

      // Cancel from the details; the refund goes to the card, then the Storno receipt prints.
      const id = await transactionIdByNumber(request, seed, saleNumber);
      await signInAs(page, `/kassa/${seed.registerId}/buchungen/${id}`, "user");
      await page.getByRole("button", { name: t("pos.cancel.action"), exact: true }).click();
      const dialog = page.getByRole("alertdialog", { name: /Verkauf \d+ stornieren\?/ });
      await expect(
        dialog.getByText(t("pos.cancel.refundCard", { amount: formatEuro(12) })),
      ).toBeVisible();
      await dialog.getByRole("button", { name: t("pos.cancel.confirm"), exact: true }).click();
      await expect(page.getByText(t("pos.tx.cancelled"))).toBeVisible({ timeout: 15_000 });
      await expect
        .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
        .toHaveLength(2);
      await expectNoHorizontalOverflow(page);
    });

    test("a card payment completed after the page was left prints anyway", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const printerId = await ensureReceiptPrinter(request, seed.headers);
      const { readerId } = await assignTerminal(request, seed, tag);
      // 0,99 € stays pending at the fake until it is completed.
      const article = await articleWithPrice(request, seed, tag, 5, 0.99);

      await signInAs(page, `/kassa/${seed.registerId}`, "user");
      await scan(page, article.ean);
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await cardSegment(page).click();
      await startButton(page).click();
      await expect(page.getByText(t("pos.card.progress.waitingForCard"))).toBeVisible({
        timeout: WITHIN_MS,
      });

      // The page is left while the terminal waits; the payment is completed afterwards.
      await signInAs(page, `/kassa/${seed.registerId}/uebersicht`, "user");
      await completeCheckout(request, readerId);
      await expect
        .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 30_000 })
        .toHaveLength(1);
      await expectNoHorizontalOverflow(page);
    });
  });
}
