import { expect, test, type APIRequestContext, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders, createTaxRate } from "./support/accounts";
import { ensureSharedDefaultPrinter } from "./support/printers";
import { chooseSearchable } from "./searchableSelect";
import { expectNoAxeViolations, expectNoHorizontalOverflow } from "./posHelpers";

// Feature 011 (selectable printers), US2 (specs/011-printer-selection/tasks.md T054; contracts/ui-routes.md "Print dialogs").
// Two printers: "Laden" (the default, ready) and "Lager Keller" (certified, first not connected, then connected with
// `noLabels`). The article quantity dialog pre-selects the default; "Lager Keller" is listed disabled as "Nicht verbunden"
// and, once connected, selectable as "Keine Etiketten". Three labels printed there are recorded for "Lager Keller" only.
// On a finalized delivery "Alle Etiketten drucken" sends the whole job to the printer chosen in its dialog. Reopening a
// dialog pre-selects the default again. The printers change the default, so the tests carry `@printer-state` and run
// after the parallel projects. Runs at 360 px and 1280 px with axe and the overflow check. Names carry a random tag.

const viewports = {
  phone360: { viewport: { width: 360, height: 780 }, hasTouch: true, isMobile: true },
  desktop1280: { viewport: { width: 1280, height: 800 }, hasTouch: false, isMobile: false },
} as const;

const PRINTER_LABEL = t("labels.printer.label");
const NOT_CONNECTED = t("printers.status.notConnected");
const NO_LABELS = t("printers.status.noLabels");
const tag = `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;

/** A valid EAN-13 of its own, so that the recorded labels of this run can be told apart. */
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

/** A label printer with a certificate, not yet connected (the test endpoints of the fake installation). */
async function certifiedPrinter(request: APIRequestContext, name: string): Promise<string> {
  const headers = await adminHeaders(request);
  const { id } = await create(request, headers, "/api/printers", { name, model: "LW450" });
  const der = await request.post(`/api/test/printers/${id}/certificate`, { headers });
  expect(der.status()).toBe(200);
  const current = await request.get(`/api/printers/${id}`, { headers });
  const put = await request.put(`/api/printers/${id}/certificate`, {
    headers: { ...headers, "If-Match": current.headers()["etag"] ?? "" },
    data: { certificate: btoa(String.fromCharCode(...new Uint8Array(await der.body()))) },
  });
  expect(put.status(), "certificate").toBe(200);
  return id;
}

/** What the fake installation of a printer answers next. */
async function setFake(
  request: APIRequestContext,
  id: string,
  data: { connected: boolean; status?: string },
) {
  const headers = await adminHeaders(request);
  const response = await request.post(`/api/test/printers/${id}/fake`, { headers, data });
  expect(response.status()).toBe(204);
}

/** Makes a printer the default (Admin, If-Match with the ETag that was read). */
async function setDefault(request: APIRequestContext, id: string) {
  const headers = await adminHeaders(request);
  const current = await request.get(`/api/printers/${id}`, { headers });
  const response = await request.put(`/api/printers/${id}/default`, {
    headers: { ...headers, "If-Match": current.headers()["etag"] ?? "" },
  });
  expect(response.status(), "default").toBe(200);
}

/** The labels the fake connector recorded for one printer and one EAN, over all its jobs. */
async function recordedAt(request: APIRequestContext, printerId: string, ean: string) {
  const headers = await adminHeaders(request);
  const response = await request.get(`/api/test/printers/${printerId}/jobs`, { headers });
  expect(response.status()).toBe(200);
  const jobs = (await response.json()) as { jobs: { labels: { ean: string }[] }[] };
  return jobs.jobs.flatMap((job) => job.labels).filter((label) => label.ean === ean);
}

/** Deletes a printer (the default is handed to the shared printer first by the caller). */
async function removePrinter(request: APIRequestContext, id: string) {
  const headers = await adminHeaders(request);
  const current = await request.get(`/api/printers/${id}`, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(`/api/printers/${id}`, { headers: { ...headers, "If-Match": etag } });
}

/** Opens the quantity dialog of an article by its action, with the keyboard. */
async function openArticleDialog(page: Page, article: string): Promise<Locator> {
  await activate(
    page,
    page.getByRole("button", { name: t("labels.details.action", { name: article }) }),
  );
  return page.getByRole("dialog", { name: t("labels.dialog.title") });
}

/**
 * Opens the printer list of a dialog and picks the option with the label once it is listed and enabled. The field polls
 * every 15 s, so the list is opened again until the option appears (a click on the combobox toggles the list).
 */
async function chooseListedPrinter(page: Page, combobox: Locator, label: string) {
  const option = page.getByRole("option", { name: label, exact: true });
  await expect
    .poll(
      async () => {
        await combobox.click();
        const listed = await option.isVisible();
        if (!listed) await combobox.click();
        return listed;
      },
      { timeout: 30_000, intervals: [1_000] },
    )
    .toBe(true);
  await option.click();
  await expect(combobox).toContainText(label);
}

/** Seed: a vendor, two locations, a category and an account; one article with an EAN per test. */
interface Seed {
  vendorId: string;
  vendorName: string;
  locationNames: string[];
  categoryId: string;
  accountId: string;
  rateId: string;
}

async function seed(request: APIRequestContext, run: string): Promise<Seed> {
  const headers = await adminHeaders(request);
  const rate = await createTaxRate(request, headers);
  let account: { id: string } | undefined;
  for (let attempt = 0; attempt < 30 && !account; attempt++) {
    const response = await request.post("/api/proceeds-accounts", {
      headers,
      data: {
        accountNumber: 4000 + Math.floor(Math.random() * 1000),
        name: `E2E Erlöse Drucker Wahl ${tag} ${run} ${attempt}`,
        taxRateId: rate.id,
      },
    });
    if (response.status() === 201) account = (await response.json()) as { id: string };
    else expect(response.status(), "/api/proceeds-accounts").toBe(409);
  }
  if (!account) throw new Error("no free account number");
  const vendorName = `Dekowelt Wahl ${tag} ${run}`;
  const vendor = await create(request, headers, "/api/vendors", {
    name: vendorName,
    calculationFactor: 2.5,
  });
  const locationNames = [`Regal ${tag} ${run}`, `Keller ${tag} ${run}`];
  for (const name of locationNames) {
    await create(request, headers, "/api/stock-locations", { name });
  }
  const category = await create(request, headers, "/api/categories", {
    name: `Kerzen Wahl ${tag} ${run}`,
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

async function createArticle(
  request: APIRequestContext,
  headers: Record<string, string>,
  seeded: Seed,
  name: string,
  ean: string,
): Promise<string> {
  const article = await create(request, headers, "/api/articles", {
    name,
    vendorId: seeded.vendorId,
    categoryId: seeded.categoryId,
    buyingPrice: 3.98,
    sellingPrice: 9.9,
    eans: [ean],
    mainEan: ean,
  });
  return article.id;
}

/** Removes the seed, the articles and the test printers; the default goes back to the shared printer first. */
async function cleanUp(
  request: APIRequestContext,
  seeded: Seed | undefined,
  articleIds: string[],
  printerIds: string[],
) {
  const headers = await adminHeaders(request);
  await ensureSharedDefaultPrinter(request);
  for (const id of printerIds) await removePrinter(request, id);
  for (const id of articleIds) await remove(request, headers, `/api/articles/${id}`);
  if (!seeded) return;
  await remove(request, headers, `/api/categories/${seeded.categoryId}`);
  await remove(request, headers, `/api/vendors/${seeded.vendorId}`);
  await remove(request, headers, `/api/proceeds-accounts/${seeded.accountId}`);
  await remove(request, headers, `/api/tax-rates/${seeded.rateId}`);
}

/** Deletes a resource if it still exists; a vendor in a finalized delivery stays (the API refuses it). */
async function remove(request: APIRequestContext, headers: Record<string, string>, path: string) {
  const current = await request.get(path, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(path, { headers: { ...headers, "If-Match": etag } });
}

for (const [viewportName, config] of Object.entries(viewports)) {
  test.describe(`US2 printer choice at ${viewportName}`, () => {
    test.use(config);

    test("@printer-state the dialog pre-selects the default, lists Lager Keller as not connected, then prints three labels there only", async ({
      page,
      request,
    }) => {
      test.setTimeout(120_000);
      const run = Math.random().toString(36).slice(2, 6);
      const laden = `Laden ${tag} ${run}`;
      const keller = `Lager Keller ${tag} ${run}`;
      const ladenId = await certifiedPrinter(request, laden);
      const kellerId = await certifiedPrinter(request, keller);
      await setFake(request, ladenId, { connected: true, status: "ready" });
      await setDefault(request, ladenId);
      const articleName = `Stumpenkerze ${tag} ${run}`;
      const ean = ean13();
      const seeded = await seed(request, run);
      const articleId = await createArticle(
        request,
        await adminHeaders(request),
        seeded,
        articleName,
        ean,
      );
      try {
        await signInAs(page, `/artikelverwaltung/artikel/${articleId}`);
        const dialog = await openArticleDialog(page, articleName);
        const combobox = dialog.getByRole("combobox", { name: PRINTER_LABEL });

        // The default is pre-selected; Lager Keller is listed, not connected, and disabled.
        await expect(combobox).toContainText(laden);
        await combobox.click();
        await expect(
          page.getByRole("option", { name: `${keller} – ${NOT_CONNECTED}`, exact: true }),
        ).toHaveAttribute("aria-disabled", "true", { timeout: 20_000 });
        await expectNoHorizontalOverflow(page);
        await expectNoAxeViolations(page);
        await combobox.click();

        // Connected with no labels: the option is selectable; three labels go to Lager Keller.
        await setFake(request, kellerId, { connected: true, status: "noLabels" });
        const kellerOption = page.getByRole("option", {
          name: `${keller} – ${NO_LABELS}`,
          exact: true,
        });
        await expect
          .poll(
            async () => {
              await combobox.click();
              const listed = await kellerOption.isVisible();
              if (!listed) await combobox.click();
              return listed;
            },
            { timeout: 30_000, intervals: [1_000] },
          )
          .toBe(true);
        await expect(kellerOption).not.toHaveAttribute("aria-disabled", "true");
        await kellerOption.click();
        await expect(combobox).toContainText(`${keller} – ${NO_LABELS}`);
        await expectNoAxeViolations(page);

        const count = dialog.getByRole("textbox", { name: t("labels.dialog.count") });
        await count.fill("3");
        await count.press("Enter");
        await expect(dialog).toBeHidden();
        await expect(
          page
            .getByRole("status")
            .filter({
              hasText: t("labels.sentTo.other", { count: 3, name: articleName, printer: keller }),
            })
            .first(),
        ).toBeVisible();
        expect(await recordedAt(request, kellerId, ean)).toHaveLength(3);
        expect(await recordedAt(request, ladenId, ean)).toHaveLength(0);

        // Reopening the dialog pre-selects the default again.
        const reopened = await openArticleDialog(page, articleName);
        await expect(reopened.getByRole("combobox", { name: PRINTER_LABEL })).toContainText(laden);
        await expectNoAxeViolations(page);
        await reopened.getByRole("button", { name: t("labels.cancel") }).click();
        await expect(reopened).toBeHidden();
      } finally {
        await cleanUp(request, seeded, [articleId], [ladenId, kellerId]);
      }
    });

    test("@printer-state a finalized delivery prints all its labels on the printer chosen in the dialog", async ({
      page,
      request,
    }) => {
      test.setTimeout(150_000);
      const run = Math.random().toString(36).slice(2, 6);
      const laden = `Laden ${tag} ${run}`;
      const keller = `Lager Keller ${tag} ${run}`;
      const ladenId = await certifiedPrinter(request, laden);
      const kellerId = await certifiedPrinter(request, keller);
      await setFake(request, ladenId, { connected: true, status: "ready" });
      await setFake(request, kellerId, { connected: true, status: "noLabels" });
      await setDefault(request, ladenId);
      const seeded = await seed(request, run);
      const headers = await adminHeaders(request);
      const names = [`Stumpen ${tag} ${run}`, `Stab ${tag} ${run}`];
      const eans = [ean13(), ean13()];
      const articleIds: string[] = [];
      for (const [index, name] of names.entries()) {
        articleIds.push(await createArticle(request, headers, seeded, name, eans[index]!));
      }
      try {
        // A delivery of two lines with two labels each, finalized.
        await signInAs(page, "/start/lieferung");
        await chooseSearchable(
          page.getByRole("combobox", { name: "Lieferant" }),
          seeded.vendorName,
        );
        for (const location of seeded.locationNames) {
          await page.getByRole("checkbox", { name: location }).check();
        }
        const lookup = page.getByRole("textbox", {
          name: "Artikel suchen (EAN, Herstellerartikelnummer oder Name)",
        });
        await expect(lookup).toBeEnabled();
        for (const name of names) {
          await lookup.fill(name);
          await lookup.press("Enter");
          await page
            .getByRole("dialog")
            .getByRole("row", { name: new RegExp(name) })
            .press("Enter");
          await page
            .getByRole("spinbutton", {
              name: t("stock.lines.count", { location: seeded.locationNames[0]!, article: name }),
            })
            .fill("2");
        }
        await activate(page, page.getByRole("button", { name: "Abschließen" }));
        await activate(
          page,
          page.getByRole("alertdialog").getByRole("button", { name: "Abschließen" }),
        );
        await expect(page.getByText(/wurde abgeschlossen\./)).toBeVisible();

        // "Alle Etiketten drucken": the default is Laden; the dialog switches to Lager Keller and sends the job there.
        const printAll = page.getByRole("button", { name: t("labels.bulk.action") });
        // The button stays disabled until the printer list has loaded and shows a connected printer.
        await expect(printAll).toBeEnabled();
        await activate(page, printAll);
        const dialog = page.getByRole("dialog", { name: t("labels.bulk.title") });
        await expect(dialog).toBeVisible();
        const combobox = dialog.getByRole("combobox", { name: PRINTER_LABEL });
        await expect(combobox).toContainText(laden);
        await chooseListedPrinter(page, combobox, `${keller} – ${NO_LABELS}`);
        await expectNoHorizontalOverflow(page);
        await expectNoAxeViolations(page);
        await activate(page, dialog.getByRole("button", { name: t("labels.print") }));
        await expect(
          page
            .getByRole("status")
            .filter({
              hasText: t("labels.bulk.sentTo", { labels: 4, articles: 2, printer: keller }),
            })
            .first(),
        ).toBeVisible();

        for (const [index, ean] of eans.entries()) {
          expect(await recordedAt(request, kellerId, ean), names[index]).toHaveLength(2);
          expect(await recordedAt(request, ladenId, ean), names[index]).toHaveLength(0);
        }
      } finally {
        await cleanUp(request, seeded, articleIds, [ladenId, kellerId]);
      }
    });
  });
}
