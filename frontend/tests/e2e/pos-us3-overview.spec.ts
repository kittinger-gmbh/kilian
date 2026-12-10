import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/sections/articles/formatEuro";
import {
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  expectTouchTargets,
  posViewports,
  seedPosData,
  type PosSeed,
} from "./posHelpers";

// Quickstart scenario 9 (specs/010-pos-checkout/quickstart.md), US3: the overview of a register's day and a transaction's
// details. The register is seeded fresh for every run, so its figures are exact: one sale of one article. Runs at 360 px
// (phone, touch), 1024 px (touch tablet) and 1280 px (desktop) with axe, overflow and touch-target checks.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });

/** Figures of the overview: the `dd` next to a `dt` with the label. */
const figure = (page: Page, label: string | RegExp) =>
  page.locator("dt", { hasText: label }).locator("xpath=..").locator("dd");

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US3 overview at ${viewportName}`, () => {
    test.use(config);

    test("scenario 9: the overview figures match the sale, the sale's details show its tax", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed: PosSeed = await seedPosData(request, tag);
      const candle = seed.articles[0]!;

      // One sale of one article at cash, exact amount, so that the day's figures are known.
      await signInAs(page, "user", `/kassa/${seed.registerId}`);
      await scanField(page).fill(candle.ean);
      await scanField(page).press("Enter");
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await page.getByRole("button", { name: t("pos.pay.exact") }).click();
      await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
      await expect(page.getByText(/Verkauf \d+ über .* abgeschlossen\./)).toBeVisible();

      // The overview: the balance is the most prominent figure; the target balance equals it.
      await signInAs(page, "user", `/kassa/${seed.registerId}/uebersicht`);
      await expect(
        page.getByRole("heading", {
          level: 1,
          name: /^Tagesabschluss /,
        }),
      ).toBeVisible();
      await expect(
        page.getByText(new RegExp(`Kassastand\\s${money(candle.sellingPrice)}`)),
      ).toBeVisible();
      // The calculation of the target balance (issue #120): opening balance + gross sales = Soll-Kassastand.
      const calculation = page.getByRole("table", { name: t("pos.closing.calc.title") });
      const calcRow = (label: string) => calculation.getByRole("row").filter({ hasText: label });
      await expect(calcRow(t("pos.overview.openingBalance"))).toContainText(new RegExp(money(0)));
      await expect(calcRow(t("pos.overview.turnover"))).toContainText(
        new RegExp(money(candle.sellingPrice)),
      );
      await expect(calcRow(t("pos.closing.calc.expected"))).toContainText(
        new RegExp(money(candle.sellingPrice)),
      );
      await expect(figure(page, t("pos.overview.sales"))).toHaveText("1");

      // The tax table shows the sale at the rate of the article (20 %).
      const taxTable = page.getByRole("table", { name: t("pos.overview.taxTable") });
      await expect(taxTable.getByRole("row", { name: /20/ })).toContainText(
        new RegExp(money(candle.sellingPrice)),
      );

      // The transaction table lists the sale; its number opens the details with the lines and the tax table.
      await page.getByRole("button", { name: /^Belege/ }).click();
      const transactions = page.getByRole("table", { name: t("pos.closing.receipts") });
      const saleRow = transactions.getByRole("row", { name: new RegExp(t("pos.kind.sale")) });
      await expect(saleRow).toBeVisible();
      await saleRow.getByRole("link").click();
      await expect(page.getByRole("heading", { level: 1, name: /^Verkauf \d+$/ })).toBeVisible();
      await expect(page.getByRole("table", { name: t("pos.sale.basket") })).toBeVisible();
      await expect(page.getByRole("table", { name: t("pos.details.taxTable") })).toContainText(
        new RegExp(money(candle.sellingPrice)),
      );

      // Layout and accessibility on the details page, then on the overview.
      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
      await page.getByRole("link", { name: t("common.back") }).click();
      await expect(page.getByRole("heading", { level: 1, name: /^Tagesabschluss / })).toBeVisible();
      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });
  });
}
