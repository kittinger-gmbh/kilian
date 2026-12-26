import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import { adminHeaders } from "./support/accounts";
import { ensureReceiptPrinter } from "./support/fiscal";
import {
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  seedPosData,
  type PosSeed,
} from "./posHelpers";
import { watchStatusBar } from "./support/statusBar";

// Feature 012 (fiscalization and receipts), US8: receipts printed on request (specs/012-fiscalization-receipts/tasks.md
// T110; contracts/ui-routes.md "Kassa: sales screen", "Kassa: review", "Admin: Kassa › Fiskalisierung" "Sonderbelege").
// A deposit prints nothing until "Beleg drucken" is pressed; a sale is copied from the review's "Belege" ("Belegkopie {Nr}
// drucken"); a day closed with the denominations ("Nach Stückelung") and "Tagesbericht drucken" prints the day report; the
// Sonderbelege of the Fiskalisierung tab list the Nullbeleg for an Admin, while a User does not get the tab.
//
// The prints are found by the register name (the fake's document name). The shared receipt printer is not switched here, so
// these tests run in the ordinary projects in parallel. Axe and overflow run at 360 px and 1280 px.

const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

async function signInAs(page: Page, path: string, persona: string) {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });
const countField = (page: Page, label: string) => page.getByRole("textbox", { name: label });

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

/** A cash sale of one article at its price (exact cash); the automatic print of the sale follows. */
async function sellOne(page: Page, ean: string, price: number) {
  await scanField(page).fill(ean);
  await scanField(page).press("Enter");
  await page.getByRole("button", { name: t("pos.action.pay") }).click();
  await page.getByRole("button", { name: t("pos.pay.exact") }).click();
  const status = await watchStatusBar(page);
  await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
  await status.expectMessage(new RegExp(`^Verkauf \\d+ über ${money(price)} abgeschlossen\\.`));
}

test.describe("US8 printing on request (feature 012)", () => {
  test("a deposit prints only after Beleg drucken, a sale is copied from the review's Belege", async ({
    page,
    request,
  }) => {
    const tag = Math.random().toString(36).slice(2, 8);
    const seed: PosSeed = await seedPosData(request, tag);
    const printerId = await ensureReceiptPrinter(request, seed.headers);
    const candle = seed.articles[0]!;

    await signInAs(page, `/kassa/${seed.registerId}`, "user");

    // A deposit of 100 € prints nothing by itself; "Beleg drucken" in the status bar prints it.
    await page.getByRole("button", { name: t("pos.action.deposit"), exact: true }).click();
    const deposit = page.getByRole("alertdialog", { name: t("pos.cash.depositTitle") });
    const pad = page.getByRole("dialog", { name: t("pos.cash.depositTitle") });
    await page
      .getByRole("button", { name: /^(Betrag|Einlage)/ })
      .last()
      .click();
    for (const key of ["1", "0", "0"]) {
      await page.getByRole("group").getByRole("button", { name: key, exact: true }).click();
    }
    await page.getByRole("button", { name: t("numberPad.ok") }).click();
    await expect(pad).toBeHidden();
    await deposit.getByRole("textbox", { name: t("pos.cash.reason") }).fill("Wechselgeld");
    await deposit.getByRole("button", { name: t("pos.cash.save") }).click();
    await expect(page.getByText(/Einlage \d+ über .+ gespeichert\./)).toBeVisible();
    await new Promise((resolve) => setTimeout(resolve, 2_000));
    expect(await printsOf(request, printerId, seed.registerName)).toHaveLength(0);

    await page.getByRole("button", { name: t("receipts.print.action"), exact: true }).click();
    await expect(page.getByText(/^Beleg .+ gedruckt\.$/)).toBeVisible({ timeout: 20_000 });
    await expect
      .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
      .toHaveLength(1);

    // A sale prints itself; the review's "Belege" copies it ("Belegkopie {Nr} drucken"). The sales page is reloaded first.
    await signInAs(page, `/kassa/${seed.registerId}`, "user");
    await sellOne(page, candle.ean, candle.sellingPrice);
    // The outcome is stored after the printer's answer: the status bar names the receipt before the review reads its print status.
    await expect(page.getByText(/Beleg .+ gedruckt\./)).toBeVisible({ timeout: 20_000 });
    await expect
      .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
      .toHaveLength(2);
    await signInAs(page, `/kassa/${seed.registerId}/tagesabschluss`, "user");
    // The "Belege" section is a disclosure ("Belege (1)"): it opens first, then its rows show.
    await page.getByRole("button", { name: /^Belege \(\d+\)/ }).click();
    await page
      .getByRole("button", { name: /^Belegkopie .+ drucken$/ })
      .first()
      .click();
    await expect(page.getByText(t("receipts.print.copyPrinted"), { exact: true })).toBeVisible({
      timeout: 20_000,
    });
    await expect
      .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
      .toHaveLength(3);

    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);
  });

  test("a day closed Nach Stückelung with Tagesbericht drucken prints the report, the Sonderbelege list the Nullbeleg for Admin only", async ({
    page,
    request,
  }) => {
    const tag = Math.random().toString(36).slice(2, 8);
    const seed: PosSeed = await seedPosData(request, tag);
    const printerId = await ensureReceiptPrinter(request, seed.headers);
    const candle = seed.articles[0]!;

    // One sale of 4,99 € (printed); the day is counted by denomination to exactly 4,99 €, the report is printed with the closing.
    await signInAs(page, `/kassa/${seed.registerId}`, "user");
    await sellOne(page, candle.ean, candle.sellingPrice);
    await expect
      .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
      .toHaveLength(1);

    await signInAs(page, `/kassa/${seed.registerId}/tagesabschluss`, "user");
    await page.getByRole("button", { name: t("pos.closing.submit"), exact: true }).click();
    await expect(page.getByRole("heading", { name: /Tagesabschluss/ })).toBeVisible();
    await page.getByRole("button", { name: t("pos.closing.count.done") }).click();
    await page.getByRole("radio", { name: "Gesamtbetrag" }).click();
    await page.getByRole("radio", { name: "Nach Stückelung" }).click();
    for (const [label, count] of [
      ["2 €", "2"],
      ["50 ct", "1"],
      ["20 ct", "2"],
      ["5 ct", "1"],
      ["2 ct", "2"],
    ] as const) {
      await countField(page, label).fill(count);
    }
    await page.getByRole("button", { name: t("pos.closing.count.done") }).click();
    await expect(page.getByText(t("pos.closing.equal"))).toBeVisible();
    await page.getByRole("checkbox", { name: t("pos.closing.printReport") }).check();
    await page.getByRole("button", { name: t("pos.closing.submit"), exact: true }).click();
    await expect.poll(() => new URL(page.url()).pathname).toBe(`/kassa`);

    // The report is the second print of the register and carries its name.
    await expect
      .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
      .toHaveLength(2);
    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);

    // A Nullbeleg of the register is listed under "Sonderbelege" for an Admin; a User does not get the tab.
    const headers = await adminHeaders(request);
    const nullReceipt = await request.post(`/api/registers/${seed.registerId}/special-receipts`, {
      headers,
      data: { id: crypto.randomUUID(), kind: "null" },
    });
    expect(nullReceipt.status(), `null receipt: ${await nullReceipt.text()}`).toBe(201);

    await signInAs(page, `/admin/kassen/${seed.registerId}/fiskalisierung`, "admin");
    const special = page.locator("section").filter({
      has: page.getByRole("heading", { name: t("fiscal.special.title"), exact: true }),
    });
    await expect(
      special.getByRole("cell", { name: t("receipts.kind.null"), exact: true }).first(),
    ).toBeVisible({
      timeout: 15_000,
    });

    await signInAs(page, `/admin/kassen/${seed.registerId}/fiskalisierung`, "user");
    await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toBeVisible();
    await expectNoAxeViolations(page);
  });
});
