import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders } from "./support/accounts";
import { ensureReceiptPrinter, putRegisterInOperation } from "./support/fiscal";
import {
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  seedPosData,
  type PosSeed,
} from "./posHelpers";
import { watchStatusBar } from "./support/statusBar";

// Feature 012 (fiscalization and receipts), US7: the DEP export and the end of operation (specs/012-fiscalization-receipts/
// tasks.md T103; contracts/ui-routes.md "Admin: Kassa › Fiskalisierung" "DEP-Export" and "Außer Betrieb nehmen").
// The DEP export is made in the fiskaltrust portal (the portal link opens a new tab); Admin marks the period as exported
// with "Als exportiert markieren" (from, to), and the list shows it as "Im Portal erstellt" (research R9, T138). The day is
// closed (no sales: the count is 0,00 €), the Kassa is taken out of operation
// by typing its name (a Schlussbeleg prints on the shared receipt printer), and afterwards the register no longer appears
// in the register selection.
//
// Not covered: the monthly receipt at the closing of a month's last day. The E2E host runs on the real clock (today is
// not a month's last day in CI), so the Monatsbeleg is covered by the integration tests only.
//
// The Kassa is taken out of operation for good: the register is its own (created for this run), the shared receipt
// printer and the company data are not changed.

async function signInAs(page: Page, path: string, persona: string) {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** A local calendar day as `yyyy-MM-dd` (the form of the period fields). */
const localDay = (date: Date) =>
  `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, "0")}-${String(date.getDate()).padStart(2, "0")}`;

/** `yyyy-MM-dd` as `dd.MM.yyyy` (the form of the list). */
const germanDay = (day: string) => {
  const [year, month, date] = day.split("-");
  return `${date}.${month}.${year}`;
};

async function printsOf(
  request: APIRequestContext,
  printerId: string,
  registerName: string,
): Promise<string[]> {
  const body = (await (await request.get(`/api/test/printers/${printerId}/prints`)).json()) as {
    prints: { documentName: string }[];
  };
  return body.prints
    .map((print) => print.documentName)
    .filter((name) => name.endsWith(` ${registerName}`) && !/ B ft1#1 /.test(name));
}

/** A register of its own in the seeded location and account, with the shared receipt printer chosen (not in operation). */
async function ownRegister(
  request: APIRequestContext,
  seed: PosSeed,
  name: string,
  printerId: string,
) {
  const headers = await adminHeaders(request);
  const created = await request.post("/api/registers", {
    headers,
    data: {
      name,
      locationId: seed.locationId,
      accountId: seed.assetAccountId,
      receiptPrinterId: printerId,
    },
  });
  expect(created.status(), "/api/registers").toBe(201);
  return ((await created.json()) as { id: string }).id;
}

test.describe("US7 DEP export and end of operation (feature 012)", () => {
  test("a DEP export is marked as made in the portal, a closed day and the Schlussbeleg take the Kassa out of operation", async ({
    page,
    request,
  }) => {
    const tag = Math.random().toString(36).slice(2, 8);
    const seed = await seedPosData(request, tag);
    const printerId = await ensureReceiptPrinter(request, seed.headers);
    const name = `E2E Kasse Ende ${tag}`;
    // The register is in operation: its start receipt is the one the stop receipt follows.
    const registerId = await ownRegister(request, seed, name, printerId);
    await putRegisterInOperation(request, registerId);

    // 1. Admin: the DEP export is made in the fiskaltrust portal (a link that opens a new tab); the period is then marked as
    // made there with "Als exportiert markieren". The list shows the marking as "Im Portal erstellt".
    await signInAs(page, `/admin/kassen/${registerId}/fiskalisierung`, "admin");
    // The innermost section with the heading (the tab's wrapper is a section too).
    const dep = page
      .locator("section")
      .filter({ has: page.getByRole("heading", { name: t("fiscal.dep.title"), exact: true }) })
      .last();
    const portal = dep.getByRole("link", {
      name: `${t("fiscal.dep.portalLink")} ${t("fiscal.dep.portalLink.newTab")}`,
      exact: true,
    });
    await expect(portal).toHaveAttribute("href", "https://portal.fiskaltrust.eu");
    await expect(portal).toHaveAttribute("target", "_blank");
    await expect(portal).toHaveAttribute("rel", "noopener noreferrer");

    // The period from the day of the start receipt until today (both fields are set here, so the day is known).
    const today = localDay(new Date());
    await dep.getByLabel(t("fiscal.dep.from"), { exact: true }).fill(today);
    await dep.getByLabel(t("fiscal.dep.to"), { exact: true }).fill(today);
    await dep.getByRole("button", { name: t("fiscal.dep.markDone"), exact: true }).click();
    await expect(page.getByText(t("fiscal.dep.marked"), { exact: true })).toBeVisible();
    // The marking is listed: the period in German dates and the status "Im Portal erstellt".
    const period = `${germanDay(today)} – ${germanDay(today)}`;
    await expect(dep.getByRole("cell", { name: period, exact: true })).toBeVisible();
    await expect(
      dep.getByRole("cell", { name: t("fiscal.dep.status.externalPortal"), exact: true }),
    ).toBeVisible();
    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);

    // 2. One sale opens the day; the day is then closed on the sales side with the counted total of the sale.
    await signInAs(page, `/kassa/${registerId}`, "user");
    await page.getByRole("textbox", { name: t("pos.scan.label") }).fill(seed.articles[0]!.ean);
    await page.getByRole("textbox", { name: t("pos.scan.label") }).press("Enter");
    await page.getByRole("button", { name: t("pos.action.pay") }).click();
    await page.getByRole("button", { name: t("pos.pay.exact") }).click();
    const status = await watchStatusBar(page);
    await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
    await status.expectMessage(/^Verkauf \d+ über .+ abgeschlossen/);
    await signInAs(page, `/kassa/${registerId}/tagesabschluss`, "user");
    await page.getByRole("button", { name: t("pos.closing.submit"), exact: true }).click();
    await expect(page.getByRole("heading", { name: /Tagesabschluss/ })).toBeVisible();
    await page.getByRole("button", { name: t("pos.closing.count.done") }).click();
    await page.getByRole("radio", { name: "Gesamtbetrag" }).click();
    await page
      .getByRole("textbox", { name: "Gezählter Betrag" })
      .fill(String(seed.articles[0]!.sellingPrice).replace(".", ","));
    await page.getByRole("button", { name: t("pos.closing.submit"), exact: true }).click();
    await expect(page).toHaveURL(new RegExp(`/kassa$`), { timeout: 15_000 });

    // 3. Admin: the Kassa is taken out of operation: the name must match, the Schlussbeleg prints.
    await signInAs(page, `/admin/kassen/${registerId}/fiskalisierung`, "admin");
    await page.getByRole("button", { name: t("fiscal.retire.action"), exact: true }).click();
    const dialog = page.getByRole("alertdialog", { name: t("fiscal.retire.dialogTitle") });
    await expect(dialog.getByText(t("fiscal.retire.dialogBody"), { exact: false })).toBeVisible();
    const confirm = dialog.getByRole("button", { name: t("fiscal.retire.confirm"), exact: true });
    await expect(confirm).toBeDisabled();
    await dialog.getByRole("textbox", { name: t("fiscal.retire.nameLabel") }).fill(name);
    await expect(confirm).toBeEnabled();
    await confirm.click();
    await expect(page.getByText(/^Schlussbeleg .+ gedruckt\.$/)).toBeVisible({ timeout: 20_000 });
    await expect
      .poll(() => printsOf(request, printerId, name), { timeout: 20_000 })
      .toHaveLength(2);

    // The step "Kassa in FinanzOnline abmelden" appears once the Kassa is stopped.
    await expect(
      page.getByRole("heading", { name: t("fiscal.setup.step6.title"), exact: true }),
    ).toBeVisible();

    // 4. The register is gone from the register selection.
    await signInAs(page, "/kassa", "user");
    await expect(page.getByRole("button", { name: new RegExp(`^${name}`) })).toHaveCount(0);
    await expectNoAxeViolations(page);
  });
});
