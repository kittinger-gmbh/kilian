import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders } from "./support/accounts";
import { expectNoAxeViolations, expectNoHorizontalOverflow } from "./posHelpers";
import { chooseSearchable } from "./searchableSelect";

// Feature 011 (selectable printers), US1 (specs/011-printer-selection/tasks.md T038; contracts/ui-routes.md).
// Admin creates "Laden" and "Lager Keller", a duplicate name is refused at the field, a test certificate is uploaded
// through the upload dialog, the fake installation connects and reports ready, and the list shows "Bereit" within 15 s.
// A User sees no admin tile and gets the forbidden page at /admin/drucker.
// The certificate comes from the test endpoint POST /api/test/printers/{id}/certificate (DER, application/pkix-cert); the
// fake connector keeps its private key and signs the assertions. Runs at 360 px (phone) and 1280 px (desktop) with axe and
// the overflow check. Names carry a random tag: the database persists across runs.

const viewports = {
  phone360: { viewport: { width: 360, height: 780 }, hasTouch: true, isMobile: true },
  desktop1280: { viewport: { width: 1280, height: 800 }, hasTouch: false, isMobile: false },
} as const;

const MODEL_LABEL = t("printers.field.model.option");

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** Creates a printer through the admin dialog and returns its id from the details page URL. */
async function createPrinterInDialog(page: Page, name: string): Promise<string> {
  await page.getByRole("button", { name: t("printers.create") }).click();
  const dialog = page.getByRole("dialog", { name: t("printers.dialog.create.title") });
  await dialog.getByRole("textbox", { name: t("printers.field.name") }).fill(name);
  await chooseSearchable(
    dialog.getByRole("combobox", { name: t("printers.field.model") }),
    MODEL_LABEL,
  );
  await dialog.getByRole("button", { name: t("printers.action.save") }).click();
  await expect(dialog).toHaveCount(0);
  await expect(page.getByText(t("printers.created", { name }), { exact: true })).toBeVisible();
  await expect
    .poll(() => new URL(page.url()).pathname)
    .toMatch(/^\/admin\/drucker\/[0-9a-f-]{36}$/);
  return new URL(page.url()).pathname.split("/").pop()!;
}

/** The fake installation of a printer connects and reports ready (test endpoint, as Admin). */
async function connectFakeReady(request: APIRequestContext, id: string) {
  const headers = await adminHeaders(request);
  const response = await request.post(`/api/test/printers/${id}/fake`, {
    headers,
    data: { connected: true, status: "ready" },
  });
  expect(response.status()).toBe(204);
}

/** A test certificate of the printer as a `.cer` file for the upload input (the key stays with the fake connector). */
async function testCertificate(request: APIRequestContext, id: string) {
  const headers = await adminHeaders(request);
  const response = await request.post(`/api/test/printers/${id}/certificate`, { headers });
  expect(response.status()).toBe(200);
  return {
    name: `kilian-printer-${id}.cer`,
    mimeType: "application/pkix-cert",
    // APIResponse.body() is already a Buffer (Playwright type), so no Buffer import is needed.
    buffer: await response.body(),
  };
}

for (const [viewportName, config] of Object.entries(viewports)) {
  test.describe(`US1 printer setup at ${viewportName}`, () => {
    test.use(config);

    test("Admin creates two printers, refuses a duplicate name, uploads the certificate and sees Bereit", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const laden = `Laden ${tag}`;
      const keller = `Lager Keller ${tag}`;

      await signInAs(page, "admin", "/admin/drucker");
      await expect(
        page.getByRole("heading", { level: 1, name: t("printers.title") }),
      ).toBeVisible();

      const ladenId = await createPrinterInDialog(page, laden);

      // The details page shows the setup; the printer has no certificate yet.
      await expect(
        page.getByText(t("printers.status.notSetUp"), { exact: true }).first(),
      ).toBeVisible();
      await expect(page.getByText(t("printers.setup.certificate.none"))).toBeVisible();

      // A second printer, then the duplicate name in a different case and with spaces around it.
      await page.goto(`/admin/drucker?as=admin`);
      await createPrinterInDialog(page, keller);

      await page.goto(`/admin/drucker?as=admin`);
      await page.getByRole("button", { name: t("printers.create") }).click();
      const duplicate = page.getByRole("dialog", { name: t("printers.dialog.create.title") });
      await duplicate
        .getByRole("textbox", { name: t("printers.field.name") })
        .fill(`  ${laden.toLowerCase()} `);
      await chooseSearchable(
        duplicate.getByRole("combobox", { name: t("printers.field.model") }),
        MODEL_LABEL,
      );
      await duplicate.getByRole("button", { name: t("printers.action.save") }).click();
      await expect(duplicate.getByText(t("printers.error.name.duplicate"))).toBeVisible();
      await duplicate.getByRole("button", { name: t("printers.action.cancel") }).click();
      await expect(duplicate).toHaveCount(0);

      // Upload the test certificate through the dialog.
      await page.goto(`/admin/drucker/${ladenId}?as=admin`);
      await page.getByRole("button", { name: t("printers.setup.upload") }).click();
      const upload = page.getByRole("dialog", { name: t("printers.certificate.dialog.title") });
      await upload
        .locator('input[type="file"]')
        .setInputFiles(await testCertificate(request, ladenId));
      await upload.getByRole("button", { name: t("printers.certificate.upload") }).click();
      await expect(upload).toHaveCount(0);
      await expect(
        page.getByText(t("printers.certificate.uploaded", { name: laden }), { exact: true }),
      ).toBeVisible();
      await expect(page.getByText(t("printers.setup.certificate.none"))).toHaveCount(0);

      // The fake installation connects and reports ready: the status turns "Bereit" within 15 s.
      await connectFakeReady(request, ladenId);
      await expect(page.getByText(t("printers.status.ready"), { exact: true }).first()).toBeVisible(
        {
          timeout: 15_000,
        },
      );

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);

      // The list shows both printers: "Bereit" for Laden, "Noch nicht eingerichtet" for Lager Keller.
      await page.goto(`/admin/drucker?as=admin`);
      await expect(page.getByRole("row", { name: new RegExp(laden) })).toContainText(
        t("printers.status.ready"),
        { timeout: 15_000 },
      );
      await expect(page.getByRole("row", { name: new RegExp(keller) })).toContainText(
        t("printers.status.notSetUp"),
      );

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });

    test("a User sees no admin tile and gets the forbidden page at /admin/drucker", async ({
      page,
    }) => {
      await signInAs(page, "user", "/admin");
      await expect(page.getByRole("main").getByRole("link", { name: /^Drucker/ })).toHaveCount(0);

      await signInAs(page, "user", "/admin/drucker");
      await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toBeVisible();
      await expect(page.getByText(t("error.forbidden.body"))).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);
    });
  });
}
