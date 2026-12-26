import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import {
  ean13,
  pairCardTerminal,
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  expectTouchTargets,
  posViewports,
  seedPosData,
  type PosSeed,
} from "./posHelpers";
import { watchStatusBar } from "./support/statusBar";

// Feature 013 (card payments with SumUp Solo), US5 (specs/013-card-payments-sumup/tasks.md T062; quickstart.md scenario 10).
// Runs at 360 px and 1280 px with axe, overflow and touch-target checks. The fake SumUp reader of a pairing code is
// "rdr_fake_{code}": whole-euro amounts succeed on their own, other amounts stay pending until the test completes them.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/ /g, "\\s");

/** SC-002: the confirmation shows within 5 s of the terminal's result. */
const WITHIN_MS = 5_000;

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });

async function scan(page: Page, input: string) {
  await scanField(page).fill(input);
  await scanField(page).press("Enter");
}

const basketLines = (page: Page) => page.getByTestId("basket-line");
const cardSegment = (page: Page) =>
  page.getByRole("radio", { name: t("pos.pay.card"), exact: true });
const splitSegment = (page: Page) =>
  page.getByRole("radio", { name: t("pos.pay.split"), exact: true });
const startButton = (page: Page) => page.getByRole("button", { name: t("pos.pay.cardStart") });
const restButton = (page: Page) => page.getByRole("button", { name: t("pos.pay.splitStart") });
const submit = (page: Page) => page.getByRole("button", { name: t("pos.closing.submit") });
const totalField = (page: Page) => page.getByRole("textbox", { name: t("pos.closing.total") });

/** Types a whole-euro amount into the number pad that `button` opens, then confirms with OK. */
async function enterAmount(page: Page, button: Locator, title: string, digits: string) {
  await button.click();
  const pad = page.getByRole("dialog", { name: title });
  for (const digit of digits) {
    await pad.getByRole("button", { name: digit, exact: true }).click();
  }
  await pad.getByRole("button", { name: "OK", exact: true }).click();
}

/** Enters a count: on a coarse pointer the field is read-only and a tap opens the number pad (design-guidelines 3p). */
async function enterCount(page: Page, text: string) {
  // The count opens as the denomination dialog; these scenarios count a total instead.
  await page.getByRole("button", { name: t("pos.closing.count.done") }).click();
  await page.getByRole("radio", { name: t("pos.closing.mode.total") }).click();
  const field = totalField(page);
  const coarse = await page.evaluate(() => window.matchMedia("(pointer: coarse)").matches);
  if (!coarse) {
    await field.fill(text);
    return;
  }
  await field.click();
  const pad = page
    .getByRole("dialog")
    .filter({ has: page.getByRole("button", { name: t("numberPad.ok"), exact: true }) });
  await expect(pad).toBeVisible();
  const clear = pad.getByRole("button", { name: t("numberPad.delete") });
  for (let remaining = (await field.inputValue()).length; remaining > 0; remaining--) {
    await clear.click();
  }
  for (const key of text) {
    await pad.getByRole("button", { name: key, exact: true }).click();
  }
  await pad.getByRole("button", { name: t("numberPad.ok"), exact: true }).click();
}

/** A fake pairing code nothing has used in this app instance yet, most likely. */
function pairingCode(): string {
  return `TEST${String(1000 + Math.floor(Math.random() * 8999))}`;
}

/** Pairs a terminal through the API and assigns it to the seeded register; returns the fake reader's id. */
async function assignTerminal(request: APIRequestContext, seed: PosSeed, tag: string) {
  const terminal = await pairCardTerminal(
    request,
    seed.headers,
    `Solo Abschluss ${tag}`,
    pairingCode,
  );
  const code = terminal.code;

  const register = (await (
    await request.get(`/api/registers/${seed.registerId}`, { headers: seed.headers })
  ).json()) as {
    name: string;
    etag: string;
    location: { id: string };
    account: { id: string };
    receiptPrinter: { id: string } | null;
  };
  const updated = await request.put(`/api/registers/${seed.registerId}`, {
    headers: { ...seed.headers, "If-Match": register.etag },
    data: {
      name: register.name,
      locationId: register.location.id,
      accountId: register.account.id,
      receiptPrinterId: register.receiptPrinter?.id ?? null,
      cardTerminalId: terminal.id,
    },
  });
  expect(updated.status(), "assign terminal").toBe(200);
  return `rdr_fake_${code}`;
}

/** An article with the given selling price; the EAN carries the tag so repeated runs do not collide. */
async function articleWithPrice(
  request: APIRequestContext,
  seed: PosSeed,
  tag: string,
  offset: number,
  sellingPrice: number,
): Promise<{ name: string; ean: string }> {
  const name = `Abschluss ${tag} ${formatEuro(sellingPrice)}`;
  const block = (parseInt(tag, 36) % 400000) * 10;
  const ean = ean13(`4008${String(block + offset).padStart(8, "0")}`);
  const response = await request.post("/api/articles", {
    headers: seed.headers,
    data: {
      name,
      vendorId: seed.vendorId,
      categoryId: seed.categoryId,
      buyingPrice: 2.5,
      sellingPrice,
      eans: [ean],
      generateCustomEan: false,
    },
  });
  expect(response.status(), "create article").toBe(201);
  return { name, ean };
}

/** Ends the pending checkout of a reader as paid; 409 means the fake already completed it by itself. */
async function completeCheckout(request: APIRequestContext, readerId: string) {
  const response = await request.post(`/api/test/sumup/readers/${readerId}/complete`);
  expect([204, 409], "complete checkout").toContain(response.status());
}

/** The cash count the day must reach: the Soll-Bestand of the open day, as the closing shows it. */
async function expectedBalance(request: APIRequestContext, seed: PosSeed): Promise<number> {
  const response = await request.get(`/api/pos/registers/${seed.registerId}/overview?page=1`, {
    headers: seed.headers,
  });
  expect(response.status(), "overview").toBe(200);
  const body = (await response.json()) as { day: { figures: { expectedBalance: number } } };
  return Number(body.day.figures.expectedBalance);
}

/** A cash count as the closing field reads it ("120,00"). */
const countText = (value: number) => value.toFixed(2).replace(".", ",");

/** Opens the register, scans the article and goes to the payment step. */
async function toPaymentStep(page: Page, seed: PosSeed, ean: string) {
  await signInAs(page, "user", `/kassa/${seed.registerId}`);
  await expect(scanField(page)).toBeFocused();
  await scan(page, ean);
  await expect(basketLines(page)).toHaveCount(1);
  await page.getByRole("button", { name: t("pos.action.pay") }).click();
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US5 card figures and closing at ${viewportName}`, () => {
    test.use(config);

    test("the closing lists the card payments, counts the cash only and refuses while a card payment runs", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const readerId = await assignTerminal(request, seed, tag);
      const whole = await articleWithPrice(request, seed, tag, 11, 47);
      const split = await articleWithPrice(request, seed, tag, 12, 47.3);
      const pending = await articleWithPrice(request, seed, tag, 13, 0.99);

      // A card sale of 47,00 €: the fake succeeds on its own.
      await toPaymentStep(page, seed, whole.ean);
      await cardSegment(page).click();
      const cardSale = await watchStatusBar(page);
      await startButton(page).click();
      await cardSale.expectMessage(
        new RegExp(`Verkauf \\d+ über ${money(47)} abgeschlossen \\(Karte\\)\\.`),
        { timeout: 15_000 },
      );

      // A split sale of 47,30 €: 20,00 € cash, the rest by card, completed by the test.
      await scan(page, split.ean);
      await expect(basketLines(page)).toHaveCount(1);
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await splitSegment(page).click();
      await enterAmount(
        page,
        page.getByRole("button", { name: /^Bar-Anteil/ }),
        t("pos.pay.cashPart"),
        "20",
      );
      await enterAmount(
        page,
        page.getByRole("button", { name: /^Gegeben/ }),
        t("pos.pay.given"),
        "50",
      );
      await restButton(page).click();
      const splitSale = await watchStatusBar(page);
      await completeCheckout(request, readerId);
      await splitSale.expectMessage(
        new RegExp(`Verkauf \\d+ über ${money(47.3)} abgeschlossen \\(Bar \\+ Karte\\)\\.`),
        { timeout: WITHIN_MS },
      );

      // A third card payment of 0,99 € stays pending: the day cannot be closed while it runs. The closing is opened in a second
      // tab, and the checkout is completed right after the refusal shows: the deadline of this environment is 5 s from the start.
      await scan(page, pending.ean);
      await expect(basketLines(page)).toHaveCount(1);
      await page.getByRole("button", { name: t("pos.action.pay") }).click();
      await cardSegment(page).click();

      // The closing tab is prepared up to the final click before the payment starts, so that the 5 s deadline is not spent on
      // signing in and entering the count (a slow runner would let the payment time out before the refusal shows).
      const closingTab = await page.context().newPage();
      const expected = await expectedBalance(request, seed);
      await signInAs(closingTab, "user", `/kassa/${seed.registerId}/tagesabschluss`);
      await submit(closingTab).click();
      await enterCount(closingTab, countText(expected));
      await expectNoHorizontalOverflow(closingTab);
      await expect(submit(closingTab)).toBeEnabled();

      await Promise.all([
        page.waitForResponse(
          (response) =>
            response.request().method() === "POST" &&
            response.url().endsWith("/card-payment") &&
            response.ok(),
        ),
        startButton(page).click(),
      ]);
      await submit(closingTab).click();
      const refusal = closingTab.getByRole("alertdialog", { name: t("pos.closing.refusal.title") });
      await expect(refusal).toBeVisible();
      await expect(refusal.getByText(t("pos.refusal.cardPaymentRunning"))).toBeVisible();
      await completeCheckout(request, readerId);
      await expectNoAxeViolations(closingTab);
      await refusal.getByRole("button", { name: t("pos.refusal.close"), exact: true }).click();
      await closingTab.close();

      // The sale page follows the payment to its result. The sale text is only the lead of the receipt print and gives way to
      // "Beleg … gedruckt." within moments (while the page sat in the background it is gone before the check can run), so the
      // settled state is asserted: the payment step is left (the scan field is back), the basket is empty and the receipt is printed.
      await expect(scanField(page)).toBeVisible({ timeout: WITHIN_MS });
      await expect(basketLines(page)).toHaveCount(0);
      await expect(page.getByText(/Beleg .* gedruckt\./)).toBeVisible({ timeout: WITHIN_MS });

      // The day closes on the cash count, and the closing lists the card payments.
      await signInAs(page, "user", `/kassa/${seed.registerId}/tagesabschluss`);
      await page
        .getByRole("button", { name: new RegExp(`^${t("pos.closing.cards.title")}`) })
        .click();
      const cards = page.getByRole("region", {
        name: new RegExp(`^${t("pos.closing.cards.title")}`),
      });
      await expect(cards.getByText(formatEuro(47), { exact: true })).toBeVisible();
      await expect(cards.getByText(formatEuro(27.3), { exact: true })).toBeVisible();
      await expect(cards.getByText(formatEuro(0.99), { exact: true })).toBeVisible();
      await expect(
        cards.getByRole("row", { name: new RegExp(t("pos.closing.cards.total")) }),
      ).toContainText(formatEuro(75.29));
      await expect(page.getByText(t("pos.closing.cards.hint"))).toBeVisible();
      await expectNoAxeViolations(page);
      await expectTouchTargets(page);

      await submit(page).click();
      await enterCount(page, countText(expected));
      await expect(submit(page)).toBeEnabled();
      await submit(page).click();
      await expect.poll(() => new URL(page.url()).pathname).toBe("/kassa");
    });
  });
}
