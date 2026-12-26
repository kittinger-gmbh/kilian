import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders } from "./support/accounts";
import { formatEuro } from "../../src/lib/formatEuro";
import {
  ean13,
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  pairCardTerminal,
  seedPosData,
  type PosSeed,
} from "./posHelpers";
import { chooseSearchable } from "./searchableSelect";
import { watchStatusBar } from "./support/statusBar";

// Feature 013 (card payments with SumUp Solo), US3 (specs/013-card-payments-sumup/tasks.md T028, T089; contracts/ui-routes.md).
// Admin pairs "Solo Theke" with a fake pairing code (menu lock on, status "Online"), reveals and hides the menu PIN and
// renews it. Amendment R17 (the support for the menu lock is learned from SumUp's answer to the lock request only):
//  - "Solo Alt" pairs with the fake set to menuLockSupport=false: state "Nicht verfügbar" (list and details), no PIN buttons,
//    a card sale works; the fake flips to true, "Menüsperre erneut versuchen" turns the lock on ("Aktiv", PIN shown).
//  - "Solo Unklar" pairs with failNext=READER_OFFLINE: state "Unterstützung unbekannt" with the reason and the pairing note,
//    a card sale works, the retry (the failure was one-shot) turns the lock on.
//  - A terminal that is supported with the lock off ("lockInactive") blocks "Karte" with the lock text. No test endpoint can
//    produce that state (a 2xx always sets the lock active), so the register's terminal status is answered by a route mock.
// Both terminals are assigned to two registers, and the Kassa tiles show "Karte: {Terminal} – Online". A User gets the
// forbidden page at /admin/kartenterminals. Runs at 360 px (phone) and 1280 px (desktop) with axe and the overflow check.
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

/** Sets what the reader paired with this code gets (test endpoint, no sign-in needed): menu lock support and a one-shot failure. */
async function setPairingOptions(
  request: APIRequestContext,
  code: string,
  data: { menuLockSupport?: boolean; failNext?: "READER_OFFLINE" | "READER_ACTION_FAILED" },
) {
  const response = await request.put(`/api/test/sumup/pairing/${code}`, { data });
  expect(response.status(), "pairing options").toBe(204);
}

/** Sets whether a paired reader supports the menu lock (test endpoint). */
async function setReaderMenuLockSupport(
  request: APIRequestContext,
  code: string,
  menuLockSupport: boolean,
) {
  const response = await request.put(`/api/test/sumup/readers/rdr_fake_${code}`, {
    data: { menuLockSupport },
  });
  expect(response.status(), "reader menu lock support").toBe(204);
}

/** An article at 47,00 €: whole-euro amounts succeed at the fake 2 s after the checkout. */
async function cardArticle(
  request: APIRequestContext,
  seed: PosSeed,
  tag: string,
): Promise<{ ean: string }> {
  const block = (parseInt(tag, 36) % 400000) * 10;
  const ean = ean13(`4006${String(block + 7).padStart(8, "0")}`);
  const response = await request.post("/api/articles", {
    headers: seed.headers,
    data: {
      name: `Karte ${tag} ${formatEuro(47)}`,
      vendorId: seed.vendorId,
      categoryId: seed.categoryId,
      buyingPrice: 2.5,
      sellingPrice: 47,
      eans: [ean],
      generateCustomEan: false,
    },
  });
  expect(response.status(), "create article").toBe(201);
  return { ean };
}

/** Assigns the terminal to the seeded register (API, If-Match of the register read). */
async function assignTerminalToRegister(
  request: APIRequestContext,
  seed: PosSeed,
  terminalId: string,
) {
  const register = (await (
    await request.get(`/api/registers/${seed.registerId}`, { headers: seed.headers })
  ).json()) as {
    name: string;
    etag: string;
    location: { id: string };
    account: { id: string };
    receiptPrinter: { id: string } | null;
  };
  const updated = await request.put(`/api/registers/${seed.registerId}`, {
    headers: { ...seed.headers, "If-Match": register.etag },
    data: {
      name: register.name,
      locationId: register.location.id,
      accountId: register.account.id,
      receiptPrinterId: register.receiptPrinter?.id ?? null,
      cardTerminalId: terminalId,
    },
  });
  expect(updated.status(), "assign terminal").toBe(200);
}

/** Opens the register as a User, scans the 47,00 € article and goes to the payment step. */
async function toPaymentStep(page: Page, seed: PosSeed, ean: string) {
  await signInAs(page, "user", `/kassa/${seed.registerId}`);
  const scanField = page.getByRole("textbox", { name: t("pos.scan.label") });
  await expect(scanField).toBeFocused();
  await scanField.fill(ean);
  await scanField.press("Enter");
  await expect(page.getByTestId("basket-line")).toHaveCount(1);
  await page.getByRole("button", { name: t("pos.action.pay") }).click();
}

/** A card sale of 47,00 € at the register of the terminal works: "Karte" is enabled and the sale completes. */
async function expectCardSaleWorks(page: Page, request: APIRequestContext, terminalId: string) {
  const tag = Math.random().toString(36).slice(2, 8);
  const seed = await seedPosData(request, tag);
  await assignTerminalToRegister(request, seed, terminalId);
  const article = await cardArticle(request, seed, tag);

  await toPaymentStep(page, seed, article.ean);
  const card = page.getByRole("radio", { name: t("pos.pay.card"), exact: true });
  await expect(card).toBeEnabled();
  await expect(page.getByText(t("pos.card.reason.lockInactive"))).toHaveCount(0);
  await card.click();
  const status = await watchStatusBar(page);
  await page.getByRole("button", { name: t("pos.pay.cardStart") }).click();
  await status.expectMessage(
    new RegExp(
      `Verkauf \\d+ über ${formatEuro(47).replace(/\u00a0/g, "\\s")} abgeschlossen \\(Karte\\)\\.`,
    ),
    { timeout: 15_000 },
  );
}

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
  // The text may carry the note about an unchecked menu lock.
  await expect(page.getByText(t("cardTerminals.paired", { name }))).toBeVisible();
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
      await expect(
        lock.getByText(t("cardTerminals.lock.title.active"), { exact: true }),
      ).toBeVisible();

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

    test("Solo Alt pairs without menu lock support: not available, a card sale works, the retry turns the lock on", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const name = `Solo Alt ${tag}`;
      await signInAs(page, "admin", "/admin/kartenterminals");
      const { id, code } = await pairInDialog(page, name, pairingCode, (testCode) =>
        setPairingOptions(request, testCode, { menuLockSupport: false }),
      );

      // Created, no error and no note: the lock is "nicht verfügbar", no PIN buttons, no warning, no payment sentence.
      const lock = page.getByRole("group", { name: t("cardTerminals.group.lock") });
      await expect(
        lock.getByText(t("cardTerminals.lock.title.unavailable"), { exact: true }),
      ).toBeVisible();
      await expect(
        lock.getByText(t("cardTerminals.lock.text.unavailable"), { exact: true }),
      ).toBeVisible();
      await expect(page.getByText(t("cardTerminals.lock.pairedNote"))).toHaveCount(0);
      await expect(lock.getByRole("button", { name: t("cardTerminals.pin.show") })).toHaveCount(0);
      await expect(lock.getByRole("button", { name: t("cardTerminals.pin.renew") })).toHaveCount(0);
      await expect(lock.getByText(t("cardTerminals.lock.hint"), { exact: true })).toHaveCount(0);
      await expect(lock.getByRole("button", { name: t("cardTerminals.lock.retry") })).toBeVisible();
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);

      // The list shows "Nicht verfügbar" and the terminal is online.
      await signInAs(page, "admin", "/admin/kartenterminals");
      const row = page.getByRole("row").filter({ hasText: name });
      await expect(row).toContainText(t("cardTerminals.lock.state.unavailable"));
      await expect(row).toContainText(t("cardTerminals.status.online"));
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);

      // Card payments work without a menu lock.
      await expectCardSaleWorks(page, request, id);

      // The terminal gets a new firmware (the fake now supports the lock); the retry turns the menu lock on.
      await setReaderMenuLockSupport(request, code, true);
      await signInAs(page, "admin", `/admin/kartenterminals/${id}`);
      await lock.getByRole("button", { name: t("cardTerminals.lock.retry") }).click();
      await expect(
        page.getByText(t("cardTerminals.lock.activated", { name }), { exact: true }),
      ).toBeVisible();
      await expect(
        lock.getByText(t("cardTerminals.lock.title.active"), { exact: true }),
      ).toBeVisible();
      await expect(lock.getByRole("button", { name: t("cardTerminals.pin.show") })).toBeVisible();
      await expect(lock.getByRole("button", { name: t("cardTerminals.pin.renew") })).toBeVisible();
      await expect(lock.getByRole("button", { name: t("cardTerminals.lock.retry") })).toHaveCount(
        0,
      );
      const pin = await menuPin(request, id);
      expect(pin).toMatch(/^[0-9]{4}$/);
      await expectNoAxeViolations(page);
    });

    test("Solo Unklar pairs with a failed lock request: support unknown, a card sale works, the retry turns the lock on", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const name = `Solo Unklar ${tag}`;
      await signInAs(page, "admin", "/admin/kartenterminals");
      const { id } = await pairInDialog(page, name, pairingCode, (testCode) =>
        setPairingOptions(request, testCode, { failNext: "READER_OFFLINE" }),
      );

      // Created; the status bar says the lock could not be checked, the card explains and offers the retry.
      await expect(page.getByText(t("cardTerminals.lock.pairedNote"))).toBeVisible();
      const lock = page.getByRole("group", { name: t("cardTerminals.group.lock") });
      await expect(
        lock.getByText(t("cardTerminals.lock.title.unknown"), { exact: true }),
      ).toBeVisible();
      await expect(
        lock.getByText(t("cardTerminals.lock.text.unknown"), { exact: true }),
      ).toBeVisible();
      await expect(
        lock.getByText(t("cardTerminals.lock.reason.readerOffline"), { exact: true }),
      ).toBeVisible();
      await expect(lock.getByRole("button", { name: t("cardTerminals.pin.show") })).toHaveCount(0);
      await expect(lock.getByText(t("cardTerminals.lock.hint"), { exact: true })).toHaveCount(0);
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);

      await signInAs(page, "admin", "/admin/kartenterminals");
      const row = page.getByRole("row").filter({ hasText: name });
      await expect(row).toContainText(t("cardTerminals.lock.state.unknown"));
      await expect(row).toContainText(t("cardTerminals.status.online"));

      await expectCardSaleWorks(page, request, id);

      // The failure was one-shot: the retry reaches the fake, which supports the lock, and the lock turns on.
      await signInAs(page, "admin", `/admin/kartenterminals/${id}`);
      await lock.getByRole("button", { name: t("cardTerminals.lock.retry") }).click();
      await expect(
        lock.getByText(t("cardTerminals.lock.title.active"), { exact: true }),
      ).toBeVisible();
      await expect(lock.getByRole("button", { name: t("cardTerminals.pin.show") })).toBeVisible();
      await expectNoAxeViolations(page);
    });

    test("a terminal that is supported with the lock off blocks Karte with the lock text", async ({
      page,
      request,
    }) => {
      // The status is polled every 10 s and cached 10 s on the server (research R8).
      test.setTimeout(60_000);
      const tag = Math.random().toString(36).slice(2, 8);
      const seed = await seedPosData(request, tag);
      const terminal = await pairCardTerminal(
        request,
        seed.headers,
        `Solo Gesperrt ${tag}`,
        pairingCode,
      );
      await assignTerminalToRegister(request, seed, terminal.id);
      const article = await cardArticle(request, seed, tag);

      await toPaymentStep(page, seed, article.ean);
      const card = page.getByRole("radio", { name: t("pos.pay.card"), exact: true });
      await expect(card).toBeEnabled();

      // No endpoint can switch a paired terminal to "supported, lock off" (a 2xx always sets the lock active), so the
      // register's terminal status is answered as the server does for that state.
      await page.route(`**/api/pos/registers/${seed.registerId}/card-terminal`, (route) =>
        route.fulfill({
          status: 200,
          contentType: "application/json",
          body: JSON.stringify({
            terminal: {
              id: terminal.id,
              name: `Solo Gesperrt ${tag}`,
              status: "lockInactive",
            },
          }),
        }),
      );
      await expect(card).toBeDisabled({ timeout: 25_000 });
      await expect(page.getByText(t("pos.card.reason.lockInactive"))).toBeVisible();
      await expectNoAxeViolations(page);
      await expectNoHorizontalOverflow(page);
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
