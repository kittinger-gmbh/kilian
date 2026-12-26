import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import {
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  seedPosData,
  type PosSeed,
} from "./posHelpers";
import { ensureReceiptPrinter } from "./support/fiscal";
import { watchStatusBar } from "./support/statusBar";

// Feature 012 (fiscalization and receipts), US1: signed receipts of cash sales (specs/012-fiscalization-receipts/tasks.md
// T082; contracts/ui-routes.md "Kassa: sales screen", "Kassa: transaction details"). A cash sale with a 20 % and a 10 %
// article, a line discount and cash given prints its receipt on the shared receipt printer ("Beleg {Nr} gedruckt." in the
// status bar); the details show "Signiert" with the receipt number and the Kassen-ID. A cancellation prints its own
// receipt. A deposit and a withdrawal are signed and print nothing. The offline case (the printer not ready) is tagged
// `@printer-state`: it switches the shared printer, so it runs alone (see playwright.config.ts).
//
// The fake printer records each print with the document name "KILIAN {jobId} B {Belegnummer} {Kassa}", so the prints of this
// run are found by the register name (unique per run). Axe, overflow and the 360 px / 1280 px layout run in both projects.
//
// Not covered: two registers with different Kassen-IDs. The fake fiskaltrust cloud (FakeFiscalCloud) answers the same
// Kassen-ID (`KILIAN-TEST-1`) for every queue, so the Kassen-IDs of two registers are always equal in E2E.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

async function signInAs(page: Page, path: string, persona: string) {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });

async function scan(page: Page, input: string) {
  await scanField(page).fill(input);
  await scanField(page).press("Enter");
}

/** Types on the number pad of the open dialog (the dialog's name is its title) and confirms with OK. */
async function typeOnPad(page: Page, title: string, keys: string[]) {
  const pad = page.getByRole("dialog", { name: title });
  await expect(pad).toBeVisible();
  for (const key of keys) {
    await pad.getByRole("button", { name: key, exact: true }).click();
  }
  await pad.getByRole("button", { name: t("numberPad.ok") }).click();
  await expect(pad).toBeHidden();
}

/** The amount of an open cash dialog (Einlage/Entnahme): the button "Betrag" opens the number pad, OK confirms it. */
async function cashAmount(page: Page, keys: string[]) {
  await page
    .getByRole("button", { name: /^(Betrag|Einlage|Entnahme)/ })
    .last()
    .click();
  for (const key of keys) {
    await page.getByRole("group").getByRole("button", { name: key, exact: true }).click();
  }
  await page.getByRole("button", { name: t("numberPad.ok") }).click();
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

/** The number of the sale (or cancellation) in the overview: the transaction with this number. */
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

/** The receipt number as the status bar names it: "Beleg {Nr} gedruckt." */
async function printedReceiptNumber(page: Page): Promise<string> {
  const line = page.getByText(/^Beleg .+ gedruckt\.$/);
  await expect(line).toBeVisible({ timeout: 20_000 });
  const text = (await line.innerText()).trim();
  return text.replace(/^Beleg /, "").replace(/ gedruckt\.$/, "");
}

test.describe("US1 signed receipts of cash sales (feature 012)", () => {
  test("a cash sale prints its signed receipt, the cancellation and the cash movements behave as specified", async ({
    page,
    request,
  }) => {
    const tag = Math.random().toString(36).slice(2, 8);
    const seed = await seedPosData(request, tag);
    const printerId = await ensureReceiptPrinter(request, seed.headers);
    const candle = seed.articles[0]!; // 4,99 € with 20 %
    const scented = seed.articles[1]!; // 9,90 € with 10 %
    const discounted = candle.sellingPrice - 0.5;
    const total = discounted + scented.sellingPrice; // 14,39 €
    const tile = () => page.getByRole("button", { name: new RegExp(`^${seed.registerName}`) });

    // Sale: the candle gets a line discount of 0,50 €, the scented candle is sold at price, cash given 20 €.
    await signInAs(page, "/kassa", "user");
    await tile().click();
    await page.getByRole("button", { name: t("pos.select.open") }).click();
    await scan(page, candle.ean);
    await scan(page, scented.ean);
    await page
      .getByRole("button", { name: t("pos.line.discountLabel", { name: candle.name }) })
      .click();
    // The line discount dialog (feature 010): amount mode, the value on the number pad, then "Übernehmen".
    const discountDialog = page.getByRole("dialog", { name: t("pos.line.discountDialog") });
    await expect(discountDialog).toBeVisible();
    await discountDialog.getByRole("radio", { name: "€", exact: true }).click();
    await discountDialog.getByRole("button", { name: /^(€|%) / }).click();
    for (const key of ["0", ",", "5", "0"]) {
      await page.getByRole("button", { name: key, exact: true }).click();
    }
    await page.getByRole("button", { name: t("numberPad.ok"), exact: true }).click();
    await discountDialog.getByRole("button", { name: t("pos.discount.apply") }).click();
    await page.getByRole("button", { name: t("pos.action.pay") }).click();
    await page.getByRole("button", { name: /^Gegeben/ }).click();
    await typeOnPad(page, t("pos.pay.given"), ["2", "0"]);
    const status = await watchStatusBar(page);
    await page.getByRole("button", { name: t("pos.pay.finalize") }).click();

    const saleMessage = await status.expectMessage(
      new RegExp(`^Verkauf \\d+ über ${money(total)} abgeschlossen\\.`),
    );
    const saleNumber = Number(saleMessage.match(/Verkauf (\d+)/)![1]);

    // The receipt is printed and the status bar names its number.
    const receiptNumber = await printedReceiptNumber(page);
    await expect
      .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
      .toHaveLength(1);
    const [documentName] = await printsOf(request, printerId, seed.registerName);
    expect(documentName).toContain(`B ${receiptNumber.replace(/ /g, "_")} ${seed.registerName}`);

    // The details: "Signiert" with the receipt number and the Kassen-ID; the original is printed, so the copy action is offered.
    const saleId = await transactionIdByNumber(request, seed, saleNumber);
    await signInAs(page, `/kassa/${seed.registerId}/buchungen/${saleId}`, "user");
    await expect(page.getByText(t("receipts.signature.signed"), { exact: true })).toBeVisible();
    await expect(page.getByText(receiptNumber, { exact: true })).toBeVisible();
    await expect(page.getByText(t("receipts.print.status.printed"), { exact: true })).toBeVisible();
    await expect(
      page.getByRole("button", { name: t("receipts.print.copyAction"), exact: true }),
    ).toBeVisible();
    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);

    // Cancellation: the cancellation prints its own receipt (Storno zu Beleg ...), the sale reads Storniert.
    await page.getByRole("button", { name: t("pos.cancel.action"), exact: true }).click();
    const cancel = page.getByRole("alertdialog", { name: /Verkauf \d+ stornieren\?/ });
    await cancel.getByRole("button", { name: t("pos.cancel.confirm"), exact: true }).click();
    await expect(page.getByText(t("pos.tx.cancelled"))).toBeVisible();
    await expect
      .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
      .toHaveLength(2);

    // A deposit and a withdrawal are signed and print nothing: the print count stays at two.
    await signInAs(page, `/kassa/${seed.registerId}`, "user");
    await page.getByRole("button", { name: t("pos.action.deposit"), exact: true }).click();
    const deposit = page.getByRole("alertdialog", { name: t("pos.cash.depositTitle") });
    await cashAmount(page, ["1", "0", "0"]);
    await deposit.getByRole("textbox", { name: t("pos.cash.reason") }).fill("Wechselgeld");
    await deposit.getByRole("button", { name: t("pos.cash.save") }).click();
    await expect(page.getByText(/Einlage \d+ über .+ gespeichert\./)).toBeVisible();

    await page.getByRole("button", { name: t("pos.action.withdrawal"), exact: true }).click();
    const withdrawal = page.getByRole("alertdialog", { name: t("pos.cash.withdrawalTitle") });
    await cashAmount(page, ["5", "0"]);
    await withdrawal.getByRole("textbox", { name: t("pos.cash.reason") }).fill("Bankeinzahlung");
    await withdrawal.getByRole("button", { name: t("pos.cash.save") }).click();
    await expect(page.getByText(/Entnahme \d+ über .+ gespeichert\./)).toBeVisible();

    await new Promise((resolve) => setTimeout(resolve, 2_000));
    expect(await printsOf(request, printerId, seed.registerName)).toHaveLength(2);

    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);
  });

  // The shared receipt printer switches to offline, so this test runs alone (playwright.config.ts, @printer-state).
  test("@printer-state a printer that is not ready warns on the payment step, the sale says why, and Beleg drucken prints the original", async ({
    page,
    request,
  }) => {
    const tag = Math.random().toString(36).slice(2, 8);
    const seed = await seedPosData(request, tag);
    const printerId = await ensureReceiptPrinter(request, seed.headers);
    const candle = seed.articles[0]!;
    const setPrinter = (data: Record<string, unknown>) =>
      request.post(`/api/test/printers/${printerId}/fake`, { headers: seed.headers, data });
    try {
      // The printer is switched off: the payment step warns (FR-022a) and the sale is not printed.
      expect((await setPrinter({ connected: false })).status()).toBe(204);
      await signInAs(page, `/kassa/${seed.registerId}`, "user");
      await scan(page, candle.ean);
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await expect(page.getByText(t("pos.pay.printerNotReady"), { exact: true })).toBeVisible({
        timeout: 15_000,
      });
      await page.getByRole("button", { name: t("pos.pay.exact") }).click();
      const status = await watchStatusBar(page);
      await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
      await status.expectMessage(/Verkauf \d+ über .+ abgeschlossen\./);
      await expect(page.getByText(/^Der Beleg wurde nicht gedruckt: /)).toBeVisible({
        timeout: 20_000,
      });
      await expect
        .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 5_000 })
        .toHaveLength(0);

      // The printer is back: "Beleg drucken" in the status bar prints the original.
      expect((await setPrinter({ connected: true, status: "ready", state: "ok" })).status()).toBe(
        204,
      );
      await page.getByRole("button", { name: t("receipts.print.action"), exact: true }).click();
      await expect(page.getByText(/^Beleg .+ gedruckt\.$/)).toBeVisible({ timeout: 20_000 });
      await expect
        .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
        .toHaveLength(1);
      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    } finally {
      await setPrinter({ connected: true, status: "ready", state: "ok" });
    }
  });
});
