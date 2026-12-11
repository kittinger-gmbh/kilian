import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { groupCardNumber } from "../../src/sections/customers/cardNumber";
import { adminHeaders } from "./support/accounts";
import { ensureSharedDefaultPrinter, SHARED_PRINTER_NAME } from "./support/printers";
import { expectNoAxeViolations, expectNoHorizontalOverflow } from "./posHelpers";
import {
  posViewports,
  seedCustomer,
  setCustomerActive,
  type SeededCustomer,
} from "./fixtures/customers";

// Quickstart journey 6 (US6, card label), specs/015-customer-management, and T114.
// "Kundenkarte drucken" prints the card number as a price-free label through the 006 printing path. The printer is the fake
// connector of the E2E mode: it decodes every label image and lists the labels at `GET /api/test/label-jobs`, so the decoded EAN
// is the card number, and the price is null. Runs at 1280 px, 1024 px (touch) and 360 px with axe checks. Each test seeds its own
// customer under a random tag. Scanning the label at the till is not part of this journey (the till link is covered by the
// till specs of US2).

async function signInAs(page: Page, path: string) {
  await page.goto(`${path}?as=admin`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** The jobs the fake connector recorded, each with its labels (EAN and price; the price is null on a card label). */
async function recordedJobs(request: APIRequestContext) {
  const headers = await adminHeaders(request);
  const response = await request.get("/api/test/label-jobs", { headers });
  expect(response.status(), "/api/test/label-jobs").toBe(200);
  return (
    (await response.json()) as {
      jobs: { jobId: string; labels: { ean: string | null; price: number | null }[] }[];
    }
  ).jobs;
}

/** The labels of the jobs that carry the given EAN, polled until the fake connector has recorded them. */
async function labelsWithEan(request: APIRequestContext, ean: string) {
  const deadline = Date.now() + 20_000;
  for (;;) {
    const labels = (await recordedJobs(request))
      .flatMap((job) => job.labels)
      .filter((label) => label.ean === ean);
    if (labels.length > 0 || Date.now() > deadline) return labels;
    await new Promise((resolve) => setTimeout(resolve, 250));
  }
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US6 customer card label at ${viewportName}`, () => {
    test.use(config);

    test("journey 6: the card number prints as three labels without price, the status line names the printer", async ({
      page,
      request,
    }) => {
      await ensureSharedDefaultPrinter(request);
      const tag = Math.random().toString(36).slice(2, 8);
      const customer: SeededCustomer = await seedCustomer(request, tag, {
        firstName: `Karla ${tag}`,
        lastName: "Karte",
      });
      const card = customer.cardNumber;
      expect(card, "the seeded customer has a card number").not.toBeNull();

      await signInAs(page, `/kunden/${customer.id}`);
      await page.getByRole("button", { name: t("customers.action.printCard") }).click();

      const dialog = page.getByRole("dialog", { name: t("customers.card.dialog.title") });
      await expect(dialog).toBeVisible();
      const count = dialog.getByRole("textbox", { name: t("labels.dialog.count") });
      await expect(count).toHaveValue("1");
      await expect(
        dialog.getByText(t("customers.card.dialog.number", { number: groupCardNumber(card!) })),
      ).toBeVisible();
      await expect(dialog.getByText(/Preis/)).toHaveCount(0);
      await expectNoAxeViolations(page);

      await count.fill("3");
      await dialog.getByRole("button", { name: t("labels.print") }).click();

      await expect(dialog).toHaveCount(0);
      await expect(
        page.getByRole("status").filter({
          hasText: t("labels.sentTo.other", {
            count: "3",
            name: customer.displayName,
            printer: SHARED_PRINTER_NAME,
          }),
        }),
      ).toBeVisible();

      // The rendered labels decode to the card number, three copies, and carry no price.
      const labels = await labelsWithEan(request, card!);
      expect(labels).toHaveLength(3);
      for (const label of labels) {
        expect(label.price).toBeNull();
      }

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });

    // needs US5: deactivation (PUT /api/customers/{id}/active) is not built yet; the refusal (409 customerInactive) and the hidden
    // action are covered by CustomerCardLabelTests and CustomerDetailsPage.test.tsx until then.
    test.fixme("a deactivated customer offers no card label", async ({ page, request }) => {
      await ensureSharedDefaultPrinter(request);
      const tag = Math.random().toString(36).slice(2, 8);
      const customer = await seedCustomer(request, tag, {
        firstName: `Berta ${tag}`,
        lastName: "Stumm",
      });
      await setCustomerActive(request, customer.id, false);

      await signInAs(page, `/kunden/${customer.id}`);
      await expect(page.getByRole("heading", { level: 1 })).toBeVisible();

      await expect(page.getByRole("button", { name: t("customers.action.printCard") })).toHaveCount(
        0,
      );
      await expectNoAxeViolations(page);
    });
  });
}
