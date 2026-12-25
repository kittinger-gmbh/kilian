import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import {
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  expectTouchTargets,
  posViewports,
  seedPosData,
  type PosSeed,
} from "./posHelpers";
import { watchStatusBar } from "./support/statusBar";

// Quickstart scenario 6 (specs/010-pos-checkout/quickstart.md), US6: a 10 % discount on the whole sale is distributed
// over the lines (largest remainder) for the details and the tax totals; with a return line in the basket the discount
// is refused with the hint. Runs at 360 px, 1024 px (touch) and 1280 px with axe, overflow and touch-target checks.
// Names carry a random tag: the database persists across runs.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/ /g, "\\s");

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });

async function scan(page: Page, input: string) {
  await scanField(page).fill(input);
  await scanField(page).press("Enter");
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US6 transaction discount at ${viewportName}`, () => {
    test.use(config);

    test("scenario 6: 10 % of the sale is distributed over the lines and refused with return lines", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed: PosSeed = await seedPosData(request, tag);
      const candle = seed.articles[0]!; // 4,99 €, 20 %
      const scented = seed.articles[1]!; // 9,90 €, 10 %

      // Basket: one candle and two scented candles, subtotal 24,79 €.
      await signInAs(page, "user", "/kassa");
      await page.getByRole("button", { name: new RegExp(`^${seed.registerName}`) }).click();
      await page.getByRole("button", { name: t("pos.select.open") }).click();
      await scan(page, candle.ean);
      await scan(page, scented.ean);
      await scan(page, scented.ean);

      // 10 % discount: 2,48 € (largest remainder: candle 0,50 €, scented 1,98 €), total 22,31 €.
      await page.getByRole("button", { name: t("pos.action.transactionDiscount") }).click();
      const dialog = page.getByRole("dialog", { name: t("pos.discount.title") });
      await dialog.getByRole("radio", { name: t("pos.discount.percent") }).click();
      await dialog.getByRole("button", { name: /^Prozent/ }).click();
      await page.getByRole("button", { name: "1", exact: true }).click();
      await page.getByRole("button", { name: "0", exact: true }).click();
      await page.getByRole("button", { name: t("numberPad.ok"), exact: true }).click();
      await dialog.getByRole("button", { name: "Übernehmen" }).click();
      // The totals are a description list: the term and its definition are separate elements.
      const totals = page.getByRole("region", { name: t("pos.sale.sticky") });
      const figure = (term: RegExp) =>
        totals.locator("dt", { hasText: term }).locator("xpath=following-sibling::dd[1]");
      await expect(figure(/^Rabatt 10 %$/)).toHaveText(new RegExp(`^−${money(2.48)}`));
      await expect(figure(/^Summe$/)).toHaveText(new RegExp(`^${money(22.31)}$`));

      // Payment: exact, the sale is recorded with the discount.
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await page.getByRole("button", { name: t("pos.pay.exact") }).click();
      const status = await watchStatusBar(page);
      await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
      await status.expectMessage(new RegExp(`Verkauf \\d+ über ${money(22.31)} abgeschlossen\\.`));

      // Details: the distributed shares per line and the tax totals of the discounted gross (20 %: 3,74 / 0,75 net and tax
      // of 4,49 €; 10 %: 16,20 / 1,62 of 17,82 €).
      await signInAs(page, "user", `/kassa/${seed.registerId}/uebersicht`);
      await page.getByRole("button", { name: /^Belege/ }).click();
      await page.locator('a[href*="/buchungen/"]').first().click();
      const lines = page.getByRole("table", { name: t("pos.sale.basket") });
      await expect(lines).toContainText(new RegExp(`−${money(0.5)}`));
      await expect(lines).toContainText(new RegExp(`−${money(1.98)}`));
      const taxTable = page.getByRole("table", { name: t("pos.details.taxTable") });
      await expect(taxTable).toContainText(new RegExp(money(0.75)));
      await expect(taxTable).toContainText(new RegExp(money(1.62)));

      // With a return line the transaction discount is refused and the dialog says why.
      await signInAs(page, "user", `/kassa/${seed.registerId}`);
      await scan(page, candle.ean);
      await page.getByRole("button", { name: `${candle.name}: eine Einheit weniger` }).click();
      await page.getByRole("button", { name: t("pos.action.transactionDiscount") }).click();
      const refused = page.getByRole("dialog", { name: t("pos.discount.title") });
      await expect(refused.getByText(t("pos.discount.withReturns"))).toBeVisible();
      await expect(refused.getByRole("button", { name: "Übernehmen" })).toBeDisabled();

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });
  });
}
