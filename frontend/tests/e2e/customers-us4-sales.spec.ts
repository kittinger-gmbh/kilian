import { expect, test, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import { seedCustomer, posViewports } from "./fixtures/customers";
import {
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  seedPosData,
  type PosSeed,
} from "./posHelpers";
import { watchStatusBar } from "./support/statusBar";

// Quickstart journey 4 (US4, sales and revenue), specs/015-customer-management, and T089.
// Runs against the container of CI job `image-e2e` (E2E mode, test-auth adapter) at 1280 px, 1024 px (touch) and 360 px, with axe
// checks. Each test seeds its own customer under a random tag. The sales are rung up at the till with Anna's card (US2 links the
// customer), so the revenue and the Verkäufe rows come from real sales and a real cancellation.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });

async function signInAs(page: Page, path: string) {
  await page.goto(`${path}?as=admin`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** Opens the register of the seed on the sales screen (as the cashier, US2). */
async function openRegister(page: Page, seed: PosSeed) {
  await page.goto("/kassa?as=user");
  await expect(page.getByText(t("loading"))).toHaveCount(0);
  await page.getByRole("button", { name: new RegExp(`^${seed.registerName}`) }).click();
  await page.getByRole("button", { name: t("pos.select.open") }).click();
  await expect(scanField(page)).toBeFocused();
}

/** Types an EAN or a card number and presses Enter, as the scanner does. */
async function scan(page: Page, input: string) {
  await scanField(page).fill(input);
  await scanField(page).press("Enter");
}

/** Cash payment with the exact amount; waits for the success text of the sale. */
async function finalizeCash(page: Page, amount: number) {
  await page.getByRole("button", { name: t("pos.action.pay") }).click();
  await page.getByRole("button", { name: t("pos.pay.exact") }).click();
  const status = await watchStatusBar(page);
  await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
  await status.expectMessage(new RegExp(`Verkauf \\d+ über ${money(amount)} abgeschlossen\\.`));
}

/** The receipt of the newest sale of the register, opened from the day's list. */
async function openNewestReceipt(page: Page, seed: PosSeed) {
  await page.goto(`/kassa/${seed.registerId}/uebersicht?as=user`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
  await page.getByRole("button", { name: /^Belege/ }).click();
  await page.locator('a[href*="/buchungen/"]').first().click();
}

/** The group "Umsatz" of the details page (a labelled section). */
function revenueGroup(page: Page): Locator {
  return page
    .getByRole("heading", { level: 2, name: t("customers.group.revenue") })
    .locator("xpath=..");
}

/** The collapsible "Verkäufe" toggle (its name carries the count). */
function salesToggle(page: Page, count: number): Locator {
  return page.getByRole("button", { name: t("customers.sales.heading", { count: String(count) }) });
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US4 sales and revenue at ${viewportName}`, () => {
    test.use(config);

    test("journey 4: a customer without sales shows € 0,00 and an empty Verkäufe section", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const customer = await seedCustomer(request, tag, {
        firstName: `Ida ${tag}`,
        lastName: "Leer",
      });

      await signInAs(page, `/kunden/${customer.id}`);

      const group = revenueGroup(page);
      await expect(group).toBeVisible();
      await expect(
        group.getByText(t("customers.details.revenue", { amount: formatEuro(0) })),
      ).toBeVisible();
      await expect(
        group.getByText(t("customers.details.salesCount", { count: "0" })),
      ).toBeVisible();
      // Admins see the retention date of the customer (Aufbewahrungsfrist bis TT.MM.JJJJ).
      await expect(group.getByText(/^Aufbewahrungsfrist bis \d{2}\.\d{2}\.\d{4}$/)).toBeVisible();

      const toggle = salesToggle(page, 0);
      await expect(toggle).toHaveAttribute("aria-expanded", "false");
      await toggle.click();
      await expect(page.getByText(t("customers.sales.empty"))).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });

    test("journey 4: Anna's two sales and the cancellation of the second; the total is sale minus cancellation, rows open the receipt", async ({
      page,
      request,
    }) => {
      test.setTimeout(150_000);
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const anna = await seedCustomer(request, tag, {
        firstName: `Anna ${tag}`,
        lastName: "Muster",
      });
      const candle = seed.articles[0]!;
      const scented = seed.articles[1]!;

      // Sale 1: 4,99 € + 9,90 € = 14,89 €. Sale 2: 9,90 €, cancelled below.
      await openRegister(page, seed);
      await scan(page, anna.cardNumber!);
      await scan(page, candle.ean);
      await scan(page, scented.ean);
      await finalizeCash(page, 14.89);
      await scan(page, anna.cardNumber!);
      await scan(page, scented.ean);
      await finalizeCash(page, 9.9);

      // The newer sale is cancelled from its receipt; the cancellation is a third row of the customer's sales.
      await openNewestReceipt(page, seed);
      await page.getByRole("button", { name: t("pos.cancel.action"), exact: true }).click();
      await page
        .getByRole("alertdialog", { name: /Verkauf \d+ stornieren\?/ })
        .getByRole("button", { name: t("pos.cancel.confirm"), exact: true })
        .click();
      await expect(page.getByText(t("pos.tx.cancelled"))).toBeVisible();

      // Revenue = 14,89 € − 9,90 € + 9,90 € = 14,89 €; the cancelled sale is not counted.
      await signInAs(page, `/kunden/${anna.id}`);
      const group = revenueGroup(page);
      await expect(
        group.getByText(t("customers.details.revenue", { amount: formatEuro(14.89) })),
      ).toBeVisible();
      await expect(group.getByText(t("customers.details.salesCount.one"))).toBeVisible();

      await salesToggle(page, 3).click();
      const rows = page.locator("tbody tr");
      await expect(rows).toHaveCount(3);
      await rows.first().getByRole("link").click();
      await expect(page).toHaveURL(/\/kassa\/[0-9a-f-]{36}\/buchungen\/[0-9a-f-]{36}$/);
      // The URL changes before the receipt is rendered; axe and the overflow check need the loaded page.
      await expect(page.getByRole("heading", { level: 1 })).toBeVisible();

      // The URL changes before the receipt is loaded, while the customer page or the loading state still shows. The newest
      // row is the cancellation: axe waits for the heading of its receipt.
      await expect(page.getByRole("heading", { level: 1, name: /^Storno \d+$/ })).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });
  });
}
