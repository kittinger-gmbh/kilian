import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders } from "./support/accounts";
import {
  ensureSharedDefaultPrinter,
  SHARED_PRINTER_NAME,
  uploadTestCertificate,
} from "./support/printers";
import { expectNoAxeViolations, expectNoHorizontalOverflow, seedPosData } from "./posHelpers";
import { chooseSearchable } from "./searchableSelect";

// Feature 012 (fiscalization and receipts), US3: receipt printers in feature 011's "Drucker" (specs/012-fiscalization-
// receipts/tasks.md T040; contracts/ui-routes.md "Drucker (feature 011, changed)"). Admin creates "Bondrucker Theke" with
// the model TSP143: the type reads "Bondrucker", there is no "Standarddrucker" mark and no "Als Standard festlegen". Its
// certificate is uploaded through the API and its fake installation connects (test endpoint), the status reads "Bereit".
// Two registers choose it as their Bondrucker (created through the API); the details page lists both under "Verwendet
// von". Deleting it is refused and the message names both registers. A label print dialog of an article with an EAN does
// not offer the receipt printer (SC-009): its printer field lists the label printers only. Axe and the overflow check at
// every step; the phone project is the 360 px run, the desktop project runs the same flow at 1280 px.
//
// Names carry a random tag: the database persists across runs and the two projects run in parallel. Every data change is
// per run (its own printer, registers and article), and the shared label printer is set up by `ensureSharedDefaultPrinter`,
// which parallel specs already share. So no step needs a single project. Clean-up at the end removes the registers and
// the printer again (best effort: a refused step leaves its data, which the unique names keep apart).

/** A tag for this run: the names stay unique across runs and parallel projects. */
const newTag = () => `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;

const MODEL_TSP = t("printers.field.model.tsp");
const UUID_PATH = /^\/admin\/drucker\/[0-9a-f-]{36}$/;

async function signInAs(page: Page, path: string, persona: string) {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** Creates a register on the seeded location and account, choosing the receipt printer as its Bondrucker; returns its id. */
async function registerNamed(
  request: APIRequestContext,
  headers: Record<string, string>,
  name: string,
  locationId: string,
  accountId: string,
  receiptPrinterId: string,
): Promise<string> {
  const response = await request.post("/api/registers", {
    headers,
    data: { name, locationId, accountId, receiptPrinterId },
  });
  expect(response.status(), `/api/registers (${name})`).toBe(201);
  return ((await response.json()) as { id: string }).id;
}

/** Best-effort clean-up through the API (If-Match with the ETag that was read); a refused delete leaves the row. */
async function removeResource(
  request: APIRequestContext,
  headers: Record<string, string>,
  path: string,
) {
  const current = await request.get(path, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(path, { headers: { ...headers, "If-Match": etag } });
}

test.describe("US3 receipt printers (feature 012)", () => {
  test("Admin sets up the Bondrucker, two registers choose it, deletion is refused by name, label dialogs do not offer it", async ({
    page,
    request,
  }) => {
    const tag = newTag();
    const printerName = `Bondrucker Theke ${tag}`;
    const registerNames = [`E2E Kasse Theke A ${tag}`, `E2E Kasse Theke B ${tag}`];
    const main = page.getByRole("main");

    // Set-up as Admin: the shared label printer (the label dialog lists it), and a location, an asset account and an
    // article with an EAN (posHelpers). The registers are created later, once the printer exists.
    await ensureSharedDefaultPrinter(request);
    const seeded = await seedPosData(request, tag);
    const headers = await adminHeaders(request);
    const article = seeded.articles[0]!;

    // 1. Create the printer: model TSP143 shows the read-only type "Bondrucker".
    await signInAs(page, "/admin/drucker", "admin");
    await expect(page.getByRole("heading", { level: 1, name: t("printers.title") })).toBeVisible();
    await page.getByRole("button", { name: t("printers.create") }).click();
    const create = page.getByRole("dialog", { name: t("printers.dialog.create.title") });
    await create.getByRole("textbox", { name: t("printers.field.name") }).fill(printerName);
    await chooseSearchable(
      create.getByRole("combobox", { name: t("printers.field.model") }),
      MODEL_TSP,
    );
    await expect(
      create.getByText(t("printers.field.typeLine.receipt"), { exact: true }),
    ).toBeVisible();
    await expectNoAxeViolations(page);
    await create.getByRole("button", { name: t("printers.action.save") }).click();
    await expect(create).toHaveCount(0);
    await expect(
      page.getByText(t("printers.created", { name: printerName }), { exact: true }),
    ).toBeVisible();
    await expect.poll(() => new URL(page.url()).pathname).toMatch(UUID_PATH);
    const printerId = new URL(page.url()).pathname.split("/").pop()!;

    // The details page: type "Bondrucker", no "Standarddrucker" mark, no "Als Standard festlegen".
    await expect(page.getByRole("heading", { level: 1, name: printerName })).toBeVisible();
    await expect(main.getByText(t("printers.type.receipt"), { exact: true }).first()).toBeVisible();
    await expect(main.getByText(t("printers.badge.default"), { exact: true })).toHaveCount(0);
    await expect(
      main.getByRole("button", { name: t("printers.action.setDefault"), exact: true }),
    ).toHaveCount(0);
    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);

    // 2. Certificate and fake installation: the status turns "Bereit" within 15 s.
    await uploadTestCertificate(request, printerId);
    const fake = await request.post(`/api/test/printers/${printerId}/fake`, {
      headers,
      data: { connected: true, status: "ready" },
    });
    expect(fake.status()).toBe(204);
    await page.reload();
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expect(page.getByText(t("printers.status.ready"), { exact: true }).first()).toBeVisible({
      timeout: 15_000,
    });

    // The list: the row shows "Bondrucker" and no "Standarddrucker".
    await page.goto("/admin/drucker?as=admin");
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    const row = page.getByRole("row", { name: new RegExp(printerName) });
    await expect(row).toContainText(t("printers.type.receipt"));
    await expect(row).toContainText(t("printers.status.ready"), { timeout: 15_000 });
    await expect(row).not.toContainText(t("printers.badge.default"));
    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);

    // 3. Two registers choose the printer as their Bondrucker; the details page lists both under "Verwendet von".
    const registerIds: string[] = [];
    for (const name of registerNames) {
      registerIds.push(
        await registerNamed(
          request,
          headers,
          name,
          seeded.locationId,
          seeded.assetAccountId,
          printerId,
        ),
      );
    }
    await page.goto(`/admin/drucker/${printerId}?as=admin`);
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expect(main.getByRole("heading", { name: t("printers.group.usedBy") })).toBeVisible();
    for (const name of registerNames) {
      await expect(main.getByRole("link", { name: new RegExp(name) })).toBeVisible();
    }
    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);

    // 4. Deleting it is refused: the dialog closes and the message names both registers.
    await main.getByRole("button", { name: t("printers.action.delete"), exact: true }).click();
    const confirm = page.getByRole("alertdialog", { name: t("printers.delete.title") });
    await expect(confirm).toBeVisible();
    await expectNoAxeViolations(page);
    await confirm.getByRole("button", { name: t("printers.delete.confirm"), exact: true }).click();
    await expect(confirm).toHaveCount(0);
    const refusal = page.getByText(/^Der Drucker ist Bondrucker der Kassen /);
    await expect(refusal).toBeVisible();
    for (const name of registerNames) {
      await expect(refusal).toContainText(name);
    }
    await expect(page.getByRole("heading", { level: 1, name: printerName })).toBeVisible();
    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);

    // 5. The label print dialog of an article with an EAN does not offer the receipt printer (SC-009).
    await signInAs(page, `/artikelverwaltung/artikel/${article.id}`, "user");
    await page
      .getByRole("button", { name: t("labels.details.action", { name: article.name }) })
      .focus();
    await page.keyboard.press("Enter");
    const labelDialog = page.getByRole("dialog", { name: t("labels.dialog.title") });
    await expect(labelDialog).toBeVisible();
    await expect(labelDialog.getByText(printerName)).toHaveCount(0);
    // Open the printer field: the shared label printer is listed, the receipt printer is not.
    await labelDialog.getByRole("combobox", { name: t("labels.printer.label") }).click();
    await expect(
      page.getByRole("option", { name: new RegExp(SHARED_PRINTER_NAME) }).first(),
    ).toBeVisible();
    await expect(page.getByRole("option", { name: new RegExp(printerName) })).toHaveCount(0);
    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);

    // Clean-up: the registers go first (the printer is refused while they choose it).
    for (const registerId of registerIds) {
      await removeResource(request, headers, `/api/registers/${registerId}`);
    }
    await removeResource(request, headers, `/api/printers/${printerId}`);
  });
});
