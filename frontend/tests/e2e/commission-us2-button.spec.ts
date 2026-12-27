import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import {
  commissionArticle,
  commissionCategory,
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  expectTouchTargets,
  posViewports,
  seedPosData,
} from "./posHelpers";

// Feature 017, US2 (quickstart journey 2): "Kommissionsware" → tile → plus puts the article into the basket, closes the
// dialog and returns the focus to the scan field. Runs at all three Kassa viewports. Other specs create subcategories
// too, so this spec selects its own tile by its tagged name.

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
  test.describe(`Commission US2: sell with the button (${viewportName})`, () => {
    test.use(config);

    test("journey 2: tile, plus, count 1, again count 2, and the sale", async ({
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
      const priced = `Karten 3,50 € ${tag}`;
      const free = `Karten, freier Preis ${tag}`;
      for (const [name, sellingPrice] of [
        [priced, 3.5],
        [free, null],
      ] as const) {
        await commissionArticle(request, seed.headers, {
          name,
          vendorId: seed.vendorId,
          categoryId,
          sellingPrice,
        });
      }

      await page.goto(`/kassa/${seed.registerId}?as=user`);
      await expect(scanField(page)).toBeFocused();

      const dialog = page.getByRole("dialog");
      const tile = dialog.getByRole("button", { name: new RegExp(`^${group}`) });
      const add = dialog.getByRole("button", {
        name: t("pos.commission.add", { name: priced }),
      });

      // The tiles, with their number of articles.
      await opener(page).click();
      await expect(dialog).toHaveAccessibleName(t("pos.commission.title"));
      await expect(tile).toContainText(t("pos.commission.count", { count: 2 }));
      await expectFits(page);

      // The list of the subcategory, and back.
      await tile.click();
      await expect(dialog).toHaveAccessibleName(group);
      await expect(dialog.getByRole("listitem").filter({ hasText: priced })).toContainText(
        new RegExp(money(3.5)),
      );
      await expect(dialog.getByRole("listitem").filter({ hasText: free })).toContainText(
        t("articles.price.free"),
      );
      await expectFits(page);
      await dialog.getByRole("button", { name: t("pos.commission.back") }).click();
      await expect(tile).toBeFocused();

      // Escape closes without adding and returns to the scan field.
      await page.keyboard.press("Escape");
      await expect(dialog).toHaveCount(0);
      await expect(scanField(page)).toBeFocused();
      await expect(basketLines(page)).toHaveCount(0);

      // Plus adds, closes and returns to the scan field; the same article again raises the count.
      for (const count of [1, 2]) {
        await opener(page).click();
        await tile.click();
        await add.click();
        await expect(dialog).toHaveCount(0);
        await expect(scanField(page)).toBeFocused();
        await expect(basketLines(page)).toHaveCount(1);
        await expect(
          page.getByRole("button", {
            name: t("pos.line.countButton", { name: priced, count: String(count) }),
          }),
        ).toBeVisible();
      }
      await expectFits(page);

      // The sale is recorded with both.
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await expect(opener(page)).toHaveCount(0);
      await page.getByRole("button", { name: t("pos.pay.exact") }).click();
      await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
      await expect(
        page.getByText(new RegExp(`Verkauf \\d+ über ${money(7)} abgeschlossen\\.`)),
      ).toBeVisible();
      await expect(basketLines(page)).toHaveCount(0);
    });
  });
}
