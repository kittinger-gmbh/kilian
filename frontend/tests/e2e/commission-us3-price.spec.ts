import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import {
  commissionArticle,
  commissionCategory,
  ean13,
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  expectTouchTargets,
  posViewports,
  seedPosData,
} from "./posHelpers";

// Feature 017, US3 (quickstart journey 3): an article without a stored price asks for one (button, scan, advanced search),
// two prices give two lines, an entered price can be corrected, and the sale records both. Runs at all three Kassa
// viewports. The focus checks matter here: the page is inert behind a modal dialog, which jsdom does not show.

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });
const basketLines = (page: Page) => page.getByTestId("basket-line");
const opener = (page: Page) =>
  page.getByRole("button", { name: t("pos.commission.title"), exact: true });

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

async function expectFits(page: Page) {
  await expectNoHorizontalOverflow(page);
  await expectTouchTargets(page);
  await expectNoAxeViolations(page);
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`Commission US3: enter the price (${viewportName})`, () => {
    test.use(config);

    test("journey 3: enter, merge, second line, correct, cancel and the sale", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      // A proceeds account: a line on a Verrechnungskonto cannot be signed before US5 of the feature.
      const group = `Karten ${tag}`;
      const categoryId = await commissionCategory(
        request,
        seed.headers,
        seed.proceedsAccountId,
        group,
      );
      const free = `Karten, freier Preis ${tag}`;
      const ean = ean13(`4007${String(parseInt(tag, 36) % 100_000_000).padStart(8, "0")}`);
      await commissionArticle(request, seed.headers, {
        name: free,
        vendorId: seed.vendorId,
        categoryId,
        sellingPrice: null,
        ean,
      });

      await page.goto(`/kassa/${seed.registerId}?as=user`);
      await expect(scanField(page)).toBeFocused();

      const price = page.getByRole("dialog", { name: t("pos.price.title") });
      const field = price.getByRole("textbox", { name: t("pos.price.field") });
      const apply = price.getByRole("button", { name: t("pos.price.apply") });
      const cancel = price.getByRole("button", { name: t("common.cancel") });
      const list = page.getByRole("dialog", { name: group });
      const add = list.getByRole("button", { name: t("pos.commission.add", { name: free }) });
      const priceButton = (value: number) =>
        page.getByRole("button", {
          name: t("pos.price.change", { price: formatEuro(value) }),
        });
      const countButton = (count: number) =>
        page.getByRole("button", {
          name: t("pos.line.countButton", { name: free, count: String(count) }),
        });
      const pickWithButton = async () => {
        await opener(page).click();
        await page.getByRole("button", { name: new RegExp(`^${group}`) }).click();
        await add.click();
        await expect(field).toBeFocused();
      };

      // The button: the dialog names the article; cancel shows the list again and adds nothing.
      await pickWithButton();
      await expect(price).toContainText(free);
      await expect(field).toHaveValue("");
      await expectFits(page);
      await cancel.click();
      await expect(price).toHaveCount(0);
      await expect(add).toBeFocused();
      await expect(basketLines(page)).toHaveCount(0);

      // Refused values stay in the dialog with a message at the field; 4,20 adds the line and closes everything.
      await add.click();
      await apply.click();
      await expect(price.getByRole("alert")).toHaveText(t("pos.price.required"));
      await field.fill("4,205");
      await field.press("Enter");
      await expect(price.getByRole("alert")).toHaveText(t("pos.price.invalid"));
      await expectFits(page);
      await field.fill("4,20");
      await field.press("Enter");
      await expect(page.getByRole("dialog")).toHaveCount(0);
      await expect(scanField(page)).toBeFocused();
      await expect(countButton(1)).toBeVisible();

      // A scan asks too, and the same price raises the count. A second scan while the dialog is open types the EAN into
      // the price field and is refused.
      await page.keyboard.type(ean);
      await page.keyboard.press("Enter");
      await expect(field).toBeFocused();
      await page.keyboard.type(ean);
      await page.keyboard.press("Enter");
      await expect(price.getByRole("alert")).toHaveText(t("pos.price.invalid"));
      await page.keyboard.type("4.20");
      await page.keyboard.press("Enter");
      await expect(page.getByRole("dialog")).toHaveCount(0);
      await expect(scanField(page)).toBeFocused();
      await expect(basketLines(page)).toHaveCount(1);
      await expect(countButton(2)).toBeVisible();

      // The advanced search asks too; another price makes a second line.
      await page.getByRole("button", { name: t("pos.search.advanced"), exact: true }).click();
      const search = page.getByRole("dialog", { name: t("articles.search.dialog.title") });
      await search.getByRole("textbox", { name: t("articles.search.name") }).fill(free);
      await search.getByRole("button", { name: t("articles.search.submit"), exact: true }).click();
      await search
        .getByRole("button", { name: t("articles.search.dialog.pick"), exact: true })
        .click();
      await expect(field).toBeFocused();
      await field.fill("5");
      await apply.click();
      await expect(page.getByRole("dialog")).toHaveCount(0);
      await expect(scanField(page)).toBeFocused();
      await expect(basketLines(page)).toHaveCount(2);
      await expectFits(page);

      // Correcting: cancel returns to the price button, Escape as well; a new price updates the line and the total.
      await priceButton(5).click();
      await expect(field).toHaveValue("5,00");
      await page.keyboard.press("Escape");
      await expect(price).toHaveCount(0);
      await expect(priceButton(5)).toBeFocused();
      await priceButton(5).click();
      await page.keyboard.type("6");
      await page.keyboard.press("Enter");
      await expect(price).toHaveCount(0);
      await expect(scanField(page)).toBeFocused();
      await expect(priceButton(6)).toBeVisible();
      await expect(basketLines(page)).toHaveCount(2);

      // The sale: 2 × 4,20 and 1 × 6,00 as separate lines of one article.
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await page.getByRole("button", { name: t("pos.pay.exact") }).click();
      const recorded = page.waitForResponse(
        (response) => response.url().endsWith("/sales") && response.request().method() === "POST",
      );
      await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
      const sale = (await (await recorded).json()) as {
        amount: number;
        lines: { unitPrice: number; count: number }[];
      };
      expect(sale.lines.map((line) => [line.unitPrice, line.count])).toEqual([
        [4.2, 2],
        [6, 1],
      ]);
      expect(sale.amount).toBe(14.4);
      await expect(
        page.getByText(new RegExp(`Verkauf \\d+ über ${money(14.4)} abgeschlossen\\.`)),
      ).toBeVisible();
      await expect(basketLines(page)).toHaveCount(0);
    });
  });
}
