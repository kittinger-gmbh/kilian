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

// Quickstart scenario 8 (specs/010-pos-checkout/quickstart.md), US7: cancel sale 2 from its details after the
// confirmation "Verkauf {Nr} stornieren?"; the cancellation is Storno 4 on the same day, balance and stock are back,
// the sale shows "Storniert", the cancellation "Storno zu Verkauf {Nr}", and neither offers "Stornieren" any more.
// Runs at 360 px, 1024 px (touch) and 1280 px with axe, overflow and touch-target checks.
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
  test.describe(`US7 cancellation at ${viewportName}`, () => {
    test.use(config);

    test("scenario 8: cancel a sale from its details; balance and links follow; no second cancellation", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed: PosSeed = await seedPosData(request, tag);
      const candle = seed.articles[0]!; // 4,99 €
      const scented = seed.articles[1]!; // 9,90 €
      const total = candle.sellingPrice + scented.sellingPrice * 2; // 24,79 €
      const tile = () => page.getByRole("button", { name: new RegExp(`^${seed.registerName}`) });

      // Sale 1 of the register: one candle and two scented candles, paid exactly.
      await signInAs(page, "user", "/kassa");
      await tile().click();
      await page.getByRole("button", { name: t("pos.select.open") }).click();
      await scan(page, candle.ean);
      await scan(page, scented.ean);
      await scan(page, scented.ean);
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await page.getByRole("button", { name: t("pos.pay.exact") }).click();
      const status = await watchStatusBar(page);
      await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
      await status.expectMessage(new RegExp(`Verkauf \\d+ über ${money(total)} abgeschlossen\\.`));

      // Overview: open the sale's details and cancel it after the confirmation with its amount.
      await signInAs(page, "user", `/kassa/${seed.registerId}/uebersicht`);
      await page.getByRole("button", { name: /^Belege/ }).click();
      await page.locator('a[href*="/buchungen/"]').first().click();
      await page.getByRole("button", { name: t("pos.cancel.action"), exact: true }).click();
      const dialog = page.getByRole("alertdialog", { name: /Verkauf \d+ stornieren\?/ });
      await expect(dialog.getByText(new RegExp(`${money(total)} werden ausgezahlt`))).toBeVisible();
      await dialog.getByRole("button", { name: t("pos.cancel.confirm"), exact: true }).click();

      // Sale shows Storniert with the link to Storno 4; the cancellation links back and offers no action.
      await expect(page.getByText(t("pos.tx.cancelled"))).toBeVisible();
      await page.getByRole("link", { name: /^Storno \d+$/ }).click();
      await expect(page.getByRole("heading", { level: 1, name: /^Storno \d+$/ })).toBeVisible();
      await expect(page.getByRole("link", { name: /^Storno zu Verkauf \d+$/ })).toBeVisible();
      await expect(
        page.getByRole("button", { name: t("pos.cancel.action"), exact: true }),
      ).toHaveCount(0);

      // Balance is back at zero; the register starts from 0,00 €.
      // "Kasse wechseln" shows the selection; a plain /kassa would reopen the last register.
      await page
        .getByRole("main")
        .getByRole("link", { name: t("nav.pos.switch") })
        .click();
      await expect(tile()).toContainText(new RegExp(`Kassastand\\s${money(0)}`));

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });
  });
}
