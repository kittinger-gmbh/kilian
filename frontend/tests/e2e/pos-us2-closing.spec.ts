import { expect, test, type Locator, type Page } from "@playwright/test";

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

// Quickstart scenarios 10 and 12 (specs/010-pos-checkout/quickstart.md), US2: count the day by total and by
// denomination, a mismatch is refused, the closing blocks sales, reopening today's closing, and a closing racing a sale
// on a second device ("Inzwischen wurde gebucht"). Runs at 360 px (phone, touch), 1024 px (touch tablet) and 1280 px
// (desktop) with axe, overflow and touch-target checks. Names carry a random tag: the database persists across runs.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });

async function scan(page: Page, input: string) {
  await scanField(page).fill(input);
  await scanField(page).press("Enter");
}

const totalField = (page: Page) => page.getByRole("textbox", { name: "Gezählter Betrag" });
const countField = (page: Page, label: string) => page.getByRole("textbox", { name: label });
const submit = (page: Page) => page.getByRole("button", { name: t("pos.closing.submit") });

/** The count opens as the denomination dialog; closes it and switches to counting a total. */
async function countAsTotal(page: Page) {
  await page.getByRole("button", { name: t("pos.closing.count.done") }).click();
  await page.getByRole("radio", { name: "Gesamtbetrag" }).click();
}

/**
 * Enters a count: on a coarse pointer the field is read-only and a tap opens the number pad (design-guidelines 3p), so the
 * keys are pressed there; with a mouse and keyboard the field is typed into.
 */
async function enter(page: Page, field: Locator, text: string) {
  const coarse = await page.evaluate(() => window.matchMedia("(pointer: coarse)").matches);
  if (!coarse) {
    await field.fill(text);
    return;
  }
  await field.click();
  const pad = page
    .getByRole("dialog")
    .filter({ has: page.getByRole("button", { name: t("numberPad.ok"), exact: true }) })
    // The count dialog of the denominations contains the pad dialog: the pad is the innermost match.
    .last();
  await expect(pad).toBeVisible();
  const clear = pad.getByRole("button", { name: t("numberPad.delete") });
  for (let remaining = (await field.inputValue()).length; remaining > 0; remaining--) {
    await clear.click();
  }
  for (const key of text) {
    await pad.getByRole("button", { name: key, exact: true }).click();
  }
  await pad.getByRole("button", { name: t("numberPad.ok"), exact: true }).click();
  await expect(pad).toBeHidden();
}

/** Sells one article at its price, paying exactly. The sales page of the register must be open. */
async function sellOne(page: Page, ean: string, price: number) {
  await scan(page, ean);
  await page.getByRole("button", { name: t("pos.action.pay") }).click();
  await page.getByRole("button", { name: t("pos.pay.exact") }).click();
  const status = await watchStatusBar(page);
  await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
  await status.expectMessage(new RegExp(`Verkauf \\d+ über ${money(price)} abgeschlossen\\.`));
}

/** The difference line below the count: "Fehlbetrag −…", "Überschuss +…" or "Stimmt". */
async function expectDifference(page: Page, line: string) {
  await expect(page.getByText(new RegExp(line))).toBeVisible();
}

async function expectDialog(page: Page, title: string | RegExp): Promise<Locator> {
  const dialog = page.getByRole("alertdialog", { name: title });
  await expect(dialog).toBeVisible();
  return dialog;
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US2 closing at ${viewportName}`, () => {
    test.use(config);

    test("scenario 10: a shortage is refused, a denomination count closes the day, a sale is refused, reopen and close again", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed: PosSeed = await seedPosData(request, tag);
      const candle = seed.articles[0]!;
      const closingPath = `/kassa/${seed.registerId}/tagesabschluss`;

      // One sale of 4,99 €: the target of the count.
      await signInAs(page, "user", "/kassa");
      await page.getByRole("button", { name: new RegExp(`^${seed.registerName}`) }).click();
      await page.getByRole("button", { name: t("pos.select.open") }).click();
      await sellOne(page, candle.ean, candle.sellingPrice);

      // Total 0,10 € below: the shortage is shown, the button stays disabled, no booking is offered.
      await signInAs(page, "user", closingPath);
      // The review comes first; "Tag abschließen" there leads to the count.
      await submit(page).click();
      await expect(page.getByRole("heading", { name: /Tagesabschluss/ })).toBeVisible();
      await countAsTotal(page);
      await enter(page, totalField(page), "4,89");
      await expectDifference(page, `Fehlbetrag\\s−${money(0.1)}`);
      await expect(submit(page)).toBeDisabled();
      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);

      // Counting by denomination to the exact 4,99 €: "Stimmt", then the day closes and the selection shows it.
      await page.getByRole("radio", { name: "Nach Stückelung" }).click();
      await enter(page, countField(page, "2 €"), "2");
      await enter(page, countField(page, "50 ct"), "1");
      await enter(page, countField(page, "20 ct"), "2");
      await enter(page, countField(page, "5 ct"), "1");
      await enter(page, countField(page, "2 ct"), "2");
      await page.getByRole("button", { name: t("pos.closing.count.done") }).click();
      await expectDifference(page, t("pos.closing.equal"));
      await expect(submit(page)).toBeEnabled();
      await expectNoHorizontalOverflow(page);
      await submit(page).click();
      await expect.poll(() => new URL(page.url()).pathname).toBe("/kassa");
      await expect(
        page.getByRole("button", { name: new RegExp(`^${seed.registerName}`) }),
      ).toContainText(t("pos.status.closed"));

      // A sale on the closed day is refused by the banner: no scan field, the closed text is shown.
      await signInAs(page, "user", `/kassa/${seed.registerId}`);
      await expect(page.getByText(t("pos.banner.closed"))).toBeVisible();
      await expect(scanField(page)).toHaveCount(0);

      // Tagesabschlüsse: today's closing offers Tag wieder öffnen, which asks first.
      await signInAs(page, "user", `/kassa/${seed.registerId}/tagesabschluesse`);
      await page.getByRole("button", { name: t("pos.banner.reopen") }).click();
      const dialog = await expectDialog(page, "Kassentag wieder öffnen?");
      await dialog.getByRole("button", { name: t("pos.closings.reopen.confirm") }).click();
      await expect(page.getByText(t("pos.closings.reopened"))).toBeVisible();

      // Reopened: a sale is possible again and the day is closed once more.
      await signInAs(page, "user", `/kassa/${seed.registerId}`);
      await sellOne(page, candle.ean, candle.sellingPrice);
      await signInAs(page, "user", closingPath);
      // The review comes first; "Tag abschließen" there leads to the count.
      await submit(page).click();
      await countAsTotal(page);
      await enter(page, totalField(page), "9,98");
      await expectDifference(page, t("pos.closing.equal"));
      await submit(page).click();
      await expect.poll(() => new URL(page.url()).pathname).toBe("/kassa");
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });

    test("scenario 12: a closing counted against a stale count is refused with the new figures (second device)", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed: PosSeed = await seedPosData(request, tag);
      const candle = seed.articles[0]!;
      const closingPath = `/kassa/${seed.registerId}/tagesabschluss`;

      // Device A sells 4,99 € and opens the closing screen.
      await signInAs(page, "user", `/kassa/${seed.registerId}`);
      await sellOne(page, candle.ean, candle.sellingPrice);
      await signInAs(page, "user", closingPath);
      // The review comes first; "Tag abschließen" there leads to the count.
      await submit(page).click();
      await expect(page.getByRole("heading", { name: /Tagesabschluss/ })).toBeVisible();

      // Device B sells another 4,99 € while A is counting.
      const other = await page.context().newPage();
      await signInAs(other, "user", `/kassa/${seed.registerId}`);
      await sellOne(other, candle.ean, candle.sellingPrice);
      await other.close();

      // Device A counts what it saw: the server answers with the new figures and the dialog says why.
      await countAsTotal(page);
      await enter(page, totalField(page), "4,99");
      await submit(page).click();
      const dialog = await expectDialog(page, /.+/);
      await expect(dialog.getByText(t("pos.refusal.lastNumberChanged"))).toBeVisible();
      await dialog.getByRole("button").first().click();
      await expect(page.getByText(new RegExp(`Soll-Bestand\\s${money(9.98)}`))).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });
  });
}
