import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import {
  seedPosData,
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  type PosSeed,
} from "./posHelpers";
import { ensureReceiptPrinter, setFiscalCloud } from "./support/fiscal";
import { adminHeaders } from "./support/accounts";
import { watchStatusBar } from "./support/statusBar";

// Feature 012 (fiscalization and receipts), US6: the outages of the signature device and of the fiskaltrust cloud
// (specs/012-fiscalization-receipts/tasks.md T095, T138; contracts/ui-routes.md "Kassa: sales screen", "Admin: Kassa ›
// Fiskalisierung" "Ausfälle"). The fake cloud is switched with `PUT /api/test/fiscal-cloud` (`{ mode }`, shared by the whole
// app instance), so both tests carry `@printer-state` and run alone (playwright.config.ts) and restore `ok` afterwards.
//
// `deviceFailed`: three sales print with the caption "Sicherheitseinrichtung ausgefallen" (the details show the outage and
// "Als Ausfallbeleg gedruckt"), the banner shows the time and the Nullbeleg "Ausfall beenden" ends the outage once the device
// signs again.
// `unreachable`: a cash sale prints the outage original and its Zweitschrift; the signature follows when the cloud answers
// again, and the outage is listed under "Ausfälle" as "fiskaltrust nicht erreichbar".
//
// Not covered: the 49 h warning and "Als gemeldet markieren". The E2E host has no test clock (the time is the real one), so the
// 48 h warning is covered by the integration tests only.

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

async function transactionIdsByNumber(
  request: APIRequestContext,
  seed: PosSeed,
): Promise<{ id: string; number: number }[]> {
  const response = await request.get(`/api/pos/registers/${seed.registerId}/overview?page=1`, {
    headers: seed.headers,
  });
  return ((await response.json()) as { transactions: { id: string; number: number }[] })
    .transactions;
}

/** A cash sale of one article at its price (exact cash). The sales page must be open. */
async function sellCash(page: Page, ean: string, price: number) {
  await scan(page, ean);
  await page.getByRole("button", { name: t("pos.action.pay") }).click();
  await page.getByRole("button", { name: t("pos.pay.exact") }).click();
  const status = await watchStatusBar(page);
  await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
  await status.expectMessage(new RegExp(`^Verkauf \\d+ über ${money(price)} abgeschlossen\\.`));
}

test.describe("US6 outages (feature 012)", () => {
  test.afterEach(async ({ request }) => {
    // The fake cloud is back to normal for the next test of the printer-state run.
    await setFiscalCloud(request, await adminHeaders(request), "ok");
  });

  test("@printer-state the device outage prints the outage caption, the banner shows, the Nullbeleg ends it", async ({
    page,
    request,
  }) => {
    const tag = Math.random().toString(36).slice(2, 8);
    const seed = await seedPosData(request, tag);
    const printerId = await ensureReceiptPrinter(request, seed.headers);
    const candle = seed.articles[0]!;
    await setFiscalCloud(request, seed.headers, "deviceFailed");

    await signInAs(page, `/kassa/${seed.registerId}`, "user");
    for (let i = 0; i < 3; i++) {
      await sellCash(page, candle.ean, candle.sellingPrice);
    }

    // The banner names the time of the outage and the consequence; the Nullbeleg ends it.
    const banner = page.getByText(
      /^Sicherheitseinrichtung ausgefallen seit \d{2}:\d{2}\. Belege werden als Ausfallbelege gedruckt\.$/,
    );
    await expect(banner).toBeVisible();
    await expectNoAxeViolations(page);
    await expectNoHorizontalOverflow(page);

    // Each sale is printed (the receipt carries the caption); the details say so.
    await expect
      .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 30_000 })
      .toHaveLength(3);
    const sales = (await transactionIdsByNumber(request, seed)).slice(0, 3);
    // A signed receipt with the caption: "Als Ausfallbeleg gedruckt" marks only the unsigned (unreachable) receipts.
    await signInAs(page, `/kassa/${seed.registerId}/buchungen/${sales[0]!.id}`, "user");
    await expect(page.getByText(t("receipts.signature.outage"), { exact: true })).toBeVisible();

    // The device signs again; the Nullbeleg "Ausfall beenden" on the sales screen ends the outage.
    await setFiscalCloud(request, seed.headers, "ok");
    await signInAs(page, `/kassa/${seed.registerId}`, "user");
    await page
      .getByRole("button", { name: t("pos.outage.endWithNullReceipt"), exact: true })
      .click();
    const dialog = page.getByRole("alertdialog", { name: t("pos.nullReceipt.title") });
    await dialog.getByRole("button", { name: t("pos.nullReceipt.confirm"), exact: true }).click();
    await expect(banner).toHaveCount(0, { timeout: 15_000 });
    await expect
      .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
      .toHaveLength(4);

    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);
  });

  test("@printer-state the unreachable fiskaltrust cloud prints original and Zweitschrift, signs late and lists the outage", async ({
    page,
    request,
  }) => {
    const tag = Math.random().toString(36).slice(2, 8);
    const seed = await seedPosData(request, tag);
    const printerId = await ensureReceiptPrinter(request, seed.headers);
    const candle = seed.articles[0]!;
    await setFiscalCloud(request, seed.headers, "unreachable");

    await signInAs(page, `/kassa/${seed.registerId}`, "user");
    await sellCash(page, candle.ean, candle.sellingPrice);
    await expect(page.getByText(t("receipts.print.outage"), { exact: true })).toBeVisible({
      timeout: 20_000,
    });
    // The original and its Zweitschrift are both printed: the fake records the pages of the job (one job, two pages, or two jobs).
    await expect
      .poll(
        async () => {
          const body = (await (
            await request.get(`/api/test/printers/${printerId}/prints`)
          ).json()) as {
            prints: { documentName: string; pages: string[] }[];
          };
          return body.prints
            .filter((print) => print.documentName.endsWith(` ${seed.registerName}`))
            .reduce((pages, print) => pages + print.pages.length, 0);
        },
        { timeout: 30_000 },
      )
      .toBeGreaterThanOrEqual(2);

    // The cloud answers again: the fake signs what piled up (late), the outage is listed with its kind.
    await setFiscalCloud(request, seed.headers, "ok");
    const sale = (await transactionIdsByNumber(request, seed))[0]!;
    // The catch-up signs in the background: the details are read again until the late signature shows.
    await signInAs(page, `/kassa/${seed.registerId}/buchungen/${sale.id}`, "user");
    await expect(async () => {
      await page.reload();
      await expect(page.getByText(/^Nachsigniert am /)).toBeVisible({ timeout: 2_000 });
    }).toPass({ timeout: 30_000 });

    await signInAs(page, `/admin/kassen/${seed.registerId}/fiskalisierung`, "admin");
    const outages = page.locator("section").filter({
      has: page.getByRole("heading", { name: t("fiscal.outages.title"), exact: true }),
    });
    await expect(
      outages.getByRole("cell", { name: t("fiscal.outages.kind.unreachable"), exact: true }),
    ).toBeVisible();

    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);
  });
});
