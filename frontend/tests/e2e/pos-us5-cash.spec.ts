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

// Quickstart scenario 4 (specs/010-pos-checkout/quickstart.md), US5: deposit 100,00 € "Wechselgeld", a withdrawal of
// 150,00 € is refused ("In der Kassa sind nur 100,00 €."), a withdrawal of 60,00 € leaves 40,00 €. Runs at 360 px
// (phone, touch), 1024 px (touch tablet) and 1280 px (desktop) with axe, overflow and touch-target checks.
// Names carry a random tag: the database persists across runs.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/ /g, "\\s");

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** Types an amount on the number pad of the open dialog and confirms with OK. */
async function typeOnPad(page: Page, keys: string[]) {
  await page
    .getByRole("button", { name: /^(Betrag|Einlage|Entnahme)/ })
    .last()
    .click();
  for (const key of keys) {
    await page.getByRole("group").getByRole("button", { name: key, exact: true }).click();
  }
  await page.getByRole("button", { name: t("numberPad.ok"), exact: true }).click();
}

/** Opens the cash dialog of the sales page ("Einlage" or "Entnahme") and enters the amount and reason. */
async function cashMovement(page: Page, action: string, keys: string[], reason: string) {
  await page.getByRole("button", { name: action, exact: true }).click();
  const dialog = page.getByRole("alertdialog", { name: action });
  await expect(dialog).toBeVisible();
  await typeOnPad(page, keys);
  await dialog.getByRole("textbox", { name: t("pos.cash.reason") }).fill(reason);
  await dialog.getByRole("button", { name: t("pos.cash.save") }).click();
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US5 cash movements at ${viewportName}`, () => {
    test.use(config);

    test("scenario 4: deposit, refused withdrawal, withdrawal leaves the balance", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed: PosSeed = await seedPosData(request, tag);
      const tile = () => page.getByRole("button", { name: new RegExp(`^${seed.registerName}`) });

      // Deposit 100,00 € "Wechselgeld" opens the day: the selection shows the balance and transaction 1.
      await signInAs(page, "user", "/kassa");
      await tile().click();
      await page.getByRole("button", { name: t("pos.select.open") }).click();
      await expect.poll(() => new URL(page.url()).pathname).toBe(`/kassa/${seed.registerId}`);
      await cashMovement(page, t("pos.action.deposit"), ["1", "0", "0"], "Wechselgeld");
      await expect(
        // Number 2: the start receipt (feature 012) is the register's first transaction number.
        page.getByText(new RegExp(`Einlage 2 über ${money(100)} gespeichert\\.`)),
      ).toBeVisible();

      // Withdrawal of 150,00 € is refused: the text names the available amount, the dialog stays open.
      await cashMovement(page, t("pos.action.withdrawal"), ["1", "5", "0"], "Einkauf");
      await expect(
        page.getByText(new RegExp(`In der Kassa sind nur ${money(100)}\\.`)),
      ).toBeVisible();
      await page
        .getByRole("button", { name: t("common.cancel") })
        .last()
        .click();

      // Withdrawal of 60,00 € is recorded as transaction 3 (after the start receipt and the deposit) and leaves 40,00 €.
      await cashMovement(page, t("pos.action.withdrawal"), ["6", "0"], "Einkauf");
      await expect(
        page.getByText(new RegExp(`Entnahme 3 über ${money(60)} gespeichert\\.`)),
      ).toBeVisible();
      // "Kasse wechseln" shows the selection; a plain /kassa would reopen the last register.
      await page
        .getByRole("main")
        .getByRole("link", { name: t("nav.pos.switch") })
        .click();
      await expect(tile()).toContainText(new RegExp(`Kassastand\\s${money(40)}`));

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });
  });
}
