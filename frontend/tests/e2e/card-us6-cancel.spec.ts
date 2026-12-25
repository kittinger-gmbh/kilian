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

// Feature 013 (card payments with SumUp Solo), US6 (specs/013-card-payments-sumup/tasks.md T070; quickstart.md scenario 11).
// Runs at 360 px and 1280 px with axe, overflow and touch-target checks. The fake SumUp refunds every card payment except
// one of exactly 13,00 €, which it refuses with `refundNotAllowed`. Names carry a random tag: the database persists.

const cancelViewports = {
  phone360: posViewports.phone360,
  desktop1280: posViewports.desktop1280,
} as const;

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/ /g, "\\s");

/** SC-002: the outcome shows within 5 s of the terminal's result. */
const WITHIN_MS = 5_000;
/** Waiting for the card prompt is not the timed check; a loaded CI runner can take longer to show it. */
const PROMPT_MS = 15_000;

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
const cashPartButton = (page: Page) => page.getByRole("button", { name: /^Bar-Anteil/ });
const givenButton = (page: Page) => page.getByRole("button", { name: /^Gegeben/ });
const restButton = (page: Page) => page.getByRole("button", { name: t("pos.pay.splitStart") });
const startButton = (page: Page) => page.getByRole("button", { name: t("pos.pay.cardStart") });
const cancelAction = (page: Page) =>
  page.getByRole("button", { name: t("pos.cancel.action"), exact: true });
const paymentBlock = (page: Page) => page.getByRole("region", { name: t("pos.details.payment") });

/** Types a whole-euro amount into the number pad that `button` opens, then confirms with OK. */
async function enterAmount(page: Page, button: Locator, title: string, digits: string) {
  await button.click();
  const pad = page.getByRole("dialog", { name: title });
  for (const digit of digits) {
    await pad.getByRole("button", { name: digit, exact: true }).click();
  }
  await pad.getByRole("button", { name: "OK", exact: true }).click();
}

/** A fake pairing code nothing has used in this app instance yet, most likely. */
function pairingCode(): string {
  return `TEST${String(1000 + Math.floor(Math.random() * 8999))}`;
}

/** Pairs a terminal through the API and assigns it to the seeded register; returns the fake reader's id. */
async function assignTerminal(request: APIRequestContext, seed: PosSeed, tag: string) {
  const terminalName = `Solo Storno ${tag}`;
  const terminal = await pairCardTerminal(request, seed.headers, terminalName, pairingCode);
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
  return { readerId: `rdr_fake_${code}` };
}

/** An article with the given selling price; the EAN carries the tag so repeated runs do not collide. */
async function articleWithPrice(
  request: APIRequestContext,
  seed: PosSeed,
  tag: string,
  offset: number,
  sellingPrice: number,
): Promise<{ name: string; ean: string }> {
  const name = `Storno ${tag} ${formatEuro(sellingPrice)}`;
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

/** The cash balance of the register and its newest transaction. */
async function overview(request: APIRequestContext, seed: PosSeed) {
  const response = await request.get(`/api/pos/registers/${seed.registerId}/overview?page=1`, {
    headers: seed.headers,
  });
  expect(response.status(), "overview").toBe(200);
  const body = (await response.json()) as {
    balance: number;
    transactions: { id: string; number: number }[];
  };
  return { balance: Number(body.balance), latest: body.transactions[0] };
}

/** Opens the register, scans the article and goes to the payment step. */
async function toPaymentStep(page: Page, seed: PosSeed, ean: string) {
  await signInAs(page, "user", `/kassa/${seed.registerId}`);
  await expect(scanField(page)).toBeFocused();
  await scan(page, ean);
  await expect(basketLines(page)).toHaveCount(1);
  await page.getByRole("button", { name: t("pos.action.pay") }).click();
}

/** Opens the sale's details from the overview (its newest row) and presses Stornieren. */
async function openCancelDialog(page: Page, seed: PosSeed) {
  await signInAs(page, "user", `/kassa/${seed.registerId}/uebersicht`);
  await page.getByRole("button", { name: /^Belege/ }).click();
  await page.locator('a[href*="/buchungen/"]').first().click();
  await cancelAction(page).click();
  return page.getByRole("alertdialog", { name: /Verkauf \d+ stornieren\?/ });
}

for (const [viewportName, config] of Object.entries(cancelViewports)) {
  test.describe(`US6 card storno at ${viewportName}`, () => {
    test.use(config);

    test("47,00 € by card: the storno refunds the card, the Kassastand stays and the cancellation shows the refund", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const { readerId } = await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 2, 47);
      const before = await overview(request, seed);

      // Sell 47,00 € by card.
      await toPaymentStep(page, seed, article.ean);
      await cardSegment(page).click();
      await startButton(page).click();
      await expect(page.getByText(t("pos.card.progress.waitingForCard"))).toBeVisible({
        timeout: PROMPT_MS,
      });
      const status = await watchStatusBar(page);
      await completeCheckout(request, readerId);
      await status.expectMessage(
        new RegExp(`Verkauf \\d+ über ${money(47)} abgeschlossen \\(Karte\\)\\.`),
        { timeout: WITHIN_MS },
      );
      const afterSale = await overview(request, seed);
      expect(afterSale.balance - before.balance).toBeCloseTo(0, 2);

      // Storno: the confirmation names the card refund and no cash payout.
      const dialog = await openCancelDialog(page, seed);
      await expect(
        dialog.getByText(new RegExp(`${money(47)} werden auf die Karte zurückerstattet\\.`)),
      ).toBeVisible();
      await expect(dialog.getByText(/werden bar ausbezahlt/)).toHaveCount(0);
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await dialog.getByRole("button", { name: t("pos.cancel.confirm"), exact: true }).click();

      // The sale is Storniert; the cancellation shows the refund of the card part.
      await expect(page.getByText(t("pos.tx.cancelled"))).toBeVisible({ timeout: WITHIN_MS });
      await page.getByRole("link", { name: /^Storno \d+$/ }).click();
      await expect(page.getByRole("heading", { level: 1, name: /^Storno \d+$/ })).toBeVisible();
      await expect(
        paymentBlock(page).getByText(new RegExp(`−${money(47)} \\(Erstattung\\)`)),
      ).toBeVisible();
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);

      // The Kassastand is back where it was before the sale.
      const after = await overview(request, seed);
      expect(after.balance).toBeCloseTo(before.balance, 2);
    });

    test("47,30 € split with 20,00 € cash: the storno refunds 27,30 € to the card and pays 20,00 € out in cash", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const { readerId } = await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 3, 47.3);
      const before = await overview(request, seed);

      // Sell with 20,00 € cash and the rest by card.
      await toPaymentStep(page, seed, article.ean);
      await splitSegment(page).click();
      await enterAmount(page, cashPartButton(page), t("pos.pay.cashPart"), "20");
      await enterAmount(page, givenButton(page), t("pos.pay.given"), "50");
      await restButton(page).click();
      await expect(page.getByText(t("pos.card.progress.waitingForCard"))).toBeVisible({
        timeout: PROMPT_MS,
      });
      const status = await watchStatusBar(page);
      await completeCheckout(request, readerId);
      await status.expectMessage(
        new RegExp(`Verkauf \\d+ über ${money(47.3)} abgeschlossen \\(Bar \\+ Karte\\)\\.`),
        { timeout: WITHIN_MS },
      );
      const afterSale = await overview(request, seed);
      expect(afterSale.balance - before.balance).toBeCloseTo(20, 2);

      // Storno: the card part goes back to the card, the cash part is paid out.
      const dialog = await openCancelDialog(page, seed);
      await expect(
        dialog.getByText(
          new RegExp(
            `${money(27.3)} werden auf die Karte zurückerstattet\\. ${money(20)} werden bar ausbezahlt\\.`,
          ),
        ),
      ).toBeVisible();
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await dialog.getByRole("button", { name: t("pos.cancel.confirm"), exact: true }).click();

      await expect(page.getByText(t("pos.tx.cancelled"))).toBeVisible({ timeout: WITHIN_MS });
      await page.getByRole("link", { name: /^Storno \d+$/ }).click();
      await expect(
        paymentBlock(page).getByText(new RegExp(`−${money(27.3)} \\(Erstattung\\)`)),
      ).toBeVisible();
      await expectNoAxeViolations(page);

      // Both parts are reverted: the Kassastand is back where it was before the sale.
      const after = await overview(request, seed);
      expect(after.balance).toBeCloseTo(before.balance, 2);
    });

    test("13,00 € by card: SumUp refuses the refund, the refusal names the failure and nothing is recorded", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const { readerId } = await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 4, 13);

      await toPaymentStep(page, seed, article.ean);
      await cardSegment(page).click();
      await startButton(page).click();
      await expect(page.getByText(t("pos.card.progress.waitingForCard"))).toBeVisible({
        timeout: PROMPT_MS,
      });
      const status = await watchStatusBar(page);
      await completeCheckout(request, readerId);
      await status.expectMessage(
        new RegExp(`Verkauf \\d+ über ${money(13)} abgeschlossen \\(Karte\\)\\.`),
        { timeout: WITHIN_MS },
      );
      const afterSale = await overview(request, seed);

      // Storno: the refund is refused; the dialog names the failure and the SumUp setting.
      const dialog = await openCancelDialog(page, seed);
      await dialog.getByRole("button", { name: t("pos.cancel.confirm"), exact: true }).click();
      const refusal = page.getByRole("alertdialog", { name: t("pos.refusal.title") });
      await expect(
        refusal.getByText(
          new RegExp(
            `${t("pos.refusal.cardRefundFailed")} ${t("pos.refusal.refundNotAllowed")}`.replace(
              /\./g,
              "\\.",
            ),
          ),
        ),
      ).toBeVisible({ timeout: WITHIN_MS });
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);
      await refusal.getByRole("button", { name: t("pos.refusal.close"), exact: true }).click();

      // Nothing is recorded: the sale is not Storniert and the Kassastand is unchanged.
      await expect(page.getByText(t("pos.tx.cancelled"))).toHaveCount(0);
      await expect(page.getByRole("link", { name: /^Storno \d+$/ })).toHaveCount(0);
      const after = await overview(request, seed);
      expect(after.balance).toBeCloseTo(afterSale.balance, 2);
    });
  });
}
