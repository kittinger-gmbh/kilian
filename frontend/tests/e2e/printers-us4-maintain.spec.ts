import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders } from "./support/accounts";
import { ensureSharedDefaultPrinter } from "./support/printers";
import { expectNoAxeViolations, expectNoHorizontalOverflow } from "./posHelpers";
import { chooseSearchable } from "./searchableSelect";

// Feature 011 (selectable printers), US4 (specs/011-printer-selection/tasks.md T070; contracts/ui-routes.md "Admin details
// page"). An Admin withdraws the access of "Laden" ("Zugang entziehen"): the status reads "Noch nicht eingerichtet" and the
// fake installation's next call is refused, so the refused-attempt warning shows. The Admin uploads a certificate again:
// "Bereit" after the fake connects. Delete rules: the default cannot be deleted while another label printer exists; the
// other printer is deleted and gone from the list. Runs at 360 and 1280 px with axe and the overflow check.
// Not run locally yet: see the PR description. Assumes the test endpoints of T024/T048 (`POST /api/test/printers/{id}/fake`
// with `connected` and `status`, `POST /api/test/printers/{id}/certificate`).

const viewports = {
  phone360: { viewport: { width: 360, height: 780 }, hasTouch: true, isMobile: true },
  desktop1280: { viewport: { width: 1280, height: 800 }, hasTouch: false, isMobile: false },
} as const;

const MODEL_LABEL = t("printers.field.model.option");

async function signInAs(page: Page, path: string) {
  await page.goto(`${path}?as=admin`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** Creates a printer through the admin dialog and returns its id from the details page URL. */
async function createPrinterInDialog(page: Page, name: string): Promise<string> {
  await page.goto("/admin/drucker?as=admin");
  await page.getByRole("button", { name: t("printers.create") }).click();
  const dialog = page.getByRole("dialog", { name: t("printers.dialog.create.title") });
  await dialog.getByRole("textbox", { name: t("printers.field.name") }).fill(name);
  await chooseSearchable(
    dialog.getByRole("combobox", { name: t("printers.field.model") }),
    MODEL_LABEL,
  );
  await dialog.getByRole("button", { name: t("printers.action.save") }).click();
  await expect(dialog).toHaveCount(0);
  await expect
    .poll(() => new URL(page.url()).pathname)
    .toMatch(/^\/admin\/drucker\/[0-9a-f-]{36}$/);
  return new URL(page.url()).pathname.split("/").pop()!;
}

/** A test certificate of the printer as a `.cer` file (the key stays with the fake connector). */
async function testCertificate(request: APIRequestContext, id: string) {
  const headers = await adminHeaders(request);
  const response = await request.post(`/api/test/printers/${id}/certificate`, { headers });
  expect(response.status()).toBe(200);
  return {
    name: `kilian-printer-${id}.cer`,
    mimeType: "application/pkix-cert",
    buffer: await response.body(),
  };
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

/** Deletes a printer if it still exists (the default goes back to the shared printer first, by the caller). */
async function removePrinter(request: APIRequestContext, id: string) {
  const headers = await adminHeaders(request);
  const current = await request.get(`/api/printers/${id}`, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(`/api/printers/${id}`, { headers: { ...headers, "If-Match": etag } });
}

/** What the fake installation of a printer does next (test endpoint). */
async function setFake(
  request: APIRequestContext,
  id: string,
  data: { connected: boolean; status?: string },
) {
  const headers = await adminHeaders(request);
  const response = await request.post(`/api/test/printers/${id}/fake`, { headers, data });
  expect(response.status()).toBe(204);
}

for (const [viewportName, config] of Object.entries(viewports)) {
  test.describe(`US4 maintain printers at ${viewportName}`, () => {
    test.use(config);

    // The printers of the test are removed after it, the shared default printer of the other specs is the default again.
    const created: string[] = [];
    test.afterEach(async ({ request }) => {
      await ensureSharedDefaultPrinter(request);
      for (const id of created.splice(0)) await removePrinter(request, id);
    });

    test("@printer-state withdraws the access, refuses the old installation, renews, and deletes by the default rules", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const laden = `Laden ${tag}`;
      const keller = `Lager Keller ${tag}`;

      // Two printers, "Laden" (the default, the first one) and "Lager Keller", both with a certificate and ready.
      await signInAs(page, "/admin/drucker");
      const ladenId = await createPrinterInDialog(page, laden);
      created.push(ladenId);
      await signInAs(page, `/admin/drucker/${ladenId}`);
      await page.getByRole("button", { name: t("printers.setup.upload") }).click();
      const upload = page.getByRole("dialog", { name: t("printers.certificate.dialog.title") });
      await upload
        .locator('input[type="file"]')
        .setInputFiles(await testCertificate(request, ladenId));
      await upload.getByRole("button", { name: t("printers.certificate.upload") }).click();
      await expect(upload).toHaveCount(0);
      await setFake(request, ladenId, { connected: true, status: "ready" });
      await expect(page.getByText(t("printers.status.ready"), { exact: true }).first()).toBeVisible(
        {
          timeout: 15_000,
        },
      );

      // The instance holds the shared default printer of the other specs: "Laden" takes the default over.
      await setDefault(request, ladenId);
      const kellerId = await createPrinterInDialog(page, keller);
      created.push(kellerId);
      await expect(page.getByRole("heading", { level: 1, name: keller })).toBeVisible();
      await setFake(request, kellerId, { connected: false });

      // The default may not be deleted while another label printer exists.
      await signInAs(page, `/admin/drucker/${ladenId}`);
      await expect(page.getByRole("button", { name: t("printers.action.delete") })).toBeDisabled();
      await expect(page.getByText(t("printers.delete.hintDefault"))).toBeVisible();

      // Withdraw the access: "Noch nicht eingerichtet"; the next call of the old installation is refused.
      await page.getByRole("button", { name: t("printers.setup.revoke") }).click();
      const revoke = page.getByRole("alertdialog", { name: t("printers.revoke.title") });
      await revoke.getByRole("button", { name: t("printers.revoke.confirm") }).click();
      await expect(
        page.getByText(t("printers.revoked", { name: laden }), { exact: true }),
      ).toBeVisible();
      await expect(
        page.getByText(t("printers.status.notSetUp"), { exact: true }).first(),
      ).toBeVisible();

      await setFake(request, ladenId, { connected: true, status: "ready" });
      await expect(
        page.getByText(/Am \d{2}\.\d{2}\.\d{4} um \d{2}:\d{2} hat sich eine Installation/),
      ).toBeVisible({ timeout: 15_000 });

      // Upload again: "Bereit" after the fake connects.
      await page.getByRole("button", { name: t("printers.setup.upload") }).click();
      const again = page.getByRole("dialog", { name: t("printers.certificate.dialog.title") });
      await again
        .locator('input[type="file"]')
        .setInputFiles(await testCertificate(request, ladenId));
      await again.getByRole("button", { name: t("printers.certificate.upload") }).click();
      await expect(again).toHaveCount(0);
      await setFake(request, ladenId, { connected: true, status: "ready" });
      await expect(page.getByText(t("printers.status.ready"), { exact: true }).first()).toBeVisible(
        {
          timeout: 15_000,
        },
      );

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);

      // The other printer is not the default: deleting it leaves the list at once.
      await signInAs(page, `/admin/drucker/${kellerId}`);
      await page.getByRole("button", { name: t("printers.action.delete") }).click();
      const remove = page.getByRole("alertdialog", { name: t("printers.delete.title") });
      await remove.getByRole("button", { name: t("printers.delete.confirm") }).click();
      await expect(
        page.getByText(t("printers.deleted", { name: keller }), { exact: true }),
      ).toBeVisible();
      await expect(page.getByRole("row", { name: new RegExp(keller) })).toHaveCount(0);
      await expectNoAxeViolations(page);
    });
  });
}
