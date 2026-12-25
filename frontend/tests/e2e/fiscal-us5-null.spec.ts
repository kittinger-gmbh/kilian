import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders } from "./support/accounts";
import { ensureReceiptPrinter } from "./support/fiscal";
import {
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  seedPosData,
  type PosSeed,
} from "./posHelpers";

// Feature 012 (fiscalization and receipts), US5: the null receipt (specs/012-fiscalization-receipts/tasks.md T087;
// contracts/ui-routes.md "Kassa: sales screen" and "Admin: Kassa › Fiskalisierung"). While the basket has lines the
// "Nullbeleg" button is disabled with the hint "Zuerst den Verkauf abschließen oder verwerfen." (aria-describedby). Once the
// basket is discarded it creates a Nullbeleg: the dialog "Nullbeleg erstellen?" prints a null receipt on the shared receipt
// printer and no money moves. The Fiskalisierung tab offers the same in "Betrieb"; its Nullbeleg then shows in "Sonderbelege".
//
// The prints of this run are found by the register name (the fake's document name). Axe and overflow run at 360 px and
// 1280 px (both projects).

async function signInAs(page: Page, path: string, persona: string) {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });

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

test.describe("US5 null receipt (feature 012)", () => {
  test("the Nullbeleg waits for an empty basket, prints from the sales screen and from the Fiskalisierung tab", async ({
    page,
    request,
  }) => {
    const tag = Math.random().toString(36).slice(2, 8);
    const seed: PosSeed = await seedPosData(request, tag);
    const printerId = await ensureReceiptPrinter(request, seed.headers);
    const candle = seed.articles[0]!;
    const headers = await adminHeaders(request);
    const nullButton = () =>
      page.getByRole("button", { name: t("pos.action.nullReceipt"), exact: true });

    // The basket has a line: the button is disabled and the hint says what to do first.
    await signInAs(page, `/kassa/${seed.registerId}`, "user");
    await expect(scanField(page)).toBeFocused();
    await scanField(page).fill(candle.ean);
    await scanField(page).press("Enter");
    await expect(page.getByTestId("basket-line")).toHaveCount(1);
    await expect(nullButton()).toBeDisabled();
    const hint = page.getByText(t("pos.action.blockedHint"), { exact: true });
    await expect(hint).toBeVisible();
    const describedBy = await nullButton().getAttribute("aria-describedby");
    expect(describedBy, "the hint describes the disabled button").toBeTruthy();
    await expect(page.locator(`[id="${describedBy}"]`)).toHaveText(t("pos.action.blockedHint"));
    await expectNoAxeViolations(page);
    await expectNoHorizontalOverflow(page);

    // Discard the basket: the button turns active; the dialog prints the null receipt, no money moves.
    await page.getByRole("button", { name: t("pos.action.discard") }).click();
    await page
      .getByRole("alertdialog", { name: t("pos.leave.title") })
      .getByRole("button", { name: t("pos.leave.confirm") })
      .click();
    await expect(page.getByTestId("basket-line")).toHaveCount(0);
    await expect(nullButton()).toBeEnabled();
    await nullButton().click();
    const dialog = page.getByRole("alertdialog", { name: t("pos.nullReceipt.title") });
    await expect(dialog).toBeVisible();
    await expect(dialog.getByText(t("pos.nullReceipt.body"), { exact: true })).toBeVisible();
    await dialog.getByRole("button", { name: t("pos.nullReceipt.confirm"), exact: true }).click();
    // The sales screen names the null receipt by the generic outcome ("Beleg {Nr} gedruckt.", T087); the Nullbeleg text is accepted too.
    await expect(page.getByText(/^(Nullbeleg|Beleg) .+ gedruckt\.$/)).toBeVisible({
      timeout: 20_000,
    });
    await expect
      .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
      .toHaveLength(1);
    expect((await printsOf(request, printerId, seed.registerName))[0]).toMatch(/ B /);

    // The Fiskalisierung tab: the Nullbeleg in "Betrieb" prints a second null receipt and lists it under "Sonderbelege".
    await signInAs(page, `/admin/kassen/${seed.registerId}/fiskalisierung`, "admin");
    const operation = page.locator("section").filter({
      has: page.getByRole("heading", { name: t("fiscal.operation.title"), exact: true }),
    });
    await operation
      .getByRole("button", { name: t("fiscal.operation.nullReceipt"), exact: true })
      .click();
    // The same dialog as on the sales screen ("Nullbeleg erstellen?", NullReceiptDialog).
    const nullDialog = page.getByRole("alertdialog", { name: t("pos.nullReceipt.title") });
    await nullDialog
      .getByRole("button", { name: t("pos.nullReceipt.confirm"), exact: true })
      .click();
    await expect
      .poll(() => printsOf(request, printerId, seed.registerName), { timeout: 20_000 })
      .toHaveLength(2);

    const special = page.locator("section").filter({
      has: page.getByRole("heading", { name: t("fiscal.special.title"), exact: true }),
    });
    await expect(
      special.getByRole("cell", { name: t("receipts.kind.null"), exact: true }).first(),
    ).toBeVisible({
      timeout: 15_000,
    });

    // The Admin API lists the Nullbeleg as a special receipt of the register too.
    const list = await request.get(`/api/registers/${seed.registerId}/fiscal/special-receipts`, {
      headers,
    });
    expect(list.status()).toBe(200);
    expect(await list.text()).toContain("null");

    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);
  });
});
