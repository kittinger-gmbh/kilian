import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders, createTaxRate } from "./support/accounts";
import { ensureSharedDefaultPrinter } from "./support/printers";
import { expectNoAxeViolations, expectNoHorizontalOverflow } from "./posHelpers";
import { chooseSearchable } from "./searchableSelect";

// Feature 011 (selectable printers), US3 (specs/011-printer-selection/tasks.md T064; contracts/ui-routes.md "Print actions
// (changed)" and "Admin details page"). Two printers, "Laden" and "Lager Keller", both connected and ready. The default is
// "Laden": quick print on a delivery line names it and prints there. An Admin reassigns the default on the details page;
// after the next poll (30 s while visible) quick print goes to "Lager Keller". The fake installation of the default reports
// `switchedOff`: quick print is disabled with the hint within 30 s, "Etiketten drucken…" stays enabled. With every
// installation disconnected the details page and the delivery actions are disabled with "Kein Etikettendrucker verbunden.".
// Runs at 360 px (phone) and 1280 px (desktop) with axe and the overflow check. Names carry a random tag: the database
// persists across runs. Not run locally yet: see the PR description.

const viewports = {
  phone360: { viewport: { width: 360, height: 780 }, hasTouch: true, isMobile: true },
  desktop1280: { viewport: { width: 1280, height: 800 }, hasTouch: false, isMobile: false },
} as const;

const LOOKUP = "Artikel suchen (EAN, Herstellerartikelnummer oder Name)";
const POLL_MS = 30_000;
const NONE_CONNECTED = t("labels.printer.noneConnected");

const tag = `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;

/** A valid EAN-13 of its own. */
function ean13(): string {
  const body = `${Math.floor(Math.random() * 1e12)}`.padStart(12, "0");
  const sum = [...body].reduce(
    (total, digit, index) => total + Number(digit) * (index % 2 === 0 ? 1 : 3),
    0,
  );
  return body + ((10 - (sum % 10)) % 10);
}

async function signInAs(page: Page, path: string, persona = "user") {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** Keyboard activation, as the print buttons are used by keyboard too. */
async function activate(page: Page, control: Locator) {
  await control.focus();
  await page.keyboard.press("Enter");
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

/** Reads a resource and its ETag (for If-Match). */
async function read(request: APIRequestContext, headers: Record<string, string>, path: string) {
  const response = await request.get(path, { headers });
  expect(response.status(), path).toBe(200);
  return { body: await response.json(), etag: response.headers()["etag"] ?? "" };
}

/** Base64 of bytes (the certificate upload body is base64 of the `.cer` file). */
function base64(bytes: Uint8Array): string {
  return btoa(String.fromCharCode(...bytes));
}

/** A label printer with a certificate, connected and ready (the test endpoints of the fake installation). */
async function readyPrinter(request: APIRequestContext, name: string): Promise<string> {
  const headers = await adminHeaders(request);
  const { id } = await create(request, headers, "/api/printers", { name, model: "LW450" });
  const der = await request.post(`/api/test/printers/${id}/certificate`, { headers });
  expect(der.status()).toBe(200);
  const current = await read(request, headers, `/api/printers/${id}`);
  const put = await request.put(`/api/printers/${id}/certificate`, {
    headers: { ...headers, "If-Match": current.etag },
    data: { certificate: base64(new Uint8Array(await der.body())) },
  });
  expect(put.status(), "certificate").toBe(200);
  await setFake(request, id, { connected: true, status: "ready" });
  return id;
}

/** What the fake installation of a printer answers next (`connected`, `status`). */
async function setFake(
  request: APIRequestContext,
  id: string,
  data: { connected: boolean; status?: string },
) {
  const headers = await adminHeaders(request);
  const response = await request.post(`/api/test/printers/${id}/fake`, { headers, data });
  expect(response.status()).toBe(204);
}

/** Deletes a printer (the default goes back to the shared printer first, by the caller). */
async function removePrinter(request: APIRequestContext, id: string) {
  const headers = await adminHeaders(request);
  const current = await request.get(`/api/printers/${id}`, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(`/api/printers/${id}`, { headers: { ...headers, "If-Match": etag } });
}

/** Makes a printer the default (Admin, If-Match with the ETag that was read). */
async function setDefault(request: APIRequestContext, id: string) {
  const headers = await adminHeaders(request);
  const current = await read(request, headers, `/api/printers/${id}`);
  const response = await request.put(`/api/printers/${id}/default`, {
    headers: { ...headers, "If-Match": current.etag },
  });
  expect(response.status(), "default").toBe(200);
}

interface Seed {
  vendorId: string;
  vendorName: string;
  locationNames: string[];
  categoryId: string;
  accountId: string;
  rateId: string;
}

/** One vendor, two locations, a category and an account per test; the names carry the tag. */
async function seed(request: APIRequestContext, run: string): Promise<Seed> {
  const headers = await adminHeaders(request);
  const rate = await createTaxRate(request, headers);
  // The account number is unique: a collision with a number that earlier runs took (409) is retried with another one.
  let account: { id: string } | undefined;
  for (let attempt = 0; attempt < 20 && !account; attempt++) {
    const response = await request.post("/api/proceeds-accounts", {
      headers,
      data: {
        accountNumber: 4000 + Math.floor(Math.random() * 1000),
        name: `E2E Erlöse Drucker ${tag} ${run}`,
        taxRateId: rate.id,
      },
    });
    if (response.status() === 409) continue;
    expect(response.status(), "/api/proceeds-accounts").toBe(201);
    account = (await response.json()) as { id: string };
  }
  if (!account) throw new Error("no free proceeds account number");
  const vendorName = `Dekowelt Drucker ${tag} ${run}`;
  const vendor = await create(request, headers, "/api/vendors", {
    name: vendorName,
    calculationFactor: 2.5,
  });
  const locationNames = [`Regal ${tag} ${run}`, `Keller ${tag} ${run}`];
  for (const name of locationNames) {
    await create(request, headers, "/api/stock-locations", { name });
  }
  const category = await create(request, headers, "/api/categories", {
    name: `Kerzen Drucker ${tag} ${run}`,
    proceedsAccountId: account.id,
  });
  return {
    vendorId: vendor.id,
    vendorName,
    locationNames,
    categoryId: category.id,
    accountId: account.id,
    rateId: rate.id,
  };
}

const CANDLE = `Stumpenkerze rot ${tag}`;

/** Opens a delivery with the vendor and both locations, then adds one article with one label per location. */
async function draftWithCandle(page: Page, seeded: Seed) {
  await signInAs(page, "/start/lieferung");
  await chooseSearchable(page.getByRole("combobox", { name: "Lieferant" }), seeded.vendorName);
  for (const name of seeded.locationNames) {
    await page.getByRole("checkbox", { name }).check();
  }
  const lookup = page.getByRole("textbox", { name: LOOKUP });
  await expect(lookup).toBeEnabled();
  await lookup.fill(CANDLE);
  await lookup.press("Enter");
  await page
    .getByRole("dialog")
    .getByRole("row", { name: new RegExp(CANDLE) })
    .press("Enter");
  const lines = page
    .getByRole("table", { name: t("stock.lines.caption") })
    .or(page.getByRole("list", { name: t("stock.lines.caption") }));
  await expect(lines.getByText(CANDLE).first()).toBeVisible();
  for (const location of seeded.locationNames) {
    await page
      .getByRole("spinbutton", { name: t("stock.lines.count", { location, article: CANDLE }) })
      .fill("1");
  }
}

const quickName = (printer: string) =>
  new RegExp(`^2 Etiketten auf „${printer}“ drucken für „${CANDLE}“$`);

for (const [viewportName, config] of Object.entries(viewports)) {
  test.describe(`US3 default printer at ${viewportName}`, () => {
    test.use(config);

    test("@printer-state quick print follows the default, a reassigned default takes over, a switched-off default is refused, and no printer disables the actions", async ({
      page,
      request,
    }) => {
      test.setTimeout(180_000);
      const run = Math.random().toString(36).slice(2, 6);
      const laden = `Laden ${tag} ${run}`;
      const keller = `Lager Keller ${tag} ${run}`;
      // The E2E instance holds the shared default printer of the other specs: it is connected now and is switched off
      // from the print actions below, together with the two printers of this test.
      await ensureSharedDefaultPrinter(request);
      const ladenId = await readyPrinter(request, laden);
      const kellerId = await readyPrinter(request, keller);
      await setDefault(request, ladenId);
      try {
        const seeded = await seed(request, run);
        const headers = await adminHeaders(request);
        const ean = ean13();
        await create(request, headers, "/api/articles", {
          name: CANDLE,
          vendorId: seeded.vendorId,
          categoryId: seeded.categoryId,
          buyingPrice: 3.98,
          sellingPrice: 9.9,
          eans: [ean],
          mainEan: ean,
        });

        // Quick print on "Laden": the name and the tooltip carry the default; the job goes to Laden.
        await draftWithCandle(page, seeded);
        const quick = page.getByRole("button", { name: quickName(laden) });
        await expect(quick).toBeVisible();
        await expectNoHorizontalOverflow(page);
        await expectNoAxeViolations(page);
        await activate(page, quick);
        await expect(
          page
            .getByRole("status")
            .filter({ hasText: t("labels.sent.other", { count: 2, name: CANDLE }) })
            .first(),
        ).toBeVisible();

        // An Admin reassigns the default to "Lager Keller" on the details page.
        await signInAs(page, `/admin/drucker/${kellerId}`, "admin");
        await page.getByRole("button", { name: t("printers.action.setDefault") }).click();
        await page
          .getByRole("alertdialog", { name: t("printers.setDefault.title") })
          .getByRole("button", { name: t("printers.setDefault.confirm") })
          .click();
        await expect(
          page.getByText(t("printers.defaultSet", { name: keller }), { exact: true }),
        ).toBeVisible();
        await expectNoAxeViolations(page);

        // After the next poll (30 s while visible) quick print names "Lager Keller".
        await signInAs(page, "/start/lieferung");
        await draftWithCandle(page, seeded);
        await expect(page.getByRole("button", { name: quickName(keller) })).toBeVisible({
          timeout: POLL_MS + 5_000,
        });

        // The default reports switched off: the quick print is disabled with the hint within 30 s, "Etiketten drucken…" stays on.
        await setFake(request, kellerId, { connected: true, status: "switchedOff" });
        const disabled = page.getByRole("button", { name: quickName(keller) });
        await expect(disabled).toHaveAttribute("aria-disabled", "true", {
          timeout: POLL_MS + 5_000,
        });
        await expect(disabled).toHaveAttribute(
          "title",
          t("labels.quick.disabled", { printer: keller, status: "ausgeschaltet" }),
        );
        await expect(
          page.getByRole("button", { name: t("labels.line.printLabel", { name: CANDLE }) }),
        ).not.toHaveAttribute("aria-disabled", "true");
        await expectNoAxeViolations(page);

        // Every installation disconnected: the details page and the delivery actions say so, and are disabled.
        await setFake(request, kellerId, { connected: false });
        await setFake(request, ladenId, { connected: false });
        // The instance holds other printers of earlier specs (the shared one among them): none may stay connected.
        const adminAuth = await adminHeaders(request);
        const listed = await request.get("/api/printers", { headers: adminAuth });
        for (const row of (await listed.json()) as { id: string; available: boolean }[]) {
          if (row.available) await setFake(request, row.id, { connected: false });
        }
        await signInAs(page, `/admin/drucker/${ladenId}`, "admin");
        await expect(
          page.getByText(t("printers.status.notConnected"), { exact: true }).first(),
        ).toBeVisible();
        await signInAs(page, "/start/lieferung");
        await draftWithCandle(page, seeded);
        const first = page.getByRole("button", {
          name: t("labels.line.printLabel", { name: CANDLE }),
        });
        await expect(first).toHaveAttribute("aria-disabled", "true", { timeout: POLL_MS + 5_000 });
        await expect(first).toHaveAttribute("title", NONE_CONNECTED);
        await expectNoAxeViolations(page);
      } finally {
        // The shared printer is connected, ready and the default again; the printers of this test are removed.
        await ensureSharedDefaultPrinter(request);
        await removePrinter(request, ladenId);
        await removePrinter(request, kellerId);
      }
    });
  });
}
