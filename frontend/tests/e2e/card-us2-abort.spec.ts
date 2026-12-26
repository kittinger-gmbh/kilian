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

// Feature 013 (card payments with SumUp Solo), US2 (specs/013-card-payments-sumup/tasks.md T051; contracts/ui-routes.md
// "Card payment panel" and "Outcomes"). Runs at 360 px and 1280 px with axe, overflow and touch-target checks.
// The fake SumUp reader of a pairing code is "rdr_fake_{code}". 0,99 € stays pending until the test endpoints change it, so
// it is the amount for abort, timeout and processing; the test endpoints `processing` and `complete` drive the rest.
// ASSUMPTION: the E2E environment runs the API with test auth on and `CardPayments__TimeoutSeconds=5` (research R10), so the
// 60 s deadline of a payment is 5 s here. The timeout test waits for that deadline plus the 20 s window of the timingOut
// state and the poll; a deadline of 60 s would need the test clock instead.

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

/** SC-001 / SC-002: the fake gets the checkout and the confirmation shows within 5 s. */
const WITHIN_MS = 5_000;
/** Waiting for the card prompt is not the timed check; a loaded CI runner can take longer to show it. */
const PROMPT_MS = 15_000;
/** SC-006: an offline terminal shows as offline within 30 s. */
const OFFLINE_WITHIN_MS = 30_000;
/** The terminal status is cached 10 s on the server and asked every 10 s by the page (research R8). */
const STATUS_TIMEOUT_MS = 25_000;
/** The test deadline of 5 s, the 20 s timingOut window and the poll (see the comment above). */
const TIMEOUT_OUTCOME_MS = 45_000;

/** The two viewports of this story (360 px phone, 1280 px desktop). */
const viewports = {
  phone360: posViewports.phone360,
  desktop1280: posViewports.desktop1280,
} as const;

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
const startButton = (page: Page) => page.getByRole("button", { name: t("pos.pay.cardStart") });
const abortButton = (page: Page) => page.getByRole("button", { name: t("pos.card.abort") });

/** A fake pairing code (`TEST` and four digits) nothing has used in this app instance yet, most likely. */
function pairingCode(): string {
  return `TEST${String(1000 + Math.floor(Math.random() * 8999))}`;
}

/** Pairs a terminal through the API and assigns it to the seeded register. */
async function assignTerminal(request: APIRequestContext, seed: PosSeed, tag: string) {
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

/** An extra article with a price the fake reacts to (0,99 € stays pending, 47,00 € succeeds after 2 s). */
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

/** The reader reports processing: the checkout is past the customer, so an abort is refused (FR-027). */
async function markProcessing(request: APIRequestContext, readerId: string) {
  const response = await request.post(`/api/test/sumup/readers/${readerId}/processing`);
  expect([204, 409], "mark processing").toContain(response.status());
}

async function setReader(
  request: APIRequestContext,
  readerId: string,
  data: { status?: "ONLINE" | "OFFLINE"; state?: string },
) {
  const response = await request.put(`/api/test/sumup/readers/${readerId}`, { data });
  expect(response.status(), "set reader").toBe(204);
}

/** Opens the register, scans the article and goes to the payment step. */
async function toPaymentStep(page: Page, seed: PosSeed, ean: string) {
  await signInAs(page, "user", `/kassa/${seed.registerId}`);
  await expect(scanField(page)).toBeFocused();
  await scan(page, ean);
  await expect(basketLines(page)).toHaveCount(1);
  await page.getByRole("button", { name: t("pos.action.pay") }).click();
}

/** Chooses Karte and starts the payment of the open basket; the panel is shown once the terminal runs the payment. */
async function startCardPayment(page: Page) {
  await cardSegment(page).click();
  await startButton(page).click();
  await expect(page.getByText(t("pos.card.progress.waitingForCard"))).toBeVisible({
    timeout: PROMPT_MS,
  });
}

for (const [viewportName, config] of Object.entries(viewports)) {
  test.describe(`US2 abort and timeout at ${viewportName}`, () => {
    test.use(config);

    test("an abort while the terminal waits resets the step with the basket kept, and a new start is possible at once", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      await assignTerminal(request, seed, tag);
      // 0,99 € stays pending at the fake until it is completed or terminated.
      const article = await articleWithPrice(request, seed, tag, 6, 0.99);

      await toPaymentStep(page, seed, article.ean);
      await startCardPayment(page);

      await expect(abortButton(page)).toBeEnabled();
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);

      await abortButton(page).click();

      // The fake terminates the checkout: the payment ends as aborted, the step comes back with the basket and the info banner.
      const banner = page.getByRole("status").filter({ hasText: t("pos.card.outcome.aborted") });
      await expect(banner).toBeVisible({ timeout: WITHIN_MS * 2 });
      await expect(banner).toBeFocused();
      await expect(page.getByText(t("pos.pay.due", { amount: formatEuro(0.99) }))).toBeVisible();
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);

      // The basket is kept: back on the basket step the line is still there.
      await page.getByRole("button", { name: t("pos.pay.back") }).click();
      await expect(basketLines(page)).toHaveCount(1);
      await page.getByRole("button", { name: t("pos.action.pay") }).click();

      // A new start is possible at once, without waiting for any timeout.
      await cardSegment(page).click();
      await expect(startButton(page)).toBeEnabled();
      await expect(startButton(page)).toBeVisible();
    });

    test("an abort while the terminal processes is refused with a message, and the payment still completes as a sale", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const { readerId } = await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 7, 0.99);

      await toPaymentStep(page, seed, article.ean);
      await startCardPayment(page);

      await markProcessing(request, readerId);
      await expect(page.getByText(t("pos.card.progress.processing"))).toBeVisible({
        timeout: WITHIN_MS,
      });

      await abortButton(page).click();
      const refusal = page
        .getByRole("alert")
        .filter({ hasText: t("pos.card.refusal.abortNotPossible") });
      await expect(refusal).toBeVisible({ timeout: WITHIN_MS });
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);

      // The panel keeps following: the result of the checkout still becomes the sale.
      const status = await watchStatusBar(page);
      await completeCheckout(request, readerId);
      await status.expectMessage(
        new RegExp(`Verkauf \\d+ über ${money(0.99)} abgeschlossen \\(Karte\\)\\.`),
        { timeout: WITHIN_MS },
      );
      await expect(basketLines(page)).toHaveCount(0);
    });

    test("a payment without any result for the deadline ends with the timeout message", async ({
      page,
      request,
    }) => {
      // The deadline (5 s) plus the 20 s window of the timing-out state, with the poll, need more than the default 30 s.
      test.setTimeout(60_000);
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      await assignTerminal(request, seed, tag);
      // Nothing completes the 0,99 € checkout: the deadline (5 s in this environment) ends it.
      const article = await articleWithPrice(request, seed, tag, 8, 0.99);

      await toPaymentStep(page, seed, article.ean);
      await startCardPayment(page);

      const banner = page.getByRole("alert").filter({ hasText: t("pos.card.outcome.timedOut") });
      await expect(banner).toBeVisible({ timeout: TIMEOUT_OUTCOME_MS });
      await expect(banner).toBeFocused();
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);

      // The basket is kept for a new try: back on the basket step the line is still there.
      await page.getByRole("button", { name: t("pos.pay.back") }).click();
      await expect(basketLines(page)).toHaveCount(1);
    });

    test("an offline terminal shows 'Kartenterminal nicht erreichbar' on Karte within 30 s (SC-006)", async ({
      page,
      request,
    }) => {
      // The status wait of up to 30 s plus the set-up and the checks need more than the default 30 s.
      test.setTimeout(60_000);
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const { readerId } = await assignTerminal(request, seed, tag);
      const article = await articleWithPrice(request, seed, tag, 9, 47);

      await toPaymentStep(page, seed, article.ean);
      await expect(cardSegment(page)).toBeEnabled();

      const switched = Date.now();
      await setReader(request, readerId, { status: "OFFLINE" });
      await expect(page.getByText(t("pos.card.reason.offline"))).toBeVisible({
        timeout: OFFLINE_WITHIN_MS,
      });
      expect(Date.now() - switched).toBeLessThan(OFFLINE_WITHIN_MS);
      await expect(cardSegment(page)).toBeDisabled({ timeout: STATUS_TIMEOUT_MS });
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);
    });
  });
}
