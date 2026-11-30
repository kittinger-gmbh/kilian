import { freeAccountNumber } from "./support/accounts";
import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { chooseSearchable } from "./searchableSelect";
import { seedTaxRate } from "./seedTaxRate";

// Feature 005, US3 Independent Test: a draft survives a reload, can be continued from the list and discarded; a second
// browser context that edits the same draft produces the conflict warning (spec US3, ui-routes "Conflicts").
// Runs against the E2E container with the test-auth adapter (research R15), once per project (phone 360x740, desktop
// 1280x800). The persona comes from `?as=user|admin`. Every name carries a per-run suffix; the seed and the drafts are
// removed again at the end.

const tag = `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;

async function signInAs(page: Page, path: string, persona = "user") {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

async function expectNoAxeViolations(page: Page) {
  // Wait for running animations (the status bar fades in) so axe never measures a half-transparent colour.
  // A transition that is reversed or cancelled (a hover that ends under the opening dialog) rejects `finished`; only the settling matters.
  await page.evaluate(async () => {
    while (document.getAnimations().length > 0) {
      await Promise.allSettled(document.getAnimations().map((a) => a.finished));
    }
  });
  const results = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"])
    .analyze();
  expect(results.violations).toEqual([]);
}

async function expectNoHorizontalScroll(page: Page) {
  const overflow = await page.evaluate(() =>
    Math.max(
      ...[document.documentElement, document.querySelector("main")].map((el) =>
        el ? el.scrollWidth - el.clientWidth : 0,
      ),
    ),
  );
  expect(overflow).toBeLessThanOrEqual(0);
}

/** Set-up and clean-up only, as Admin, through the API. */
async function adminHeaders(request: APIRequestContext) {
  const token = (await (await request.get("/test-auth/token?as=admin")).json()) as {
    accessToken: string;
  };
  return { Authorization: `Bearer ${token.accessToken}` };
}

async function create(
  request: APIRequestContext,
  headers: Record<string, string>,
  path: string,
  data: unknown,
) {
  const response = await request.post(path, { headers, data });
  expect(response.status(), path).toBe(201);
  return (await response.json()) as { id: string };
}

/**
 * A proceeds account number is unique within 4000–4999, and every spec draws from that range: a number taken by an earlier
 * run or another spec is drawn again (409, duplicate number), up to 20 times.
 */
async function createAccount(
  request: APIRequestContext,
  headers: Record<string, string>,
  taxRateId: string,
  name: string,
) {
  let response = await request.post("/api/proceeds-accounts", {
    headers,
    data: { accountNumber: await freeAccountNumber(request, headers), name, taxRateId },
  });
  for (
    let attempt = 1;
    (response.status() === 400 || response.status() === 409) && attempt < 20;
    attempt++
  ) {
    response = await request.post("/api/proceeds-accounts", {
      headers,
      data: { accountNumber: await freeAccountNumber(request, headers), name, taxRateId },
    });
  }
  expect(response.status(), "/api/proceeds-accounts").toBe(201);
  return (await response.json()) as { id: string };
}

interface Seed {
  vendorId: string;
  vendorName: string;
  locationIds: string[];
  locationNames: string[];
  rateId: string;
  accountId: string;
  movementIds: string[];
}

async function seed(request: APIRequestContext): Promise<Seed> {
  const headers = await adminHeaders(request);
  const rate = await seedTaxRate(request, headers);
  const account = await createAccount(
    request,
    headers,
    rate.id,
    `E2E Erlöse Drafts ${tag} ${Math.random().toString(36).slice(2, 6)}`,
  );
  const vendorName = `Dekowelt Entwurf ${tag}`;
  const vendor = await create(request, headers, "/api/vendors", {
    name: vendorName,
    calculationFactor: 2.5,
  });
  const locationNames = [`Regal ${tag}`, `Keller ${tag}`];
  const locationIds: string[] = [];
  for (const name of locationNames) {
    locationIds.push((await create(request, headers, "/api/stock-locations", { name })).id);
  }
  return {
    vendorId: vendor.id,
    vendorName,
    locationIds,
    locationNames,
    rateId: rate.id,
    accountId: account.id,
    movementIds: [],
  };
}

/** Deletes a resource if it still exists; reads its current ETag first (If-Match). */
async function remove(request: APIRequestContext, headers: Record<string, string>, path: string) {
  const current = await request.get(path, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(path, { headers: { ...headers, "If-Match": etag } });
}

/** Discards the drafts the test left behind, then removes the seed (drafts first: they refer to vendor and locations). */
async function cleanUp(request: APIRequestContext, seeded: Seed) {
  const headers = await adminHeaders(request);
  for (const id of seeded.movementIds) {
    await remove(request, headers, `/api/stock-movements/${id}`);
  }
  for (const id of seeded.locationIds) {
    await remove(request, headers, `/api/stock-locations/${id}`);
  }
  await remove(request, headers, `/api/vendors/${seeded.vendorId}`);
  await remove(request, headers, `/api/proceeds-accounts/${seeded.accountId}`);
  await remove(request, headers, `/api/tax-rates/${seeded.rateId}`);
}

/** Starts a delivery, chooses vendor and both locations and waits until the draft is saved; returns its address. */
async function startDelivery(page: Page, seeded: Seed): Promise<string> {
  await signInAs(page, "/start/lieferung");
  await chooseSearchable(page.getByRole("combobox", { name: "Lieferant" }), seeded.vendorName);
  for (const name of seeded.locationNames) {
    await page.getByRole("checkbox", { name }).check();
  }
  await expect(page.getByText(t("stock.autosave.saved"), { exact: true })).toBeVisible();
  await expect
    .poll(() => new URL(page.url()).pathname)
    .toMatch(/^\/start\/lagerbewegungen\/[0-9a-f-]+$/);
  return new URL(page.url()).pathname;
}

test.describe("Stock US3: drafts survive reloads and can be discarded", () => {
  test("a draft is still there after a reload, shows who started it, and can be discarded", async ({
    page,
    request,
  }) => {
    const seeded = await seed(request);
    try {
      const address = await startDelivery(page, seeded);
      const id = address.split("/").pop() ?? "";
      seeded.movementIds.push(id);

      // Reload in the middle: vendor and locations are still chosen.
      await page.reload();
      await expect(page.getByRole("combobox", { name: "Lieferant" })).toContainText(
        seeded.vendorName,
      );
      await expect(
        page.getByRole("checkbox", { name: seeded.locationNames[0] ?? "" }),
      ).toBeChecked();
      await expect(
        page.getByText(/Begonnen von .+ am \d{2}\.\d{2}\.\d{4}, zuletzt geändert von/),
      ).toBeVisible();
      // The draft is named by type and creation time and carries the badge "Offen" (no number).
      const heading = page.getByRole("heading", {
        level: 1,
        name: /^Lieferung vom \d{2}\.\d{2}\.\d{4}, \d{2}:\d{2}/,
      });
      await expect(heading).toContainText(t("stock.status.draft"));
      await expectNoHorizontalScroll(page);
      await expectNoAxeViolations(page);

      // Discard with the confirmation; the list shows the success message.
      await page.getByRole("button", { name: t("stock.action.discard") }).click();
      await page
        .getByRole("alertdialog", { name: t("stock.discard.title") })
        .getByRole("button", { name: t("stock.discard.confirm") })
        .click();
      await expect(page.getByText(/wurde verworfen\./)).toBeVisible();
      await expect.poll(() => new URL(page.url()).pathname).toBe("/start/lagerbewegungen");

      // The discarded draft is gone for good.
      await page.goto(`${address}?as=user`);
      await expect(page.getByText(t("stock.gone"))).toBeVisible();
    } finally {
      await cleanUp(request, seeded);
    }
  });

  test("a second browser context that changed the same draft produces the conflict warning", async ({
    page,
    browser,
    request,
  }) => {
    const seeded = await seed(request);
    const other = await browser.newContext();
    try {
      const address = await startDelivery(page, seeded);
      seeded.movementIds.push(address.split("/").pop() ?? "");

      // The second context opens the same draft and saves a change first.
      const otherPage = await other.newPage();
      await signInAs(otherPage, address);
      await otherPage.getByRole("checkbox", { name: seeded.locationNames[1] ?? "" }).uncheck();
      await expect(otherPage.getByText(t("stock.autosave.saved"), { exact: true })).toBeVisible();

      // The first context now changes the stale draft (Regal off): the conflict warning, and the current state is shown.
      await page.getByRole("checkbox", { name: seeded.locationNames[0] ?? "" }).uncheck();
      await expect(
        page.getByRole("alert").filter({ hasText: "Diese Lagerbewegung wurde inzwischen von" }),
      ).toBeVisible();
      await expect(page.getByText("Der aktuelle Stand wird angezeigt.")).toBeVisible();
      await expect(
        page.getByRole("checkbox", { name: seeded.locationNames[0] ?? "" }),
      ).toBeChecked();
      await expect(
        page.getByRole("checkbox", { name: seeded.locationNames[1] ?? "" }),
      ).not.toBeChecked();
      await expectNoAxeViolations(page);
    } finally {
      await other.close();
      await cleanUp(request, seeded);
    }
  });
});
