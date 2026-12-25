import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import { groupCardNumber } from "../../src/sections/customers/cardNumber";
import { adminHeaders } from "./support/accounts";
import {
  posViewports,
  runMaintenanceJob,
  seedCustomer,
  type SeededCustomer,
} from "./fixtures/customers";
import {
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  seedPosData,
  type PosSeed,
} from "./posHelpers";
import { watchStatusBar } from "./support/statusBar";

// Quickstart journeys 5 (US5, deactivate, anonymise, delete, card replacement) and 7 (retention), specs/015-customer-management, and
// T106. Runs at 1280 px, 1024 px (touch) and 360 px, with axe checks. Each test seeds its own customers under a random tag.
//
// This file runs in its own Playwright project (`retention`, playwright.config.ts) after the phone and desktop projects: the
// retention job of the last test sweeps every customer that is due on that day, so it must not run next to other specs.
// The retention test runs last in the file. The "Aufbewahrungsfristen" list of the last steps is not shown here: the web app's
// clock is the real one, so no customer of a test is within the 30 days of its due date. The window and the restarted period are
// covered by the backend integration tests with the fake clock (CustomerRetentionTests).

const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });

async function signInAs(page: Page, path: string, who: "admin" | "user") {
  await page.goto(`${path}?as=${who}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** Opens the register of the seed on the sales screen as the cashier. */
async function openRegister(page: Page, seed: PosSeed) {
  await signInAs(page, "/kassa", "user");
  // The till opens straight on the register when it is the only one the User can open; otherwise the register list shows first.
  const registerButton = page.getByRole("button", { name: new RegExp(`^${seed.registerName}`) });
  await expect(scanField(page).or(registerButton)).toBeVisible();
  if (await registerButton.isVisible()) {
    await registerButton.click();
    await page.getByRole("button", { name: t("pos.select.open") }).click();
  }
  await expect(scanField(page)).toBeFocused();
}

/** Types an EAN or a card number and presses Enter, as the scanner does. */
async function scan(page: Page, input: string) {
  await scanField(page).fill(input);
  await scanField(page).press("Enter");
}

/** A cash sale of one article for the customer with this card (the customer is linked by the card). */
async function sellOne(
  page: Page,
  seed: PosSeed,
  cardNumber: string,
  article: number,
  amount: number,
) {
  await openRegister(page, seed);
  await scan(page, cardNumber);
  await scan(page, seed.articles[article]!.ean);
  await page.getByRole("button", { name: t("pos.action.pay") }).click();
  await page.getByRole("button", { name: t("pos.pay.exact") }).click();
  const status = await watchStatusBar(page);
  await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
  await status.expectMessage(new RegExp(`Verkauf \\d+ über ${money(amount)} abgeschlossen\\.`));
}

/** The confirmation of a customer action (an alert dialog) with the button of the given label. */
async function confirm(page: Page, label: string) {
  await page.getByRole("alertdialog").getByRole("button", { name: label, exact: true }).click();
}

/** The revenue group of the details page. */
function revenueGroup(page: Page): Locator {
  return page
    .getByRole("heading", { level: 2, name: t("customers.group.revenue") })
    .locator("xpath=..");
}

/** The API's view of a customer, as Admin (`retentionDueOn` is only sent for `customers.manage`). */
async function customerOf(request: APIRequestContext, id: string) {
  const headers = await adminHeaders(request);
  return request.get(`/api/customers/${id}`, { headers });
}

async function cardOf(request: APIRequestContext, id: string): Promise<string> {
  const response = await customerOf(request, id);
  expect(response.status(), `GET /api/customers/${id}`).toBe(200);
  return ((await response.json()) as { cardNumber: string }).cardNumber;
}

/** Searches the customer dialog of the till for the tag and waits for the other customer of the tag to show first. */
async function searchAtTill(page: Page, tag: string, expected: SeededCustomer) {
  await page.getByRole("button", { name: t("pos.customer.search") }).click();
  const dialog = page.getByRole("dialog", { name: t("pos.customer.search") });
  await dialog.getByRole("textbox", { name: t("pos.customer.field") }).fill(tag);
  await expect(
    dialog.getByRole("button", { name: new RegExp(expected.displayName) }),
  ).toBeVisible();
  return dialog;
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US5 deactivate, anonymise, delete, card and retention at ${viewportName}`, () => {
    test.use(config);

    test("journey 5: a deactivated card is refused at the till and hidden from search; reactivation restores both", async ({
      page,
      request,
    }) => {
      test.setTimeout(150_000);
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const anna = await seedCustomer(request, tag, {
        firstName: `Anna ${tag}`,
        lastName: "Muster",
      });
      const berta = await seedCustomer(request, tag, {
        firstName: `Berta ${tag}`,
        lastName: "Muster",
      });

      await signInAs(page, `/kunden/${anna.id}`, "admin");
      await page
        .getByRole("button", { name: t("customers.action.deactivate"), exact: true })
        .click();
      await confirm(page, t("customers.deactivate.confirm"));
      await expect(
        page
          .getByRole("status")
          .filter({ hasText: t("customers.deactivated", { name: anna.displayName }) }),
      ).toBeVisible();
      await expect(
        page.getByRole("button", { name: t("customers.action.reactivate"), exact: true }),
      ).toBeVisible();

      // The till refuses the card with the customer's name, and the search does not offer her any more.
      await openRegister(page, seed);
      await scan(page, anna.cardNumber!);
      await expect(
        page.getByText(t("pos.scan.customerInactive", { name: anna.displayName })),
      ).toBeVisible();
      await page.getByRole("button", { name: t("pos.customer.search") }).click();
      const dialog = page.getByRole("dialog", { name: t("pos.customer.search") });
      await dialog.getByRole("textbox", { name: t("pos.customer.field") }).fill(tag);
      await expect(
        dialog.getByRole("button", { name: new RegExp(berta.displayName) }),
      ).toBeVisible();
      await expect(dialog.getByRole("button", { name: new RegExp(anna.displayName) })).toHaveCount(
        0,
      );
      await page.keyboard.press("Escape");

      await signInAs(page, `/kunden/${anna.id}`, "admin");
      await page
        .getByRole("button", { name: t("customers.action.reactivate"), exact: true })
        .click();
      await confirm(page, t("customers.reactivate.confirm"));
      await expect(
        page.getByRole("button", { name: t("customers.action.deactivate"), exact: true }),
      ).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });

    test("journey 5: an anonymised customer leaves no trace in list, details, history or search; her sales and revenue stay; a User cannot anonymise", async ({
      page,
      request,
    }) => {
      test.setTimeout(180_000);
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const anna = await seedCustomer(request, tag, {
        firstName: `Anna ${tag}`,
        lastName: "Muster",
      });
      const berta = await seedCustomer(request, tag, {
        firstName: `Berta ${tag}`,
        lastName: "Muster",
      });
      await sellOne(page, seed, anna.cardNumber!, 0, 4.99);

      // A User sees the sales but cannot anonymise.
      await signInAs(page, `/kunden/${anna.id}`, "user");
      await expect(
        revenueGroup(page).getByText(t("customers.details.revenue", { amount: formatEuro(4.99) })),
      ).toBeVisible();
      await expect(
        page.getByRole("button", { name: t("customers.action.anonymise"), exact: true }),
      ).toHaveCount(0);

      await signInAs(page, `/kunden/${anna.id}`, "admin");
      await page
        .getByRole("button", { name: t("customers.action.anonymise"), exact: true })
        .click();
      await confirm(page, t("customers.anonymise.confirm"));
      await expect(
        page
          .getByRole("status")
          .filter({ hasText: t("customers.anonymised", { number: String(anna.number) }) }),
      ).toBeVisible();

      // The details show neither her name nor the tag; the sales and the revenue stay.
      await expect(page.getByText(`Anna ${tag}`)).toHaveCount(0);
      await expect(
        revenueGroup(page).getByText(t("customers.details.revenue", { amount: formatEuro(4.99) })),
      ).toBeVisible();

      // The list hides her by default and shows no trace even with the inactive customers.
      await signInAs(page, "/kunden", "admin");
      await expect(
        page.getByRole("link", { name: new RegExp(berta.displayName) }).first(),
      ).toBeVisible();
      await expect(page.getByText(`Anna ${tag}`)).toHaveCount(0);
      await page.getByRole("switch", { name: t("customers.list.showInactive") }).check();
      await expect(page.getByText(`Anna ${tag}`)).toHaveCount(0);

      // The till search finds Berta, not the anonymised Anna.
      await openRegister(page, seed);
      const dialog = await searchAtTill(page, tag, berta);
      await expect(dialog.getByRole("button", { name: new RegExp(anna.displayName) })).toHaveCount(
        0,
      );
      await page.keyboard.press("Escape");

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });

    test("journey 5: a customer without sales is deleted by a User; the card replacement shows the new number and refuses the old one", async ({
      page,
      request,
    }) => {
      test.setTimeout(180_000);
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const ida = await seedCustomer(request, tag, { firstName: `Ida ${tag}`, lastName: "Leer" });
      const karl = await seedCustomer(request, tag, {
        firstName: `Karl ${tag}`,
        lastName: "Karte",
      });
      const oldCard = karl.cardNumber!;

      await signInAs(page, `/kunden/${ida.id}`, "user");
      await page.getByRole("button", { name: t("customers.action.delete"), exact: true }).click();
      await confirm(page, t("customers.delete.confirm"));
      await expect
        .poll(async () => (await customerOf(request, ida.id)).status(), { timeout: 15_000 })
        .toBe(404);

      // Admin replaces the card with a generated number; the old card is refused at the till.
      await signInAs(page, `/kunden/${karl.id}`, "admin");
      await page
        .getByRole("button", { name: t("customers.action.replaceCard"), exact: true })
        .click();
      const replaceDialog = page.getByRole("dialog", { name: t("customers.replaceCard.title") });
      await expect(replaceDialog).toBeVisible();
      await replaceDialog
        .getByRole("button", { name: t("customers.action.replaceCard"), exact: true })
        .click();
      await expect.poll(() => cardOf(request, karl.id), { timeout: 15_000 }).not.toBe(oldCard);
      const newCard = await cardOf(request, karl.id);
      await expect(
        page.getByRole("status").filter({
          hasText: t("customers.cardNumber.assigned", { number: groupCardNumber(newCard) }),
        }),
      ).toBeVisible();

      await openRegister(page, seed);
      await scan(page, oldCard);
      await expect(page.getByText(t("pos.scan.unknownCard", { number: oldCard }))).toBeVisible();
      await scan(page, newCard);
      await expect(page.getByRole("region", { name: t("pos.customer.bar") })).toContainText(
        karl.displayName,
      );

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });

    test("journey 7: the retention job at the due date anonymises the customer with sales and deletes the one without; history says automatisch", async ({
      page,
      request,
    }) => {
      test.setTimeout(240_000);
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const anna = await seedCustomer(request, tag, {
        firstName: `Anna ${tag}`,
        lastName: "Muster",
      });
      const ida = await seedCustomer(request, tag, { firstName: `Ida ${tag}`, lastName: "Leer" });
      await sellOne(page, seed, anna.cardNumber!, 0, 4.99);

      // Both are due on the same day or Anna's later sale date: the job runs on the later of the two due dates.
      const dueOf = async (id: string) =>
        ((await (await customerOf(request, id)).json()) as { retentionDueOn: string | null })
          .retentionDueOn;
      const dueDates = [await dueOf(anna.id), await dueOf(ida.id)].filter(
        (value): value is string => value !== null,
      );
      expect(dueDates.length, "both customers have a due date for Admin").toBe(2);
      const due = dueDates.sort().at(-1)!;

      await runMaintenanceJob(`${due}T12:00:00Z`);

      // Ida had no sales: deleted. Anna had sales: anonymised by the system.
      await expect
        .poll(async () => (await customerOf(request, ida.id)).status(), { timeout: 15_000 })
        .toBe(404);
      await expect
        .poll(
          async () =>
            ((await (await customerOf(request, anna.id)).json()) as { status: string }).status,
        )
        .toBe("anonymised");

      await signInAs(page, `/kunden/${anna.id}`, "admin");
      await expect(page.getByText(`Anna ${tag}`)).toHaveCount(0);
      await expect(
        revenueGroup(page).getByText(t("customers.details.revenue", { amount: formatEuro(4.99) })),
      ).toBeVisible();
      await expect(page.getByText("automatisch").first()).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });
  });
}
