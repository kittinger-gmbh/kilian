import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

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

// Feature 013 (card payments with SumUp Solo), US1 (specs/013-card-payments-sumup/tasks.md T040; contracts/ui-routes.md
// "Payment step"). Runs at 360 px, 1024 px (touch) and 1280 px with axe, overflow and touch-target checks.
// The fake SumUp reader of a pairing code is "rdr_fake_{code}"; whole-euro amounts succeed 2 s after the checkout, 11,00 € is
// declined at once and 0,99 € stays pending until the test endpoints complete it. Names carry a random tag: the database
// persists across runs, and the fake refuses a pairing code twice.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

/** SC-001 / SC-002: the fake gets the checkout and the confirmation shows within 5 s. */
const WITHIN_MS = 5_000;
/** Waiting for the card prompt is not the timed check; a loaded CI runner can take longer to show it. */
const PROMPT_MS = 15_000;
/** The terminal status is cached 10 s on the server and asked every 10 s by the page (research R8). */
const STATUS_TIMEOUT_MS = 25_000;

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
const cashSegment = (page: Page) =>
  page.getByRole("radio", { name: t("pos.pay.cash"), exact: true });
const startButton = (page: Page) => page.getByRole("button", { name: t("pos.pay.cardStart") });

/** A fake pairing code (`TEST` and four digits) nothing has used in this app instance yet, most likely. */
function pairingCode(): string {
  return `TEST${String(1000 + Math.floor(Math.random() * 8999))}`;
}

interface CardSetup {
  terminalName: string;
  readerId: string;
}

/** Pairs a terminal through the API and assigns it to the seeded register. */
async function assignTerminal(
  request: APIRequestContext,
  seed: PosSeed,
  tag: string,
): Promise<CardSetup> {
  const terminalName = `Solo Theke ${tag}`;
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

/** An extra article with a price the fake reacts to (47,00 € succeeds, 11,00 € is declined, 0,99 € stays pending). */
async function articleWithPrice(
  request: APIRequestContext,
  seed: PosSeed,
  tag: string,
  offset: number,
  sellingPrice: number,
): Promise<{ name: string; ean: string }> {
  const name = `Karte ${tag} ${formatEuro(sellingPrice)}`;
  const block = (parseInt(tag, 36) % 400000) * 10;
  const ean = ean13(`4006${String(block + offset).padStart(8, "0")}`);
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

async function setReader(
  request: APIRequestContext,
  readerId: string,
  data: { status?: "ONLINE" | "OFFLINE"; state?: string },
) {
  const response = await request.put(`/api/test/sumup/readers/${readerId}`, { data });
  expect(response.status(), "set reader").toBe(204);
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
  test.describe(`US1 card payment at ${viewportName}`, () => {
    test.use(config);

    test("a card sale of 0,99 € is paid at the terminal, the Kassastand stays and the details show the card", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const { terminalName, readerId } = await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 2, 0.99);
      const before = await overview(request, seed);

      await toPaymentStep(page, seed, article.ean);
      await cardSegment(page).click();
      await expect(
        page.getByText(t("pos.pay.cardAmount", { amount: formatEuro(0.99) })),
      ).toBeVisible();
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);

      // 0,99 € stays pending at the fake until it is completed (47 € would succeed by itself after 2 s, before the checks below).
      // SC-001: the checkout is at the fake within 5 s of the tap (the panel shows the terminal's prompt once it is running).
      const tapped = Date.now();
      await startButton(page).click();
      await expect(page.getByText(t("pos.card.progress.waitingForCard"))).toBeVisible({
        timeout: PROMPT_MS,
      });
      expect(Date.now() - tapped).toBeLessThan(WITHIN_MS);
      await expect(page.getByText(t("pos.card.terminal", { name: terminalName }))).toBeVisible();
      await expect(page.getByText(formatEuro(0.99), { exact: true })).toBeVisible();
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);

      // The page is locked while the payment is active: no method control, no basket, no navigation away.
      await expect(page.getByRole("radiogroup")).toHaveCount(0);
      await expect(scanField(page)).toHaveCount(0);

      // SC-002: the confirmation is visible within 5 s of the terminal's result.
      const completed = Date.now();
      const status = await watchStatusBar(page);
      await completeCheckout(request, readerId);
      await status.expectMessage(
        new RegExp(`Verkauf \\d+ über ${money(0.99)} abgeschlossen \\(Karte\\)\\.`),
        { timeout: WITHIN_MS },
      );
      expect(Date.now() - completed).toBeLessThan(WITHIN_MS);
      await expect(basketLines(page)).toHaveCount(0);
      await expect(scanField(page)).toBeFocused();

      // Card money does not enter the cash register.
      const after = await overview(request, seed);
      expect(after.balance).toBe(before.balance);

      // Transaction details: the "Zahlung" block with card amount, terminal and SumUp receipt.
      await signInAs(page, "user", `/kassa/${seed.registerId}/buchungen/${after.latest!.id}`);
      const block = page.getByRole("region", { name: t("pos.details.payment") });
      await expect(block.getByText(t("pos.details.payment.card"), { exact: true })).toBeVisible();
      await expect(block.getByText(formatEuro(0.99), { exact: true })).toBeVisible();
      await expect(block.getByText(terminalName, { exact: true })).toBeVisible();
      await expect(
        block.getByText(t("pos.details.payment.receipt"), { exact: true }),
      ).toBeVisible();
      await expectNoAxeViolations(page);
    });

    test("a declined payment shows the banner, the basket is back and Bar sells it", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 3, 11);

      await toPaymentStep(page, seed, article.ean);
      await cardSegment(page).click();
      await startButton(page).click();

      const banner = page.getByRole("alert").filter({ hasText: t("pos.card.outcome.failed") });
      await expect(banner).toBeVisible({ timeout: 15_000 });
      await expect(banner).toBeFocused();
      await expect(page.getByText(t("pos.pay.due", { amount: formatEuro(11) }))).toBeVisible();
      await expectNoAxeViolations(page);
      await expectTouchTargets(page);

      // The same sale goes through in cash.
      await cashSegment(page).click();
      await page.getByRole("button", { name: t("pos.pay.exact") }).click();
      const status = await watchStatusBar(page);
      await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
      await status.expectMessage(new RegExp(`Verkauf \\d+ über ${money(11)} abgeschlossen\\.`));
      await expect(basketLines(page)).toHaveCount(0);
    });

    test("a reload during a payment resumes the panel and the result is confirmed", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const { readerId } = await assignTerminal(request, seed, tag);
      // 0,99 € stays pending at the fake until the test endpoint completes it.
      const article = await articleWithPrice(request, seed, tag, 4, 0.99);

      await toPaymentStep(page, seed, article.ean);
      await cardSegment(page).click();
      await startButton(page).click();
      await expect(page.getByText(t("pos.card.progress.waitingForCard"))).toBeVisible({
        timeout: PROMPT_MS,
      });

      await page.reload();
      await expect(page.getByText(t("pos.card.progress.waitingForCard"))).toBeVisible();
      await expect(page.getByText(formatEuro(0.99), { exact: true })).toBeVisible();
      await expect(scanField(page)).toHaveCount(0);
      await expectNoAxeViolations(page);

      const status = await watchStatusBar(page);
      await completeCheckout(request, readerId);
      await status.expectMessage(
        new RegExp(`Verkauf \\d+ über ${money(0.99)} abgeschlossen \\(Karte\\)\\.`),
        { timeout: WITHIN_MS },
      );
      await expect(basketLines(page)).toHaveCount(0);
    });

    test("an offline terminal disables Karte with the reason, and it comes back when the terminal does", async ({
      page,
      request,
    }) => {
      // Two status waits of up to 25 s (cache 10 s plus poll) do not fit the default 30 s test timeout.
      test.setTimeout(60_000);
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const { readerId } = await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 5, 47);

      await toPaymentStep(page, seed, article.ean);
      await expect(cardSegment(page)).toBeEnabled();

      await setReader(request, readerId, { status: "OFFLINE" });
      await expect(cardSegment(page)).toBeDisabled({ timeout: STATUS_TIMEOUT_MS });
      await expect(page.getByText(t("pos.card.reason.offline"))).toBeVisible();
      await expectNoAxeViolations(page);

      await setReader(request, readerId, { status: "ONLINE" });
      await expect(cardSegment(page)).toBeEnabled({ timeout: STATUS_TIMEOUT_MS });
      await expect(page.getByText(t("pos.card.reason.offline"))).toHaveCount(0);
    });

    test("without a terminal the method control offers only Bar", async ({ page, request }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);

      await toPaymentStep(page, seed, seed.articles[0]!.ean);
      await expect(cashSegment(page)).toBeChecked();
      await expect(cardSegment(page)).toHaveCount(0);
    });
  });
}
