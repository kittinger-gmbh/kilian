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

// Feature 013 (card payments with SumUp Solo), US4 (specs/013-card-payments-sumup/tasks.md T057; quickstart.md scenario 9).
// Runs at 360 px and 1280 px with axe, overflow and touch-target checks. The fake SumUp reader of a pairing code is
// "rdr_fake_{code}"; 11,00 € is declined at once, other amounts stay pending until the test endpoint completes them.
// The card part of a split payment is the open amount; 11,00 € as card part is the decline case used here.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/ /g, "\\s");

/** SC-002: the confirmation shows within 5 s of the terminal's result. */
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
const splitSegment = (page: Page) =>
  page.getByRole("radio", { name: t("pos.pay.split"), exact: true });
const cashPartButton = (page: Page) => page.getByRole("button", { name: /^Bar-Anteil/ });
const givenButton = (page: Page) => page.getByRole("button", { name: /^Gegeben/ });
const restButton = (page: Page) => page.getByRole("button", { name: t("pos.pay.splitStart") });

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
  const terminalName = `Solo Split ${tag}`;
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
  return { terminalName, readerId: `rdr_fake_${code}` };
}

/** An article with the given selling price; the EAN carries the tag so repeated runs do not collide. */
async function articleWithPrice(
  request: APIRequestContext,
  seed: PosSeed,
  tag: string,
  offset: number,
  sellingPrice: number,
): Promise<{ name: string; ean: string }> {
  const name = `Split ${tag} ${formatEuro(sellingPrice)}`;
  const block = (parseInt(tag, 36) % 400000) * 10;
  const ean = ean13(`4007${String(block + offset).padStart(8, "0")}`);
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

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US4 split payment at ${viewportName}`, () => {
    test.use(config);

    test("47,30 € with 20,00 € cash and the rest by card: change against the cash part, the cash stays, the details show both", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const { terminalName, readerId } = await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 6, 47.3);
      const before = await overview(request, seed);

      await toPaymentStep(page, seed, article.ean);
      await splitSegment(page).click();
      await enterAmount(page, cashPartButton(page), t("pos.pay.cashPart"), "20");
      await enterAmount(page, givenButton(page), t("pos.pay.given"), "50");
      await expect(page.getByText(t("pos.pay.change", { amount: formatEuro(30) }))).toBeVisible();
      await expect(
        page.getByText(t("pos.pay.openForCard", { amount: formatEuro(27.3) })),
      ).toBeVisible();
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);

      await restButton(page).click();
      await expect(
        page.getByText(t("pos.card.progress.waitingForCard"), { exact: false }),
      ).toBeVisible({ timeout: PROMPT_MS });
      await expect(
        page.getByText(t("pos.card.cashPart", { cash: formatEuro(20), change: formatEuro(30) })),
      ).toBeVisible();
      await expect(page.getByText(t("pos.card.terminal", { name: terminalName }))).toBeVisible();
      await expect(page.getByText(formatEuro(27.3), { exact: true })).toBeVisible();
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);

      const status = await watchStatusBar(page);
      await completeCheckout(request, readerId);
      await status.expectMessage(
        new RegExp(`Verkauf \\d+ über ${money(47.3)} abgeschlossen \\(Bar \\+ Karte\\)\\.`),
        { timeout: WITHIN_MS },
      );
      await expect(basketLines(page)).toHaveCount(0);

      // Only the cash part enters the cash register.
      const after = await overview(request, seed);
      expect(after.balance - before.balance).toBeCloseTo(20, 2);

      // Transaction details: cash 20,00 € and card 27,30 € with the terminal and the SumUp receipt.
      await signInAs(page, "user", `/kassa/${seed.registerId}/buchungen/${after.latest!.id}`);
      const block = page.getByRole("region", { name: t("pos.details.payment") });
      await expect(block.getByText(formatEuro(20), { exact: true })).toBeVisible();
      await expect(block.getByText(formatEuro(27.3), { exact: true })).toBeVisible();
      await expect(block.getByText(terminalName, { exact: true })).toBeVisible();
      await expectNoAxeViolations(page);
    });

    test("a declined card part keeps the cash part and the given amount on the step", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      await assignTerminal(request, seed, tag);
      // 16,00 € with 5,00 € cash leaves 11,00 € for the card, which the fake declines.
      const article = await articleWithPrice(request, seed, tag, 7, 16);

      await toPaymentStep(page, seed, article.ean);
      await splitSegment(page).click();
      await enterAmount(page, cashPartButton(page), t("pos.pay.cashPart"), "5");
      await enterAmount(page, givenButton(page), t("pos.pay.given"), "20");
      await restButton(page).click();

      const banner = page.getByRole("alert").filter({ hasText: t("pos.card.outcome.failed") });
      await expect(banner).toBeVisible({ timeout: 15_000 });
      await expect(banner).toBeFocused();
      await expect(splitSegment(page)).toBeChecked();
      await expect(cashPartButton(page)).toContainText(formatEuro(5));
      await expect(givenButton(page)).toContainText(formatEuro(20));
      await expect(
        page.getByText(t("pos.pay.openForCard", { amount: formatEuro(11) })),
      ).toBeVisible();
      await expectNoAxeViolations(page);
      await expectTouchTargets(page);
    });
  });
}
