import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { ensureReceiptPrinter } from "./support/fiscal";
import {
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  seedPosData,
  type PosSeed,
} from "./posHelpers";

// Feature 012 (fiscalization and receipts), US8: printing a receipt on request (specs/012-fiscalization-receipts/tasks.md
// T105; contracts/ui-routes.md "Kassa: transaction details"). The first print of a cash sale fails because the shared receipt
// printer is offline (the fake's job state `offline`: "Der Beleg wurde nicht gedruckt: Drucker ist nicht bereit."). The
// details then offer "Beleg drucken" (primary) and the printer prints the original once it is back; afterwards the action
// is the outline "Belegkopie drucken", which prints the copy ("Belegkopie gedruckt.").
//
// Deviation: a paper-out failure cannot be produced by the fake (its job states are ok, offline, paused, noResult), so the
// first print fails with `printerOffline` instead of `paperOut`. The copy's "BELEGKOPIE" mark is part of the image and is
// not read here; the copy is checked by its second print on the fake.
//
// The printer switches, so the test carries `@printer-state` and runs alone (playwright.config.ts).

async function signInAs(page: Page, path: string, persona: string) {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });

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

test.describe("US8 reprint of receipts (feature 012)", () => {
  test("@printer-state a failed first print is printed from the details, then the copy follows", async ({
    page,
    request,
  }) => {
    const tag = Math.random().toString(36).slice(2, 8);
    const seed: PosSeed = await seedPosData(request, tag);
    const printerId = await ensureReceiptPrinter(request, seed.headers);
    const candle = seed.articles[0]!;
    const setPrinter = (data: Record<string, unknown>) =>
      request.post(`/api/test/printers/${printerId}/fake`, { headers: seed.headers, data });
    try {
      // The first print fails: the sale is recorded, the status bar names the reason.
      expect((await setPrinter({ state: "offline" })).status()).toBe(204);
      await signInAs(page, `/kassa/${seed.registerId}`, "user");
      await scanField(page).fill(candle.ean);
      await scanField(page).press("Enter");
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await page.getByRole("button", { name: t("pos.pay.exact") }).click();
      await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
      // The reason of a printer that is not ready: "Drucker ist nicht bereit" (printerOffline) or the printer's status (printerUnavailable).
      await expect(page.getByText(/^Der Beleg wurde nicht gedruckt: /)).toBeVisible({
        timeout: 20_000,
      });
      await expect
        .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 5_000 })
        .toHaveLength(0);

      // The sale's details: not printed yet, "Beleg drucken" is the primary action.
      const sale = (await (
        await request.get(`/api/pos/registers/${seed.registerId}/overview?page=1`, {
          headers: seed.headers,
        })
      ).json()) as { transactions: { id: string }[] };
      const saleId = sale.transactions[0]!.id;
      await signInAs(page, `/kassa/${seed.registerId}/buchungen/${saleId}`, "user");
      await expect(
        page.getByText(t("receipts.print.status.notPrinted"), { exact: true }),
      ).toBeVisible();
      const printAction = page.getByRole("button", {
        name: t("receipts.print.action"),
        exact: true,
      });
      await expect(printAction).toBeVisible();

      // The printer is back: "Beleg drucken" prints the original; the status reads "Gedruckt".
      expect((await setPrinter({ state: "ok", connected: true, status: "ready" })).status()).toBe(
        204,
      );
      await printAction.click();
      await expect(page.getByText(/^Beleg .+ gedruckt\.$/)).toBeVisible({ timeout: 20_000 });
      await expect(
        page.getByText(t("receipts.print.status.printed"), { exact: true }),
      ).toBeVisible();
      await expect
        .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
        .toHaveLength(1);

      // From now on the action is the copy: "Belegkopie drucken" prints the copy.
      const copyAction = page.getByRole("button", {
        name: t("receipts.print.copyAction"),
        exact: true,
      });
      await expect(copyAction).toBeVisible();
      await copyAction.click();
      await expect(page.getByText(t("receipts.print.copyPrinted"), { exact: true })).toBeVisible({
        timeout: 20_000,
      });
      await expect
        .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
        .toHaveLength(2);

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    } finally {
      await setPrinter({ state: "ok", connected: true, status: "ready" });
    }
  });
});
