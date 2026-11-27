import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders } from "./support/accounts";
import { uploadTestCertificate } from "./support/printers";
import { expectNoAxeViolations, expectNoHorizontalOverflow } from "./posHelpers";
import { chooseSearchable } from "./searchableSelect";

// Feature 011 (selectable printers), US5 (specs/011-printer-selection/tasks.md T076; contracts/ui-routes.md "Printer page",
// "Queue", "Start page card", "Print dialogs"). As a User: the start card shows both printers with their status (polled
// every 15 s); the fake installation of "Laden" pauses → "Pausiert" within 30 s. Its queue holds two KILIAN jobs and one
// foreign job: the printer page lists two rows (the foreign job is not KILIAN's and is not in the table). "Warteschlange
// leeren" → "2 Aufträge entfernt."; the foreign job stays. Runs at 360 and 1280 px with axe and the overflow check.
// Not run locally yet: see the PR description. The fake's body (T024): `connected`, `status`, `queue` (entries with
// `labelCount` and `state`) and `foreignJobs` (count of jobs not made by KILIAN). After the clearing, `GET
// /api/test/printers/{id}/queue` (T077) answers what the fake still holds: no KILIAN entries, the foreign job. The print-error part ("Druckerstatus" from a failed print and the restored dialog) is covered by the
// unit tests (printDialogRestore.test.tsx), not here.

const viewports = {
  phone360: { viewport: { width: 360, height: 780 }, hasTouch: true, isMobile: true },
  desktop1280: { viewport: { width: 1280, height: 800 }, hasTouch: false, isMobile: false },
} as const;

const MODEL_LABEL = t("printers.field.model.option");

async function signInAs(page: Page, path: string, persona: string) {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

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

/** What the fake's local queue still holds (test endpoint, T077): its KILIAN entries and the count of foreign jobs. */
async function fakeQueue(request: APIRequestContext, id: string) {
  const response = await request.get(`/api/test/printers/${id}/queue`);
  expect(response.status()).toBe(200);
  return (await response.json()) as { queue: unknown[]; foreignJobs: number };
}

/** The fake installation of a printer (test endpoint, as Admin). */
async function setFake(request: APIRequestContext, id: string, data: Record<string, unknown>) {
  const headers = await adminHeaders(request);
  const response = await request.post(`/api/test/printers/${id}/fake`, { headers, data });
  expect(response.status()).toBe(204);
}

for (const [viewportName, config] of Object.entries(viewports)) {
  test.describe(`US5 printer status and queue at ${viewportName}`, () => {
    test.use(config);

    test("the User sees the status on the start card, the queue of the printer and clears the KILIAN jobs", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const laden = `Laden ${tag}`;
      const keller = `Lager Keller ${tag}`;

      // Two printers as Admin; both connected and ready (fake).
      await signInAs(page, "/admin/drucker", "admin");
      const ladenId = await createPrinterInDialog(page, laden);
      const kellerId = await createPrinterInDialog(page, keller);
      // A certified printer: without a certificate it is "Noch nicht eingerichtet" and never reports its status.
      await uploadTestCertificate(request, ladenId);
      await uploadTestCertificate(request, kellerId);
      await setFake(request, ladenId, { connected: true, status: "ready" });
      await setFake(request, kellerId, { connected: true, status: "ready" });

      // As User: the start card lists both printers, each row linking to its printer page.
      await signInAs(page, "/start", "user");
      const card = page.getByRole("region", { name: t("printers.start.title") });
      await expect(card.getByRole("link", { name: new RegExp(laden) })).toBeVisible({
        timeout: 15_000,
      });
      await expect(card.getByRole("link", { name: new RegExp(keller) })).toBeVisible();

      // The fake of "Laden" pauses: "Pausiert" on the start card within 30 s.
      await setFake(request, ladenId, { connected: true, status: "paused" });
      await expect(
        card
          .getByRole("link", { name: new RegExp(laden) })
          .getByText(t("printers.status.paused"), { exact: true }),
      ).toBeVisible({
        timeout: 30_000,
      });

      // Two KILIAN jobs and one foreign job in the queue of "Laden".
      await setFake(request, ladenId, {
        connected: true,
        status: "paused",
        queue: [
          { labelCount: 24, state: "waiting" },
          { labelCount: 3, state: "waiting" },
        ],
        foreignJobs: 1,
      });
      await card.getByRole("link", { name: new RegExp(laden) }).click();
      await expect(page).toHaveURL(new RegExp(`/drucker/${ladenId}`));
      await expect(page.getByRole("heading", { level: 1, name: new RegExp(laden) })).toBeVisible();
      const queue = page.getByRole("table", { name: t("printers.group.queue") });
      // Header row and the two KILIAN entries; the foreign job is not listed.
      await expect(queue.getByRole("row")).toHaveCount(3, { timeout: 10_000 });
      await expect(page.getByRole("link", { name: t("printers.action.manage") })).toHaveCount(0);

      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);

      // The User clears the queue: "2 Aufträge entfernt.".
      await page.getByRole("button", { name: t("printers.queue.clear") }).click();
      const clear = page.getByRole("alertdialog", { name: t("printers.queue.clear.title") });
      await clear.getByRole("button", { name: t("printers.queue.clear.confirm") }).click();
      await expect(
        page.getByText(t("printers.queue.clear.done", { count: 2 }), { exact: true }),
      ).toBeVisible();
      // The KILIAN entries are gone and the fake still holds the foreign job.
      await expect(page.getByText(t("printers.queue.empty"), { exact: true })).toBeVisible();
      expect(await fakeQueue(request, ladenId)).toEqual({ queue: [], foreignJobs: 1 });
      await expectNoAxeViolations(page);
    });
  });
}
