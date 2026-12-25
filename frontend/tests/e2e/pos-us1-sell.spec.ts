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

// Quickstart scenarios 3, 5 and 7 (specs/010-pos-checkout/quickstart.md), US1: select a register, scan and search
// articles into the basket, pay in cash, leave guard. Runs at 360 px (phone, touch), 1024 px (touch tablet) and 1280 px
// (desktop) with axe, overflow and touch-target checks. Names carry a random tag: the database persists across runs.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });

/** Types a scan or text and presses Enter, as the scanner does. */
async function scan(page: Page, input: string) {
  await scanField(page).fill(input);
  await scanField(page).press("Enter");
}

const basketLines = (page: Page) => page.getByTestId("basket-line");

const beforeUnloadPrevented = (page: Page) =>
  page.evaluate(() => {
    const event = new Event("beforeunload", { cancelable: true });
    window.dispatchEvent(event);
    return event.defaultPrevented;
  });

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US1 sale at ${viewportName}`, () => {
    test.use(config);

    test("scenarios 3, 5 and 7: select the register, sell two articles, pay in cash, leave guard", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed: PosSeed = await seedPosData(request, tag);
      const candle = seed.articles[0]!;
      const scented = seed.articles[1]!;

      // Scenario 3: the selection shows the register as ready and opens the sales screen.
      await signInAs(page, "user", "/kassa");
      const tile = page.getByRole("button", { name: new RegExp(`^${seed.registerName}`) });
      await expect(tile).toContainText(t("pos.status.none"));
      await tile.click();
      await page.getByRole("button", { name: t("pos.select.open") }).click();
      await expect.poll(() => new URL(page.url()).pathname).toBe(`/kassa/${seed.registerId}`);
      await expect(scanField(page)).toBeFocused();

      // Scenario 5, first part: the same article twice is one line with count 2.
      await scan(page, candle.ean);
      await scan(page, candle.ean);
      await expect(basketLines(page)).toHaveCount(1);
      await expect(basketLines(page)).toContainText(/2\s×/);

      // Scenario 5, second part: a text scan opens the search dialog prefilled; nothing is added before the pick.
      await scan(page, scented.name);
      const dialog = page.getByRole("dialog", { name: t("articles.search.dialog.title") });
      await expect(dialog).toBeVisible();
      await expect(dialog.getByRole("textbox", { name: "Name enthält" })).toHaveValue(scented.name);
      await dialog
        .getByRole("row", { name: new RegExp(scented.name) })
        .getByRole("button", { name: t("articles.search.dialog.pick") })
        .click();
      await expect(basketLines(page)).toHaveCount(2);

      // Payment: exact cash, the sale is recorded and the basket empties.
      const total = candle.sellingPrice * 2 + scented.sellingPrice;
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await page.getByRole("button", { name: t("pos.pay.exact") }).click();
      const status = await watchStatusBar(page);
      await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
      await status.expectMessage(new RegExp(`Verkauf \\d+ über ${money(total)} abgeschlossen\\.`));
      await expect(basketLines(page)).toHaveCount(0);

      // Scenario 7: a basket with lines is protected; discarding asks first, an empty basket leaves without a warning.
      await scan(page, candle.ean);
      await expect(basketLines(page)).toHaveCount(1);
      expect(await beforeUnloadPrevented(page)).toBe(true);

      await page.getByRole("button", { name: t("pos.action.discard") }).click();
      const confirm = page.getByRole("alertdialog", { name: t("pos.leave.title") });
      await confirm.getByRole("button", { name: t("common.cancel") }).click();
      await expect(basketLines(page)).toHaveCount(1);

      await page.getByRole("button", { name: t("pos.action.discard") }).click();
      await page
        .getByRole("alertdialog", { name: t("pos.leave.title") })
        .getByRole("button", { name: t("pos.leave.confirm") })
        .click();
      await expect(basketLines(page)).toHaveCount(0);
      expect(await beforeUnloadPrevented(page)).toBe(false);

      // Layout and accessibility at this viewport.
      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });
  });
}
