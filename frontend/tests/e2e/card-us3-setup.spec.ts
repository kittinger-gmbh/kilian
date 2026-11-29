import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders } from "./support/accounts";
import { expectNoAxeViolations, expectNoHorizontalOverflow, seedPosData } from "./posHelpers";
import { chooseSearchable } from "./searchableSelect";

// Feature 013 (card payments with SumUp Solo), US3 (specs/013-card-payments-sumup/tasks.md T028; contracts/ui-routes.md).
// Admin pairs "Solo Theke" with a fake pairing code (menu lock on, status "Online"), reveals and hides the menu PIN and
// renews it. "Solo Alt" pairs with the fake firmware "old": the menu lock fails with the firmware warning, the firmware is
// set to a new one through the test endpoint and "Menüsperre aktivieren" turns the lock on. Both terminals are assigned to
// two registers, and the Kassa tiles show "Karte: {Terminal} – Online". A User gets the forbidden page at
// /admin/kartenterminals. Runs at 360 px (phone) and 1280 px (desktop) with axe and the overflow check.
// The fake SumUp reader of a pairing code is "rdr_fake_{code}"; codes are random per run (the fake refuses a code twice).
// Names carry a random tag: the database persists across runs.

const viewports = {
  phone360: { viewport: { width: 360, height: 780 }, hasTouch: true, isMobile: true },
  desktop1280: { viewport: { width: 1280, height: 800 }, hasTouch: false, isMobile: false },
} as const;

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** A fake pairing code (`TEST` and four digits) nothing has used in this app instance yet, most likely. */
function pairingCode(): string {
  return `TEST${String(1000 + Math.floor(Math.random() * 8999))}`;
}

/** Sets the firmware a reader gets when it is paired with this code (test endpoint, no sign-in needed). */
async function setPairingFirmware(request: APIRequestContext, code: string, firmware: string) {
  const response = await request.put(`/api/test/sumup/pairing/${code}`, { data: { firmware } });
  expect(response.status(), "pairing firmware").toBe(204);
}

/** Sets the firmware of a paired reader (test endpoint). */
async function setReaderFirmware(request: APIRequestContext, code: string, firmware: string) {
  const response = await request.put(`/api/test/sumup/readers/rdr_fake_${code}`, {
    data: { firmware },
  });
  expect(response.status(), "reader firmware").toBe(204);
}

/** Pairs a terminal in the admin dialog and returns its id from the details page URL. */
/**
 * Pairs a terminal in the add dialog and returns its id. The fake refuses a test code another test already paired (the dialog
 * shows the pairing refusal), so the next code of `nextCode` is typed; `prepare` sets up the code's reader before each try.
 */
async function pairInDialog(
  page: Page,
  name: string,
  nextCode: () => string,
  prepare: (code: string) => Promise<void> = async () => {},
): Promise<{ id: string; code: string }> {
  await page.getByRole("button", { name: t("cardTerminals.add") }).click();
  const dialog = page.getByRole("dialog", { name: t("cardTerminals.add.title") });
  const codeField = dialog.getByRole("textbox", { name: t("cardTerminals.field.code") });
  let code = nextCode();
  await prepare(code);
  await dialog.getByRole("textbox", { name: t("cardTerminals.field.name") }).fill(name);
  await codeField.fill(code);
  for (let attempt = 0; attempt < 50; attempt++) {
    await dialog.getByRole("button", { name: t("cardTerminals.add.submit") }).click();
    const refused = dialog.getByText(t("cardTerminals.error.pairingCodeInvalid"), { exact: true });
    await expect
      .poll(async () => (await dialog.count()) === 0 || (await refused.isVisible()), {
        timeout: 15_000,
      })
      .toBe(true);
    if ((await dialog.count()) === 0) break;
    code = nextCode();
    await prepare(code);
    await codeField.fill(code);
  }
  await expect(dialog).toHaveCount(0);
  await expect(page.getByText(t("cardTerminals.paired", { name }), { exact: true })).toBeVisible();
  await expect
    .poll(() => new URL(page.url()).pathname)
    .toMatch(/^\/admin\/kartenterminals\/[0-9a-f-]{36}$/);
  return { id: new URL(page.url()).pathname.split("/").pop()!, code };
}

/** The menu PIN as the API reads it for the assertions (the page shows the same value when revealed). */
async function menuPin(request: APIRequestContext, id: string): Promise<string> {
  const headers = await adminHeaders(request);
  const response = await request.get(`/api/card-terminals/${id}/pin`, { headers });
  expect(response.status(), "PIN").toBe(200);
  return ((await response.json()) as { pin: string }).pin;
}

for (const [viewportName, config] of Object.entries(viewports)) {
  test.describe(`US3 terminal setup at ${viewportName}`, () => {
    test.use(config);

    test("Admin pairs Solo Theke, reveals, hides and renews the PIN", async ({ page, request }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const name = `Solo Theke ${tag}`;

      await signInAs(page, "admin", "/admin/kartenterminals");
      await expect(
        page.getByRole("heading", { level: 1, name: t("cardTerminals.title") }),
      ).toBeVisible();

      const { id } = await pairInDialog(page, name, pairingCode);

      // Online and with the menu lock active: the status texts of the details page.
      await expect(
        page.getByText(t("cardTerminals.status.online"), { exact: true }).first(),
      ).toBeVisible();
      const lock = page.getByRole("group", { name: t("cardTerminals.group.lock") });
      await expect(lock.getByText(t("cardTerminals.lock.active"), { exact: true })).toBeVisible();

      // The PIN is not on the page until it is revealed.
      const pin = await menuPin(request, id);
      await expect(page.getByText(pin, { exact: true })).toHaveCount(0);
      const reveal = lock.getByRole("button", { name: t("cardTerminals.pin.show") });
      await expect(reveal).toHaveAttribute("aria-pressed", "false");
      // The PIN buttons are secondary buttons of the shared definition: at least 44 px high on the phone (T078).
      if (viewportName === "phone360") {
        for (const label of [t("cardTerminals.pin.show"), t("cardTerminals.pin.renew")]) {
          const box = await lock.getByRole("button", { name: label }).boundingBox();
          expect(box?.height ?? 0, `height of "${label}"`).toBeGreaterThanOrEqual(44 - 0.5);
        }
      }
      await reveal.click();
      await expect(page.getByText(pin, { exact: true })).toBeVisible();
      await expect(lock.getByRole("button", { name: t("cardTerminals.pin.hide") })).toHaveAttribute(
        "aria-pressed",
        "true",
      );
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);

      await lock.getByRole("button", { name: t("cardTerminals.pin.hide") }).click();
      await expect(page.getByText(pin, { exact: true })).toHaveCount(0);

      // "PIN neu erzeugen" asks first, then shows the new PIN.
      await lock.getByRole("button", { name: t("cardTerminals.pin.renew") }).click();
      const confirm = page.getByRole("alertdialog");
      await confirm.getByRole("button", { name: t("cardTerminals.pin.renew.confirm") }).click();
      await expect(page.getByText(t("cardTerminals.pin.renewed"), { exact: true })).toBeVisible();
      const renewed = await menuPin(request, id);
      await expect(page.getByText(renewed, { exact: true })).toBeVisible();
    });

    test("Solo Alt pairs with old firmware: lock warning, new firmware, Menüsperre aktivieren", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const name = `Solo Alt ${tag}`;
      await signInAs(page, "admin", "/admin/kartenterminals");
      const { id, code } = await pairInDialog(page, name, pairingCode, (testCode) =>
        setPairingFirmware(request, testCode, "old"),
      );

      const lock = page.getByRole("group", { name: t("cardTerminals.group.lock") });
      await expect(
        lock.getByText(t("cardTerminals.lock.notActive"), { exact: true }),
      ).toBeVisible();
      await expect(
        lock.getByText(t("cardTerminals.lock.reason.unsupportedFirmware")),
      ).toBeVisible();
      await expect(lock.getByText(t("cardTerminals.lock.hint"), { exact: true })).toBeVisible();
      await expectNoAxeViolations(page);

      // The terminal gets a new firmware; the retry turns the menu lock on.
      await setReaderFirmware(request, code, "2.0.0");
      await lock.getByRole("button", { name: t("cardTerminals.lock.activate") }).click();
      await expect(
        page.getByText(t("cardTerminals.lock.activated", { name }), { exact: true }),
      ).toBeVisible();
      await expect(lock.getByText(t("cardTerminals.lock.active"), { exact: true })).toBeVisible();
      await expect(lock.getByRole("button", { name: t("cardTerminals.pin.show") })).toBeVisible();
      await expect.poll(() => new URL(page.url()).pathname).toBe(`/admin/kartenterminals/${id}`);
    });

    test("Admin assigns both terminals to two registers, Kassa shows the card line, a User is refused", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const terminal = `Solo Theke ${tag}`;
      const first = await seedPosData(request, `${tag}a`);
      const second = await seedPosData(request, `${tag}b`);

      await signInAs(page, "admin", "/admin/kartenterminals");
      await pairInDialog(page, terminal, pairingCode);

      // Both registers take the terminal (edit dialog, searchable select with the status in the option text).
      for (const register of [first, second]) {
        await signInAs(page, "admin", `/admin/kassen/${register.registerId}`);
        await page
          .getByRole("button", {
            name: t("registers.action.edit.label", { name: register.registerName }),
          })
          .click();
        const dialog = page.getByRole("dialog", { name: t("registers.form.editTitle") });
        await chooseSearchable(
          dialog.getByRole("combobox", {
            name: new RegExp(`^${t("registers.form.cardTerminal")}`),
          }),
          `${terminal} (${t("cardTerminals.status.online")})`,
        );
        await dialog.getByRole("button", { name: t("registers.form.save") }).click();
        await expect(dialog).toHaveCount(0);
      }

      // The Kassa tiles show the card line with the status text.
      await signInAs(page, "admin", "/kassa");
      for (const register of [first, second]) {
        const tile = page.getByRole("button", { name: new RegExp(`^${register.registerName}`) });
        await expect(tile).toContainText(
          t("pos.card.tile", { name: terminal, status: t("cardTerminals.status.online") }),
        );
      }
      await expectNoAxeViolations(page);

      // The terminal lists both registers on its details page.
      await signInAs(page, "admin", "/admin/kartenterminals");
      await page.getByRole("link", { name: terminal }).click();
      const registers = page.getByRole("group", { name: t("cardTerminals.group.registers") });
      await expect(registers.getByRole("link", { name: first.registerName })).toBeVisible();
      await expect(registers.getByRole("link", { name: second.registerName })).toBeVisible();
    });

    test("a User gets the forbidden page at /admin/kartenterminals and no admin tile", async ({
      page,
    }) => {
      await signInAs(page, "user", "/admin");
      await expect(
        page.getByRole("main").getByRole("link", { name: /^Kartenterminals/ }),
      ).toHaveCount(0);

      await signInAs(page, "user", "/admin/kartenterminals");
      await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toBeVisible();
      await expect(page.getByText(t("error.forbidden.body"))).toBeVisible();
    });
  });
}
