import { expect, test, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/sections/articles/formatEuro";
import { expectNoAxeViolations, expectNoHorizontalOverflow } from "./posHelpers";
import { posViewports, seedCustomer } from "./fixtures/customers";

// Quickstart journey 4 (US4, sales and revenue), specs/015-customer-management, and T089.
// Runs against the container of CI job `image-e2e` (E2E mode, test-auth adapter) at 1280 px, 1024 px (touch) and 360 px, with axe
// checks. Each test seeds its own customer under a random tag. The sales of journey 4 are linked at the till (US2), which is not built
// yet: those steps are `test.fixme` ("needs US2 till link").

async function signInAs(page: Page, path: string) {
  await page.goto(`${path}?as=admin`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** The group "Umsatz" of the details page (a labelled section). */
function revenueGroup(page: Page): Locator {
  return page
    .getByRole("heading", { level: 2, name: t("customers.group.revenue") })
    .locator("xpath=..");
}

/** The collapsible "Verkäufe" toggle (its name carries the count). */
function salesToggle(page: Page, count: number): Locator {
  return page.getByRole("button", { name: t("customers.sales.heading", { count: String(count) }) });
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US4 sales and revenue at ${viewportName}`, () => {
    test.use(config);

    test("journey 4: a customer without sales shows € 0,00 and an empty Verkäufe section", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const customer = await seedCustomer(request, tag, {
        firstName: `Ida ${tag}`,
        lastName: "Leer",
      });

      await signInAs(page, `/kunden/${customer.id}`);

      const group = revenueGroup(page);
      await expect(group).toBeVisible();
      await expect(
        group.getByText(t("customers.details.revenue", { amount: formatEuro(0) })),
      ).toBeVisible();
      await expect(
        group.getByText(t("customers.details.salesCount", { count: "0" })),
      ).toBeVisible();
      // Admins see the retention date of the customer (Aufbewahrungsfrist bis TT.MM.JJJJ).
      await expect(group.getByText(/^Aufbewahrungsfrist bis \d{2}\.\d{2}\.\d{4}$/)).toBeVisible();

      const toggle = salesToggle(page, 0);
      await expect(toggle).toHaveAttribute("aria-expanded", "false");
      await toggle.click();
      await expect(page.getByText(t("customers.sales.empty"))).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });

    test.fixme("journey 4: Anna's two transactions, the total is sale minus cancellation, rows open the receipt", async ({
      page,
      request,
    }) => {
      // needs US2 till link: the sales and the cancellation are rung up with Anna's card at the till, which does not link the
      // customer yet. Once it does, this test seeds them through the till and checks the steps below.
      const tag = Math.random().toString(36).slice(2, 8);
      const customer = await seedCustomer(request, tag, {
        firstName: `Anna ${tag}`,
        lastName: "Muster",
      });

      await signInAs(page, `/kunden/${customer.id}`);

      // Two sales of € 25,00 and € 10,00 and a cancellation of the € 10,00 sale: revenue € 25,00, two sales.
      const group = revenueGroup(page);
      await expect(
        group.getByText(t("customers.details.revenue", { amount: formatEuro(25) })),
      ).toBeVisible();
      await expect(
        group.getByText(t("customers.details.salesCount", { count: "1" })),
      ).toBeVisible();

      await salesToggle(page, 3).click();
      const rows = page.locator("tbody tr");
      await expect(rows).toHaveCount(3);
      await rows.first().getByRole("link").click();
      await expect(page).toHaveURL(/\/kassa\/[0-9a-f-]{36}\/buchungen\/[0-9a-f-]{36}$/);
    });
  });
}
